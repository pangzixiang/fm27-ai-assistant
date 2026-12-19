"""Serialized Steam and FM27 controls for the paused career.

The dispatcher's advisory lock ensures a single worker. Only a fresh queued row
can enter run(). The send marker is durable before Windows-MCP is invoked. Never retry an ambiguous write.
"""

import logging
import re
import socket
import time
import uuid

from collector import MCP
from dispatch_proof import Blocked, current_file, ledger, require, stamp

LOG = logging.getLogger("fm27.game")
ACTIVATION = "FM27 正在等待 Denuvo 激活，请在游戏机上按提示完成。"
STATUS = """SELECT *,coalesce(seen_at>now()-interval '75 seconds',false) AS online,
            changed_at>now()-interval '24 seconds' AS fresh FROM game_control WHERE singleton"""
PROCESS = re.compile(r"[1-9][0-9]{0,9}-[1-9][0-9]{0,18}")
DESKTOP = "/run/fm27-career-relay/windows.sock"
NETWORK = (OSError, RuntimeError, KeyError, ValueError, TypeError, IndexError)


def remote(action, target=None):
    """The local Windows-MCP client accepts bounded data only. No bearer token in Docker."""
    if action in ("exit", "startup") or re.fullmatch(
        r"screen-(?:status|black|wake|stop|auto(?:1|3|5|10))", action
    ):
        require(bool(PROCESS.fullmatch(target or "")), "游戏进程无效。")
        line = f"{action} {target}"
    else:
        require(action in ("start", "status") and target is None, "游戏指令无效。")
        line = action
    try:
        with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as conn:
            conn.settimeout(8 if action in ("status", "startup") else 20)
            conn.connect(DESKTOP)
            conn.sendall(f"{line} {int(time.time()) + 18}\n".encode("ascii"))
            with conn.makefile("rb") as stream:
                data = stream.readline(64)
            if not data.endswith(b"\n") or data == b"error\n":
                raise OSError("No desktop receipt")
            reply = data[:-1].decode("ascii")
    except (OSError, UnicodeError) as e:
        raise Blocked(
            "Windows-MCP 未返回确认，请检查游戏机和 Windows 登录状态。"
        ) from e
    if action == "status":
        require(
            reply in ("off", "busy", "signedout") or PROCESS.fullmatch(reply),
            "无法确认游戏进程。",
        )
    elif action == "startup":
        require(
            re.fullmatch(
                r"unknown|changed|activation|unsupported-[1-9][0-9]{0,9}", reply
            ),
            "无法确认助教启动状态。",
        )
    elif action.startswith("screen-"):
        require(
            bool(
                re.fullmatch(
                    r"normal|changed|(?:black|other)(?:0|1|3|5|10)|waiting(?:1|3|5|10)",
                    reply,
                )
            ),
            "屏幕状态无效。",
        )
    else:
        require(reply == "sent", "游戏机状态已变化，未提交操作，请刷新核对。")
    return reply


def startup_hint(target):
    """Return only an observed startup problem for this specific instance."""
    try:
        result = remote("startup", target)
    except Blocked:
        return ""  # Older helpers cannot explain a failed connection.
    require(result != "changed", "游戏进程已变化，已停止等待。")
    if result.startswith("unsupported-"):
        build = result.removeprefix("unsupported-")
        return f"Steam 已启动 FM27，但助教尚未适配构建 {build}。请更新助教后再启动。"
    return ACTIVATION if result == "activation" else ""


