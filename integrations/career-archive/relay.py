"""One local, fixed-scope gateway call. No free text or session ID from the client."""

import asyncio
import datetime
import json
import os
import re
import sqlite3
import sys
from pathlib import Path


def prompt(day, branch, notices=(), request=None):
    notice = ""
    if notices:
        notice = (
            "上一轮助教站工单记录 "
            + "、".join(notices)
            + "。用 get_diagnostics_bundle(include_issues=true) 核对编号，告知玩家并同步未解决项。"
            "pending 表示回执待核实，核实前不能说已报。已复验修复的不要重新登记。"
        )
    scope = (
        "本轮首个 FM27 调用必须单独只读 get_status，等待成功返回并核实正式分支、交班日期及无阻塞。"
        "连接过期时只允许原生客户端恢复只读查询，禁止并行设置授权。"
        f'核实后才调用 set_autonomy_policy 并传 request_scope="{request[-32:]}"，核对回执 requestScope 完全一致。'
        "收到成功回执后再单独调用 get_status，核对 requestScope、policyRevision、自治模式及赛前备份与回执一致。"
        "若授权丢失，立即按 set_autonomy_policy 故障上报停手，禁止反复设置或尝试保存。"
        "本轮新写操作的 request_id 用递增短编号，最多 63 个 ASCII 字符。跨回合查旧回执用返回的完整 requestId。"
        "所有提案返回 Processing 或 Queued 都用 check_proposal(timeout_seconds=25) 查原号。超时先核对同分支原请求及逐步回执，禁止重发。"
        "个人训练按该球员可选项原文填写，如「灵活和平衡」。选项不可用且 Rejected 未提交时保留原训练，记录待办，不猜近义项。"
        if request
        else ""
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
        f"{scope}{notice}接班先读 BUGS.md。发现工具故障、缺字段、超时、错人或回执与实机矛盾，"
        "先说「【工具故障】工具名 具体异常」，即使可绕行也马上逐项 report_issue，传 tool_name 和稳定的 issue_key，"
        "不要等玩家提醒。核实 ok=true 和 issueId 后写入 BUGS.md 并告知玩家。失败时标待补报，勿重发游戏动作。"
        "发现故障立即停手，严禁将上报与游戏写入并行。只可暂停比赛、查回执、逐项上报和在安全停点保存。"
        "原聊天立即通知玩家工单编号或待补报状态，写 STATE.json 的 dispatch=pause 和 dispatch_reason 后结束本轮，禁止绕行。"
        "只登记 recentIssues 返回的活跃工单及待补报项，不恢复历史工单。排阵 set_starter 逐项传 get_squad 同行的 player_name 和 player_id。"
        "报名确认 Unverified 先查 get_game_flow_state，比赛日再查 get_match_day_flow。仅在原授权内核对名单弹窗和编号后操作一次，禁止重复提交。"
        "用 allow_navigation=true 回读同赛事完整名单，与提交前后编号逐一比对。撤销按钮可能一直可用，不能仅凭勾选或按钮断言生效。"
        "比赛中按实际 get_live_match_state、get_game_flow_state 和赛后赛程核实参赛，禁止为验证而安排上场。"
        "强制伤退先查 get_match_day_flow 和 get_live_match_state。场上不足十一人时按 injuredPlayers 里 mustSubOff 的 ID 和战术槽位补位，不能按压缩后的行号换人。"
        "换人 PendingInGame 先查面板，InMatchTactics 打开时先核对草稿并用 close_panel 确认，勿先 resume。"
        "确认被伤员弹窗拒绝时，核对弹窗编号后应答，重读伤员、阵容、待生效和剩余名额，查原提案。结果不明禁止重发。"
        "球员对话仅 canEndTalk=true 时用 end_talk。若“结束聊天”是可用回复，用 respond_conversation "
        "传 action=reply、option_index=该项的 index、expected_conversation_key=最新的 conversationKey，核实 ConversationEnded 且 isActive=false。"
        "reply 已生效但对话仍开且 options 为空，先单独重读 get_active_conversation。已关就查流程，不再 end_talk。"
        "只有同一对话仍无选项且可结束才结束一次。若明确未提交并提示 No active conversation in FM27.，"
        "不重试，依次核对 get_game_flow_state 和 get_inbox(filter=must_respond)，确认同队同日 Daily、无对话、弹窗、阻塞和必回。"
        "leave_match 成功后先读 get_game_flow_state。若唯一阻塞为 MustRespondMessage，先查 get_inbox 的 must_respond 列表，"
        "列表空则查 alerts 的 unreadMessageItems，再按 message_id 读 message 详情。空列表不能证明邮件无动作，勿用 advance_game 试探。"
        "核对编号、标题、mustRespond 与可用动作后按原授权回复。进入发布会先读 get_active_conversation，逐题核对最新 conversationKey 串行回答，结束再读流程。"
        "在职接班读 ACADEMY.md、references/management-cycle.md，按交班现场用生涯技能 scripts/management.py 查到期项。"
        "首个安全 Daily 先核导师小组。无检查日、已满14个游戏日或人员变化，按 references/academy.md 查 --topic mentors、"
        "get_training(section=\"mentoring\")，亲自选人建组或调整，逐组核三人编号。合适保留、无合适组合说明依据，不交助教重排。"
        "训练与阵容每7天，定位球、队长、职员与董事会每30天复核。紧急变化提前办。按实读维护 STATE.json.management_checks 和带日期待办。"
        "在职先读 COACHING.md「位置深度与选人」并按 fm27-career-project 的 references/position-depth.md 用 scripts/review.py --topic depth。"
        "赛前按主阵用 --shape --xi --bench 逐槽核拟定首发和替补双阶段熟练度、伤停报名及兼任冲突，低熟练度先比替代。战术调整重排，训练按 --player 补具体职责，买卖外租前用 --position 查替代、--out 试算离队。"
        "新建战术用风格预设（如快速防反），心态（如积极进取）另设。有球和无球阵型分别选。向导因选项不可用返回 Rejected 且核实取消时，先读 get_tactics 核实空槽，再按本阶段选项决定。"
        "提交前换人或调位要按最终整套名单重算。理由中的熟练度按 proposed.lineup 同槽号、球员编号、位置的 fit 核对，不沿用旧人或另一侧的分值。排阵回读与试排不同按实际名单复算。"
        "18/15 是深度比较线，不强制换人。存档落后或未同步按原生回读核实。实际取舍在提案依据或交接中写位置、分值、替代和复查日，不为分析打断比赛。"
        "在职时，窗前、窗内和引援待办到期时先用 fm27-squad-planning 核实候选、回执、下次复查日，再推进。"
        "分开核对本队联赛主转会窗、临时短窗、杯赛报名与到队日。按本赛季联赛规则或完整通知核实主窗起止。"
        "世俱杯等赛事截止、邮件标题及开价按钮不可用均不能证明主窗关闭。日期待核时保留引援待办，"
        "最迟两个游戏日内复查。已获授权且游戏允许时继续考察、报价和谈判，先核在途交易，不能重复报价。"
        "外部候选在当前筛选页核对原名、永久 ID 和俱乐部后再行动。换筛选或翻页后先还原原条件和 offset，"
        "用 get_player_detail 及 get_scout_report 只读复核。别同时切其他球员或页面。已有回执不能换号重发。"
        "已核实菜单明确显示 agreed future transfer 且未提交续约时，按正常游戏限制记录，不重试续约。"
        "每轮最多完成一场比赛，无比赛最多七个游戏日。"
        f"本轮日常推进用 until_date，目标不得晚于 {cutoff}，"
        "每段核对实际日期与 targetReached，不重复发送已经过去的日期。玩家更早的停点优先。"
        "无业时推进前先查职位中心 vacancies，确认 rowsComplete 和空缺总数，按玩家求职要求处理。"
        "发现符合条件的空缺先核实并按授权行动，禁止批量申请。按本轮实际回读复核旧版缺陷记录。"
        "不续约与主动辞职是两项决定，不擅自扩展玩家授权。"
        "在安全停点调用 manage_save_game(operation=save) 并核对结果，随后用 list 和 get_game_flow_state "
        "回读正式文件、当日状态、球队和分支。按项目规则更新 STATE.json，保存 save_file、save_branch_key、"
        "game_date、last_confirmed_save 等信息。last_confirmed_save.saved_at_utc 原样复制 list 中当前正式文件的 lastModifiedUtc，"
        "保留全部小数位和时区，size_bytes 照录 sizeBytes。每轮将 STATE.json 顶层 dispatch 设置为字符串 continue"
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
    if "sync" in data and (
        data["sync"] is not True or data.get("probe") is not True or not notices
    ):
        raise ValueError
    if set(data) - {"notices", "sync"} != {
        "request",
        "source",
        "branch",
        "day",
        "probe",
    }:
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


def append_tickets(path, notices):
    # Fixed local file, validated receipt numbers only. Keep hand-written notes intact.
    import fcntl

    with os.fdopen(os.open(path, os.O_RDWR | os.O_APPEND | os.O_NOFOLLOW), "r+") as f:
        fcntl.flock(f, fcntl.LOCK_EX)
        if os.fstat(f.fileno()).st_size > 256 * 1024:
            raise ValueError
        old = f.read()
        for ticket in dict.fromkeys(notices):
            if ticket == "pending":
                if "待补报" not in old:
                    f.write("\n- 待补报，核对本轮原始回执。暂停执教。\n")
            elif TICKET_ID.fullmatch(ticket) and ticket not in old:
                f.write(
                    f"\n- **{ticket}** 助教站已核实工单，暂停执教。详见工具诊断。\n"
                )


TICKET_ID = re.compile("[a-f0-9]{10}")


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

    if data.get("sync"):
        if not db.execute(
            "SELECT 1 FROM session_admissions WHERE target_session_id=? AND request_id=? AND status='terminal'",
            (chat, data["request"]),
        ).fetchone():
            return "changed"
        append_tickets(Path("/opt/data/workspace/fm/BUGS.md"), data["notices"])
        return "synced"

    existing = verdict()
    if existing:
        return existing
    with outside_restart_wait():
        async with connect_gateway(max_size=64 * 1024 * 1024) as client:
            return await deliver(
                client,
                chat,
                data,
                verdict,
                verify_transport=(home / "plugins" / "fm27_dispatch_tools").is_dir(),
            )


# A direct HTTP probe can succeed long before this chat's own client wakes.
# Require the session's effective catalogue as well as the transport. A parked
# client can retain stale server metadata; gamepc only controls the desktop.
REQUIRED_FM_TOOLS = frozenset(
    "mcp__fm27__" + name
    for name in (
        "get_status",
        "get_game_flow_state",
        "set_autonomy_policy",
        "advance_game",
        "manage_save_game",
        "report_issue",
        "get_diagnostics_bundle",
    )
)


def game_tools_ready(view):
    info = view.get("info")
    if not isinstance(info, dict):
        return False
    servers = info.get("mcp_servers")
    catalog = info.get("tools")
    if not isinstance(servers, list) or not isinstance(catalog, dict):
        return False
    tools = catalog.get("mcp-fm27")
    return (
        isinstance(tools, list)
        and REQUIRED_FM_TOOLS.issubset(name for name in tools if isinstance(name, str))
        and any(
            isinstance(s, dict)
            and s.get("name") == "fm27"
            and s.get("connected") is True
            and s.get("status") == "connected"
            and not s.get("disabled")
            for s in servers
        )
    )


async def deliver(client, chat, data, verdict, *, verify_transport=True):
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

    async def check(view):
        if state := guard(view):
            return state
        if game_tools_ready(view):
            if not verify_transport:
                return None
            try:
                status = await client.rpc(
                    "plugin.fm27_dispatch_tools.check_connection",
                    session_id=chat,
                    source=data["source"],
                    repair=not data["probe"],
                    _timeout=8,
                )
            except (OSError, ValueError, RuntimeError, TimeoutError) as exc:
                print(
                    "FM27 transport check failed:", type(exc).__name__, file=sys.stderr
                )
                return verdict() or "tools"
            # Reconnecting invalidates the snapshot. Recheck the same queued
            # job, original chat and live file on the next dispatch tick.
            return verdict() or (None if status == "ready" else "tools")
        if not data["probe"]:
            # The wake is asynchronous. Even a successful reload needs a new
            # queue, live-save, idle and tool check on the next dispatch tick.
            try:
                await client.rpc(
                    "reload.mcp", session_id=chat, confirm=True, _timeout=15
                )
            except (OSError, ValueError, RuntimeError, TimeoutError) as exc:
                print("game tools unavailable:", type(exc).__name__, file=sys.stderr)
        return verdict() or "tools"

    before = await snapshot()
    if state := await check(before):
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
        if state := await check(fresh):
            return state
        if fresh["message_count"] != 0:
            return "context"
    try:
        await client.rpc(
            "prompt.submit",
            session_id=chat,
            submission_id=data["request"],
            text=prompt(
                data["day"], data["branch"], data.get("notices", ()), data["request"]
            ),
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
