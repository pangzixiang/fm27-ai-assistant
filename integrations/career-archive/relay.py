"""One local, fixed-scope gateway call. No free text or session ID from the client."""

import asyncio
import datetime
import json
import os
import re
import sqlite3
import sys
from pathlib import Path

PROJECT_STATE = Path("/opt/data/workspace/fm/STATE.json")


def pending_interviews(day, branch):
    """Only item numbers may cross the session reset. The skill checks actual deadlines."""
    try:
        if (
            not PROJECT_STATE.is_file()
            or PROJECT_STATE.is_symlink()
            or PROJECT_STATE.stat().st_size > 4_000_000
        ):
            return ()
        state = json.loads(PROJECT_STATE.read_bytes())
    except (OSError, ValueError, RecursionError):
        return ()
    if (
        not isinstance(state, dict)
        or state.get("save_branch_key") != branch
        or state.get("game_date") != day
        or not isinstance(state.get("open_items"), list)
    ):
        return ()
    return tuple(
        i
        for i, item in enumerate(state["open_items"], 1)
        if isinstance(item, str)
        and (
            re.match(r"^\s*[\[【]面试(?:\s|[\]】])", item)
            or re.match(
                r"^\s*[\[【]管理[^\]】]*[\]】].*(?:主帅面试|执教面试|面试[（(][^）)]+[）)]已答).*待回复",
                item,
            )
        )
    )


