"""Evidence required before dispatching a successor. No RPCs and no retries."""

import json
import re
from datetime import date

from dispatch_issues import refreshed_inbox
from dispatch_match import verified_handover, verified_panel_close
from dispatch_proof import require, unpack
from dispatch_receipts import (
    confirmed_steps,
    direct_matches,
    distinct_steps,
    is_direct_write,
    lookup_key_matches,
    lookup_matches,
    resolved_timeout,
    scoped_request,
    steps_match,
    wait_hint,
)

PREFIX = "mcp__fm27__"


def scout_confirmed(request, following, scope, branch):
    """The original player menu and its single matching cost confirmation."""
    args, reply = request
    if len(following) != 2:
        return False
    (read, _, observed), (answer, action, accepted) = following
    before = observed.get("data") or {}
    dialog = before.get("activeDialog") or {}
    after = accepted.get("flowState") or {}
    details = reply.get("details") or {}
    label, player = args.get("player_name"), args.get("player_id")
    key = scoped_request(scope, action)
    return (
        args.get("operation") == details.get("requested") == "scout_player"
        and type(player) is int
        and player > 0
        and details.get("id") == player
        and "[PersonScoutPlayersClub]" in str(reply.get("message"))
        and isinstance(label, str)
        and label.strip()
        and reply.get("submitted") is True
        and reply.get("requestSaveBranchKey") == branch
        and read == "get_game_flow_state"
        and observed.get("ok") is True
        and observed.get("transient") is False
        and before.get("isLoaded") is True
        and before.get("stage") == "Dialog"
        and dialog.get("isOpen") is True
        and dialog.get("title") == action.get("expected_title") == "考察球员"
        and dialog.get("dialogKey")
        and dialog["dialogKey"] == action.get("expected_dialog_key")
        and dialog.get("primaryLabel") == "是"
        and dialog.get("buttons") == ["是", "否"]
        and str(dialog.get("body")).startswith(f"让球探组考察{label}?")
        and answer == "respond_dialog"
        and action.get("action") == "primary"
        and key
        and key == accepted.get("requestId")
        and key != reply.get("requestId")
        and accepted.get("requestSaveBranchKey") == branch
        and accepted.get("ok") is True
        and accepted.get("submitted") is True
        and accepted.get("status") == "Applied"
        and accepted.get("readbackAfter") == "Closed"
        and accepted.get("readbackBefore")
        == f"考察球员 (body={dialog['body']}, buttons=是/否)"
        and before.get("saveBranchKey") == after.get("saveBranchKey") == branch
        and before.get("clubName")
        and before["clubName"] == after.get("clubName")
        and before.get("currentDate")
        and before["currentDate"] == after.get("currentDate")
        and after.get("isLoaded") is True
        and after.get("stage") == "Daily"
        and not after.get("activeDialog")
    )


def handled_messages(args, result, following, scope, branch):
    """Continue stopped at mail. Prove where the next action actually started."""
    flow = result.get("flowState") or {}
    day = flow.get("currentDate")
    if not (
        args.get("mode", "step") in ("step", "until_match", "until_date")
        and result.get("ok") is False
        and result.get("submitted") is True
        and result.get("daysElapsed") == 0
        and result.get("requestSaveBranchKey") == branch
        and flow.get("isLoaded") is True
        and flow.get("clubName")
        and day
        and flow.get("stage") == "Daily"
        and flow.get("continueState") == "Messages"
        and flow.get("saveBranchKey") == branch
        and all(
            flow.get(k) is False for k in ("isDuringMatch", "isProcessing", "isSaving")
        )
        and not flow.get("activeDialog")
        and result.get("readbackBefore") == f"{day} (Messages)"
        and result.get("readbackAfter") == f"{day} (Daily / Messages)"
    ):
        return False
    for name, params, reply in following:
        if params.get("allow_navigation") is True:
            return False
        if name == "get_game_flow_state":
            current = reply.get("data") or {}
            # A settled game on the same day with the mail barrier gone is
            # independent evidence. This does not imply the date target was met.
            return (
                reply.get("ok") is True
                and reply.get("transient") is False
                and current.get("saveBranchKey") == branch
                and current.get("clubName") == flow["clubName"]
                and current.get("currentDate") == day
                and current.get("isLoaded") is True
                and current.get("stage") == "Daily"
                and current.get("continueState") == "CanContinue"
                and current.get("canContinue") is True
                and current.get("blockers") == []
                and current.get("mustRespondCount")
                == current.get("unreadInboxCount")
                == 0
                and all(
                    current.get(k) is False
                    for k in ("isSaving", "isProcessing", "isDuringMatch")
                )
                and not current.get("activeDialog")
                and not current.get("activeConversationType")
            )
        if name == "get_inbox":
            continue
        after = reply.get("flowState") or {}
        rid = scoped_request(scope, params)
        if not (
            name == "advance_game"
            and params.get("mode", "step") == args.get("mode", "step")
            and (
                args.get("mode", "step") != "until_date"
                or (
                    args.get("target_date")
                    and args["target_date"]
                    == params.get("target_date")
                    == after.get("currentDate")
                    and reply.get("targetReached") is True
                )
            )
            and rid
            and rid != result.get("requestId")
            and reply.get("requestId") == rid
            and reply.get("ok") is True
            and reply.get("status") == "Applied"
            and reply.get("submitted") is True
            and reply.get("requestSaveBranchKey") == branch
            and reply.get("readbackBefore")
            in (f"{day} (CanContinue)", f"{day} (Fixtures)")
            and after.get("clubName") == flow["clubName"]
            and after.get("saveBranchKey") == branch
            and after.get("isLoaded") is True
            and after.get("currentDate")
            and type(reply.get("daysElapsed")) is int
            and (
                reply["daysElapsed"] > 0
                or (
                    reply["daysElapsed"] == 0
                    and args.get("mode", "step") == "until_match"
                    and after.get("stage") == "MatchDay"
                    and after.get("continueState") == "Tactics"
                    and reply.get("targetReached") is True
                )
            )
        ):
            return False
        return (
            date.fromisoformat(after["currentDate"]) - date.fromisoformat(day)
        ).days == reply["daysElapsed"]
    return False


