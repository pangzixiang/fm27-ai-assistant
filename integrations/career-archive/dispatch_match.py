"""Cross-check native match flow, tactics and injury receipts."""

import re
from collections import Counter
from datetime import date

from dispatch_receipts import direct_matches, scoped_request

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


def _opening_args(args):
    # Full auto inserts pause_on_start=true. MCP clients can also send the
    # documented defaults for close_panel and reset_tweaks on other actions.
    return (
        args.keys()
        <= {"action", "request_id", "pause_on_start", "confirm_changes", "scope"}
        and args.get("pause_on_start", True) is True
        and args.get("confirm_changes", True) is True
        and args.get("scope", "all") == "all"
    )


def _read(reply):
    _require(
        reply["ok"] is True
        and not reply.get("transient")
        and not reply.get("flowStateNeedsRefresh")
        and not reply.get("cached")
        and not reply.get("journalReplay")
        and "status" not in reply
        and not (reply.keys() & WRITE_FIELDS)
    )


def _execution(call, scope, branch, uses, *, refused=False):
    tool, args, reply = call
    key = scoped_request(scope, args)
    _require(
        key
        and uses[key] == 1
        and reply["requestId"] == key
        and (REQUEST | {"canRecheck"}) <= reply.keys()
        and (refused or reply["readbackUnsupported"] is False)
    )
    _executed(reply, tool, branch, refused)
    return reply


def _executed(reply, tool, branch, refused=False):
    # Embedded game results and older MCP wrappers omit request annotations.
    allowed = (branch, "no-save") if refused else (branch,)
    _require(
        reply.get("requestTool", tool) == tool
        and reply.get("receiptSource", "execution") == "execution"
        and reply.get("canRecheck", False) is False
        and reply.get("requestSaveBranchKey", branch) in allowed
        and reply.get("saveBranchKey", branch) == branch
        and not reply.get("requiresRefreshAndRegenerate")
        and not reply.get("staleReason")
        and reply["ok"] is (not refused)
        and reply["submitted"] is (not refused)
        and reply["status"] == ("NotReady" if refused else "Applied")
        and not (reply.keys() & PROPOSAL)
        and not reply.get("journalReplay")
        and not reply.get("transient")
        and not reply.get("flowStateNeedsRefresh")
        and not reply.get("cached")
    )
    if not refused:
        _require(
            reply.get("readbackUnsupported", False) is False
            and reply.get("verification") in (None, "applied")
            and "reason" not in reply
        )
        if tool != CONTROL:
            _require("result" not in reply)


