import json
import sqlite3
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock

import coaching as c
from archive import connect, enroll, initialize
from collector import sample
from import_hermes import training_receipts

DAY = "2031-01-11"
STATE = {"save_branch_key": "a", "game_date": DAY, "club": "测试队"}
FLOW = {
    "saveBranchKey": "a",
    "currentDate": DAY,
    "clubName": "测试队",
    "isLoaded": True,
    "stage": "Daily",
    "isDuringMatch": False,
}
MATCH = {
    "matchId": "m",
    "matchDate": DAY,
    "finalScore": "对手 3-1 测试队",
    "opponentName": "对手",
    "dataHubSummary": {"Competition": "联赛", "Shots": "20 - 7", "xG": "1.93 - 1.02"},
}
MAIL = {
    "messageId": "1",
    "body": "我很遗憾地报告，球员甲表达了对最近训练课质量的不满。 球员甲认为所指定的无球阶段个人训练项目目前没有效果。",
}
PREP = {
    "get_training": {
        "weeklySchedule": [
            {
                "date": "2031-01-12",
                "slot": 0,
                "match": False,
                "recovery": True,
                "locked": False,
                "name": "恢复",
            }
        ],
        "individualFields": "id,name,role,focus,intensity,intensity code,is automatic,can edit intensity",
        "individualPlans": [
            [77, "球员甲", "前腰 / OOP: 无", "传球", "普通", 1, False, True]
        ],
    },
    "get_tactics": {
        "starterFields": "slot,position,id,name,IP role,OOP role",
        "starters": [[6, "DM", 77, "球员甲", "后腰", "后腰"]],
    },
    "get_squad": {
        "total": 1,
        "fields": "id,name,age,position,condition,sharpness,fatigue,injuryRisk,personality,bestIP,bestOOP,perceivedPotential,contract,wage,status,slot",
        "players": [
            [
                77,
                "球员甲",
                21,
                "中场",
                96,
                99,
                80,
                100,
                None,
                None,
                None,
                None,
                None,
                None,
                "first_team",
                6,
            ]
        ],
    },
}


