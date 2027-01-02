"""Reconcile local FM27 tickets before the next context reset. Never replay a game action."""

import hashlib
import json
import re
import unicodedata
from collections import Counter, deque
from dataclasses import dataclass
from datetime import date

from collector import MCP
from dispatch_contract import FAULT as CONTRACT_FAULT
from dispatch_contract import contract_recoveries
from dispatch_match import verified_injury_steps
from dispatch_proof import (
    RENEWAL_MENU,
    Blocked,
    no_submission_flags,
    original_observation,
    transfer_lock,
    unpack,
    user_message,
)
from dispatch_receipts import (
    Actions,
    full_batch_recheck,
    is_direct_write,
    lookup_matches,
    resolved_timeout,
    same_wait,
    scoped_request,
    wait_hint,
    wholly_applied,
)

PREFIX = "mcp__fm27__"
TICKET = re.compile(r"[a-f0-9]{10}")
TOOL = re.compile(r"[a-z][a-z0-9_]{1,70}")


def round_messages(db, admission):
    start = user_message(db, admission)
    # Ordinary in-turn steering belongs to this admission. A subsequent chat does not.
    for row in db.execute(
        """SELECT id,role,display_kind,tool_name,tool_call_id,tool_calls,content
           FROM messages WHERE session_id=? AND id>? AND active=1 AND
           (role IN ('assistant','user') OR (role='tool' AND tool_name GLOB 'mcp__fm27__*'))
           ORDER BY id""",
        (start["session_id"], start["id"]),
    ):
        if row["role"] == "user":
            if row["display_kind"] != "steer":
                break
            continue
        if row["role"] == "tool":
            raw = original_observation(
                db, start["session_id"], row["id"], row["tool_name"], row["content"]
            )
            if raw != row["content"]:
                row = {**row, "content": raw}
        yield row


def report_key(args):
    """Only the same idempotency key on the same branch can resolve a lost filing."""
    key = args.get("issue_key")
    if isinstance(key, str) and key.strip():
        return (
            key.strip(),
            *(
                str(args.get(k) or "")
                for k in ("expected_save_branch", "tool_name", "category")
            ),
        )


def report_receipts(db, admission):
    """Track verified bug filings and unresolved attempts inside the current admission."""
    try:
        start = user_message(db, admission)
    except Blocked:
        if admission["status"] == "started":
            return []  # gateway hasn't persisted the first message yet
        raise
    calls, found, pending, seen = {}, {}, set(), set()
    incomplete = False
    for row in db.execute(
        """SELECT id,role,display_kind,tool_calls,tool_call_id,content FROM messages
           WHERE session_id=? AND id>? AND active=1 AND
           (role='user' OR (role='assistant' AND tool_calls LIKE '%mcp__fm27__report_issue%')
            OR (role='tool' AND tool_name='mcp__fm27__report_issue')) ORDER BY id""",
        (start["session_id"], start["id"]),
    ):
        if row["role"] == "user":
            if row["display_kind"] == "steer":
                continue
            break
        if row["role"] == "assistant":
            try:
                for item in json.loads(row["tool_calls"] or "[]"):
                    fn = item.get("function") or {}
                    if fn.get("name") != PREFIX + "report_issue":
                        continue
                    args = fn.get("arguments", {})
                    if isinstance(args, str):
                        args = json.loads(args)
                    if args.get("category") == "feature_request":
                        continue
                    cid = item.get("id")
                    if type(cid) not in (int, str) or cid in seen:
                        incomplete = True
                        continue
                    seen.add(cid)
                    calls[cid] = args
            except (ValueError, TypeError, AttributeError):
                incomplete = True
            continue
        args = calls.pop(row["tool_call_id"], None)
        if args is None:
            incomplete |= row["tool_call_id"] in seen
            continue
        try:
            reply = unpack(row["content"] or "")
        except (ValueError, TypeError, IndexError, AttributeError):
            reply = {}
        if not isinstance(reply, dict):
            reply = {}
        identity = report_key(args) or ("call", row["tool_call_id"])
        ticket = reply.get("issueId")
        if (
            reply.get("ok") is True
            and isinstance(ticket, str)
            and TICKET.fullmatch(ticket)
        ):
            pending.discard(identity)
            if reply.get("active") is not False:
                tool = str(args.get("tool_name", "")).removeprefix(PREFIX)
                tool = tool if TOOL.fullmatch(tool) else "FM27"
                found[ticket] = ("issue", f"Hermes 已上报 {tool}，工单 {ticket}")
        else:
            pending.add(identity)
    if pending or incomplete or (calls and admission["status"] == "terminal"):
        found["pending"] = ("issue_pending", "Hermes 已尝试上报，回执待核实。")
    return list(found.values())


def agreed_transfer_refusal(tool, op, value, args, branch):
    """A single verified renewal menu can report a transfer lock as Failed."""
    # A receipt for an earlier turn has no matching proposal in this transcript.
    timing = value.get("timing")
    renewal = tool == "propose_contract_offer" and op == "start_renewal"
    historical = (
        tool == "check_proposal"
        and value.get("proposalId")
        and isinstance(timing, dict)
        and timing.get("name") == "propose_contract_offer"
    )
    if not (
        (renewal or historical)
        and transfer_lock(value)
        and value.get("ok", False) is False
        and no_submission_flags(value)
        and all(
            type(value[k]) is int
            for k in ("totalSteps", "completedSteps", "firstFailedStep")
        )
        and (
            not branch
            or all(
                value.get(k, branch) == branch
                for k in ("saveBranchKey", "requestSaveBranchKey")
            )
        )
        and value.get("requestTool", "propose_contract_offer")
        == "propose_contract_offer"
        and (
            timing is None
            or isinstance(timing, dict)
            and timing.get("name") == "propose_contract_offer"
            and timing.get("proposalId", value.get("proposalId"))
            == value.get("proposalId")
        )
    ):
        return False
    step = value["steps"][0]
    if (
        not no_submission_flags(step)
        or step.get("kind", "ManageContractOffer") != "ManageContractOffer"
    ):
        return False
    evidence = step.get("evidence")
    player, label = args.get("player_id"), args.get("player_name")
    # Older proposals identify the player only in the verified menu text.
    # Name-only renewals may gain a resolved ID inside the game.
    if (
        not historical
        and (evidence is None or player is None)
        and label is not None
        and not (
            isinstance(label, str)
            and label.strip()
            and step["message"].startswith(f"{RENEWAL_MENU}'{label.strip()}' on ")
        )
    ):
        return False
    if evidence is None:
        return True
    if not isinstance(evidence, dict):
        return False
    requested = evidence.get("requestedPlayerId")
    observed = evidence.get("observedPlayerId")
    return (
        evidence.get("operation") == "start_renewal"
        and (
            evidence.get("offerSubmitted") is None
            or evidence["offerSubmitted"] is False
        )
        and (requested is None or type(requested) is int and requested > 0)
        and (observed is None or type(observed) is int and observed == requested)
        and (
            historical
            or type(player) is int
            and player == requested
            or player is None
            and label is not None
        )
    )


def confirms_timeout(branch, tool, params, query, value, scope):
    """A later check may settle a transport timeout, never a reported fault."""
    pid, rid = value.get("proposalId"), value.get("requestId")
    return lookup_matches(
        query, value, scope, branch, tool, pid, rid
    ) and resolved_timeout(tool, params, value)


def live_action(value, tool, branch):
    """A cached proposal lookup is valid. A replay is not a fresh button press."""
    return (
        value.get("requestTool", tool) == tool
        and value.get("requestSaveBranchKey") == branch
        and value.get("saveBranchKey", branch) == branch
        and value.get("receiptSource", "execution") == "execution"
        and value.get("canRecheck", False) is False
        and (tool == "respond_conversation" or not value.get("result"))
        and not any(
            value.get(k)
            for k in (
                "journalReplay",
                "transient",
                "flowStateNeedsRefresh",
                "submittedToGame",
                "proposalId",
                "steps",
                "error",
                "reopened",
            )
        )
    )


def inbox_target(args, value, scope, branch):
    """Identify a single inbox action from its own scoped, same-day receipt."""
    mid, subject, action = (
        args.get(k) for k in ("message_id", "expected_subject", "action_id")
    )
    flow = value.get("flowState")
    rid = scoped_request(scope, args)
    if (
        not branch
        or not rid
        or value.get("requestId") != rid
        or not isinstance(mid, str)
        or not re.fullmatch(r"[1-9][0-9]*", mid)
        or value.get("messageId") != mid
        or args.get("mark_all_read", False) is not False
        or not live_action(value, "respond_inbox_message", branch)
        or not all(isinstance(x, str) and x.strip() for x in (subject, action))
        or not isinstance(flow, dict)
        or flow.get("isLoaded") is not True
        or flow.get("saveBranchKey") != branch
        or not isinstance(flow.get("currentDate"), str)
        or not flow["currentDate"]
    ):
        return None
    return ("inbox_lookup", flow["currentDate"], mid, subject, action)


def immediate_sale(action):
    return action.rsplit(": ", 1)[-1].strip().lower() in (
        "立即出售",
        "sell now",
        "sell immediately",
    )


def fresh_inbox(value):
    """A live, scoped reply. Called only after inbox_target has bound the message."""
    flow = value["flowState"]
    try:
        if date.fromisoformat(flow["currentDate"]).isoformat() != flow["currentDate"]:
            return False
    except ValueError:
        return False
    return (
        value.get("requestTool") == "respond_inbox_message"
        and value.get("receiptSource") == "execution"
        and value.get("canRecheck") is False
        and value.get("readbackUnsupported") is False
        and isinstance(flow.get("clubName"), str)
        and flow["clubName"].strip()
        and all(
            flow.get(k) is False for k in ("isProcessing", "isSaving", "isDuringMatch")
        )
        and not any(
            value.get(k)
            for k in (
                "proposalId",
                "steps",
                "submittedToGame",
                "result",
                "transient",
                "journalReplay",
                "flowStateNeedsRefresh",
                "verification",
                "alreadyConfigured",
                "error",
                "reason",
            )
        )
    )


def inbox_applied(target, value):
    """The native sale button opens terms. It never proves a transfer was requested."""
    _, _, _, subject, action = target
    after = value.get("readbackAfter")
    if not (
        value.get("status") == "Applied"
        and value.get("ok") is True
        and value.get("submitted") is True
        and isinstance(after, str)
        and after.strip()
    ):
        return False
    if not immediate_sale(action):
        return value.get("message") == f"Submitted '{action}' on '{subject}': {after}."

    flow = value["flowState"]
    panel = flow.get("activeDialog")
    if not (
        fresh_inbox(value)
        and value.get("message")
        == "Opened immediate transfer terms only. No transfer requested. Review the player, club and fee before responding."
        and value.get("readbackBefore") == subject
        and value.get("nextAction") == "get_game_flow_state"
        and flow.get("stage") == "Dialog"
        and isinstance(panel, dict)
        and panel.get("isOpen") is True
        and all(
            isinstance(panel.get(k), str) and panel[k].strip()
            for k in (
                "title",
                "body",
                "dialogKey",
                "immediateTransferInstance",
                "immediateTransferFee",
                "primaryLabel",
                "cancelLabel",
            )
        )
    ):
        return False
    primary, cancel = panel["primaryLabel"], panel["cancelLabel"]
    description, _, amount = panel["body"].rpartition("\n")
    return (
        re.fullmatch("[A-F0-9]{24}", panel["dialogKey"])
        and re.fullmatch("[a-f0-9]{32}", panel["immediateTransferInstance"])
        and description.strip()
        and amount == panel["immediateTransferFee"]
        and 1 < len(amount) <= 32
        and any(c.isdecimal() for c in amount)
        and any(unicodedata.category(c) == "Sc" for c in amount)
        and all(
            unicodedata.category(c) in ("Sc", "Nd")
            or c.isspace()
            or c in ".,万亿千百萬億KkMmBb"
            for c in amount
        )
        and primary.casefold() != cancel.casefold()
        and panel.get("secondaryLabel") == cancel
        and panel.get("buttons") == [primary, cancel]
        and after == f"{panel['title']}: {panel['body']}"
    )


def refreshed_inbox(args, stale, following, scope, branch):
    """A pre-click miss followed by the same mail action on a distinct request."""
    target = inbox_target(args, stale, scope, branch)
    if not (
        target
        and fresh_inbox(stale)
        and stale.get("status") == "Stale"
        and stale.get("ok") is False
        and stale.get("submitted") is False
        and stale.get("readbackAfter") is None
    ):
        return False
    _, day, mid, subject, action = target
    before = stale.get("readbackBefore")
    # If FM displayed another title, require an independent detail read correcting it.
    if before is not None:
        if not (
            isinstance(before, str)
            and before.strip()
            and before != subject
            and (immediate_sale(action) or subject.casefold() not in before.casefold())
            and stale.get("message")
            == f"Message subject '{before}' did not match expected '{subject}'."
        ):
            return False
    elif stale.get("message") not in (
        f"Message '{mid}' is absent from the current inbox list. Refresh get_inbox and verify the exact item and action. For transfer offers check the current offer ID. No response was sent.",
        f"Inbox selection changed before responding to '{mid}'. Recheck the message and enabled actions. No response was sent.",
    ):
        return False
    club = stale["flowState"]["clubName"]
    reread = False
    for name, query, result in following:
        data = result.get("data")
        if name == "get_game_flow_state":
            if not (
                result.get("ok") is True
                and result.get("transient") is False
                and isinstance(data, dict)
                and data.get("isLoaded") is True
                and data.get("saveBranchKey") == branch
                and data.get("currentDate") == day
                and data.get("clubName") == club
                and all(
                    data.get(k) is False
                    for k in ("isSaving", "isProcessing", "isDuringMatch")
                )
            ):
                return False
            continue
        if name == "get_inbox":
            if result.get("ok") is not True or not isinstance(data, dict):
                return False
            if query.get("mode", "list") in ("list", "alerts"):
                continue
            if not (
                query.get("mode") == "message"
                and query.get("message_id") == data.get("messageId") == mid
                and data.get("found") is True
                and data.get("subject") == subject
                and isinstance(data.get("actions"), list)
                and sum(
                    isinstance(item, dict)
                    and item.get("actionId") == action
                    and item.get("isEnabled") is True
                    for item in data["actions"]
                )
                == 1
            ):
                return False
            reread = True
            continue
        return (
            name == "respond_inbox_message"
            and (before is None or reread)
            and inbox_target(query, result, scope, branch) == target
            and fresh_inbox(result)
            and result["requestId"] != stale["requestId"]
            and result["flowState"]["clubName"] == club
            and inbox_applied(target, result)
        )
    return False


REGISTRATION = "propose_registration_and_numbers"


def submitted_step(start, check, scope, branch, kind, status):
    """One submitted step, identified by tool, request and proposal."""
    tool, args, result, _ = start
    name, query, reply, _ = check
    pid = result.get("proposalId")
    rid = scoped_request(scope, args)
    steps = reply.get("steps")
    accepted = status in ("Applied", "PendingInGame")
    if (
        tool == kind
        and rid
        and rid == result.get("requestId") == reply.get("requestId")
        and branch
        and result.get("saveBranchKey") == reply.get("saveBranchKey") == branch
        and result.get("ok") is True
        and result.get("status") in ("Processing", "Queued")
        and no_submission_flags(result)
        and not result.get("steps")
        and not result.get("completedSteps")
        and not result.get("firstFailedStep")
        and all(
            not obj.get("journalReplay") and obj.get("receiptSource") != "journal"
            for obj in (result, reply)
        )
        and result.get("requestSaveBranchKey", branch) == branch
        and result.get("requestTool", kind) == kind
        and not result.get("staleReason")
        and not result.get("requiresRefreshAndRegenerate")
        and name == "check_proposal"
        and lookup_matches(query, reply, scope, branch, kind, pid, rid)
        and reply.get("ok") is accepted
        and reply.get("status") == status
        and type(result.get("totalSteps")) is type(reply.get("totalSteps")) is int
        and type(reply.get("completedSteps")) is int
        and result.get("totalSteps") == reply.get("totalSteps") == 1
        and reply.get("completedSteps") == int(accepted)
        and reply.get("firstFailedStep") == (None if accepted else 1)
        and isinstance(steps, list)
        and len(steps) == 1
        and isinstance(steps[0], dict)
        and steps[0].get("status") == status
        and steps[0].get("submittedToGame") is True
    ):
        return steps[0]


TRAINING = "propose_training_change"


