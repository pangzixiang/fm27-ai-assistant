import json
import sqlite3
import tempfile
import unittest
from contextlib import closing
from pathlib import Path

import academy
from archive import connect, enroll, ingest, initialize
from import_hermes import stamp, tool_rows


class MentoringImportTest(unittest.TestCase):
    def setUp(self):
        root = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.source = root / "state.db"
        self.src = self.enterContext(closing(sqlite3.connect(self.source)))
        self.src.execute("""CREATE TABLE messages(
            id INTEGER PRIMARY KEY, session_id, role, tool_name,
            tool_call_id, timestamp, content, tool_calls)""")
        path = root / "archive.db"
        initialize(path)
        self.db = self.enterContext(connect(path))
        enroll(self.db, "main", "Roma")
        self.tick = 100
        self.scope = {"branch": "main", "club": "Roma", "day": "2035-01-20"}
        self.flow = {
            "isLoaded": True,
            "saveBranchKey": "main",
            "clubName": "Roma",
            "currentDate": self.scope["day"],
            "isDuringMatch": False,
        }
        self.group = {
            "index": 0,
            "name": "A",
            "members": [{"name": "甲", "playerId": 17, "personality": "职业"}],
        }
        self.result = {"ok": True, "data": {"groups": [self.group]}}

    def call(self, name, args, session="s"):
        self.tick += 1
        identifier = str(self.tick)
        fn = {"name": "mcp__fm27__" + name, "arguments": json.dumps(args)}
        calls = json.dumps([{"id": identifier, "function": fn}])
        self.src.execute(
            "INSERT INTO messages VALUES(NULL,?,'assistant',NULL,NULL,?,NULL,?)",
            (session, self.tick, calls),
        )
        return identifier

    def reply(self, name, out, identifier="", session="s"):
        self.tick += 1
        self.src.execute(
            "INSERT INTO messages VALUES(NULL,?,'tool',?,?,?,?,NULL)",
            (session, "mcp__fm27__" + name, identifier, self.tick, json.dumps(out)),
        )

    def observe(self, out=None, session="s"):
        call = self.call("get_training", {"section": "mentoring"}, session)
        self.reply("get_training", self.result if out is None else out, call, session)

    def history(self):
        self.src.commit()
        tool_rows(self.db, self.source, 0)
        history, _ = academy.read_history(self.db, self.scope)
        return [body["groups"] for _, body in history["mentors"]]

    def test_same_day_readback_supersedes_empty_poll_across_imports(self):
        ingest(
            self.db,
            {
                **self.scope,
                "id": "poll",
                "at": stamp(99),
                "kind": "academy",
                "body": {"section": "mentors", "groups": []},
            },
        )
        self.reply("get_game_flow_state", {"ok": True, "data": self.flow})
        identifier = self.call("get_training", {"section": "mentoring"})
        self.assertEqual(self.history(), [[]])
        member = dict(self.group["members"][0], other="ignore")
        group = dict(self.group, members=[member], extra="ignore")
        self.reply(
            "get_training", {"ok": True, "data": {"groups": [group]}}, identifier
        )
        for _ in range(2):
            self.assertEqual(self.history(), [[], [self.group]])
        self.observe({"ok": True, "data": {"groups": []}})
        self.assertEqual(self.history(), [[], [self.group], []])

    def test_only_explicit_successful_paired_reads_are_evidence(self):
        self.reply("get_status", self.flow)
        self.reply("get_training", self.result)
        other = self.call("get_training", {"section": "overview"})
        self.reply("get_training", self.result, other)
        for reply in [
            {},
            {"data": {"groups": []}},
            dict(self.result, ok=False),
            dict(self.result, transient=True),
            dict(self.result, truncated=True),
            dict(self.result, cached=True),
            {"ok": True, "data": {"groups": [None]}},
        ]:
            self.observe(reply)
        self.assertEqual(self.history(), [])
        self.observe()
        self.assertEqual(self.history(), [[self.group]])

    def test_only_single_wrapped_training_calls_have_unambiguous_receipts(self):
        self.reply("get_status", self.flow)
        inner = {
            "name": "mcp__fm27__get_training",
            "arguments": {"section": "mentoring"},
        }
        for calls in [[inner, inner], [inner]]:
            self.tick += 1
            call = {"name": "tool_call", "arguments": json.dumps({"calls": calls})}
            args = json.dumps([{"id": "wrapped", "function": call}])
            self.src.execute(
                "INSERT INTO messages VALUES(NULL,'s','assistant',NULL,NULL,?,NULL,?)",
                (self.tick, args),
            )
            self.reply("get_training", self.result, "wrapped")
            self.assertEqual(self.history(), [[self.group]] if len(calls) == 1 else [])

    def test_ignore_conflicting_dates_and_clubs_in_the_replies(self):
        for change in [
            {"saveBranchKey": "copy"},
            {"clubName": "other"},
            {"currentDate": "2035-01-21"},
        ]:
            self.reply("get_status", self.flow)
            self.observe(dict(self.result, data=dict(self.result["data"], **change)))
        self.assertEqual(self.history(), [])

    def test_no_scope_leak_on_load_advance_or_mismatched_club(self):
        self.reply("get_status", self.flow)
        self.observe(session="other")
        for tool, out in [
            ("get_status", dict(self.flow, isLoaded=False)),
            ("get_status", dict(self.flow, clubName="other")),
            ("get_game_flow_state", {"data": dict(self.flow, saveBranchKey="test")}),
            (
                "get_game_flow_state",
                {"data": dict(self.flow, currentDate="2035-02-30")},
            ),
            ("get_game_flow_state", {"data": dict(self.flow, isProcessing=True)}),
            ("get_game_flow_state", {"data": {"isLoaded": True}}),
            ("advance_game", {"status": "Applied"}),
            ("advance_game", {"flowState": self.flow, "flowStateNeedsRefresh": True}),
            ("manage_save_game", {"status": "Failed"}),
        ]:
            self.reply("get_status", self.flow)
            self.reply(tool, out)
            self.observe()
        self.assertEqual(self.history(), [])
        self.reply("advance_game", {"status": "Applied", "flowState": self.flow})
        self.observe()
        self.assertEqual(self.history(), [[self.group]])

    def test_rewind_invalidates_an_older_scope_even_on_the_same_day(self):
        self.reply("get_status", self.flow)
        ingest(
            self.db,
            {
                **self.scope,
                "id": "rewind",
                "at": stamp(self.tick + 1),
                "kind": "rewind",
                "body": {},
            },
        )
        self.observe()
        self.assertEqual(self.history(), [])
        self.reply("get_status", self.flow)
        self.observe()
        self.assertEqual(self.history(), [[self.group]])

    def test_store_training_arguments_without_treating_proposals_as_readbacks(self):
        self.reply("get_status", self.flow)
        args = {
            "operation": "mentoring",
            "sub_operation": "create",
            "player_1": "a",
            "player_2": "b",
            "player_3": "c",
            "group_name": "group",
            "expected_current": "before",
        }
        tool = "propose_training_change"
        identifier = self.call(tool, dict(args, extra="ignore"))
        self.reply(tool, {"status": "Applied", "proposalId": "p1"}, identifier)
        self.assertEqual(self.history(), [])
        row = self.db.execute(
            "SELECT body FROM packets WHERE kind='operation'"
        ).fetchone()
        self.assertEqual(json.loads(row[0])["arguments"], args)
