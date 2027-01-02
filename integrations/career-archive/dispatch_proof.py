"""Read only the bound round's FM27 tool receipts. Never use the final reply as a trigger."""

import datetime as dt
import hashlib
import json
import re
import sqlite3
import unicodedata
from contextlib import closing
from itertools import pairwise
from pathlib import Path

from collector import MCP
from dispatch_receipts import (
    confirmed_steps,
    direct_matches,
    is_direct_write,
    lookup_key_matches,
    scoped_request,
    steps_match,
)
from dispatch_staff import staff_exit, staff_rejection

PROFILE = Path("/profile")
PROJECT = Path("/career")


class Blocked(Exception):
    """Needs a human decision. No automatic replay of an ambiguous result."""


class Waiting(Exception):
    """Temporary precondition. No submission has been made."""


def require(ok, message):
    if not ok:
        raise Blocked(message)


def state():
    file = PROJECT / "STATE.json"
    require(
        file.is_file()
        and not file.is_symlink()
        and file.stat().st_size <= 4 * 1024 * 1024,
        "项目状态文件缺失或异常。",
    )
    data = json.loads(file.read_text())
    require(isinstance(data, dict), "项目状态格式异常。")
    require(
        not any(data.get(k) for k in ("blocker", "blockers", "blocking_issue")),
        "项目中有未解决事项，请在原会话处理。",
    )
    return data


def match_key(data):
    match = data.get("last_match") or {}
    return "|".join(str(match.get(k) or "") for k in ("date", "opponent", "score"))


def ledger():
    db = sqlite3.connect(
        (PROFILE / "state.db").as_uri() + "?mode=ro", uri=True, timeout=3
    )
    db.row_factory = sqlite3.Row
    db.execute("PRAGMA query_only=1")
    db.execute("BEGIN")  # admissions and message boundaries from one read snapshot
    return closing(db)


def latest(db, chat):
    row = db.execute(
        "SELECT seq,status,outcome,admission_id,request_id,generation FROM session_admissions "
        "WHERE target_session_id=? ORDER BY seq DESC LIMIT 1",
        (chat,),
    ).fetchone()
    require(row is not None, "找不到原生涯会话。")
    return row


def idle(db, chat, source):
    """Return the latest safe RPC cursor and the boundaries of any intervening chats.

    A queue source is a saved game turn, not the latest line in a conversation.
    Chatting, progress questions and non-mutating FM reads do not invalidate it.
    """
    if db.execute(
        "SELECT 1 FROM session_admissions WHERE status='unknown' LIMIT 1"
    ).fetchone():
        raise Blocked("原会话有结果未知的任务，需先核实操作结果。")
    if db.execute(
        "SELECT 1 FROM session_admissions WHERE status!='terminal' LIMIT 1"
    ).fetchone():
        raise Waiting("原会话正在处理消息或操作，空闲后自动续接。")
    rows = db.execute(
        "SELECT seq,admission_id,request_id,outcome FROM session_admissions "
        "WHERE target_session_id=? AND seq>=? ORDER BY seq",
        (chat, source),
    ).fetchall()
    require(
        rows and rows[0]["seq"] == source and rows[0]["outcome"] == "completed",
        "原存档回合缺少完成回执，未发放新任务。",
    )
    boundaries = {}
    for extra in rows[1:]:
        require(
            extra["outcome"] == "completed"
            and not (extra["request_id"] or "").startswith("fm27-site-"),
            "出现未完成的操作或其他分发回合，需核实存档。",
        )
        message = user_message(db, extra)
        boundaries.setdefault(message["session_id"], message["id"])
    for session, first in boundaries.items():
        for turn in db.execute(
            "SELECT tool_calls FROM messages WHERE session_id=? AND id>? AND active=1 "
            "AND role='assistant' AND tool_calls LIKE '%mcp__fm27__%'",
            (session, first),
        ):
            for call in json.loads(turn["tool_calls"]):
                fn = call["function"]
                if not fn["name"].startswith("mcp__fm27__"):
                    continue
                name = fn["name"].removeprefix("mcp__fm27__")
                args = fn.get("arguments", {})
                args = json.loads(args) if isinstance(args, str) else args
                require(
                    not is_direct_write(name, args),
                    "聊天期间另有游戏操作，需先核实结果和存档。",
                )
                if name.startswith(
                    ("get_", "list_", "search_", "wait_for_")
                ) or name in (
                    "navigate_to_screen",
                    "scroll_screen_table",
                    "report_issue",
                    "set_autonomy_policy",
                ):
                    continue
                if name == "manage_save_game" and args.get("operation") == "list":
                    continue
                raise Blocked("聊天期间另有游戏操作，需先核实结果和存档。")
    return rows[-1]["seq"], boundaries


def stamp(item):
    require(
        item.get("lastModifiedUtc")
        and isinstance(item.get("sizeBytes"), int)
        and item["sizeBytes"] > 0,
        "未取得正式存档的写入时间和大小。",
    )
    return f"{item['lastModifiedUtc']}/{item['sizeBytes']}"


def current_file(data, filename):
    files = [s for s in data.get("saves", []) if s.get("isCurrent")]
    require(
        data.get("isSaveLoaded")
        and data.get("currentSaveName") == filename
        and len(files) == 1
        and files[0].get("fileName") == filename,
        "游戏当前文件与正式存档不一致，已拦截切档。",
    )
    return stamp(files[0])


def matches_file(source, filename, receipt):
    """Compare all seven digits of the .NET UTC timestamp, including the last tick."""
    if not isinstance(source, dict) or source.get("file") != filename:
        return False
    stamp = re.fullmatch(r"[0-9]+/([0-9]+)/([0-9]+)", str(source.get("stamp")))
    if not stamp:
        return False
    ticks, size = stamp.groups()
    match = re.fullmatch(
        r"(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d{1,7}))?(?:Z|\+00:00)/([1-9]\d*)",
        receipt,
    )
    if not match or match[3] != size:
        return False
    seconds = dt.datetime.fromisoformat(match[1]) - dt.datetime.min
    fraction = (match[2] or "").ljust(7, "0")
    return int(ticks) == (seconds.days * 86400 + seconds.seconds) * 10_000_000 + int(
        fraction
    )