def same_json(observed, expected):
    """A numbered option is not a boolean, even where Python compares them equal."""
    return json.dumps(observed, sort_keys=True) == json.dumps(expected, sort_keys=True)


def press_answer(action, scope, branch, *, applied):
    """Return the visible choices for a fresh reply with a matching native result."""
    tool, args, receipt = action
    rid = scoped_request(scope, args)
    chat = receipt.get("conversation")
    if not (
        tool == "respond_conversation"
        and set(args)
        == {"action", "option_index", "expected_conversation_key", "request_id"}
        and args["action"] == "reply"
        and type(args["option_index"]) is int
        and 0 <= args["option_index"] < 5
        and isinstance(args["expected_conversation_key"], str)
        and re.fullmatch("[0-9A-F]{24}", args["expected_conversation_key"])
        and rid
        and isinstance(chat, dict)
        and chat.get("saveBranchKey", branch) == branch
        and chat.get("isActive") is True
        and chat.get("conversationType")
        == chat.get("title")
        in ("PlayerChat", "PressConference")
        and isinstance(chat.get("conversationKey"), str)
        and re.fullmatch("[0-9A-F]{24}", chat["conversationKey"])
        and isinstance(chat.get("speaker"), str)
        and chat["speaker"].strip()
        and chat.get("promptText") == ""
        and chat.get("transcriptTail") == []
        and chat.get("canEndTalk") is True
        and chat.get("canDelegateToAssistant") is False
        and chat.get("availableGestures") == chat.get("targetGroups") == []
        and isinstance(chat.get("options"), list)
        and len(chat["options"]) == 5
        and all(
            isinstance(option, dict)
            and type(option.get("index")) is int
            and option["index"] == i
            and option.get("isEnabled") is True
            and isinstance(option.get("text"), str)
            and option["text"].strip()
            for i, option in enumerate(chat["options"])
        )
    ):
        return None

    # Match both layers of this native result. Extra recovery, replay or conflict
    # metadata must not be mistaken for a fresh execution.
    result = {
        "ok": applied,
        "status": "Applied" if applied else "Unverified",
        "submitted": True,
        "readbackUnsupported": False,
        "message": (
            "Submitted 'reply'; conversation continues (5 options)."
            if applied
            else "Submitted 'reply' but FM27 did not change the conversation state (5 options)."
        ),
    }
    expected = {
        **result,
        "result": dict(result, readbackBefore="", readbackAfter=""),
        "conversation": chat,
        "requestId": rid,
        "requestTool": tool,
        "requestSaveBranchKey": branch,
        "receiptSource": "execution",
        "canRecheck": False,
    }
    if not applied:
        expected["nextAction"] = "get_active_conversation"
        expected["recovery"] = {
            "code": "verify_in_game",
            "tool": "get_active_conversation",
            "arguments": {},
            "resubmit": False,
        }
    texts = {option["text"].strip() for option in chat["options"]}
    if len(texts) == 5 and same_json(receipt, expected):
        return texts


def explicit_press_followup(action, chat, branch):
    """Bind the prompt to the current speaker, not the list of other journalists."""
    name, args, reply = action
    screen = reply.get("data")
    if not (
        name == "get_screen_snapshot"
        and args.get("section") == "text"
        and set(args) <= {"section", "limit"}
        and set(reply) == {"ok", "data"}
        and reply["ok"] is True
        and isinstance(screen, dict)
        and (
            screen.get("activeScreen") == "Messages"
            or screen.get("activeScreen")
            == chat["conversationType"]
            == "PressConference"
        )
        and screen.get("saveBranchKey", branch) == branch
        and screen.get("requestSaveBranchKey", branch) == branch
        and screen.get("scope") == "screen"
        and screen.get("scanTruncated") is False
        and isinstance(screen.get("items"), list)
        and all(
            isinstance(row, dict)
            and row.get("role") == "text"
            and isinstance(row.get("text"), str)
            for row in screen["items"]
        )
    ):
        return False
    rows = screen["items"]

    def named(label):
        return [row["text"] for row in rows if row.get("name") == label]

    progress = named("FinishedText")
    if (
        named("MainTabText") != ["新闻发布会"]
        or named("continue-text") != ["离开发布会"]
        or len(progress) != 1
    ):
        return False
    counts = re.fullmatch(r"媒体问题([1-9][0-9]?) ?\(共([1-9][0-9]?)条\)", progress[0])
    if not counts or int(counts[1]) >= int(counts[2]):
        return False
    positions = [i for i, row in enumerate(rows) if row["text"] == "肢体语言"]
    if len(positions) != 1 or positions[0] + 2 >= len(rows):
        return False
    label, mood, prompt = rows[positions[0] : positions[0] + 3]
    return (
        label.get("name") == mood.get("name") == prompt.get("name") == "text"
        and mood["text"] == chat["speaker"]
        and type(prompt.get("tableId")) is int
        and prompt["tableId"] > 0
        and type(prompt.get("rowIndex")) is int
        and prompt["rowIndex"] == 0
        and sum(
            row.get("tableId") == prompt["tableId"] and row.get("rowIndex") == 0
            for row in rows
        )
        == 1
        and re.fullmatch(r"公众希望你做出一个明确的回答。\s*\S.+[？?]", prompt["text"])
        is not None
    )