def read_data(entry, branch):
    result = entry[2]
    data = result.get("data")
    if (
        result.get("ok") is True
        and isinstance(data, dict)
        and all(
            layer.get("saveBranchKey", branch) == branch
            and not layer.get("journalReplay")
            and layer.get("receiptSource") != "journal"
            for layer in (result, data)
        )
    ):
        return data
    return {}


def player_training_page(entry, plans, player, branch):
    page = read_data(entry, branch)
    name = plans[player][1]
    return (
        entry[1].keys() == {"screen", "player"}
        and entry[1]["screen"] == page.get("screen") == "player_training"
        and entry[1]["player"] in (name, str(player))
        and sum(row[1] == name for row in plans.values()) == 1
        and page.get("target") == name
        and page.get("navigated") is True
        and page.get("pageReady") is True
    )


def training_plans(entry, branch):
    """Only a full, unambiguous set of player IDs can confirm a new focus."""
    data = read_data(entry, branch)
    if not (
        entry[1].get("include_individual", True) is True
        and data.get("squadTruncated") is False
        and data.get("weekLabel")
        and isinstance(data.get("individualFields"), str)
        and data["individualFields"].split(",")[:4] == ["id", "name", "role", "focus"]
        and isinstance(data.get("individualPlans"), list)
        and data.get("individualCount")
        == data.get("squadSourceCount")
        == len(data["individualPlans"])
    ):
        return
    return named_players(
        data["individualPlans"], len(data["individualFields"].split(","))
    )


def named_players(rows, width):
    players = {}
    for row in rows:
        if not (
            isinstance(row, list)
            and len(row) == width
            and type(row[0]) is int
            and row[0] > 0
            and row[0] not in players
            and isinstance(row[1], str)
            and row[1]
        ):
            return
        players[row[0]] = row
    return players


def full_squad(entry, branch):
    """Only an unfiltered, single-page squad can establish a player's absence."""
    data = read_data(entry, branch)
    fields = data.get("fields")
    rows = data.get("players")
    if (
        entry[1].get("filter", "all") == "all"
        and type(entry[1].get("offset", 0)) is type(data.get("offset")) is int
        and entry[1].get("offset", 0) == data["offset"] == 0
        and data.get("hasMore") is False
        and data.get("squadTruncated") is False
        and data.get("unresolvedNames") == []
        and isinstance(fields, str)
        and fields.split(",")[:2] == ["id", "name"]
        and isinstance(rows, list)
        and type(data.get("total")) is type(data.get("squadSourceCount")) is int
        and data["total"] == data["squadSourceCount"] == len(rows)
        and (players := named_players(rows, len(fields.split(","))))
    ):
        return {pid: row[1] for pid, row in players.items()}


TRANSFER = "propose_transfer_action"


def absent_dialog(answer, scope, branch):
    """The old plugin's exact pre-click failure. No readback or nested write."""
    _, args, reply, _ = answer
    rid = scoped_request(scope, args)
    flags = ("ok", "submitted", "readbackUnsupported", "canRecheck")
    flow = reply.get("flowState")
    if (
        rid
        and args.keys() == {"request_id", "action", "expected_title"}
        and args["action"] == "primary"
        and isinstance(args["expected_title"], str)
        and args["expected_title"].strip()
        and all(reply.get(k) is False for k in flags)
        and {k: v for k, v in reply.items() if k not in flags}
        == {
            "status": "Failed",
            "message": "No native modal dialog is currently open in FM27.",
            "flowState": flow,
            "requestId": rid,
            "requestTool": "respond_dialog",
            "receiptSource": "execution",
            "requestSaveBranchKey": branch,
        }
        and isinstance(flow, dict)
        and flow.get("clubName")
        and flow.get("currentDate")
        and idle_daily_flow(flow, branch, flow["clubName"])
    ):
        return flow


def release_dialog(trail, observations, actions):
    """A release recheck repeats the historical title even after dismissal."""
    if len(trail) < 4 or trail[0][0] != TRANSFER:
        return
    start, *reads, answer = trail
    _, args, first, opened = start
    scope, branch = actions.scope, actions.branch
    flow = absent_dialog(answer, scope, branch)
    if not flow:
        return
    _, call, reply, message = answer
    title = call["expected_title"]
    player, name = args.get("player_id"), args.get("player_name")
    pid, rid = first.get("proposalId"), first.get("requestId")
    step = submitted_step(start, reads[0], scope, branch, TRANSFER, "PendingInGame")
    if not (
        step
        and pid not in actions.disputed
        and wait_hint(first, scope, pid, rid)
        and not first.get("steps")
        and not first.get("submitted")
        and args.get("section") == "player_status"
        and args.get("operation") in ("release_free", "mutual_termination")
        and type(player) is int
        and player > 0
        and isinstance(name, str)
        and name.strip()
        and name == args.get("expected_current")
        and step.get("kind") == "ManagePlayerTransferStatus"
        and step.get("stepId")
        and step.get("readbackUnsupported") is False
        and step.get("readbackAfter") is None
        and str(step.get("message")).startswith(f"Release of {name} ({player}) ")
        and isinstance(step.get("initialReadbackAfter"), str)
        and step["initialReadbackAfter"].startswith(title + ": ")
        and name in step["initialReadbackAfter"][len(title) + 2 :]
    ):
        return
    # Only the same pending step and an independent, unchanged idle flow
    # may intervene. The direct receipt omits null fields in the flow.
    epoch = None
    for item in reads:
        tool, query, result, _ = item
        if tool == "get_game_flow_state":
            epoch = epoch or result.get("stateEpoch")
            if not (
                epoch
                and daily_flow_read(item, epoch, branch, flow["clubName"])
                and same_flow(read_data(item, branch), flow)
            ):
                return
        elif tool != "check_proposal" or not lookup_matches(
            query, result, scope, branch, TRANSFER, pid, rid
        ):
            return
    if not epoch:
        return

    # Examine even cached copies before the normal lookup de-duplication.
    # A complete squad proves departure only, never free-agent status.
    before = after = None
    applied = False
    for item, serial in observations:
        tool, other, value, mid = item
        if tool == "get_squad" and serial and (roster := full_squad(item, branch)):
            if mid < opened:
                before = roster
            elif mid > message:
                after = roster
        elif tool == "check_proposal" and (
            pid in (value.get("proposalId"), other.get("proposal_id"))
            or rid in (value.get("requestId"), scoped_request(scope, other))
        ):
            status = value.get("status")
            checked = submitted_step(start, item, scope, branch, TRANSFER, status)
            if not (
                serial
                and checked
                and mid > opened
                and value.get("receiptSource") == "recheck"
                and not value.get("journalReplay")
                and value.get("canRecheck") is (status == "PendingInGame")
            ):
                return
            evidence = checked.get("evidence")
            if evidence is not None and not (
                isinstance(evidence, dict)
                and type(evidence.get("requestedPlayerId")) is int
                and evidence["requestedPlayerId"] == player
                and evidence.get("freeAgentVerified") is (status == "Applied")
                and not evidence.get("activeDialogKey")
                and (status != "Applied" or evidence.get("stillInSquad") is False)
            ):
                return
            if checked == step and not applied:
                continue
            if not (
                mid > message
                and status == "Applied"
                and checked.get("stepId") == step["stepId"]
                and checked.get("kind") == step["kind"]
                and checked.get("readbackAfter") == "Free agent"
                and checked.get("readbackUnsupported") is False
                and checked.get("message")
                == f"FM27 confirms {name} ({player}) left the squad and is a free agent."
            ):
                return
            applied = True
        elif mid > message and (
            tool == "manage_save_game"
            and other.get("operation") not in ("save", "list")
            or tool in (TRANSFER, "move_player_squad")
            and other.get("player_id") == player
            or tool == "respond_dialog"
            and other.get("expected_title") == title
        ):
            return
    if applied:
        if after and player in after:
            return
    elif not before or before.pop(player, None) != name or before != after:
        return
    key = ("respond_dialog", "primary", "Failed", (reply["requestId"], None))
    return key, message, [rid, reply["requestId"]]


def same_flow(before, after):
    return {k: v for k, v in before.items() if v is not None} == {
        k: v for k, v in after.items() if v is not None
    }


def focus_proposal(start, check, scope, branch):
    """Pair one training proposal with its own first terminal observation."""
    tool, args, initial, _ = start
    name, query, reply, _ = check
    pid = initial.get("proposalId")
    rid = scoped_request(scope, args)
    items = (
        args.get("items")
        if tool == "propose_batch"
        else [{"tool": tool, "arguments": args}]
    )
    if not (
        isinstance(items, list)
        and items
        and rid
        and initial.get("requestId") == rid
        and initial.get("ok") is True
        and initial.get("status") in ("Processing", "Queued")
        and wait_hint(initial, scope, pid, rid)
        and initial.get("saveBranchKey")
        == initial.get("requestSaveBranchKey", branch)
        == branch
        and initial.get("requestTool", tool) == tool
        and not initial.get("steps")
        and not initial.get("submitted")
        and not initial.get("submittedToGame")
        and not initial.get("completedSteps")
        and not initial.get("firstFailedStep")
        and not initial.get("staleReason")
        and name == "check_proposal"
        and lookup_matches(query, reply, scope, branch, tool, pid, rid)
        and not reply.get("journalReplay")
        and reply.get("receiptSource") in (None, "cached", "execution", "recheck")
        and type(initial.get("totalSteps")) is type(reply.get("totalSteps")) is int
        and initial["totalSteps"] == reply["totalSteps"] == len(items)
        and isinstance(reply.get("steps"), list)
    ):
        return
    if reply.get("status") == "Applied" and not (
        wholly_applied(reply)
        and reply.get("submitted", True) is True
        and reply.get("submittedToGame", True) is True
        and not any(
            step.get("readbackUnsupported") or step.get("alreadyConfigured")
            for step in reply["steps"]
        )
    ):
        return
    if tool == "propose_batch" and args.keys() - {
        "items",
        "title",
        "rationale",
        "request_id",
    }:
        return
    targets = {}
    for item in items:
        if (
            not isinstance(item, dict)
            or item.keys() != {"tool", "arguments"}
            or item["tool"] != TRAINING
        ):
            return
        change = item.get("arguments")
        if not (
            isinstance(change, dict)
            and change.get("part") == "focus"
            and type(change.get("target_player_id")) is int
            and change["target_player_id"] > 0
            and change["target_player_id"] not in targets
            and not change.keys()
            - {
                "operation",
                "part",
                "target_player_id",
                "additional_focus",
                "title",
                "rationale",
                "request_id",
            }
        ):
            return
        if (
            change.get("operation") == "individual_clear"
            and "additional_focus" not in change
        ):
            targets[change["target_player_id"]] = None
        elif (
            change.get("operation") == "individual_set"
            and isinstance(change.get("additional_focus"), str)
            and change["additional_focus"].strip()
        ):
            targets[change["target_player_id"]] = change["additional_focus"]
        else:
            return
    return targets


def unsubmitted_training_step(reply, status):
    steps = reply["steps"]
    if (
        reply.get("status") == status
        and reply.get("ok") is False
        and type(reply.get("completedSteps")) is int
        and reply["completedSteps"] == 0
        and type(reply.get("firstFailedStep")) is int
        and reply["firstFailedStep"] == 1
        and not reply.get("submitted")
        and not reply.get("submittedToGame")
        and len(steps) == 1
        and isinstance(steps[0], dict)
        and steps[0].get("status") == status
        and steps[0].get("submittedToGame") is False
        and steps[0].get("readbackAfter") is None
    ):
        return steps[0]


def recovered_training_focus(trail, final, scope, branch):
    """Retire the first menu failure only. The rest of the stopped batch never ran."""
    if not (
        len(trail) >= 6
        and trail[0][0] == "get_training"
        and trail[1][0] == "propose_batch"
        and trail[2][2].get("status") == "Failed"
        and trail[3][0] == "navigate_to_screen"
        and trail[4][0] == TRAINING
    ):
        return
    before, start, check, navigation, retry, result, *others = trail
    batch = focus_proposal(start, check, scope, branch)
    if not batch:
        return
    player = next(iter(batch))
    failed = unsubmitted_training_step(check[2], "Failed")
    if not (
        batch[player] is None
        and failed
        and failed.get("kind") == "ClearIndividualTraining"
        and isinstance(failed.get("message"), str)
        and failed["message"].startswith("未找到「无 / None」选项")
        and focus_proposal(retry, result, scope, branch) == {player: None}
        and result[2].get("status") == "Applied"
    ):
        return

    plans = training_plans(before, branch)
    observed = training_plans(final, branch)
    if not (
        plans
        and observed
        and plans.keys() == observed.keys()
        and player in plans
        and all(
            before[2]["data"][key] == final[2]["data"][key]
            for key in ("weekLabel", "individualFields")
        )
    ):
        return
    row = plans[player]
    step = result[2]["steps"][0]
    if not (
        player_training_page(navigation, plans, player, branch)
        and step.get("kind") == "ClearIndividualTraining"
        and row[2]
        and row[3]
        and row[3] not in ("无", "None", "-", "—")
        and failed.get("readbackBefore")
        == step.get("readbackBefore")
        == f"{row[2]} | {row[3]}"
        and step.get("readbackAfter") in ("无", "None")
    ):
        return
    expected = {pid: p[3] for pid, p in plans.items()}
    expected[player] = step["readbackAfter"]
    receipts = [check[2], result[2]]
    # A coach may finish other players' training before rereading the whole list.
    # Only account for independent, terminal focus changes. Never bridge another write.
    i = 0
    while i < len(others):
        nav = None
        if others[i][0] == "navigate_to_screen":
            nav = others[i]
            i += 1
        if i + 2 > len(others):
            return
        proposal, observation = others[i : i + 2]
        i += 2
        targets = focus_proposal(proposal, observation, scope, branch)
        if not targets or player in targets or not targets.keys() <= plans.keys():
            return
        if nav and not player_training_page(nav, plans, next(iter(targets)), branch):
            return
        reply = observation[2]
        receipts.append(reply)
        if reply.get("status") != "Applied":
            if len(targets) != 1 or not unsubmitted_training_step(reply, "Rejected"):
                return
            continue
        for (other, wanted), applied in zip(
            targets.items(), reply["steps"], strict=True
        ):
            if (
                not wanted
                or applied.get("kind") != "ApplyIndividualTraining"
                or applied.get("readbackAfter") != wanted
            ):
                return
            expected[other] = wanted
    if any(
        p[:3] + [expected[pid]] + p[4:] != observed[pid] for pid, p in plans.items()
    ):
        return
    pids = {r["proposalId"] for r in receipts}
    if len(pids) == len(receipts):
        key = ("propose_batch", "", "Failed", check[2]["proposalId"])
        return (key, check[3], [r["requestId"] for r in receipts]), pids


def registration_step(start, check, scope, branch, status):
    if start[1].get("section") != "registration":
        return None
    step = submitted_step(start, check, scope, branch, REGISTRATION, status)
    if (
        not step
        or step.get("kind", "ManageSquadRegistration") != "ManageSquadRegistration"
    ):
        return None
    evidence = step.get("evidence")
    op = start[1].get("operation")
    if evidence is not None and not (
        isinstance(evidence, dict)
        and step.get("kind") == "ManageSquadRegistration"
        and evidence.get("operation") == op
        and evidence.get("confirmClicked") is (op == "confirm")
        and evidence.get("dialogAccepted") is False
        and step.get("readbackUnsupported") is (status == "Unverified")
    ):
        return None
    return step


