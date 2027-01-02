"""Historical single-player contract recovery with synthetic, paired MCP rows."""

import json
import unittest
from copy import deepcopy

from dispatch_issues import missing

SCOPE, BRANCH = "a" * 32, "career-1"
OFFER, PANEL, FLOW = (
    "propose_contract_offer",
    "get_transfers_and_contracts",
    "get_game_flow_state",
)
ISSUE = (OFFER, "submit_offer", "Unverified")
PLAYER = "测试球员"
NOT_SENT = (
    "Could not verify the player, wage or available contract length. "
    "Offer not submitted. Read the current draft before taking action."
)


def proposal(operation, stage, message, n, **arguments):
    pid, rid = str(n) * 10, f"q{n}"
    args = dict(
        request_id=rid,
        title=operation,
        operation=operation,
        rationale="合同谈判",
        **arguments,
    )
    identity = {
        "proposalId": pid,
        "requestId": f"{SCOPE}.{rid}",
        "saveBranchKey": BRANCH,
        "totalSteps": 1,
    }
    sent = operation != "submit_offer"
    final = operation == "finalize"
    status = "Applied" if sent else "Unverified"
    start = (OFFER, args, dict(identity, status="Processing", ok=True))
    step = {
        "stepId": f"step{n}",
        "title": operation,
        "kind": "ManageContractOffer",
        "status": status,
        "message": message,
        "submittedToGame": sent,
        "readbackUnsupported": not sent,
        "readbackAfter": stage,
        "nextAction": None if sent else PANEL,
        "alreadyConfigured": False if final else None,
        "evidence": {
            "operation": operation,
            "requestedPlayerId": 42,
            "observedPlayerId": 42,
            "stage": stage,
            "offerSubmitted": final,
        },
    }
    result = dict(
        identity,
        ok=sent,
        status=status,
        canRecheck=False,
        receiptSource="cached",
        completedSteps=int(sent),
        firstFailedStep=None if sent else 1,
        timing={"name": OFFER, "proposalId": pid, "submitMs": 0},
        steps=[step],
    )
    if not sent:
        result.update(
            summary=f"「{operation}」未核实，未提交报价。{message}",
            recovery={"resubmit": False},
        )
    return [start], [("check_proposal", {"proposal_id": pid}, result)]


def flow(n):
    done = n == 3
    blockers = ["MustRespondMessage"] if not done else []
    if n == 1:
        blockers.insert(0, "Conversation")
    data = {
        "isLoaded": True,
        "currentDate": "2032-06-14",
        "clubName": "球队",
        "saveBranchKey": BRANCH,
        "isProcessing": False,
        "isSaving": False,
        "isDuringMatch": False,
        "stage": "Conversation" if n == 1 else "Daily",
        "activeConversationType": "PlayerChat" if n == 1 else None,
        "continueState": "CanContinue" if done else "NeedAction",
        "canContinue": done,
        "mustRespondCount": int(not done),
        "blockers": [{"kind": k} for k in blockers],
    }
    return (
        FLOW,
        {},
        {
            "ok": True,
            "data": data,
            "stateRev": n,
            "stateEpoch": "b" * 32,
            "transient": False,
        },
    )