def brief_file(name):
    path = PROJECT / name
    if path.is_symlink() or not path.is_file() or path.stat().st_size > 8_000_000:
        raise Waiting("等待 Hermes 发布本次存档的执教简报。")
    return path.read_bytes()


def require_depth(conn, job, filename):
    """Only gate a new admission. Never delay reconciliation of an existing request."""
    if job["club"] == "Unemployed":
        return  # There is no managed roster to project.
    row = conn.execute(
        "SELECT value::json AS source FROM meta WHERE name='save_file'"
    ).fetchone()
    if not row or not matches_file(row["source"], filename, job["save_stamp"]):
        raise Waiting("等待本次正式存档的深度数据。读取完成后自动续接。")
    try:
        obj = json.loads(brief_file("COACHING.json"))
        a = obj["snapshot"]
        depth = a.get("depth")
        day = job["day"].isoformat()
        if (
            obj.get("generatedBy") == "fm27-career-archive"
            and (a["branch"], a["club"], a["day"]) == (job["branch"], job["club"], day)
            and depth
            and depth.get("savedDay") == day
            and depth.get("source") == row["source"]
            and not depth.get("truncated", True)
            and any(p.get("first") and p.get("ratings") for p in depth["players"])
            and a.get("depthBrief")
            and a.get("briefSha256")
            == hashlib.sha256(brief_file("COACHING.md")).hexdigest()
        ):
            return
    except (OSError, ValueError, KeyError, TypeError, AttributeError):
        pass  # A missing or partially published brief can be rebuilt without game writes.
    raise Waiting("存档已读取，等待 Hermes 同步本次阵容和深度简报。")


def observe(url, prefix, filename):
    m = MCP(url)
    start = m.read("get_status")
    if not start.get("isLoaded"):
        raise Waiting("等待游戏载入正式存档。")
    detail = m.read("manage_save_game", {"operation": "list"})["data"]
    flow = m.read("get_game_flow_state")["data"]
    if flow.get("isProcessing") or flow.get("isSaving"):
        raise Waiting("正在处理游戏或存档，等待安全停点。")
    require(
        flow.get("isLoaded")
        and not flow.get("isDuringMatch")
        and not flow.get("activeDialog")
        and not flow.get("activeConversationType")
        and flow.get("stage") != "InMatch",
        "游戏处于比赛或对话中，请在原会话核实后再继续。",
    )
    branch, day, club = (flow[k] for k in ("saveBranchKey", "currentDate", "clubName"))
    require(
        re.fullmatch(re.escape(prefix) + "[0-9a-f]{12}", branch)
        and club
        and all(
            start.get(k) == flow.get(k)
            for k in ("saveBranchKey", "currentDate", "clubName")
        ),
        "实机分支、日期或球队在核对时发生变化。",
    )
    snap = state()
    require(
        snap.get("save_branch_key") == branch
        and snap.get("game_date") == day
        and (snap.get("save_file") or filename) == filename,
        "项目快照与当前存档或日期不一致。",
    )
    return {
        "branch": branch,
        "day": dt.date.fromisoformat(day),
        "club": club,
        "save_stamp": current_file(detail, filename),
        "last_match": match_key(snap),
        "blocking_issue": start.get("blockingIssueId"),
        "active_proposal": start.get("activeProposalId"),
        "gameplay_paused": start.get("gameplayPaused"),
    }, snap


def original_observation(db, session, message, tool, raw):
    """Read the archived copy of a deduplicated read, never a different call or a file."""
    if tool not in (
        "mcp__fm27__get_status",
        "mcp__fm27__get_game_flow_state",
        "mcp__fm27__get_squad",
        "mcp__fm27__check_proposal",
    ) or not (isinstance(raw, str) and raw.startswith("[Duplicate tool output")):
        return raw
    marker = re.fullmatch(
        r"\[Duplicate tool output — same content as a more recent call\] — full result: "
        r"~/profiles/fm27/cache/pruned/([0-9a-f]{32})_[0-9]{8}T[0-9]{6}Z_"
        + re.escape(tool)
        + r"_[0-9a-f]{8}_([0-9a-f]{16})\.txt",
        raw,
    )
    if not marker or marker[1] != session:
        return raw
    try:
        candidates = db.execute(
            """SELECT b.content FROM messages a JOIN messages b
                 ON b.session_id=a.session_id AND b.tool_name=a.tool_name
                AND b.tool_call_id=a.tool_call_id AND b.tool_call_uid=a.tool_call_uid
                AND b.message_uid=a.message_uid AND b.role=a.role
               WHERE a.id=? AND a.session_id=? AND a.role='tool' AND a.tool_name=?
                 AND a.content=? AND a.active=1 AND a.compacted=0
                 AND a.tool_call_id<>'' AND a.message_uid<>'' AND a.tool_call_uid<>''
                 AND b.active=0 AND b.compacted=1 LIMIT 2""",
            (message, session, tool, raw),
        ).fetchall()
    except sqlite3.OperationalError:
        # Older Hermes databases do not carry durable message and call IDs.
        return raw
    if len(candidates) == 1:
        content = candidates[0][0]
        if (
            isinstance(content, str)
            and hashlib.sha256(content.encode()).hexdigest()[:16] == marker[2]
        ):
            return content
    return raw


def unpack(raw):
    value = json.JSONDecoder().raw_decode(raw[raw.index("{") :])[0]
    value = value.get("result", value)
    return json.loads(value) if isinstance(value, str) else value


def user_message(db, row):
    message = db.execute(
        "SELECT id,session_id FROM messages WHERE role='user' AND active=1 "
        "AND platform_message_id IN (?,?) ORDER BY id DESC LIMIT 1",
        (row["admission_id"], row["request_id"]),
    ).fetchone()
    require(message, "未找到本轮的会话回执，未重复提交。")
    return message


RENEWAL_MENU = "FM27 did not expose an enabled renewal action in the requested player's verified menu for "
TRANSFER_LOCK = (
    "FM27 shows an agreed future transfer for this player. "
    "Check the transfer page for the destination and move date."
)


