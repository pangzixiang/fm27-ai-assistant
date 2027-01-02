"""Handover into a match can temporarily unbind the active save."""

import copy
import json
import unittest

from dispatch_match import verified_handover
from dispatch_proof import Blocked
from dispatch_writes import verify_completed_writes

SCOPE, BRANCH, EPOCH = "a" * 32, "career-1", "b" * 32
DAY = "2033-09-10"
MATCH = "Home_vs_Away_" + DAY
CONTROL = "control_match_flow"
TRANSITION, TALK, PITCH, READY, HALF = (
    "KickoffTransition",
    "PreMatchTeamTalk",
    "StepOntoThePitch",
    "KickOffReady",
    "FirstHalf",
)


def flow(stage="MatchDay", **fields):
    return {
        "saveBranchKey": BRANCH,
        "currentDate": DAY,
        "clubName": "Home",
        "nextMatchOpponent": "Away",
        "isLoaded": True,
        "isDuringMatch": False,
        "isSaving": False,
        "isProcessing": False,
        "stage": stage,
        "blockers": [{"kind": "MatchDay"}] if stage == "MatchDay" else [],
    } | fields


def panel(phase):
    buttons = {
        TRANSITION: [],
        TALK: ["proceed_stage"],
        PITCH: ["proceed_stage"],
        READY: ["kick_off", "proceed_stage"],
        HALF: ["resume"],
    }[phase]
    return {
        "isMatchDay": True,
        "isDuringMatch": True,
        "phase": phase,
        "isPaused": True,
        "minute": int(phase != HALF),
        "readiness": {TRANSITION: TRANSITION, HALF: "ReadyPaused"}.get(
            phase, "ActionRequired"
        ),
        "score": "Home 0-0 Away",
        "availableFlowActions": buttons + ["set_playback"],
        "isPanelOpen": False,
    }


def write(tool, key, args, **reply):
    return (
        tool,
        dict(args, request_id=key),
        {
            "status": "Applied",
            "submitted": True,
            "ok": True,
            "requestSaveBranchKey": BRANCH,
            "requestId": SCOPE + "." + key,
            "requestTool": tool,
            "canRecheck": False,
            "readbackUnsupported": False,
            "receiptSource": "execution",
        }
        | reply,
    )


def change(key, action, start, end, after=None):
    return write(
        CONTROL,
        key,
        {"action": action},
        result={
            "ok": True,
            "status": "Applied",
            "submitted": True,
            "readbackUnsupported": False,
            "readbackBefore": start + " (paused=True)",
            "readbackAfter": after or end + " (paused=True)",
        },
        matchDayFlow=panel(end) if not after else {},
    )


def wait(phase, rev):
    return (
        "wait_for_state_change",
        {"expected_save_branch": BRANCH, "until": "match_ready", "timeout_seconds": 12},
        {
            "ok": True,
            "transient": False,
            "stateRev": rev,
            "stateEpoch": EPOCH,
            "reason": {TRANSITION: "timeout", HALF: "match_ready"}.get(
                phase, "blocked"
            ),
            "flowState": flow(
                isDuringMatch=True,
                matchId=MATCH if phase in (READY, HALF) else "",
                matchPeriod="FirstHalf" if phase == HALF else "KickOff",
                matchIsPaused=True,
            ),
            "matchDayFlow": panel(phase),
        },
    )


