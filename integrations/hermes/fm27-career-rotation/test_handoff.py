"""Exercise the actual rotation callback with a disposable gateway and career."""

import json
import sys
import unittest
from contextlib import nullcontext
from pathlib import Path
from tempfile import TemporaryDirectory
from types import SimpleNamespace as NS
from unittest.mock import AsyncMock, Mock, patch

import handler

TOKEN = "12345678-cafe-4abc-8def-123456abcdef"
PLAIN = f"FM27-HANDOFF {TOKEN}"
ROUTE = "agent:fm27:local:dm:career"


class MarkerTests(unittest.TestCase):
    def test_legacy_marker_and_presentation_variants(self):
        for line in (
            PLAIN,
            f"**{PLAIN}**",
            f"`{PLAIN}`",
            f"__{PLAIN}__",
            f"### *{PLAIN}*",
            f"\ufeff \r\n  - **FM27-HANDOFF**：`{TOKEN.upper()}`  ",
            f"fm27-handoff:\t{TOKEN}",
            f"FM27-HANDOFF\u3000{TOKEN}",
        ):
            with self.subTest(line=line):
                self.assertEqual(handler.handoff_marker(line + "\r\n\r\n已存档"), TOKEN)

    def test_ready_variants(self):
        for line in (
            "FM27-HANDOFF READY",
            "**FM27-HANDOFF READY**",
            "`FM27-HANDOFF`  **READY**",
            "fm27-handoff：ready",
        ):
            self.assertEqual(handler.handoff_marker(line), handler.READY)

    def test_never_infer_from_prose_quoted_examples_or_ambiguous_markers(self):
        for line in (
            "",
            "   ",
            "已暂停，等待确认",
            "FM27-HANDOFF",
            TOKEN,
            f"示例\n{PLAIN}",
            f"> {PLAIN}",
            f"```\n{PLAIN}\n```",
            f"{PLAIN} 已暂停",
            f"**{PLAIN}",
            f"{PLAIN}\nFM27-HANDOFF READY",
            f"**{PLAIN}**\n{PLAIN}",
            "FM27-HANDOFF ../file",
            "FM27-HANDOFF " + "-" * 36,
            PLAIN[:-1],
            PLAIN + "b",
            "FM27-HANDOFF NOT READY",
        ):
            with self.subTest(line=line), patch.object(handler, "LOG"):
                self.assertIsNone(handler.handoff_marker(line))

    def test_logs_malformed_marker_without_report_content(self):
        with self.assertLogs(handler.LOG, level="WARNING") as logs:
            self.assertIsNone(handler.handoff_marker("**FM27-HANDOFF ???**\nprivate career notes"))
        self.assertIn("malformed", logs.output[0])
        self.assertNotIn("private", logs.output[0])