def transfer_lock(value):
    """The native menu rejected the only step before any submission."""
    if not (
        value.get("status") == "Failed"
        and value.get("totalSteps") == 1
        and value.get("completedSteps") == 0
        and value.get("firstFailedStep") == 1
    ):
        return False
    steps = value.get("steps")
    if not isinstance(steps, list) or len(steps) != 1 or not isinstance(steps[0], dict):
        return False
    step = steps[0]
    reason = step.get("message")
    return (
        step.get("submittedToGame") is False
        and step.get("status") == "Failed"
        and isinstance(reason, str)
        and reason.startswith(RENEWAL_MENU)
        and reason.endswith(TRANSFER_LOCK)
    )


def no_submission_flags(item):
    return (
        item.get("submitted", False) is False
        and item.get("submittedToGame", False) is False
    )


def refused_renewal(args, reply, branch, day):
    """Only the original renewal's verified menu can settle its pending request."""
    player, label, title = (args.get(k) for k in ("player_id", "player_name", "title"))
    timing = reply.get("timing")
    return (
        args.get("operation") == "start_renewal"
        and type(player) is int
        and player > 0
        and all(isinstance(v, str) and v.strip() for v in (label, title))
        and reply.get("saveBranchKey") == branch
        and reply.get("ok") is False
        and isinstance(timing, dict)
        and timing.get("name") == "propose_contract_offer"
        and timing.get("proposalId") == reply["proposalId"]
        and timing.get("submitMs") == 0
        and transfer_lock(reply)
        and no_submission_flags(reply)
        and no_submission_flags(reply["steps"][0])
        and reply["steps"][0].get("title") == title
        and reply["steps"][0]["message"]
        == f"{RENEWAL_MENU}'{label}' on {day} (CanContinue). {TRANSFER_LOCK}"
    )


def verified_mail_advance(held, retry, final):
    """A numbered until_date stopped on read-only mail, then reached the same date."""
    args, first, reads = held
    branch = first.get("requestSaveBranchKey")
    before, after = first.get("flowState"), final.get("flowState")
    club, day = continuation_flow(before, branch)
    other, target = continuation_flow(after, branch)
    if not (
        branch
        and club == other
        and day < target
        and before.get("continueState") == "Messages"
        and type(before.get("unreadInboxCount")) is int
        and 1 <= len(reads) == before["unreadInboxCount"] <= 6
        and first.get("ok") is False
        and first.get("status") == "Rejected"
        and first.get("targetReached") is False
        and first.get("nextAction") == "get_inbox"
        and first.get("stopReason")
        == f"Continue was triggered at {day} (Messages), but state did not advance."
        and final.get("ok") is True
        and final.get("status") == "Applied"
        and final.get("targetReached") is True
        and final.get("daysElapsed") == (target - day).days
        and final.get("readbackBefore") == f"{day} (CanContinue)"
        and final.get("stopReason") == final.get("message") == "Reached target date."
    ):
        return False
    for query, receipt, flow in ((args, first, before), (retry, final, after)):
        if not (
            query.get("mode") == "until_date"
            and query.get("target_date") == target.isoformat()
            and query.keys() == {"request_id", "mode", "target_date", "max_days"}
            and type(query.get("max_days")) is int
            and type(receipt.get("daysElapsed")) is int
            and 0 < receipt["daysElapsed"] <= query["max_days"] <= 60
            and (receipt is final or receipt["daysElapsed"] < query["max_days"])
            and receipt.get("requestTool") == "advance_game"
            and receipt.get("requestSaveBranchKey") == branch
            and receipt.get("submitted") is True
            and receipt.get("receiptSource") == "execution"
            and receipt.get("canRecheck") is False
            and receipt.get("readbackUnsupported") is False
            and not any(
                receipt.get(k)
                for k in (
                    "journalReplay",
                    "flowStateNeedsRefresh",
                    "transient",
                    "proposalId",
                    "steps",
                    "result",
                    "error",
                )
            )
            and flow.get("stage") == "Daily"
            and flow.get("continueState") in ("Messages", "CanContinue")
            and flow.get("canContinue") is True
            and flow.get("blockers") == []
            and type(flow.get("mustRespondCount")) is int
            and flow["mustRespondCount"] == 0
            and not flow.get("activeDialog")
            and not flow.get("activeConversationType")
            and receipt.get("readbackAfter")
            == f"{flow['currentDate']} (Daily / {flow['continueState']})"
        ):
            return False

    titles = {}
    for query, reply in reads:
        item = reply.get("data")
        mid = query.get("message_id")
        if not (
            isinstance(mid, str)
            and re.fullmatch("[1-9][0-9]*", mid)
            and mid not in titles
            and query == {"mode": "message", "message_id": mid}
            and reply.get("ok") is True
            and isinstance(item, dict)
            and all(
                layer.get("saveBranchKey", branch) == branch
                and layer.get("requestSaveBranchKey", branch) == branch
                and no_submission_flags(layer)
                and not layer.get("transient")
                and not layer.get("journalReplay")
                and not layer.get("receiptSource")
                for layer in (reply, item)
            )
            and item.get("found") is True
            and item.get("messageId") == mid
            and isinstance(item.get("subject"), str)
            and item["subject"].strip()
            and item.get("isUnread") is False
            and item.get("mustRespond") is False
            and item.get("actions") == []
        ):
            return False
        titles[mid] = item["subject"]
    # Reconstruct the native list exactly, including all IDs. An action or a
    # truncated list cannot be settled by passive reads.
    listed = "; ".join(f"'{title}' (id {mid})" for mid, title in titles.items())
    return first.get("message") == (
        f"Continue did not advance at {day} (Messages). FM27 holds Continue until these unread messages are read and handled: {listed}. "
        'Read each with get_inbox(mode="message"), answer with respond_inbox_message where a response is offered, then call advance_game again.'
    )


