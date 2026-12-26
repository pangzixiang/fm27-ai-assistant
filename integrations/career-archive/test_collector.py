import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock

from archive import connect, initialize, key
from collector import CURSOR, MCP, PREPARATION, academy, roster, sample, save


class PassiveReadTest(unittest.TestCase):
    def test_only_schedule_gets_a_longer_table_read_timeout(self):
        client = MCP("http://localhost/mcp")
        client.http.open = Mock(side_effect=TimeoutError)
        for name, seconds in (("get_schedule_and_standings", 75), ("get_status", 18)):
            with self.assertRaises(TimeoutError):
                client.rpc("tools/call", {"name": name})
            self.assertEqual(client.http.open.call_args.kwargs["timeout"], seconds)

    def test_passive_switch_and_forward_cursor_are_forced(self):
        client = MCP("unused")
        client.session = "test"
        client.schemas = {
            "get_club_management": {"allow_navigation": {}},
            "get_training": {"allow_navigation": {}},
            "wait_for_match_event": {"history_mode": {}},
        }
        client.rpc = Mock(return_value={"structuredContent": {"ok": True}})
        args = {"section": "board_and_vision", "allow_navigation": True}
        client.read("get_club_management", args)
        self.assertTrue(args["allow_navigation"])
        self.assertFalse(client.rpc.call_args.args[1]["arguments"]["allow_navigation"])
        client.read("get_training", {"section": "mentoring"})
        self.assertEqual(
            client.rpc.call_args.args[1]["arguments"],
            {"section": "mentoring", "allow_navigation": False},
        )
        client.read("wait_for_match_event", {"timeout_seconds": 0})
        self.assertEqual(
            client.rpc.call_args.args[1]["arguments"]["history_mode"], "incremental"
        )

    def test_competition_table_support_is_negotiated_separately(self):
        client = MCP("unused")
        client.session = "test"
        client.rpc = Mock(return_value={"structuredContent": {"ok": True}})
        tool = "get_schedule_and_standings"
        args = {"include_league_table": True, "include_competition_tables": True}
        for supported in [[], ["include_league_table"], list(args)]:
            client.schemas = {tool: dict.fromkeys(supported)}
            client.read(tool, args)
            self.assertEqual(client.rpc.call_args.args[1]["arguments"], dict.fromkeys(supported, True))

    def test_older_mcp_skips_reads_that_can_move_the_ui(self):
        client = MCP("unused")
        client.session = "test"
        client.schemas = {}
        client.rpc = Mock()
        for name, args in [
            ("get_player_detail", {"player_id": 1}),
            ("get_training", {"section": "mentoring"}),
            ("get_transfers_and_contracts", {"section": "offers"}),
            ("get_club_management", {"section": "board_and_vision"}),
            ("get_inbox", {"mode": "message", "message_id": "1"}),
        ]:
            self.assertEqual(client.read(name, args), {"data": {}})
        client.rpc.assert_not_called()

    def test_source_truncation_invalidates_entire_roster(self):
        with self.assertRaisesRegex(ValueError, "Incomplete FM27 roster"):
            roster(Mock(return_value={"data": {"squadTruncated": True}}), "all")