def registration_dialog(observation, answer, scope, branch, step, *, stage="Daily"):
    """Match the specific list dialog, not just a generic confirmation title."""
    tool, args, seen, _ = observation
    action, chosen, result, _ = answer
    ids = [scoped_request(scope, chosen)]
    if not step or not live_action(result, "respond_dialog", branch):
        return None
    evidence = step.get("evidence")
    if evidence is not None and not (
        evidence.get("dialogKey") == chosen.get("expected_dialog_key")
        and result.get("receiptSource") == "execution"
        and result.get("readbackUnsupported") is False
    ):
        return None
    if tool == "get_game_flow_state":
        if seen.get("transient", False) is not False:
            return None
        before = read_data(observation, branch)
    elif (
        tool == "respond_inbox_message"
        and args.get("action_id") == "确定选择"
        and inbox_target(args, seen, scope, branch)
        and seen.get("submitted") is True
        and seen.get("status") == "Applied"
        and seen.get("readbackAfter")
        and seen.get("message")
        == f"Submitted '确定选择' on '{args['expected_subject']}': {seen['readbackAfter']}."
    ):
        before = seen["flowState"]
        ids.append(seen["requestId"])
    else:
        return None
    after = result.get("flowState")
    if not isinstance(before, dict) or not isinstance(after, dict):
        return None
    dialog = before.get("activeDialog")
    if (
        seen.get("ok") is True
        and before.get("stage") == "Dialog"
        and isinstance(dialog, dict)
        and dialog.get("isOpen") is True
        and dialog.get("body") == "提交这个阵容名单吗?"
        and dialog.get("title") == chosen.get("expected_title") == "请确定"
        and dialog.get("primaryLabel") == "确定"
        and isinstance(dialog.get("dialogKey"), str)
        and dialog.get("dialogKey")
        and dialog["dialogKey"] == chosen.get("expected_dialog_key")
        and action == "respond_dialog"
        and chosen.get("action") == "primary"
        and ids[0]
        and ids[0] == result.get("requestId")
        and result.get("requestSaveBranchKey") == branch
        and result.get("requestTool", action) == action
        and result.get("ok") is True
        and result.get("submitted") is True
        and result.get("status") == "Applied"
        and result.get("readbackAfter") == "Closed"
        and result.get("readbackBefore")
        == "请确定 (body=提交这个阵容名单吗?, buttons=确定/取消)"
        and before.get("isLoaded") is True
        and after.get("isLoaded") is True
        and before.get("saveBranchKey") == after.get("saveBranchKey") == branch
        and isinstance(before.get("currentDate"), str)
        and before.get("currentDate")
        and before["currentDate"] == after.get("currentDate")
        and isinstance(before.get("clubName"), str)
        and before.get("clubName")
        and before["clubName"] == after.get("clubName")
        and after.get("stage") == stage
        and not after.get("activeDialog")
        and after.get("mustRespondCount") == 0
        and after.get("canContinue") is True
    ):
        return ids


def registration_roster(page):
    """A full player-id map, including the unselected players."""
    players = page.get("players")
    if not isinstance(players, list) or not players:
        return None
    roster = {}
    for p in players:
        if (
            not isinstance(p, dict)
            or type(p.get("playerId")) is not int
            or p["playerId"] <= 0
            or p["playerId"] in roster
            or type(p.get("isRegistered")) is not bool
        ):
            return None
        roster[p["playerId"]] = p
    return roster


def selection(roster):
    return ",".join(str(i) for i in sorted(roster) if roster[i]["isRegistered"])


def registration_snapshot_matches(step, page, roster, *, removed=frozenset()):
    """Check the submitted draft against the roster, not the post-dialog button state."""
    after = step.get("readbackAfter")
    # A plain open-page read can also close the issue. It must not bypass the
    # native identifiers checked by the locked-list and portal paths.
    evidence = step.get("evidence")
    if evidence is not None:
        initial, final = evidence.get("before"), evidence.get("after")
        if not (
            isinstance(initial, dict)
            and isinstance(final, dict)
            and after
            and type(page.get("registeredPlayersCount")) is int
            and all(
                registration_selection(
                    snapshot,
                    page,
                    roster,
                    require_ids="playerIds" in initial or "playerIds" in final,
                )
                for snapshot in (initial, final)
            )
        ):
            return False
    if after in (None, ""):
        return True
    rules = page.get("rules")
    met = page.get("allRulesMet")
    if (
        type(met) is not bool
        or type(page.get("canConfirm")) is not bool
        or not isinstance(rules, list)
        or not all(isinstance(rule, str) for rule in rules)
    ):
        return False
    # NativeClubAndTransfers records canConfirm=True while the dialog is
    # pending. The final button says whether another submission is possible.
    # The selected IDs, counts and rules must survive the dialog unchanged.
    count = sum(p["isRegistered"] for p in roster.values())
    return after == (
        f"{step['readbackBefore']}, allRulesMet={met}, canConfirm=True, "
        f"selected={count}/{len(roster.keys() | removed)}, rules=[{'; '.join(rules)}]"
    )


@dataclass
class MatchdayRegistration:
    """A candidate only. A checked draft and an enabled Revert button are ambiguous."""

    proof: tuple
    branch: str
    day: str
    club: str
    opponent: str
    player: int
    name: str
    match_id: str = ""
    branch_verified: bool = False

    def observe(self, tool, args, reply):
        data = reply.get("data")
        if reply.get("ok") is not True or not isinstance(data, dict):
            return False
        if tool == "get_live_match_state" and not self.match_id:
            lineup = data.get("lineup")
            teams = (data.get("homeTeam"), data.get("awayTeam"))
            if (
                data.get("isDuringMatch") is True
                and data.get("hasLiveLineupReadback") is True
                and data.get("hasBindingLineupReadback") is True
                and type(data.get("minute")) is int
                and data["minute"] > 0
                and teams in ((self.club, self.opponent), (self.opponent, self.club))
                and data.get("matchId") == f"{teams[0]}_vs_{teams[1]}_{self.day}"
                and data.get("playerFields")
                == "id,name,position,condition,yellow,red,injured,rating,slot"
                and isinstance(lineup, list)
                and len(lineup) == 11
                and all(
                    isinstance(p, list)
                    and len(p) == 9
                    and type(p[0]) is int
                    and p[0] > 0
                    and type(p[8]) is int
                    for p in lineup
                )
                and {p[8] for p in lineup} == set(range(11))
                and len({p[0] for p in lineup}) == 11
                and any(p[:2] == [self.player, self.name] for p in lineup)
            ):
                self.match_id = data["matchId"]
        elif tool == "get_game_flow_state" and self.match_id:
            if data.get("isDuringMatch") is True:
                self.branch_verified = (
                    data.get("matchId") == self.match_id
                    and data.get("isLoaded") is True
                    and data.get("saveBranchKey") == self.branch
                    and data.get("currentDate") == self.day
                    and data.get("clubName") == self.club
                )
        elif tool == "get_schedule_and_standings" and self.branch_verified:
            match = data.get("lastMatch")
            return (
                args.get("include_last_match") is True
                and data.get("lastMatchAvailable") is True
                and isinstance(match, dict)
                and match.get("matchId") == self.match_id
                and match.get("matchDate") == self.day
                and match.get("opponentName") == self.opponent
                and isinstance(match.get("dataHubSummary"), dict)
                and match["dataHubSummary"].get("Competition") == "意甲联赛"
            )
        return False


def outside_age_exemption(initial, final, day, age):
    """Without a birthday, allow for every birthday since the displayed cutoff."""
    if type(age) is not int or not 0 < age < 100:
        return False
    rules = []
    for page in (initial, final):
        lines = page.get("additionalRules")
        if not isinstance(lines, list):
            return False
        dates = [
            m.groups()
            for line in lines
            if isinstance(line, str)
            and (
                m := re.fullmatch(
                    r"在(\d{4})-(\d{1,2})-(\d{1,2})时年龄未超过21岁的球员无需注册即可参赛。",
                    line,
                )
            )
        ]
        if len(dates) != 1:
            return False
        rules.append(dates[0])
    if rules[0] != rules[1]:
        return False
    try:
        cutoff = date(*map(int, rules[0]))
        today = date.fromisoformat(day)
    except ValueError:
        return False
    birthdays = (
        today.year
        - cutoff.year
        + int((today.month, today.day) > (cutoff.month, cutoff.day))
    )
    return cutoff <= today and age - birthdays > 21


def full_registration_roster(entry, competition, *, pending, default_navigation=False):
    """Require a full scroll. Only a pending draft must still be editable."""
    tool, args, result, _ = entry
    page = result.get("data")
    if (
        tool == "get_registration_and_numbers"
        and args.get("section") == "registration"
        and args.get("allow_navigation", default_navigation) is True
        and result.get("ok") is True
        and isinstance(page, dict)
        and page.get("competitionName") == competition
        and page.get("isPageOpen") is True
        and page.get("hasUnconfirmedChanges") is pending
        and (
            not pending
            or (page.get("isWindowOpen") is True and page.get("canConfirm") is True)
        )
    ):
        return registration_roster(page)


def matchday_registration(trail, scope, branch):
    """Match one senior addition, with Revert enabled even before the edit."""
    if len(trail) < 9:
        return None
    initial, edit, applied, start, check, seen, match, answer, read = list(trail)[-9:]
    if seen[0] != "get_game_flow_state" or match[0] != "get_match_day_flow":
        return None
    prior = registration_step(edit, applied, scope, branch, "Applied")
    step = registration_step(start, check, scope, branch, "Unverified")
    ids = registration_dialog(seen, answer, scope, branch, step, stage="MatchDay")
    if not (prior and step and ids):
        return None
    before, after = seen[2]["data"], answer[2]["flowState"]
    lineups = match[2].get("data")
    opponent = before.get("nextMatchOpponent")
    if not (
        match[2].get("ok") is True
        and isinstance(lineups, dict)
        and lineups.get("isMatchDay") is True
        and lineups.get("isDuringMatch") is False
        and lineups.get("phase") == "PreMatchLineup"
        and lineups.get("activeDialog") == before["activeDialog"]
        and isinstance(opponent, str)
        and opponent
        and opponent != before["clubName"]
        and after.get("nextMatchOpponent") == opponent
        and all(
            flow.get("activeScreen") == "Registration"
            and flow.get("isDuringMatch") is False
            and flow.get("mustRespondCount") == 0
            for flow in (before, after)
        )
        and isinstance(after.get("blockers"), list)
        and len(after["blockers"]) == 1
        and isinstance(after["blockers"][0], dict)
        and after["blockers"][0].get("kind") == "MatchDay"
    ):
        return None
    # This exact full/short competition pair and U21 exemption have live evidence.
    competition = "意大利足球甲级联赛"
    old = full_registration_roster(initial, competition, pending=True)
    new = full_registration_roster(read, competition, pending=True)
    if not old or not new or old.keys() != new.keys():
        return None
    # On a freshly loaded save FM27 can already report both draft flags.
    # A new dirty signal is ambiguous. If it predates the edit, still require
    # the same non-exempt player's verified appearance and final league result.
    if (
        read[2]["data"].get("hasMadeChanges") is True
        and initial[2]["data"].get("hasMadeChanges") is not True
    ):
        return None
    changed = [i for i in old if old[i]["isRegistered"] != new[i]["isRegistered"]]
    if len(changed) != 1:
        return None
    player = changed[0]
    p = new[player]
    draft = f"draft {competition} [{selection(new)}]"
    count = sum(r["isRegistered"] for r in new.values())
    if not (
        edit[1].get("operation") == "register"
        and registration_ids(edit[1].get("player_ids")) == {str(player)}
        and start[1].get("operation") == "confirm"
        and edit[1].get("expected_competition")
        == start[1].get("expected_competition")
        == competition
        and edit[2]["proposalId"] != start[2]["proposalId"]
        and step.get("readbackBefore") == draft
        and registration_snapshot_matches(step, read[2]["data"], new)
        and prior.get("readbackBefore") == f"draft {competition} [{selection(old)}]"
        and re.match(
            re.escape(draft)
            + rf", allRulesMet=(?:True|False), canConfirm=True, selected={count}/{len(new)},",
            str(prior.get("readbackAfter")),
        )
        and p["isRegistered"]
        and old[player].get("isEligible") is True
        and isinstance(p.get("name"), str)
        and p["name"]
        and p["name"] == old[player].get("name")
        and p.get("age") == old[player].get("age")
        and all(r.get("statusTag") != "U21Exempt" for r in (p, old[player]))
        and outside_age_exemption(
            initial[2]["data"], read[2]["data"], before["currentDate"], p.get("age")
        )
    ):
        return None
    ids.extend((edit[2]["requestId"], start[2]["requestId"]))
    proof = (
        (REGISTRATION, "confirm", "Unverified", start[2]["proposalId"]),
        check[3],
        ids,
    )
    return MatchdayRegistration(
        proof,
        branch,
        before["currentDate"],
        before["clubName"],
        opponent,
        player,
        p["name"],
    )


def registration_receipt(trail, scope, branch):
    """Resolve only a contiguous confirm, check, dialog, answer and page read."""
    if len(trail) < 5:
        return None
    start, check, seen, answer, read = list(trail)[-5:]
    step = registration_step(start, check, scope, branch, "Unverified")
    if not step or start[1].get("operation") != "confirm":
        return None
    draft = step.get("readbackBefore")
    match = re.fullmatch(
        r"draft (.+) \[([1-9][0-9]*(?:,[1-9][0-9]*)*)\]",
        draft if isinstance(draft, str) else "",
    )
    if not match or start[1].get("expected_competition") not in (None, match[1]):
        return None
    selected = match[2].split(",")
    if selected != sorted(set(selected), key=lambda n: (len(n), n)):
        return None
    ids = registration_dialog(seen, answer, scope, branch, step)
    page = read_data(read, branch)
    if (
        not ids
        or read[1].get("section") != "registration"
        or read[2].get("ok") is not True
        or not isinstance(page, dict)
        or page.get("hasUnconfirmedChanges") is not False
        or page.get("hasMadeChanges") is True
    ):
        return None
    ids.append(start[2]["requestId"])
    if page.get("isPageOpen") is True:
        roster = registration_roster(page)
        if step.get("evidence") is not None and (
            read[1].get("allow_navigation") is not True
            or page.get("hasMadeChanges") is not False
            or page.get("note")
        ):
            return None
        if (
            not roster
            or page.get("competitionName") != match[1]
            or selection(roster) != match[2]
            # Only old, unstructured receipts can lack a draft on an open
            # page. Do not bypass locked-list checks by dropping this field.
            or (step.get("evidence") is not None and not step.get("readbackAfter"))
            or not registration_snapshot_matches(step, page, roster)
        ):
            return None
    else:
        # FM27 can dismiss the page on acceptance. Require the preceding
        # applied draft, the exact same selection, and a cleared mandatory reply.
        if (
            step.get("evidence") is not None
            or step.get("readbackAfter") not in (None, "")
            or len(trail) != 7
            or seen[0] != "get_game_flow_state"
            or seen[2]["data"].get("mustRespondCount") != 1
            or read[1].get("allow_navigation") is not False
            or page.get("isPageOpen") is not False
            or page.get("players") != []
            or page.get("competitionName") != ""
        ):
            return None
        prior = registration_step(trail[0], trail[1], scope, branch, "Applied")
        if (
            not prior
            or trail[0][1].get("operation")
            not in ("register", "unregister", "auto_select")
            or trail[0][2]["proposalId"] == start[2]["proposalId"]
            or not re.match(
                re.escape(draft)
                + rf", allRulesMet=(?:True|False), canConfirm=True, selected={len(selected)}/[1-9][0-9]*,",
                str(prior.get("readbackAfter")),
            )
        ):
            return None
        ids.append(trail[0][2]["requestId"])
    return (
        (REGISTRATION, "confirm", "Unverified", start[2]["proposalId"]),
        check[3],
        ids,
    )


def registration_ids(raw):
    """Match FM's per-token trimming. Reject duplicate IDs, gaps and non-IDs."""
    if not isinstance(raw, str):
        return None
    values = [field.strip() for field in raw.split(",")]
    if not all(re.fullmatch("[1-9][0-9]{0,9}", value) for value in values):
        return None
    return set(values) if len(values) == len(set(values)) else None


def only_requested_additions(previous, current, requested):
    if not isinstance(requested, str) or previous.keys() != current.keys():
        return False
    added = []
    for pid, player in previous.items():
        if player == current[pid]:
            continue
        if (
            player["isRegistered"]
            or player.get("isEligible") is not True
            or not player.get("name")
            or current[pid] != dict(player, isRegistered=True)
        ):
            return False
        added.append(str(pid))
    return bool(added) and registration_ids(requested) == set(added)


def idle_daily_flow(flow, branch, club):
    return (
        isinstance(flow, dict)
        and flow.get("isLoaded") is True
        and flow.get("saveBranchKey") == branch
        and flow.get("clubName") == club
        and flow.get("stage") == "Daily"
        and flow.get("isSaving") is False
        and flow.get("isProcessing") is False
        and flow.get("isDuringMatch") is False
        and flow.get("canContinue") is True
        and not flow.get("activeDialog")
        and not flow.get("activeConversationType")
        and flow.get("mustRespondCount") == 0
        and flow.get("blockers") == []
    )


