"""Only the original unclicked mail miss may be cleared by a verified new reply."""

import json
import unittest

import test_dispatch_issues as fixtures
from dispatch_issues import missing
from dispatch_proof import Blocked
from dispatch_writes import verify_completed_writes

MAIL = "respond_inbox_message"
SUBJECT = "米兰准备签入李明"
SCOPE = "a" * 32
SALE = "立即出售"


def flow(**changes):
    return {
        "isLoaded": True,
        "currentDate": "2033-07-13",
        "saveBranchKey": "main",
        "clubName": "Roma",
        "stage": "Daily",
        "isDuringMatch": False,
        "isProcessing": False,
        "isSaving": False,
    } | changes


def mail(key, status, **changes):
    return {
        "ok": status == "Applied",
        "status": status,
        "submitted": status == "Applied",
        "messageId": "123",
        "requestId": SCOPE + "." + key,
        "requestTool": MAIL,
        "requestSaveBranchKey": "main",
        "receiptSource": "execution",
        "canRecheck": False,
        "readbackUnsupported": False,
        "flowState": flow(),
    } | changes


def opened():
    panel = {
        "isOpen": True,
        "dialogKey": "B" * 24,
        "immediateTransferInstance": "c" * 32,
        "title": "立即转会",
        "body": "是否允许李明立即加盟米兰?\n€2900万",
        "immediateTransferFee": "€2900万",
        "primaryLabel": "确定",
        "secondaryLabel": "取消",
        "cancelLabel": "取消",
        "buttons": ["确定", "取消"],
    }
    return mail(
        "second",
        "Applied",
        message="Opened immediate transfer terms only. No transfer requested. Review the player, club and fee before responding.",
        readbackBefore=SUBJECT,
        readbackAfter=f"{panel['title']}: {panel['body']}",
        nextAction="get_game_flow_state",
        flowState=flow(stage="Dialog", activeDialog=panel),
    )