class PullTest(unittest.TestCase):
    def setUp(self):
        self.flow = {
            "stateEpoch": "epoch",
            "data": {
                "isLoaded": True,
                "isDuringMatch": True,
                "saveBranchKey": "career-1",
                "matchId": "fixture",
                "clubName": "team",
                "currentDate": "2030-01-02",
            },
        }
        self.state = {
            "branch": "career-1",
            "epoch": "epoch",
            "live": True,
            "fixture": "fixture",
            "day": "2030-01-02",
            "attempt": "existing",
            "cursor": 7,
            "lastLive": "31|1|0|1|",
        }
        self.tools = {
            "get_game_flow_state": self.flow,
            "wait_for_match_event": {
                "events": [{"matchId": "fixture", "seq": 8}],
                "cursorSeq": 8,
            },
            "get_live_match_state": {
                "data": {
                    "isDuringMatch": True,
                    "matchId": "fixture",
                    "minute": 31,
                    "homeScore": 1,
                    "awayScore": 0,
                    "activeTacticSlot": 1,
                }
            },
        }

    def test_resume_windows_cursor_in_match(self):
        def read(name, args=None):
            if name == "wait_for_match_event":
                self.assertEqual(args["since_seq"], 7)
                self.assertEqual(args["timeout_seconds"], 0)
            return self.tools[name]

        state, packets = sample(read, self.state, "career-", 100)
        self.assertEqual([p["kind"] for p in packets], ["events"])
        self.assertEqual(packets[0]["attempt"], "existing")
        self.assertEqual(state["cursor"], 8)
        self.assertEqual(self.state["cursor"], 7)

    def test_reload_during_sample(self):
        other = dict(self.flow, stateEpoch="other")
        read = Mock(
            side_effect=[
                self.flow,
                self.tools["wait_for_match_event"],
                self.tools["get_live_match_state"],
                other,
            ]
        )
        self.assertEqual(sample(read, self.state, "career-", 100), (self.state, []))

    def test_standings_update_on_same_game_date(self):
        self.flow["data"].update(isDuringMatch=False, matchId=None)
        self.state.update(live=False, anchored=True)
        schedule = {
            "leagueStandingSummary": "联赛 · 2",
            "leagueTable": [
                {"position": 1, "team": "对手", "points": 3},
                {"position": 2, "team": "team", "points": 1},
            ],
        }

        def read(name, args=None):
            if name == "get_schedule_and_standings":
                self.assertTrue(args["include_league_table"])
                return {"data": schedule}
            return self.flow

        state, packets = sample(read, self.state, "career-", 100)
        self.assertEqual([p["kind"] for p in packets], ["standing"])
        self.assertEqual(sample(read, state, "career-", 140)[1], [])
        schedule["leagueTable"][0]["points"] = 6
        self.assertEqual(
            sample(read, state, "career-", 180)[1][0]["body"]["leagueTable"][0][
                "points"
            ],
            6,
        )

    def test_native_rankings_survive_missing_polls_and_update_on_the_same_day(self):
        self.flow["data"].update(isDuringMatch=False, matchId=None)
        self.state.update(live=False, anchored=True)
        a = {"position": 1, "team": "team", "points": 3, "played": 1}
        b = {"position": 2, "team": "B", "points": 0, "played": 1}
        table = {"competition": "欧冠联赛", "rows": [a, b]}
        schedule = {"leagueStandingSummary": "意甲 · 2", "competitionTables": [
            table, dict(table, competition="意甲"),
            dict(table, rows=[a]), dict(table, rows=[a, a]),
            dict(table, rows=[dict(a, team="foreign"), b]),
            dict(table, rows=[a, dict(b, position=3)]),
        ]}

        def read(name, args=None):
            if name == "get_schedule_and_standings":
                self.assertTrue(args["include_competition_tables"])
                return {"data": schedule}
            return self.flow

        state, packets = sample(read, self.state, "career-", 100)
        self.assertEqual([p["kind"] for p in packets], ["standing", "competition_table"])
        self.assertEqual(packets[-1]["body"], table)
        schedule["competitionTables"] = []
        state, packets = sample(read, state, "career-", 140)
        self.assertEqual(packets, [])
        schedule["competitionTables"] = [table]
        self.assertEqual(sample(read, state, "career-", 180)[1], [])
        b.update(points=1, played=2)
        state, packets = sample(read, state, "career-", 220)
        self.assertEqual([p["kind"] for p in packets], ["competition_table"])
        self.flow["data"]["currentDate"] = "2030-01-01"
        _, packets = sample(read, state, "career-", 260)
        self.assertEqual([p["kind"] for p in packets], ["rewind", "standing", "competition_table"])

    def test_cup_draw_and_reschedule_without_rank_change(self):
        self.flow["data"].update(isDuringMatch=False, matchId=None)
        self.state.update(live=False, anchored=True)
        fixtures = [{"date": "2030-01-05", "sessionName": "team vs X (联赛)"}]

        def read(name, args=None):
            if name == "get_schedule_and_standings":
                self.assertEqual(args["future_count"], 20)
                return {"data": {"upcomingFixtures": list(fixtures)}}
            return self.flow

        state, _ = sample(read, self.state, "career-", 100)
        fixtures.append({"date": "2030-01-09", "sessionName": "team vs Y (足总杯)"})
        state, packets = sample(read, state, "career-", 140)
        self.assertEqual([p["kind"] for p in packets], ["standing"])
        self.assertEqual(packets[0]["body"]["upcoming"], fixtures)
        self.assertEqual(sample(read, state, "career-", 180)[1], [])
        fixtures.pop()
        _, packets = sample(read, state, "career-", 220)
        self.assertEqual(packets[0]["body"]["upcoming"], fixtures)

    def test_club_confidence_is_checked_against_the_same_save(self):
        flow = dict(self.flow, data=dict(self.flow["data"], isDuringMatch=False))
        state = dict(self.state, live=False, nextSchedule=500)
        feedback = {"BoardConfidenceOverallString": "满意", "JobSecurityStatus": "稳定"}
        read = Mock(side_effect=[flow, {"data": feedback}, flow])
        new, packets = sample(read, state, "career-", 100)
        read.assert_any_call("get_club_management", {"section": "confidence"})
        self.assertEqual([p["kind"] for p in packets], ["confidence"])
        self.assertEqual(packets[0]["body"], feedback)
        self.assertEqual(new["confidenceDay"], state["day"])
        other = dict(flow, data=dict(flow["data"], clubName="other"))
        read = Mock(side_effect=[flow, {"data": feedback}, other])
        self.assertEqual(sample(read, state, "career-", 100), (state, []))

    def test_noncareer_is_ignored(self):
        read = Mock(return_value=self.flow)
        self.assertEqual(sample(read, self.state, "other-", 100), (self.state, []))
        self.assertEqual(read.call_count, 1)

    def test_atomic_cursor(self):
        state, packets = sample(
            lambda name, args=None: self.tools[name], self.state, "career-", 100
        )
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "career.sqlite"
            initialize(path)
            with connect(path) as db:
                save(db, self.state, [])
            with self.assertRaises(ValueError), connect(path) as db:
                save(db, state, packets + [{}])
            with connect(path) as db:
                self.assertEqual(
                    db.execute("SELECT count(*) FROM packets").fetchone()[0], 0
                )
                self.assertEqual(
                    json.loads(
                        db.execute(
                            "SELECT value FROM meta WHERE name=?", (CURSOR,)
                        ).fetchone()[0]
                    ),
                    self.state,
                )


