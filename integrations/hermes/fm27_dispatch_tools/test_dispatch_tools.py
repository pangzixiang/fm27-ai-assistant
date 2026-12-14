"""Hermes request filtering with the production dispatcher's prompt and a disposable ledger."""

import asyncio
import copy
import importlib.util
import json
import sqlite3
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import AsyncMock, Mock, patch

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
                ctx.register_rpc.assert_not_called()
            constants.get_hermes_home.return_value = self.home
            plugin.register(ctx)
            self.assertEqual(ctx.register_rpc.call_args.args[0], "check_connection")
            kind, callback = ctx.register_middleware.call_args.args
            self.assertEqual(kind, "llm_request")
            self.assertEqual(
                callback(request=self.request, session_id="current"), self.run_filter()
            )


class OwnerTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.home = Path(tmp.name)
        self.db = sqlite3.connect(self.home / "state.db")
        self.addCleanup(self.db.close)
        self.db.executescript("""
            CREATE TABLE sessions(id PRIMARY KEY,chat_id,source,created_source,ended_at,end_reason,archived DEFAULT 0);
            INSERT INTO sessions VALUES ('turn','owner','local','desktop',NULL,NULL,0);
            CREATE TABLE state_meta(key PRIMARY KEY,value);
            INSERT INTO state_meta VALUES ('gateway.local_policy.v1:owner',
                '{"session_id":"owner","entry":{"session_id":"turn","suspended":false}}');
            CREATE TABLE session_admissions(seq,target_session_id,status,outcome);
            INSERT INTO session_admissions VALUES(7,'owner','terminal','completed');
        """)

    def allowed(self, source=7):
        self.db.commit()
        return plugin.idle_owner(self.home, "owner", source)

    def test_cursor_and_all_active_turns(self):
        self.assertTrue(self.allowed())
        self.assertFalse(self.allowed(6))
        self.assertFalse(plugin.idle_owner(self.home, "guest", 7))
        self.db.execute("UPDATE sessions SET source='gui'")
        self.assertTrue(self.allowed())
        self.db.execute("UPDATE sessions SET created_source='other'")
        self.assertFalse(self.allowed())
        self.db.execute("UPDATE sessions SET source='local'")
        self.db.execute("UPDATE session_admissions SET status='started'")
        self.assertFalse(self.allowed())
        self.db.execute("UPDATE session_admissions SET status='terminal'")
        self.db.execute(
            "INSERT INTO session_admissions VALUES(8,'guest','started',NULL)"
        )
        self.assertFalse(self.allowed())
        self.db.execute("UPDATE session_admissions SET status='terminal'")
        self.db.execute(
            "INSERT INTO session_admissions VALUES(9,'owner','terminal','failed')"
        )
        self.assertFalse(self.allowed())
        self.assertFalse(self.allowed(9))

    def test_orphaned_viewer_can_preflight_before_and_after_reset(self):
        for reason in ("ws_orphan_reap", "startup_orphan_reap"):
            self.db.execute("UPDATE sessions SET ended_at=10,end_reason=?", (reason,))
            self.assertTrue(self.allowed())
            self.assertFalse(self.allowed(6))
            self.assertEqual(
                self.db.execute("SELECT ended_at,end_reason FROM sessions").fetchone(),
                (10, reason),
            )
        self.db.executescript("""
            UPDATE sessions SET end_reason='session_reset';
            INSERT INTO sessions VALUES ('next','owner','local','desktop',NULL,NULL,0);
            UPDATE state_meta SET value=json_set(value,'$.entry.session_id','next');
        """)
        self.assertTrue(self.allowed())

    def test_stale_open_or_orphaned_history_cannot_authorize_current_target(self):
        self.db.executescript("""
            INSERT INTO sessions VALUES ('older','owner','local','desktop',12,'ws_orphan_reap',0);
            INSERT INTO sessions VALUES ('other','owner','local','desktop',NULL,NULL,0);
        """)
        for reason in (
            "session_reset",
            "compression",
            "user_close",
            "superseded_by_resume",
            None,
        ):
            with self.subTest(reason=reason):
                self.db.execute(
                    "UPDATE sessions SET ended_at=20,end_reason=? WHERE id='turn'",
                    (reason,),
                )
                self.assertFalse(self.allowed())
        self.db.execute(
            "UPDATE sessions SET end_reason='ws_orphan_reap',archived=1 WHERE id='turn'"
        )
        self.assertFalse(self.allowed())
        self.db.execute(
            "UPDATE sessions SET archived=0,chat_id='guest' WHERE id='turn'"
        )
        self.assertFalse(self.allowed())

    def test_invalid_or_suspended_binding_never_allows_wake(self):
        for value in (
            "invalid",
            "{}",
            '{"session_id":"owner","entry":{"session_id":"missing","suspended":false}}',
            '{"session_id":"guest","entry":{"session_id":"turn","suspended":false}}',
            '{"session_id":"owner","entry":{"session_id":"turn","suspended":true}}',
        ):
            with self.subTest(value=value):
                self.db.execute("UPDATE state_meta SET value=?", (value,))
                self.assertFalse(self.allowed())
        self.db.execute("DELETE FROM state_meta")
        self.assertFalse(self.allowed())