def observe_desktop(conn, *, user_request=False):
    # Only a visible page can request an idle refresh. Recheck the cache to
    # collapse simultaneous tabs. Game actions always use a live observation.
    if user_request:
        row = conn.execute("""SELECT phase, seen_at>now()-interval '45 seconds' AS recent,
            (SELECT NOT enabled FROM dispatch_control WHERE singleton) AS paused
            FROM game_control WHERE singleton""").fetchone()
        if row["phase"] != "idle" or row["recent"]:
            return
    try:
        instance = remote("status")
    except Blocked:
        instance = "offline"
    # A process can outlive the launch timeout. Finish the probe before
    # publishing seen_at so the first fresh response includes the diagnosis.
    hint = None
    if user_request and row["paused"] and PROCESS.fullmatch(instance):
        try:
            hint = startup_hint(instance)
        except Blocked:
            return  # The process changed. Leave the cached observation stale.

    with conn.transaction():
        observed = conn.execute(
            """UPDATE game_control SET seen_at=now(),instance=%s,
            revision=revision+CASE WHEN instance<>%s AND phase='idle' THEN 1 ELSE 0 END,
            reason=CASE WHEN instance<>%s AND phase='idle' THEN '' ELSE reason END
            WHERE singleton RETURNING instance,revision,phase,reason""",
            (instance, instance, instance),
        ).fetchone()
        # Preserve recent action receipts and commands queued during the probe.
        if hint is not None and (hint or observed["reason"] == ACTIVATION):
            conn.execute(
                """UPDATE game_control SET reason=%s,changed_at=now()
                WHERE singleton AND phase='idle' AND revision=%s AND instance=%s
                AND (reason IN ('',%s) OR changed_at<=now()-interval '2 minutes')""",
                (hint, observed["revision"], instance, ACTIVATION),
            )
    return observed


def check_idle():
    with ledger() as db:
        require(
            not db.execute(
                "SELECT 1 FROM session_admissions WHERE status!='terminal' LIMIT 1"
            ).fetchone(),
            "Hermes 尚有未完成的操作，请在回合结束后重试。",
        )


def check_file(job, filename, status, flow, listing):
    require(
        all(
            x.get("isLoaded")
            and x.get("saveBranchKey") == job["branch"]
            and x.get("currentDate") == job["day"].isoformat()
            and x.get("clubName") == job["club"]
            for x in (status, flow)
        )
        and current_file(listing, filename) == job["save_stamp"],
        "当前游戏与最近核实的正式存档不一致，请先在游戏机上检查进度。",
    )


def verify_exit(client, job, filename, confirming=False):
    # Background archive reads can briefly own MCP. Wait for reads only.
    for _ in range(9):
        status = client.read("get_status")
        if status.get("activeProposalId") or not str(status.get("busyTool")).startswith(
            "get_"
        ):
            break
        time.sleep(0.25)
    require(
        not status.get("busyTool") and not status.get("activeProposalId"),
        "游戏正在执行其他操作。",
    )
    # A paused branch rejects respond_dialog even under supervised policy.
    # Check before opening a modal and again before attempting to answer it.
    if status.get("blockingIssueId") or status.get("gameplayPaused"):
        raise Blocked(
            "故障工单已暂停游戏操作，网页未确认退出。请在游戏机上检查弹窗。"
            if confirming
            else "故障工单已暂停游戏操作，网页未发送退出请求。请先处理工单或在游戏机上正常退出。"
        )
    flow = client.read("get_game_flow_state")["data"]
    require(
        not any(
            flow.get(k)
            for k in (
                "isDuringMatch",
                "isSaving",
                "isProcessing",
                "activeConversationType",
            )
        )
        and flow.get("stage") not in ("InMatch", "MatchDay"),
        "比赛、谈话、处理或存档中，请等游戏空闲后再退出。",
    )
    if status.get("isLoaded"):
        check_file(
            job,
            filename,
            status,
            flow,
            client.read("manage_save_game", {"operation": "list"})["data"],
        )
    else:
        require(
            status.get("isLoaded") is False
            and flow.get("isLoaded") is False
            and status.get("activeScreen") == "MainMenu"
            and flow.get("stage") == "MainMenu",
            "游戏尚未就绪。",
        )
    dialog = flow.get("activeDialog")
    if not confirming:
        require(not dialog, "游戏内已有弹窗，请先在游戏机上处理。")
    if confirming and dialog:
        return exit_args(dialog, main_menu=not status["isLoaded"])
    return None


