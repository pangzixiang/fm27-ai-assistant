"""Postgres owns continuation. Hermes executes one bounded turn per durable request ID."""

import argparse
import datetime as dt
import json
import logging
import os
import socket
import sqlite3
import threading
import uuid

import psycopg
from psycopg.rows import dict_row

import game
import screen
from dispatch_issues import (
    active_notices,
    file_missing,
    missing,
    previous_notices,
    report_receipts,
    round_messages,
)
from dispatch_proof import (
    INTERRUPTED,
    Blocked,
    Waiting,
    continued_turns,
    idle,
    latest,
    ledger,
    observe,
    receipts,
    require,
    require_depth,
    verify_continued_writes,
    verify_round,
)
from dispatch_writes import verify_completed_writes

LOG = logging.getLogger("fm27.dispatch")
LOCK = 272702


def send(job, probe=False):
    payload = {
        "request": job["request_id"],
        "source": job["source_seq"],
        "probe": probe,
        "branch": job["branch"],
        "day": job["day"].isoformat(),
    }
    if job.get("notices"):
        payload["notices"] = job["notices"]
    return exchange(payload)


def exchange(payload):
    with socket.socket(socket.AF_UNIX, socket.SOCK_STREAM) as s:
        s.settimeout(43)
        s.connect("/run/fm27-career-relay/submit.sock")
        s.sendall((json.dumps(payload) + "\n").encode())
        s.shutdown(socket.SHUT_WR)
        with s.makefile("rb") as stream:
            return stream.readline(128).strip().decode()


def current(conn):
    return conn.execute(
        "SELECT * FROM dispatch_jobs ORDER BY id DESC LIMIT 1"
    ).fetchone()


def control(conn):
    return conn.execute(
        "SELECT * FROM dispatch_control WHERE singleton FOR UPDATE"
    ).fetchone()


def event(conn, job, kind, reason):
    conn.execute(
        "INSERT INTO dispatch_events(job,kind,reason) VALUES(%s,%s,%s)",
        (job["id"], kind, reason),
    )
    LOG.info("job=%s phase=%s", job["id"], kind)


def update(conn, job, phase, reason, row=None):
    if (
        job["phase"] == phase
        and job["reason"] == reason
        and (not row or job["generation"] == row["generation"])
    ):
        return
    conn.execute(
        """UPDATE dispatch_jobs SET phase=%s,reason=%s,updated_at=now(),
        admission_id=coalesce(%s,admission_id),generation=coalesce(%s,generation) WHERE id=%s""",
        (
            phase,
            reason,
            row["admission_id"] if row else None,
            row["generation"] if row else None,
            job["id"],
        ),
    )
    event(conn, job, phase, reason)
    conn.execute("UPDATE dispatch_control SET revision=revision+1 WHERE singleton")


def enqueue(conn, source, live, reason):
    job = conn.execute(
        """INSERT INTO dispatch_jobs(request_id,source_seq,branch,day,club,save_stamp,last_match,phase,reason)
        VALUES(%s,%s,%s,%s,%s,%s,%s,'queued',%s) RETURNING *""",
        (
            "fm27-site-" + uuid.uuid4().hex,
            source,
            live["branch"],
            live["day"],
            live["club"],
            live["save_stamp"],
            live["last_match"],
            reason,
        ),
    ).fetchone()
    event(conn, job, "queued", reason)
    return job


def stop(conn, job, phase, reason, row=None):
    with conn.transaction():
        control(conn)
        update(conn, job, phase, reason, row)
        conn.execute("UPDATE dispatch_control SET enabled=false WHERE singleton")