def sample():
    key = "C" * 24
    lineup = change("a", "submit_team", "", "", "PreMatchLineup (dialog=Team)")
    lineup[2]["matchDayFlow"] = {
        "phase": "PreMatchLineup",
        "isMatchDay": True,
        "isDuringMatch": False,
        "availableFlowActions": ["respond_dialog"],
        "activeDialog": {
            "dialogKey": key,
            "isOpen": True,
            "title": "Team",
            "body": "Start?",
            "primaryLabel": "Yes",
            "buttons": ["No", "Yes"],
        },
    }
    answered = write(
        "respond_dialog",
        "b",
        {"action": "primary", "expected_dialog_key": key, "expected_title": "Team"},
        flowState=flow(continueState="Match"),
        readbackBefore="Team (body=Start?, buttons=No/Yes)",
        readbackAfter="Closed",
    )
    early = write(
        CONTROL,
        "c",
        {"action": "kick_off"},
        status="NotReady",
        reason="MatchHandover",
        ok=False,
        submitted=False,
        requestSaveBranchKey="no-save",
        phase=TRANSITION,
        readiness=TRANSITION,
        nextAction="get_match_day_flow",
        recovery={
            "code": "verify_in_game",
            "tool": "get_match_day_flow",
            "arguments": {},
            "resubmit": False,
        },
    )
    del early[2]["readbackUnsupported"]
    observed = (
        "get_match_day_flow",
        {},
        {"ok": True, "matchStateKey": "F" * 16, "data": panel(TRANSITION)},
    )
    started = change("f", "kick_off", READY, HALF)
    started[2]["matchDayFlow"]["readiness"] = TRANSITION
    return [
        lineup,
        answered,
        early,
        observed,
        wait(TALK, 12),
        change("d", "proceed_stage", TALK, PITCH),
        change("e", "proceed_stage", PITCH, TRANSITION),
        wait(TRANSITION, 15),
        wait(READY, 16),
        started,
        wait(HALF, 17),
        write(
            "manage_save_game", "save", {"operation": "save"}, flowState=flow("Daily")
        ),
    ]


def messages(calls):
    rows = []
    for n, (name, args, reply) in enumerate(calls):
        tool = "mcp__fm27__" + name
        call = {"id": n, "function": {"name": tool, "arguments": json.dumps(args)}}
        rows.extend(
            [
                {"role": "assistant", "tool_calls": json.dumps([call])},
                {
                    "role": "tool",
                    "tool_call_id": n,
                    "tool_name": tool,
                    "content": json.dumps({"result": reply}),
                },
            ]
        )
    return rows


def verified(calls, serial=None, index=2):
    return verified_handover(
        calls,
        serial or list(range(1, len(calls) + 1)),
        index,
        len(calls) - 1,
        SCOPE,
        BRANCH,
    )


