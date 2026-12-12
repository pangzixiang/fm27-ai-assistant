"""Read only the bound round's FM27 tool receipts. Never use the final reply as a trigger."""

import datetime as dt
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
    row = latest(db, chat)
    require(
        row["seq"] == source and row["outcome"] == "completed",
        "原会话已有新指令或未确认的结果，旧任务已停止分发。",
    )
    if db.execute(
        "SELECT 1 FROM session_admissions WHERE status!='terminal' LIMIT 1"
    ).fetchone():
        raise Waiting("Hermes 尚有任务或待确认操作，暂不发放新回合。")


def stamp(item):
    require(
        item.get("lastModifiedUtc") and int(item.get("sizeBytes", 0)) > 0,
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
    }, snap


def unpack(raw):
    value = json.JSONDecoder().raw_decode(raw[raw.index("{") :])[0]
    value = value.get("result", value)
    return json.loads(value) if isinstance(value, str) else value


def receipts(db, row, *, reviewed=False):
    message = db.execute(
        "SELECT id,session_id FROM messages WHERE role='user' AND active=1 "
        "AND platform_message_id IN (?,?) ORDER BY id DESC LIMIT 1",
        (row["admission_id"], row["request_id"]),
    ).fetchone()
    require(message, "未找到本轮的会话回执，未重复提交。")
    saves = {}
    for m in db.execute(
        """SELECT role, display_kind, platform_message_id, tool_name, tool_call_id, tool_calls,
                  CASE WHEN role='tool' THEN content END AS result FROM messages
           WHERE session_id=? AND id>? AND active=1 AND
           (role='user' OR (role='assistant' AND tool_calls LIKE '%mcp__fm27__manage_save_game%')
           OR (role='tool' AND tool_name IN
           ('mcp__fm27__get_status','mcp__fm27__get_game_flow_state','mcp__fm27__manage_save_game')))
           ORDER BY id""",
        (message["session_id"], message["id"]),
    ):
        if m["role"] == "user":
            # A same-turn steering message has no admission. Only a deliberate owner
            # recheck may acknowledge it. A separate player turn is never consumed here.
            require(
                m["display_kind"] == "steer" and not m["platform_message_id"],
                "原会话出现独立玩家回合，需先核实新目标和进度。",
            )
            require(
                reviewed, "本轮有玩家插话。请先核对原聊天和目标，再点「核实后恢复」。"
            )
            continue
        if m["role"] == "assistant":
            for call in json.loads(m["tool_calls"]):
                f = call["function"]
                if f["name"] == "mcp__fm27__manage_save_game":
                    args = f["arguments"]
                    op = (json.loads(args) if isinstance(args, str) else args)[
                        "operation"
                    ]
                    require(
                        op in ("save", "list"), "本轮发生载入或另存，需核实存档身份。"
                    )
                    saves[call["id"]] = op
            continue
        name = m["tool_name"].removeprefix("mcp__fm27__")
        if name == "manage_save_game":
            name = saves.pop(m["tool_call_id"], None)
            require(name, "存档回执无法关联到本轮操作。")
        yield name, unpack(m["result"])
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
            saved = (
                item.get("ok") is True
                and item.get("status") == "Applied"
                and item.get("requestSaveBranchKey") == branch == new
                and when == day
                and flow.get("isDuringMatch") is False
                and not flow.get("isSaving")
            )
            confirmed = False
    require(start and saved and confirmed, "未核实本轮保存回执或当前文件，禁止重放。")
    return changed