def _refusal(call, scope, branch, uses):
    tool, args, _ = call
    _require(tool == CONTROL and _opening_args(args) and args["action"] == "kick_off")
    reply = _execution(call, scope, branch, uses, refused=True)
    # GameToolCatalog returns this before invoking the executor. A missing save
    # binding alone says nothing about submission.
    _require(
        reply["reason"] == "MatchHandover"
        and reply["phase"] == reply["readiness"] == TRANSITION
        and reply["nextAction"] == "get_match_day_flow"
        and not (reply.keys() & OUTCOMES)
        and reply.get("verification") in (None, "notApplied")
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


def _control_result(reply, branch):
    # FinishCall promotes status and submission flags but leaves native
    # readback text inside result. Contradictory copies cannot prove a click.
    result = reply["result"]
    _executed(result, CONTROL, branch)
    _require(
        result.get("flowState") is None
        and reply.get("flowState") is None
        and result.get("requestId", reply.get("requestId")) == reply.get("requestId")
        and ("readbackUnsupported" in result) == ("readbackUnsupported" in reply)
        and all(
            reply[key] == result.get(key)
            for key in ("readbackBefore", "readbackAfter", "teamSubmitted")
            if key in reply
        )
    )
    return result


def _applied(call, scope, branch, uses):
    reply = _execution(call, scope, branch, uses)
    return reply["matchDayFlow"], _control_result(reply, branch)


def verified_panel_close(reply, branch=None):
    """Require the native confirmation and playback readback, even on older MCPs."""
    try:
        if branch is None:
            branch = reply.get("requestSaveBranchKey")
        # Old wrappers provided either no request metadata or just ID + branch.
        # The caller also matches these fields against the original arguments.
        fields = REQUEST | {"canRecheck"}
        present = fields.intersection(reply)
        if present:
            _require(
                branch
                and reply["requestId"]
                and (
                    present == {"requestId", "requestSaveBranchKey"}
                    or present == fields
                    and reply["readbackUnsupported"] is False
                )
            )
        _require(branch != "no-save")
        _executed(reply, CONTROL, branch)
        panel = reply["matchDayFlow"]
        result = _control_result(reply, branch)
        return (
            panel["isDuringMatch"] is True
            and type(panel["isPaused"]) is bool
            and panel.get("saveBranchKey", branch) == branch
            and panel["isPanelOpen"] is False
            and not panel.get("panelCloseAvailable")
            and not panel.get("activeDialog")
            and re.fullmatch(
                r"\w+ \(paused=(?:True|False), panelClosed=True\)",
                result["readbackBefore"],
            )
            is not None
            and result["readbackAfter"]
            == f"{panel['phase']} (paused={panel['isPaused']})"
        )
    except (ValueError, KeyError, TypeError, AttributeError):
        return False


def _injury_observation(evidence, start, target, stage):
    """Validate native substitution evidence at the paused injury stoppage."""
    slot, off, on = target
    source = "tacticsTableBeforeChange" if stage == "stagedInTactics" else "binding"
    return (
        isinstance(evidence, dict)
        and evidence.get("matchId") == start["matchId"]
        and evidence.get("stage") == stage
        and evidence.get("source") == source
        and evidence.get("hasLiveLineupReadback") is True
        and all(
            type(evidence.get(field)) is int and evidence[field] == expected
            for field, expected in (
                ("slotIndex", slot),
                ("outgoingPlayerId", off),
                ("incomingPlayerId", on),
                ("minute", start["minute"]),
                ("subsRemaining", start["subsRemaining"]),
                ("stoppagesRemaining", start["substitutionStoppagesRemaining"]),
            )
        )
    )


def verified_injury_steps(entries, panel, branch, start, target):
    """Check the two pending drafts and the lost original against one forced exit.

    The caller separately proves both proposal identities, the injury dialog,
    the vacant position and the actual XI before and after the change.
    """
    if not start.get("matchId"):
        return False
    for tool, args, reply, _ in entries + ([panel] if panel else []):
        if tool in (CONTROL, "respond_dialog") and not direct_matches(
            tool, args, reply, branch
        ):
            return False
        check = tool == "check_proposal"
        expected = "propose_match_substitution" if check else tool
        for layer in (
            reply,
            reply.get("result"),
            reply.get("data"),
            reply.get("liveState"),
            reply.get("flowState"),
            reply.get("matchDayFlow"),
        ):
            if layer is None:
                continue
            if (
                not isinstance(layer, dict)
                or layer.get("saveBranchKey", branch) != branch
                or layer.get("requestSaveBranchKey", branch) != branch
                or layer.get("requestTool", expected) != expected
                or layer.get("matchId", start["matchId"]) != start["matchId"]
                or layer.get("journalReplay")
                or layer.get("receiptSource") == "journal"
                or (
                    not check
                    and (
                        layer.get("cached")
                        or layer.get("receiptSource", "execution") != "execution"
                    )
                )
                or layer.get("staleReason")
                or layer.get("transient")
                or layer.get("flowStateNeedsRefresh")
            ):
                return False

    slot, off, on = target
    pending = f"#{on}（待生效）"
    checks = [reply for tool, _, reply, _ in entries if tool == "check_proposal"]
    if len(checks) != 3:
        return False
    steps = [reply["steps"][0] for reply in checks]
    # Rechecking a draft may change its current status, never its initial readback.
    if any(
        steps[0][field] != steps[1].get(field)
        for field in ("readbackBefore", "initialReadbackAfter", "initialEvidence")
        if field in steps[0]
    ):
        return False
    # Older builds had only the two native ID strings. Once evidence exists
    # every check must identify both players, the slot and the same fixture.
    native = any(
        "kind" in s
        or s.get("evidence") is not None
        or s.get("initialEvidence") is not None
        for s in steps
    )
    for step in steps:
        lost = step["status"] == "Unverified"
        if (
            (native and step.get("kind") != "MakeMatchSubstitution")
            or step.get("alreadyConfigured")
            or step.get("verification") == "notApplied"
            or step.get("readbackUnsupported")
            or step.get("readbackAfter") != (None if lost else pending)
        ):
            return False
        if native and not _injury_observation(
            step.get("evidence"), start, target, "unknown" if lost else "pendingInMatch"
        ):
            return False
        initial = step.get("initialEvidence")
        staged = isinstance(initial, dict) and initial.get("stage") == "stagedInTactics"
        if initial is not None and not _injury_observation(
            initial, start, target, "stagedInTactics" if staged else "pendingInMatch"
        ):
            return False
        if staged:
            # The tactics table returns names before the binding recheck.
            # The compressed ten-man lineup may show another player in this slot.
            if step.get("readbackBefore") != start["lineup"][slot][1] or not any(
                row[0] == on and row[1] == step.get("initialReadbackAfter")
                for row in start["bench"]
            ):
                return False
        elif (
            step.get("readbackBefore") != f"#{off}"
            or step.get("initialReadbackAfter", pending) != pending
        ):
            return False
    return True


def _lineup(submit, answer, scope, branch, uses):
    """Anchor the handover to the actual lineup dialog and its same-branch close."""
    _require(
        submit[0] == CONTROL
        and submit[1]["action"] == "submit_team"
        and _opening_args(submit[1])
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
        and panel.get("saveBranchKey", branch) == branch
        and result.get("teamSubmitted", False) is False
        and not panel.get("isPanelOpen")
        and not panel.get("panelCloseAvailable")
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
        and not panel.get("panelCloseAvailable")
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
            and result.get("saveBranchKey", branch) == branch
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
        _require(name == CONTROL and _opening_args(args) and epoch and stage != HALF)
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