def unchanged_registration_status(trail, status, scope, branch):
    """A passive session read after the dialog must agree with the closing flow."""
    if (
        len(trail) < 4
        or trail[-4][0] != REGISTRATION
        or trail[-3][0] != "check_proposal"
    ):
        return False
    seen, answer = trail[-2], trail[-1]
    flow = answer[2].get("flowState")
    return bool(
        seen[0] == "get_game_flow_state"
        and answer[0] == "respond_dialog"
        and isinstance(flow, dict)
        and idle_daily_flow(flow, branch, flow.get("clubName"))
        and scope
        and branch
        and status.get("ok") is True
        and status.get("isLoaded") is True
        and status.get("requestScope") == scope
        and status.get("saveBranchKey") == branch
        and status.get("stateEpoch")
        and status["stateEpoch"] == seen[2].get("stateEpoch")
        and all(
            status.get(k) == flow.get(k)
            for k in ("clubName", "currentDate", "activeScreen")
        )
        and status.get("continueFlowState") == flow.get("continueState")
        and status.get("gameplayPaused") is False
        and all(
            status.get(k, True) is None
            for k in ("activeProposalId", "busyTool", "blockingIssueId")
        )
        and not status.get("error")
        and not status.get("status")
    )


def portal_navigation(entry):
    tool, args, result, _ = entry
    nav = result.get("data")
    return (
        tool == "navigate_to_screen"
        and result.get("ok") is True
        and isinstance(nav, dict)
        and nav.get("screen") == args.get("screen") == "portal"
        and nav.get("pageReady") is True
        and nav.get("navigated") is True
    )


def daily_flow_read(entry, epoch, branch, club):
    tool, _, snap, _ = entry
    return (
        tool == "get_game_flow_state"
        and snap.get("ok") is True
        and snap.get("transient") is False
        and snap.get("stateEpoch") == epoch
        and idle_daily_flow(snap.get("data"), branch, club)
        and snap["data"].get("activeDialog", True) is None
        and snap["data"].get("activeConversationType", True) is None
    )


def deadline_flow(before, after, branch, *, blocker, state="CanContinue"):
    """Distinguish a mandatory inbox return from an in-editor confirmation."""
    blockers = before.get("blockers")
    if not isinstance(blockers, list) or not all(isinstance(b, dict) for b in blockers):
        return False
    mandatory = blocker is not None
    expected = ["Dialog", blocker] if mandatory else ["Dialog"]
    inbox = blocker == "MustRespondMessage"
    screens = ("Portal", "Inbox") if inbox else ("Registration", "Registration")
    return (
        [b.get("kind") for b in blockers] == expected
        and (not mandatory or blockers[1].get("groupingCode") == "1")
        and before["activeDialog"].get("buttons") == ["确定", "取消"]
        and (before.get("activeScreen"), after.get("activeScreen")) == screens
        and before.get("isDuringMatch") is False
        and before.get("isSaving") is False
        and before.get("isProcessing") is False
        and before.get("canContinue") is False
        and before.get("mustRespondCount") == int(inbox)
        and before.get("continueState") == ("NeedAction" if mandatory else state)
        and before.get("mustRespondGrouping") == ("1" if mandatory else "0")
        and idle_daily_flow(after, branch, before["clubName"])
        and after.get("mustRespondGrouping") == "0"
        and after.get("continueState") == state
    )


def remaining_places_match(initial, final, added):
    """All eligibility text must survive. Only the number of places may shrink."""
    old, new = (p.get("additionalRules") for p in (initial, final))
    if not (
        isinstance(old, list)
        and isinstance(new, list)
        and len(old) == len(new)
        and old
        and all(isinstance(line, str) for line in old + new)
        and old[:-1] == new[:-1]
    ):
        return False
    places = re.fullmatch(r"还能再选入([1-9][0-9]?)名球员。", old[-1])
    return bool(
        places
        and int(places[1]) >= added
        and new[-1] == f"还能再选入{int(places[1]) - added}名球员。"
    )


def has_registration_ids(*steps):
    """The four native snapshots gained full roster IDs together in 2.3.50."""
    return any(
        isinstance(evidence := step.get("evidence"), dict)
        and isinstance(evidence.get(phase), dict)
        and "playerIds" in evidence[phase]
        for step in steps
        for phase in ("before", "after")
    )


def registration_selection(snapshot, page, roster, changed=None, *, require_ids):
    selected = sorted(pid for pid, p in roster.items() if p["isRegistered"])
    return (
        isinstance(snapshot, dict)
        and snapshot.get("competition") == page["competitionName"]
        and snapshot.get("pageOpen") is True
        and type(snapshot.get("playerCount")) is int
        and snapshot["playerCount"] == len(roster)
        and (
            not require_ids
            and "playerIds" not in snapshot  # before 2.3.50
            or snapshot.get("playerIds") == sorted(roster)
            and all(type(pid) is int for pid in snapshot["playerIds"])
        )
        and type(snapshot.get("registeredPlayersCount")) is int
        and snapshot.get("selectedIds") == selected
        and all(type(pid) is int for pid in snapshot["selectedIds"])
        and type(page.get("allRulesMet")) is bool
        and snapshot.get("allRulesMet") is page["allRulesMet"]
        and snapshot.get("registeredPlayersCount")
        == page.get("registeredPlayersCount")
        == len(selected)
        and type(edited := snapshot.get("hasMadeChanges")) is bool
        and snapshot.get("hasUnconfirmedChanges") is edited
        and (changed is None or edited is changed)
    )


def registration_addition_evidence(
    change, confirm, first, final, old, current, dialog_key, *, require_ids
):
    """Bind edit and confirm to the same draft, including unselected IDs since 2.3.50."""

    for step, clicked in ((change, False), (confirm, True)):
        evidence = step.get("evidence")
        if not (
            step.get("kind") == "ManageSquadRegistration"
            and step.get("readbackUnsupported") is clicked
            and isinstance(evidence, dict)
            and evidence.get("operation") == ("confirm" if clicked else "register")
            and evidence.get("confirmClicked") is clicked
            and evidence.get("dialogAccepted") is False
            and evidence.get("dialogKey") == (dialog_key if clicked else None)
            and registration_selection(
                evidence.get("after"), final, current, True, require_ids=require_ids
            )
            and registration_selection(
                evidence.get("before"),
                final if clicked else first,
                current if clicked else old,
                clicked or first.get("hasMadeChanges") is True,
                require_ids=require_ids,
            )
        ):
            return False
    return True


def locked_registration_rules(step, initial, final, roster, *, added, full_ids):
    """Compare the two submitted quotas before FM hides them on the locked page."""
    if registration_snapshot_matches(step, final, roster):
        return True
    rules = initial.get("rules")
    remaining = final.get("rules")
    draft = step.get("readbackAfter")
    if not (
        isinstance(draft, str)
        and isinstance(rules, list)
        and isinstance(remaining, list)
        and remaining
        and len(rules) == len(remaining) + 2
        and all(isinstance(line, str) for line in rules + remaining)
    ):
        return False

    def quota(label, line):
        match = re.fullmatch(
            label + r": (0|[1-9][0-9]?)/([1-9][0-9]?) 最多 \(OK\)", line
        )
        if match and int(match[1]) <= int(match[2]):
            return int(match[1]), int(match[2])

    # An addition need not consume a place in the temporary quota. Use the
    # actual count shared by both proposals, never infer it from the headcount.
    submitted = draft.partition(", rules=[")[2].partition("; ")[0]
    before = quota("增补球员", rules[0])
    after = quota("增补球员", submitted)
    if not (
        before
        and after
        and quota("替换人员", rules[1])
        and before[1] == after[1]
        and 0 <= after[0] - before[0] <= added
        and (before == after or full_ids)
    ):
        return False
    # A pure addition cannot change the replacement count. Check every other
    # rule, including order and NOT MET rows, against the locked list.
    return registration_snapshot_matches(
        step, dict(final, rules=[submitted, rules[1], *remaining]), roster
    )


def editable_registration_after_portal(trail, scope, branch):
    """A mandatory list returns to Inbox, then reopens via the manager portal."""
    if len(trail) < 8:
        return None
    edit, applied, start, check, seen, answer, navigation, read = list(trail)[-8:]
    competition = edit[1].get("expected_competition")
    requested = edit[1].get("player_ids")
    if not (
        portal_navigation(navigation)
        and seen[0] == "get_game_flow_state"
        and seen[2].get("transient") is False
        and isinstance(seen[2].get("stateEpoch"), str)
        and seen[2]["stateEpoch"]
        and edit[1].get("operation") == "register"
        and isinstance(competition, str)
        and competition
        and isinstance(requested, str)
    ):
        return None

    change = registration_step(edit, applied, scope, branch, "Applied")
    proof = registration_receipt([start, check, seen, answer, read], scope, branch)
    roster = full_registration_roster(read, competition, pending=False)
    if not change or not proof or not roster:
        return None
    page = read[2]["data"]
    if not (
        edit[2]["proposalId"] != start[2]["proposalId"]
        and change.get("readbackAfter")
        and change["readbackAfter"] == check[2]["steps"][0].get("readbackAfter")
        and deadline_flow(
            seen[2]["data"],
            answer[2]["flowState"],
            branch,
            blocker="MustRespondMessage",
        )
        and page.get("isWindowOpen") is True
        and page.get("canConfirm") is True
        and page.get("hasMadeChanges") is False
        and page.get("rules")
        and not page.get("note")
    ):
        return None

    # Both snapshots match the complete reopened selection. Removing exactly
    # the requested additions must reproduce the unedited draft, in ID order.
    selected = [str(i) for i in sorted(roster) if roster[i]["isRegistered"]]
    added = registration_ids(requested)
    if not added:
        return None
    original = ",".join(i for i in selected if i not in added)
    if (
        added.issubset(selected)
        and type(page.get("registeredPlayersCount")) is int
        and page["registeredPlayersCount"] == len(selected)
        and change.get("readbackBefore") == f"draft {competition} [{original}]"
    ):
        key, message, ids = proof
        return key, message, [*ids, edit[2]["requestId"]]


def locked_registration(trail, scope, branch):
    """The mandatory message closed the editor after an explicit addition."""
    if len(trail) < 8:
        return None
    *prior, read = trail
    if prior[-1][0] == "navigate_to_screen":
        navigation = prior.pop()
        if (
            not portal_navigation(navigation)
            or not read_data(navigation, branch)
            or len(prior) < 7
        ):
            return None
    initial, edit, applied, start, check, seen, answer = prior[-7:]
    if seen[0] != "get_game_flow_state" or edit[1].get("operation") != "register":
        return None
    change = registration_step(edit, applied, scope, branch, "Applied")
    step = registration_step(start, check, scope, branch, "Unverified")
    ids = registration_dialog(seen, answer, scope, branch, step)
    competition = start[1].get("expected_competition")
    if not (
        change
        and step
        and ids
        and competition
        and start[1].get("operation") == "confirm"
        and edit[1].get("expected_competition") == competition
        and edit[2]["proposalId"] != start[2]["proposalId"]
        and seen[2].get("transient") is False
        and isinstance(seen[2].get("stateEpoch"), str)
        and seen[2]["stateEpoch"]
        and deadline_flow(
            seen[2]["data"],
            answer[2]["flowState"],
            branch,
            blocker="MustRespondMessage",
        )
    ):
        return None

    old = full_registration_roster(initial, competition, pending=True)
    new = full_registration_roster(read, competition, pending=False)
    if (
        not old
        or not new
        or not only_requested_additions(old, new, edit[1].get("player_ids"))
    ):
        return None
    first, final = read_data(initial, branch), read_data(read, branch)
    if not first or not final or not read_data(seen, branch):
        return None
    # Historical receipts with unchanged quotas can lack native evidence.
    # Never ignore a contradiction or a partially populated pair.
    native = [s["evidence"] for s in (change, step) if s.get("evidence") is not None]
    full_ids = has_registration_ids(change, step)
    if native and not (
        answer[2].get("receiptSource") == "execution"
        and answer[2].get("readbackUnsupported") is False
        and all(
            not entry[2].get("journalReplay")
            and entry[2].get("receiptSource") != "journal"
            and entry[2].get("saveBranchKey", branch) == branch
            and entry[2].get("requestSaveBranchKey", branch) == branch
            for entry in (*prior[-7:], read)
        )
        and registration_addition_evidence(
            change,
            step,
            first,
            final,
            old,
            new,
            seen[2]["data"]["activeDialog"]["dialogKey"],
            require_ids=full_ids,
        )
    ):
        return None
    before = sum(p["isRegistered"] for p in old.values())
    after = sum(p["isRegistered"] for p in new.values())
    if not (
        first.get("hasMadeChanges") is True
        and final.get("hasMadeChanges") is False
        and final.get("canConfirm") is False
        and ("isWindowOpen" not in final or final["isWindowOpen"] is False)
        and not final.get("note")
        and type(first.get("registeredPlayersCount")) is int
        and type(final.get("registeredPlayersCount")) is int
        and first["registeredPlayersCount"] == before
        and final["registeredPlayersCount"] == after
        and remaining_places_match(first, final, after - before)
        and change.get("readbackBefore") == f"draft {competition} [{selection(old)}]"
        and step.get("readbackBefore") == f"draft {competition} [{selection(new)}]"
        and change.get("readbackAfter")
        and change["readbackAfter"] == step.get("readbackAfter")
        and locked_registration_rules(
            step, first, final, new, added=after - before, full_ids=full_ids
        )
    ):
        return None
    ids.extend((edit[2]["requestId"], start[2]["requestId"]))
    return (
        (REGISTRATION, "confirm", "Unverified", start[2]["proposalId"]),
        check[3],
        ids,
    )


def deadline_registration(trail, scope, branch):
    """Verify the unchanged mandatory list once the original editor is gone.

    An older agent could confirm the same list twice before reopening. Check
    both dialogs against the one final roster, without inferring which click
    took effect or treating a second submission as a recovery action.
    """
    if (
        len(trail) >= 10
        and trail[-1][0] == "get_game_flow_state"
        and portal_navigation(trail[-4])
    ):
        initial, *actions, _leave, away, read, end = list(trail)[-10:]
        observations = ((away, "Portal"), (end, "Registration"))
    elif (
        len(trail) >= 13
        and trail[-1][0] == "get_registration_and_numbers"
        and portal_navigation(trail[-2])
    ):
        initial, *actions, _leave, read = list(trail)[-13:]
        observations = ()
    else:
        return []

    first, _, first_seen, first_answer, _ = actions[:5]
    competition = first[1].get("expected_competition")
    current = full_registration_roster(read, competition, pending=False)
    if (
        not competition
        or not current
        or not all(p.get("name") for p in current.values())
    ):
        return []
    final = read[2]["data"]
    if final.get("hasMadeChanges") is not False or final.get("note"):
        return []
    count = sum(p["isRegistered"] for p in current.values())
    if (
        type(final.get("registeredPlayersCount")) is not int
        or final["registeredPlayersCount"] != count
    ):
        return []

    proofs, ids = [], []
    epoch = first_seen[2].get("stateEpoch")
    if not isinstance(epoch, str) or not epoch:
        return []
    for offset in range(0, len(actions), 5):
        start, check, seen, answer, pending = actions[offset : offset + 5]
        proof = registration_receipt([start, check, seen, answer, read], scope, branch)
        if not (
            proof
            and start[1].get("expected_competition") == competition
            and seen[0] == "get_game_flow_state"
            and seen[2].get("transient") is False
            and seen[2].get("stateEpoch") == epoch
        ):
            return []
        step = check[2]["steps"][0]
        before = seen[2]["data"]
        after = answer[2]["flowState"]
        if not step.get("readbackAfter") or not deadline_flow(
            before,
            after,
            branch,
            blocker="NativeResponseRequired" if offset == 0 else None,
        ):
            return []
        if offset and not (
            after == first_answer[2]["flowState"]
            and type(seen[2].get("stateRev")) is int
            and type(first_seen[2].get("stateRev")) is int
            and seen[2]["stateRev"] > first_seen[2]["stateRev"]
            and start[2]["proposalId"] != first[2]["proposalId"]
        ):
            return []

        for entry in (initial, pending):
            if full_registration_roster(entry, competition, pending=True) != current:
                return []
            page = entry[2]["data"]
            if not (
                page.get("canUndoChanges") is True
                and (
                    page.get("hasMadeChanges") is True
                    or (entry is pending and page.get("hasMadeChanges") is None)
                )
                and type(page.get("registeredPlayersCount")) is int
                and page["registeredPlayersCount"] == count
                and page.get("additionalRules") == final.get("additionalRules")
                and registration_snapshot_matches(step, page, current)
            ):
                return []
        proofs.append(proof)
        ids.extend(proof[2])

    for entry, screen in observations:
        if not (
            daily_flow_read(entry, epoch, branch, after["clubName"])
            and entry[2]["data"].get("activeScreen") == screen
            and entry[2]["data"].get("currentDate") == after["currentDate"]
        ):
            return []
    return [(key, message, ids) for key, message, _ in proofs]