def answered_press_followup(actions, index, scope, branch):
    """Prove the follow-up was handled. The first reply remains Unverified."""
    previous, uncertain, read, screen, answered = actions[index - 1 : index + 4]
    before = press_answer(previous, scope, branch, applied=True)
    current = press_answer(uncertain, scope, branch, applied=False)
    after = press_answer(answered, scope, branch, applied=True)
    if not (before and before == current and after and after.isdisjoint(before)):
        return False

    replies = previous, uncertain, answered
    old, chat, new = (receipt["conversation"] for _, _, receipt in replies)
    keys = [args["expected_conversation_key"] for _, args, _ in replies]
    ids = [receipt["requestId"] for _, _, receipt in replies]
    if not (
        len(set(ids)) == 3
        and len({*keys, new["conversationKey"]}) == 4
        and keys[1:] == [old["conversationKey"], chat["conversationKey"]]
        and old["conversationType"] == new["conversationType"]
        and old["speaker"] != chat["speaker"]
        and same_json(chat, dict(old, speaker=chat["speaker"], conversationKey=keys[2]))
        and uncertain[1]["option_index"] != answered[1]["option_index"]
        and read[0] == "get_active_conversation"
        and read[1] == {}
        and same_json(read[2], {"ok": True, "data": chat})
        and explicit_press_followup(screen, chat, branch)
    ):
        return False
    return not any(
        scoped_request(scope, args) in ids
        or receipt.get("requestId") in ids
        or (
            tool == "respond_conversation"
            and args.get("expected_conversation_key") in keys
        )
        for i, (tool, args, receipt) in enumerate(actions)
        if i not in (index - 1, index, index + 3)
    )


def dialog_execution(args, reply, scope, branch, *, submitted):
    """Only a fresh direct receipt can establish whether the button was pressed."""
    rid = scoped_request(scope, args)
    flow = reply.get("flowState")
    if (
        rid
        and rid == reply.get("requestId")
        and reply.get("requestTool") == "respond_dialog"
        and reply.get("receiptSource") == "execution"
        and reply.get("canRecheck") is False
        and reply.get("submitted") is submitted
        and reply.get("ok") is submitted
        and reply.get("status") == ("Applied" if submitted else "Stale")
        and reply.get("readbackUnsupported") is False
        and not any(
            reply.get(k)
            for k in (
                "proposalId",
                "steps",
                "journalReplay",
                "flowStateNeedsRefresh",
                "submittedToGame",
                "transient",
                "reopened",
                "result",
                "alreadyConfigured",
                "error",
                "reason",
            )
        )
        and isinstance(flow, dict)
        and branch
        and reply.get("requestSaveBranchKey") == flow.get("saveBranchKey") == branch
        and reply.get("saveBranchKey", branch) == branch
    ):
        return flow


