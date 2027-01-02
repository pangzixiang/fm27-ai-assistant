"""Verify an unsubmitted kickoff during a transient loss of the save binding."""

import re
from collections import Counter
from datetime import date

from dispatch_receipts import scoped_request

CONTROL = "control_match_flow"
TRANSITION = "KickoffTransition"
TALK = "PreMatchTeamTalk"
PITCH = "StepOntoThePitch"
READY = "KickOffReady"
HALF = "FirstHalf"

# A passive observation must not contain fields of a write or a replay.
PROPOSAL = {"steps", "proposalId", "submittedToGame", "error"}
REQUEST = {"requestId", "requestSaveBranchKey", "requestTool", "receiptSource"}
WRITE_FIELDS = PROPOSAL | REQUEST | {"submitted", "result"}
OUTCOMES = {"result", "flowState", "saveBranchKey", "matchDayFlow"} | {
    "readbackBefore",
    "readbackAfter",
}
DIALOG_ARGS = {"action", "request_id", "expected_title"} | {
    "expected_dialog_key",
    "button_label",
}


def _require(condition):
    if not condition:
        raise ValueError("Incomplete match handover")


def _read(reply):
    _require(
        reply["ok"] is True
        and not reply.get("transient")
        and not reply.get("journalReplay")
        and "status" not in reply
        and not (reply.keys() & WRITE_FIELDS)
    )


def _execution(call, scope, branch, uses, *, refused=False):
    tool, args, reply = call
    key = scoped_request(scope, args)
    allowed = (branch, "no-save") if refused else (branch,)
    _require(
        key
        and uses[key] == 1
        and reply["requestId"] == key
        and reply["requestTool"] == tool
        and reply["receiptSource"] == "execution"
        and reply["canRecheck"] is False
        and reply["requestSaveBranchKey"] in allowed
        and reply.get("saveBranchKey", branch) == branch
        and not reply.get("requiresRefreshAndRegenerate")
        and not reply.get("staleReason")
        and reply["ok"] is (not refused)
        and reply["submitted"] is (not refused)
        and reply["status"] == ("NotReady" if refused else "Applied")
        and not (reply.keys() & PROPOSAL)
        and not reply.get("journalReplay")
        and not reply.get("transient")
    )
    if not refused:
        _require(reply["readbackUnsupported"] is False and "reason" not in reply)
        if tool != CONTROL:
            _require("result" not in reply)
    return reply


def _refusal(call, scope, branch, uses):
    tool, args, _ = call
    _require(
        tool == CONTROL
        and args.keys() == {"request_id", "action"}
        and args["action"] == "kick_off"
    )
    reply = _execution(call, scope, branch, uses, refused=True)
    # GameToolCatalog returns this before invoking the executor. A missing save
    # binding alone says nothing about submission.
    _require(
        reply["reason"] == "MatchHandover"
        and reply["phase"] == reply["readiness"] == TRANSITION
        and reply["nextAction"] == "get_match_day_flow"
        and not (reply.keys() & OUTCOMES)
        and not reply.get("readbackUnsupported")
    )
    if "recovery" in reply:
        recovery = reply["recovery"]
        _require(
            recovery["code"] == "verify_in_game"
            and recovery["tool"] == "get_match_day_flow"
            and recovery["arguments"] == {}
            and recovery["resubmit"] is False
        )


def _flow(flow, branch, *, live):
    _require(
        flow["isLoaded"] is True
        and flow["saveBranchKey"] == branch
        and flow["stage"] == "MatchDay"
        and flow["isDuringMatch"] is live
        and flow["isSaving"] is False
        and flow["isProcessing"] is False
        and not flow.get("activeDialog")
        and not flow.get("activeConversationType")
        and [b["kind"] for b in flow["blockers"]] == ["MatchDay"]
    )
    day, club, opponent = (
        flow["currentDate"],
        flow["clubName"],
        flow["nextMatchOpponent"],
    )
    _require(
        date.fromisoformat(day).isoformat() == day
        and club.strip()
        and opponent.strip()
        and club != opponent
    )
    return day, club, opponent


def _applied(call, scope, branch, uses):
    reply = _execution(call, scope, branch, uses)
    result = reply["result"]
    _require(
        result["ok"] is True
        and result["submitted"] is True
        and result["status"] == "Applied"
        and result["readbackUnsupported"] is False
        and not (result.keys() & PROPOSAL)
        and "reason" not in result
        and not result.get("journalReplay")
        and result.get("requestTool", CONTROL) == CONTROL
        and result.get("receiptSource", "execution") == "execution"
        and not result.get("transient")
        and result.get("requestSaveBranchKey", branch)
        == result.get("saveBranchKey", branch)
        == branch
        and result.get("requestId", reply["requestId"]) == reply["requestId"]
    )
    return reply["matchDayFlow"], result