def registration_edits(entries, competition, roster, scope, branch):
    """Reconstruct the selectable IDs from an empty editor and its verified changes."""
    if not entries or len(entries) % 2:
        return None
    selected, removed, proposals, ids = set(), set(), set(), []
    for edit, applied in zip(entries[::2], entries[1::2], strict=True):
        args = edit[1]
        step = registration_step(edit, applied, scope, branch, "Applied")
        draft = f"draft {competition} [{','.join(map(str, sorted(selected)))}]"
        if not (
            step
            and args.get("expected_competition") == competition
            and edit[2]["proposalId"] not in proposals
            and step.get("readbackBefore") == draft
        ):
            return None
        snapshot = step.get("readbackAfter")
        fields = re.fullmatch(
            r"draft "
            + re.escape(competition)
            + r" \[([0-9,]+)\], allRulesMet=(?:True|False), canConfirm=True, "
            r"selected=([1-9][0-9]*)/([1-9][0-9]*), rules=\[(.+)\]",
            snapshot if isinstance(snapshot, str) else "",
        )
        if not fields or not (tokens := registration_ids(fields[1])):
            return None
        current = set(map(int, tokens))
        if not proposals:
            if args.get("operation") != "auto_select" or args.get("player_ids"):
                return None
            # The native draft includes players the list can omit. Count an extra
            # only if selected here and later *explicitly removed* by permanent ID.
            population = roster.keys() | current
        else:
            requested = registration_ids(args.get("player_ids"))
            if not requested:
                return None
            players = set(map(int, requested))
            if args.get("operation") == "unregister" and players <= selected:
                if current != selected - players:
                    return None
                removed.update(players)
            elif (
                args.get("operation") == "register"
                and players <= roster.keys() - selected
            ):
                if current != selected | players:
                    return None
            else:
                return None
        if (
            fields[1] != ",".join(map(str, sorted(current)))
            or fields[2] != str(len(current))
            or fields[3] != str(len(population))
        ):
            return None
        selected = current
        ids.append(edit[2]["requestId"])
        proposals.add(edit[2]["proposalId"])
    if (
        selected == {i for i, p in roster.items() if p["isRegistered"]}
        and population == roster.keys() | removed
    ):
        return ids, proposals, removed, snapshot


def reopened_edited_registration(trail, scope, branch):
    """Verify an edited automatic selection after leaving and reopening its editor."""
    if len(trail) < 11 or trail[-2][0] != "get_registration_and_numbers":
        return None
    *prior, start, check, seen, answer, leave, away, read, end = trail
    competition = start[1].get("expected_competition")
    if not (
        isinstance(competition, str)
        and competition
        and start[1].get("operation") == "confirm"
        and seen[0] == "get_game_flow_state"
        and portal_navigation(leave)
    ):
        return None
    step = registration_step(start, check, scope, branch, "Unverified")
    ids = registration_dialog(seen, answer, scope, branch, step)
    roster = full_registration_roster(read, competition, pending=False)
    if not step or not ids or not roster:
        return None
    before, after = seen[2]["data"], answer[2]["flowState"]
    epoch, club = seen[2].get("stateEpoch"), before["clubName"]
    revs = [entry[2].get("stateRev") for entry in (seen, away, end)]
    state = before.get("continueState")
    if not (
        isinstance(epoch, str)
        and epoch
        and seen[2].get("transient") is False
        and all(type(r) is int for r in revs)
        and revs[0] < revs[1] < revs[2]
        and state in ("Messages", "CanContinue")
        and deadline_flow(before, after, branch, blocker=None, state=state)
        and all(
            daily_flow_read(entry, epoch, branch, club)
            and entry[2]["data"].get("currentDate") == before["currentDate"]
            and entry[2]["data"].get("continueState") == state
            and entry[2]["data"].get("activeScreen") == screen
            for entry, screen in ((away, "Portal"), (end, "Registration"))
        )
    ):
        return None
    while prior and prior[-1][0] in (REGISTRATION, "check_proposal"):
        prior.pop()
    if not prior:
        return None
    initial = prior[-1]
    edits = list(trail)[len(prior) : -8]
    page, final = initial[2].get("data"), read[2]["data"]
    if not (
        initial[0] == "get_registration_and_numbers"
        and initial[1].get("section") == "registration"
        and initial[1].get("allow_navigation") is True
        and initial[2].get("ok") is True
        and isinstance(page, dict)
        and page.get("competitionName") == competition
        and page.get("isPageOpen") is True
        and page.get("hasMadeChanges") is True
        and page.get("hasUnconfirmedChanges") is True
        and type(page.get("registeredPlayersCount")) is int
        and page["registeredPlayersCount"] == 0
        and final.get("hasMadeChanges") is False
        and all(
            p.get("canConfirm") is False and not p.get("note") for p in (page, final)
        )
    ):
        return None
    old = registration_roster(page)
    count = sum(p["isRegistered"] for p in roster.values())
    if not (
        old
        and old.keys() == roster.keys()
        and count
        and type(final.get("registeredPlayersCount")) is int
        and final["registeredPlayersCount"] == count
        and remaining_places_match(page, final, count)
        and all(
            p.get("name")
            and p["isRegistered"] is False
            and type(p.get("isEligible")) is bool
            and (not roster[i]["isRegistered"] or p["isEligible"])
            and roster[i]
            == dict(
                p,
                isEligible=roster[i]["isRegistered"],
                isRegistered=roster[i]["isRegistered"],
            )
            for i, p in old.items()
        )
    ):
        return None
    chain = registration_edits(edits, competition, roster, scope, branch)
    if not chain:
        return None
    requests, proposals, removed, snapshot = chain
    if (
        start[2]["proposalId"] not in proposals
        and step.get("readbackBefore") == f"draft {competition} [{selection(roster)}]"
        and step.get("readbackAfter") == snapshot
        and registration_snapshot_matches(step, final, roster, removed=removed)
    ):
        return (
            (REGISTRATION, "confirm", "Unverified", start[2]["proposalId"]),
            check[3],
            [*requests, start[2]["requestId"], *ids],
        )


def clean_registration_additions(recent, branch, old, current):
    """Bind the native draft and dialog to a previously clean editable list."""
    initial, _, applied, _, check, seen, answer, pending = recent[:8]
    leave, away, read, end = recent[8:]
    first, interim, final = (
        read_data(page, branch) for page in (initial, pending, read)
    )
    if not (first and interim and final):
        return False
    before, after = seen[2]["data"], answer[2]["flowState"]
    revs = [e[2].get("stateRev") for e in (seen, away, end)]
    if not (
        portal_navigation(leave)
        and deadline_flow(before, after, branch, blocker=None)
        and away[2]["data"].get("activeScreen") == "Portal"
        and all(type(rev) is int for rev in revs)
        and revs[0] < revs[1] < revs[2]
        and all(e[2]["data"].get("continueState") == "CanContinue" for e in (away, end))
        and answer[2].get("receiptSource") == "execution"
        and answer[2].get("readbackUnsupported") is False
        and all(
            not e[2].get("journalReplay")
            and e[2].get("saveBranchKey", branch) == branch
            and e[2].get("requestSaveBranchKey", branch) == branch
            for e in recent
        )
        and all(
            p.get("isWindowOpen") is True
            and p.get("canConfirm") is True
            and type(p.get("registeredPlayersCount")) is int
            for p in (first, interim, final)
        )
        and not first.get("note")
        and not final.get("note")
        and str(interim.get("note", "")).startswith(
            "Registration editor or selected IDs could not be verified."
        )
        and interim.get("additionalRules") == final.get("additionalRules")
        and interim["registeredPlayersCount"] == final["registeredPlayersCount"]
    ):
        return False

    change, confirm = applied[2]["steps"][0], check[2]["steps"][0]
    return registration_addition_evidence(
        change,
        confirm,
        first,
        final,
        old,
        current,
        before["activeDialog"]["dialogKey"],
        require_ids=has_registration_ids(change, confirm),
    )


def reopened_registration(trail, scope, branch):
    """A Daily addition was ambiguous until a fresh editor proved it clean."""
    if len(trail) < 12 or trail[-2][0] != "get_registration_and_numbers":
        return None
    recent = list(trail)[-12:]
    initial, edit, applied, start, check, seen, answer, pending = recent[:8]
    leave, away, read, end = recent[8:]
    if seen[0] != "get_game_flow_state":
        return None
    proof = registration_receipt([start, check, seen, answer, read], scope, branch)
    change = registration_step(edit, applied, scope, branch, "Applied")
    competition = start[1].get("expected_competition")
    if not proof or not change or not competition:
        return None
    first_page = read_data(initial, branch)
    clean = bool(first_page and first_page.get("hasMadeChanges") is False)
    old = full_registration_roster(initial, competition, pending=not clean)
    # Only the intermediate observation can omit the default navigation flag.
    # Both independent full lists still require explicit navigation.
    draft = full_registration_roster(
        pending, competition, pending=True, default_navigation=clean
    )
    current = full_registration_roster(read, competition, pending=False)
    requested = edit[1].get("player_ids")
    step = check[2]["steps"][0]
    if not (
        old
        and current
        and draft == current
        and initial[2]["data"].get("canUndoChanges") is True
        and (clean or initial[2]["data"].get("hasMadeChanges") is None)
        and pending[2]["data"].get("hasMadeChanges") is None
        and read[2]["data"].get("hasMadeChanges") is False
        and edit[1].get("operation") == "register"
        and edit[1].get("expected_competition") == competition
        and edit[2]["proposalId"] != start[2]["proposalId"]
        and isinstance(requested, str)
        and (clean or "," not in requested)
        and only_requested_additions(old, current, requested)
        and change.get("readbackBefore") == f"draft {competition} [{selection(old)}]"
        and change.get("readbackAfter")
        and change["readbackAfter"] == step.get("readbackAfter")
        and registration_snapshot_matches(step, pending[2]["data"], draft)
    ):
        return None
    before = seen[2]["data"]
    first = answer[2]["flowState"]
    epoch = seen[2].get("stateEpoch")
    if not (
        isinstance(epoch, str)
        and epoch
        and seen[2].get("transient") is False
        and before.get("activeScreen") == first.get("activeScreen") == "Registration"
        and before.get("mustRespondCount") == 0
        and idle_daily_flow(first, branch, before["clubName"])
        and daily_flow_read(away, epoch, branch, before["clubName"])
        and daily_flow_read(end, epoch, branch, before["clubName"])
    ):
        return None
    outside, final = away[2]["data"], end[2]["data"]
    day = outside.get("currentDate")
    if not (
        outside.get("activeScreen") in ("Portal", "Inbox")
        and final.get("activeScreen") == "Registration"
        and final.get("currentDate") == day
        and leave[2].get("ok") is True
    ):
        return None
    if clean and not clean_registration_additions(recent, branch, old, current):
        return None
    proof[2].append(edit[2]["requestId"])
    # Never advance the game for this check. If normal play already advanced
    # a day, require the same fully identified action and the observed date.
    if leave[0] == "navigate_to_screen":
        if day == before["currentDate"] and portal_navigation(leave):
            return proof
    elif leave[0] == "advance_game":
        rid = scoped_request(scope, leave[1])
        receipt = leave[2]
        try:
            elapsed = date.fromisoformat(day) - date.fromisoformat(
                before["currentDate"]
            )
        except (TypeError, ValueError):
            return None
        if (
            elapsed.days == 1
            and rid
            and receipt.get("requestId") == rid
            and receipt.get("requestSaveBranchKey") == branch
            and receipt.get("status") == "Applied"
            and receipt.get("submitted") is True
            and receipt.get("daysElapsed") == 1
            and idle_daily_flow(receipt.get("flowState"), branch, before["clubName"])
            and receipt["flowState"].get("currentDate") == day
            and receipt["flowState"].get("activeScreen") == outside["activeScreen"]
        ):
            proof[2].append(rid)
            return proof


def revised_registration(trail, final_proof, scope, branch):
    """An earlier pending list was explicitly extended and the entire new list verified."""
    if len(trail) < 13:
        return None
    *prior, final, checked, seen, answer, read = trail
    if seen[0] != "get_game_flow_state":
        return None
    flow = answer[2]["flowState"]
    if prior[-1][0] == "get_game_flow_state":
        status = prior.pop()[2]
        # Direct flow reads serialize nulls that action receipts omit.
        state = status.get("data")
        if (
            status.get("ok") is not True
            or not isinstance(state, dict)
            or any(state.get(k) != flow.get(k) for k in state.keys() | flow.keys())
        ):
            return None
    *prior, edit, applied = prior
    change = registration_step(edit, applied, scope, branch, "Applied")
    if not change or edit[1].get("operation") != "register":
        return None

    # Only text inspection and re-reading this proposal can separate the
    # pending page from the addition. Never follow cache paths in tool output.
    repeats = []
    while prior and prior[-1][0] in (
        "get_screen_snapshot",
        "check_proposal",
        "duplicate_check",
    ):
        item = prior.pop()
        if item[0] != "get_screen_snapshot":
            repeats.append(item)
    if len(prior) < 6:
        return None
    initial, start, first, dialog, accepted, pending = prior[-6:]
    latest = repeats[0] if repeats else first
    old = registration_step(start, latest, scope, branch, "Unverified")
    ids = registration_dialog(dialog, accepted, scope, branch, old)
    if not (
        old
        and ids
        and old.get("readbackAfter")
        and start[1].get("operation") == "confirm"
        and dialog[0] == "get_game_flow_state"
        and accepted[2].get("flowState") == flow
        and all(
            entry[2]["data"].get("activeScreen") == "Registration"
            for entry in (dialog, seen)
        )
        and flow.get("activeScreen") == "Registration"
        and flow.get("isDuringMatch") is False
        and len({r[2]["proposalId"] for r in (start, edit, final)}) == 3
    ):
        return None
    for check in [first, *repeats]:
        if check[0] == "duplicate_check":
            if (
                check[1].get("proposal_id") != start[2]["proposalId"]
                or "request_id" in check[1]
            ):
                return None
        elif registration_step(start, check, scope, branch, "Unverified") != old:
            return None

    competition = read[2]["data"].get("competitionName")
    if not competition or any(
        action[1].get("expected_competition") != competition
        for action in (start, edit, final)
    ):
        return None
    before = full_registration_roster(initial, competition, pending=True)
    previous = full_registration_roster(pending, competition, pending=True)
    current = full_registration_roster(read, competition, pending=False)
    # registration_receipt has already verified the last confirm against read.
    if not (
        previous
        and current
        and before == previous
        and old.get("readbackBefore") == f"draft {competition} [{selection(previous)}]"
        and registration_snapshot_matches(old, initial[2]["data"], previous)
        and registration_snapshot_matches(old, pending[2]["data"], previous)
        and change.get("readbackBefore") == old["readbackBefore"]
        and change.get("readbackAfter")
        and change["readbackAfter"] == checked[2]["steps"][0].get("readbackAfter")
        and only_requested_additions(previous, current, edit[1].get("player_ids"))
    ):
        return None
    ids.extend((start[2]["requestId"], edit[2]["requestId"], *final_proof[2]))
    return (
        (REGISTRATION, "confirm", "Unverified", start[2]["proposalId"]),
        latest[3],
        ids,
    )


SUBSTITUTION = "propose_match_substitution"


def live_teams(receipt):
    """Read complete compact rows only. Static selections and unchanged keys cannot prove a switch."""
    tool, _, result, _ = receipt
    if tool == "wait_for_match_event":
        match = result.get("liveState")
        if (
            not isinstance(match, dict)
            or match.get("hasBindingLineupReadback") is False
            or any(
                result.get(k) != match.get(k)
                for k in ("matchId", "minute", "period", "isDuringMatch", "isPaused")
            )
        ):
            return None
    elif tool == "get_live_match_state":
        match = result.get("data")
        if (
            not isinstance(match, dict)
            or match.get("hasBindingLineupReadback") is not True
        ):
            return None
    else:
        return None
    if not (
        result.get("ok") is True
        and match.get("isDuringMatch") is True
        and match.get("hasLiveLineupReadback") is True
        and match.get("pendingSubstitutions") == []
        and match.get("playerFields")
        == "id,name,position,condition,yellow,red,injured,rating,slot"
        and type(match.get("minute")) is int
    ):
        return None
    lineup, bench = match.get("lineup"), match.get("bench")
    if not isinstance(lineup, list) or not isinstance(bench, list):
        return None
    rows = lineup + bench
    if not all(
        isinstance(p, list)
        and len(p) == 9
        and type(p[0]) is int
        and p[0] > 0
        and isinstance(p[1], str)
        and p[1]
        and type(p[8]) is int
        and p[5] is False
        for p in rows
    ) or len({p[0] for p in rows}) != len(rows):
        return None
    if [p[8] for p in lineup] != list(range(len(lineup))):
        return None
    return match, [p[:2] for p in lineup], {p[0]: p[1] for p in bench}


