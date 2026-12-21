"""Read only the bound round's FM27 tool receipts. Never use the final reply as a trigger."""

import datetime as dt
import hashlib
import json
import re
import sqlite3
from contextlib import closing
from pathlib import Path

from collector import MCP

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
                if name.startswith(
                    ("get_", "list_", "search_", "wait_for_")
                ) or name in (
                    "navigate_to_screen",
                    "scroll_screen_table",
                    "report_issue",
                    "set_autonomy_policy",
                ):
                    continue
                if name == "manage_save_game":
                    args = fn["arguments"]
                    if (json.loads(args) if isinstance(args, str) else args).get(
                        "operation"
                    ) == "list":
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


def scoped_request(scope, args):
    short = args.get("request_id")
    if not scope or not isinstance(short, str):
        return None
    if re.fullmatch(r"[a-f0-9]{32}\.[A-Za-z0-9_.-]{1,63}", short):
        return short if short.startswith(scope + ".") else None
    if re.fullmatch(r"[A-Za-z0-9_.-]{1,63}", short):
        return f"{scope}.{short}"


def continued_calls(messages, seen):
    """Keep both sides of each FM call in one admission, even across the interruption."""
    calls = {}
    error = "中断前后有缺失、重复或无法配对的游戏回执。"
    for m in messages:
        if m["role"] == "assistant":
            for item in json.loads(m["tool_calls"] or "[]"):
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
                )
            continue
        call = calls.pop(m["tool_call_id"], None)
        require(call and call[0] == m["tool_name"], error)
        name = call[0].removeprefix("mcp__fm27__")
        # Hermes can compact old read-only output. Save, status and flow are
        # independently read from the ledger by receipts() and verify_round().
        if name != "get_status" and name.startswith(
            ("get_", "list_", "search_", "wait_for_")
        ):
            continue
        result = unpack(m["content"])
        require(result.get("ok") is True, error)
        yield name, call[1], result
    require(not calls, error)


def verify_continued_writes(before, after, request, branch):
    """Prove continuity across the break without retrying any action."""
    error = "中断前后的游戏操作无法完整核实，已停止续接。"
    require(re.fullmatch("fm27-site-[a-f0-9]{32}", request), error)
    scope = request[-32:]
    seen, requests, proposals = set(), set(), {}
    authorized = saved = listed = False
    revision = pending = None
    for continued, messages in ((False, before), (True, after)):
        for name, args, result in continued_calls(messages, seen):
            if name == "set_autonomy_policy":
                require(
                    not continued
                    and revision is None
                    and args.get("request_scope") == result.get("requestScope") == scope
                    and result.get("policyRevision") is not None,
                    error,
                )
                revision = result["policyRevision"]
                continue
            if name == "get_status":
                if revision is not None:
                    require(
                        result.get("requestScope") == scope
                        and result.get("policyRevision") == revision,
                        error,
                    )
                    authorized = True
                continue
            require(authorized, error)
            if name == "manage_save_game" and args.get("operation") == "list":
                listed = saved
                continue
            require(
                not saved
                and (result.get("requestSaveBranchKey") or result.get("saveBranchKey"))
                == branch,
                error,
            )
            rid, pid = result.get("requestId"), result.get("proposalId")
            if name == "check_proposal":
                require(
                    pid
                    and args.get("proposal_id") == pid
                    and rid == proposals.get(pid)
                    and rid in requests,
                    error,
                )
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
                    proposals[pid] = rid
                else:
                    require(
                        result.get("submitted") is True
                        and result.get("status") == "Applied",
                        error,
                    )
                    if name == "manage_save_game":
                        require(continued and args.get("operation") == "save", error)
                        saved = True
                    continue
            require(not pending or pending == pid, error)
            require(
                result.get("status") in ("Processing", "Applied", "PendingInGame"),
                error,
            )
            pending = pid if result["status"] == "Processing" else None
        if not continued:
            require(authorized, error)
    require(saved and listed and not pending, error)


def continued_turn(db, chat, failed):
    """Bind one explicit player continuation to a failed dispatch, never a new chat."""
    rows = db.execute(
        "SELECT * FROM session_admissions WHERE target_session_id=? AND seq>=? ORDER BY seq LIMIT 3",
        (chat, failed["seq"]),
    ).fetchall()
    error = (
        "原回合中断。仅可核实原会话紧接着发送“继续”并完成保存的一轮，不会重发游戏操作。"
    )
    require(len(rows) == 2, error)
    first, last = rows
    require(
        all(
            first[k] == failed[k]
            for k in ("admission_id", "request_id", "generation", "seq")
        )
        and first["status"] == last["status"] == "terminal"
        and first["outcome"] == "failed"
        and last["outcome"] == "completed"
        and first["principal_id"] == last["principal_id"]
        and first["intent"] == last["intent"] == "queue"
        and last["generation"] == first["generation"] + 1
        and last["admission_id"] != first["admission_id"]
        and not (last["request_id"] or "").startswith("fm27-site-")
        and json.loads(last["payload_json"]) == {"text": "继续"},
        error,
    )
    start, follow = user_message(db, first), user_message(db, last)
    messages = db.execute(
        "SELECT id,platform_message_id,content,display_kind FROM messages "
        "WHERE session_id=? AND active=1 AND role='user' AND id>=? ORDER BY id LIMIT 3",
        (start["session_id"], start["id"]),
    ).fetchall()
    require(
        follow["session_id"] == start["session_id"]
        and len(messages) == 2
        and messages[0]["platform_message_id"] == first["admission_id"]
        and messages[1]["platform_message_id"] == last["admission_id"]
        and messages[1]["id"] == follow["id"]
        and messages[1]["content"] == "继续"
        and not messages[1]["display_kind"]
        and start["id"] < last["transcript_mark"] < follow["id"],
        error,
    )
    cursor, _ = idle(db, chat, last["seq"])
    require(cursor == last["seq"], error)
    return last, {start["session_id"]: follow["id"]}


def receipts(db, row, boundaries=None, *, continued_by=None):
    # A verified continuation has its own message boundary but keeps the original
    # request scope. Pair calls independently so a result cannot cross that boundary.
    message = user_message(db, continued_by if continued_by is not None else row)
    end = (boundaries or {}).get(message["session_id"], 2**63 - 1)
    require(end > message["id"], "会话回执顺序异常。")
    saves = {}
    for m in db.execute(
        """SELECT role, display_kind, platform_message_id, tool_name, tool_call_id, tool_calls,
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
        result = unpack(m["result"])
        if name == "manage_save_game":
            pending = saves.pop(m["tool_call_id"], None)
            require(pending, "存档回执无法关联到本轮操作。")
            name, requested = pending
            if name == "save" and requested:
                expected = {requested}
                dispatch = row["request_id"] or ""
                if re.fullmatch("fm27-site-[a-f0-9]{32}", dispatch) and not re.match(
                    r"[a-f0-9]{32}\.", requested
                ):
                    expected.add(dispatch[-32:] + "." + requested)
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
            )
            saved = (
                item.get("ok") is True
                and item.get("status") == "Applied"
                and provenance
                and branch == new
                and when == day
                and flow.get("isDuringMatch") is False
                and not flow.get("isSaving")
            )
    require(start and saved and confirmed, "未核实本轮保存回执或当前文件，禁止重放。")
    return changed
