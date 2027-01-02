"""A proposal may still be pending on the first read after a transport timeout."""

import json
import unittest

from dispatch_issues import missing
from dispatch_proof import Blocked
from dispatch_writes import verify_completed_writes
from test_dispatch import START, pair

SCOPE, BRANCH = "a" * 32, START["branch"]
PID = "0123456789"
STEPS = ("aaaa0001", "bbbb0002")
BATCH = {
    "title": "半场换人",
    "rationale": "替换两名轻伤球员",
    "request_id": "q28",
    "items": [
        {
            "tool": "propose_match_substitution",
            "arguments": {
                "off_player_id": n,
                "on_player_id": n + 20,
                "slot_index": n,
                "rationale": "轻伤",
            },
        }
        for n in (7, 8)
    ],
}
IDENTITY = {
    "proposalId": PID,
    "requestId": SCOPE + ".q28",
    "saveBranchKey": BRANCH,
    "totalSteps": 2,
}


def start(status="Processing"):
    rows = pair(1, "propose_batch", BATCH, status=status, **IDENTITY)
    if status == "timeout":
        rows[1]["content"] = json.dumps({"error": "MCP call failed: TimeoutError: 60s"})
    return rows


def receipt(status, ids=STEPS):
    steps = [
        {
            **({"stepId": key} if key is not None else {}),
            "kind": "MakeMatchSubstitution",
            "submittedToGame": True,
            "status": status,
        }
        for key in ids
    ]
    return dict(
        IDENTITY,
        status=status,
        ok=status != "Unverified",
        timing={"name": "propose_batch", "proposalId": PID},
        canRecheck=status != "Applied",
        totalSteps=len(steps),
        completedSteps=0 if status == "Unverified" else len(steps),
        firstFailedStep=1 if status == "Unverified" else None,
        steps=steps,
    )


def check(n, status="Applied", ids=STEPS, **changes):
    result = receipt(status, ids)
    return pair(
        n,
        "check_proposal",
        {"request_id": "q28"},
        receiptSource="recheck",
        **(result | changes),
    )


def answer(n, source="execution"):
    tool = "respond_inbox_message"
    return pair(
        n,
        tool,
        {
            "request_id": "q01",
            "message_id": "123",
            "action_id": "同意",
            "expected_subject": "签约",
        },
        status="Applied",
        submitted=True,
        requestTool=tool,
        requestId=SCOPE + ".q01",
        requestSaveBranchKey=BRANCH,
        receiptSource=source,
    )


def verify(rows):
    save = pair(
        9,
        "manage_save_game",
        {"operation": "save", "request_id": "s01"},
        status="Applied",
        submitted=True,
        requestId=SCOPE + ".s01",
        requestSaveBranchKey=BRANCH,
    )
    verify_completed_writes(rows + save, "fm27-site-" + SCOPE, BRANCH, BRANCH)


def problems(rows):
    messages = [{"id": i, "content": "", **row} for i, row in enumerate(rows)]
    return missing(messages, request="fm27-site-" + SCOPE, branch=BRANCH)


class ProposalReceipts(unittest.TestCase):
    def test_timeout_waits_for_recheck_of_the_same_submitted_steps(self):
        pending = check(2, "PendingInGame")
        verify(start("timeout") + pending + check(4))
        other = "9876543210"
        for name, followup in (
            ("no final result", []),
            ("different branch", check(4, saveBranchKey="other")),
            ("different request", check(4, requestId=SCOPE + ".q29")),
            (
                "different tool",
                check(4, timing={"name": "propose_transfer_action", "proposalId": PID}),
            ),
            (
                "different proposal",
                check(
                    4,
                    proposalId=other,
                    timing={"name": "propose_batch", "proposalId": other},
                ),
            ),
            ("different steps", check(4, ids=("aaaa0001", "cccc0003"))),
            ("intervening write", answer(3) + check(4)),
            (
                "unknown outcome",
                pair(
                    3,
                    "check_proposal",
                    {"request_id": "q28"},
                    ok=False,
                    status="UnknownOutcome",
                    requestId=IDENTITY["requestId"],
                )
                + check(4),
            ),
        ):
            with self.subTest(case=name), self.assertRaises(Blocked):
                verify(start("timeout") + pending + followup)

    def test_batch_result_preserves_announced_size_and_distinct_steps(self):
        for queued in ("Processing", "Queued"):
            for status in ("PendingInGame", "Applied"):
                with self.subTest(start=queued, result=status):
                    verify(start(queued) + check(2, status))
                    for ids in (("aaaa0001",), ("aaaa0001", "aaaa0001")):
                        with self.subTest(ids=ids), self.assertRaises(Blocked):
                            verify(start(queued) + check(2, status, ids=ids))

    def test_pending_recheck_cannot_replace_announced_steps(self):
        for first in (
            start() + check(2, "PendingInGame"),
            pair(1, "propose_batch", BATCH, **receipt("PendingInGame")),
        ):
            verify(first + check(3))
            for changed in (
                check(3, ids=STEPS[::-1]),
                check(3, ids=(None, None)),
                check(3, saveBranchKey="other"),
                check(3, completedSteps=1),
            ):
                with self.assertRaises(Blocked):
                    verify(first + changed)

    def test_unverified_clears_only_for_a_recheck_of_the_same_steps(self):
        original = start() + check(2, "Unverified")
        issue = ("propose_batch", "", "Unverified")
        self.assertIn(issue, problems(original))
        resolved = original + check(3)
        verify(resolved)
        self.assertFalse(problems(resolved))
        for ids in (
            ("cccc0003", "dddd0004"),
            ("bbbb0002", "aaaa0001"),
            ("aaaa0001", None),
            (None, None),
        ):
            with self.subTest(ids=ids):
                self.assertIn(issue, problems(original + check(3, ids=ids)))

    def test_initial_unverified_receipt_also_binds_rechecks(self):
        for ids in (STEPS, (None, None)):
            with self.subTest(ids=ids):
                initial = pair(
                    1,
                    "propose_batch",
                    BATCH,
                    receiptSource="execution",
                    **receipt("Unverified", ids),
                )
                self.assertFalse(problems(initial + check(2, ids=ids)))
                changed = ("cccc0003", "dddd0004")
                self.assertTrue(problems(initial + check(2, ids=changed)))
                intervening = check(2, "PendingInGame", ids=changed)
                self.assertTrue(problems(initial + intervening + check(3, ids=changed)))

    def test_inbox_replay_is_distinct_from_a_second_execution(self):
        for source in ("cached", "journal"):
            with self.subTest(source=source):
                verify(answer(1) + answer(2, source))
        with self.assertRaises(Blocked):
            verify(answer(1) + answer(2))