def forced_exit_lineups(before, vacant, after, target):
    """Prove XI -> ten with one forced vacancy -> same XI with exactly one new player."""
    initial, missing, final = map(live_teams, (before, vacant, after))
    slot, off, on = target
    if not initial or not missing or not final or vacant[0] != "get_live_match_state":
        return None
    start, xi, bench = initial
    gap, ten, waiting = missing
    end, restored, remaining = final
    if not (
        len(xi) == 11
        and xi[slot][0] == off
        and on in bench
        and waiting == bench
        and ten == xi[:slot] + xi[slot + 1 :]
        and restored == xi[:slot] + [[on, bench[on]]] + xi[slot + 1 :]
        and remaining == {pid: name for pid, name in bench.items() if pid != on}
        and start["lineup"][slot][2]
        and start["lineup"][slot][2] == end["lineup"][slot][2]
        and gap.get("canMakeSubstitution") is True
        and not gap.get("sentOff")
    ):
        return None
    for state, source in ((start, "binding"), (gap, "tactics-table")):
        injuries = state.get("injuredPlayers")
        if not isinstance(injuries, list) or not any(
            isinstance(p, dict)
            and p.get("playerId") == off
            and p.get("name") == xi[slot][1]
            and p.get("slotIndex") == slot
            and p.get("mustSubOff") is True
            and p.get("source") == source
            and p.get("position") == start["lineup"][slot][2]
            for p in injuries
        ):
            return None
    used = start.get("usedSubstituteIds")
    if not (
        isinstance(used, list)
        and all(type(i) is int and i > 0 for i in used)
        and len(set(used)) == len(used) == start.get("subsUsed")
        and on not in used
        and gap.get("usedSubstituteIds") == used
        and end.get("usedSubstituteIds") == sorted([*used, on])
        and start.get("isPaused") is True
        and gap.get("isPaused") is True
        and start["minute"] == gap["minute"] < end["minute"]
        and start.get("period")
        and all(
            start.get(k) == gap.get(k) == end.get(k)
            for k in ("matchId", "period", "homeTeam", "awayTeam")
        )
    ):
        return None
    for key, change in (
        ("subsUsed", 1),
        ("subsRemaining", -1),
        ("nativeSubsRemaining", -1),
        ("subsAllowed", 0),
        ("substitutionStoppagesRemaining", -1),
    ):
        if not (
            type(start.get(key)) is int
            and start[key] == gap.get(key)
            and end.get(key) == start[key] + change
        ):
            return None

    return start, end


def forced_exit_receipt(trail, scope, branch):
    """A rejected injury draft may disappear when FM removes the starter.
    Reconcile only after the same replacement is independently seen playing once.
    """
    if not scope or not branch or len(trail) < 12:
        return None
    # The original agent may have tried to resume while the tactics panel was still open.
    entries = list(trail)[-13:]
    panel = None
    if len(entries) == 13 and entries[3][0] in (
        "control_match_flow",
        "get_match_day_flow",
    ):
        panel = entries.pop(3)
    if len(entries) > 12:
        entries = entries[-12:]
    (
        before,
        first,
        queued,
        reject,
        answer,
        vacant,
        flow,
        lost,
        second,
        staged,
        close,
        after,
    ) = entries
    old = submitted_step(first, queued, scope, branch, SUBSTITUTION, "PendingInGame")
    failed = submitted_step(first, lost, scope, branch, SUBSTITUTION, "Unverified")
    new = submitted_step(second, staged, scope, branch, SUBSTITUTION, "PendingInGame")
    if not old or not failed or not new:
        return None
    keys = ("slot_index", "off_player_id", "on_player_id")
    slot, off, on = target = tuple(first[1].get(k) for k in keys)
    if not (
        all(type(v) is int for v in target)
        and 0 <= slot < 11
        and off != on
        and all(type(second[1].get(k)) is int for k in keys)
        and target == tuple(second[1].get(k) for k in keys)
        and first[2]["proposalId"] != second[2]["proposalId"]
        and old.get("stepId")
        and old["stepId"] == failed.get("stepId")
        and new.get("stepId")
        and new["stepId"] != old["stepId"]
    ):
        return None

    lineups = forced_exit_lineups(before, vacant, after, target)
    if not lineups:
        return None
    start, end = lineups
    if not verified_injury_steps(entries, panel, branch, start, target):
        return None
    ids = [first[2]["requestId"], second[2]["requestId"]]

    def action(entry, verb, status):
        tool, args, value, _ = entry
        dialog = verb == "primary"
        rid = scoped_request(scope, args)
        ids.append(rid)
        return (
            tool == ("respond_dialog" if dialog else "control_match_flow")
            and args.get("action") == verb
            and args.get("confirm_changes", True) is True
            and rid
            and rid == value.get("requestId")
            and value.get("requestSaveBranchKey") == branch
            and all(
                isinstance(layer, dict)
                and layer.get("submitted") is True
                and layer.get("ok") is (status == "Applied")
                and layer.get("status") == status
                for layer in ([value] if dialog else [value, value.get("result")])
            )
        )

    if not (
        action(reject, "close_panel", "Rejected")
        and action(answer, "primary", "Applied")
        and action(close, "close_panel", "Applied")
        and flow[0] == "get_match_day_flow"
        and flow[2].get("ok") is True
    ):
        return None
    answered = answer[2].get("flowState")
    home, away = start.get("homeTeam"), start.get("awayTeam")
    if not (
        isinstance(answered, dict)
        and answered.get("isLoaded") is True
        and answered.get("isDuringMatch") is True
        and not answered.get("activeDialog")
        and answered.get("saveBranchKey") == branch
        and answered.get("clubName") in (home, away)
        and home
        and away
        and home != away
        and answered.get("currentDate")
        and answered.get("stage") == "MatchDay"
        and start.get("matchId")
        == answered.get("matchId")
        == f"{home}_vs_{away}_{answered['currentDate']}"
        and answer[2].get("readbackAfter") == "Closed"
    ):
        return None

    blocked = reject[2].get("matchDayFlow")
    closed = close[2].get("matchDayFlow")
    panels = [blocked, flow[2].get("data")]
    if panel:
        if panel[0] == "get_match_day_flow" and panel[2].get("ok") is True:
            panels.append(panel[2].get("data"))
        elif action(panel, "resume", "Unverified"):
            panels.append(panel[2].get("matchDayFlow"))
        else:
            return None
    if not all(
        isinstance(p, dict)
        and p.get("isDuringMatch") is True
        and p.get("phase") == start["period"]
        and p.get("minute") == start["minute"]
        and p.get("isPaused") is True
        and p.get("score")
        == f"{home} {start.get('homeScore')}-{start.get('awayScore')} {away}"
        and p.get("isPanelOpen") is True
        and p.get("panelKind") == "InMatchTactics"
        and f"#{off}, slot {slot}," in str(p.get("injuryStopPlayer"))
        for p in panels
    ):
        return None
    dialog = blocked.get("activeDialog")
    if not (
        isinstance(dialog, dict)
        and dialog.get("isOpen") is True
        and dialog.get("title") == answer[1].get("expected_title") == "有受伤的球员"
        and dialog.get("primaryLabel") == "确定"
        and dialog.get("buttons") == ["确定"]
        and dialog.get("dialogKey")
        and dialog["dialogKey"] == answer[1].get("expected_dialog_key")
        and not flow[2]["data"].get("activeDialog")
        and isinstance(closed, dict)
        and closed.get("isDuringMatch") is True
        and closed.get("phase") == start["period"]
        and closed.get("isPanelOpen") is False
        and not closed.get("activeDialog")
        and type(closed.get("minute")) is int
        and start["minute"] <= closed["minute"] <= end["minute"]
    ):
        return None
    return (SUBSTITUTION, "", "Unverified", first[2]["proposalId"]), lost[3], ids


def chat_action(args, value, scope, branch, *, failure=None):
    """Check the journal and native action result, including an exact refusal if expected."""
    rid = scoped_request(scope, args)
    applied = failure is None
    return (
        rid
        and value.get("requestId") == rid
        and live_action(value, "respond_conversation", branch)
        and all(
            isinstance(layer, dict)
            and not layer.get("flowStateNeedsRefresh")
            and not layer.get("journalReplay")
            and layer.get("saveBranchKey", branch) == branch
            and layer.get("ok") is applied
            and layer.get("submitted") is applied
            and layer.get("status") == ("Applied" if applied else "Failed")
            and (applied or layer.get("message") == failure)
            for layer in (value, value.get("result"))
        )
        and all(
            key not in value or value[key] == value["result"].get(key)
            for key in ("message", "readbackAfter")
        )
    )


def chat_returned_to_daily(start, finish, branch):
    """The same loaded game went from a single chat blocker to an unblocked day."""
    if not all(
        snapshot.get("ok") is True
        and snapshot.get("transient") is False
        and type(snapshot.get("stateRev")) is int
        and isinstance(flow := snapshot.get("data"), dict)
        and flow.get("isLoaded") is True
        and flow.get("saveBranchKey") == branch
        and flow.get("isProcessing") is False
        and flow.get("isSaving") is False
        and flow.get("isDuringMatch") is False
        and "activeDialog" in flow
        and flow["activeDialog"] is None
        and type(flow.get("mustRespondCount")) is int
        and flow["mustRespondCount"] == 0
        for snapshot in (start, finish)
    ):
        return False
    before, after = start["data"], finish["data"]
    blockers = before.get("blockers")
    return (
        isinstance(start.get("stateEpoch"), str)
        and start["stateEpoch"]
        and start["stateEpoch"] == finish.get("stateEpoch")
        and start["stateRev"] < finish["stateRev"]
        and all(
            isinstance(before.get(field), str)
            and before[field]
            and before[field] == after.get(field)
            for field in ("clubName", "currentDate")
        )
        and before.get("stage") == "Conversation"
        and before.get("activeConversationType") == "PlayerChat"
        and isinstance(blockers, list)
        and len(blockers) == 1
        and isinstance(blockers[0], dict)
        and blockers[0].get("kind") == "Conversation"
        and after.get("stage") == "Daily"
        and "activeConversationType" in after
        and after["activeConversationType"] is None
        and after.get("blockers") == []
        and after.get("canContinue") is True
    )


def auto_closed_chat_receipt(trail, scope, branch):
    """A reply left zero options and the game closed the chat before end_talk ran."""
    if not scope or not branch or len(trail) < 6:
        return None
    tool, end, failure, message = trail[-3]
    flow, _, final, _ = trail[-2]
    inbox, query, result, _ = trail[-1]
    closed = failure.get("conversation")
    mail = result.get("data")
    if not (
        tool == "respond_conversation"
        and end.get("action") == "end_talk"
        and set(end) == {"action", "expected_conversation_key", "request_id"}
        and chat_action(
            end, failure, scope, branch, failure="No active conversation in FM27."
        )
        and failure["result"].get("readbackAfter") is None
        and isinstance(closed, dict)
        and closed.get("isActive") is False
        and closed.get("conversationType") == "None"
        and closed.get("canEndTalk") is False
        and closed.get("canDelegateToAssistant") is False
        and closed.get("options") == []
        and flow == "get_game_flow_state"
        and inbox == "get_inbox"
        and query.get("filter") == "must_respond"
        and query.get("mode", "list") == "list"
        and query.get("include_messages", True) is True
        and query.get("allow_navigation", False) is False
        and "message_id" not in query
        and result.get("ok") is True
        and isinstance(mail, dict)
        and mail.get("filter") == "must_respond"
        and type(mail.get("mustRespondCount")) is int
        and mail["mustRespondCount"] == 0
        and mail.get("messages") == []
    ):
        return None

    # Walk back only to the immediately preceding flow. Never cross another action.
    start = next(
        (i for i in range(len(trail) - 4, -1, -1) if trail[i][0] == flow), None
    )
    if start is None or not chat_returned_to_daily(trail[start][2], final, branch):
        return None
    ids = chat_replies(
        list(trail)[start + 1 : -3], scope, branch, end["expected_conversation_key"]
    )
    if ids:
        ids.append(failure["requestId"])
        return (
            (tool, "end_talk", "Failed", (scoped_request(scope, end), None)),
            message,
            ids,
        )


def chat_reply(chat, args, value, scope, branch):
    """One enabled option in the current conversation, followed by a different prompt or exit."""
    index = args.get("option_index")
    return (
        args.get("action") == "reply"
        and set(args)
        == {"action", "expected_conversation_key", "option_index", "request_id"}
        and isinstance(chat, dict)
        and chat.get("isActive") is True
        and chat.get("conversationType") == "PlayerChat"
        and isinstance(key := chat.get("conversationKey"), str)
        and key
        and key == args.get("expected_conversation_key")
        and type(index) is int
        and 0 <= index <= 100
        and isinstance(options := chat.get("options"), list)
        and index < len(options)
        and isinstance(options[index], dict)
        and type(options[index].get("index")) is int
        and options[index]["index"] == index
        and options[index].get("isEnabled") is True
        and chat_action(args, value, scope, branch)
        and isinstance(value.get("conversation"), dict)
        and value["conversation"].get("conversationKey") != key
    )


def chat_replies(actions, scope, branch, end_key):
    """Follow each enabled choice from the initial read to the last, empty chat."""
    if actions and actions[0][0] == "get_schedule_and_standings":
        schedule = actions.pop(0)[2]
        if schedule.get("ok") is not True or not isinstance(schedule.get("data"), dict):
            return None
    if len(actions) < 2 or actions[0][0] != "get_active_conversation":
        return None
    read = actions.pop(0)[2]
    if read.get("ok") is not True:
        return None
    chat = read.get("data")
    recheck = None
    if actions[-1][0] == "get_active_conversation":
        recheck = actions.pop()[2]
    ids = []
    for name, args, value, _ in actions:
        if not (
            name == "respond_conversation"
            and chat_reply(chat, args, value, scope, branch)
            and value["result"].get("readbackAfter") == ""
        ):
            return None
        ids.append(value["requestId"])
        chat = value["conversation"]

    if (
        ids
        and chat.get("isActive") is True
        and chat.get("conversationType") == "PlayerChat"
        and chat.get("canEndTalk") is True
        and chat.get("canDelegateToAssistant") is False
        and chat.get("options") == []
        and isinstance(end_key, str)
        and end_key
        and chat.get("conversationKey") == end_key
        and value.get("message")
        == value["result"].get("message")
        == "Submitted 'reply'; conversation continues (0 options)."
        and (
            recheck is None or recheck.get("ok") is True and recheck.get("data") == chat
        )
    ):
        return ids


def chat_close_receipt(trail, scope, branch):
    """The only close action was a reply. Confirm it without retrying the write."""
    if not scope or not branch or len(trail) < 3:
        return None
    tool, end, failure, message = trail[-2]
    _, reply, final, _ = trail[-1]
    if tool != "respond_conversation" or end.get("action") != "end_talk":
        return None

    ids = []

    def receipt(args, value, success):
        reason = (
            None if success else "Could not execute conversation action 'end_talk'."
        )
        if not chat_action(args, value, scope, branch, failure=reason):
            return False
        ids.append(value["requestId"])
        return True

    name, args, before, _ = trail[-3]
    if name == "get_active_conversation" and before.get("ok") is True:
        chat = before.get("data")
    elif (
        name == "respond_conversation"
        and args.get("action") == "reply"
        and receipt(args, before, True)
        and before["result"].get("readbackAfter") != "ConversationEnded"
    ):
        chat = before.get("conversation")
    else:
        return None
    index = reply.get("option_index")
    if (
        type(index) is not int
        or not 0 <= index <= 100
        or chat != failure.get("conversation")
    ):
        return None
    for snapshot in (chat, failure.get("conversation")):
        if not isinstance(snapshot, dict):
            return None
        options = snapshot.get("options")
        if not (
            snapshot.get("isActive") is True
            and snapshot.get("conversationType") == "PlayerChat"
            and snapshot.get("canEndTalk") is False
            and isinstance(options, list)
            and len(options) == 1
            and isinstance(options[0], dict)
            and options[0].get("text") == "结束聊天"
            and options[0].get("isEnabled") is True
            and type(options[0].get("index")) is int
            and options[0]["index"] == index
        ):
            return None

    key = chat.get("conversationKey")
    ended = final.get("conversation")
    if (
        isinstance(key, str)
        and key
        and end.get("expected_conversation_key")
        == reply.get("expected_conversation_key")
        == key
        and set(end) == {"action", "expected_conversation_key", "request_id"}
        and set(reply) == {*end, "option_index"}
        and receipt(end, failure, False)
        and not failure["result"].get("readbackAfter")
        and receipt(reply, final, True)
        and final["result"].get("readbackAfter") == "ConversationEnded"
        and isinstance(ended, dict)
        and ended.get("isActive") is False
        and ended.get("conversationType") == "None"
        and ended.get("options") == []
    ):
        return (
            (tool, "end_talk", "Failed", (scoped_request(scope, end), None)),
            message,
            ids,
        )


