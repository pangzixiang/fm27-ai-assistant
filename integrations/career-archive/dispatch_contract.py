"""Recognize the old promises screen misreported as Terms. Never infer a signing."""

from datetime import date
from itertools import pairwise

from dispatch_proof import no_submission_flags, unpack
from dispatch_receipts import (
    direct_matches,
    lookup_matches,
    scoped_request,
    steps_match,
    wait_hint,
    wholly_applied,
)

OFFER = "propose_contract_offer"
PANEL = "get_transfers_and_contracts"
FLOW = "get_game_flow_state"
TEXT = "get_screen_snapshot"
REPLY = "respond_conversation"
CHECK = "check_proposal"
FAULT = (OFFER, "submit_offer", "Unverified")
NOT_SENT = (
    "Could not verify the player, wage or available contract length. "
    "Offer not submitted. Read the current draft before taking action."
)

# The two paired reads have no side effects. Never mix a write or an answer with
# its observations, even if the returned rows happen to be in the right order.
GROUPS = (
    (PANEL,),
    (TEXT,),
    (TEXT,),
    (OFFER,),
    (CHECK,),
    (PANEL, FLOW),
    ("get_active_conversation",),
    (REPLY,),
    (PANEL, FLOW),
    (OFFER,),
    (CHECK,),
    (OFFER,),
    (CHECK,),
    (FLOW,),
)


def window(rows, offset, ambiguous):
    entries = []
    for group in GROUPS:
        row, items = rows[offset]
        if row["role"] != "assistant" or row["content"] or len(items) != len(group):
            return
        offset += 1
        for name, item in zip(group, items):
            result, _ = rows[offset]
            offset += 1
            if not (
                item
                and item["id"] not in ambiguous
                and isinstance(item["args"], dict)
                and result["role"] == "tool"
                and result["tool_call_id"] == item["id"]
                and item["function"]["name"]
                == result["tool_name"]
                == "mcp__fm27__" + name
            ):
                return
            value = unpack(result["content"])
            if (
                not isinstance(value, dict)
                or value.get("journalReplay")
                or value.get("error")
            ):
                return
            entries.append((item["args"], value, result["id"]))
    return entries


def read(entry, branch, args=None):
    query, result, _ = entry
    data = result.get("data")
    if (
        (args is None or query == args)
        and result.get("ok") is True
        and isinstance(data, dict)
        and all(
            layer.get("saveBranchKey", branch) == branch
            and layer.get("requestSaveBranchKey", branch) == branch
            and not layer.get("journalReplay")
            and not layer.get("receiptSource")
            and not layer.get("transient")
            and no_submission_flags(layer)
            for layer in (result, data)
        )
    ):
        return data
    return {}


def panel(entry, branch, player, name, *, promises=False):
    data = read(entry, branch, {"section": "contract_negotiation"})
    if (
        data.get("isActive") is True
        and data.get("playerMismatch") is False
        and type(data.get("playerId")) is int
        and data["playerId"] == player
        and data.get("playerName") == name
        and data.get("staffId") is None
        and not data.get("staffName")
        and not data.get("staffRole")
        and not data.get("note")
        and data.get("stage") == ("Promises" if promises else "Terms")
        and data.get("submittedToGame") is False
        and data.get("availableLengthYears") == []
        and not any(
            data.get(k)
            for k in (
                "wageText",
                "contractLength",
                "pendingInboxMessageId",
                "lastProposalId",
                "lastProposalOperation",
            )
        )
        and data.get("availableActions")
        == ["确定承诺" if promises else "建议约定", "取消协商"]
        and data.get("promises") == []
        and data.get("clauses") == []
        and data.get("playingTime")
        and data.get("agentComment")
    ):
        return data