def continued_calls(messages, seen):
    """Keep both sides of each FM call in one admission, even across the interruption."""
    calls = {}
    held = None
    error = "中断前后有缺失、重复或无法配对的游戏回执。"
    for m in messages:
        if m["role"] == "assistant":
            items = json.loads(m["tool_calls"] or "[]")
            serial = len(items) == 1 and not calls
            if held:
                require(
                    not calls
                    and all(
                        item["function"]["name"]
                        in ("mcp__fm27__get_inbox", "mcp__fm27__advance_game")
                        for item in items
                    ),
                    error,
                )
            for item in items:
                fn = item["function"]
                if not fn["name"].startswith("mcp__fm27__"):
                    continue
                key = item["id"]
                require(key and key not in seen, error)
                seen.add(key)
                args = fn["arguments"]
                calls[key] = (
                    fn["name"],
                    json.loads(args) if isinstance(args, str) else args,
                    serial,
                )
            continue
        call = calls.pop(m["tool_call_id"], None)
        require(call and call[0] == m["tool_name"], error)
        name = call[0].removeprefix("mcp__fm27__")
        if held:
            previous, stopped, reads = held
            result = unpack(m["content"])
            require(isinstance(result, dict), error)
            if name == "get_inbox":
                reads.append((call[1], result))
                continue
            require(
                name == "advance_game"
                and call[2]
                and verified_mail_advance(held, call[1], result),
                "未核实同一日期目标的邮件阻塞、逐封读回及后续推进。",
            )
            # Preserve both original statuses and IDs for the normal ownership checks.
            yield "advance_game", previous, stopped
            yield name, call[1], result
            held = None
            continue
        # Hermes can compact old read-only output. Save, status and flow are
        # independently read from the ledger by receipts() and verify_round().
        if name == "wait_for_match_event" and is_direct_write(name, call[1]):
            wait = unpack(m["content"])
            require(
                wait.get("ok") is True
                and wait.get("matchId")
                and type(wait.get("resumedBeforeWait")) is bool
                and type(wait.get("pausedByTrigger")) is bool,
                "中断前后有可能恢复或暂停比赛的等待操作，须复查比赛状态。",
            )
            yield name, call[1], wait
            continue
        if name != "get_status" and name.startswith(
            ("get_", "list_", "search_", "wait_for_")
        ):
            if name in ("wait_for_state_change", "get_game_flow_state"):
                try:
                    read = unpack(m["content"])
                except (ValueError, TypeError, IndexError, AttributeError):
                    continue  # A compacted read cannot settle an outstanding advance.
                if isinstance(read, dict) and read.get("ok") is True:
                    yield name, call[1], read
            continue
        result = unpack(m["content"])
        if (
            name == "advance_game"
            and "request_id" in call[1]
            and result.get("status") == "Rejected"
        ):
            require(call[2] and not calls, error)
            held = call[1], result, []
            continue
        require(
            result.get("ok") is True
            # Negative proposal results still have to match their pending request
            # and the exact native refusal in verify_continued_writes.
            or (
                name == "check_proposal"
                and result.get("ok") is False
                and (transfer_lock(result) or result.get("status") == "Rejected")
            )
            or (
                name == "advance_game"
                and "request_id" not in call[1]
                and result.get("status") == "Rejected"
            ),
            error,
        )
        yield name, call[1], result
    require(not calls and not held, error)


def continuation_flow(flow, branch):
    """A native action must prove its own loaded, idle save."""
    require(
        isinstance(flow, dict)
        and flow.get("saveBranchKey") == branch
        and flow.get("isLoaded") is True
        and flow.get("isSaving") is False
        and flow.get("isProcessing") is False
        and flow.get("isDuringMatch") is False
        and flow.get("clubName")
        and flow.get("currentDate"),
        "无法从游戏回执核实这次操作的存档和状态。",
    )
    return flow["clubName"], dt.date.fromisoformat(flow["currentDate"])


def timed_advance(result):
    return (
        result.get("ok") is True
        and result.get("status") == "PendingInGame"
        and result.get("submitted") is True
        and result.get("flowStateNeedsRefresh") is True
        and str(result.get("message")).startswith("Time budget reached.")
    )


def direct_action(name, args, result, branch, waiting):
    """A direct call still needs a paired native receipt, never a partial journal ID."""
    error = "中断前后未编号的游戏操作缺少可靠回执。"
    require(
        name in ("advance_game", "respond_inbox_message", "manage_save_game")
        and "request_id" not in args
        and not any(
            k in result for k in ("requestId", "requestSaveBranchKey", "proposalId")
        )
        and result.get("submitted") is True,
        error,
    )
    flow = result.get("flowState")
    club, day = continuation_flow(flow, branch)
    status = result.get("status")
    if waiting:
        require(
            name == "advance_game"
            and waiting == ("messages", club, day)
            and args.get("mode") == "until_match"
            and args.get("mark_read_before_continue") is True
            and result.get("targetReached") is True
            and flow.get("stage") == "MatchDay"
            and result.get("readbackBefore") == f"{day} (CanContinue)",
            error,
        )
    if result.get("ok") is True and status == "Applied":
        return None
    require(
        name == "advance_game" and waiting is None and flow.get("stage") == "Daily",
        error,
    )
    if timed_advance(result):
        return "advance", club, day
    require(
        status == "Rejected"
        and result.get("ok") is False
        and args.get("mode") == "until_match"
        and result.get("daysElapsed") == 0
        and result.get("targetReached") is False
        and result.get("readbackBefore") == f"{day} (Messages)"
        and str(result.get("message")).startswith(
            f"Continue did not advance at {day} (Messages). FM27 holds Continue until these unread messages"
        ),
        error,
    )
    return "messages", club, day