class CoachingTest(unittest.TestCase):
    def setUp(self):
        self.root = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.path = self.root / "archive.db"
        initialize(self.path)
        self.db = self.enterContext(connect(self.path))
        enroll(self.db, "a", "测试队")
        (self.root / "STATE.json").write_text(json.dumps(STATE))

    def test_away_and_unknowns(self):
        game = c.fixture(MATCH, "测试队")
        self.assertFalse(game["home"])
        self.assertEqual(game["shots"], [7, 20])
        self.assertIn("进失球 1∶3", c.summary("共", [game]))
        self.assertIsNone(c.fixture(dict(MATCH, opponentName="另一队"), "测试队"))
        self.assertIsNone(c.fixture(MATCH, "测试"))
        mixed = c.summary("共", [game, dict(game, xg=None)])
        self.assertIn("射正未知", mixed)
        self.assertIn("1.02∶1.93，场均净值 -0.91（1场）", mixed)
        self.assertIn("每射 0.146∶0.097（1场）", mixed)

    def test_goal_timing_reconciles_away_scores_and_skips_bad_timelines(self):
        game = c.fixture(MATCH, "测试队")
        timeline = [
            {"minute": minute, "summary": f"[{club}] 进球", "eventType": "Goal"}
            for minute, club in (
                (15, "对手"),
                (30, "对手"),
                (75, "测试队"),
                (76, "对手"),
            )
        ]
        samples = [
            (game, dict(MATCH, timeline=events))
            for events in (
                timeline,
                timeline[:-1],
                timeline * 2,
                [*timeline[:-1], dict(timeline[-1], summary="未标队伍")],
            )
        ]
        games = [dict(g, goals=c.timed_goals(g, m, "测试队")) for g, m in samples]
        line = c.goal_times(games)
        self.assertEqual(c.timed_goals(dict(game, gf=0, ga=0), MATCH, "测试队"), [])
        self.assertIn("1/4", line)
        self.assertIn(
            "1–15′ 0∶1，16–30′ 0∶1，31–45′ 0∶0，46–60′ 0∶0，61–75′ 1∶0，76–90′ 0∶1",
            line,
        )
        self.assertFalse(c.goal_times(games[1:]))

    def test_only_matched_monotonic_snapshots(self):
        def live(minute, s, x, match="m"):
            return {
                "matchId": match,
                "minute": minute,
                "homeTeam": "对手",
                "awayTeam": "测试队",
                "stats": {"Shots": s, "xG": x},
            }

        data = [
            live(1, "0 - 0", "0 - 0"),
            live(16, "8 - 1", "2 - 0", "old"),
            live(18, "4 - 2", "0.8 - 0.1"),
            live(35, "3 - 1", "0.5 - 0.1"),
            live(50, "5 - 3", "0.9 - 0.4"),
        ]
        self.assertEqual(
            c.intervals(data, MATCH, "测试队"),
            [
                {"start": 1, "end": 18, "shots": [2, 4], "xg": [0.1, 0.8]},
                {"start": 35, "end": 50, "shots": [2, 2], "xg": [0.3, 0.4]},
            ],
        )

    def test_central_and_wide_are_distinct_and_busy_players_need_cover(self):
        xi = {1: [1, "AMCR", 1, "甲"], 2: [2, "DMR", 2, "乙"]}
        players = {
            i: [i, n] + [None] * 12 + [s]
            for i, n, s in (
                (1, "甲", "first_team"),
                (2, "乙", "first_team"),
                (3, "丙", "loan,first_team"),
                (4, "丁", "injured,first_team"),
                (5, "戊", "first_team"),
            )
        }
        profiles = {
            i: (
                DAY,
                {
                    "name": p[1],
                    "positionalAbilities": {
                        "AMR": "20",
                        "AMC": "7" if i == 1 else "18",
                        "DM": "19",
                    },
                },
            )
            for i, p in players.items()
        }
        for slot in xi.values():
            slot.extend(["role", "role"])
        rows = c.positions(xi, players, profiles)
        self.assertEqual([p["from"] for p in rows[1]["options"]], [None, "DMR"])
        self.assertEqual(rows[1]["family"], "AMC")
        self.assertFalse(rows[2]["review"])
        text = " ".join(c.position_checks(rows, players, profiles))
        self.assertIn("甲 7/20", text)
        self.assertIn("乙 18（从DMR调位", text)
        self.assertIn("戊 18（未选入", text)
        self.assertNotIn("丙", text)
        self.assertNotIn("丁", text)
        self.assertNotIn("DMR 乙", text)

    def test_non_specific_mail_and_other_players_in_readback(self):
        self.assertIsNone(
            c.feedback({"messageId": "4", "body": "缺乏出场时间，对训练量不满"})
        )
        self.assertEqual(c.feedback(MAIL)["reason"], "oop")
        self.assertEqual(
            c.feedback(dict(MAIL, body=MAIL["body"].replace("无球", "有球")))["reason"],
            "role",
        )
        self.assertEqual(c.feedback(dict(MAIL, body=MAIL["body"] * 2))["names"], [])
        report = {
            "messageId": "2",
            "body": "据说现在球员甲，球员乙和球员丙等球员都对训练表示了不满。并没有一个特别的原因是突出的。",
        }
        self.assertEqual(
            c.feedback(report),
            {
                "id": "2",
                "names": ["球员甲", "球员乙", "球员丙"],
                "reason": "无共同主因",
            },
        )

    def test_historical_complaint_never_implies_a_new_write(self):
        msgs = {"1": (DAY, c.feedback(MAIL))}
        text = " ".join(c.training_lines(PREP, msgs, DAY))
        self.assertIn("勿重清", text)
        self.assertIn("球员甲 上阵 后腰/后腰", text)
        self.assertIn("可复核 0 节", text)
        changed = dict(PREP, get_squad=dict(PREP["get_squad"], fields="changed"))
        text = " ".join(c.training_lines(changed, msgs, DAY))
        self.assertNotIn("勿重清", text)
        self.assertIn("身份或计划待核实", text)
        self.assertNotIn("职责名称差异", text)

    def test_snapshot_groups_mail_but_never_guesses_at_identity(self):
        data = {}
        group = {"reason": "无共同主因", "names": ["球员甲", "球员乙", "球员乙"]}
        messages = {
            "1": (DAY, c.feedback(MAIL)),
            "2": (DAY, group),
            "3": ("2031-01-04", c.feedback(MAIL)),
        }
        c.training_lines(PREP, messages, DAY, snapshot=data)
        self.assertEqual(data["mailCount"], 3)
        self.assertEqual(len(data["feedback"]), 3)
        self.assertEqual(data["feedback"][0]["dates"], [DAY, "2031-01-04"])
        self.assertEqual(data["feedback"][0]["status"], "empty")
        self.assertEqual(data["feedback"][0]["id"], 77)
        self.assertTrue(data["roster"][0]["different"])
        self.assertTrue(data["calendar"][0]["recovery"])
        self.assertNotIn(MAIL["body"], json.dumps(data, ensure_ascii=False))
        players = PREP["get_squad"]["players"]
        duplicate = dict(
            PREP,
            get_squad=dict(
                PREP["get_squad"], players=[*players, [78, *players[0][1:]]]
            ),
        )
        c.training_lines(duplicate, messages, DAY, snapshot=data)
        self.assertIsNone(data["feedback"][0]["id"])
        self.assertEqual(data["feedback"][0]["status"], "unmatched")
        c.training_lines({}, messages, DAY, snapshot=data)
        self.assertEqual(data["roster"], [])
        self.assertEqual(data["feedback"][0]["status"], "unmatched")

    def test_scope_rewind_mail_dedup_and_incremental_import(self):
        src = sqlite3.connect(":memory:")
        self.addCleanup(src.close)
        src.row_factory = sqlite3.Row
        src.execute(
            "CREATE TABLE messages(id INTEGER PRIMARY KEY,session_id,role,tool_name,timestamp,content)"
        )

        def add(name, payload, session="s"):
            src.execute(
                "INSERT INTO messages VALUES(NULL,?,'tool',?,1,?)",
                (
                    session,
                    "mcp__fm27__" + name,
                    json.dumps({"result": json.dumps(payload)}),
                ),
            )

        add("get_status", FLOW)
        add("get_inbox", {"data": MAIL}, "other")
        add("get_inbox", {"data": MAIL})
        training_receipts(self.db, src, 0, 3)
        add("get_inbox", {"data": MAIL})
        add("get_game_flow_state", {"data": dict(FLOW, saveBranchKey="b")})
        add("get_inbox", {"data": dict(MAIL, messageId="2")})
        training_receipts(self.db, src, 0, 6)
        training_receipts(self.db, src, 0, 6)
        self.assertEqual(
            self.db.execute("SELECT count(*) FROM packets").fetchone()[0], 2
        )
        self.assertIn("匹配 1 封反馈", c.build(self.db, STATE))
        self.db.execute(
            "INSERT INTO packets VALUES('w','2026',?,'a','测试队','','rewind','{}')",
            (DAY,),
        )
        data = {}
        self.assertNotIn("球员甲", c.build(self.db, STATE, data))
        self.assertEqual(data["feedback"], [])

    def test_official_current_league_only(self):
        standing = {
            "standing": "联赛 · 17",
            "leagueTable": [
                {"team": "测试队", "position": 17, "points": 9, "played": 1}
            ],
        }
        self.db.execute(
            "INSERT INTO packets VALUES('s','2026',?,'a','测试队','','standing',?)",
            (DAY, json.dumps(standing)),
        )
        for i, (branch, official, day, competition) in enumerate(
            [
                ("a", 1, DAY, "联赛"),
                ("b", 1, DAY, "联赛"),
                ("a", 1, "2031-01-12", "联赛"),
                ("a", 0, DAY, "联赛"),
                ("a", 1, DAY, "杯赛"),
                ("a", 1, "2030-03-01", "联赛"),
            ]
        ):
            match = dict(
                MATCH,
                matchDate=day,
                dataHubSummary=dict(MATCH["dataHubSummary"], Competition=competition),
            )
            self.db.execute(
                "INSERT INTO matches VALUES(?,?,?,'测试队',?,'2026',?,?)",
                (str(i), str(i), branch, day, official, json.dumps({"match": match})),
            )
        data = {}
        brief = c.build(self.db, STATE, data)
        self.assertEqual(len(data["games"]), 1)
        self.assertEqual(data["games"][0]["attempt"], "0")
        self.assertIsNone(data["games"][0]["goals"])
        self.assertEqual(data, json.loads(json.dumps(data)))
        c.build(self.db, {}, data)
        self.assertEqual(data, {})
        self.assertIn("客场1场", brief)
        self.assertIn("共1场", brief)
        self.assertNotIn("降级区", brief)

    def test_private_depth_review_and_preparation_must_match(self):
        for i, (tool, d) in enumerate(PREP.items()):
            body = json.dumps({"tool": tool, "token": "v", **d})
            self.db.execute(
                "INSERT INTO packets VALUES(?,?,?,'a','测试队','','preparation',?)",
                (str(i), "2026", DAY, body),
            )
        player = {"id": 77, "name": "球员甲", "positionalAbilities": {"DM": "10"}}
        self.db.execute(
            "INSERT INTO packets VALUES('p','2025',?,'a','测试队','','player',?)",
            (DAY, json.dumps(player)),
        )
        self.assertIn("球员甲 10/20", c.build(self.db, STATE))
        review = {
            "day": DAY,
            "branch": "a",
            "club": "测试队",
            "people": {"77": dict(player, positionalAbilities={"DM": "12"})},
        }
        self.db.execute(
            "INSERT INTO meta VALUES('squad_review',?)", (json.dumps(review),)
        )
        self.assertIn("球员甲 12/20", c.build(self.db, STATE))
        self.db.execute(
            "UPDATE meta SET value=? WHERE name='squad_review'",
            (json.dumps(dict(review, branch="b")),),
        )
        self.assertIn("球员甲 10/20", c.build(self.db, STATE))
        self.db.execute(
            "INSERT INTO packets VALUES('t','2027',?,'a','测试队','','preparation',?)",
            (DAY, json.dumps({"tool": "get_training", "token": "new"})),
        )
        self.assertNotIn("球员甲 10/20", c.build(self.db, STATE))

    def test_atomic_personal_file_guard(self):
        report = self.root / "COACHING.md"
        c.publish(self.root, dict(STATE, club="非本队"), c.HEADER)
        self.assertFalse(report.exists())
        c.publish(self.root, STATE, c.HEADER + " new")
        self.assertEqual(report.read_text(), c.HEADER + " new")
        report.write_text("私人笔记")
        c.publish(self.root, STATE, c.HEADER + " update")
        self.assertEqual(report.read_text(), "私人笔记")

    def test_one_failed_read_does_not_block_other_reads(self):
        flow = {"stateEpoch": "e", "data": FLOW}
        old = {
            "branch": "a",
            "day": DAY,
            "nextSchedule": 500,
            "confidenceDay": DAY,
            "nextConfidence": 500,
        }
        state, rows = sample(
            Mock(side_effect=[RuntimeError("busy"), flow]), old, "a", 100, flow
        )
        self.assertEqual(rows, [])
        state, rows = sample(
            Mock(side_effect=[{"data": PREP["get_squad"]}, flow]), state, "a", 101, flow
        )
        self.assertEqual(rows[0]["body"]["tool"], "get_squad")
        state, rows = sample(
            Mock(side_effect=[{"data": PREP["get_training"]}, flow]),
            state,
            "a",
            161,
            flow,
        )
        self.assertEqual(rows[0]["body"]["tool"], "get_training")

    def test_idle_poll_bound_and_checked(self):
        flow = {"stateEpoch": "e", "data": FLOW}
        old = {
            "branch": "a",
            "day": DAY,
            "nextSchedule": 500,
            "confidenceDay": DAY,
            "nextConfidence": 500,
        }
        read = Mock(side_effect=[{"data": PREP["get_training"]}, flow])
        state, rows = sample(read, old, "a", 100, flow)
        self.assertEqual(read.call_count, 2)
        self.assertEqual(rows[0]["kind"], "preparation")
        self.assertEqual(rows[0]["body"]["tool"], "get_training")
        self.assertEqual(state["prepDone"], ["get_training"])
        changed = {"stateEpoch": "e", "data": dict(FLOW, currentDate="2031-01-12")}
        self.assertEqual(
            sample(
                Mock(side_effect=[{"data": PREP["get_squad"]}, changed]),
                state,
                "a",
                101,
                flow,
            ),
            (state, []),
        )
        other = {"stateEpoch": "e", "data": dict(FLOW, stage="PreMatchLineup")}
        self.assertEqual(
            sample(
                Mock(side_effect=[{"data": PREP["get_squad"]}, other]),
                state,
                "a",
                101,
                flow,
            ),
            (state, []),
        )
