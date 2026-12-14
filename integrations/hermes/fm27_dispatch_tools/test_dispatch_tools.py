"""Hermes request filtering with the production dispatcher's prompt and a disposable ledger."""

import copy
import importlib.util
import json
import sqlite3
import tempfile
import unittest
from pathlib import Path
from unittest.mock import Mock, patch

HERE = Path(__file__).resolve().parent


def load(name, path):
    spec = importlib.util.spec_from_file_location(name, path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


plugin = load("dispatch_tools", HERE / "__init__.py")
relay = load("dispatch_relay", HERE.parents[1] / "career-archive" / "relay.py")
ID = "fm27-site-" + "1a" * 16
TEXT = relay.prompt("2031-05-12", "test-branch", ["123456789a"], ID)


def tool(name):
    return {"type": "function", "function": {"name": name}}


class TestDispatchTools(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.home = Path(tmp.name) / "profiles" / "fm27"
        self.home.mkdir(parents=True)
        self.db = sqlite3.connect(self.home / "state.db")
        self.addCleanup(self.db.close)
        self.db.executescript("""
            CREATE TABLE sessions(id,chat_id,source,ended_at);
            INSERT INTO sessions VALUES ('current','owner','local',NULL),('other','guest','local',NULL);
            CREATE TABLE session_admissions(target_session_id,request_id,status,intent,payload_json);
        """)
        self.db.execute(
            "INSERT INTO session_admissions VALUES ('owner',?,'started','queue',?)",
            (ID, json.dumps({"text": TEXT})),
        )
        self.db.commit()
        self.keep = [tool("mcp__fm27__" + t) for t in sorted(relay.REQUIRED_FM_TOOLS)]
        self.keep += [
            tool(t)
            for t in (
                "mcp__gamepc__game_pc_status",
                "read_file",
                "write_file",
                "conduit_notify",
                "conduit_call_user",
                "work_future",
                "skill_view",
                "memory",
            )
        ]
        self.keep.append({"type": "custom", "name": "conduit_show"})
        self.request = {
            "model": "deepseek-flash",
            "messages": [
                {"role": "system", "content": "test"},
                {"role": "user", "content": TEXT + "\n<runtime-context>"},
                {"role": "assistant", "content": "checking"},
                {"role": "tool", "content": "data"},
            ],
            "tools": [tool(t) for t in sorted(plugin.OMIT)] + self.keep,
        }

    def run_filter(self, sid="current"):
        return plugin.filter_request(self.home, request=self.request, session_id=sid)

    def test_active_dispatch_only_changes_outbound_tools_and_preserves_order(self):
        original = copy.deepcopy(self.request)
        self.assertEqual(len(plugin.OMIT), 25)
        for _ in range(2):
            self.assertEqual(
                self.run_filter()["request"], {**original, "tools": self.keep}
            )
        self.assertEqual(self.request, original)
        self.assertIsNone(self.run_filter("other"))
        self.assertIsNone(self.run_filter("unknown"))
        self.request["messages"].append({"role": "user", "content": "请展示地图"})
        self.assertIsNone(self.run_filter())

    def test_no_matching_admission_or_inactive_or_steered(self):
        for field, value in (
            ("status", "queued"),
            ("status", "terminal"),
            ("status", "unknown"),
            ("intent", "steer"),
            ("intent", "redirect"),
            ("request_id", ID + "0"),
            ("payload_json", json.dumps({"text": TEXT + "changed"})),
            ("payload_json", "bad"),
        ):
            with self.subTest(field=field, value=value):
                self.db.execute(
                    "UPDATE session_admissions SET " + field + "=?", (value,)
                )
                self.db.commit()
                self.assertIsNone(self.run_filter())
                self.db.execute(
                    "UPDATE session_admissions SET status='started',intent='queue',request_id=?,payload_json=?",
                    (ID, json.dumps({"text": TEXT})),
                )
                self.db.commit()
        self.db.execute("UPDATE sessions SET ended_at=1")
        self.db.commit()
        self.assertIsNone(self.run_filter())

    def test_manual_or_unavailable_ledger_or_named_tool_unchanged(self):
        msg = self.request["messages"][1]
        for text in ("hello", TEXT.replace("1a" * 16, "2b" * 16), TEXT[:-12], None, []):
            msg["content"] = text
            self.assertIsNone(self.run_filter())
        msg["content"] = TEXT
        self.request["tool_choice"] = tool("conduit_show")
        self.assertIsNone(self.run_filter())
        self.request.pop("tool_choice")
        self.assertIsNotNone(self.run_filter())
        self.db.execute("DROP TABLE session_admissions")
        self.assertIsNone(self.run_filter())
        self.home = self.home.parent
        self.assertIsNone(self.run_filter())
        self.assertFalse((self.home / "state.db").exists())

    def test_registration_is_profile_local(self):
        ctx = Mock()
        constants = Mock()
        with patch.dict("sys.modules", {"hermes_constants": constants}):
            for home in (self.home.parent / "other", self.home.parent.parent / "fm27"):
                constants.get_hermes_home.return_value = home
                plugin.register(ctx)
                ctx.register_middleware.assert_not_called()
            constants.get_hermes_home.return_value = self.home
            plugin.register(ctx)
            kind, callback = ctx.register_middleware.call_args.args
            self.assertEqual(kind, "llm_request")
            self.assertEqual(
                callback(request=self.request, session_id="current"), self.run_filter()
            )