def reconnected_policy(calls, previous, fresh, scope):
    """A new MCP client starts unscoped. Require a fresh grant and separate readback."""
    error = "游戏连接已更换，未核实原进程、本轮授权和独立回读。"
    grant, args, reply = next(calls, (None, None, None))
    check, _, current = next(calls, (None, None, None))
    require(
        grant == "set_autonomy_policy"
        and check == "get_status"
        and args.get("request_scope")
        == reply.get("requestScope")
        == current.get("requestScope")
        == scope
        and args.get("policy")
        == reply.get("policy")
        == current.get("autonomyPolicy")
        == previous.get("autonomyPolicy")
        == "full_auto"
        and args.get("auto_checkpoint_before_match") is False
        and reply.get("autoCheckpointBeforeMatch") is False
        and reply.get("policyScope") == "mcp_session"
        and type(reply.get("policyRevision")) is int
        and reply["policyRevision"] == 1
        and type(current.get("policyRevision")) is int
        and current["policyRevision"] == 1
        and previous.get("directActionsEnabled") is True
        and current.get("directActionsEnabled") is True
        and fresh.get("autonomyPolicy") == "assisted"
        and fresh.get("directActionsEnabled") is False
        and "requestScope" in fresh
        and fresh["requestScope"] is None
        and type(fresh.get("policyRevision")) is int
        and fresh["policyRevision"] == 0
        and previous.get("stateEpoch")
        and fresh.get("currentDate") == current.get("currentDate"),
        error,
    )
    for status in (previous, fresh, current):
        require(
            status.get("policyScope") == "mcp_session"
            and status.get("stateEpoch") == previous["stateEpoch"]
            and status.get("autoCheckpointBeforeMatch") is False
            and status.get("isLoaded") is True
            and status.get("canApplyWrites") is True
            and status.get("canConfirmProposals") is True
            and status.get("gameplayPaused") is False
            and all(
                k in status and status[k] is None
                for k in ("activeProposalId", "blockingIssueId", "busyTool")
            ),
            error,
        )
    return current


def pending_target(args, result, branch, epoch):
    """A numbered timeout proves presses only. Bind the next read to the requested date."""
    error = "限时推进未能核实原存档、点击次数或目标日期。"
    flow = result.get("flowState")
    club, day = continuation_flow(flow, branch)
    require(
        epoch
        and args.get("mode") == "until_date"
        and result.get("requestSaveBranchKey") == branch
        and "proposalId" not in result
        and result.get("targetReached", False) is False
        and flow.get("stage") == "Daily"
        and flow.get("continueState")
        and result.get("readbackAfter") == f"{day} (Daily / {flow['continueState']})"
        and re.match(
            rf"Time budget reached\. Last verified date: {day}; Continue presses submitted: [1-9][0-9]*\.",
            result["message"],
        )
        and isinstance(args.get("target_date"), str),
        error,
    )
    try:
        target = dt.date.fromisoformat(args["target_date"])
    except ValueError as exc:
        raise Blocked(error) from exc
    require(target > day, error)
    return "target", club, day, target, epoch


def verified_navigation(args, result):
    page = result.get("data")
    return (
        isinstance(page, dict)
        and args.get("screen")
        and page.get("screen") == args["screen"]
        and page.get("navigated") is True
        and page.get("pageReady") is True
        and "request_id" not in args
        and not any(
            k in result
            for k in ("requestId", "requestSaveBranchKey", "proposalId", "status")
        )
        and no_submission_flags(result)
        and no_submission_flags(page)
    )