def _lineup(submit, answer, scope, branch, uses):
    """Anchor the handover to the actual lineup dialog and its same-branch close."""
    _require(
        submit[0] == CONTROL
        and submit[1]["action"] == "submit_team"
        and submit[1].keys() <= {"action", "request_id", "confirm_changes"}
        and answer[0] == "respond_dialog"
        and answer[1].keys() <= DIALOG_ARGS
    )
    panel, result = _applied(submit, scope, branch, uses)
    reply = _execution(answer, scope, branch, uses)
    dialog = panel["activeDialog"]
    title, primary = dialog["title"], dialog["primaryLabel"]
    method = answer[1]["action"], answer[1].get("button_label")
    _require(
        panel["phase"] == "PreMatchLineup"
        and panel["isMatchDay"] is True
        and panel["isDuringMatch"] is False
        and panel["availableFlowActions"] == ["respond_dialog"]
        and dialog["isOpen"] is True
        and isinstance(dialog["buttons"], list)
        and primary.strip()
        and dialog["buttons"].count(primary) == 1
        and method in (("primary", None), ("button_label", primary))
        and title.strip()
        and title == answer[1]["expected_title"]
        and re.fullmatch("[0-9A-F]{24}", dialog["dialogKey"])
        and dialog["dialogKey"] == answer[1]["expected_dialog_key"]
        and result["readbackAfter"] == f"PreMatchLineup (dialog={title})"
        and reply["readbackBefore"]
        == f"{title} (body={dialog['body']}, buttons={'/'.join(dialog['buttons'])})"
        and reply["readbackAfter"] == "Closed"
        and reply["flowState"]["continueState"] == "Match"
    )
    return _flow(reply["flowState"], branch, live=False)


def _panel(panel, score):
    phase = panel["phase"]
    buttons = panel["availableFlowActions"]
    _require(
        panel["isMatchDay"] is True
        and panel["isDuringMatch"] is True
        and panel["isPaused"] is True
        and not panel.get("activeDialog")
        and panel["isPanelOpen"] is False
        and panel["score"] == score
        and type(panel["minute"]) is int
        and panel["minute"] in (0, 1)
        and isinstance(buttons, list)
        and len(buttons) == len(set(buttons))
    )
    offered = set(buttons) - {"set_playback"}
    if phase == TRANSITION:
        _require(panel["readiness"] == TRANSITION and not offered)
    elif phase == HALF:
        _require(
            panel["readiness"] in (TRANSITION, "ReadyPaused") and offered == {"resume"}
        )
    else:
        _require(panel["readiness"] == "ActionRequired")
        if phase == READY:
            _require(offered in ({"kick_off"}, {"kick_off", "proceed_stage"}))
        else:
            _require(phase in (TALK, PITCH) and offered == {"proceed_stage"})
    return phase


def _wait(args, reply, branch, fixture, match, epoch, revision, score):
    _read(reply)
    timeout = args.get("timeout_seconds", 25)
    if "after_rev" in args or "state_epoch" in args:
        _require(
            args["state_epoch"] == reply["stateEpoch"]
            and type(args["after_rev"]) is int
            and 0 <= args["after_rev"] <= reply["stateRev"]
        )
    _require(
        args.keys() - {"after_rev", "state_epoch"}
        <= {"expected_save_branch", "until", "timeout_seconds"}
        and args["expected_save_branch"] == branch
        and args["until"] == "match_ready"
        and type(timeout) is int
        and 1 <= timeout <= 40
        and reply["transient"] is False
        and re.fullmatch("[0-9a-f]{32}", reply["stateEpoch"])
        and (not epoch or reply["stateEpoch"] == epoch)
        and type(reply["stateRev"]) is int
        and reply["stateRev"] >= revision
    )
    state = reply["flowState"]
    _require(reply.get("saveBranchKey", branch) == branch)
    phase = _panel(reply["matchDayFlow"], score)
    _require(
        _flow(state, branch, live=True) == fixture
        and state["matchIsPaused"] is True
        and state["matchPeriod"] == (HALF if phase == HALF else "KickOff")
        and state["matchId"] in ((match,) if phase in (READY, HALF) else ("", match))
        and reply["reason"]
        == {TRANSITION: "timeout", HALF: "match_ready"}.get(phase, "blocked")
    )
    return phase, reply["stateEpoch"], reply["stateRev"]