def refreshed_dialog(args, stale, following, scope, branch):
    """A rejected old key and a separately verified answer to the refreshed dialog."""
    before = dialog_execution(args, stale, scope, branch, submitted=False)
    dialog = before and before.get("activeDialog")
    old_key = args.get("expected_dialog_key")
    if not (
        isinstance(dialog, dict)
        and before.get("stage") == "Dialog"
        and dialog.get("isOpen") is True
        and isinstance(old_key, str)
        and re.fullmatch(r"[0-9A-F]{24}", old_key)
        and isinstance(dialog.get("dialogKey"), str)
        and re.fullmatch(r"[0-9A-F]{24}", dialog["dialogKey"])
        and old_key != dialog["dialogKey"]
        and isinstance(dialog.get("title"), str)
        and dialog["title"].strip()
        and args.get("expected_title") == dialog["title"]
        and isinstance(dialog.get("body"), str)
        and isinstance(dialog.get("buttons"), list)
        and dialog["buttons"]
        and all(isinstance(b, str) and b for b in dialog["buttons"])
        and stale.get("readbackBefore") is None
        and stale.get("readbackAfter") is None
    ):
        return False

    action = args.get("action")
    if action == "button_label":
        label = args.get("button_label")
    elif action in ("primary", "secondary", "cancel") and "button_label" not in args:
        label = dialog.get(action + "Label")
    else:
        return False
    if (
        not isinstance(label, str)
        or not label.strip()
        or dialog["buttons"].count(label) != 1
    ):
        return False

    def same_context(flow):
        return (
            isinstance(flow, dict)
            and flow.get("isLoaded") is True
            and flow.get("isSaving") is False
            and flow.get("isProcessing") is False
            and flow.get("saveBranchKey") == branch
            and type(flow.get("isDuringMatch")) is bool
            and flow["isDuringMatch"] is before.get("isDuringMatch")
            and all(
                isinstance(flow.get(k), str) and flow[k].strip()
                for k in ("currentDate", "clubName")
            )
            and (
                not flow["isDuringMatch"]
                or (isinstance(flow.get("matchId"), str) and flow["matchId"].strip())
            )
            and all(
                flow.get(k) == before.get(k)
                for k in ("currentDate", "clubName", "matchId", "matchPeriod")
            )
        )

    if not same_context(before):
        return False
    for name, params, reply in following:
        if name == "get_game_flow_state":
            current = reply.get("data")
            if not (
                reply.get("ok") is True
                and reply.get("transient") is False
                and same_context(current)
                and current.get("stage") == "Dialog"
                and current.get("activeDialog") == dialog
            ):
                return False
            continue
        if name != "respond_dialog":
            return False
        after = dialog_execution(params, reply, scope, branch, submitted=True)
        return (
            same_context(after)
            and reply["requestId"] != stale["requestId"]
            and params.get("expected_dialog_key") == dialog["dialogKey"]
            and params.get("expected_title") == dialog["title"]
            and action == params.get("action")
            and args.get("button_label") == params.get("button_label")
            and reply.get("readbackBefore")
            == f"{dialog['title']} (body={dialog['body']}, buttons={'/'.join(dialog['buttons'])})"
            and reply.get("readbackAfter") == "Closed"
            and isinstance(after.get("stage"), str)
            and after["stage"] not in ("", "Dialog")
            and after.get("activeDialog") is None
        )
    return False


def verify_transition_wait(actions, serial, index, last_save, branch):
    """Handle only the three native wait exits outside ordinary live observation."""
    _, args, result = actions[index]
    reason = result.get("reason")
    if reason not in ("match_changed", "not_in_match", "match_ended"):
        return False
    match = result.get("matchId")
    ended = reason == "match_ended"
    resumed = result.get("resumedBeforeWait")
    require(
        result.get("ok") is (reason != "match_changed")
        and result.get("triggered") is ended
        and result.get("pausedByTrigger") is False
        and result.get("isDuringMatch") is False
        and type(resumed) is bool
        and (not resumed or args.get("resume_first") is True)
        and isinstance(match, str)
        and not result.get("events")
        and not result.get("liveState")
        and not result.get("status")
        and not result.get("error")
        and not result.get("requestId")
        and not result.get("steps")
        and not result.get("submittedToGame")
        and result.get("submitted", False) is False,
        "比赛等待回执的状态或提交信息矛盾。",
    )
    if not ended and not match:
        # Both early exits precede the native resume call. The later match_changed
        # path carries a match id but can lose resumedBeforeWait in older plugins.
        require(
            not resumed
            and result.get("isPaused") is False
            and result.get("minute") == 0
            and result.get("events") == []
            and not result.get("activeDialog")
            and not result.get("period")
            and not result.get("score")
            and (
                reason == "not_in_match"
                or (
                    args.get("resume_first") is True and result.get("cursorSeq", 0) == 0
                )
            ),
            "无法核实比赛等待在恢复前结束。",
        )
        return True
    # A changing id at the final whistle can be the same fixture without its
    # date suffix. This is a *possible write*, so require a subsequent save.
    require(
        reason != "not_in_match"
        and index + 1 < last_save < len(actions)
        and serial[index] > 0
        and same_match_break(actions, index, last_save, branch, ended),
        "比赛等待期间场次变化，须核对同场中场或终场读回和之后的正式保存。",
    )
    return True