def verify_continued_writes(segments, request, branch, filename):
    """Follow one scope across interruptions. Only a verified latest save can close it."""
    error = "中断前后的游戏操作无法完整核实，已停止续接。"
    require(re.fullmatch("fm27-site-[a-f0-9]{32}", request), error)
    scope = request[-32:]
    seen, requests, proposals = set(), set(), {}
    sealed = set()
    owners = {}
    observations = {}
    origin = declined = last_policy = None
    authorized = False
    revision = pending = waiting = None
    bound_club = last_day = None
    saved_at = None
    listed = False
    stamps = set()

    def track(flow):
        nonlocal bound_club, last_day
        club = flow.get("clubName")
        day = dt.date.fromisoformat(flow["currentDate"])
        require(
            club
            and (bound_club is None or bound_club == club)
            and flow.get("saveBranchKey") == branch
            and (last_day is None or day >= last_day),
            error,
        )
        bound_club, last_day = club, day

    for index, messages in enumerate(segments):
        at_boundary = index > 0
        calls = continued_calls(messages, seen)
        for name, args, result in calls:
            if name in ("wait_for_state_change", "get_game_flow_state"):
                if waiting and waiting[0] in ("advance", "target"):
                    flow = result.get("flowState") or result.get("data")
                    club, day = continuation_flow(flow, branch)
                    track(flow)
                    require(club == waiting[1] and day >= waiting[2], error)
                    if waiting[0] == "target":
                        require(
                            result.get("transient") is False
                            and result.get("stateEpoch") == waiting[4]
                            and (
                                name == "get_game_flow_state"
                                or args.get("until")
                                == result.get("reason")
                                == "settled"
                            )
                            and day <= waiting[3],
                            "未核实限时推进后的游戏日，未恢复续接。",
                        )
                        if day == waiting[3]:
                            waiting = None
                    elif day > waiting[2]:
                        waiting = None
                continue
            # Chronicle entries are separate from the loaded game and its save file.
            if name == "story_moment" and args.get("operation") in ("record", "query"):
                continue
            # A pending poll may precede the first status after an interruption.
            reconnect = (
                at_boundary
                and name == "get_status"
                and authorized
                and not (pending or waiting or declined)
            )
            if name != "check_proposal" or not pending:
                at_boundary = False
            if name == "set_autonomy_policy":
                require(
                    not pending
                    and args.get("request_scope") == result.get("requestScope") == scope
                    and type(result.get("policyRevision")) is int
                    and result["policyRevision"] > (revision or 0),
                    error,
                )
                revision, authorized = result["policyRevision"], False
                continue
            if name == "get_status":
                if revision is not None:
                    track(result)
                    if reconnect and result.get("requestScope") is None:
                        result = reconnected_policy(calls, last_policy, result, scope)
                        track(result)
                        revision = result["policyRevision"]
                    require(
                        result.get("requestScope") == scope
                        and type(result.get("policyRevision")) is int
                        and result["policyRevision"] == revision
                        and (
                            not last_policy
                            or result.get("stateEpoch") == last_policy.get("stateEpoch")
                        ),
                        "游戏授权与本轮请求范围或版本不符，未恢复续接。",
                    )
                    last_policy = result
                    authorized = True
                continue
            require(authorized, error)
            if declined:
                require(
                    (pending and name == "check_proposal")
                    or (
                        not pending
                        and name == "propose_contract_offer"
                        and args.get("operation") == "walk_away"
                    ),
                    "职员已拒谈，未核实同一职员的会谈已关闭。",
                )
            if name == "navigate_to_screen":
                require(
                    not pending and not waiting and verified_navigation(args, result),
                    "未核实导航目标或页面就绪状态。",
                )
                continue
            if name == "manage_save_game" and args.get("operation") == "list":
                stamp = current_file(result.get("data") or {}, filename)
                if saved_at is not None and not listed:
                    require(stamp not in stamps, error)
                    stamps.add(stamp)
                    listed = True
                continue
            if saved_at is not None:
                # A further player continuation can play another match. Its writes
                # invalidate the earlier checkpoint even if the game date is unchanged.
                require(listed and index > saved_at, error)
                saved_at, listed = None, False
            if is_direct_write(name, args):
                require(direct_matches(name, args, result, branch), error)
            if name == "wait_for_match_event":
                require(not pending and not waiting, error)
                continue
            if (
                name in ("advance_game", "respond_inbox_message", "manage_save_game")
                and "request_id" not in args
            ):
                require(not pending, error)
                waiting = direct_action(name, args, result, branch, waiting)
                track(result["flowState"])
                if name == "manage_save_game":
                    require(args.get("operation") == "save", error)
                    saved_at = index
                continue
            require(
                not waiting
                and (result.get("requestSaveBranchKey") or result.get("saveBranchKey"))
                == branch
                and result.get("saveBranchKey", branch) == branch,
                error,
            )
            rid, pid = result.get("requestId"), result.get("proposalId")
            if name == "check_proposal":
                require(
                    pid
                    and lookup_key_matches(args, scope, pid, rid)
                    and pid not in sealed
                    and rid == proposals.get(pid)
                    and rid in requests,
                    error,
                )
                if result.get("status") in ("Failed", "Rejected"):
                    require(
                        pending == pid
                        and origin
                        and not declined
                        and result.get("saveBranchKey") == branch,
                        error,
                    )
                    tool, original = origin
                    if result["status"] == "Failed":
                        require(
                            tool == "propose_contract_offer"
                            and refused_renewal(original, result, branch, last_day),
                            error,
                        )
                    else:
                        refusal = staff_rejection(tool, original, result)
                        require(refusal, "提案被拒绝，无法核实提交结果或职员身份。")
                        if refusal == "declined":
                            declined = original
                    sealed.add(pid)
                    pending = origin = None
                    continue
                if declined and result.get("status") != "Processing":
                    require(
                        pending == pid
                        and origin
                        and origin[0] == "propose_contract_offer"
                        and "request_id" not in args
                        and result.get("saveBranchKey") == branch
                        and staff_exit(declined, origin[1], result),
                        "职员已拒谈，未核实同一职员的会谈已关闭。",
                    )
                    sealed.add(pid)
                    declined = None
            else:
                require(
                    not pending
                    and rid
                    and rid == scoped_request(scope, args)
                    and rid not in requests,
                    error,
                )
                requests.add(rid)
                if name.startswith("propose_"):
                    require(pid and pid not in proposals, error)
                    if declined:
                        require(result.get("status") == "Processing", error)
                    proposals[pid] = rid
                    owners[pid] = (name, args, result.get("totalSteps"))
                elif name == "advance_game" and result.get("status") == "Rejected":
                    # continued_calls yields this only with all mail and the
                    # successful next advance. Both retain normal request checks.
                    flow = result["flowState"]
                    _, stopped = continuation_flow(flow, branch)
                    require(
                        last_day
                        and (stopped - last_day).days == result["daysElapsed"]
                        and result.get("readbackBefore") == f"{last_day} (CanContinue)",
                        error,
                    )
                    track(flow)
                    continue
                elif name == "advance_game" and timed_advance(result):
                    waiting = pending_target(
                        args, result, branch, last_policy.get("stateEpoch")
                    )
                    track(result["flowState"])
                    continue
                else:
                    require(
                        result.get("submitted") is True
                        and result.get("status") == "Applied",
                        error,
                    )
                    if name in ("advance_game", "respond_inbox_message") and result.get(
                        "flowState"
                    ):
                        track(result["flowState"])
                    if name == "manage_save_game":
                        flow = result.get("flowState") or {}
                        track(flow)
                        require(
                            args.get("operation") == "save"
                            and result.get("requestSaveBranchKey")
                            == flow.get("saveBranchKey")
                            == branch
                            and flow.get("isLoaded") is True
                            and flow.get("isDuringMatch") is False
                            and not flow.get("isSaving"),
                            error,
                        )
                        saved_at = index
                    continue
            require(not pending or pending == pid, error)
            tool, params, total = owners[pid]
            status = result.get("status")
            timing = result.get("timing")
            require(
                status in ("Processing", "Queued", "Applied", "PendingInGame")
                and result.get("requestTool", tool) == tool
                and (
                    timing is None
                    or (
                        isinstance(timing, dict)
                        and timing.get("name") == tool
                        and timing.get("proposalId") == pid
                    )
                )
                and not result.get("journalReplay")
                and result.get("receiptSource") != "journal"
                and not result.get("staleReason")
                and not result.get("requiresRefreshAndRegenerate")
                and (
                    total is None
                    or (
                        type(total) is int
                        and total > 0
                        and result.get("totalSteps") == total
                    )
                ),
                error,
            )
            if status in ("Applied", "PendingInGame"):
                # The first protocol did not include step metadata. When announced
                # or observed, every later check must preserve the ordered identity.
                if (
                    total is not None
                    or pid in observations
                    or any(
                        k in result
                        for k in ("steps", "completedSteps", "totalSteps", "timing")
                    )
                ):
                    require(
                        confirmed_steps(result) and steps_match(tool, params, result),
                        error,
                    )
                    ids = tuple(
                        (step.get("stepId"), step.get("kind"))
                        for step in result["steps"]
                    )
                    require(observations.setdefault(pid, ids) == ids, error)
                pending = origin = None
                continue
            require(
                not result.get("steps")
                and not result.get("completedSteps")
                and no_submission_flags(result),
                error,
            )
            if name != "check_proposal":
                pending = pid
                origin = name, args
            # Only an uninterrupted chain of single-step, unsubmitted polls
            # can later settle as a verified refusal. Never reopen a result.
            require(pending == pid, error)
            if not (
                result.get("saveBranchKey") == branch
                and type(result.get("totalSteps")) is int
                and result["totalSteps"] == 1
                and result.get("completedSteps", 0) == 0
                and result.get("firstFailedStep") is None
                and not result.get("staleReason")
                and not result.get("requiresRefreshAndRegenerate")
                and not result.get("steps")
                and no_submission_flags(result)
            ):
                origin = None
    require(
        authorized
        and saved_at is not None
        and listed
        and not pending
        and not waiting
        and not declined,
        error,
    )


