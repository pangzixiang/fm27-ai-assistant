"""Native LOCAL reset is fenced separately from game admission."""

import unittest

import relay


class FakeClient:
    def __init__(self):
        self.calls = []
        self.drop_on_reset = False
        self.reload_error = False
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

    async def test_empty_target_is_not_rotated_twice(self):
        self.c.view["message_count"] = 0
        self.assertEqual(await self.send(), "accepted")
        self.assertFalse(self.calls("session.mutate"))