class RotationTests(unittest.IsolatedAsyncioTestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        root = Path(tmp.name)
        self.home = root / "profiles" / "fm27"
        self.inbox = self.home / handler.INBOX
        self.project = root / "workspace" / "career"
        self.inbox.mkdir(parents=True)
        self.project.mkdir(parents=True)
        self.data = {
            "project": str(self.project),
            "save_branch_key": "granada",
            "game_date": "2032-05-22",
            "boundary": "week:2032-05-22",
            "objective": "末轮后停下",
        }
        self.state_path = self.project / "STATE.json"
        self.state_path.write_text(json.dumps(self.data))
        self.file = self.inbox / (TOKEN + ".json")
        self.file.write_text(json.dumps(self.data))
        self.entry = NS(session_id="old", last_prompt_tokens=420000)
        self.active = self.entry
        self.admission = NS(
            outcome="completed",
            payload={"text": "继续"},
            request_id=json.dumps(["plugin", handler.HOOK, ROUTE, "turn"]),
            principal_id="automation:" + ROUTE,
        )
        self.rows = Mock(return_value=[])
        store = NS(
            admissions=NS(get=lambda **_: self.admission, list=self.rows),
            bindings=NS(
                receipt=lambda owner: NS(
                    current_target=self.active.session_id, lineage=[self.active.session_id]
                )
            ),
        )
        self.submit = AsyncMock(return_value=True)
        self.rotate = AsyncMock(side_effect=self.new_session)
        runner = NS(
            _plugin_injection_accepting=lambda: True,
            _is_session_run_current=lambda k, g: g == 1,
            _current_session_run_generation=lambda k: 1,
            _plugin_injection_scope=lambda *_: nullcontext(),
            _adapter_for_source=lambda s: None,
            session_store=NS(
                peek_session_id=lambda k: self.active.session_id, lookup_by_session_key=lambda k: self.active
            ),
            _hmwa_rotate_exhausted_session=self.rotate,
            _admit_plugin_injection=self.submit,
        )
        self.live = NS(route=ROUTE, detached=False, source=NS(platform="local"))
        self.authority = NS(
            sessions={"chat": self.live},
            runner=runner,
            profile_id="fm27",
            route_epoch=lambda k: 1,
            retiring=False,
            deferred_resets={},
        )
        self.enterContext(
            patch.dict(
                sys.modules,
                {
                    "gateway.config": NS(Platform=NS(LOCAL="local")),
                    "gateway.session_persistence": NS(authority_persistence=lambda a: store),
                    "gateway.session_contract": NS(SessionRef=lambda p, s: NS(session_id=s)),
                    "gateway.session_display": NS(_submission_turn=NS(get=lambda: ("admission",))),
                    "gateway.session_ingress": NS(executing_admission=NS(get=lambda: True)),
                    "gateway.session_authorities": NS(authority_for_home=lambda r, h: self.authority),
                    "hermes_cli.config": NS(get_hermes_home=lambda: self.home),
                    "hermes_cli": NS(plugins=NS(_published_gateway_message_injector=(runner,))),
                },
            )
        )

    def new_session(self, *_):
        self.active = NS(session_id="new", last_prompt_tokens=0)
        return self.active

    def issue(self):
        content = handler.continuation(
            self.project,
            "granada",
            "2032-05-15",
            "match:league_37",
            "末轮后停下",
            checkpoint_dir=self.inbox,
            transcript_id="old",
        )
        self.admission.payload["text"] = content
        token = handler.previous_checkpoint(content)["next_checkpoint_id"]
        self.assertRegex(token, handler.TOKEN)
        self.assertIn(f"{self.inbox}/{token}.json", content)
        self.assertIn("FM27-HANDOFF READY", content)
        return self.inbox / (token + ".json")

    async def schedule(self, response):
        await handler.handle(
            "agent:end",
            {
                "platform": "local",
                "chat_id": "chat",
                "session_id": self.active.session_id,
                "response": response[:500],
                "message": self.admission.payload["text"][:500],
            },
        )

    async def settle(self, response=PLAIN):
        await self.schedule(response)
        await self.authority.deferred_resets.pop(ROUTE)()

    async def test_bold_week_report_rotates_once_then_ready_keeps_match_and_stops(self):
        await self.schedule(f"**{PLAIN}**\n\n本周已存档")
        await self.schedule(PLAIN)
        self.assertTrue(self.file.is_file())
        await self.authority.deferred_resets.pop(ROUTE)()
        self.assertFalse(self.file.exists())
        self.rotate.assert_awaited_once()
        self.submit.assert_awaited_once()
        first = self.submit.await_args.kwargs["content"]
        previous = handler.previous_checkpoint(first)
        self.assertEqual(previous["objective"], self.data["objective"])
        self.assertEqual(previous["transcript_id"], "new")
        self.assertEqual(previous["matches_in_transcript"], 0)
        self.admission.payload["text"] = first
        match = self.inbox / (previous["next_checkpoint_id"] + ".json")
        self.data.update(game_date="2032-05-23", boundary="match:Granada vs Córdoba", objective=None)
        match.write_text(json.dumps(self.data))
        self.state_path.write_text(json.dumps(self.data))
        await self.settle("**FM27-HANDOFF READY**\n末轮已存档，按要求停止。")
        self.assertFalse(match.exists())
        self.submit.assert_awaited_once()
        self.rotate.assert_awaited_once()

    async def test_assigned_match_continues_in_place_without_replaying(self):
        target = self.issue()
        self.data["boundary"] = "match:西甲第 38 轮"
        target.write_text(json.dumps(self.data))
        await self.settle("FM27-HANDOFF READY")
        self.submit.assert_awaited_once()
        self.rotate.assert_not_awaited()
        self.assertFalse(target.exists())
        self.assertTrue(self.file.is_file())
        after = handler.previous_checkpoint(self.submit.await_args.kwargs["content"])
        self.assertNotEqual(after["next_checkpoint_id"], target.stem)
        self.assertEqual(after["matches_in_transcript"], 1)
        with self.assertLogs(handler.LOG, level="WARNING"):
            await self.settle("FM27-HANDOFF READY")
        self.submit.assert_awaited_once()

    async def test_missing_issued_file_never_picks_other_valid_checkpoint(self):
        self.issue()
        with self.assertLogs(handler.LOG, level="WARNING"):
            await self.settle("FM27-HANDOFF READY")
            await self.settle(PLAIN)
        self.assertTrue(self.file.exists())
        self.submit.assert_not_awaited()

    async def test_assigned_uuid_is_compatible_when_model_uses_old_format(self):
        target = self.issue()
        target.write_text(json.dumps(self.data))
        await self.settle(f"**FM27-HANDOFF {target.stem}**")
        self.submit.assert_awaited_once()
        self.assertFalse(target.exists())
        self.assertTrue(self.file.exists())

    async def test_optional_cleanup_cannot_break_valid_handoff(self):
        with (
            patch.object(handler, "maintain_workspace_hygiene", side_effect=PermissionError("cleanup")),
            self.assertLogs(handler.LOG, level="WARNING"),
        ):
            await self.settle()
        self.submit.assert_awaited_once()

    async def test_player_input_during_cleanup_or_rotation_cancels_continuation(self):
        for checks, rotations in ((2, 0), (3, 1)):
            with self.subTest(checks=checks):
                self.file.write_text(json.dumps(self.data))
                self.rows.side_effect = [[]] * checks + [[NS(status="queued")]]
                await self.settle()
                self.assertEqual(self.rotate.await_count, rotations)
                self.submit.assert_not_awaited()

    async def test_ready_requires_genuine_automation_and_bound_project(self):
        target = self.issue()
        target.write_text(json.dumps(self.data))
        for change in (
            {"request_id": "manual"},
            {"principal_id": "user"},
            {"request_id": json.dumps(["plugin", handler.HOOK, "other", "turn"])},
        ):
            with patch.multiple(self.admission, **change), self.assertLogs(handler.LOG, level="WARNING"):
                await self.settle("FM27-HANDOFF READY")
        other = self.project.parent / "other"
        other.mkdir()
        self.data["project"] = str(other)
        (other / "STATE.json").write_text(json.dumps(self.data))
        target.write_text(json.dumps(self.data))
        with self.assertLogs(handler.LOG, level="WARNING"):
            await self.settle("FM27-HANDOFF READY")
        self.assertTrue(target.exists())
        self.submit.assert_not_awaited()

    async def test_no_marker_no_resume_even_with_an_assigned_file(self):
        target = self.issue()
        target.write_text(json.dumps(self.data))
        await self.schedule("审批超时，已停手。")
        self.assertFalse(self.authority.deferred_resets)
        self.assertTrue(target.exists())

    async def test_guard_against_stale_progress_blockers_and_target(self):
        target = self.issue()
        for change in (
            {"game_date": "2032-05-15"},
            {"boundary": "match:league_37"},
            {"game_date": "2032-05-14"},
            {"boundary": "target:2032-05-22"},
            {"blocking_issue": "审批"},
            {"save_branch_key": "another"},
        ):
            with self.subTest(change=change), self.assertLogs(handler.LOG, level="WARNING"):
                record = json.dumps({**self.data, **change})
                target.write_text(record)
                self.state_path.write_text(record)
                await self.settle("FM27-HANDOFF READY")
        self.assertTrue(target.exists())
        self.submit.assert_not_awaited()

    async def test_failed_interrupted_or_pending_player_input_wins(self):
        for outcome in ("interrupted", "failed", "cancelled", "rejected", None):
            self.admission.outcome = outcome
            await self.settle()
        self.admission.outcome = "completed"
        for status in ("queued", "started", "unknown"):
            self.rows.return_value = [NS(status=status)]
            await self.settle()
        self.rows.side_effect = [[], [NS(status="queued")]]
        await self.settle()
        self.assertTrue(self.file.exists())
        self.rotate.assert_not_awaited()
        self.submit.assert_not_awaited()

    async def test_changed_route_and_native_reset_are_respected(self):
        native = AsyncMock()
        self.authority.deferred_resets[ROUTE] = native
        await self.settle()
        native.assert_awaited_once()
        await self.schedule(PLAIN)
        self.live.detached = True
        await self.authority.deferred_resets.pop(ROUTE)()
        self.assertTrue(self.file.exists())
        self.submit.assert_not_awaited()

    async def test_refused_admission_is_not_replayed(self):
        self.submit.return_value = False
        self.data["boundary"] = "match:league_38"
        self.file.write_text(json.dumps(self.data))
        with self.assertLogs(handler.LOG, level="WARNING"):
            await self.settle()
            await self.settle()
        self.submit.assert_awaited_once()
        self.assertFalse(self.file.exists())