class MentoringTest(unittest.TestCase):
    def setUp(self):
        day = "2030-01-02"
        self.flow = {
            "isLoaded": True,
            "saveBranchKey": "career-1",
            "clubName": "team",
            "currentDate": day,
            "stage": "Daily",
            "isDuringMatch": False,
        }
        self.observation = {"data": self.flow, "stateEpoch": "e"}
        self.state = {
            "branch": "career-1",
            "epoch": "e",
            "day": day,
            "nextSchedule": 500,
            "confidenceDay": day,
            "nextConfidence": 500,
            "anchored": True,
            "prepToken": key(day, "team", "e", None),
            "prepDone": list(PREPARATION),
            "academyMonth": key("team", "2030-01", "e"),
            "academyRetry": {},
            "academyDone": {
                "youth": day,
                "reserves": day,
                "loans": day,
                "board": day,
                "staff": "2030-01-01",
                "mentors": "2030-01-01",
            },
        }
        self.group = {"name": "A", "members": [{"name": "甲", "playerId": 17}]}

    def test_daily_read_reuses_monthly_cursor_and_accepts_explicit_zero(self):
        for groups in [[], [self.group]]:
            read = Mock(side_effect=[{"data": {"groups": groups}}, self.observation])
            state, packets = sample(read, self.state, "career-", 100, self.observation)
            read.assert_any_call("get_training", {"section": "mentoring"})
            self.assertEqual(read.call_count, 2)
            self.assertEqual(
                [p["body"] for p in packets], [{"section": "mentors", "groups": groups}]
            )
            self.assertEqual(state["academyDone"]["mentors"], state["day"])
            self.assertEqual(state["academyDone"]["staff"], "2030-01-01")
            self.assertFalse(academy(read, state, self.flow, Mock(), 400))
            self.assertEqual(read.call_count, 2)

    def test_incomplete_groups_retry_without_overwriting_the_last_snapshot(self):
        for reply in [
            {"ok": False, "data": {"groups": []}},
            {"truncated": True, "data": {"groups": [self.group]}},
            {"data": {"error": "unavailable", "groups": []}},
            {"data": {}},
            {"data": {"groups": None}},
            {"data": {"groups": {}}},
            {"data": {"groups": [self.group, None]}},
            {"data": {"groups": [{"name": "A"}]}},
            {"data": {"groups": [{"name": "A", "members": []}]}},
            {"data": {"groups": [dict(self.group, members=[None])]}},
            {"data": {"groups": [dict(self.group, members=[{"name": "甲"}])]}},
            {"data": {"groups": [self.group, dict(self.group, name="B")]}},
        ]:
            with (
                self.subTest(reply=reply),
                self.assertLogs("collector", level="WARNING"),
            ):
                read = Mock(
                    side_effect=[reply, self.observation, {"data": {"groups": []}}]
                )
                state, packets = sample(
                    read, self.state, "career-", 100, self.observation
                )
                self.assertFalse(packets)
                self.assertEqual(state["academyDone"]["mentors"], "2030-01-01")
                self.assertFalse(academy(read, state, self.flow, Mock(), 279))
                self.assertTrue(academy(read, state, self.flow, Mock(), 280))
                self.assertEqual(state["academyDone"]["mentors"], state["day"])

    def test_discard_if_dialog_opens_or_scope_changes_during_read(self):
        for change in [
            {"activeDialog": "d"},
            {"activeConversationType": "talk"},
            {"isProcessing": True},
            {"isSaving": True},
            {"stage": "MatchDay"},
            {"clubName": "other"},
            {"currentDate": "2030-01-03"},
            {"saveBranchKey": "career-2"},
        ]:
            check = dict(self.observation, data=dict(self.flow, **change))
            read = Mock(side_effect=[{"data": {"groups": []}}, check])
            self.assertEqual(
                sample(read, self.state, "career-", 100, self.observation),
                (self.state, []),
            )

    def test_new_day_clears_failed_read_backoff_and_rewind_resets_coverage(self):
        self.state["academyRetry"]["mentors"] = 280
        self.flow["currentDate"] = "2030-01-03"
        read = Mock(side_effect=[{"data": {}}, self.observation])
        state, _ = sample(read, self.state, "career-", 101, self.observation)
        self.assertNotIn("mentors", state["academyRetry"])
        self.flow["currentDate"] = "2030-01-01"
        read = Mock(side_effect=[{"data": {}}, self.observation])
        state, packets = sample(read, state, "career-", 102, self.observation)
        self.assertEqual(packets[0]["kind"], "rewind")
        squad = {"data": {"players": [], "total": 0, "fields": "id,name"}}
        read = Mock(
            side_effect=[
                squad,
                squad,
                {"data": {"playersOutOnLoan": []}},
                {"data": {"groups": []}},
            ]
        )
        record = Mock()
        for tick in range(4):
            self.assertTrue(academy(read, state, self.flow, record, 103 + tick))
        self.assertEqual(record.call_args.args[1], {"section": "mentors", "groups": []})

    def test_preparation_precedes_mentoring_and_board_retry_uses_one_idle_poll(self):
        self.state["prepDone"].remove("get_training")
        read = Mock(side_effect=[{"data": {"weeklySchedule": [1]}}, self.observation])
        state, packets = sample(read, self.state, "career-", 100, self.observation)
        self.assertEqual(packets[0]["kind"], "preparation")
        state["academyDone"]["mentors"] = state["day"]
        del state["academyDone"]["board"]
        read = Mock(side_effect=[{"data": {}}, self.observation])
        state, packets = sample(read, state, "career-", 101, self.observation)
        self.assertEqual(read.call_count, 2)
        self.assertFalse(packets)
        self.assertEqual(state["academyRetry"]["board"], 281)
