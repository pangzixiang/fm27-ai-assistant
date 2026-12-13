"""Serialized Steam and FM27 controls for the paused career.

The dispatcher's advisory lock ensures a single worker. Only a fresh queued row
can enter run(). On restart, an interrupted offer/claim is never reissued.
"""

import logging
import time
import uuid

from collector import MCP
from dispatch_proof import Blocked, current_file, ledger, require, stamp

LOG = logging.getLogger("fm27.desktop")
STATUS = """SELECT *,seen_at>now()-interval '18 seconds' AS online,
            changed_at>now()-interval '24 seconds' AS fresh FROM game_control WHERE singleton"""
NETWORK = (OSError, RuntimeError, KeyError, ValueError, TypeError, IndexError)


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
    status = client.read("get_status")
    require(
        not status.get("busyTool") and not status.get("activeProposalId"),
        "游戏正在执行其他操作。",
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
            not flow.get("isLoaded") and status.get("activeScreen") == "MainMenu",
            "游戏尚未就绪。",
        )
    dialog = flow.get("activeDialog")
    if not confirming:
        require(not dialog, "游戏内已有弹窗，请先在游戏机上处理。")
    return dialog


def exit_args(dialog):
    require(
        dialog.get("isOpen")
        and dialog.get("dialogKey")
        and dialog.get("title") == "退出游戏?"
        and dialog.get("body") == "你确定要退出当前游戏并离开《足球经理》?"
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
        row = self.c.execute(STATUS).fetchone()
        require(
            row["online"] and row["revision"] == self.request["revision"],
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
            and cmd["target"] != "busy"
            and launch == (cmd["target"] == "off"),
            "游戏状态已变化，请刷新后重新确认。",
        )
        check_idle()
        client = MCP(self.url)
        if not launch:
            verify_exit(client, self.job, self.filename)
            check_idle()
        # The target and short expiry also apply to a delayed desktop poll.
        reason = "正在通过 Steam 启动 FM27…" if launch else "正在请求游戏正常退出…"
        result = self.c.execute(
            """UPDATE game_control SET phase='offered',changed_at=now(),reason=%s
          WHERE singleton AND target=instance AND phase='queued' AND seen_at>now()-interval '18 seconds'
          AND changed_at>now()-interval '24 seconds'""",
            (reason,),
        )
        require(result.rowcount == 1, "游戏状态已变化，未发送操作。")
        for _ in range(14):
            time.sleep(1)
            row = self.poll()
            if row["phase"] == "sent":
                if launch:
                    return self.start()
                return self.close(client)
        raise Blocked("游戏机未及时接收操作，请核对游戏状态。")

    def start(self):
        target = None
        sent = False
        deadline = time.monotonic() + 195
        while time.monotonic() < deadline:
            row = self.poll()
            if not target and row["instance"] not in ("off", "busy"):
                target = row["instance"]
                self.message("FM27 已启动，等待主菜单…")
            if target:
                require(row["instance"] == target, "游戏进程已变化，已停止载入。")
                try:
                    client = MCP(self.url)
                    status = client.read("get_status")
                    if status.get("isLoaded") and status.get("canApplyWrites"):
                        check_file(
                            self.job,
                            self.filename,
                            status,
                            client.read("get_game_flow_state")["data"],
                            client.read("manage_save_game", {"operation": "list"})[
                                "data"
                            ],
                        )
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
                    pass  # Steam, the companion and the game bindings become ready separately.
            time.sleep(2)
        raise Blocked("未能确认正式存档载入，请在游戏机上检查 Steam 或游戏窗口。")

    def close(self, client):
        confirmed = False
        for _ in range(32):
            time.sleep(1)
            instance = self.poll()["instance"]
            if instance == "off":
                return "FM27 已退出，自动续接保持暂停。"
            require(instance == self.request["target"], "游戏进程已变化，已停止退出。")
            if confirmed:
                continue
            try:
                dialog = verify_exit(client, self.job, self.filename, confirming=True)
                if not dialog:
                    continue
                args = exit_args(dialog)
                check_idle()
                supervised(client)
                require(self.poll()["instance"] == instance, "游戏进程已变化。")
                confirmed = True
                client.read("respond_dialog", args)
            except NETWORK:
                pass  # Normal quit tears down MCP, so rely on the desktop's process check.
        raise Blocked("未能确认退出，请在游戏机上检查窗口。未强制关闭。")


def handle(worker, job, mode, request):
    try:
        require(
            not mode["enabled"] and job and job["phase"] not in ("running", "sending"),
            "请暂停自动续接并等待当前回合结束。",
        )
        reason = Game(worker, job, request).run()
    except Blocked as exc:
        reason = str(exc)
    except Exception:
        LOG.exception("Game control failed")
        reason = "未能确认游戏状态，请检查游戏机与助教连接。未重复执行操作。"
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