class Dispatcher:
    def __init__(self, conn):
        self.conn = conn
        self.chat = os.environ["FM27_CHAT"]
        self.filename = os.environ["FM27_SAVE_NAME"]
        self.url = os.environ["FM27_MCP_URL"]
        self.prefix = os.environ["FM27_BRANCH_PREFIX"]

    def live(self):
        try:
            return observe(self.url, self.prefix, self.filename)
        except (OSError, RuntimeError, TimeoutError) as e:
            raise Waiting("游戏或 MCP 暂不可用，恢复连接后会自动重查。") from e

    def seed(self, source, start_day, start_branch, start_club):
        """One-time supervised import of an already saved turn. No prompt is submitted."""
        live, _ = self.live()
        with ledger() as db:
            cursor, _ = idle(db, self.chat, source)
            require(cursor == source, "导入前原会话有更新，请核对来源回合。")
            row = latest(db, self.chat)
            old = {
                "day": dt.date.fromisoformat(start_day),
                "branch": start_branch,
                "club": start_club,
                "save_stamp": "",
                "last_match": live["last_match"],
            }
            verify_round(old, live, receipts(db, row), self.filename)
        with self.conn.transaction():
            mode = control(self.conn)
            require(
                not mode["enabled"] and not current(self.conn),
                "队列已有记录，跳过导入。",
            )
            return enqueue(
                self.conn, source, live, "已核实正式存档和本轮保存回执，等待恢复。"
            )

    def pause_issues(self, job, row, reports):
        if not reports:
            return ""
        reason = "已暂停执教。" + "、".join(dict.fromkeys(r for _, r in reports))
        # A terminal recheck must not copy an old report back into the active
        # list after maintenance. Keep the original stop and its event history.
        historical = job["phase"] == "blocked" and row["outcome"] == "completed"
        with self.conn.transaction():
            control(self.conn)
            for kind, detail in reports:
                if not self.conn.execute(
                    "SELECT 1 FROM dispatch_events WHERE job=%s AND kind=%s AND reason=%s",
                    (job["id"], kind, detail),
                ).fetchone():
                    event(self.conn, job, kind, detail)
                    historical = False
                if kind != "issue":
                    historical = False
            if historical:
                return "原任务曾上报工单。核对本轮存档后仍保持暂停，请确认后恢复。"
            self.conn.execute(
                "UPDATE dispatch_control SET enabled=false WHERE singleton"
            )
            update(self.conn, current(self.conn), "running", reason[:480], row)
        if row["status"] == "terminal":
            notices = list(
                dict.fromkeys(
                    r.split()[-1] if kind == "issue" else "pending"
                    for kind, r in reports
                )
            )
            try:
                for i in range(0, len(notices), 20):
                    result = exchange(
                        {
                            "request": job["request_id"],
                            "branch": job["branch"],
                            "source": job["source_seq"],
                            "day": job["day"].isoformat(),
                            "sync": True,
                            "probe": True,
                            "notices": notices[i : i + 20],
                        }
                    )
                    if result != "synced":
                        raise OSError
            except OSError:
                event(
                    self.conn, job, "issue_pending", "BUGS.md 同步失败，请按工单核对。"
                )
        return reason[:480]

    def reconcile_issues(self, job, row):
        # Independent of save proof. Only file diagnostics, never infer dispatch from chat.
        try:
            with ledger() as db:
                reports = report_receipts(db, row)
                problems = missing(
                    round_messages(db, row),
                    request=job["request_id"],
                    branch=job["branch"],
                )
            reports.extend(file_missing(self.url, job, problems))
            return self.pause_issues(job, row, reports)
        except (
            Blocked,
            sqlite3.Error,
            ValueError,
            TypeError,
            KeyError,
            AttributeError,
            IndexError,
        ) as exc:
            LOG.warning("Could not verify issue receipts: %s", type(exc).__name__)
            return self.pause_issues(
                job, row, [("issue_pending", "无法核对本轮工单回执，请在原会话复核。")]
            )

    def continued_evidence(self, job, row):
        require(
            row["outcome"] in INTERRUPTED
            and row["admission_id"] == job["admission_id"]
            and row["generation"] == job["generation"],
            "原回合状态或编号不符，未重发游戏操作。",
        )
        with ledger() as db:
            turns = continued_turns(db, self.chat, row)
            segments, evidence = [], []
            for part, boundaries in turns:
                messages = list(round_messages(db, part))
                if part["seq"] != row["seq"]:
                    require(
                        not report_receipts(db, part)
                        and not missing(
                            messages, request=job["request_id"], branch=job["branch"]
                        ),
                        "继续回合有故障回执，请先核实工单。",
                    )
                segments.append(messages)
                evidence.extend(receipts(db, row, boundaries, continued_by=part))
            verify_continued_writes(
                segments, job["request_id"], job["branch"], self.filename
            )
            return turns[-1][0]["seq"], evidence

    def finish(self, job, row, fault=""):
        recovered = row["outcome"] != "completed"
        if recovered:
            require(not fault, "原回合有故障回执，请先核实工单。")
            cursor, evidence = self.continued_evidence(job, row)
        live, snap = self.live()
        if recovered:
            # A player may have spoken or started another action during the live RPCs.
            with ledger() as db:
                if latest(db, self.chat)["seq"] != cursor:
                    raise Waiting("核对期间收到新消息，等待原会话收尾后复核。")
                idle(db, self.chat, cursor)
            require(
                not live.get("blocking_issue")
                and not live.get("active_proposal")
                and not live.get("gameplay_paused")
                and live["branch"] == job["branch"]
                and live["club"] == job["club"],
                "原存档仍有待处理操作、故障或任职变化，未恢复续接。",
            )
        decision = snap.get("dispatch")
        if isinstance(decision, dict):
            decision = decision.get("decision")
        reason = str(snap.get("dispatch_reason") or "")[:240].strip()
        if fault:
            decision, reason = "pause", fault
        require(
            decision in ("continue", "pause", "done"),
            "本轮未记录继续或停止决定，请在原会话核实。",
        )
        # A stop without progress is legitimate (approval, user boundary, etc.).
        # Never manufacture a runnable successor without save evidence.
        try:
            if not recovered:
                with ledger() as db:
                    cursor, boundaries = idle(db, self.chat, row["seq"])
                    evidence = list(receipts(db, row, boundaries))
                    verify_completed_writes(
                        round_messages(db, row),
                        job["request_id"],
                        job["branch"],
                        live["branch"],
                    )
            changed = verify_round(job, live, evidence, self.filename)
        except Blocked as exc:
            if decision in ("pause", "done") and reason:
                raise Blocked(f"{reason} {exc}") from exc
            raise
        note = (
            "任职已变化，已核对同一正式存档。"
            if changed
            else "已核对本轮进度和正式存档。"
        )
        with self.conn.transaction():
            mode = control(self.conn)
            if recovered:
                if not mode["enabled"]:
                    raise Waiting("核对期间已暂停，未发放新任务。")
                note = f"已核实原回合 {row['seq']} 至玩家继续回合 {cursor} 的操作与最新正式存档。"
            if decision == "done":
                stop(self.conn, job, "done", reason or "本次目标已完成。", row)
                return
            update(self.conn, job, "finished", note, row)
            if decision == "pause":
                self.conn.execute(
                    "UPDATE dispatch_control SET enabled=false WHERE singleton"
                )
            enqueue(
                self.conn,
                cursor,
                live,
                reason
                or ("原会话已暂停。" if decision == "pause" else "等待下一轮分发。"),
            )

    def tick(self):
        c = self.conn
        with c.transaction():
            mode = control(c)
            c.execute("UPDATE dispatch_control SET heartbeat=now() WHERE singleton")
            job = current(c)
            request = c.execute(game.STATUS).fetchone()
        if request["action"]:
            game.handle(self, job, mode, request)
            return
        if (
            not job
            or job["phase"] in ("finished", "done")
            or (job["phase"] == "blocked" and not mode["enabled"])
        ):
            return
        try:
            self.reconcile(job, mode)
        except (Waiting, sqlite3.Error, OSError) as e:
            reason = (
                str(e)
                if isinstance(e, Waiting)
                else "暂时无法读取原会话或项目，稍后自动重查。"
            )
            with c.transaction():
                control(c)
                update(c, current(c), "waiting", reason)
        except Blocked as e:
            stop(c, job, "blocked", str(e))
        except (KeyError, ValueError, TypeError, IndexError, AttributeError) as e:
            LOG.warning("Proof incomplete: %s", type(e).__name__)
            stop(c, job, "blocked", "回执或快照不完整，请在原会话核实。")

    def reconcile(self, job, mode):
        c = self.conn
        with ledger() as db:
            row = db.execute(
                """SELECT seq,status,outcome,admission_id,generation,request_id FROM session_admissions
                WHERE target_session_id=? AND request_id=?""",
                (self.chat, job["request_id"]),
            ).fetchone()
            if not row:
                require(
                    not job["admission_id"] and job["phase"] != "running",
                    "已接收的任务缺少回执，已停止重发。",
                )
                if not mode["enabled"]:
                    return
                cursor, _ = idle(db, self.chat, job["source_seq"])
        if row:
            if job["admission_id"]:
                require(
                    row["admission_id"] == job["admission_id"]
                    and row["generation"] == job["generation"],
                    "任务准入或代次已变化，未对其他回合结算。",
                )
            if not job["admission_id"]:
                with c.transaction():
                    control(c)
                    update(c, job, "sending", "原会话已接收分发任务。", row)
                    job = current(c)
            require(row["status"] != "unknown", "Hermes 回合结果未知，已停止重发。")
            if row["status"] == "terminal":
                if row["outcome"] in INTERRUPTED:
                    # Keep auto-dispatch armed while waiting for a player continuation.
                    # Never submit on the player's behalf or switch a paused queue on.
                    if not mode["enabled"]:
                        raise Waiting("自动续接已暂停。恢复后将核对原会话进度。")
                    with ledger() as db:
                        newest = latest(db, self.chat)
                        if (
                            newest["seq"] != row["seq"]
                            and newest["status"] == "started"
                        ):
                            reports = report_receipts(db, newest)
                            if reports:
                                self.pause_issues(job, row, reports)
                                return
                if job["phase"] == "blocked" and row["outcome"] == "completed":
                    # Only reconcile this turn after ruling out a newer game
                    # write. Never replay its ticket sync over a manual handoff.
                    with ledger() as db:
                        try:
                            idle(db, self.chat, row["seq"])
                        except Waiting as exc:
                            raise Blocked(
                                "原会话仍在执行，请等它交班后再核对。"
                            ) from exc
                fault = self.reconcile_issues(job, row)
                try:
                    self.finish(job, row, fault)
                except (Blocked, Waiting) as exc:
                    if fault:
                        raise Blocked(f"{fault} {exc}") from exc
                    raise
            else:
                running = row["status"] == "started"
                if running:
                    with ledger() as db:
                        reports = report_receipts(db, row)
                    if self.pause_issues(job, row, reports):
                        return
                with c.transaction():
                    control(c)
                    update(
                        c,
                        job,
                        "running" if running else "sending",
                        "Hermes 正在执行本轮，结束后将核对存档。"
                        if running
                        else "Hermes 已接收，正在等候执行。",
                        row,
                    )
            return
        live, snap = self.live()
        require(
            not live.get("blocking_issue"),
            f"活跃故障工单 {live.get('blocking_issue')}，暂停执教。",
        )
        require(
            all(live[k] == job[k] for k in ("branch", "day", "club", "save_stamp")),
            "分发前实机与已核实的存档不一致，未启动游戏操作。",
        )
        # Commit the outbox entry before the RPC. A crash uses this same request ID
        # and the gateway's durable (principal, chat, submission_id) deduplication.
        with c.transaction():
            if not control(c)["enabled"]:
                return
            if cursor != job["source_seq"]:
                # Rebind only after live file verification. Keep both the durable
                # job number and request ID across a race with a chat submission.
                c.execute(
                    "UPDATE dispatch_jobs SET source_seq=%s WHERE id=%s",
                    (cursor, job["id"]),
                )
                job = current(c)
                if snap.get("dispatch") in ("pause", "done"):
                    phase = "done" if snap["dispatch"] == "done" else "queued"
                    stop(
                        c,
                        job,
                        phase,
                        str(snap.get("dispatch_reason") or "已按玩家要求暂停。")[:240],
                    )
                    return
            c.execute("SELECT pg_advisory_xact_lock(272701)")
            edit = c.execute(
                "SELECT status FROM goal_edits ORDER BY id DESC LIMIT 1"
            ).fetchone()
            if edit and edit["status"] == "pending":
                raise Waiting("正在同步网页上的执教目标，稍后自动重查。")
            require(
                not edit or edit["status"] != "conflict",
                "执教目标同步有冲突，请在目标页核实。",
            )
            require_depth(c, job, self.filename)
            if job["phase"] != "waiting" or not job["reason"].startswith(
                ("等待网关回执", "等待 Hermes 恢复 FM27 游戏工具")
            ):
                update(c, job, "sending", "正在向原会话提交任务。")
        try:
            notices = active_notices(self.url, job["branch"], previous_notices(c, job))
        except (RuntimeError, OSError) as exc:
            raise Waiting("等待游戏工单查询恢复，尚未派发。") from exc
        try:
            result = send(dict(job, notices=notices))
        except (OSError, UnicodeError):
            result = "uncertain"
        if result == "tools":
            raise Waiting(
                "等待 Hermes 恢复 FM27 游戏工具。尚未派发，恢复后将自动核对原任务。"
            )
        if result == "context":
            raise Waiting("正在核对新上下文，保留原任务并稍后重试。")
        if result == "changed":
            raise Waiting("原会话收到新消息，处理完后按原任务编号自动核对。")
        if result != "accepted":
            raise Waiting("等待网关回执。将按原任务编号查重，不会另建回合。")


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--seed", nargs=4, metavar=("SEQ", "DAY", "BRANCH", "CLUB"))
    parser.add_argument("--probe", action="store_true")
    args = parser.parse_args()
    logging.basicConfig(level=logging.INFO)
    with psycopg.connect(
        autocommit=True,
        connect_timeout=6,
        row_factory=dict_row,
        application_name="fm27-dispatch",
    ) as conn:
        worker = Dispatcher(conn)
        if args.probe:
            job = current(conn)
            require(job and not control(conn)["enabled"], "只能在暂停时探测。")
            print("gateway", send(job, True), "live day", worker.live()[0]["day"])
            return
        if not conn.execute(
            "SELECT pg_try_advisory_lock(%s) AS acquired", (LOCK,)
        ).fetchone()["acquired"]:
            raise SystemExit("dispatcher already active")
        if args.seed:
            job = worker.seed(int(args.seed[0]), *args.seed[1:])
            print("seeded paused", job["id"], job["day"])
            return
        conn.execute("LISTEN fm27_game")
        threading.Thread(target=screen.serve, name="fm27-screen", daemon=True).start()
        while True:
            try:
                worker.tick()
            except (sqlite3.Error, OSError) as exc:
                LOG.warning("Waiting for local evidence: %s", type(exc).__name__)
            for notice in list(conn.notifies(timeout=6, stop_after=1)):
                if notice.payload == "status":
                    game.observe_desktop(conn, user_request=True)


if __name__ == "__main__":
    main()
