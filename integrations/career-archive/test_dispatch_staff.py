"""Receipts for refused and closed staff contract talks."""

import unittest

from dispatch_proof import Blocked, verify_continued_writes
from dispatch_staff import staff_exit, staff_rejection
from test_dispatch import FILE, START, interrupted_match, pair

renew = {
    "section": "staff",
    "operation": "renew",
    "staff_id": 72,
    "staff_name": "示例教练",
    "title": "续约",
}
exit_talks = {
    "operation": "walk_away",
    "staff_id": 72,
    "staff_name": "示例教练",
    "title": "退出",
}


def _receipt(pid, tool, title, message, readback, submitted, ok=False):
    status = "Applied" if ok else "Rejected"
    return {
        "proposalId": pid,
        "ok": ok,
        "status": status,
        "totalSteps": 1,
        "completedSteps": int(ok),
        "firstFailedStep": None if ok else 1,
        "timing": {"name": tool, "proposalId": pid, "submitMs": 0},
        "requiresRefreshAndRegenerate": False,
        "steps": [
            {
                "title": title,
                "message": message,
                "status": status,
                "submittedToGame": submitted,
                "readbackAfter": readback,
            }
        ],
    }


def refusal(pid):
    message = (
        "Staff member 示例教练 (#72) declined. 没有兴趣。 "
        "Staff declined. Use propose_contract_offer(walk_away) with staff_id and staff_name to exit."
    )
    panel = (
        "staffId=72, name=示例教练, role=未选择, stage=BrokenDown, wage=€0/周, "
        "length=未选择, actions=[退出会谈, 调整预算], feedback=没有兴趣。"
    )
    return dict(
        _receipt(pid, "propose_club_management", "续约", message, panel, True),
        summary=f"应用「续约」失败：{message}",
    )


def closed(pid, number=72):
    message = f"Closed the staff negotiation with 示例教练 (#{number})."
    return dict(
        _receipt(
            pid, "propose_contract_offer", "退出", message, "Panel closed", True, True
        ),
        summary=message,
    )


def unsubmitted(pid):
    message = (
        "Staff 'walk_away' not submitted. Check contract_negotiation for "
        "the exact staff ID, name, role, terms, stage and enabled action."
    )
    return dict(
        _receipt(pid, "propose_contract_offer", "退出", message, None, False),
        summary=f"「退出」已拒绝。{message}",
    )


def current(fixture, pid):
    """The gateway adds request-only Contract evidence when the panel is absent."""
    result = fixture(pid)
    result.update(receiptSource="cached", canRecheck=False)
    approach = fixture is refusal
    result["steps"][0].update(
        stepId="s" + pid,
        kind="ManageStaffAction" if approach else "ManageContractOffer",
        readbackUnsupported=False,
        evidence={
            "operation": "renew" if approach else "walk_away",
            "requestedStaffId": 72,
            "observedStaffId": 72 if approach else None,
            "stage": "BrokenDown" if approach else None,
            "offerSubmitted": False if approach else None,
        },
    )
    return result


