import json
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock

from archive import connect, initialize
from collector import CURSOR, sample, save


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
