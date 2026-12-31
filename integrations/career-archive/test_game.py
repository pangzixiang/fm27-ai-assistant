import hashlib
import json
import unittest
from copy import deepcopy
from datetime import date
from types import SimpleNamespace
from unittest.mock import Mock, patch

import game
from dispatch_proof import Blocked

JOB = {
    "branch": "b",
    "save_stamp": "today/12",
    "day": date(2033, 5, 29),
    "club": "AS罗马",
}
LIVE = {
    "saveBranchKey": "b",
    "isLoaded": True,
    "clubName": "AS罗马",
    "currentDate": "2033-05-29",
    "canApplyWrites": True,
}
FILE = {
    "fileName": "career.fm",
    "sizeBytes": 12,
    "lastModifiedUtc": "today",
    "isCurrent": True,
}
DIALOG = {
    "dialogKey": "current",
    "isOpen": True,
    "title": "退出游戏?",
    "body": "你确定要退出当前游戏并离开《足球经理》?",
    "primaryLabel": "是",
    "buttons": ["是", "否"],
}


class TestGame(unittest.TestCase):
    def setUp(self):
        self.listing = {
            "currentSaveName": "career.fm",
            "isSaveLoaded": True,
            "saves": [dict(FILE)],
        }
        self.flow = dict(LIVE)
        self.status = dict(LIVE)
        self.answers = {
            "get_status": self.status,
            "get_game_flow_state": {"data": self.flow},
            "manage_save_game": {"data": self.listing},
        }
        self.client = Mock()
        self.calls = []

        def rpc(name, args=None):
            self.calls.append((name, args))
            return self.answers.get(name, {})

        self.client.read.side_effect = rpc
        self.enterContext(patch.object(game, "MCP", return_value=self.client))
        self.sleep = self.enterContext(patch.object(game.time, "sleep"))
        self.idle = self.enterContext(patch.object(game, "check_idle"))
        self.job = game.Game(
            SimpleNamespace(conn=Mock(), url="local", filename="career.fm"),
            JOB,
            {"target": "1-2"},
        )
        self.job.poll = Mock(return_value={"instance": "1-2"})

    def check(self):
        game.verify_exit(self.client, self.job)

    def test_confirm_saved_file(self):
        self.check()
        self.assertEqual(len(self.calls), 3)
        self.assertTrue(
            all(
                op.startswith("get") or kw == {"operation": "list"}
                for op, kw in self.calls
            )
        )

    @patch("game.remote")
    def test_fault_pause_stops_before_opening_or_confirming_exit(self, desktop):
        self.job.request.update(
            action="exit",
            phase="queued",
            fresh=True,
            online=True,
            instance="1-2",
            revision=1,
        )
        self.job.c.execute.return_value.rowcount = 1
        for key, value in (("blockingIssueId", "1234567890"), ("gameplayPaused", True)):
            with self.subTest(key=key), patch.dict(self.status, {key: value}):
                with self.assertRaisesRegex(Blocked, "工单.*未发送退出"):
                    self.job.run()
                with (
                    patch.dict(self.flow, activeDialog=DIALOG),
                    self.assertRaisesRegex(Blocked, "工单.*未确认退出"),
                ):
                    self.job.close(self.client)
        desktop.assert_not_called()
        self.job.c.execute.assert_not_called()
        self.assertFalse(
            any(n in ("set_autonomy_policy", "respond_dialog") for n, _ in self.calls)
        )

    def test_busy_and_matches_block_before_desktop(self):
        for k in (
            "isProcessing",
            "isSaving",
            "isDuringMatch",
            "activeDialog",
            "activeConversationType",
        ):
            with patch.dict(self.flow, {k: True}), self.assertRaises(Blocked):
                self.check()
        for k in ("busyTool", "activeProposalId"):
            with patch.dict(self.status, {k: "active"}), self.assertRaises(Blocked):
                self.check()

    def test_short_archive_read_does_not_cancel_exit(self):
        rpc = self.client.read.side_effect
        busy = [True, False]

        def read(name, args=None):
            if name == "get_status" and busy.pop(0):
                return {**self.status, "busyTool": "get_schedule_and_standings"}
            return rpc(name, args)

        self.client.read.side_effect = read
        self.check()
        self.assertEqual(busy, [])

    def poll_every(self, seconds):
        clock = self.enterContext(patch("game.time.monotonic", return_value=0))

        def tick(_):
            clock.return_value += seconds

        self.sleep.side_effect = tick

    def test_unsupported_steam_build_stops_before_load(self):
        self.poll_every(15)
        self.client.read.side_effect = TimeoutError()
        with (
            patch(
                "game.remote", side_effect=["unknown", "unsupported-27314995"]
            ) as remote,
            self.assertRaisesRegex(Blocked, "尚未适配构建 27314995"),
        ):
            self.job.start()
        self.assertEqual(
            [c.args for c in remote.call_args_list], [("startup", "1-2")] * 2
        )
        self.assertEqual(
            [c.args for c in self.client.read.call_args_list], [("get_status",)] * 2
        )

    def test_missing_or_older_diagnostics_do_not_block_a_supported_launch(self):
        self.poll_every(6)
        self.client.read.side_effect = [
            TimeoutError(),
            TimeoutError(),
            TimeoutError(),
            self.status,
            {"data": self.flow},
            {"data": self.listing},
        ]
        with patch(
            "game.remote", side_effect=[Blocked("old bridge"), "unknown"]
        ) as remote:
            self.assertIn("2033-05-29", self.job.start())
        self.assertEqual(remote.call_count, 2)

    def test_activation_during_boot_waits_for_a_confirmed_main_menu(self):
        self.job.message = Mock()
        self.client.read.side_effect = [
            {"isLoaded": False, "activeScreen": ""},
            TimeoutError(),
            TimeoutError(),
            {"isLoaded": False, "activeScreen": "MainMenu"},
            {"data": dict(self.listing, isSaveLoaded=False)},
            {},
            {},
            self.status,
            {"data": self.flow},
            {"data": self.listing},
        ]
        with patch("game.remote", return_value="activation") as remote:
            self.assertIn("2033-05-29", self.job.start())
        remote.assert_called_once_with("startup", "1-2")
        self.assertTrue(
            any("Denuvo 激活" in c.args[0] for c in self.job.message.call_args_list)
        )
        self.assertEqual(
            [
                c.args[1].get("operation")
                for c in self.client.read.call_args_list
                if c.args[0] == "manage_save_game"
            ],
            ["list", "load", "list"],
        )

    def test_activation_timeout_never_submits_a_load(self):
        self.poll_every(196)
        self.client.read.side_effect = TimeoutError()
        with (
            patch("game.remote", return_value="activation"),
            self.assertRaisesRegex(Blocked, "Denuvo 激活.*未发送读档"),
        ):
            self.job.start()
        self.client.read.assert_called_once_with("get_status")

    def test_diagnostic_for_replaced_process_stops_wait(self):
        self.client.read.side_effect = TimeoutError()
        with (
            patch("game.remote", return_value="changed"),
            self.assertRaisesRegex(Blocked, "进程已变化"),
        ):
            self.job.start()
        self.client.read.assert_called_once_with("get_status")

    def test_save_binding_can_settle_only_after_one_load(self):
        self.answers["get_status"] = {"activeScreen": "MainMenu", "isLoaded": False}
        self.listing.update(isSaveLoaded=False)
        rpc = self.client.read.side_effect
        samples = [{**self.flow, "clubName": ""}, self.flow]

        def read(name, args=None):
            r = rpc(name, args)
            if args and args.get("operation") == "load":
                self.answers["get_status"] = self.status
                self.listing.update(isSaveLoaded=True)
            if name == "get_game_flow_state":
                return {"data": samples.pop(0)}
            return r

        self.client.read.side_effect = read
        self.assertIn("2033-05-29", self.job.start())
        self.assertFalse(samples)
        self.assertEqual(
            sum(1 for _, a in self.calls if a and a.get("operation") == "load"), 1
        )

    def stopped_round(self):
        self.job.worker.chat = "chat"
        ids = {
            "admission_id": "id",
            "generation": 9,
            "request_id": "fm27-site-" + "a" * 32,
        }
        self.job.job = dict(JOB, phase="blocked", source_seq=4, last_match="||", **ids)
        self.row = dict(seq=5, status="terminal", outcome="completed", **ids)
        day = "2033-05-30"
        self.flow.update(currentDate=day, isDuringMatch=False)
        self.status.update(currentDate=day)
        stamp = "2026-01-01T00:00:00.1234567+00:00"
        self.listing["saves"][0]["lastModifiedUtc"] = stamp
        self.saved = {
            "save_name": "career.fm",
            "game_date": day,
            "branch_after": "b",
            "saved_at_utc": stamp,
            "size_bytes": 12,
        }
        self.snap = {
            "save_file": "career.fm",
            "club": JOB["club"],
            "save_branch_key": "b",
            "game_date": day,
            "last_confirmed_save": self.saved,
            "dispatch": "pause",
        }
        self.proof = [
            ("get_status", LIVE),
            (
                "save",
                {
                    "ok": True,
                    "status": "Applied",
                    "flowState": dict(self.flow),
                    "requestSaveBranchKey": "b",
                },
            ),
            ("list", {"data": deepcopy(self.listing)}),
        ]
        self.enterContext(patch("game.state", return_value=self.snap))
        self.enterContext(patch("game.ledger"))
        self.enterContext(patch("game.latest", return_value=self.row))
        self.enterContext(patch("game.idle", return_value=(5, {})))
        self.enterContext(patch("game.receipts", return_value=self.proof))
        ticks = (date(2026, 1, 1) - date.min).days * 864000000000 + 1234567
        source = {"file": "career.fm", "stamp": f"1/{ticks}/12", "revision": "v1"}
        self.job.c.execute.return_value.fetchone.return_value = {"source": source}
        brief = b"roster"
        snap = {
            "branch": "b",
            "day": day,
            "club": JOB["club"],
            "depthBrief": "brief",
            "briefSha256": hashlib.sha256(brief).hexdigest(),
            "depth": {
                "source": source,
                "savedDay": day,
                "truncated": False,
                "players": [{"first": True, "ratings": {"GK": 20}}],
            },
        }
        files = {
            "COACHING.md": brief,
            "COACHING.json": json.dumps(
                {"generatedBy": "fm27-career-archive", "snapshot": snap}
            ),
        }
        self.enterContext(
            patch("dispatch_proof.brief_file", side_effect=files.__getitem__)
        )

    def main_menu(self):
        self.answers["get_status"] = {"activeScreen": "MainMenu", "isLoaded": False}
        self.listing.update(isSaveLoaded=False)
        rpc = self.client.read.side_effect

        def read(name, args=None):
            result = rpc(name, args)
            if args and args.get("operation") == "load":
                self.answers["get_status"] = self.status
                self.listing.update(isSaveLoaded=True)
            return result

        self.client.read.side_effect = read

    def test_stopped_turn_can_load_only_its_verified_end_without_rewriting_start(self):
        self.stopped_round()
        self.main_menu()
        before = self.job.job.copy()
        self.assertIn("2033-05-30", self.job.start())
        self.assertEqual(before, self.job.job)
        self.assertEqual(
            [a["operation"] for n, a in self.calls if n == "manage_save_game"],
            ["list", "load", "list"],
        )

    def test_stopped_turn_rejects_unproven_or_later_progress_before_load(self):
        self.stopped_round()
        self.main_menu()
        for obj, changes in [
            (self.job.job, {"phase": "queued"}),
            (self.row, {"status": "started"}),
            (self.row, {"outcome": "failed"}),
            (self.row, {"generation": 10}),
            (self.row, {"admission_id": "another"}),
            (self.row, {"request_id": "manual"}),
            (self.snap, {"club": "other"}),
            (self.snap, {"save_file": "other.fm"}),
            (self.saved, {"branch_after": "other"}),
            (self.saved, {"game_date": "2033-05-31"}),
            (self.saved, {"saved_at_utc": "2026-01-01T00:00:00.1234568+00:00"}),
            (self.saved, {"size_bytes": 13}),
            (self.proof[1][1], {"status": "Failed"}),
            (self.proof[2][1]["data"]["saves"][0], {"sizeBytes": 11}),
            (self.listing, {"saves": self.listing["saves"] * 2}),
        ]:
            with (
                self.subTest(changes=changes),
                patch.dict(obj, changes),
                self.assertRaises(Blocked),
            ):
                self.job.start()
        self.job.c.execute.return_value.fetchone.return_value = None
        with self.assertRaisesRegex(Blocked, "深度"):
            self.job.start()
        self.assertFalse(
            any(
                n == "set_autonomy_policy" or (a and a.get("operation") == "load")
                for n, a in self.calls
            )
        )

    def test_stopped_turn_rejects_reverted_start_when_handoff_has_advanced(self):
        self.stopped_round()
        self.main_menu()
        self.listing["saves"] = [dict(FILE)]
        with self.assertRaisesRegex(Blocked, "交班"):
            self.job.start()
        self.saved["saved_at_utc"] = FILE["lastModifiedUtc"]
        with self.assertRaisesRegex(Blocked, "交班"):
            self.job.start()
        self.assertFalse(
            any(
                n == "set_autonomy_policy" or (a and a.get("operation") == "load")
                for n, a in self.calls
            )
        )
        self.saved["game_date"] = self.snap["game_date"] = LIVE["currentDate"]
        self.assertIs(self.job.target(self.listing), self.job.job)

    def test_queued_turn_only_uses_original_file(self):
        self.job.job = dict(JOB, phase="queued")
        self.main_menu()
        with patch("game.state") as state:
            with (
                patch.dict(self.listing["saves"][0], sizeBytes=13),
                self.assertRaises(Blocked),
            ):
                self.job.start()
            self.assertIn("2033-05-29", self.job.start())
            state.assert_not_called()

    def test_stopped_turn_cannot_switch_back_to_old_file_during_exit(self):
        self.stopped_round()
        self.check()
        self.flow.update(activeDialog=DIALOG)
        self.assertEqual(
            game.verify_exit(self.client, self.job, confirming=True)[
                "expected_dialog_key"
            ],
            "current",
        )
        self.listing["saves"] = [dict(FILE)]
        self.flow.update(LIVE)
        self.status.update(LIVE)
        with self.assertRaisesRegex(Blocked, "正式存档已变化"):
            self.job.close(self.client)
        self.assertFalse(any(n == "respond_dialog" for n, _ in self.calls))

    def test_other_save_or_changed_time_is_not_safe(self):
        for k in ("fileName", "sizeBytes", "lastModifiedUtc", "isCurrent"):
            with (
                patch.dict(self.listing["saves"][0], {k: None}),
                self.assertRaises(Blocked),
            ):
                self.check()
        for k in LIVE.keys() - {"canApplyWrites"}:
            with patch.dict(self.flow, {k: None}), self.assertRaises(Blocked):
                self.check()

    def test_only_exact_native_exit_dialog(self):
        args = game.exit_args(DIALOG)
        self.assertEqual(args["expected_dialog_key"], DIALOG["dialogKey"])
        for key in DIALOG:
            with self.assertRaises(Blocked):
                game.exit_args({**DIALOG, key: None})

    def test_main_menu_and_loaded_save_require_different_prompts(self):
        menu = {**DIALOG, "body": "确定要退出《足球经理》吗?"}
        self.flow["activeDialog"] = menu
        with self.assertRaises(Blocked):
            self.job.close(self.client)
        self.status.update(isLoaded=False, activeScreen="MainMenu")
        self.flow.update(isLoaded=False, stage="MainMenu", activeDialog=DIALOG)
        with self.assertRaises(Blocked):
            self.job.close(self.client)
        self.flow.update(activeDialog=menu)
        with patch.dict(self.flow, stage=None), self.assertRaises(Blocked):
            self.job.close(self.client)
        self.assertFalse(any(n == "respond_dialog" for n, _ in self.calls))
        self.job.poll.side_effect = [{"instance": x} for x in ("1-2", "1-2", "off")]
        self.assertIn("已退出", self.job.close(self.client))
        self.assertEqual(
            [a["expected_dialog_key"] for n, a in self.calls if n == "respond_dialog"],
            ["current"],
        )

    def test_desktop_must_report_process_gone(self):
        self.flow["activeDialog"] = DIALOG
        self.job.poll.side_effect = [
            {"instance": x} for x in ("1-2", "1-2", "busy", "1-2", "off")
        ]
        self.assertIn("已退出", self.job.close(self.client))
        self.assertEqual(sum(n == "respond_dialog" for n, _ in self.calls), 1)

    def test_hung_process_never_forced_or_confirmed_twice(self):
        self.flow["activeDialog"] = DIALOG
        with self.assertRaises(Blocked):
            self.job.close(self.client)
        self.assertEqual(sum(n == "respond_dialog" for n, _ in self.calls), 1)

    def test_changed_process(self):
        self.job.poll.return_value = {"instance": "4-5"}
        with self.assertRaises(Blocked):
            self.job.close(self.client)
        self.assertEqual(self.calls, [])

    def test_main_menu_alone_does_not_count_as_loaded(self):
        self.answers["get_status"] = {"activeScreen": "MainMenu", "isLoaded": False}
        self.listing.update(isSaveLoaded=False)
        self.listing["saves"][0]["sizeBytes"] = 11
        with self.assertRaises(Blocked):
            self.job.start()
        self.assertNotIn("load", [a.get("operation") for _, a in self.calls if a])

    @patch("game.remote")
    def test_lost_load_reply_only_checks_existing_file(self, desktop):
        self.answers["get_status"] = {"activeScreen": "MainMenu", "isLoaded": False}
        self.listing.update(isSaveLoaded=False)
        rpc = self.client.read.side_effect

        def delayed(name, args=None):
            r = rpc(name, args)
            if args and args.get("operation") == "load":
                self.assertEqual(args["save_name"], "career")
                self.answers["get_status"] = self.status
                self.listing.update(isSaveLoaded=True)
                raise TimeoutError()
            return r

        self.client.read.side_effect = delayed
        self.assertIn("2033-05-29", self.job.start())
        desktop.assert_not_called()
        self.assertEqual(
            sum(a and a.get("operation") == "load" or False for _, a in self.calls), 1
        )

    def test_restart_and_stale_commands_never_replay(self):
        for phase, fresh in (("sent", True), ("offered", True), ("queued", False)):
            self.job.request = {"action": "start", "phase": phase, "fresh": fresh}
            with self.assertRaises(Blocked):
                self.job.run()
        self.job.c.execute.assert_not_called()