class StaffReceipts(unittest.TestCase):
    def test_legacy_failure_summary_identifies_only_an_unclicked_exit(self):
        old = unsubmitted("a")
        old["steps"][0]["stepId"] = "s1"
        old["summary"] = "应用「退出」失败：" + old["steps"][0]["message"]
        tool = "propose_contract_offer"
        self.assertEqual(staff_rejection(tool, exit_talks, old), "unsubmitted")
        self.assertFalse(staff_exit(renew, exit_talks, old))
        new = current(unsubmitted, "b")
        new["summary"] = old["summary"]
        self.assertIsNone(staff_rejection(tool, exit_talks, new))
        old["steps"][0]["submittedToGame"] = True
        self.assertIsNone(staff_rejection(tool, exit_talks, old))

    def test_staff_panel_allows_grouped_amount_but_requires_a_decline(self):
        tool = "propose_club_management"
        reply = current(refusal, "a")
        step = reply["steps"][0]
        step["readbackAfter"] = step["readbackAfter"].replace("€0", "€1,900")
        self.assertEqual(staff_rejection(tool, renew, reply), "declined")
        for data, key in (
            (step, "readbackAfter"),
            (step, "message"),
            (reply, "summary"),
        ):
            data[key] = data[key].replace("没有兴趣", "我会尽快做出决定")
        self.assertIsNone(staff_rejection(tool, renew, reply))

    def test_contract_evidence_is_bound_to_the_exact_operation_and_staff(self):
        for fixture, args, outcome in (
            (refusal, renew, "declined"),
            (closed, exit_talks, True),
            (unsubmitted, exit_talks, "unsubmitted"),
        ):

            def verify(reply, fixture=fixture, args=args):
                if fixture is closed:
                    return staff_exit(renew, args, reply)
                return staff_rejection(reply["timing"]["name"], args, reply)

            self.assertEqual(verify(current(fixture, "a")), outcome)
            for key, value in (
                ("operation", "finalize"),
                ("requestedStaffId", 73),
                ("requestedStaffId", 72.0),
                ("observedStaffId", 73),
                ("requestedPlayerId", 72),
                ("observedPlayerId", 72),
                ("stage", "Submitted"),
                ("offerSubmitted", True),
                ("reason", "dialogOpen"),
                ("dialogKey", "other"),
                ("termsMatch", False),
            ):
                with self.subTest(fixture=fixture.__name__, key=key):
                    result = current(fixture, "a")
                    result["steps"][0]["evidence"][key] = value
                    self.assertFalse(verify(result))
            for key in ("kind", "stepId", "readbackUnsupported", "evidence"):
                with self.subTest(fixture=fixture.__name__, missing=key):
                    result = current(fixture, "a")
                    del result["steps"][0][key]
                    self.assertFalse(verify(result))

    def test_decline_and_close(self):
        reply = refusal("a")
        tool = "propose_club_management"
        self.assertEqual(staff_rejection(tool, renew, reply), "declined")
        self.assertTrue(staff_exit(renew, exit_talks, closed("b")))
        for changes in (
            {"staff_id": 73},
            {"staff_name": "另一个人"},
            {"title": "离开"},
            {"operation": "finalize"},
        ):
            with self.subTest(changes=changes):
                self.assertIsNone(staff_rejection(tool, dict(renew, **changes), reply))
                self.assertFalse(
                    staff_exit(renew, dict(exit_talks, **changes), closed("b"))
                )
        for old, new in (
            ("72", "73"),
            ("示例教练", "他人"),
            ("BrokenDown", "Submitted"),
            ("没有兴趣", "新报价"),
            ("退出会谈", "确认交易"),
        ):
            updated = refusal("a")
            updated["steps"][0]["readbackAfter"] = reply["steps"][0][
                "readbackAfter"
            ].replace(old, new)
            self.assertIsNone(staff_rejection(tool, renew, updated))
        self.assertFalse(staff_exit(dict(renew, staff_id=73), exit_talks, closed("b")))
        self.assertFalse(staff_exit(renew, exit_talks, unsubmitted("b")))

    def test_unsent_exit(self):
        tool = "propose_contract_offer"
        reply = unsubmitted("e")
        for args in (exit_talks, dict(exit_talks, role="教练")):
            self.assertEqual(staff_rejection(tool, args, reply), "unsubmitted")
        for changes in (
            {"player_id": 72},
            {"staff_id": 0},
            {"staff_name": ""},
            {"operation": "submit_offer"},
        ):
            self.assertIsNone(staff_rejection(tool, dict(exit_talks, **changes), reply))
        reply["steps"][0]["readbackAfter"] = "Panel closed"
        self.assertIsNone(staff_rejection(tool, exit_talks, reply))

    def test_contradictory_receipts(self):
        for fixture, args in (
            (refusal, renew),
            (closed, exit_talks),
            (unsubmitted, exit_talks),
        ):
            for path, value in (
                ("ok", None),
                ("status", "Unverified"),
                ("summary", ""),
                ("receiptSource", "journal"),
                ("journalReplay", True),
                ("canRecheck", True),
                ("requestTool", "other"),
                ("recovery", {"resubmit": True}),
                ("totalSteps", 2),
                ("totalSteps", True),
                ("firstFailedStep", 2),
                ("completedSteps", 2),
                ("timing.name", "other"),
                ("timing.proposalId", "other"),
                ("timing.submitMs", 1),
                ("timing.submitMs", False),
                ("submitted", fixture is unsubmitted),
                ("staleReason", "other"),
                ("step.submittedToGame", fixture is unsubmitted),
                ("step.title", "other"),
                ("step.stepId", " "),
                ("step.kind", "ManagePlayerTransferStatus"),
                ("step.verification", "notApplied"),
                ("step.readbackUnsupported", True),
                ("step.alreadyConfigured", True),
                ("step.initialEvidence", {"offerSubmitted": True}),
                ("step.message", ""),
                ("step.status", "Failed"),
            ):
                with self.subTest(case=fixture.__name__, path=path):
                    reply = fixture("id")
                    tool = reply["timing"]["name"]
                    key, _, field = path.partition(".")
                    if key == "step":
                        reply["steps"][0][field] = value
                    elif field:
                        reply[key][field] = value
                    else:
                        reply[key] = value
                    if fixture is closed:
                        self.assertFalse(staff_exit(renew, args, reply))
                    else:
                        self.assertIsNone(staff_rejection(tool, args, reply))