def promise_page(pages, branch, name, playing_time):
    # The budget and player report can show other wages. Neither is a draft field.
    texts = []
    for index, page in enumerate(pages):
        args = page[0]
        data = read(page, branch)
        items = data.get("items")
        if not (
            args.get("section") == "text"
            and args.keys() <= {"section", "offset", "limit"}
            and type(args.get("offset", 0)) is int
            and args.get("offset", 0) == len(texts)
            and data.get("activeScreen") == "Portal"
            and data.get("scope") == "screen"
            and data.get("scanTruncated") is False
            and isinstance(items, list)
            and items
            and all(
                i.get("role") == "text" and isinstance(i.get("text"), str)
                for i in items
            )
        ):
            return False
        texts.extend(i["text"] for i in items)
        if data.get("nextOffset") != (None if index else len(texts)):
            return False
    return (
        all(p[1]["data"].get("matched") == len(texts) for p in pages)
        and {"合同谈判", name, "承诺", "增加承诺", "附加承诺", "建议约定", "取消协商"}
        <= set(texts)
        and not {"推荐条款", "确认协议", "提交报价", "合同期限"} & set(texts)
        and all(texts.count(t) == 1 for t in ("建议约定", "出场时间", "球员报告"))
        and ("出场时间", playing_time) in pairwise(texts)
        and ("球员报告", name) in pairwise(texts)
    )


def contract_step(start, check, actions, op, stage, player, name):
    args, wait, _ = start
    query, result, _ = check
    pid = wait.get("proposalId")
    rid = scoped_request(actions.scope, args)
    sent = op != "submit_offer"
    final = op == "finalize"
    fields = {
        "request_id",
        "title",
        "operation",
        "rationale",
        "player_id",
        "player_name",
    }
    if not sent:
        fields.update(("wage", "length_years"))
    elif not final:
        fields.add("playing_time")
    if not (
        rid
        and args.get("operation") == op
        and args.keys() <= fields
        and isinstance(args.get("title"), str)
        and args["title"].strip()
        and type(args.get("player_id", player)) is int
        and args.get("player_id", player) == player
        and args.get("player_name", name) == name
        and wait.get("ok") is True
        and wait.get("status") == "Processing"
        and wait.get("requestId") == rid
        and wait.get("saveBranchKey") == actions.branch
        and wait.get("requestSaveBranchKey", actions.branch) == actions.branch
        and wait.get("requestTool", OFFER) == OFFER
        and not wait.get("staleReason")
        and not wait.get("steps")
        and type(wait.get("completedSteps", 0)) is int
        and wait.get("completedSteps", 0) == 0
        and wait.get("firstFailedStep") is None
        and no_submission_flags(wait)
        and wait_hint(wait, actions.scope, pid, rid)
        and lookup_matches(
            query, result, actions.scope, actions.branch, OFFER, pid, rid
        )
        and pid not in actions.disputed
        and result.get("receiptSource") == "cached"
        and result.get("canRecheck") is False
        and type(wait.get("totalSteps")) is type(result.get("totalSteps")) is int
        and wait["totalSteps"] == result["totalSteps"] == 1
        and type(result.get("completedSteps")) is int
        and result["completedSteps"] == int(sent)
        and result.get("ok") is sent
        and (
            result.get("firstFailedStep") is None
            if sent
            else type(result.get("firstFailedStep")) is int
            and result["firstFailedStep"] == 1
        )
        and result.get("status") == ("Applied" if sent else "Unverified")
        and steps_match(OFFER, args, result)
        and len(result["steps"]) == 1
    ):
        return
    step = result["steps"][0]
    evidence = step.get("evidence")
    if not (
        step.get("title") == args["title"]
        and step.get("status") == result["status"]
        and step.get("submitted", sent) is sent
        and result.get("submitted", sent) is sent
        and result.get("submittedToGame", sent) is sent
        and step.get("submittedToGame") is sent
        and step.get("readbackUnsupported") is (not sent)
        and step.get("readbackAfter") == stage
        and step.get("readbackBefore") is None
        and step.get("verification") is None
        and step.get("nextAction") == (None if sent else PANEL)
        and "stepId" in step
        and step.get("alreadyConfigured") is (False if final else None)
        and all(
            step.get(k) is None
            for k in ("initialEvidence", "initialMessage", "initialReadbackAfter")
        )
        and isinstance(evidence, dict)
        and evidence.get("operation") == op
        and all(
            type(evidence.get(k)) is int and evidence[k] == player
            for k in ("requestedPlayerId", "observedPlayerId")
        )
        and evidence.get("stage") == stage
        and evidence.get("offerSubmitted") is final
        and all(
            evidence.get(k) is None
            for k in (
                "dialogKey",
                "reason",
                "requestedStaffId",
                "observedStaffId",
                "termsMatch",
            )
        )
    ):
        return
    if sent:
        if (
            wholly_applied(result)
            and result.get("nextAction") is None
            and result.get("recovery") is None
            and result.get("summary") in (None, "已全部应用并回读确认（共 1 项）。")
        ):
            return step
    elif (
        all(type(args.get(k)) is int and args[k] > 0 for k in ("wage", "length_years"))
        and no_submission_flags(result)
        and no_submission_flags(step)
        and type(result["timing"].get("submitMs")) is int
        and result["timing"]["submitMs"] == 0
        and step.get("message") == NOT_SENT
        and result.get("nextAction", FLOW) == FLOW
        and result.get("recovery", {}).get("resubmit") is False
        and result["recovery"].get("code", "verify_in_game") == "verify_in_game"
        and result["recovery"].get("tool", FLOW) == FLOW
        and result["recovery"].get("arguments", {}) == {}
        and result.get("summary")
        == f"「{args['title']}」未核实，未提交报价。{NOT_SENT}"
    ):
        return step


