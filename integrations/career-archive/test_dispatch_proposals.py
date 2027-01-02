"""A proposal may still be pending on the first read after a transport timeout."""

import json
import re
import unittest
from pathlib import Path

from dispatch_issues import missing
from dispatch_proof import Blocked, verify_continued_writes
from dispatch_receipts import (
    ROUTES,
    SINGLE,
    is_direct_write,
    requested_steps,
    steps_match,
)
from dispatch_writes import verify_completed_writes
from test_dispatch import FILE, START, interrupted_match, pair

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


class ReceiptCoverage(unittest.TestCase):
    def test_routes_track_native_catalog(self):
        # CI has the full source. A deployed Python-only image uses the same
        # fixtures below without shipping the C# source files.
        root = (
            Path(__file__).resolve().parent.parent.parent / "src/Fm27AiAssistant.Core"
        )
        if not root.is_dir():
            self.skipTest("native catalogue checked in the source tree")
        agent = root / "Agent"
        src = (agent / "McpToolConsolidation.cs").read_text(encoding="utf-8")
        catalogs = {
            name: json.loads(schema)
            for name, schema in re.findall(r'Tool\("(propose_\w+)",.*?"""(.*?)"""', src)
        }
        self.assertEqual(
            set(catalogs),
            set(ROUTES)
            | {"propose_match_substitution", "propose_contract_offer", "propose_batch"},
        )
        for name, (key, choices) in ROUTES.items():
            expected = set(choices)
            if name == "propose_tactic_change":
                expected.add("batch")
            self.assertEqual(set(catalogs[name][key]["enum"]), expected, name)
        self.assertEqual(catalogs["propose_match_tweak"]["scope"]["default"], "team")
        registry = (agent / "AgentToolRegistry.cs").read_text(encoding="utf-8")
        self.assertEqual(
            set(re.findall(r'"(propose_\w+)"', registry)),
            set(SINGLE)
            | {
                "propose_batch",
                "propose_setup_wizard",
                "propose_tactic_change",
                "propose_squad_or_training_action",
            },
        )
        model = (root / "Models/ActionModels.cs").read_text(encoding="utf-8")
        kinds = set(
            re.findall(
                r"^\s+(\w+),?\s*$",
                model.split("enum AssistantActionKind", 1)[1].split("}", 1)[0],
                re.MULTILINE,
            )
        )
        direct = {
            "AdvanceGame",
            "ControlMatchFlow",
            "RespondDialog",
            "RespondInboxMessage",
            "RespondConversation",
            "ManageSaveGame",
            "HandleDugoutAdvice",
            "ResetMatchTweaks",
            "ManageShortlistAndScouting",
            "MovePlayerSquad",
        }
        expected = set(SINGLE.values()) | {"ApplyPreMatchTacticSlot"}
        for _, choices in ROUTES.values():
            expected.update(choices.values())
        self.assertEqual(kinds, expected | direct)
        for kind in direct:
            name = re.sub(r"(?<!^)(?=[A-Z])", "_", kind).lower()
            self.assertTrue(is_direct_write(name, {}), name)

    def test_every_route_accepts_its_own_kind_and_rejects_another(self):
        for tool, (key, choices) in ROUTES.items():
            for name, kind in choices.items():
                with self.subTest(tool=tool, name=name):
                    args = {key: name}
                    step = {"status": "Applied", "kind": kind, "submittedToGame": True}
                    self.assertTrue(steps_match(tool, args, {"steps": [step]}))
                    self.assertFalse(
                        steps_match(
                            tool,
                            args,
                            {"steps": [dict(step, kind="MakeMatchSubstitution")]},
                        )
                    )
        self.assertEqual(
            requested_steps("propose_match_tweak", {})[0][0], "ToggleTeamTacticalTweak"
        )

    def test_flattened_batch_and_native_training_shortcut(self):
        name = "propose_batch"
        training = {
            "operation": "individual_set",
            "target_player_ids": [4, 5],
            "additional_focus": "控制球权",
        }
        args = {
            "items": [
                {"tool": "propose_training_change", "arguments": training},
                {
                    "tool": "propose_tactic_change",
                    "arguments": {"operation": "set_mentality"},
                },
            ]
        }
        steps = [
            {
                "kind": "ApplyIndividualTraining",
                "stepId": str(p),
                "status": "Applied",
                "submittedToGame": True,
                "evidence": {
                    "requestedPlayerId": p,
                    "observedPlayerId": p,
                    "requestedValue": "控制球权",
                    "part": "focus",
                },
            }
            for p in (4, 5)
        ]
        steps.append(
            {
                "kind": "SetTacticMentality",
                "stepId": "6",
                "status": "Applied",
                "submittedToGame": True,
            }
        )
        self.assertTrue(steps_match(name, args, {"steps": steps}))
        for wrong in (
            steps[::-1],
            steps[:2],
            [steps[1], steps[0], steps[2]],
            [dict(steps[0], initialEvidence={"requestedPlayerId": 12}), *steps[1:]],
        ):
            self.assertFalse(steps_match(name, args, {"steps": wrong}))
        self.assertFalse(
            requested_steps(name, {"items": [{"tool": name, "arguments": args}]})
        )
        self.assertFalse(
            requested_steps(
                "propose_training_change", dict(training, target_player_ids=[4, 4])
            )
        )
        tactics = {
            "operation": "batch",
            "changes": [{"operation": "set_starter"}, {"operation": "set_mentality"}],
        }
        self.assertEqual(
            [k for k, _ in requested_steps("propose_tactic_change", tactics)],
            ["ApplyPreMatchLineupSlot", "SetTacticMentality"],
        )

    def test_uncertain_steps_must_belong_to_the_original_action(self):
        steps = receipt("Applied")["steps"]
        for changes in (
            {"kind": "ToggleTeamTacticalTweak"},
            {"evidence": {"incomingPlayerId": 42}},
            {"initialEvidence": {"slotIndex": False}},
            {"verification": "notApplied"},
        ):
            wrong = check(3, steps=[dict(steps[0], **changes), steps[1]])
            for first in (
                start(),
                start("timeout"),
                start() + check(2, "Unverified"),
                start() + check(2, "PendingInGame"),
            ):
                with self.subTest(changes=changes), self.assertRaises(Blocked):
                    verify(first + wrong)
            self.assertTrue(problems(start("timeout") + wrong))
            self.assertTrue(problems(start() + check(2, "Unverified") + wrong))
        for changes in ({"receiptSource": "journal"}, {"journalReplay": True}):
            item = pair(
                3,
                "check_proposal",
                {"request_id": "q28"},
                **receipt("Applied"),
                **changes,
            )
            with self.assertRaises(Blocked):
                verify(start("timeout") + item)
            self.assertTrue(problems(start("timeout") + item))

    def test_timed_out_lineup_accepts_only_the_proven_existing_pick(self):
        name = "propose_tactic_change"
        changes = [
            {
                "operation": "set_starter",
                "slot_index": slot,
                "player_id": pid,
                "player_name": f"Player {pid}",
            }
            for pid, slot in enumerate((6, 7, 9, 13, 16, 14), 101)
        ]
        args = {"operation": "batch", "request_id": "q28", "changes": changes}
        proof = {"slotIndex": 13, "requestedPlayerId": 104, "observedPlayerId": 104}
        steps = [
            {
                "kind": "ApplyPreMatchLineupSlot",
                "stepId": f"s{i}",
                "status": "Applied",
                "submittedToGame": True,
                "readbackUnsupported": False,
                "readbackAfter": f"Player {i} (#{i}) · MC",
            }
            for i in range(101, 107)
        ]
        steps[3].update(submittedToGame=False, alreadyConfigured=True, evidence=proof)
        applied = dict(
            receipt("Applied", tuple(s["stepId"] for s in steps)),
            steps=steps,
            timing={"name": name, "proposalId": PID},
            receiptSource="cached",
        )

        def rows(*, timeout=True, params=args, **override):
            initial = pair(
                1, name, params, status="Processing", **dict(IDENTITY, totalSteps=6)
            )
            if timeout:
                initial[1]["content"] = start("timeout")[1]["content"]
            return initial + pair(
                2, "check_proposal", {"request_id": "q28"}, **(applied | override)
            )

        for timeout in (False, True):
            verify(rows(timeout=timeout))
            self.assertFalse(problems(rows(timeout=timeout)))
        single = rows(
            params=dict(changes[3], request_id="q28"),
            steps=[steps[3]],
            totalSteps=1,
            completedSteps=1,
        )
        verify(single)
        self.assertFalse(problems(single))
        for change in (
            {"alreadyConfigured": False},
            {"flowStateNeedsRefresh": True},
            {"nextAction": "respond_dialog"},
            {"stopReason": "Busy"},
            {"readbackUnsupported": True},
            {"verification": "notApplied"},
            {"submittedToGame": True},
            {"readbackAfter": "Player 104 (#105)"},
            {"readbackAfter": "Other (#104)"},
            {"initialEvidence": proof},
            {"evidence": None},
            {"evidence": []},
            *(
                {"evidence": dict(proof, **{field: value})}
                for field in proof
                for value in (100, True, None, str(proof[field]))
            ),
        ):
            broken = [*steps[:3], dict(steps[3], **change), *steps[4:]]
            for timeout in (True, False):
                with (
                    self.subTest(change=change, timeout=timeout),
                    self.assertRaises(Blocked),
                ):
                    verify(rows(timeout=timeout, steps=broken))
            self.assertTrue(problems(rows(steps=broken)))
        # Even valid evidence for an existing slot cannot complete a truncated batch.
        partial = rows(
            timeout=False,
            status="PartialStopped",
            ok=False,
            steps=steps[:4],
            completedSteps=4,
        )
        self.assertIn((name, "batch", "PartialStopped"), problems(partial))
        self.assertIn(
            (name, "batch", "PartialStopped"),
            problems(partial + rows(timeout=False, receiptSource="recheck")[2:]),
        )
        legacy = [
            *steps[:3],
            dict(steps[3], evidence=None, alreadyConfigured=None),
            *steps[4:],
        ]
        verify(rows(timeout=False, steps=legacy))
        with self.assertRaises(Blocked):
            verify(rows(steps=legacy))
        self.assertTrue(problems(rows(steps=legacy)))
        for other in ({"player_id": 104}, {"slot_index": 13}, {"slot_index": 26}):
            params = dict(args, changes=[*changes[:-1], dict(changes[-1], **other)])
            with self.subTest(other=other), self.assertRaises(Blocked):
                verify(rows(params=params))
        mixed = rows(
            params=dict(args, changes=[*changes[:-1], {"operation": "set_role"}]),
            steps=[*steps[:-1], dict(steps[-1], kind="ApplyPreMatchRole")],
        )
        with self.assertRaises(Blocked):
            verify(mixed)
        self.assertTrue(problems(mixed))
        for bad in (
            {"receiptSource": "journal"},
            {"receiptSource": "unknown"},
            {"canRecheck": True},
            {
                "steps": [
                    {k: v for k, v in step.items() if k != "stepId"} for step in steps
                ]
            },
        ):
            with self.subTest(bad=bad), self.assertRaises(Blocked):
                verify(rows(**bad))
            self.assertTrue(problems(rows(**bad)))

    def test_existing_pick_in_a_native_batch_uses_the_slot_number_and_permanent_id(
        self,
    ):
        args = {
            "action_kind": "ApplyPreMatchLineupSlot",
            "target_player_id": 31,
            "parameters": {"slotIndex": "0", "playerName": " First "},
        }
        params = {
            "items": [{"tool": "propose_squad_or_training_action", "arguments": args}]
        }
        step = {
            "kind": "ApplyPreMatchLineupSlot",
            "stepId": "s1",
            "status": "Applied",
            "submittedToGame": False,
            "alreadyConfigured": True,
            "readbackUnsupported": False,
            "evidence": {
                "slotIndex": 0,
                "requestedPlayerId": 31,
                "observedPlayerId": 31,
            },
            "readbackAfter": "First (#31)",
        }
        self.assertTrue(steps_match("propose_batch", params, {"steps": [step]}))
        normalized = dict(args, parameters={"SlotIndex": "+000", "PlayerName": "First"})
        self.assertTrue(
            steps_match(
                "propose_squad_or_training_action", normalized, {"steps": [step]}
            )
        )
        for bad in (
            {"target_player_id": 32},
            {"parameters": {"slotIndex": "0", "SlotIndex": "1", "playerName": "First"}},
            {"parameters": {"slotIndex": "1", "playerName": "First"}},
            {"parameters": {"slotIndex": False, "playerName": "First"}},
        ):
            with self.subTest(bad=bad):
                self.assertFalse(
                    steps_match(
                        "propose_squad_or_training_action",
                        args | bad,
                        {"steps": [step]},
                    )
                )

    def test_timed_out_training_can_be_a_proven_no_op(self):
        name = "propose_training_change"
        params = {
            "request_id": "q28",
            "target_player_id": 81,
            "operation": "individual_set",
            "additional_focus": "控制球权",
        }
        original = pair(1, name, params)
        original[1]["content"] = start("timeout")[1]["content"]
        detail = {
            "operation": "individual_set",
            "part": "focus",
            "requestedPlayerId": 81,
            "observedPlayerId": 81,
            "boundPlayerId": None,
            "requestedValue": "控制球权",
            "actualValue": "控制球权",
        }
        step = {
            "kind": "ApplyIndividualTraining",
            "status": "Applied",
            "stepId": "x1",
            "submittedToGame": False,
            "alreadyConfigured": True,
            "readbackUnsupported": False,
            "readbackAfter": "控制球权",
            "evidence": detail,
        }

        def rows(**changes):
            return original + check(
                2,
                ids=("x1",),
                steps=[dict(step, **changes)],
                timing={"name": name, "proposalId": PID},
            )

        verify(rows())
        self.assertFalse(problems(rows()))
        for changes in (
            {"alreadyConfigured": None},
            {"readbackUnsupported": True},
            {"readbackAfter": "抢断"},
            {"readbackAfter": "抢断", "evidence": dict(detail, actualValue="抢断")},
            {"evidence": None},
            *(
                {"evidence": dict(detail, **{key: x})}
                for key, x in (
                    ("observedPlayerId", 22),
                    ("boundPlayerId", 22),
                    ("requestedValue", "抢断"),
                    ("part", "role"),
                )
            ),
        ):
            with self.subTest(changes=changes), self.assertRaises(Blocked):
                verify(rows(**changes))
            self.assertTrue(problems(rows(**changes)))

    def test_direct_results_conflict_with_their_own_request(self):
        for name, args, changed in (
            ("respond_inbox_message", {"message_id": "12"}, {"messageId": "13"}),
            ("advance_game", {}, {"flowState": {"saveBranchKey": "elsewhere"}}),
            ("respond_dialog", {}, {"flowState": {"saveBranchKey": "elsewhere"}}),
            ("respond_conversation", {}, {"result": {"status": "Failed"}}),
            ("control_match_flow", {}, {"result": {"submitted": False}}),
            ("move_player_squad", {"player_id": 4}, {"details": {"playerId": 3}}),
            ("manage_save_game", {"operation": "save"}, {"receiptSource": "journal"}),
            (
                "manage_save_game",
                {"operation": "save"},
                {"requestTool": "advance_game"},
            ),
        ):

            def call(name=name, args=args, **overrides):
                fields = {
                    "status": "Applied",
                    "submitted": True,
                    "requestId": SCOPE + ".q1",
                    "requestTool": name,
                    "requestSaveBranchKey": BRANCH,
                }
                return pair(
                    1, name, dict(args, request_id="q1"), **(fields | overrides)
                )

            verify(call())
            with self.subTest(name=name), self.assertRaises(Blocked):
                verify(call(**changed))

    def test_recovery_carries_the_original_proposal_across_turns(self):
        request = "fm27-site-" + SCOPE
        first, last, _ = interrupted_match(request)

        def update(row, **changes):
            body = json.loads(row["content"])
            body["result"].update(changes)
            return dict(row, content=json.dumps(body))

        first[-1] = update(first[-1], totalSteps=1)
        step = {
            "kind": "ToggleTeamTacticalTweak",
            "status": "PendingInGame",
            "stepId": "s",
            "submittedToGame": True,
        }
        last[1] = update(last[1], totalSteps=1, completedSteps=1, steps=[step])
        verify_continued_writes((first, last), request, BRANCH, FILE)
        for changes in (
            {"totalSteps": 2},
            {"steps": []},
            {"steps": [dict(step, kind="ManageShirtNumbers")]},
            {"journalReplay": True},
            {"requestTool": "propose_transfer_action"},
        ):
            with self.subTest(changes=changes), self.assertRaises(Blocked):
                verify_continued_writes(
                    (first, [last[0], update(last[1], **changes), *last[2:]]),
                    request,
                    BRANCH,
                    FILE,
                )

    def test_contract_on_an_open_page_still_has_a_bound_person(self):
        name = "propose_contract_offer"
        args = {"operation": "set_promises"}
        step = {
            "kind": "ManageContractOffer",
            "status": "Applied",
            "submittedToGame": True,
        }
        evidence = {
            "operation": "set_promises",
            "requestedPlayerId": 41,
            "observedPlayerId": 41,
        }
        self.assertTrue(
            steps_match(name, args, {"steps": [dict(step, evidence=evidence)]})
        )
        for wrong in (True, 42, "41", 0):
            bad = dict(step, evidence=dict(evidence, observedPlayerId=wrong))
            self.assertFalse(steps_match(name, args, {"steps": [bad]}))

    def test_controls_echoing_the_active_proposal_still_require_a_real_result(self):
        for name in ("confirm_proposal", "cancel_proposal"):
            args = {"proposal_id": PID}
            if name == "confirm_proposal":
                args["preview_version"] = 1
            echo = pair(2, name, args, status="Processing", **IDENTITY)
            verify(start() + echo + check(3))
            for bad in (
                echo + check(3),
                start() + echo,
                start()
                + pair(
                    2,
                    name,
                    args,
                    status="Processing",
                    **dict(IDENTITY, requestId=SCOPE + ".other"),
                )
                + check(3),
                start()
                + pair(
                    2,
                    name,
                    dict(args, proposal_id="1111111111"),
                    status="Processing",
                    **IDENTITY,
                )
                + check(3),
            ):
                with self.assertRaises(Blocked):
                    verify(bad)