def example():
    panel = {
        "isActive": True,
        "playerId": 42,
        "playerName": PLAYER,
        "playerMismatch": False,
        "stage": "Terms",
        "submittedToGame": False,
        "availableLengthYears": [],
        "promises": [],
        "clauses": [],
        "availableActions": ["建议约定", "取消协商"],
        "playingTime": "替补",
        "agentComment": "请查看条件",
    }
    updated = dict(
        panel,
        stage="Promises",
        playingTime="常规先发 (推荐)",
        availableActions=["确定承诺", "取消协商"],
    )
    read = (PANEL, {"section": "contract_negotiation"}, {"ok": True, "data": panel})
    texts = [
        "合同谈判",
        PLAYER,
        "承诺",
        "增加承诺",
        "建议约定",
        "取消协商",
        "出场时间",
        "替补",
        "附加承诺",
        "球员报告",
        PLAYER,
    ]

    def page(offset):
        rows = [{"role": "text", "text": t} for t in texts[offset : offset + 8]]
        return [
            (
                "get_screen_snapshot",
                {"section": "text", "offset": offset, "limit": 8},
                {
                    "ok": True,
                    "data": {
                        "scope": "screen",
                        "activeScreen": "Portal",
                        "scanTruncated": False,
                        "matched": len(texts),
                        "items": rows,
                        "nextOffset": None if offset else 8,
                    },
                },
            )
        ]

    key = "B" * 24
    chat = {
        "conversationKey": key,
        "isActive": True,
        "conversationType": "PlayerChat",
        "options": [{"index": 0, "text": "建议约定", "isEnabled": True}],
    }
    reply = {
        "ok": True,
        "status": "Applied",
        "submitted": True,
        "readbackUnsupported": False,
    }
    response = dict(
        reply,
        result=dict(reply, readbackAfter="ConversationEnded"),
        requestTool="respond_conversation",
        requestId=SCOPE + ".q2",
        requestSaveBranchKey=BRANCH,
        receiptSource="execution",
        canRecheck=False,
        conversation={"isActive": False},
    )
    confirmed = f"Confirmed promises for '{PLAYER}' via '确定承诺 -> 合同谈判' (playing_time='常规先发'). Stage is now 'ReadyToFinalize'; wage=€800/周, length=3 年, agent='同意'."
    submitted = f"Contract offer finalized and submitted to '{PLAYER}' via '确认协议' (wage=€800/周; length=3 年; agent='请等候')."
    return [
        [read],
        page(0),
        page(8),
        *proposal("submit_offer", "Terms", NOT_SENT, 1, wage=650, length_years=3),
        [deepcopy(read), flow(1)],
        [("get_active_conversation", {}, {"ok": True, "data": chat})],
        [
            (
                "respond_conversation",
                {
                    "action": "reply",
                    "expected_conversation_key": key,
                    "option_index": 0,
                    "request_id": "q2",
                },
                response,
            )
        ],
        [
            (PANEL, {"section": "contract_negotiation"}, {"ok": True, "data": updated}),
            flow(2),
        ],
        *proposal(
            "set_promises", "ReadyToFinalize", confirmed, 3, playing_time="常规先发"
        ),
        *proposal("finalize", "Submitted", submitted, 4),
        [flow(3)],
    ]


def messages(groups):
    rows = []
    for group in groups:
        calls = []
        rows.append({"role": "assistant", "id": len(rows), "content": ""})
        for tool, args, value in group:
            name = "mcp__fm27__" + tool
            calls.append(
                {
                    "id": len(rows),
                    "function": {"name": name, "arguments": json.dumps(args)},
                }
            )
            rows.append(
                {
                    "role": "tool",
                    "id": len(rows),
                    "tool_name": name,
                    "tool_call_id": len(rows),
                    "content": json.dumps({"result": value}),
                }
            )
        rows[-1 - len(group)]["tool_calls"] = json.dumps(calls)
    return rows


def problems(groups):
    return missing(messages(groups), request="fm27-site-" + SCOPE, branch=BRANCH)