def same_match_break(actions, index, last_save, branch, ended):
    # The wait must be over before the next observations. Independent reads may
    # arrive in either order. Never search past an unrelated write for proof.
    phase = None
    left = False
    for name, params, observation in actions[index + 1 : last_save]:
        if name == "get_game_flow_state":
            break
        if name == "get_active_conversation":
            continue
        if name == "get_match_day_flow":
            panel = observation.get("data")
            if not (
                observation.get("ok") is True
                and isinstance(panel, dict)
                and panel.get("isDuringMatch") is True
                and panel.get("isPaused") is True
                and panel.get("phase") in ("HalfTime", "FullTime")
                and phase in (None, panel["phase"])
            ):
                return False
            phase = panel["phase"]
            continue
        if not (
            phase == "FullTime"
            and not left
            and name == "control_match_flow"
            and params.get("action") == "leave_match"
            and observation.get("ok") is True
            and observation.get("status") == "Applied"
            and observation.get("submitted") is True
            and (observation.get("matchDayFlow") or {}).get("phase") == phase
        ):
            return False
        left = True
    else:
        return False
    flow = observation.get("data")
    if not (
        name == "get_game_flow_state"
        and observation.get("ok") is True
        and observation.get("transient") is False
        and isinstance(flow, dict)
        and flow.get("isLoaded") is True
        and flow.get("saveBranchKey") == branch
        and flow.get("isProcessing") is False
        and flow.get("isSaving") is False
        and flow.get("isDuringMatch") is True
        and flow.get("matchPeriod") in ("FullTime", "HalfTime")
        and (not ended or flow["matchPeriod"] == "FullTime")
        and phase in (None, flow["matchPeriod"])
        and flow.get("matchIsPaused") is True
    ):
        return False
    fixture = flow.get("matchId")
    day = flow.get("currentDate")
    club, opponent = flow.get("clubName"), flow.get("nextMatchOpponent")
    if not all(isinstance(v, str) and v for v in (fixture, day, club, opponent)):
        return False
    teams = fixture.removesuffix("_" + day)
    if (
        teams == fixture
        or teams not in (f"{club}_vs_{opponent}", f"{opponent}_vs_{club}")
        or actions[index][2]["matchId"] not in ("", teams, fixture)
    ):
        return False
    # A tactics proposal may separate the last live observation and the wait.
    for tool, _, prior in reversed(actions[:index]):
        if tool == "wait_for_match_event":
            return (
                prior.get("ok") is True
                and prior.get("isDuringMatch") is True
                and prior.get("matchId") == fixture
            )
        if tool in ("get_game_flow_state", "respond_dialog"):
            state = prior.get("data" if tool == "get_game_flow_state" else "flowState")
            return (
                prior.get("ok") is True
                and isinstance(state, dict)
                and state.get("isDuringMatch") is True
                and state.get("matchId") == fixture
                and state.get("saveBranchKey") == branch
                and state.get("currentDate") == day
            )
        if tool == "control_match_flow" and (
            prior.get("ok") is True
            and prior.get("status") == "Applied"
            and (prior.get("matchDayFlow") or {}).get("phase") == "Penalties"
        ):
            continue
        if tool not in (
            "check_proposal",
            "propose_batch",
            "propose_match_tweak",
            "propose_match_substitution",
            "get_live_match_state",
            "get_match_day_flow",
        ):
            break
    return False


def schema_refusal(tool, args, result):
    """Only a complete client-side argument error proves that the RPC was not sent."""
    return result.keys() == {"error"} and any(
        re.fullmatch(
            re.escape(
                f"{param}: not a parameter of {PREFIX}{tool}. The tool was NOT invoked. Valid parameters: "
            )
            + r"[a-z_0-9, ]+\.",
            str(result["error"]),
        )
        for param in args
    )


def paired_actions(messages):
    """Keep write boundaries even when Hermes compacted unrelated observation text."""
    calls, seen = {}, set()
    actions, serial_runs = [], []
    single = False
    run = 0
    for row in messages:
        if row["role"] == "assistant":
            items = json.loads(row["tool_calls"] or "[]")
            # Reading the manual between observations does not touch FM27.
            if (
                not calls
                and len(items) == 1
                and items[0]["function"]["name"] == "skill_view"
            ):
                continue
            # In-order returns alone do not show the answer was chosen after both reads.
            single = (
                len(items) == 1
                and not calls
                and items[0]["function"]["name"].startswith(PREFIX)
            )
            if not single:
                run = 0
            for item in items:
                fn = item["function"]
                if not fn["name"].startswith(PREFIX):
                    continue
                tool = fn["name"][len(PREFIX) :]
                args = fn.get("arguments", {})
                if isinstance(args, str):
                    args = json.loads(args)
                require(isinstance(args, dict), "游戏操作参数不完整。")
                key = item.get("id")
                require(key is not None and key not in seen, "游戏调用编号缺失或重复。")
                seen.add(key)
                write = (
                    tool.startswith("propose_")
                    or tool in ("confirm_proposal", "cancel_proposal")
                    or is_direct_write(tool, args)
                )
                important = write or tool == "report_issue"
                if important:
                    require(
                        not any(v[2] for v in calls.values()),
                        "存在并行或缺少回执的游戏写入。",
                    )
                calls[key] = (tool, args, important)
            continue
        pair = calls.pop(row["tool_call_id"], None)
        if not pair:
            run = 0
            single = False
            if row["tool_name"] in (
                PREFIX + "get_active_conversation",
                PREFIX + "get_screen_snapshot",
            ):
                require(
                    row["tool_call_id"] not in seen, "游戏观察回执重复，须查原请求。"
                )
            # Status and save provenance are independently checked by verify_round.
            tool = row["tool_name"].removeprefix(PREFIX)
            require(
                tool.startswith(("get_", "list_", "search_")), "游戏回执缺少对应操作。"
            )
            continue
        tool, args, important = pair
        require(row["tool_name"] == PREFIX + tool, "游戏调用与回执工具不符。")
        result = {}
        if (
            important
            or tool
            in (
                "check_proposal",
                "get_game_flow_state",
                "get_active_conversation",
                "get_match_day_flow",
                "get_inbox",
                "wait_for_state_change",
            )
            or (tool == "get_screen_snapshot" and args.get("section") == "text")
        ):
            try:
                result = unpack(row["content"] or "")
            except (ValueError, TypeError, AttributeError, IndexError):
                pass
            if not isinstance(result, dict):
                result = {}
            require(result or not important, f"{tool} 回执不完整，须查原请求。")
        run = run + 1 if single else 0
        serial_runs.append(run)
        single = False
        actions.append((tool, args, result))
    for tool, _, important in calls.values():
        require(not important, f"{tool} 尚无回执，禁止重发。")
    return actions, serial_runs