class HandoverTests(unittest.TestCase):
    def test_actions_and_passive_poll_variants(self):
        calls = sample()
        before = copy.deepcopy(calls)
        self.assertTrue(verified(calls))
        self.assertEqual(calls, before)
        calls[1][1].update(action="button_label", button_label="Yes")
        calls[2][1]["request_id"] = SCOPE + ".c"
        calls[2][2].update(
            requestSaveBranchKey=BRANCH, message="未开球", optionalMeta=1
        )
        calls[8][1].pop("timeout_seconds")
        calls[8][1].update(after_rev=12, state_epoch=EPOCH)
        self.assertTrue(verified(calls))
        self.assertTrue(verified(calls[:3] + [calls[3]] + calls[3:7] + calls[8:]))
        self.assertTrue(verified(calls[:8] + [calls[7]] + calls[8:]))
        self.assertTrue(verified(calls[:3] + calls[7:]))
        self.assertTrue(verified(calls[:4] + calls[8:]))
        for _, _, reply in calls:
            for key in ("data", "matchDayFlow"):
                if "score" in reply.get(key, {}):
                    reply[key]["score"] = "Away 0-0 Home"
            if reply.get("flowState", {}).get("matchId"):
                reply["flowState"]["matchId"] = "Away_vs_Home_" + DAY
        self.assertTrue(verified(calls))

    def test_reject_changes_to_identity_or_submission(self):
        changes = [
            (0, "matchDayFlow.activeDialog.dialogKey", "B" * 24),
            (1, "readbackAfter", "Open"),
            (1, "flowState.clubName", "Else"),
            (1, "flowState.saveBranchKey", "foreign"),
            (1, "flowState.currentDate", "2033-09-08"),
            (2, "status", "Rejected"),
            (2, "submitted", 0),
            (2, "submitted", True),
            (2, "ok", True),
            (2, "requestSaveBranchKey", "other"),
            (2, "requestSaveBranchKey", None),
            (2, "reason", "Other"),
            (2, "phase", "Playing"),
            (2, "readiness", "ReadyPaused"),
            (2, "recovery.resubmit", True),
            (2, "requestId", "b" * 32 + ".c"),
            (2, "requestTool", "advance_game"),
            (2, "receiptSource", "cached"),
            (2, "journalReplay", True),
            (2, "canRecheck", True),
            (2, "steps", [{"submittedToGame": True}]),
            (2, "result", {"submitted": True}),
            (3, "data.score", "Away 0-0 Home"),
            (3, "data.availableFlowActions", ["kick_off"]),
            (3, "receiptSource", "cached"),
            (4, "flowState.nextMatchOpponent", "New"),
            (4, "flowState.clubName", "Other"),
            (4, "flowState.isProcessing", True),
            (4, "matchDayFlow.isPaused", False),
            (5, "result.readbackBefore", "wrong"),
            (5, "submitted", False),
            (5, "requestSaveBranchKey", "no-save"),
            (6, "result.submitted", False),
            (7, "transient", True),
            (7, "stateEpoch", "c" * 32),
            (7, "reason", "save_changed"),
            (8, "flowState.matchId", ""),
            (8, "matchDayFlow.matchId", "wrong"),
            (8, "matchDayFlow.saveBranchKey", "wrong"),
            (8, "submittedToGame", True),
            (8, "flowState.saveBranchKey", "other"),
            (8, "matchDayFlow.availableFlowActions", ["proceed_stage"]),
            (8, "matchDayFlow.minute", True),
            (9, "status", "Unverified"),
            (9, "result.requestSaveBranchKey", "other"),
            (9, "result.receiptSource", "journal"),
            (9, "result.requestTool", "respond_dialog"),
            (9, "result.status", "PartialStopped"),
            (9, "receiptSource", "journal"),
            (9, "requestSaveBranchKey", "no-save"),
            (9, "result.readbackAfter", "unknown"),
            (10, "matchDayFlow.score", "Home 1-0 Away"),
            (10, "flowState.matchId", "other"),
            (10, "flowState.matchPeriod", "KickOff"),
            (10, "flowState.currentDate", "2033-09-11"),
            (10, "stateRev", 16),
            (10, "stateEpoch", "e" * 32),
            (10, "reason", "timeout"),
            (11, "flowState.saveBranchKey", "other"),
            (11, "flowState.currentDate", "2033-09-09"),
            (11, "submitted", False),
        ]
        for index, path, value in changes:
            with self.subTest(index=index, path=path):
                calls = sample()
                target = calls[index][2]
                *parts, name = path.split(".")
                for part in parts:
                    target = target[part]
                target[name] = value
                self.assertFalse(verified(calls))

    def test_reject_wrong_or_reused_request_and_uncertain_intervening_actions(self):
        for i, change in [
            (1, {"action": "button_label", "button_label": "No"}),
            (2, {"action": "resume"}),
            (2, {"request_id": "q"}),
            (4, {"expected_save_branch": "foreign"}),
            (7, {"timeout_seconds": True}),
            (8, {"until": "changed"}),
            (8, {"after_rev": 1}),
            (8, {"state_epoch": "c" * 32, "after_rev": 1}),
            (9, {"request_id": "c"}),
        ]:
            with self.subTest(i=i, change=change):
                calls = sample()
                calls[i][1].update(change)
                self.assertFalse(verified(calls))
        calls = sample()
        for i in (0, 1, 4, 5, 6, 8, 9, 10, 11):
            self.assertFalse(verified(calls[:i] + calls[i + 1 :]), i)
        for i in range(11):
            s = list(range(1, len(calls) + 1))
            s[i] = 0
            self.assertFalse(verified(calls, s))
        for duplicate in (
            calls[2],
            calls[9],
            write("advance_game", "x", {}, status="UnknownOutcome"),
            ("get_game_flow_state", {}, {}),
        ):
            self.assertFalse(verified(calls[:7] + [duplicate] + calls[7:]))
        other = write("advance_game", "c", {})
        self.assertFalse(verified(calls[:-1] + [other] + calls[-1:]))

    def test_kickoff_is_unique_per_match_not_per_dispatch(self):
        calls = sample()
        fresh = change("other", "kick_off", READY, HALF)
        daily = (
            "get_game_flow_state",
            {},
            {
                "ok": True,
                "transient": False,
                "stateEpoch": EPOCH,
                "data": flow("Daily"),
            },
        )
        calls[-1][2]["flowState"]["currentDate"] = "2033-09-14"
        self.assertFalse(verified(calls[:-1] + [fresh, calls[-1]]))
        self.assertTrue(verified(calls[:-1] + [daily, fresh, calls[-1]]))
        daily[2]["data"]["currentDate"] = "2033-09-09"
        self.assertFalse(verified(calls[:-1] + [daily, fresh, calls[-1]]))
        self.assertTrue(verified([fresh, daily] + calls, index=4))
        self.assertFalse(verified([fresh] + calls, index=3))