def prompt(day, branch, notices=(), request=None, *, interviews=()):
    notice = ""
    if notices:
        notice = (
            "上一轮助教站工单记录 "
            + "、".join(notices)
            + "。用 get_diagnostics_bundle(include_issues=true) 核对编号，告知玩家并同步未解决项。"
            "pending 表示回执待核实，核实前不能说已报。已复验修复的不要重新登记。"
        )
    scope = (
        "本轮首个 FM27 调用必须单独只读 get_status，核实已载入正式档、球队、交班日期和无阻塞。"
        "连接过期只允许原生客户端恢复只读查询，禁止并行设置授权。"
        f'核实后再按原授权 set_autonomy_policy，保持赛前备份设置，传 request_scope="{request[-32:]}"，核对回执 requestScope。'
        "成功后单独调用 get_status 核 requestScope、policyRevision、自治模式和备份一致。首次未核准就停手。"
        "本轮已核准后，若只读重连或直接操作在提交前明确被 Assisted mode 拒绝，先停写。"
        "仅当 get_status 显示 assisted、policyRevision=0、requestScope 为空，复核 stateEpoch、分支、球队、当前日期、流程和目标未变，"
        "无暂停、故障和未决操作，才可按本轮原范围、模式和备份恢复授权，整轮最多两次。每次单独设置并单独回读，若回读又是新连接先重新核实。"
        "成功后重读现场再决策，不重放写入。原号结果不明、提案待核、保存被拒、范围冲突或超限立即停手报告，禁止反复设置或尝试保存。"
        if request
        else "在同一连接先单独只读 get_status，核实后按原授权设置并回读自治模式和备份。"
    )
    today = datetime.date.fromisoformat(day)
    cutoff = today + datetime.timedelta(days=7)
    follow_up = ""
    if interviews:
        numbers = "、".join(f"#{i}" for i in interviews[:20])
        follow_up = (
            f"交班有主帅面试待办（open_items {numbers}），先按日历逐家核，旧格式立即核。"
            f"首段推进最迟到 {today + datetime.timedelta(days=3)}，更早的复查日优先。"
            "未决项到日先复查再推进，同轮跨过多个复查日须分段。交班逐家报告证据、结果或下次日期。\n"
        )
    return (
        f"【FM27 助教站续接】正式分支 {branch}，交班游戏日 {day}。新上下文继续同一生涯。只用文字和原生工具，不截图、不读图。\n"
        "接班先加载 fm27-career-project，读 GOALS.md、STATE.json、BRAIN.md、BUGS.md。玩家插话先回应调整，同轮继续。"
        "长期新要求写 GOALS.md 并更新冲突旧条款，待办和结果写 STATE.json。明确暂停或停止立即遵从，记 dispatch=pause。\n"
        f"{scope}随后 get_game_flow_state 核实分支、日期、球队及阶段。{notice}\n"
        "每项新写入递增短 request_id（最多63个 ASCII 字符），propose_batch 仅最外层传，子项禁传。操作前读对应技能，一次只做同一决策。"
        "写入、原号查询、弹窗和现场核验连续串行，不插无关工具。Processing/Queued 用 check_proposal(timeout_seconds=25) 查原号。"
        "原 proposal_id 和 request_id 二选一，跨轮用完整 requestId。Busy 中的提案号属于阻塞者。等待到时仍在处理不算失败。"
        "传输超时先停写，重连核分支、授权和自己的原号。按 recovery 有限只读核实，无新证据不循环。cached、journal 是旧记录，readbackUnsupported 时转查游戏。"
        "PartialStopped 逐步核已提交、待核和未执行，不自动补交。明确未提交的参数问题、正常拒绝先查依据。审批被拒、超时或未确认立即停手报告。\n"
        "直接写入即使无提案号也保留原请求。submitted=true 且 Unverified 先停写。推进核日期和阻塞，球探核本人任务或邮件，谈话核原题与进展，邮件核原编号及动作或设置。"
        "勿为清空普通未读反复改每月发送频率。结果无法核实不得继续交班。"
        "确认工具故障、必要字段持续缺失、错人、卡死或回执矛盾立即停手。先在原聊天说「【工具故障】工具名 具体异常」，逐项 report_issue，传 tool_name 和稳定 issue_key。"
        "禁止与游戏写入并行。仅可暂停比赛、查原回执、上报和安全保存。核 ok=true 和 issueId，告知玩家，BUGS.md 仅同步活跃单及待补报，勿复活历史单。"
        "故障、结果未知、授权冲突、审批受阻或需玩家决定时写 dispatch=pause 和 dispatch_reason，报告结束，禁止绕行。\n"
        "弹窗仅按当前 activeDialog 的标题、正文、按钮和 dialogKey 回答，传 expected_dialog_key 和 expected_title。无弹窗不点击，initialReadbackAfter 是历史记录。Stale 或冲突先重读核实，勿换号重发。"
        "解约可能已自动确认。PendingInGame 先查 get_game_flow_state，再按原号核实离队与自由身，勿重发或依据旧标题点确认。"
        "先处理比赛、弹窗、会谈和必回。get_tactics 概览用 section=overview，scope 仅 team/players/all。"
        "提交名单或关闭「阵容选择」后先读 get_match_day_flow。加载或 KickoffTransition 用 wait_for_state_change(until=match_ready) 带 expected_save_branch 等待再读。讲话、入场按可用动作 proceed_stage。"
        "仅无弹窗、phase=KickOffReady 且 availableFlowActions 含 kick_off 才开球。MatchHandover 先核分支、场次和阶段再决策，勿盲目重发。FirstHalf 已开球。"
        "换人核 mustSubOff 的 ID 和战术槽位。换人 PendingInGame 先查面板。战术面板打开须单独用 close_panel 确认，勿先 resume，也勿用 proceed_stage 或 resume_first 代关。"
        "核已生效、剩余名额和原请求，查原提案。结果不明禁止重发。等待返回 match_changed 先串行核对 get_game_flow_state 的场次与阶段。leave_match 成功后先读 get_game_flow_state。"
        "必回查 must_respond 列表，列表空则查 alerts 的 unreadMessageItems，按 message_id 读 message 详情，勿用 advance_game 试探。"
        "合同谈判 NeedAction 但列表空，先无筛选查 contract_negotiation。核实没有在谈、弹窗或对话后 navigate_to_screen(screen=inbox)，等 pageReady 再查必回和 all。"
        "建议约定是承诺协商，用 set_promises 后重读本人和阶段，勿走 respond_conversation。无工资年限勿提交，只有 ReadyToFinalize 核全条款才 finalize。"
        "发布会逐题核对最新 conversationKey 串行回答，结束再读流程。对话仅 canEndTalk=true 时用 end_talk。"
        "respond_conversation 返回 submitted=true 且 Unverified，立即停写。即使态度、对话编号和选项序号都变，也禁止换号重答或改选，勿结束对话。"
        "依次单独读 get_active_conversation 和 get_screen_snapshot(section=text,limit=60)，再按原请求 report_issue 并暂停。旧版追问五步仅供历史审计。"
        "可用回复“结束聊天”走 action=reply 和原 option_index，核 ConversationEnded。options 为空，先单独重读 get_active_conversation，已关就查流程，不再 end_talk。"
        "明确未提交并提示 No active conversation in FM27. 时不重试，依次核对 get_game_flow_state 和 get_inbox(filter=must_respond)。\n"
        "在职和无业接班都读 references/management-cycle.md，用 scripts/management.py 核到期。"
        "主帅面试先复盘拒信明示原因，按实际选项逐题答，重视稳定性、实绩、反思与可兑现的目标。"
        "联赛期望可行就沿用董事会原目标，勿主动加码。全是夺冠项时优先只表达信心、不改预期的选项。逐家记【面试 YYYY-MM-DD】。"
        "首个安全 Daily 处理 interviewItems，每次复查都查收件箱 all 和 tasks、job_centre 的 vacancies 和 security，缺行不判落选。"
        "未决每 3 个游戏日复查，推进不越过 interviewNextDay，新面试从当日算。有聘约先核条款和授权。\n"
        f"{follow_up}"
        "在职接班读 ACADEMY.md。首个安全 Daily 核导师小组。"
        '缺检查日、满14个游戏日或人员变化时按 references/academy.md 查 --topic mentors、get_training(section="mentoring")。'
        "亲自选人建组或调整，逐组核三人编号。合适就保留，无合适组合说明依据，不交助教重排。训练和阵容7天，定位球、队长、职员及董事会30天复核。变化提前办，按实读更新 management_checks 和带日期待办。\n"
        "在职读 COACHING.md，按 references/position-depth.md 查 scripts/review.py --topic depth。赛前 --shape --xi --bench 核双阶段熟练度、伤停报名和兼任冲突，"
        "调位按最终整套名单重算，按 proposed.lineup 逐槽核人、位置及 fit。首发传同行 player_name 和 player_id。训练用 --player 核职责，专项按原选项。\n"
        "报名按 fm27-mcp-use 操作，编辑与确认都带 expected_competition，同份名单只提交一次。先核 registrationItems、同赛事必回、截止日和近期比赛。转会关窗不等于报名截止。"
        "人员变化后重读全表，每次显式传 allow_navigation=true。已选不证明报名或资格，年龄豁免按赛事基准日核。"
        "尚未提交时，首读任一草稿标志为真或缺失，可延期就只读并留带日期的【报名】待办，勿改、撤或提交。只有同赛事必回、实际报名截止或临赛确需，且无待核提交时，核原回执、全表和授权后才可办理。\n"
        "报名提交后先核弹窗，答完先在原页读全表，已回收件箱就直接用 allow_navigation=true 读同赛事完整名单。欧冠锁定后可收起增补与替换限额，核其余规则、剩余名额和指定变更。"
        "旧页仍有草稿时勿重交。仅在无阻断的日常阶段按顺序复查一次，去 portal、查流程、重读名单、再查流程。勿以人数相同、离页重开或必回清零当成功。同日逐人核编号与勾选，须 hasMadeChanges=false 且 hasUnconfirmedChanges=false。"
        "提交后仍不明立即报障停手，保留原号，单独 report_issue 并写 dispatch=pause，不得以待办代替暂停。禁止 advance_game、比赛或改名单，即使后来出现必回也不得改点邮件「确定选择」。\n"
        "在职窗前、窗内及引援到期用 fm27-squad-planning，离队前用 --out 查替代。分开核本队联赛主转会窗、临时短窗、杯赛报名与到队日。"
        "杯赛截止、邮件标题或按钮禁用不能证明主窗关闭。日期待核保留引援待办，两日内复查。先核在途交易，不能重复报价。"
        "每次回应报价后重读列表。合同核本人、阶段、条款和原回执，已有弹窗先核流程，未提交或仅开谈不能当作已报价。外部候选先还原原筛选和页码，按编号、全名、俱乐部核本人及报告。无业先查 vacancies 及 rowsComplete，按要求逐项求职，不批量申请。不续约不等于辞职。\n"
        f"每轮最多一场比赛，无比赛最多七个游戏日。until_date 目标不晚于 {cutoff}，以玩家停点、真实截止及复查日中最早者为准。核实际日期和 targetReached，不重发已过日期。\n"
        "安全停点先用 get_status 复核本轮授权，再用 manage_save_game(operation=save) 正式保存，list 和 get_game_flow_state 复核。用原生文件工具更新并回读 STATE.json，"
        "核 save_file、save_branch_key、game_date，last_confirmed_save.saved_at_utc 照录当前正式档 lastModifiedUtc 全部小数和时区，size_bytes 照录 sizeBytes。"
        "顶层 dispatch 写 continue（继续）、pause（暂停）或 done（最终目标达成），简记 dispatch_reason。换队记录前后球队及分支。汇报进度，交助教站续接，勿自行新建任务或写独立交接标记。"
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
                data["day"],
                data["branch"],
                data.get("notices", ()),
                data["request"],
                interviews=pending_interviews(data["day"], data["branch"]),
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