def press_receipt(trail, final, scope, branch):
    """A step stopped before Continue. Prove the required press invitation was handled."""
    if not scope or not branch or len(trail) < 5:
        return None
    first = next(
        (i for i in reversed(range(len(trail))) if trail[i][0] == "advance_game"), None
    )
    if first is None:
        return None
    (_, advance, failure, message), *rest = list(trail)[first:]
    before = failure.get("flowState")
    blockers = before.get("blockers") if isinstance(before, dict) else None
    rid = scoped_request(scope, advance)
    if not (
        advance.get("mode", "step") == "step"
        and rid
        and failure.get("requestId") == rid
        and live_action(failure, "advance_game", branch)
        and failure.get("status") == "Failed"
        and failure.get("ok") is False
        and failure.get("submitted") is False
        and isinstance(blockers, list)
        and len(blockers) == 1
        and isinstance(blockers[0], dict)
        and blockers[0].get("kind") == "MustRespondMessage"
        and before.get("mustRespondCount") == 1
        and before.get("stage") == "Daily"
        and before.get("continueState") == "CanContinue"
        and before.get("mustRespondGrouping") == "0"
        and not before.get("activeDialog")
        and not before.get("activeConversationType")
    ):
        return None

    # Only list/alerts lookups may intervene before the enabled message detail.
    split = next((i for i, row in enumerate(rest) if row[0] != "get_inbox"), 0)
    if not split or len(rest) < split + 3:
        return None
    name, args, result, _ = rest[split]
    target = inbox_target(args, result, scope, branch)
    if name != "respond_inbox_message" or not target:
        return None
    _, day, mid, subject, action = target
    if failure.get("message") not in (
        "FM27 did not expose a single required inbox message.",
        f"Inbox message '{subject}' ({mid}) has an available response. Choose it with respond_inbox_message.",
    ):
        return None
    if not press_lookup(rest[:split], mid, subject, action, branch):
        return None

    opened = result["flowState"]
    after = final.get("data")
    if not (
        inbox_applied(target, result)
        and result.get("readbackAfter") == "PlayerChat"
        and opened.get("stage") == "Conversation"
        and opened.get("activeConversationType") == "PlayerChat"
        and opened.get("mustRespondCount") == 0
        and final.get("ok") is True
        and final.get("transient", False) is False
        and not final.get("journalReplay")
        and isinstance(after, dict)
        and after.get("stage") == "Daily"
        and after.get("mustRespondCount") == 0
        and not after.get("activeConversationType")
        and not after.get("activeDialog")
        and after.get("blockers") == []
        and isinstance(before.get("clubName"), str)
        and before["clubName"]
        and all(
            f.get("isLoaded") is True
            and type(f.get("mustRespondCount")) is int
            and f.get("saveBranchKey") == branch
            and f.get("currentDate") == day
            and f.get("clubName") == before["clubName"]
            and f.get("isDuringMatch") is False
            for f in (before, opened, after)
        )
    ):
        return None
    name, _, read, _ = rest[split + 1]
    conversation = read_data(rest[split + 1], branch)
    if name != "get_active_conversation" or read.get("ok") is not True:
        return None
    ids = [rid, result["requestId"]]
    replies = rest[split + 2 :]
    for pos, (tool, call, reply, _) in enumerate(replies):
        expected = "ConversationEnded" if pos == len(replies) - 1 else ""
        if not (
            tool == "respond_conversation"
            and chat_reply(conversation, call, reply, scope, branch)
            and reply["result"].get("readbackAfter") == expected
        ):
            return None
        ids.append(reply["requestId"])
        conversation = reply["conversation"]
    if conversation.get("isActive") is False:
        return (
            ("advance_game", "", "Failed", (scoped_request(scope, advance), None)),
            message,
            ids,
        )


def press_lookup(reads, mid, subject, action, branch):
    """List may lag behind alerts. Require an enabled action on the actual message."""
    _, lookup, detail, _ = reads[-1]
    for entry in reads[:-1]:
        query, data = entry[1], read_data(entry, branch)
        if not data:
            return False
        if query.get("mode") == "list" and query.get("filter") == "must_respond":
            items = data.get("messages")
            if (
                not isinstance(items, list)
                or data.get("mustRespondCount") != len(items)
                or len(items) > 1
            ):
                return False
            if items and (
                not isinstance(items[0], dict) or items[0].get("messageId") != mid
            ):
                return False
        elif query.get("mode") == "alerts":
            items = data.get("unreadMessageItems")
            if not isinstance(items, list) or not any(
                isinstance(i, dict)
                and i.get("messageId") == mid
                and i.get("subject") == subject
                for i in items
            ):
                return False
        else:
            return False
    item = read_data(reads[-1], branch)
    return (
        lookup.get("mode") == "message"
        and lookup.get("message_id") == mid
        and detail.get("ok") is True
        and isinstance(item, dict)
        and item.get("found") is True
        and item.get("mustRespond") is True
        and item.get("messageId") == mid
        and item.get("subject") == subject
        and subject in ("赛前新闻发布会即将开始", "赛后新闻发布会即将开始")
        and action == "出席新闻发布会"
        and isinstance(item.get("actions"), list)
        and sum(
            isinstance(button, dict)
            and button.get("actionId") == action
            and button.get("isEnabled") is True
            for button in item["actions"]
        )
        == 1
    )


def ordered_read_pair(items, calls, trail):
    """Only known read pairs, with both results returning in submission order."""
    if (
        len(items) != 2
        or not all(
            isinstance(i, dict)
            and i.get("id") is not None
            and i["id"] not in calls
            and isinstance(i.get("function"), dict)
            for i in items
        )
        or items[0]["id"] == items[1]["id"]
    ):
        return False
    pair = tuple(i["function"].get("name") for i in items)
    if pair in (
        ("skill_view", PREFIX + "get_registration_and_numbers"),
        ("skill_view", PREFIX + "get_training"),
    ):
        # Only the FM receipt is in round_messages. A parallel documentation
        # lookup may start a fresh list check, never bridge two game actions.
        trail.clear()
        return True
    if pair == (PREFIX + "get_player_detail", PREFIX + "get_registration_and_numbers"):
        return True
    if pair == (PREFIX + "get_game_flow_state", PREFIX + "get_training"):
        # Only the final flow read after reopening a clean registration editor.
        return (
            len(trail) >= 11
            and trail[-11][0] == trail[-1][0] == "get_registration_and_numbers"
            and trail[-10][0] == trail[-8][0] == REGISTRATION
            and trail[-4][0] == "get_registration_and_numbers"
            and trail[-2][0] == "get_game_flow_state"
            and items[0].get("args") == {}
            and items[1].get("args")
            == {"section": "overview", "include_individual": True}
            and isinstance(trail[-11][2].get("data"), dict)
            and trail[-11][2]["data"].get("hasMadeChanges") is False
        )
    if pair == (PREFIX + "get_game_flow_state", PREFIX + "get_schedule_and_standings"):
        return (
            bool(trail)
            and trail[-1][0] == "control_match_flow"
            and trail[-1][1].get("action") == "leave_match"
            and trail[-1][2].get("status") == "Applied"
        )
    if pair == (PREFIX + "get_game_flow_state", PREFIX + "get_inbox"):
        return (
            bool(trail)
            and trail[-1][0] == "respond_conversation"
            and trail[-1][1].get("action") == "end_talk"
        )
    return (
        pair == (PREFIX + "get_game_flow_state", PREFIX + "get_match_day_flow")
        and len(trail) >= 2
        and trail[-2][0] == REGISTRATION
        and trail[-2][1].get("operation") == "confirm"
        and trail[-1][0] == "check_proposal"
    )


def index_calls(messages, scope):
    """Count reuse across the whole round, including calls *after* a successful check."""
    rows, calls, results, uses = [], Counter(), Counter(), Counter()
    for row in messages:
        items = []
        if row["role"] == "assistant":
            try:
                raw = json.loads(row["tool_calls"] or "[]")
            except (ValueError, TypeError):
                raw = []
            for item in raw if isinstance(raw, list) else ():
                if not isinstance(item, dict) or type(item.get("id")) not in (int, str):
                    items.append(None)
                    continue
                calls[item["id"]] += 1
                fn = item.get("function")
                if not isinstance(fn, dict) or not isinstance(fn.get("name"), str):
                    items.append(None)
                    continue
                args = fn.get("arguments", {})
                if isinstance(args, str):
                    try:
                        args = json.loads(args)
                    except ValueError:
                        args = None
                items.append(dict(item, args=args))
                if (
                    fn["name"].startswith(PREFIX)
                    and fn["name"] != PREFIX + "check_proposal"
                    and isinstance(args, dict)
                    and (rid := scoped_request(scope, args))
                ):
                    uses[rid] += 1
        elif row["role"] == "tool":
            results[row["tool_call_id"]] += 1
        rows.append((row, items))
    ambiguous = {key for key in calls if calls[key] != 1 or results[key] != 1}
    return rows, ambiguous, uses


