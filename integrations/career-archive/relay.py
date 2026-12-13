"""One local, fixed-scope gateway call. No free text or session ID from the client."""

import asyncio
import datetime
import json
import os
import re
import sqlite3
import sys
from pathlib import Path


def prompt(day, branch, notices=()):
    notice = ""
    if notices:
        notice = (
            "上一轮助教站工单记录 "
            + "、".join(notices)
            + "。用 get_diagnostics_bundle(include_issues=true) 核对编号，告知玩家并同步未解决项。"
            "pending 表示回执待核实，核实前不能说已报。已复验修复的不要重新登记。"
        )
    cutoff = datetime.date.fromisoformat(day) + datetime.timedelta(days=7)
    return (
        f"【FM27 助教站续接】正式分支 {branch}，交班游戏日 {day}。"
        "本轮使用新上下文，按项目中最新的玩家目标和原授权继续同一生涯。先加载 fm27-career-project，使用原生 FM27 MCP "
        "get_status、get_game_flow_state，读取项目 GOALS.md、STATE.json、BRAIN.md，核对存档、日期、球队和阶段。"
        "玩家插话、提问或补充要求时先回应并按新要求调整，同一回合继续执行，不因聊天暂停或丢弃任务。"
        "把玩家新增长期要求写回 GOALS.md 并更新冲突旧条款，待办和结果写入 STATE.json。玩家明确要求停止或暂停时立即遵从，并记录 dispatch=pause。"
        "遇冲突、需要玩家确认、写入结果未知或审批受阻时立即停下汇报，不能绕行。"
        "按原授权在同一连接设置并回读自治策略及赛前备份。只用文字和原生工具，不截图、不读图。"
        f"{notice}接班先读 BUGS.md。发现工具故障、缺字段、超时、错人或回执与实机矛盾，"
        "先说「【工具故障】工具名 具体异常」，即使可绕行也马上逐项 report_issue，传 tool_name 和稳定的 issue_key，"
        "不要等玩家提醒。核实 ok=true 和 issueId 后写入 BUGS.md 并告知玩家。失败时标待补报，勿重发游戏动作。"
        "按 GOALS 的停手规则处理。交班前逐项对账，包括仅在对话中提到的问题。排阵 set_starter 逐项传 get_squad 同行的 player_name 和 player_id。"
        "每轮最多完成一场比赛，无比赛最多七个游戏日。"
        f"本轮日常推进用 until_date，目标不得晚于 {cutoff}，"
        "每段核对实际日期与 targetReached，不重复发送已经过去的日期。玩家更早的停点优先。"
        "无业时推进前先查职位中心 vacancies，确认 rowsComplete 和空缺总数，按玩家求职要求处理。"
        "发现符合条件的空缺先核实并按授权行动，禁止批量申请。按本轮实际回读复核旧版缺陷记录。"
        "不续约与主动辞职是两项决定，不擅自扩展玩家授权。"
        "在安全停点调用 manage_save_game(operation=save) 并核对结果，随后用 list 和 get_game_flow_state "
        "回读正式文件、当日状态、球队和分支。按项目规则更新 STATE.json，保存 save_file、save_branch_key、"
        "game_date、last_confirmed_save 等信息。每轮将 STATE.json 顶层 dispatch 设置为字符串 continue"
        "（原目标仍在继续）、pause（暂停或待玩家决定）、done（玩家最终目标已达），用 dispatch_reason 简述原因。"
        "使用原生文件工具更新并回读。任职变化时记录新分支及前后球队。最后直接汇报进度。"
        "续接已由助教站排队，不写独立交接文件、不发交接标记、不自行新建回合。"
    )