def verified_timeout(tool, params, rid, scope, branch, following):
    """A transport timeout needs a complete, consistent result before any new write."""
    pid = total = ids = None
    for name, args, receipt in following:
        if name == "check_proposal":
            if receipt.get("requestId") != rid:
                if scoped_request(scope, args) == rid or (
                    pid and args.get("proposal_id") == pid
                ):
                    return False
                continue
            pid = pid or receipt.get("proposalId")
            status = receipt.get("status")
            count = receipt.get("totalSteps")
            if total is not None and total != count:
                return False
            if count is not None:
                if type(count) is not int or count <= 0:
                    return False
                total = count
            if status in ("Processing", "Queued"):
                if ids or not pending_lookup(
                    args, receipt, scope, branch, tool, pid, rid
                ):
                    return False
                continue
            if not (
                lookup_matches(args, receipt, scope, branch, tool, pid, rid)
                and steps_match(tool, params, receipt)
                and not receipt.get("journalReplay")
                and receipt.get("receiptSource") != "journal"
            ):
                return False
            if status == "PendingInGame":
                if not (
                    receipt.get("ok") is True
                    and confirmed_steps(receipt)
                    and all(
                        step.get("submittedToGame") is True for step in receipt["steps"]
                    )
                ):
                    return False
                current = [s.get("stepId") for s in receipt["steps"]]
                if not all(current) or ids is not None and current != ids:
                    return False
                ids = current
                continue
            return resolved_timeout(tool, params, receipt) and (
                ids is None or ids == [s.get("stepId") for s in receipt["steps"]]
            )
        if (
            is_direct_write(name, args)
            or name.startswith("propose_")
            or name in ("cancel_proposal", "confirm_proposal")
        ):
            break
    return False


def pending_lookup(query, reply, scope, branch, tool, pid, rid):
    """A progress poll is only an observation of the same unexecuted proposal."""
    return (
        isinstance(pid, str)
        and bool(re.fullmatch("[a-f0-9]{10}", pid))
        and reply.get("proposalId") == pid
        and reply.get("requestId") == rid
        and reply.get("ok") is True
        and reply.get("saveBranchKey") == branch
        and reply.get("requestSaveBranchKey", branch) == branch
        and reply.get("requestTool", tool) == tool
        and lookup_key_matches(query, scope, pid, rid)
        and wait_hint(reply, scope, pid, rid)
        and not reply.get("submitted")
        and not reply.get("submittedToGame")
        and not reply.get("firstFailedStep")
        and not reply.get("staleReason")
        and not reply.get("steps")
        and not reply.get("completedSteps")
    )