class IntegrationTests(unittest.TestCase):
    def test_two_distinct_handovers_in_one_dispatch(self):
        first, second = sample()[:-1], sample()
        for _, args, reply in second:
            if "request_id" in args:
                args["request_id"] = "next-" + args["request_id"]
                reply["requestId"] = SCOPE + "." + args["request_id"]
            if "flowState" in reply:
                state = reply["flowState"]
                state["currentDate"] = "2033-09-14"
                if state.get("matchId"):
                    state["matchId"] = "Home_vs_Away_2033-09-14"
            if "stateRev" in reply:
                reply["stateRev"] += 100
        idle = {
            "ok": True,
            "transient": False,
            "stateEpoch": EPOCH,
            "data": flow("Daily"),
        }
        boundary = ("get_game_flow_state", {}, idle)

        def verify():
            rows = messages(first + [boundary] + second)
            verify_completed_writes(rows, "fm27-site-" + SCOPE, BRANCH, BRANCH)

        verify()
        for key, value in (
            ("transient", True),
            ("stateEpoch", "d" * 32),
            ("ok", False),
            ("data", flow("Daily", saveBranchKey="wrong")),
            ("data", flow("Daily", isDuringMatch=True)),
        ):
            saved = idle[key]
            idle[key] = value
            with self.subTest(key=key), self.assertRaises(Blocked):
                verify()
            idle[key] = saved

    def test_completed_writes_still_checks_every_other_receipt_and_save(self):
        def verify(rows, final=BRANCH):
            verify_completed_writes(rows, "fm27-site-" + SCOPE, BRANCH, final)

        calls = sample()
        rows = messages(calls)
        verify(rows)
        with self.assertRaises(Blocked):
            verify(rows, "other")
        for i in (1, 2, 3, 4, 5, 6, 8, 9, 10, 11):
            with self.subTest(result=i), self.assertRaises(Blocked):
                verify(rows[: 2 * i + 1] + rows[2 * i + 2 :])
        unknown = write("advance_game", "later", {}, status="UnknownOutcome")
        with self.assertRaises(Blocked):
            verify(messages(calls[:-1] + [unknown, calls[-1]]))
        with self.assertRaises(Blocked):
            verify(messages(calls + [write("advance_game", "later", {})]))
        mixed = copy.deepcopy(rows)
        mixed[6]["tool_calls"] = json.dumps(
            json.loads(mixed[6]["tool_calls"]) + json.loads(mixed[8]["tool_calls"])
        )
        del mixed[8]
        with self.assertRaises(Blocked):
            verify(mixed)