def check_request(data):
    notices = data.get("notices", [])
    if (
        not isinstance(notices, list)
        or len(notices) > 20
        or any(
            not isinstance(n, str) or not re.fullmatch(r"[a-f0-9]{10}|pending", n)
            for n in notices
        )
    ):
        raise ValueError
    if set(data) - {"notices"} != {"request", "source", "branch", "day", "probe"}:
        raise ValueError
    if not re.fullmatch(r"fm27-site-[a-f0-9]{32}", data["request"]):
        raise ValueError
    if type(data["source"]) is not int or type(data["probe"]) is not bool:
        raise ValueError
    if datetime.date.fromisoformat(data["day"]).isoformat() != data["day"]:
        raise ValueError
    if not re.fullmatch(
        re.escape(os.environ["FM27_BRANCH_PREFIX"]) + "[0-9a-f]{12}", data["branch"]
    ):
        raise ValueError


async def submit(data):
    from gateway.control_socket import identify_gateway
    from hermes_cli.gateway_client import connect_gateway, outside_restart_wait

    check_request(data)
    home = Path("/opt/data/profiles/fm27")
    chat = os.environ["FM27_CHAT"]
    if not identify_gateway(Path("/opt/data")):
        return "offline"
    db = sqlite3.connect((home / "state.db").as_uri() + "?mode=ro", uri=True)

    def verdict():
        if db.execute(
            "SELECT 1 FROM session_admissions WHERE target_session_id=? AND request_id=?",
            (chat, data["request"]),
        ).fetchone():
            return "accepted"
        last = db.execute(
            "SELECT seq,outcome FROM session_admissions WHERE target_session_id=? ORDER BY seq DESC LIMIT 1",
            (chat,),
        ).fetchone()
        if (
            last != (data["source"], "completed")
            or db.execute(
                "SELECT 1 FROM session_admissions WHERE status!='terminal'"
            ).fetchone()
        ):
            return "changed"
        return None

    existing = verdict()
    if existing:
        return existing
    with outside_restart_wait():
        async with connect_gateway(max_size=64 * 1024 * 1024) as client:
            return await deliver(client, chat, data, verdict)


async def deliver(client, chat, data, verdict):
    """Rotate the verified turn's physical transcript, retaining the LOCAL owner and history."""

    async def snapshot():
        view = await client.rpc("session.resume", session_id=chat, omit_messages=True)
        if view.get("session_id") != chat or view.get("stored_session_id") != chat:
            raise ValueError("Unexpected chat binding")
        return view

    def guard(view):
        existing = verdict()
        if existing:
            return existing
        if (
            view["running"]
            or view["pending"]
            or view["prompts"]
            or view["open_requests"]
        ):
            return "changed"
        return None

    before = await snapshot()
    if state := guard(before):
        return state
    if data["probe"]:
        return "ready"
    if before["message_count"] != 0:
        # Native reset is atomic with Hermes' idle, revision and generation checks.
        # On a lost reply the next attempt first looks for an accepted submission
        # and an already-empty transcript. Never reset an in-flight successor.
        rev, gen = before["revision"], before["execution_generation"]
        try:
            await client.rpc(
                "session.mutate",
                session_id=chat,
                operation="reset",
                payload={},
                request_id=f"{data['request']}-context-{gen}-{rev}",
                expected_revision=rev,
                expected_generation=gen,
            )
        except (OSError, ValueError, RuntimeError, TimeoutError):
            return verdict() or "context"
        fresh = await snapshot()
        if state := guard(fresh):
            return state
        if fresh["message_count"] != 0:
            return "context"
    try:
        await client.rpc(
            "prompt.submit",
            session_id=chat,
            submission_id=data["request"],
            text=prompt(data["day"], data["branch"], data.get("notices", ())),
        )
    except (OSError, ValueError, RuntimeError, TimeoutError):
        return "uncertain"
    return "accepted"


if __name__ == "__main__":
    try:
        answer = asyncio.run(submit(json.loads(sys.stdin.buffer.readline(1025))))
    except Exception as exc:  # noqa: BLE001 - do not return gateway internals to callers
        print("gateway unavailable:", type(exc).__name__, file=sys.stderr)
        answer = "offline"
    print(answer, flush=True)