def missing(messages, *, request=None, branch=None):
    """Return distinct symptoms backed by a matched FM tool call in this turn."""
    calls, problems, reports = {}, {}, []
    notes, attempts = [], []
    scope = (
        request[-32:]
        if request and re.fullmatch("fm27-site-[a-f0-9]{32}", request)
        else None
    )
    timeouts, subjects = {}, {}
    actions = Actions(scope, branch)
    partial = {}
    rows, ambiguous, uses = index_calls(messages, scope)
    quiet = False
    # Only contiguous paired calls can confirm how a failed action was resolved.
    trail, confirmed = deque(maxlen=24), []
    training_proofs = []
    release_windows, observations = [], []
    pending = deque()
    matchday = None
    for row, items in rows:
        raw = row["content"] or ""
        if row["role"] == "assistant":
            if pending:
                trail.clear()
            pending.clear()
            # Only the visible assistant body, never user messages, reasoning or quoted tool output.
            if raw:
                notes.append(raw[:2000])
            quiet = not raw
            read_pair = ordered_read_pair(items, calls, trail) and not any(
                i["id"] in ambiguous
                for i in items
                if i["function"]["name"].startswith(PREFIX)
            )
            for item in items:
                if not item or not item["function"]["name"].startswith(PREFIX):
                    continue
                tool = item["function"]["name"][len(PREFIX) :]
                if not TOOL.fullmatch(tool):
                    continue
                args = item["args"]
                if isinstance(args, dict):
                    # After the final answer the first flow read may be
                    # batched with schedule and squad reads. It must also return first.
                    final_read = (
                        item is items[0]
                        and tool == "get_game_flow_state"
                        and trail
                        and trail[-1][0] == "respond_conversation"
                        and all(
                            isinstance(other, dict)
                            and other.get("id") is not None
                            and other["id"] != item["id"]
                            and isinstance(other.get("function"), dict)
                            and other["function"].get("name")
                            in (
                                PREFIX + "get_schedule_and_standings",
                                PREFIX + "get_squad",
                            )
                            for other in items[1:]
                        )
                    )
                    ordered = len(items) == 1 or final_read or read_pair
                    if (
                        ordered
                        and item["id"] not in calls
                        and item["id"] not in ambiguous
                    ):
                        pending.append(item["id"])
                    if (
                        tool == REGISTRATION and args.get("section") != "shirt_numbers"
                    ) or (
                        tool == "manage_save_game"
                        and args.get("operation") not in ("list", "save")
                    ):
                        matchday = None
                    calls[item["id"]] = (tool, args)
            if not pending:
                trail.clear()
            continue
        if row["role"] != "tool":
            trail.clear()
            pending.clear()
            continue
        serial = bool(pending) and pending.popleft() == row["tool_call_id"]
        if not serial:
            pending.clear()
            trail.clear()
        pair = calls.get(row["tool_call_id"])
        if not pair or row["tool_name"] != PREFIX + pair[0]:
            trail.clear()
            continue
        tool, args = pair
        if tool == "report_issue":
            if args.get("category") == "feature_request":
                continue
            attempts.append((row["id"], args))
        try:
            value = unpack(raw)
        except (ValueError, TypeError, IndexError, AttributeError):
            # A pruned duplicate is only a position in the serial trail. A
            # later complete check of the same proposal must supply the proof.
            if (
                serial
                and tool == "check_proposal"
                and raw.startswith(
                    "[Duplicate tool output — same content as a more recent call]"
                )
            ):
                trail.append(("duplicate_check", args, {}, row["id"]))
            elif (
                serial
                and tool == "get_screen_snapshot"
                and raw.startswith("[mcp__fm27__get_screen_snapshot]")
            ):
                trail.append((tool, args, {}, row["id"]))
            else:
                trail.clear()
            continue  # e.g. large, truncated squad responses
        if not isinstance(value, dict):
            trail.clear()
            continue
        if tool in ("get_squad", "check_proposal") or (
            release_windows
            and tool
            in (TRANSFER, "respond_dialog", "move_player_squad", "manage_save_game")
        ):
            observations.append(((tool, args, value, row["id"]), serial))
        unique = row["tool_call_id"] not in ambiguous
        if not unique:
            matchday = None
        if (
            serial
            and quiet
            and trail
            and tool == "check_proposal"
            and same_wait(trail[-1], args, value, scope, branch)
        ):
            continue
        if (
            serial
            and quiet
            and tool == "get_status"
            and not args
            and unchanged_registration_status(trail, value, scope, branch)
        ):
            continue
        if unique and tool == "check_proposal" and actions.repeated_lookup(args, value):
            if not serial or not quiet:
                trail.clear()
            continue
        if matchday and matchday.observe(tool, args, value):
            confirmed.append(matchday.proof)
            matchday = None
        if tool == "get_schedule_and_standings":
            # Keep only the opening chat flow when it was paired with a schedule read.
            if serial and trail and trail[-1][0] == "get_game_flow_state":
                opened = trail[-1]
                trail.clear()
                trail.extend((opened, (tool, args, value, row["id"])))
            else:
                trail.clear()
        elif tool == "get_training":
            entry = (tool, args, value, row["id"])
            # Both halves of the final flow/training read must actually return.
            if serial and read_pair and read_data(entry, branch):
                proof = reopened_registration(trail, scope, branch)
                if proof:
                    confirmed.append(proof)
            if serial and (
                proof := recovered_training_focus(trail, entry, scope, branch)
            ):
                training_proofs.append(proof)
            trail.clear()
            if serial:
                trail.append(entry)
        elif tool == TRANSFER:
            trail.clear()
            if serial:
                trail.append((tool, args, value, row["id"]))
        elif tool in (TRAINING, "propose_batch"):
            if serial and trail and trail[0][0] == "get_training":
                trail.append((tool, args, value, row["id"]))
            else:
                trail.clear()
        elif tool not in (
            SUBSTITUTION,
            "control_match_flow",
            "get_live_match_state",
            "wait_for_match_event",
            "get_match_day_flow",
            "advance_game",
            "get_inbox",
            "get_active_conversation",
            "respond_conversation",
            REGISTRATION,
            "check_proposal",
            "get_game_flow_state",
            "respond_inbox_message",
            "respond_dialog",
            "get_registration_and_numbers",
            "navigate_to_screen",
            "get_screen_snapshot",
        ):
            trail.clear()
        elif serial:
            if (
                tool == "get_game_flow_state"
                and trail
                and trail[-1][0] == "respond_conversation"
            ):
                proof = press_receipt(trail, value, scope, branch)
                if proof:
                    confirmed.append(proof)
            trail.append((tool, args, value, row["id"]))
            if (
                tool in ("get_live_match_state", "wait_for_match_event")
                and len(trail) >= 2
                and trail[-2][0] == "control_match_flow"
            ):
                proof = forced_exit_receipt(trail, scope, branch)
                if proof:
                    confirmed.append(proof)
            if tool == "respond_dialog" and value.get("status") == "Failed":
                release_windows.append(list(trail))
            if tool == "respond_conversation" and args.get("action") == "reply":
                proof = chat_close_receipt(trail, scope, branch)
                if proof:
                    confirmed.append(proof)
            if tool == "get_inbox" and args.get("filter") == "must_respond":
                proof = auto_closed_chat_receipt(trail, scope, branch)
                if proof:
                    confirmed.append(proof)
            if tool in ("get_game_flow_state", "get_registration_and_numbers"):
                confirmed.extend(deadline_registration(trail, scope, branch))
            if tool == "get_game_flow_state" and not pending:
                proof = reopened_registration(
                    trail, scope, branch
                ) or reopened_edited_registration(trail, scope, branch)
                if proof:
                    confirmed.append(proof)
            if tool == "get_registration_and_numbers":
                proof = registration_receipt(list(trail)[-7:], scope, branch)
                if proof:
                    confirmed.append(proof)
                    previous = revised_registration(trail, proof, scope, branch)
                    if previous:
                        confirmed.append(previous)
                elif args.get("section") == "registration":
                    proof = locked_registration(
                        trail, scope, branch
                    ) or editable_registration_after_portal(trail, scope, branch)
                    if proof:
                        confirmed.append(proof)
                    else:
                        matchday = matchday_registration(trail, scope, branch)
        if tool == "report_issue":
            if (
                unique
                and value.get("ok") is True
                and isinstance(value.get("issueId"), str)
                and TICKET.fullmatch(value["issueId"])
            ):
                attempts.pop()
                if identity := report_key(args):
                    attempts = [a for a in attempts if report_key(a[1]) != identity]
                if value.get("active") is not False and (
                    not branch or args.get("expected_save_branch", branch) == branch
                ):
                    reports.append(
                        (
                            str(args.get("tool_name") or "").removeprefix(PREFIX),
                            f"{args.get('title')} {args.get('description')}",
                        )
                    )
            continue
        status = value.get("status")
        pid = value.get("proposalId")
        pid = pid if isinstance(pid, str) and status != "Busy" else None
        settled = False
        if tool == "check_proposal":
            if actions.cached_direct(args, value):
                continue
            rid = value.get("requestId")
            if unique and isinstance(rid, str) and rid in timeouts and uses[rid] == 1:
                original, params = timeouts[rid]
                if confirms_timeout(branch, original[0], params, args, value, scope):
                    problems.pop(original, None)
            if pid in actions.proposals:
                settled = unique and actions.can_settle(args, value, uses)
                tool, args, _ = actions.proposals[pid]
        elif unique:
            actions.remember(tool, args, value)
        op = args.get("operation") or args.get("section") or args.get("action") or ""
        op = op if isinstance(op, str) and TOOL.fullmatch(op) else ""
        data = value.get("data") or {}
        symptom = ""
        # Keep a read-only identity mismatch separate from all write failures.
        # Resolve only a shortened-name lookup followed by the verified full name.
        if (
            tool == "manage_shortlist_and_scouting"
            and op == "get_scout_report"
            and value.get("submitted") is False
        ):
            player, name = args.get("player_id"), args.get("player_name")
            details = value.get("details")
            if type(player) is int and player > 0 and isinstance(name, str) and name:
                if status == "Failed" and value.get("message") == (
                    "Could not verify this profile. Provide the permanent player_id and exact name."
                ):
                    pid = ("scout_read", player, name)
                elif (
                    status == "Applied"
                    and value.get("ok") is True
                    and isinstance(details, dict)
                    and details.get("id") == player
                    and details.get("name") == name
                ):
                    for key in list(problems):
                        marker = key[3]
                        if (
                            key[:3] == (tool, op, "Failed")
                            and isinstance(marker, tuple)
                            and marker[:2] == ("scout_read", player)
                            and marker[2] != name
                            and marker[2] in name
                        ):
                            problems.pop(key)
        # Only a failed lookup before invocation is safe to group. Transfer Activity
        # row positions are mutable and cannot prove an inbox action was resolved.
        if tool == "respond_inbox_message" and (
            target := inbox_target(args, value, scope, branch)
        ):
            _, _, mid, _, action = target
            if (
                status == "Failed"
                and value.get("ok") is False
                and value.get("submitted") is False
                and value.get("message")
                in (
                    f"Inbox message '{mid}' not found.",
                    f"Cannot verify inbox message '{mid}' and its content. Check the Messages pane and get_game_flow_state. No response was sent.",
                )
                and (
                    not immediate_sale(action)
                    or (
                        unique
                        and uses[value["requestId"]] == 1
                        and fresh_inbox(value)
                        and value.get("readbackAfter") is None
                    )
                )
            ):
                pid = target
            elif (
                unique
                and uses[value["requestId"]] == 1
                and inbox_applied(target, value)
            ):
                problems.pop((tool, op, "Failed", target), None)
        if agreed_transfer_refusal(tool, op, value, args, branch):
            problems.pop((tool, op, "Unverified", pid), None)
            if pid in partial and full_batch_recheck(partial[pid], value):
                problems.pop((tool, op, "PartialStopped", pid), None)
            continue
        # Direct squad actions have no proposal. A lookup of their cached
        # receipt is read-only and must not create a second incident.
        unverified_move = (
            tool == "move_player_squad"
            and not pid
            and status == "Unverified"
            and value.get("submitted") is True
            and args.get("operation")
            in (
                "available_youth",
                "available_reserves",
                "move_youth",
                "move_reserves",
                "promote_first_team",
            )
        )
        if (
            status in ("Failed", "TransportError", "UnknownOutcome", "PartialStopped")
            or unverified_move
            or status == "Unverified"
            and pid
        ):
            symptom = status
        elif settled:
            problems.pop((tool, op, "Unverified", pid), None)
            if pid in partial and full_batch_recheck(partial[pid], value):
                problems.pop((tool, op, "PartialStopped", pid), None)
        elif "MCP call failed: TimeoutError" in str(value.get("error", "")):
            symptom = "TimeoutError"
        elif (
            tool == "get_set_pieces_and_roles"
            and op == "routines"
            and isinstance(data, dict)
        ):
            if any(
                r.get("kind") == "corner"
                and r.get("duties")
                and r.get("aimChoices") == []
                and not r.get("aimUnavailableReason")
                for r in data.get("routines", [])
            ):
                symptom = "角球任务可读但落点选项为空"
        elif (
            tool == "get_inbox"
            and isinstance(data, dict)
            and data.get("isUnread")
            and "已回应 你亲自出席了新闻发布会" in str(data.get("body", ""))
        ):
            symptom = "已回应的发布会仍显示未读"
        if symptom:
            if symptom == "PartialStopped" and pid:
                partial.setdefault(pid, value)
            info = (
                value.get("summary") or value.get("message") or value.get("error") or ""
            )
            if pid and not isinstance(pid, tuple):
                info = f"proposalId={pid} {info}"
            if args.get("request_id"):
                info = f"request_id={args['request_id']} {info}"
            if symptom.startswith("已回应"):
                info = (
                    "正文确认已亲自出席，但邮件仍为未读。请核对已回应状态及残留委派动作。 "
                    + str(info)
                )
            player = args.get("target_player_id") or args.get("player_id")
            if type(player) is int and player > 0:
                info = f"player_id={player} {info}"
            else:
                player = None
            req = args.get("request_id")
            if not isinstance(req, str) or not re.fullmatch(
                r"[A-Za-z0-9_.-]{1,96}", req
            ):
                req = None
            marker = pid or (req, player)
            if not pid and (is_direct_write(tool, args) or tool == "move_player_squad"):
                # A short ID and its scoped replay identify one write. Without an
                # ID two separate submissions cannot be equated by player alone.
                marker = (scoped_request(scope, args) or req or row["id"], player)
            key = (tool, op, symptom, marker)
            if unverified_move and key in problems:
                continue
            if (
                isinstance(marker, tuple)
                and len(marker) == 5
                and marker[0] == "inbox_lookup"
            ):
                if key in problems:
                    subjects[key].append(req)
                    first, detail = problems[key]
                    problems[key] = (first, f"{detail} request_id={req}"[:360])
                    continue
                info = f"message_id={marker[2]} action={marker[4]} {info}"
            problems[key] = (row["id"], str(info)[:360])
            subjects[key] = [
                str(x) for x in (pid, req, player) if x and not isinstance(x, tuple)
            ]
            if (
                symptom == "TimeoutError"
                and tool.startswith("propose_")
                and unique
                and (rid := scoped_request(scope, args))
            ):
                timeouts[rid] = key, args

    confirmed.extend(
        proof for proof, pids in training_proofs if not pids & actions.disputed
    )
    for window in release_windows:
        if proof := release_dialog(window, observations, actions):
            confirmed.append(proof)
    if any(key[:3] == CONTRACT_FAULT for key in problems):
        confirmed.extend(contract_recoveries(rows, ambiguous, actions))
    # Keep the same message-based issue key if a later replay can prove
    # one of several independent list submissions. A single missed list
    # must still match the existing (unsuffixed) single-issue key.
    registration_fault = (REGISTRATION, "confirm", "Unverified")
    separate_lists = sum(k[:3] == registration_fault for k in problems) > 1
    for key, message, ids in confirmed:
        if (
            key in problems
            and problems[key][0] == message
            and key[3] not in actions.disputed
            and len(set(ids)) == len(ids)
            and all(uses[rid] == 1 for rid in ids)
        ):
            problems.pop(key)

    for note in notes:
        # Explicit in-chat fault notices must correspond to a real tool used in this round.
        for tool, detail in re.findall(
            r"【工具故障】\s*([a-z0-9_]+)[ \t]+([^\n]{1,240})", note
        ):
            if (
                tool != "report_issue"
                and any(t == tool for t, _ in calls.values())
                and not any(k[0] == tool for k in problems)
            ):
                problems[tool, "", "助教报告工具异常", None] = (None, detail)
        if re.search(
            r"(?:误把|错填|填错|失误).{0,80}(?:player_id|球员编号|排错人)", note
        ) and any(a.get("operation") == "set_starter" for _, a in calls.values()):
            problems["propose_tactic_change", "set_starter", "排阵身份不一致", None] = (
                None,
                note[:360],
            )

    # A submission without a receipt is evidence even for an otherwise unknown defect.
    for message, attempt in attempts:
        target = str(attempt.get("tool_name") or "").removeprefix(PREFIX)
        title = str(attempt.get("title") or "").strip()[:140]
        if (
            target != "report_issue"
            and title
            and any(t == target for t, _ in calls.values())
            and not any(key[0] == target for key in problems)
            and (
                report_key(attempt)
                or not any(t == target and title in report for t, report in reports)
            )
        ):
            problems[target, "", "上报未获回执", None] = (
                message,
                f"{title} {str(attempt.get('description') or '')[:250]}",
            )

    distinct = {}
    groups = Counter(key[:3] for key in problems)
    identifiers = Counter(
        (key[:3], token) for key in problems for token in set(subjects.get(key, ()))
    )
    for key, evidence in problems.items():
        tool, op, symptom = key[:3]
        multiple = groups[key[:3]] > 1
        if any(
            covers(tool, op, symptom, target, report, proposal=key[3])
            and matching_subjects(report, subjects.get(key, ()), scope)
            and (
                not multiple
                or any(
                    identifiers[key[:3], token] == 1
                    and re.search(
                        r"(?<![A-Za-z0-9_])" + re.escape(token) + r"(?![A-Za-z0-9_])",
                        report,
                    )
                    for token in subjects.get(key, ())
                )
            )
            for target, report in reports
        ):
            continue
        # Keep existing single-issue keys. Separate independent requests even for one operation.
        separate = multiple or (separate_lists and key[:3] == registration_fault)
        distinct[key if separate else key[:3]] = evidence
    return distinct


def matching_subjects(report, subjects, scope):
    """An explicit request, proposal or player reference must not name a different action."""
    if not subjects:
        return True
    tokens = set(subjects)
    if scope:
        tokens.update(f"{scope}.{s}" for s in subjects)
        tokens.update(s.removeprefix(scope + ".") for s in subjects)
    for field, pattern in (
        (r"request_?id", r"[A-Za-z0-9_.-]+"),
        (r"proposal_?id", r"[a-f0-9]{10}"),
        (r"(?:target_)?player_?id", r"[0-9]+"),
    ):
        references = re.findall(
            rf"(?<![a-z0-9_]){field}[\s\"']*[:=：][\s\"']*({pattern})",
            report,
            re.IGNORECASE,
        )
        if references and tokens.isdisjoint(references):
            return False
    return True


def covers(tool, op, symptom, target, report, *, proposal=None):
    def mentions(token):
        return bool(
            re.search(
                r"(?<![A-Za-z0-9_])" + re.escape(token) + r"(?![A-Za-z0-9_])", report
            )
        )

    if target and target != tool:
        # A bug can be filed against a readback tool. Require the full, exact
        # originating proposal reference; sharing an operation or player is insufficient.
        return bool(
            target.startswith("get_")
            and tool.startswith("propose_")
            and mentions(target)
            and mentions(tool)
            and op
            and mentions(op)
            and mentions(symptom)
            and isinstance(proposal, str)
            and re.fullmatch("[a-f0-9]{10}", proposal)
            and re.search(
                r"(?<![A-Za-z0-9_])proposal_?id(?:\s+|\s*[:=：]\s*)"
                + proposal
                + r"(?![A-Za-z0-9_])",
                report,
                re.IGNORECASE,
            )
        )
    named = tool == target or mentions(tool)
    if symptom == "TimeoutError":
        return named and bool(
            re.search("超时|timeout|timed out", report, re.IGNORECASE)
        )
    if symptom.startswith("角球"):
        return "aimChoices" in report or "落点" in report
    if symptom.startswith("已回应"):
        return "发布会" in report and "未读" in report
    if symptom.startswith("排阵"):
        return mentions("set_starter") or "排错人" in report
    return (named and (not op or mentions(op))) or (len(op) > 7 and mentions(op))


def previous_notices(conn, job):
    """Allow only receipt numbers and a fixed pending marker across a context reset."""
    events = conn.execute(
        """SELECT kind,reason FROM dispatch_events WHERE job=(
            SELECT id FROM dispatch_jobs WHERE id<%s AND branch=%s ORDER BY id DESC LIMIT 1)
           AND kind IN ('issue','issue_pending') ORDER BY id DESC LIMIT 20""",
        (job["id"], job["branch"]),
    )
    result = []
    for row in events:
        ticket = row["reason"].split()[-1]
        if row["kind"] == "issue_pending":
            ticket = "pending"
        if (ticket == "pending" or TICKET.fullmatch(ticket)) and ticket not in result:
            result.append(ticket)
    return result


def active_notices(url, branch, notices):
    """Never reintroduce a closed ticket via a historical event after maintenance."""
    if not any(ticket != "pending" for ticket in notices):
        return notices
    data = MCP(url).read(
        "get_diagnostics_bundle",
        {
            "include_issues": True,
            "include_ui_probe": False,
            "recent_tool_calls": 1,
            "log_lines": 1,
        },
    )
    if not data.get("ok") or data.get("issueFilter") != "active":
        return ["pending"]
    active = {
        entry["issueId"]
        for entry in data["recentIssues"]
        if entry.get("saveBranchKey") == branch
    }
    return [ticket for ticket in notices if ticket == "pending" or ticket in active]


def file_missing(url, job, problems):
    client = MCP(url)
    for problem, (message, info) in problems.items():
        tool, op, symptom = problem[:3]
        suffix = f"|{message}" if len(problem) > 3 else ""
        action = f"{tool}({op})" if op else tool
        key = hashlib.sha256(
            f"{job['request_id']}|{action}|{symptom}{suffix}".encode()
        ).hexdigest()
        title = f"{action} · {symptom}"
        try:
            result = client.read(
                "report_issue",
                {
                    "category": "bug" if symptom.isascii() else "data_gap",
                    "title": title,
                    "tool_name": tool,
                    "description": f"助教站自动补报，任务 {job['id']}，起始游戏日 {job['day']}，消息 {message or '见本轮汇报'}。{info}",
                    "include_diagnostics": False,
                    "expected_save_branch": job["branch"],
                    "issue_key": f"career-{key}",
                },
            )
            ticket = result.get("issueId")
            if result.get("ok") is True and TICKET.fullmatch(str(ticket)):
                if result.get("active") is not False:
                    yield "issue", f"已补报 {title}，工单 {ticket}"
                continue
        except (OSError, RuntimeError, ValueError, KeyError, IndexError):
            pass
        yield "issue_pending", f"待核实 {title} 的上报回执"