class TestDesktop(unittest.TestCase):
    def setUp(self):
        self.sock = self.enterContext(patch("game.socket.socket"))
        self.conn = self.sock.return_value.__enter__.return_value
        self.readline = self.conn.makefile.return_value.__enter__.return_value.readline

    def test_status_is_bounded_and_never_a_shell(self):
        self.readline.return_value = b"off\n"
        self.assertEqual("off", game.remote("status"))
        self.conn.connect.assert_called_once_with(game.DESKTOP)
        self.assertRegex(self.conn.sendall.call_args.args[0], rb"^status \d{10}\n\Z")

    def test_only_valid_targets_and_actions(self):
        for args in (
            ("shell",),
            ("shutdown",),
            ("power-check",),
            ("startup",),
            ("startup", "off"),
            ("exit",),
            ("exit", "off"),
            ("exit", "1-2\nstart"),
            ("start", "other"),
        ):
            with self.assertRaises(Blocked):
                game.remote(*args)
        self.sock.assert_not_called()

    def test_lost_reply_never_retries(self):
        self.readline.side_effect = TimeoutError()
        with self.assertRaises(Blocked):
            game.remote("start")
        self.conn.sendall.assert_called_once()

    def test_no_partial_receipt(self):
        for reply in [b"sent", b"", b"error\n", b"changed\n", b"\xff\n"]:
            self.readline.return_value = reply
            with self.assertRaises(Blocked):
                game.remote("start")

    def test_startup_returns_only_a_bounded_build_number_or_known_state(self):
        self.readline.return_value = b"unsupported-27314995\n"
        self.assertEqual("unsupported-27314995", game.remote("startup", "1-2"))
        self.assertRegex(
            self.conn.sendall.call_args.args[0], rb"^startup 1-2 \d{10}\n\Z"
        )
        for reply in [
            b"unsupported-0\n",
            b"unsupported-1a\n",
            b"sent\n",
            b"unsupported-12345678901\n",
        ]:
            self.readline.return_value = reply
            with self.assertRaises(Blocked):
                game.remote("startup", "1-2")

    def test_exit_names_one_specific_process(self):
        self.readline.return_value = b"sent\n"
        game.remote("exit", "123-4848848")
        self.assertRegex(
            self.conn.sendall.call_args.args[0], rb"^exit 123-4848848 \d{10}\n\Z"
        )