def _separate(calls, serial, branch, club, day, epoch, *, before):
    """An independently observed day off the pitch separates fixtures."""
    for (tool, params, result), run in zip(calls, serial, strict=True):
        _require(tool != CONTROL or params.get("action") != "kick_off")
        if tool != "get_game_flow_state" or not run or not result:
            continue
        flow = result.get("data") or {}
        if (
            result.get("ok") is True
            and result.get("transient") is False
            and result.get("stateEpoch") == epoch
            and flow.get("stage") == "Daily"
            and flow.get("isLoaded") is True
            and flow.get("isDuringMatch") is False
            and flow.get("isProcessing") is False
            and flow.get("isSaving") is False
            and not flow.get("matchId")
            and not flow.get("activeDialog")
            and flow.get("clubName") == club
            and flow.get("saveBranchKey") == branch
            and (date.fromisoformat(flow["currentDate"]) < date.fromisoformat(day))
            is before
        ):
            _read(result)
            return


def _verify(actions, serial, index, last_save, scope, branch):
    _require(
        re.fullmatch("[a-f0-9]{32}", scope)
        and branch.strip()
        and branch != "no-save"
        and 2 <= index < last_save < len(actions) == len(serial)
    )
    uses = Counter(scoped_request(scope, params) for _, params, _ in actions)
    start = index - 2
    _require(
        serial[start] > 0
        and all(serial[i] == serial[start] + i - start for i in (start + 1, index))
    )
    _refusal(actions[index], scope, branch, uses)
    fixture = _lineup(actions[start], actions[index - 1], scope, branch, uses)
    day, club, opponent = fixture
    # While the match id is still empty, both teams and home/away order must
    # already agree. Require the full native id before and after real kickoff.
    first = actions[index + 1][2]
    score = (first.get("data") or first["matchDayFlow"])["score"]
    home, away = (
        (club, opponent) if score == f"{club} 0-0 {opponent}" else (opponent, club)
    )
    _require(score == f"{home} 0-0 {away}")
    match = f"{home}_vs_{away}_{day}"
    epoch, revision = None, 0
    stage = TRANSITION
    seen = set()
    ready = False
    for n in range(index + 1, last_save):
        _require(serial[n] == serial[start] + n - start)
        name, args, reply = actions[n]
        for data in (reply.get("matchDayFlow"), reply.get("data")):
            if data:
                _require(
                    data.get("matchId", match) == match
                    and data.get("saveBranchKey", branch) == branch
                )
        if name == "get_match_day_flow":
            _read(reply)
            _require(
                not args
                and reply.get("saveBranchKey", branch) == branch
                and re.fullmatch("[0-9A-F]{16}", reply["matchStateKey"])
                and _panel(reply["data"], score) == stage
            )
            continue
        if name == "wait_for_state_change":
            phase, epoch, updated = _wait(
                args, reply, branch, fixture, match, epoch, revision, score
            )
            _require(phase == stage or stage == TRANSITION and phase != HALF)
            _require(phase not in seen)
            if phase == HALF:
                _require(
                    updated > revision
                    and reply["matchDayFlow"]["readiness"] == "ReadyPaused"
                )
                break
            ready = phase == READY
            revision, stage = updated, phase
            continue
        _require(
            name == CONTROL
            and args.keys() == {"action", "request_id"}
            and epoch
            and stage != HALF
        )
        panel, result = _applied(actions[n], scope, branch, uses)
        phase = _panel(panel, score)
        _require(
            result["readbackBefore"] == f"{stage} (paused=True)"
            and result["readbackAfter"] == f"{phase} (paused=True)"
        )
        if args["action"] == "kick_off":
            _require(ready and stage == READY and phase == HALF)
        else:
            _require(
                args["action"] == "proceed_stage"
                and stage in (TALK, PITCH)
                and (phase in (READY, TRANSITION) or stage == TALK and phase == PITCH)
            )
            seen.add(stage)
            if stage == PITCH:
                seen.add(TALK)
        ready, stage = False, phase
    else:
        return False
    # A dispatch can span several fixtures. An extra kickoff is not evidence
    # for this one, and needs its own independent boundary outside this window.
    _separate(
        reversed(actions[:start]),
        reversed(serial[:start]),
        branch,
        club,
        day,
        epoch,
        before=True,
    )
    _separate(actions[n + 1 :], serial[n + 1 :], branch, club, day, epoch, before=False)
    save, params, reply = actions[last_save]
    _require(save == "manage_save_game" and params["operation"] == "save")
    _execution(actions[last_save], scope, branch, uses)
    f = reply["flowState"]
    return (
        f["isLoaded"] is True
        and f["isDuringMatch"] is False
        and f["isSaving"] is False
        and not f.get("isProcessing")
        and f["saveBranchKey"] == branch
        and f["clubName"] == club
        and date.fromisoformat(f["currentDate"]) >= date.fromisoformat(day)
    )


def verified_handover(actions, serial, index, last_save, scope, branch):
    """Prove only the early non-click. The caller still verifies all other writes and the save."""
    try:
        return _verify(actions, serial, index, last_save, scope, branch)
    except (ValueError, KeyError, TypeError, AttributeError, IndexError):
        return False