class TransportTests(unittest.IsolatedAsyncioTestCase):
    def setUp(self):
        self.server = SimpleNamespace(
            session=object(),
            _ready=asyncio.Event(),
            _reconnect_event=asyncio.Event(),
            _shutdown_event=asyncio.Event(),
            _rpc_lock=asyncio.Lock(),
            _inflight_tasks=set(),
            _config={"protocol": "handshake"},
            _is_http=lambda: True,
            _sse_fallback=False,
            _in_connect_attempt=False,
            _keepalive_probe=AsyncMock(),
        )
        self.server._ready.set()
        self.lookup = Mock(return_value=self.server)
        self.allow = Mock(return_value=True)

    async def run_check(self):
        return await plugin.probe_transport(self.lookup, self.allow)

    async def test_live_probe_does_not_signal_or_reauthorize(self):
        self.assertEqual(await self.run_check(), "ready")
        self.server._keepalive_probe.assert_awaited_once_with()
        self.assertFalse(self.server._reconnect_event.is_set())
        self.allow.assert_not_called()

    async def test_idle_stale_transport_signalled_once_unless_probe_only(self):
        self.server._keepalive_probe.side_effect = ConnectionError()
        self.allow.return_value = False
        self.assertEqual(await self.run_check(), "waiting")
        self.assertFalse(self.server._reconnect_event.is_set())
        self.allow.return_value = True
        self.assertEqual(await self.run_check(), "reconnecting")
        self.assertTrue(self.server._reconnect_event.is_set())
        self.assertEqual(await self.run_check(), "waiting")
        self.assertEqual(self.server._keepalive_probe.await_count, 2)

    async def test_busy_or_wrong_connections_are_not_probed(self):
        async with self.server._rpc_lock:
            self.assertEqual(await self.run_check(), "waiting")
        self.server._inflight_tasks.add(asyncio.current_task())
        self.assertEqual(await self.run_check(), "waiting")
        self.server._inflight_tasks.clear()
        self.server._config["protocol"] = "auto"
        self.assertEqual(await self.run_check(), "waiting")
        self.server._config["protocol"] = "handshake"
        self.server._shutdown_event.set()
        self.assertEqual(await self.run_check(), "waiting")
        self.lookup.return_value = None
        self.assertEqual(await self.run_check(), "waiting")
        self.server._keepalive_probe.assert_not_awaited()
        self.assertFalse(self.server._reconnect_event.is_set())

    async def test_replacement_during_check_cannot_inherit_success_or_reconnect(self):
        def change_session():
            self.server.session = object()

        self.server._keepalive_probe.side_effect = change_session
        self.assertEqual(await self.run_check(), "waiting")
        self.server._keepalive_probe.side_effect = ConnectionError()

        def replace_server(exc):
            self.lookup.return_value = object()
            return True

        self.allow.side_effect = replace_server
        self.assertEqual(await self.run_check(), "waiting")
        self.assertFalse(self.server._reconnect_event.is_set())