INTERRUPTED = ("failed", "interrupted")
# Interpret an entire player command. A mention inside a question, quotation,
# negation or another instruction must not let a paused job through.
_TASK = (
    r"(?:你)?(?:刚才|刚刚|之前|上次|前面|原来|原先|上一个|上个|上一场|上一轮|这轮|本轮)?"
    r"(?:尚未完成|还没做完|没做完|没干完|未完成|没完成|中断|被打断|断掉|断开|剩下|正在做|在做)?的?"
    r"(?:工作|任务|操作|进度|比赛|对局|赛程|生涯|存档|游戏|事情|事|那场比赛|这场比赛|这场|那场|这局|那局|部分)?"
)
_ORIGIN = (
    r"(?:从|回到)?(?:刚才|刚刚|上次|之前|原来|原先)?"
    r"(?:中断|断掉|断开|停下|暂停|断线|断|停)?的?(?:地方|位置|进度|断点|那里|这里|那儿|这儿|处)"
)
_ACTION = r"(?:干活|干|做|来|办|弄|搞|走|跑|打|踢|玩|模拟|托管|带队|执教|工作|比赛|推进|推|执行|处理|进行|完成|管理|运行|打理|操作|续接)"
_RESUME = r"(?:继续|接着|接下去|接续|续接|续上|接上|接回来|恢复|往下|向下)"
_CONTINUE_ZH = re.compile(
    # Optional context and polite forms, e.g. "刚才掉线了，请从断点接着跑".
    r"(?:(?:刚才|刚刚|又)?(?:模型|模型api|api|网络|会话)?(?:中断|断开|断线|断|掉线|卡住|恢复)了[,。!]?)?"
    r"(?:(?:好了|好|现在|可以了|那就),?)?(?:麻烦|请|帮我|给我|让)?(?:你|它|他|她|助教)?"
    rf"(?:(?:{_ORIGIN}|(?:按|按照|照)(?:原|原来|之前|刚才|原定)?的?(?:计划|安排|节奏)),?)?"
    r"(?:自动|再|重新)?(?:"
    rf"{_RESUME}(?:自动|正常|直接)?(?:{_ORIGIN})?(?:往下|向下)?(?:{_ACTION}完?)?{_TASK}"
    rf"|(?:接着|继续)?把{_TASK}(?:(?:接着|继续|往下)?{_ACTION}(?:完|下去|起来)|接上|续上|完成)"
    rf"|{_ACTION}下去|(?:接着|往下|继续){_TASK}继续"
    r"|(?:按|照|按照)原计划执行"
    r")(?:一下|下|下去|起来)?(?:吧|啊|呀|啦|哦|哈)?"
)
_CONTINUE_EN = re.compile(
    r"(?:please )?(?:continue|resume|carry on|go on|keep going|keep it going|keep playing|keep working|pick up)"
    r"(?: (?:the |your )?(?:work|game|task|match|playing|working|(?:from )?where (?:we|you) left off))?"
)


def continuation_request(text):
    if not isinstance(text, str) or not 0 < len(text) <= 160:
        return False
    value = (
        " ".join(unicodedata.normalize("NFKC", text).casefold().split())
        .rstrip("。.!~…")
        .strip()
    )
    return bool(
        _CONTINUE_EN.fullmatch(value) or _CONTINUE_ZH.fullmatch(value.replace(" ", ""))
    )


def continued_turns(db, chat, original):
    """Only successive, explicit player continuations of this interrupted turn."""
    rows = db.execute(
        "SELECT * FROM session_admissions WHERE target_session_id=? AND seq>=? ORDER BY seq",
        (chat, original["seq"]),
    ).fetchall()
    error = "中断后存在其他会话、指令或无法核对的回合，未发放新任务。"
    require(
        rows
        and all(
            rows[0][k] == original[k]
            for k in ("seq", "admission_id", "request_id", "generation")
        )
        and rows[0]["status"] == "terminal"
        and rows[0]["outcome"] in INTERRUPTED,
        error,
    )
    first = rows[0]
    for previous, follow in pairwise(rows):
        text = json.loads(follow["payload_json"]).get("text")
        require(
            first["principal_id"] == follow["principal_id"]
            and first["intent"] == follow["intent"] == "queue"
            and follow["admission_id"] != previous["admission_id"]
            and not (follow["request_id"] or "").startswith("fm27-site-")
            and continuation_request(text)
            and follow["status"] != "unknown",
            error,
        )
        if follow["status"] != "terminal":
            raise Waiting("原会话正在继续执教，完成后自动核实最新保存。")
        require(
            follow["generation"] == previous["generation"] + 1
            and follow["outcome"] in (*INTERRUPTED, "completed"),
            error,
        )
    if rows[-1]["outcome"] in INTERRUPTED:
        raise Waiting("本轮中断，请在原会话让助教继续工作。完成保存后会自动续接。")

    cursor, _ = idle(db, chat, rows[-1]["seq"])
    require(cursor == rows[-1]["seq"], error)
    starts = [user_message(db, row) for row in rows]
    session = starts[0]["session_id"]
    users = db.execute(
        "SELECT id,platform_message_id,content,display_kind FROM messages "
        "WHERE session_id=? AND active=1 AND role='user' AND id>=? ORDER BY id",
        (session, starts[0]["id"]),
    ).fetchall()
    require(len(users) == len(rows), error)
    for index, (row, start, msg) in enumerate(zip(rows, starts, users)):
        require(
            start["session_id"] == session
            and start["id"] == msg["id"]
            and msg["platform_message_id"] == row["admission_id"]
            and not msg["display_kind"],
            error,
        )
        if index:
            last_message = db.execute(
                "SELECT max(id) FROM messages WHERE session_id=? AND active=1 AND id<?",
                (session, msg["id"]),
            ).fetchone()[0]
            require(
                row["transcript_mark"] == last_message
                and msg["content"] == json.loads(row["payload_json"])["text"],
                error,
            )
    # Each slice pairs its own calls. A save result cannot cross a failed boundary.
    return [
        (row, {session: end["id"]} if end else {})
        for row, end in zip(rows, [*starts[1:], None])
    ]