def verify_completed_writes(messages, request, branch, final_branch):
    """Settlement is independent of bug reporting. Never infer a write from a later save."""
    scope = (
        request[-32:] if re.fullmatch("fm27-site-[a-f0-9]{32}", request or "") else None
    )
    pending = {}
    observed = {}
    requests = {}
    actions, serial_runs = paired_actions(messages)
    last_save = max(
        (
            i
            for i, (name, params, _) in enumerate(actions)
            if name == "manage_save_game" and params.get("operation") == "save"
        ),
        default=len(actions),
    )
    tactics_open = False
    for index, (tool, args, result) in enumerate(actions):
        status = result.get("status")
        # A legacy resume may confirm edits while closing the tactics panel, even
        # when the following playback click reports submitted=false.
        playback = tool == "control_match_flow" and args.get("action") in (
            "resume",
            "proceed_stage",
        )
        auto_resume = (
            tool == "wait_for_match_event"
            and args.get("resume_first") is True
            and is_direct_write(tool, args)
        )
        if (
            tactics_open
            and (playback or auto_resume)
            and not schema_refusal(tool, args, result)
        ):
            require(
                playback and verified_panel_close(result, branch),
                "战术面板可能已提交，须核实关闭结果和实际战术，禁止重发。",
            )
        panel = (
            result.get("data")
            if tool == "get_match_day_flow"
            else result.get("matchDayFlow")
        )
        if (
            isinstance(panel, dict)
            and result.get("ok") is True
            and not result.get("transient")
            and not result.get("journalReplay")
            and not result.get("flowStateNeedsRefresh")
            and not result.get("cached")
            and result.get("saveBranchKey", branch)
            == panel.get("saveBranchKey", branch)
            == branch
            and result.get("receiptSource") not in ("cached", "journal")
            and type(panel.get("isPanelOpen")) is bool
        ):
            tactics_open = panel["isPanelOpen"] and panel.get("isDuringMatch") is True
        pid = result.get("proposalId")
        if status == "Busy":
            require(
                not result.get("submitted")
                and not result.get("submittedToGame")
                and not result.get("steps")
                and not result.get("completedSteps")
                and (
                    tool != "respond_conversation"
                    or "result" not in result
                    and result.get("ok", False) is False
                ),
                "忙碌回执存在提交记录。",
            )
            # This ID belongs to the blocker. It cannot identify the calling operation.
            continue
        if (
            tool == "check_proposal"
            and status in ("PendingInGame", "Unverified", "Applied")
            and isinstance(pid, str)
            and pid in observed
        ):
            owner, key, original, ids, params = observed[pid]
            require(
                lookup_matches(args, result, scope, original, owner, pid, key)
                and distinct_steps(result.get("steps"))
                and ids == [step.get("stepId") for step in result["steps"]]
                and steps_match(owner, params, result)
                and (
                    status == "Unverified"
                    or (result.get("ok") is True and confirmed_steps(result))
                ),
                f"{owner} 复查与原提案或步骤不一致。",
            )
        if tool in ("confirm_proposal", "cancel_proposal") and status == "Processing":
            # GameToolSession.Show(active) echoes the existing operation. This
            # does not prove a second submission, a cancellation, or a result.
            require(
                isinstance(pid, str)
                and pid in pending
                and args.get("proposal_id") == pid
                and (
                    tool == "cancel_proposal"
                    and set(args) == {"proposal_id"}
                    or tool == "confirm_proposal"
                    and type(args.get("preview_version")) is int
                    and args["preview_version"] == 1
                    and args.keys()
                    <= {"proposal_id", "preview_version", "queue_if_busy"}
                ),
                "提案控制回执与当前提案不符。",
            )
            name, rid, original, total, _ = pending[pid]
            require(
                pending_lookup(
                    {"proposal_id": pid}, result, scope, original, name, pid, rid
                )
                and (total is None or total == result.get("totalSteps")),
                "提案控制没有返回原请求的处理中状态。",
            )
            continue
        if tool == "check_proposal":
            if not isinstance(pid, str) or pid not in pending:
                continue
            name, rid, original, total, params = pending[pid]
            if status in ("Processing", "Queued"):
                require(
                    pending_lookup(args, result, scope, original, name, pid, rid)
                    and (total is None or total == result.get("totalSteps")),
                    f"{name} 轮询与原提案不符。",
                )
                continue
            require(
                lookup_matches(args, result, scope, original, name, pid, rid)
                and not result.get("journalReplay")
                and result.get("receiptSource") != "journal"
                and status
                in (
                    "Applied",
                    "PendingInGame",
                    "Unverified",
                    "Rejected",
                    "Cancelled",
                    "Failed",
                    "PartialStopped",
                )
                and result.get("ok")
                is (status in ("Applied", "PendingInGame", "Cancelled"))
                and (
                    status not in ("Applied", "PendingInGame")
                    or (
                        confirmed_steps(result)
                        and steps_match(name, params, result)
                        and (total is None or total == result.get("totalSteps"))
                    )
                ),
                f"{name} 查询身份或执行结果不符，须核实原提案。",
            )
            if status in ("PendingInGame", "Unverified") and distinct_steps(
                result.get("steps")
            ):
                observed[pid] = (
                    name,
                    rid,
                    original,
                    [step.get("stepId") for step in result["steps"]],
                    params,
                )
            del pending[pid]
            continue
        if tool == "manage_save_game" and args.get("operation") == "save":
            require(
                direct_matches(tool, args, result, final_branch),
                "正式保存的工具、分支或来源不符。",
            )
            require(not pending, "正式保存时还有未取得执行结果的提案。")
            if scope and "request_id" in args:
                key = scoped_request(scope, args)
                require(
                    key and result.get("requestId") == key and key not in requests,
                    "正式保存请求号不符或重复。",
                )
                requests[key] = (tool, args)
            continue
        proposal = tool.startswith("propose_") or tool in (
            "confirm_proposal",
            "cancel_proposal",
        )
        if not (proposal or is_direct_write(tool, args)):
            continue
        if schema_refusal(tool, args, result) or (
            tool == "wait_for_match_event"
            and verify_transition_wait(actions, serial_runs, index, last_save, branch)
        ):
            continue
        rid = scoped_request(scope, args)
        recorded = result.get("requestId")
        actual = result.get("requestSaveBranchKey") or result.get("saveBranchKey")
        if (
            tool.startswith("propose_")
            and rid
            and not status
            and result.keys() == {"error"}
            and str(result["error"]).startswith("MCP call failed: TimeoutError")
        ):
            require(
                index < last_save
                and rid not in requests
                and verified_timeout(
                    tool, args, rid, scope, branch, actions[index + 1 :]
                ),
                f"{tool} 超时且未核实全部步骤，须查原请求。",
            )
            requests[rid] = (tool, args)
            continue
        require(
            result.get("reason") not in ("RequestIdConflict", "RequestScopeMismatch"),
            f"{tool} 请求号发生冲突或不在本轮范围内，请查原号。",
        )
        if (
            tool == "control_match_flow"
            and status == "NotReady"
            and result.get("reason") == "MatchHandover"
        ):
            require(
                rid
                and rid == recorded
                and rid not in requests
                and not pending
                and branch == final_branch
                and verified_handover(
                    actions, serial_runs, index, last_save, scope, branch
                ),
                "开球交接缺少同场未提交、开球或保存证据，请核对原请求。",
            )
            # Preserve ownership even though the original button was never pressed.
            requests[rid] = (tool, args)
            continue
        if recorded:
            require(rid == recorded, f"{tool} 请求号不符，请查原号。")
            require(result.get("requestTool", tool) == tool, f"{tool} 回执工具不符。")
            require(
                actual in (branch, final_branch)
                and result.get("saveBranchKey", actual) == actual,
                f"{tool} 存档分支不符。",
            )
            require(
                recorded not in requests or requests[recorded] == (tool, args),
                "同一请求号对应不同游戏操作。",
            )
            if result.get("receiptSource") == "execution":
                require(recorded not in requests, f"{tool} 同一请求出现重复执行回执。")
            requests[recorded] = (tool, args)
        if status == "Stale" and tool == "respond_inbox_message":
            require(
                index < last_save < len(actions)
                and actual == branch == final_branch
                and refreshed_inbox(
                    args, result, actions[index + 1 : last_save], scope, actual
                ),
                "邮件已变化，未核实原操作未提交及同一邮件的新回执。",
            )
            continue
        if status == "Stale" and tool == "respond_dialog":
            # This accounts only for the original non-click. The new request still
            # goes through all ordinary write, identity and final save checks.
            require(
                index < last_save
                and refreshed_dialog(
                    args, result, actions[index + 1 : last_save], scope, actual
                ),
                "弹窗已变化，未核实原操作未提交及新弹窗已关闭，请查原号。",
            )
            continue
        if status in ("Processing", "Queued"):
            require(
                proposal
                and isinstance(pid, str)
                and pid
                and pid not in pending
                and pid not in observed
                and wait_hint(result, scope, pid, rid)
                and not result.get("steps")
                and not result.get("completedSteps")
                and not result.get("submitted")
                and not result.get("submittedToGame")
                and rid
                and rid == recorded
                and result.get("ok") is True
                and actual,
                f"{tool} 缺少可查的提案编号或请求号。",
            )
            total = result.get("totalSteps")
            require(
                total is None or (type(total) is int and total > 0),
                f"{tool} 提案步骤数无效。",
            )
            pending[pid] = (tool, rid, actual, total, args)
        require(
            status
            in (
                "Processing",
                "Queued",
                "Applied",
                "PendingInGame",
                "Failed",
                "Rejected",
                "Cancelled",
                "Unverified",
                "PartialStopped",
            )
            or (
                tool == "wait_for_match_event"
                and result.get("ok") is True
                and not status
                and result.get("reason")
                in ("timeout", "match_loading", "event", "checkpoint", "stage_break")
                and result.get("triggered")
                is (result["reason"] not in ("timeout", "match_loading"))
                and (
                    not result.get("resumedBeforeWait")
                    or args.get("resume_first") is True
                )
                and (
                    not result.get("pausedByTrigger")
                    or args.get("auto_pause_on_event") is not False
                )
                and not result.get("error")
                and isinstance(result.get("matchId"), str)
                and result["matchId"]
                and type(result.get("resumedBeforeWait")) is bool
                and type(result.get("pausedByTrigger")) is bool
            ),
            f"{tool} 没有可靠的执行结果，请查原号。",
        )
        if (
            proposal
            and status in ("PendingInGame", "Unverified")
            and isinstance(pid, str)
            and pid
            and recorded
            and distinct_steps(result.get("steps"))
        ):
            evidence = (
                tool,
                recorded,
                actual,
                [step.get("stepId") for step in result["steps"]],
                args,
            )
            require(
                observed.setdefault(pid, evidence) == evidence,
                "同一提案出现不一致的步骤。",
            )
        if proposal and status in ("Applied", "PendingInGame"):
            require(
                confirmed_steps(result) and steps_match(tool, args, result),
                f"{tool} 提案步骤与原请求不符或未提交。",
            )
        if not proposal and (
            tool == "respond_conversation"
            or status in ("Applied", "PendingInGame", "Unverified")
        ):
            require(
                direct_matches(
                    tool, args, result, actual or branch, final_branch=final_branch
                ),
                f"{tool} 原生回执与请求、分支或外层状态不一致。",
            )
        if status == "PendingInGame":
            require(
                result.get("submitted") is not False,
                f"{tool} 尚未提交，不能记为游戏待生效。",
            )
        if status in ("Applied", "PendingInGame", "Unverified"):
            require(
                result.get("ok") is (status != "Unverified"), f"{tool} 回执状态矛盾。"
            )
            if "request_id" in args:
                require(rid and rid == recorded, f"{tool} 缺少原始请求号。")
        if (
            status == "Unverified"
            and not proposal
            and (result.get("submitted") is not False or tool == "respond_conversation")
        ):
            require(
                rid
                and rid == recorded
                and (
                    (
                        tool == "manage_shortlist_and_scouting"
                        and scout_confirmed(
                            (args, result),
                            actions[index + 1 : index + 3],
                            scope,
                            actual,
                        )
                    )
                    or (
                        tool == "respond_conversation"
                        and actual
                        and actual == branch == final_branch
                        and 0 < index
                        and index + 3 < last_save < len(actions)
                        and serial_runs[index + 3] >= 5
                        and answered_press_followup(actions, index, scope, actual)
                    )
                    or (
                        tool == "advance_game"
                        and handled_messages(
                            args, result, actions[index + 1 :], scope, actual
                        )
                    )
                ),
                f"{tool} 操作结果待核，禁止重发。请查原请求和游戏实际状态。",
            )
        if index > last_save:
            require(
                result.get("submitted") is False
                and status in ("Failed", "Rejected", "Cancelled")
                and not any(
                    step.get("submittedToGame") for step in result.get("steps") or []
                ),
                f"保存后又有 {tool} 操作，须核实并重新正式保存。",
            )
    require(not pending, "本轮还有未取得执行结果的提案，请查原提案号。")