def exit_args(dialog, *, main_menu=False):
    body = (
        "确定要退出《足球经理》吗?"
        if main_menu
        else "你确定要退出当前游戏并离开《足球经理》?"
    )
    require(
        dialog.get("isOpen")
        and dialog.get("dialogKey")
        and dialog.get("title") == "退出游戏?"
        and dialog.get("body") == body
        and dialog.get("buttons") == ["是", "否"]
        and dialog.get("primaryLabel") == "是",
        "出现了其他提示，请在游戏机上确认。不会自动放弃未保存的进度。",
    )
    return {
        "action": "button_label",
        "button_label": "是",
        "expected_title": dialog["title"],
        "expected_dialog_key": dialog["dialogKey"],
        "request_id": "exit-" + uuid.uuid4().hex,
    }


def supervised(client):
    client.read(
        "set_autonomy_policy",
        {"policy": "supervised", "auto_checkpoint_before_match": False},
    )


class Game:
    def __init__(self, worker, job, request):
        self.c, self.job, self.request = worker.conn, job, request
        self.url, self.filename = worker.url, worker.filename

    def poll(self):
        self.c.execute("UPDATE dispatch_control SET heartbeat=now() WHERE singleton")
        row = observe_desktop(self.c)
        require(
            row["instance"] not in ("offline", "signedout")
            and row["revision"] == self.request["revision"],
            "游戏机连接中断，请核对游戏状态。",
        )
        return row

    def message(self, text):
        self.c.execute("UPDATE game_control SET reason=%s WHERE singleton", (text,))

    def run(self):
        cmd = self.request
        launch = cmd["action"] == "start"
        require(
            cmd["phase"] == "queued" and cmd["fresh"],
            "上次请求已过期或中断，未重复执行，请核对游戏状态。",
        )
        require(
            cmd["online"]
            and cmd["target"] == cmd["instance"]
            and (cmd["target"] == "off" or PROCESS.fullmatch(cmd["target"]))
            and launch == (cmd["target"] == "off"),
            "游戏状态已变化，请刷新后重新确认。",
        )
        check_idle()
        client = MCP(self.url)
        if not launch:
            verify_exit(client, self.job, self.filename)
            check_idle()
        # The remote end checks the expected process in the interactive
        # session as well. Losing the desktop response must never replay the action.
        reason = "正在通过 Steam 启动 FM27…" if launch else "正在请求游戏正常退出…"
        result = self.c.execute(
            """UPDATE game_control SET phase='sent',changed_at=now(),reason=%s
               WHERE singleton AND target=instance AND phase='queued' AND revision=%s
               AND changed_at>now()-interval '24 seconds'""",
            (reason, cmd["revision"]),
        )
        require(result.rowcount == 1, "游戏状态已变化，未发送操作。")
        if launch:
            remote("start")
            return self.start()
        remote("exit", cmd["target"])
        return self.close(client)

    def start(self):
        target = None
        sent = False
        mismatches = 0
        next_check = 0
        activating = False
        deadline = time.monotonic() + 195
        while time.monotonic() < deadline:
            # Once the exact process is known, wait via MCP. Recheck Windows-MCP
            # before loading the save and before reporting success.
            if not target:
                instance = self.poll()["instance"]
                if PROCESS.fullmatch(instance):
                    target = instance
                    self.message("FM27 已启动，等待主菜单…")
            if target:
                self.c.execute(
                    "UPDATE dispatch_control SET heartbeat=now() WHERE singleton"
                )
                try:
                    client = MCP(self.url)
                    status = client.read("get_status")
                    if activating:
                        self.message("游戏已响应，等待主菜单…")
                        activating = False
                    if status.get("isLoaded") and status.get("canApplyWrites"):
                        # FM can publish isLoaded before binding the club, date
                        # and file. Never issue a second load while they settle.
                        try:
                            check_file(
                                self.job,
                                self.filename,
                                status,
                                client.read("get_game_flow_state")["data"],
                                client.read("manage_save_game", {"operation": "list"})[
                                    "data"
                                ],
                            )
                        except Blocked:
                            if not sent or mismatches >= 6:
                                raise
                            self.message("正在核对载入后的存档和球队…")
                            mismatches += 1
                            time.sleep(2)
                            continue
                        require(self.poll()["instance"] == target, "游戏进程已变化。")
                        return f"已载入 {self.job['club']} · {self.job['day']}，自动续接保持暂停。"
                    if (
                        not sent
                        and not status.get("isLoaded")
                        and status.get("activeScreen") == "MainMenu"
                    ):
                        data = client.read("manage_save_game", {"operation": "list"})[
                            "data"
                        ]
                        matches = [
                            s for s in data["saves"] if s["fileName"] == self.filename
                        ]
                        require(
                            not data.get("isSaveLoaded")
                            and len(matches) == 1
                            and stamp(matches[0]) == self.job["save_stamp"],
                            "FM27 已启动，正式存档与记录不一致，未自动载入。",
                        )
                        check_idle()
                        supervised(client)
                        require(self.poll()["instance"] == target, "游戏进程已变化。")
                        self.message("正在载入正式存档…")
                        sent = True  # A timeout must only lead to read-back, never a second load.
                        client.read(
                            "manage_save_game",
                            {
                                "operation": "load",
                                "save_name": self.filename.removesuffix(".fm"),
                            },
                        )
                except NETWORK:
                    # FM can stop responding after boot while showing the
                    # activation dialog. Never diagnose/retry a submitted load.
                    if not sent and not activating and time.monotonic() >= next_check:
                        hint = startup_hint(target)
                        next_check = time.monotonic() + 10
                        if hint == ACTIVATION:
                            activating = True
                            self.message(ACTIVATION + "仍在等待主菜单…")
                        elif hint:
                            raise Blocked(hint + "网页未发送读档请求。") from None
            time.sleep(2)
        if activating:
            raise Blocked(
                "FM27 曾提示 Denuvo 激活，等待游戏响应已超时。网页未发送读档请求，请在游戏机上检查。"
            )
        if not sent:
            raise Blocked(
                "未能确认游戏就绪，网页未发送读档请求。请检查 Steam 和 FM27 窗口。"
            )
        raise Blocked("读档请求已发送，但尚未确认载入。请核对游戏进度，不要重复读档。")

    def close(self, client):
        confirmed = False
        deadline = time.monotonic() + 40
        for _ in range(32):
            if time.monotonic() >= deadline:
                break
            time.sleep(1)
            instance = self.poll()["instance"]
            if instance == "off":
                return "FM27 已退出，自动续接保持暂停。"
            # During shutdown Windows may already have removed the executable
            # path. An ambiguous process is never a target for confirmation.
            if instance == "busy":
                continue
            require(instance == self.request["target"], "游戏进程已变化，已停止退出。")
            if confirmed:
                continue
            try:
                args = verify_exit(client, self.job, self.filename, confirming=True)
                if not args:
                    continue
                check_idle()
                supervised(client)
                require(self.poll()["instance"] == instance, "游戏进程已变化。")
                confirmed = True
                client.read("respond_dialog", args)
            except NETWORK:
                pass  # Normal quit tears down MCP, so rely on the desktop's process check.
        raise Blocked("未能确认退出，请在游戏机上检查窗口。未强制关闭。")


def handle(worker, job, mode, request):
    recheck = False
    try:
        require(
            not mode["enabled"] and job and job["phase"] not in ("running", "sending"),
            "请暂停自动续接并等待当前回合结束。",
        )
        reason = Game(worker, job, request).run()
    except Blocked as exc:
        recheck = True
        reason = str(exc)
    except Exception:
        recheck = True
        LOG.exception("Game control failed")
        reason = "未能确认游戏状态，请检查游戏机与助教连接。未重复执行操作。"
    # An uncertain result is resolved by a read, never a second write.
    if (
        recheck
        and request["phase"] == "queued"
        and worker.conn.execute(
            "SELECT phase FROM game_control WHERE singleton"
        ).fetchone()["phase"]
        == "sent"
    ):
        observe_desktop(worker.conn)
    worker.conn.execute(
        """UPDATE game_control SET phase='idle',action=NULL,target=NULL,
        reason=%s,changed_at=now(),revision=revision+1 WHERE singleton AND revision=%s""",
        (reason, request["revision"]),
    )
    LOG.info(
        "game action=%s revision=%s result=%s",
        request["action"],
        request["revision"],
        reason,
    )
