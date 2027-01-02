"""Native LOCAL reset is fenced separately from game admission."""

import unittest

import relay

CHECK = "plugin.fm27_dispatch_tools.check_connection"


class FakeClient:
    def __init__(self):
        self.calls = []
        self.drop_on_reset = False
        self.reload_error = False
        self.transport = ["ready", "ready"]
        self.view = {
            "info": {
                "tools": {"mcp-fm27": sorted(relay.REQUIRED_FM_TOOLS)},
                "mcp_servers": [
                    {"name": "fm27", "connected": True, "status": "connected"}
                ],
            },
            "session_id": "owner",
            "stored_session_id": "owner",
            "message_count": 464,
            "running": False,
            "revision": 400,
            "execution_generation": 376,
            "pending": [],
            "prompts": [],
            "open_requests": [],
        }
        self.verdict = None
        self.interrupt = None

    async def rpc(self, method, **params):
        self.calls.append((method, params))
        if method == "session.resume":
            return dict(self.view)
        if method == CHECK:
            result = self.transport.pop(0)
            if isinstance(result, Exception):
                raise result
            if self.interrupt == "during-check":
                self.verdict = "changed"
            return result
        if method == "reload.mcp":
            if self.reload_error:
                raise RuntimeError("mcp_servers_unavailable")
            return {"status": "reloaded"}
        if method == "session.mutate":
            if self.drop_on_reset:
                self.view["info"] = {}
            if self.interrupt == "busy":
                self.verdict = "changed"
                raise ValueError("busy")
            if self.interrupt != "stale":
                self.view.update(message_count=0, revision=401)
            if self.interrupt == "lost":
                raise TimeoutError
            self.verdict = None if self.interrupt == "stale" else self.interrupt
        if method == "prompt.submit":
            self.view["message_count"] = 1
            self.verdict = "accepted"