class ContractRecovery(unittest.TestCase):
    def test_only_complete_promises_sequence_explains_the_unsent_offer(self):
        groups = example()
        self.assertFalse(problems(groups))
        for n in (0, 1, 2, 5, 6, 7, 8, 9, 10, 11, 12, 13):
            with self.subTest(missing_group=n):
                self.assertIn(ISSUE, problems(groups[:n] + groups[n + 1 :]))
        for index in (5, 8):
            bad = deepcopy(groups)
            bad[index].reverse()
            self.assertIn(ISSUE, problems(bad))
        self.assertIn(ISSUE, problems(groups + [groups[7]]))
        self.assertIn(
            ISSUE, problems(groups[:7] + [groups[7] + groups[8]] + groups[9:])
        )

    def test_conflicting_identity_terms_or_submission_preserve_the_fault(self):
        for group, item, path, change in (
            (0, 0, "data.wageText", "€650"),
            (1, 0, "data.scanTruncated", True),
            (2, 0, "data.items.2.text", "其他人"),
            (3, 0, "saveBranchKey", "away"),
            (3, 0, "staleReason", "wrong player"),
            (3, 0, "completedSteps", False),
            (4, 0, "requestId", SCOPE + ".other"),
            (4, 0, "timing.submitMs", 8),
            (4, 0, "timing.submitMs", False),
            (4, 0, "firstFailedStep", True),
            (4, 0, "recovery.tool", OFFER),
            (4, 0, "steps.0.readbackBefore", "Submitted"),
            (4, 0, "steps.0.evidence.termsMatch", True),
            (4, 0, "steps.0.evidence.observedPlayerId", 42.0),
            (4, 0, "canRecheck", True),
            (4, 0, "steps.0.submittedToGame", True),
            (4, 0, "steps.0.message", "The draft may have changed."),
            (4, 0, "steps.0.readbackUnsupported", False),
            (4, 0, "steps.0.evidence.offerSubmitted", True),
            (5, 0, "data.contractLength", "3 年"),
            (5, 0, "data.availableLengthYears", [3]),
            (5, 0, "data.availableActions", ["推荐条款"]),
            (5, 1, "data.activeDialog", {"isOpen": True}),
            (6, 0, "data.options.0.text", "确认协议"),
            (6, 0, "data.options.0.index", False),
            (6, 0, "data.speaker", "另一人"),
            (7, 0, "result.submitted", False),
            (7, 0, "receiptSource", "cached"),
            (7, 0, "result.requestSaveBranchKey", "away"),
            (7, 0, "result.requestId", SCOPE + ".other"),
            (7, 0, "result.requestTool", "respond_dialog"),
            (7, 0, "result.journalReplay", True),
            (7, 0, "result.readbackBefore", "Submitted"),
            (7, 0, "result.submittedToGame", False),
            (7, 0, "conversation.options", [{"text": "确认协议"}]),
            (8, 0, "data.staffRole", "教练"),
            (8, 0, "data.lastProposalOperation", "finalize"),
            (8, 0, "data.note", "Dialog open"),
            (8, 0, "data.playerName", "其他人"),
            (8, 0, "data.playerId", 55),
            (8, 1, "stateEpoch", "c" * 32),
            (10, 0, "steps.0.evidence.stage", "Terms"),
            (10, 0, "steps.0.nextAction", PANEL),
            (10, 0, "steps.0.verification", "notApplied"),
            (10, 0, "steps.0.initialEvidence", {}),
            (10, 0, "steps.0.evidence.termsMatch", False),
            (10, 0, "steps.0.evidence.observedPlayerId", 55),
            (12, 0, "steps.0.alreadyConfigured", True),
            (12, 0, "recovery", {"resubmit": True}),
            (12, 0, "summary", "拒绝报价"),
            (12, 0, "steps.0.evidence.termsMatch", False),
            (12, 0, "steps.0.message", "Another player"),
            (12, 0, "steps.0.evidence.offerSubmitted", False),
            (13, 0, "data.currentDate", "2032-06-15"),
            (13, 0, "data.canContinue", False),
            (13, 0, "data.mustRespondCount", False),
            (13, 0, "data.activeScreen", "Other"),
            (13, 0, "data.saveBranchKey", "away"),
        ):
            with self.subTest(group=group, path=path):
                groups = example()
                node = groups[group][item][2]
                *keys, last = path.split(".")
                for k in keys:
                    node = node[int(k) if k.isdigit() else k]
                node[last] = change
                self.assertIn(ISSUE, problems(groups))

    def test_explicit_player_id_is_compatible_but_unrelated_terms_are_not(self):
        groups = example()
        for idx in (3, 9, 11):
            groups[idx][0][1].update(player_id=42, player_name=PLAYER)
        self.assertFalse(problems(groups))
        for idx, key, value in (
            (1, "filter", "建议约定"),
            (3, "player_id", 42.0),
            (7, "gesture", "smile"),
            (9, "wage", 700),
            (11, "length_years", 4),
            (11, "role", "教练"),
        ):
            with self.subTest(index=idx, key=key):
                changed = deepcopy(groups)
                changed[idx][0][1][key] = value
                self.assertIn(ISSUE, problems(changed))

    def test_other_failure_and_explicit_fault_are_never_suppressed(self):
        failure = [("get_squad", {}, {"status": "Failed", "ok": False})]
        self.assertIn(("get_squad", "", "Failed"), problems(example() + [failure]))
        rows = messages(example())
        rows.append(
            {
                "id": len(rows),
                "role": "assistant",
                "content": "【工具故障】propose_contract_offer 需核对球员",
                "tool_calls": "[]",
            }
        )
        self.assertTrue(missing(rows, request="fm27-site-" + SCOPE, branch=BRANCH))
