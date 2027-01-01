import tempfile
import unittest
from pathlib import Path

from archive import connect, enroll, ingest, initialize
from import_hermes import record, schedule_read
from reference.views import render


class ArchiveTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.path = Path(self.tmp.name) / "archive.sqlite"
        initialize(self.path)
        self.db = self.enterContext(connect(self.path))
        enroll(self.db, "main", "主队")

    def packet(self, n, kind, body, attempt="", branch="main"):
        return {
            "id": str(n),
            "day": "2030-05-05",
            "at": f"2026-12-09T10:{n:02d}:00Z",
            "kind": kind,
            "branch": branch,
            "club": "主队",
            "attempt": attempt,
            "body": body,
        }

    def result(self, n, attempt, score):
        return self.packet(
            n,
            "result",
            {
                "match": {
                    "matchId": "same-fixture",
                    "matchDate": "2030-05-05",
                    "opponentName": "对手",
                    "finalScore": "主队 " + score + " 对手",
                    "timeline": [],
                    "dataHubSummary": {"Competition": "联赛"},
                }
            },
            attempt,
        )

    def test_board_feedback_belongs_to_club_and_rewind(self):
        p = self.packet(
            1,
            "confidence",
            {
                "BoardConfidenceOverallString": "满意",
                "JobSecurityStatus": "5",
                "BoardConfidenceOverallGrade": "7",
                "BoardTacticsString": "<评价>",
            },
        )
        ingest(self.db, p)
        page = render(self.db, {"view": "confidence", "club": "主队"})
        self.assertIn("稳固", page)
        self.assertIn("B-　满意", page)
        self.assertIn("&lt;评价&gt;", page)
        self.assertNotIn(
            "满意", render(self.db, {"view": "confidence", "club": "其他队"})
        )
        ingest(self.db, self.packet(2, "rewind", {}))
        self.assertNotIn(
            "满意", render(self.db, {"view": "confidence", "club": "主队"})
        )

    def test_standings_show_real_rows_and_keep_old_rank_only_archives(self):
        first = self.packet(1, "standing", {"standing": "联赛 · 2"})
        ingest(self.db, first)
        page = render(self.db, {"view": "standings", "club": "主队"})
        self.assertIn("主队　第 2 名", page)
        self.assertIn("全联赛积分表待游戏回读", page)
        rows = [
            {"position": 2, "team": "主队", "played": 2, "points": 0},
            {"position": 1, "team": "对手<队>", "played": 2, "points": 6},
        ]
        ingest(
            self.db,
            self.packet(2, "standing", {"standing": "联赛 · 2", "leagueTable": rows}),
        )
        page = render(self.db, {"view": "standings", "club": "主队"})
        self.assertLess(
            page.index("对手&lt;队&gt;"), page.index("<strong>主队</strong>")
        )
        self.assertIn("<strong>0</strong>", page)
        self.assertNotIn("全联赛积分表待游戏回读", page)
        ingest(self.db, self.packet(3, "rewind", {}))
        self.assertNotIn(
            "对手&lt;队&gt;", render(self.db, {"view": "standings", "club": "主队"})
        )

    def test_replay_save_out_of_order_and_duplicate(self):
        records = [
            self.packet(1, "kickoff", {}, "first"),
            self.result(2, "first", "0-2"),
            self.packet(3, "checkpoint", {}),
            self.packet(4, "rewind", {"lastDate": "2030-05-01"}),
            self.packet(5, "kickoff", {}, "second"),
            self.result(6, "second", "1-1"),
            self.packet(7, "checkpoint", {}),
        ]
        for r in [records[i] for i in [5, 0, 6, 2, 1, 3, 4, 5, 6]]:
            ingest(self.db, r)
        self.assertEqual(
            [
                tuple(r)
                for r in self.db.execute(
                    "select attempt,official from matches order by attempt"
                )
            ],
            [("first", 0), ("second", 1)],
        )
        self.assertEqual(
            self.db.execute("select count(*) from packets").fetchone()[0], 7
        )
        page = render(self.db, {"view": "match", "id": "second"})
        self.assertIn("此前尝试", page)
        self.assertIn("0-2", page)
        self.assertIn(
            "1 平",
            render(self.db, {"view": "season", "season": "2029/30", "club": "主队"}),
        )

    def test_saved_score_restores_earlier_attempt(self):
        first = self.result(1, "first", "1-4")
        second = self.result(3, "second", "4-0")
        for packet in (
            first,
            self.packet(2, "checkpoint", {}),
            second,
            self.packet(4, "checkpoint", {"lastMatch": first["body"]["match"]}),
        ):
            ingest(self.db, packet)
        self.assertEqual(
            self.db.execute("SELECT attempt FROM matches WHERE official=1").fetchone()[
                0
            ],
            "first",
        )

    def test_old_match_events_are_not_mixed_into_current_attempt(self):
        packet = self.packet(
            1,
            "events",
            {
                "fixture": "new",
                "events": [
                    {"matchId": "old", "seq": 17},
                    {"matchId": "new", "seq": 18},
                ],
            },
            "a",
        )
        ingest(self.db, packet)
        row = self.db.execute(
            "SELECT json_array_length(body,'$.events'),json_extract(body,'$.events[0].seq') FROM packets"
        ).fetchone()
        self.assertEqual(tuple(row), (1, 18))

    def test_unconfirmed_and_identity(self):
        ingest(self.db, self.result(1, "a", "0-0"))
        self.assertEqual(
            self.db.execute("select official from matches").fetchone()[0], 0
        )
        with self.assertRaises(ValueError):
            ingest(self.db, self.result(1, "a", "1-1"))
        ingest(self.db, self.packet(2, "checkpoint", {}, branch="test-copy"))
        self.assertEqual(
            self.db.execute("select sum(official) from matches").fetchone()[0], 0
        )

    def test_verified_save_just_before_windows_posts_final_score(self):
        ingest(self.db, self.packet(1, "kickoff", {"fixture": "same-fixture"}, "a"))
        ingest(self.db, self.packet(2, "checkpoint", {"outsideMatch": True}))
        ingest(self.db, self.result(3, "a", "1-2"))
        self.assertEqual(
            self.db.execute("SELECT official FROM matches").fetchone()[0], 1
        )

    def test_previous_fixture_read_before_today_ended_is_not_a_rollback(self):
        ctx = {"branch": "main", "day": "2030-05-05"}
        prior = {"matchId": "prior", "matchDate": "2030-05-02", "finalScore": "主队 2-0 甲"}
        flow = {
            "isLoaded": True, "saveBranchKey": "main", "currentDate": ctx["day"],
            "isDuringMatch": False,
        }
        row = {"session_id": "s", "id": 1, "timestamp": 1796810520}
        record(self.db, "get_schedule_and_standings", {}, {"data": {"lastMatch": prior}}, row, ctx)
        saved = dict(row, id=2, timestamp=row["timestamp"] + 300)
        record(self.db, "manage_save_game", {"operation": "save"},
               {"status": "Applied", "flowState": flow}, saved, ctx)
        # The importer may see both receipts before the collector catches up.
        ingest(self.db, self.packet(3, "kickoff", {"fixture": "same-fixture"}, "a"))
        game = self.result(4, "a", "1-1")
        game["body"]["match"]["dataHubSummary"]["Competition"] = "足总杯"
        ingest(self.db, game)
        self.assertEqual(self.db.execute("SELECT official FROM matches").fetchone()[0], 1)
        self.assertEqual(self.db.execute(
            "SELECT count(*) FROM packets WHERE kind='schedule_read'"
        ).fetchone()[0], 1)

    def test_schedule_provenance_must_belong_to_this_save_and_precede_the_final(self):
        prior = {"matchId": "prior", "matchDate": "2030-05-02", "finalScore": "甲 1-0 主队"}
        ingest(self.db, self.packet(2, "kickoff", {"fixture": "same-fixture"}, "a"))
        ingest(self.db, self.result(4, "a", "2-1"))
        def official():
            return self.db.execute("SELECT official FROM matches").fetchone()[0]
        saved = self.packet(6, "checkpoint", {"outsideMatch": True, "lastMatch": prior})
        ingest(self.db, saved)
        self.assertEqual(official(), 0)
        schedule_read(self.db, dict(saved, id="other"), "2026-12-09T10:03:00Z")
        self.assertEqual(official(), 0)
        schedule_read(self.db, saved, "2026-12-09T10:05:00Z")
        self.assertEqual(official(), 0)

    def test_stale_schedule_never_overrides_a_rewind_or_missing_kickoff(self):
        proof = {"lastMatch": {"matchDate": "2030-05-01"}, "outsideMatch": True}
        ingest(self.db, self.result(4, "a", "2-1"))
        saved = self.packet(6, "checkpoint", proof)
        ingest(self.db, saved)
        schedule_read(self.db, saved, "2026-12-09T10:01:00Z")
        self.assertEqual(self.db.execute("SELECT official FROM matches").fetchone()[0], 0)
        ingest(self.db, self.packet(2, "kickoff", {"fixture": "same-fixture"}, "a"))
        self.assertEqual(self.db.execute("SELECT official FROM matches").fetchone()[0], 1)
        ingest(self.db, self.packet(5, "rewind", {}))
        self.assertEqual(self.db.execute("SELECT official FROM matches").fetchone()[0], 0)

    def test_equal_score_distinct_attempts(self):
        for n, at in [(1, "first"), (3, "second")]:
            ingest(self.db, self.result(n, at, "1-1"))
            ingest(self.db, self.packet(n + 1, "checkpoint", {}))
        self.assertEqual(
            self.db.execute("select count(*) from matches").fetchone()[0], 2
        )
        self.assertEqual(
            self.db.execute("select attempt from matches where official=1").fetchone()[
                0
            ],
            "second",
        )

    def test_squad_availability_inspections_do_not_count_as_changes(self):
        ctx = {"branch": "main", "day": "2030-05-05"}
        read = {"ok": True, "status": "Applied", "submitted": False, "details": {"inspectionOnly": True}}
        write = {"ok": True, "status": "Applied", "submitted": True, "details": {"inspectionOnly": False}}
        failed = {"ok": False, "status": "Failed", "submitted": False}
        for n, receipt in enumerate([read, read, write, failed, dict(write, submitted=False)], 1):
            args = {"operation": "available_reserves" if n == 1 else "available_youth", "player_id": 7}
            row = {"id": n, "session_id": "career", "timestamp": 1796799653 + n, "tool_call_id": str(n)}
            record(self.db, "move_player_squad", args, receipt, row, ctx)
        ids = self.db.execute(
            "SELECT json_extract(body, '$.operationId') FROM packets WHERE kind='operation' ORDER BY at"
        )
        self.assertEqual([row[0] for row in ids], ["3", "4", "5"])

    def test_explicit_no_action_and_final_receipts(self):
        ctx = {"branch": "main", "day": "2030-05-05"}

        def tool(n, name, args, out):
            row = {
                "id": n,
                "timestamp": 1796799653 + n,
                "session_id": "career",
                "tool_call_id": "call-" + str(n),
            }
            record(self.db, name, args, out, row, ctx)

        tool(
            1,
            "propose_tactic_change",
            {"rationale": "<script>alert(1)</script>"},
            {"proposalId": "a", "status": "Processing"},
        )
        tool(
            2,
            "check_proposal",
            {"proposal_id": "a"},
            {"proposalId": "a", "status": "Applied"},
        )
        tool(
            3,
            "story_moment",
            {},
            {
                "moment": {
                    "momentId": "b",
                    "tags": ["career_no_action"],
                    "title": "维持原阵",
                    "summary": "对手收缩",
                }
            },
        )
        quality = render(self.db, {"view": "quality"})
        self.assertIn("已发起 1 项操作", quality)
        self.assertNotIn("维持原阵", quality)
        decision = render(self.db, {"view": "decisions"})
        self.assertIn("维持原阵", decision)
        self.assertIn("已生效", decision)
        self.assertIn("&lt;script&gt;", decision)

    def test_large_analysis_pages(self):
        # Force SQLite to spill the ORDER BY to disk in the read-only image.
        for n in range(48):
            body = {
                "tool": "propose_tactic_change" if n % 2 else "propose_transfer",
                "arguments": {"rationale": f"reason-{n:02d}", "snapshot": "x" * 98304},
                "status": "Applied",
            }
            ingest(self.db, self.packet(n, "operation", body))
        self.db.commit()
        for view, first, last in (
            ("tactics", 1, 47),
            ("transfers", 0, 46),
            ("decisions", 0, 47),
            ("quality", 0, 47),
        ):
            with self.subTest(view=view):
                page = render(self.db, {"view": view})
                self.assertLess(
                    page.index(f"reason-{last:02d}"), page.index(f"reason-{first:02d}")
                )

    def test_stories_do_not_scan_operations(self):
        ingest(self.db, self.packet(1, "story", {"title": "首胜"}))
        ingest(self.db, self.result(2, "win", "3-0"))
        ingest(self.db, self.packet(3, "checkpoint", {}))
        queries = []
        self.db.set_trace_callback(queries.append)
        page = render(self.db, {"view": "stories"})
        self.assertIn("首胜", page)
        self.assertIn("主队 3-0 对手", page)
        self.assertNotIn("'operation'", " ".join(queries))

    def test_hidden_until_formal_branch_enrolled(self):
        p = self.result(1, "a", "3-0")
        p["branch"] = "new"
        ingest(self.db, p)
        ingest(self.db, self.packet(2, "checkpoint", {}, branch="new"))
        self.assertEqual(
            self.db.execute("select count(*) from matches").fetchone()[0], 0
        )
        enroll(self.db, "new", "主队")
        self.assertEqual(
            self.db.execute("select sum(official) from matches").fetchone()[0], 1
        )


if __name__ == "__main__":
    unittest.main()