class ContextTests(unittest.IsolatedAsyncioTestCase):
    def setUp(self):
        self.c = FakeClient()
        self.job = {
            "request": "fm27-site-" + "a" * 32,
            "source": 443,
            "probe": False,
            "branch": "test-fm-" + "b" * 12,
            "day": "2032-08-01",
        }

    async def send(self):
        return await relay.deliver(self.c, "owner", self.job, lambda: self.c.verdict)

    def calls(self, name):
        return [p for m, p in self.c.calls if m == name]

    async def test_small_and_large_turns_start_fresh_same_owner(self):
        self.c.view["message_count"] = 2
        self.assertEqual(await self.send(), "accepted")
        self.assertEqual(await self.send(), "accepted")
        (reset,) = self.calls("session.mutate")
        self.assertEqual(reset["operation"], "reset")
        self.assertEqual(
            (reset["expected_revision"], reset["expected_generation"]), (400, 376)
        )
        (submit,) = self.calls("prompt.submit")
        self.assertEqual(submit["session_id"], reset["session_id"])
        self.assertEqual(submit["submission_id"], self.job["request"])
        self.assertTrue(all(x["omit_messages"] for x in self.calls("session.resume")))

    async def test_fresh_and_reset_prompts_gate_kickoff_on_live_match_flow(self):
        for count in (0, 464):
            with self.subTest(message_count=count):
                self.c = FakeClient()
                self.c.view["message_count"] = count
                self.assertEqual(await self.send(), "accepted")
                (submit,) = self.calls("prompt.submit")
                text = submit["text"]
                self.assertIn("关闭「阵容选择」后先读 get_match_day_flow", text)
                self.assertIn("wait_for_state_change(until=match_ready)", text)
                self.assertIn(
                    "phase=KickOffReady 且 availableFlowActions 含 kick_off", text
                )
                self.assertIn("MatchHandover 先核分支", text)
                self.assertIn("Stale 或冲突先重读核实", text)
                self.assertIn("propose_batch 仅最外层传", text)
                self.assertIn("get_tactics 概览用 section=overview", text)
                self.assertIn("先无筛选查 contract_negotiation", text)
                self.assertIn("navigate_to_screen(screen=inbox)，等 pageReady", text)
                self.assertIn("建议约定是承诺协商", text)
                self.assertIn("勿走 respond_conversation", text)
                self.assertIn(
                    "respond_conversation 返回 submitted=true 且 Unverified，立即停写",
                    text,
                )
                self.assertIn(
                    "即使态度、对话编号和选项序号都变，也禁止换号重答或改选", text
                )
                self.assertIn(
                    "依次单独读 get_active_conversation 和 get_screen_snapshot(section=text,limit=60)，"
                    "再按原请求 report_issue 并暂停",
                    text,
                )
                self.assertIn("旧版追问五步仅供历史审计", text)
                self.assertNotIn("才按新题决策", text)

    async def test_ambiguous_reset_read_back_before_retry(self):
        self.c.interrupt = "lost"
        self.assertEqual(await self.send(), "context")
        self.assertFalse(self.calls("prompt.submit"))
        self.assertEqual(await self.send(), "accepted")
        self.assertEqual(len(self.calls("session.mutate")), 1)

    async def test_player_or_competing_delivery_during_reset(self):
        for interrupt, expected in [
            ("busy", "changed"),
            ("changed", "changed"),
            ("accepted", "accepted"),
            ("stale", "context"),
        ]:
            self.c = FakeClient()
            self.c.interrupt = interrupt
            self.assertEqual(await self.send(), expected)
            self.assertFalse(self.calls("prompt.submit"))

    async def test_idle_probe_and_busy_chat_never_reset(self):
        self.job["probe"] = True
        self.assertEqual(await self.send(), "ready")
        self.job["probe"] = False
        for name in ("pending", "running", "open_requests", "prompts"):
            self.c.view[name] = True
            self.assertEqual(await self.send(), "changed")
            self.c.view[name] = False
        self.assertFalse(self.calls("session.mutate"))
        self.assertFalse(self.calls("prompt.submit"))

    async def test_missing_or_stale_game_session_never_consumes_a_turn(self):
        for case in ("offline", "gamepc", "hidden", "disabled", "missing", "malformed"):
            with self.subTest(case=case):
                self.c = FakeClient()
                info = self.c.view["info"]
                if case == "offline":
                    info["mcp_servers"][0].update(connected=False, status="failed")
                elif case == "gamepc":
                    info["tools"] = {"mcp-gamepc": ["mcp__gamepc__game_pc_status"]}
                elif case == "hidden":
                    info["tools"]["mcp-fm27"].remove("mcp__fm27__manage_save_game")
                elif case == "disabled":
                    info["mcp_servers"][0]["disabled"] = True
                elif case == "missing":
                    self.c.view.pop("info")
                else:
                    info["tools"]["mcp-fm27"] = [None, {}]
                self.assertEqual(await self.send(), "tools")
                self.assertEqual(len(self.calls("reload.mcp")), 1)
                self.assertFalse(self.calls("session.mutate"))
                self.assertFalse(self.calls("prompt.submit"))

    async def test_probe_busy_and_prior_admission_do_not_wake_or_submit(self):
        self.c.view["info"] = {}
        self.job["probe"] = True
        self.assertEqual(await self.send(), "tools")
        self.job["probe"] = False
        self.c.view["running"] = True
        self.assertEqual(await self.send(), "changed")
        self.c.verdict = "accepted"
        self.assertEqual(await self.send(), "accepted")
        self.assertFalse(self.calls("reload.mcp"))
        self.assertFalse(self.calls("prompt.submit"))

    async def test_wake_failure_and_recovery_after_rotation(self):
        self.c.drop_on_reset = self.c.reload_error = True
        self.assertEqual(await self.send(), "tools")
        self.assertEqual(len(self.calls("session.mutate")), 1)
        self.assertEqual(self.calls("reload.mcp")[0]["session_id"], "owner")
        self.assertFalse(self.calls("prompt.submit"))
        self.c.view["info"] = FakeClient().view["info"]
        self.assertEqual(await self.send(), "accepted")
        self.assertEqual(len(self.calls("session.mutate")), 1)
        self.assertEqual(
            self.calls("prompt.submit")[0]["submission_id"], self.job["request"]
        )

    async def test_stale_connected_session_waits_and_uses_same_job_once(self):
        self.c.transport = ["reconnecting", "ready", "ready"]
        self.assertEqual(await self.send(), "tools")
        self.assertFalse(self.calls("session.mutate"))
        self.assertFalse(self.calls("prompt.submit"))
        self.assertFalse(self.calls("reload.mcp"))
        self.assertEqual(await self.send(), "accepted")
        self.assertEqual(len(self.calls("session.mutate")), 1)
        (submit,) = self.calls("prompt.submit")
        self.assertEqual(submit["submission_id"], self.job["request"])
        self.assertEqual(len(self.calls(CHECK)), 3)
        for call in self.calls(CHECK):
            self.assertTrue(call["repair"])
            self.assertEqual((call["session_id"], call["source"]), ("owner", 443))

    async def test_expired_after_reset_never_submits_on_a_stale_snapshot(self):
        self.c.transport = ["ready", "reconnecting", "ready"]
        self.assertEqual(await self.send(), "tools")
        self.assertEqual(len(self.calls("session.mutate")), 1)
        self.assertFalse(self.calls("prompt.submit"))
        self.assertEqual(await self.send(), "accepted")
        self.assertEqual(len(self.calls("session.mutate")), 1)
        self.assertEqual(len(self.calls("prompt.submit")), 1)

    async def test_failed_or_unknown_transport_cannot_downgrade_to_catalogue(self):
        for result in (
            TimeoutError(),
            ValueError(),
            "waiting",
            None,
            True,
            {"ready": True},
        ):
            self.c = FakeClient()
            self.c.transport = [result]
            self.assertEqual(await self.send(), "tools")
            self.assertFalse(self.calls("session.mutate"))
            self.assertFalse(self.calls("prompt.submit"))

    async def test_probe_does_not_request_repair_and_busy_chats_do_not_probe(self):
        self.job["probe"] = True
        self.c.transport = ["waiting"]
        self.assertEqual(await self.send(), "tools")
        self.assertIs(self.calls(CHECK)[0]["repair"], False)
        self.job["probe"] = False
        self.c.view["running"] = True
        self.assertEqual(await self.send(), "changed")
        self.assertEqual(len(self.calls(CHECK)), 1)
        self.assertFalse(self.calls("session.mutate"))
        self.assertFalse(self.calls("prompt.submit"))

    async def test_admission_rechecked_after_transport(self):
        self.c.interrupt = "during-check"
        self.assertEqual(await self.send(), "changed")
        self.assertFalse(self.calls("session.mutate"))
        self.assertFalse(self.calls("prompt.submit"))

    async def test_installation_without_plugin_keeps_read_before_write(self):
        result = await relay.deliver(
            self.c, "owner", self.job, lambda: None, verify_transport=False
        )
        self.assertEqual(result, "accepted")
        self.assertFalse(self.calls(CHECK))
        text = self.calls("prompt.submit")[0]["text"]
        self.assertLess(
            text.index("单独只读 get_status"), text.index("set_autonomy_policy")
        )

    async def test_empty_target_is_not_rotated_twice(self):
        self.c.view["message_count"] = 0
        self.assertEqual(await self.send(), "accepted")
        self.assertFalse(self.calls("session.mutate"))