def agreed_promises(chat, answer, actions):
    current = read(chat, actions.branch, {})
    args, result, _ = answer
    key = current.get("conversationKey")
    rid = scoped_request(actions.scope, args)
    ended = "Submitted 'reply'; conversation ended."
    return (
        current.get("isActive") is True
        and current.get("conversationType") == "PlayerChat"
        and isinstance(key, str)
        and key.strip()
        and not current.get("speaker")
        and not current.get("promptText")
        and type(current["options"][0].get("index")) is int
        and current["options"][0].get("isEnabled") is True
        and current.get("options")
        == [{"index": 0, "text": "建议约定", "isEnabled": True}]
        and args.keys()
        == {"action", "expected_conversation_key", "option_index", "request_id"}
        and args.get("action") == "reply"
        and args.get("expected_conversation_key") == key
        and type(args.get("option_index")) is int
        and args["option_index"] == 0
        and rid
        and direct_matches(REPLY, args, result, actions.branch)
        and result.get("requestId") == rid
        and result.get("requestTool") == REPLY
        and result.get("requestSaveBranchKey") == actions.branch
        and result.get("receiptSource") == "execution"
        and result.get("canRecheck") is False
        and all(
            layer.get("ok") is True
            and layer.get("status") == "Applied"
            and layer.get("submitted") is True
            and layer.get("submittedToGame", True) is True
            and layer.get("readbackUnsupported") is False
            and layer.get("receiptSource", "execution") == "execution"
            and not layer.get("journalReplay")
            and not layer.get("error")
            and layer.get("canRecheck", False) is False
            and layer.get("readbackBefore") in (None, "")
            and layer.get("readbackAfter", "ConversationEnded") == "ConversationEnded"
            and layer.get("message", ended) == ended
            for layer in (result, result.get("result"))
        )
        and result["result"].get("readbackAfter") == "ConversationEnded"
        and result.get("conversation", {}).get("isActive") is False
        and result["conversation"].get("conversationType", "None") == "None"
        and result["conversation"].get("options", []) == []
    )