class ContinuedStaffTalks(unittest.TestCase):
    request = "fm27-site-" + "a" * 32

    def proposal(self, key, args, fixture):
        pid = "p" + key
        tool = (
            "propose_club_management"
            if fixture is refusal
            else "propose_contract_offer"
        )
        identity = {
            "requestId": self.request[-32:] + "." + key,
            "saveBranchKey": START["branch"],
        }
        return pair(
            key,
            tool,
            dict(args, request_id=key),
            **identity,
            proposalId=pid,
            status="Processing",
            totalSteps=1,
        ) + pair(
            "poll-" + key,
            "check_proposal",
            {"proposal_id": pid},
            **identity,
            **fixture(pid),
        )

    def setUp(self):
        self.before, after, _ = interrupted_match(self.request)
        self.poll, self.save = after[:2], after[2:]
        self.decline = self.proposal("d", renew, refusal)
        self.close = self.proposal("e", exit_talks, closed)
        other = dict(exit_talks, staff_id=85, staff_name="另一位职员")
        self.unsent = self.proposal("u", other, unsubmitted) + self.proposal(
            "v", dict(other, role="教练"), unsubmitted
        )

    def verify(self, rows):
        verify_continued_writes(
            (self.before, self.poll + self.decline + rows),
            self.request,
            START["branch"],
            FILE,
        )

    def test_verified_exit_and_two_unsent_clicks(self):
        self.verify(self.close + self.unsent + self.save)

    def test_decline_needs_same_person_exit_and_fresh_save(self):
        for label, rows in (
            ("missing", []),
            ("only request", self.close[:2]),
            (
                "same name, different ID",
                self.proposal(
                    "e", dict(exit_talks, staff_id=85), lambda pid: closed(pid, 85)
                ),
            ),
            ("same staff, unsubmitted", self.proposal("e", exit_talks, unsubmitted)),
            ("other unsubmitted", self.unsent),
            ("too late", self.unsent + self.close),
        ):
            with self.subTest(case=label), self.assertRaises(Blocked):
                self.verify(rows + self.save)
        for missing in (self.save[:2], self.save[2:]):
            with self.assertRaises(Blocked):
                self.verify(self.close + self.unsent + missing)