class Inbox(unittest.TestCase):
    def setUp(self):
        self.turn = fixtures.Reports()
        self.turn.setUp()

    def history(self, action="拒绝", status="Stale"):
        self.turn.messages.clear()
        args = {"message_id": "123", "expected_subject": SUBJECT, "action_id": action}
        first = mail(
            "first",
            status,
            message="Inbox selection changed before responding to '123'. Recheck the message and enabled actions. No response was sent."
            if status == "Stale"
            else "Cannot verify inbox message '123' and its content. Check the Messages pane and get_game_flow_state. No response was sent.",
        )
        self.turn.call(MAIL, dict(args, request_id="first"), first)
        self.turn.call(
            "get_game_flow_state", {}, {"ok": True, "transient": False, "data": flow()}
        )
        self.turn.call(
            "get_inbox",
            {"mode": "message", "message_id": "123"},
            {
                "ok": True,
                "data": {
                    "found": True,
                    "messageId": "123",
                    "subject": SUBJECT,
                    "actions": [{"actionId": action, "isEnabled": True}],
                },
            },
        )
        last = (
            opened()
            if action != "拒绝"
            else mail(
                "second",
                "Applied",
                message=f"Submitted '{action}' on '{SUBJECT}': mustRespond 1->0.",
                readbackAfter="mustRespond 1->0",
            )
        )
        self.turn.call(MAIL, dict(args, request_id="second"), last)
        self.turn.call(
            "manage_save_game",
            {"operation": "save", "request_id": "save"},
            {
                "ok": True,
                "status": "Applied",
                "submitted": True,
                "requestId": SCOPE + ".save",
                "requestSaveBranchKey": "main",
            },
        )

    def verify(self):
        verify_completed_writes(
            self.turn.messages, self.turn.round_opts["request"], "main", "main"
        )

    def problems(self):
        return missing(self.turn.messages, **self.turn.round_opts)

    def test_refreshed_selection_absent_item_and_title_mismatch(self):
        self.history()
        self.verify()
        self.turn.change_field(
            1,
            "message",
            "Message '123' is absent from the current inbox list. Refresh get_inbox and verify the exact item and action. For transfer offers check the current offer ID. No response was sent.",
        )
        self.verify()
        self.turn.change_field(1, "readbackBefore", "别的邮件")
        self.turn.change_field(
            1,
            "message",
            f"Message subject '别的邮件' did not match expected '{SUBJECT}'.",
        )
        self.verify()
        del self.turn.messages[4:6]
        with self.assertRaises(Blocked):
            self.verify()

    def test_original_message_and_fresh_confirmation_must_match(self):
        for row, field, bad in (
            (0, "mark_all_read", True),
            (1, "submitted", True),
            (1, "submitted", None),
            (1, "verification", "applied"),
            (1, "message", "No response was sent."),
            (1, "requestTool", "advance_game"),
            (1, "readbackAfter", "Closed"),
            (1, "receiptSource", "cached"),
            (1, "journalReplay", True),
            (1, "flowStateNeedsRefresh", True),
            (3, "data.currentDate", "2033-07-14"),
            (3, "transient", True),
            (3, "data.isDuringMatch", True),
            (4, "message_id", "999"),
            (5, "data.subject", "其他"),
            (5, "data.actions.0.isEnabled", False),
            (6, "expected_subject", "其他"),
            (6, "action_id", "同意"),
            (7, "requestId", SCOPE + ".first"),
            (7, "flowState.clubName", "Other"),
            (7, "status", "Unverified"),
            (7, "submitted", False),
            (7, "readbackAfter", "Other"),
        ):
            with self.subTest(row=row, field=field), self.assertRaises(Blocked):
                self.history()
                self.turn.change_field(row, field, bad)
                self.verify()

    def test_no_recovery_without_a_fresh_answer_before_saving(self):
        for start, end in ((6, 8), (8, 10)):
            self.history()
            del self.turn.messages[start:end]
            with self.assertRaises(Blocked):
                self.verify()
        self.history()
        self.turn.messages[6:] = self.turn.messages[8:] + self.turn.messages[6:8]
        with self.assertRaises(Blocked):
            self.verify()

    def test_opening_terms_settles_only_the_failed_lookup(self):
        for action in (SALE, "Sell Now", "Sell Immediately"):
            self.history(action)
            self.verify()
            self.history(action, "Failed")
            self.assertFalse(self.problems())
            self.turn.change_field(1, "submitted", True)
            self.assertTrue(self.problems())

    def test_missing_or_unrelated_terms_cannot_clear_lookup_or_stale(self):
        for row, field, bad in (
            (7, "message", f"Submitted '{SALE}' on '{SUBJECT}': Opened."),
            (7, "readbackBefore", "Other"),
            (7, "readbackAfter", "Opened"),
            (7, "requestSaveBranchKey", "other"),
            (7, "receiptSource", "cached"),
            (7, "flowState.currentDate", "2033-07-14"),
            (7, "flowState.stage", "Daily"),
            (7, "flowState.activeDialog.immediateTransferFee", "€500万"),
            (7, "flowState.activeDialog.buttons", ["确定", "确定"]),
            (7, "flowState.activeDialog.dialogKey", ""),
            (7, "flowState.activeDialog.immediateTransferInstance", None),
            (7, "flowState.activeDialog.isOpen", False),
            (6, "action_id", "拒绝"),
            (6, "expected_subject", "Other"),
            (1, "flowState.saveBranchKey", "other"),
            (1, "readbackAfter", "Clicked"),
            (1, "receiptSource", "journal"),
        ):
            with self.subTest(row=row, field=field):
                self.history(SALE, "Failed")
                self.turn.change_field(row, field, bad)
                self.assertTrue(self.problems())
                self.history(SALE)
                self.turn.change_field(row, field, bad)
                with self.assertRaises(Blocked):
                    self.verify()

    def test_advance_step_default_requires_the_same_verified_interview(self):
        self.turn.press()
        first = self.turn.messages[0]
        calls = json.loads(first["tool_calls"])
        calls[0]["function"]["arguments"] = json.dumps({"request_id": "a1"})
        first["tool_calls"] = json.dumps(calls)
        self.assertFalse(self.problems())
        self.turn.change_field(0, "mode", "until_match")
        self.assertTrue(self.problems())
