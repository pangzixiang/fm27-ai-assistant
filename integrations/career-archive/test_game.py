import unittest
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
        self.enterContext(patch.object(game.time, "sleep"))
        self.idle = self.enterContext(patch.object(game, "check_idle"))
        self.job = game.Game(
            SimpleNamespace(conn=Mock(), url="local", filename="career.fm"),
            JOB,
            {"target": "1-2"},
        )
        self.job.poll = Mock(return_value={"instance": "1-2"})

    def check(self):
        game.verify_exit(self.client, JOB, "career.fm")

    def test_confirm_saved_file(self):
        self.check()
        self.assertEqual(len(self.calls), 3)
        self.assertTrue(
            all(
                op.startswith("get") or kw == {"operation": "list"}
                for op, kw in self.calls
            )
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

    def test_desktop_must_report_process_gone(self):
        self.flow["activeDialog"] = DIALOG
        self.job.poll.side_effect = [
            {"instance": x} for x in ("1-2", "1-2", "1-2", "off")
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

    def test_lost_load_reply_only_checks_existing_file(self):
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
        self.assertEqual(
            sum(a and a.get("operation") == "load" or False for _, a in self.calls), 1
        )

    def test_restart_and_stale_commands_never_replay(self):
        for phase, fresh in (("sent", True), ("offered", True), ("queued", False)):
            self.job.request = {"action": "start", "phase": phase, "fresh": fresh}
            with self.assertRaises(Blocked):
                self.job.run()
        self.job.c.execute.assert_not_called()