def receipts(db, row, boundaries=None, *, continued_by=None):
    # A verified continuation has its own message boundary but keeps the original
    # request scope. Pair calls independently so a result cannot cross that boundary.
    message = user_message(db, continued_by if continued_by is not None else row)
    end = (boundaries or {}).get(message["session_id"], 2**63 - 1)
    require(end > message["id"], "会话回执顺序异常。")
    saves = {}
    for m in db.execute(
        """SELECT id, role, display_kind, platform_message_id, tool_name, tool_call_id, tool_calls,
                  CASE WHEN role='tool' THEN content END AS result FROM messages
           WHERE session_id=? AND id>? AND id<? AND active=1 AND
           (role='user' OR (role='assistant' AND tool_calls LIKE '%mcp__fm27__manage_save_game%')
           OR (role='tool' AND tool_name IN
           ('mcp__fm27__get_status','mcp__fm27__get_game_flow_state','mcp__fm27__manage_save_game')))
           ORDER BY id""",
        (message["session_id"], message["id"], end),
    ):
        if m["role"] == "user":
            # Hermes injects in-turn steering in the same admission. The agent
            # handles its meaning and records the final decision in STATE.json.
            require(
                m["display_kind"] == "steer" and not m["platform_message_id"],
                "出现无法关联的游戏回合，需核实操作回执。",
            )
            continue
        if m["role"] == "assistant":
            for call in json.loads(m["tool_calls"]):
                f = call["function"]
                if f["name"] == "mcp__fm27__manage_save_game":
                    args = f["arguments"]
                    args = json.loads(args) if isinstance(args, str) else args
                    op = args["operation"]
                    require(
                        op in ("save", "list"), "本轮发生载入或另存，需核实存档身份。"
                    )
                    require(call["id"] not in saves, "存档操作编号重复。")
                    saves[call["id"]] = (op, args.get("request_id"))
            continue
        name = m["tool_name"].removeprefix("mcp__fm27__")
        raw = original_observation(
            db, message["session_id"], m["id"], m["tool_name"], m["result"]
        )
        result = unpack(raw)
        if name == "manage_save_game":
            pending = saves.pop(m["tool_call_id"], None)
            require(pending, "存档回执无法关联到本轮操作。")
            name, requested = pending
            if name == "save" and requested:
                dispatch = row["request_id"] or ""
                if re.fullmatch("fm27-site-[a-f0-9]{32}", dispatch):
                    key = scoped_request(dispatch[-32:], args={"request_id": requested})
                    require(key, "保存请求不属于本轮。")
                    expected = {key}
                else:
                    expected = {requested}
                require(
                    result.get("requestId") in expected
                    and result.get("requestSaveBranchKey"),
                    "保存请求编号或分支与回执不符。",
                )
        yield name, result
    require(not saves, "有未确认的存档操作。")


def verify_round(job, live, evidence, filename):
    """A club is part of SaveBranchKey. Prove a tenure change within the same saved game."""
    old_day, day = job["day"].isoformat(), live["day"].isoformat()
    old, new = job["branch"], live["branch"]
    require(
        old.rpartition("-")[0] == new.rpartition("-")[0], "正式生涯文件标识发生变化。"
    )
    require(
        live["day"] >= job["day"] and live["save_stamp"] != job["save_stamp"],
        "游戏日期回退或未见新存档。",
    )
    require(
        day > old_day
        or (
            live["last_match"] != job["last_match"]
            and live["last_match"].startswith(day + "|")
            and live["last_match"].count("|") >= 2
        ),
        "未见新比赛或游戏日进展，已停止空转。",
    )
    start = saved = confirmed = changed = False
    for name, item in evidence:
        if name == "list":
            if saved:
                confirmed = (
                    current_file(item.get("data") or {}, filename) == live["save_stamp"]
                )
            continue
        if name == "save":
            # A later failed or incomplete save invalidates the previous file proof.
            saved = confirmed = False
        flow = item.get("flowState") if name == "save" else item.get("data", item)
        if not flow or not flow.get("isLoaded"):
            continue
        branch = flow.get("saveBranchKey")
        when = flow.get("currentDate")
        club = flow.get("clubName")
        require(
            branch in (old, new) and old_day <= when <= day,
            "本轮出现其他分支或异常日期。",
        )
        if not start:
            require(
                branch == old and when == old_day and club == job["club"],
                "开局回读与交班存档不符。",
            )
            start = True
        if branch != old:
            require(
                club == live["club"] and club != job["club"],
                "分支变化缺少任职变动证据。",
            )
            changed = True
        else:
            require(not changed and club == job["club"], "任职变化后又返回旧分支。")
        if name == "save":
            # WithRequestId adds requestSaveBranchKey only to journalled writes.
            # Direct saves have the same bound tool_call_id and native flowState.
            # They must prove submission and an idle, loaded final branch, followed
            # by a matching current-file listing and an independent live check.
            direct = "requestId" not in item and "requestSaveBranchKey" not in item
            provenance = (
                item.get("submitted") is True and flow.get("isSaving") is False
                if direct
                else item.get("requestSaveBranchKey") == branch
                and item.get("submitted", True) is True
            )
            saved = (
                item.get("ok") is True
                and item.get("status") == "Applied"
                and provenance
                and direct_matches(
                    "manage_save_game", {"operation": "save"}, item, branch
                )
                and branch == new
                and when == day
                and flow.get("isDuringMatch") is False
                and not flow.get("isSaving")
            )
    require(start and saved and confirmed, "未核实本轮保存回执或当前文件，禁止重放。")
    return changed