def same_day(entries, branch):
    first = read(entries[0], branch, {})
    day, club = first.get("currentDate"), first.get("clubName")
    epoch = entries[0][1].get("stateEpoch")
    if not (club and epoch and date.fromisoformat(day).isoformat() == day):
        return False
    rev = -1
    for index, entry in enumerate(entries):
        flow = read(entry, branch, {})
        reply = entry[1]
        done = index == 2
        if not (
            reply.get("transient") is False
            and reply.get("stateEpoch") == epoch
            and type(reply.get("stateRev")) is int
            and reply["stateRev"] > rev
            and flow.get("saveBranchKey") == branch
            and flow.get("clubName") == club
            and flow.get("currentDate") == day
            and flow.get("isLoaded") is True
            and all(
                flow.get(k) is False
                for k in ("isProcessing", "isDuringMatch", "isSaving")
            )
            and flow.get("stage") == ("Daily" if index else "Conversation")
            and flow.get("activeConversationType") == (None if index else "PlayerChat")
            and not flow.get("activeDialog")
            and flow.get("canContinue") is done
            and flow.get("continueState") == ("CanContinue" if done else "NeedAction")
            and type(flow.get("mustRespondCount")) is int
            and flow["mustRespondCount"] == int(not done)
            and flow.get("activeScreen", "Portal") == "Portal"
            and [b.get("kind") for b in flow.get("blockers")]
            == (
                []
                if done
                else ["MustRespondMessage"]
                if index
                else ["Conversation", "MustRespondMessage"]
            )
        ):
            return False
        rev = reply["stateRev"]
    return True


def recovery(entries, actions):
    (
        before,
        first,
        more,
        start,
        check,
        after,
        flow,
        chat,
        answer,
        updated,
        daily,
        promise,
        ready,
        finalize,
        sent,
        closed,
    ) = entries
    branch = actions.branch
    data = read(before, branch)
    player, name = data.get("playerId"), data.get("playerName")
    if not (
        type(player) is int and player > 0 and isinstance(name, str) and name.strip()
    ):
        return
    prior = panel(before, branch, player, name)
    current = panel(updated, branch, player, name, promises=True)
    if not (
        prior
        and current
        and prior == panel(after, branch, player, name)
        and promise_page((first, more), branch, name, prior["playingTime"])
        and same_day((flow, daily, closed), branch)
        and agreed_promises(chat, answer, actions)
    ):
        return
    missed = contract_step(start, check, actions, "submit_offer", "Terms", player, name)
    accepted = contract_step(
        promise, ready, actions, "set_promises", "ReadyToFinalize", player, name
    )
    submitted = contract_step(
        finalize, sent, actions, "finalize", "Submitted", player, name
    )
    if not (missed and accepted and submitted):
        return
    playing = promise[0].get("playing_time")
    prefix = f"Confirmed promises for '{name}' via '确定承诺 -> 合同谈判' (playing_time='{playing}'). Stage is now 'ReadyToFinalize'; wage="
    wage, sep, rest = accepted["message"].removeprefix(prefix).partition(", length=")
    length, agent, _ = rest.partition(", agent=")
    if not (
        playing
        and current["playingTime"] == playing + " (推荐)"
        and accepted["message"].startswith(prefix)
        and sep
        and wage.strip()
        and agent
        and length.strip()
        and submitted["message"].startswith(
            f"Contract offer finalized and submitted to '{name}' via '确认协议' (wage={wage}; length={length}; agent="
        )
        and len({e[1]["proposalId"] for e in (start, promise, finalize)}) == 3
        and len({s["stepId"] for s in (missed, accepted, submitted)}) == 3
    ):
        return
    ids = [e[1]["requestId"] for e in (start, answer, promise, finalize)]
    return ((*FAULT, start[1]["proposalId"]), check[2], ids)


def contract_recoveries(rows, ambiguous, actions):
    """Only close this exact symptom, leaving all unrelated failures intact."""
    if not actions.scope or not actions.branch:
        return
    for i, (_, items) in enumerate(rows):
        if not (
            i >= 6
            and len(items) == 1
            and items[0]
            and items[0]["function"]["name"] == "mcp__fm27__" + OFFER
            and isinstance(items[0]["args"], dict)
            and items[0]["args"].get("operation") == "submit_offer"
        ):
            continue
        try:
            entries = window(rows, i - 6, ambiguous)
            if entries and (proof := recovery(entries, actions)):
                yield proof
        except (ValueError, TypeError, IndexError, KeyError, AttributeError):
            continue
