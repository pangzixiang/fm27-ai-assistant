"""Send committed dispatch faults to the owner's existing Conduit queue."""

import hashlib
import os
import re
import sqlite3
import sys
import time
from pathlib import Path

PAGE = "https://server.whatsit.top:8443/fm-career/?view=dispatch"
TICKET = re.compile(r"工单 ([a-f0-9]{10})$")
HEAD = """
SELECT c.enabled, c.heartbeat, now() AS clock,
       (SELECT max(id) FROM dispatch_events) AS last_id,
       j.id AS job, j.club, j.day, j.phase, j.reason
FROM dispatch_control c LEFT JOIN LATERAL
    (SELECT * FROM dispatch_jobs ORDER BY id DESC LIMIT 1) j ON true
WHERE c.singleton"""
EVENTS = """
SELECT e.id, e.kind, e.reason, e.job, j.club, j.day
FROM dispatch_events e LEFT JOIN dispatch_jobs j ON e.job=j.id
WHERE e.id > %s ORDER BY e.id"""


def snapshot(after):
    import psycopg
    from psycopg.rows import dict_row

    with psycopg.connect(
        application_name="fm27-alerts", connect_timeout=5, row_factory=dict_row
    ) as conn:
        conn.execute("SET TRANSACTION ISOLATION LEVEL REPEATABLE READ, READ ONLY")
        head = conn.execute(HEAD).fetchone()
        events = conn.execute(EVENTS, (after,)).fetchall() if after is not None else []
    if not head:
        raise ConnectionError("dispatch_control is missing")
    return head, events


def clean(text):
    # Only short descriptions from dispatch, never a chat transcript or tool payload.
    text = " ".join(text.split())
    if re.search(
        r"(?i)https?://|[/\\@]|token|password|bearer|密钥|密码|[a-f0-9]{24}", text
    ):
        return "请在助教站查看详情。"
    return text[:180]


def send(key, title, body):
    from phone import MANUAL, spool

    spool(MANUAL, key, title, body)


def watch(db, read=snapshot, deliver=send):
    db.execute("CREATE TABLE IF NOT EXISTS queued (key TEXT PRIMARY KEY)")
    db.execute(
        "CREATE TABLE IF NOT EXISTS monitor (singleton INTEGER PRIMARY KEY, "
        "last_id INTEGER, armed INTEGER, unavailable INTEGER, waiting_job INTEGER, since INTEGER)"
    )
    db.execute("INSERT OR IGNORE INTO monitor(singleton) VALUES(1)")
    last, armed, unavailable, waiting_job, since = db.execute(
        "SELECT last_id,armed,unavailable,waiting_job,since FROM monitor WHERE singleton=1"
    ).fetchone()

    def notify(key, title, detail, row=None):
        key = "fm27-dispatch:" + key
        if db.execute("SELECT 1 FROM queued WHERE key=?", (key,)).fetchone():
            return
        label = ""
        if row and row["job"]:
            label = f"{clean(row['club'])} · 第 {row['job']} 轮 · 起始日 {row['day']}\n"
        # The phone spool fsyncs before returning. A crash before SQLite commits
        # reuses the same identifier, so the phone service can deduplicate it.
        deliver(key, "FM27 助教 · " + title, f"{label}{clean(detail)}\n{PAGE}")
        db.execute("INSERT INTO queued VALUES(?)", (key,))
        print("spooled", hashlib.sha256(key.encode()).hexdigest(), flush=True)

    try:
        head, events = read(last)
    except ConnectionError:
        now = int(time.time())
        if unavailable is None:
            db.execute("UPDATE monitor SET unavailable=?", (now,))
        elif now - unavailable >= 90:
            notify(
                f"database:{unavailable}",
                "无法读取续接状态",
                "已超过 90 秒无法连接助教站数据库，暂时无法确认执教进度。",
            )
        return

    if last is None:
        # First installation starts at the current snapshot, never the old season.
        last = head["last_id"] or 0
        armed = last if head["enabled"] else None
    for event in events:
        kind, reason, job = event["kind"], event["reason"], event["job"]
        last = event["id"]
        if kind in ("resume", "recheck"):
            armed = last
            waiting_job = None
        elif kind in ("pause", "maintenance", "done"):
            armed = None
        elif kind in ("issue", "issue_pending"):
            match = TICKET.search(reason) if kind == "issue" else None
            if match:
                ticket = match[1]
                notify("issue:" + ticket, f"续接已暂停 · 工单 {ticket}", reason, event)
            else:
                digest = hashlib.sha256(reason.encode()).hexdigest()
                notify(
                    f"pending:{job}:{digest}", "续接已暂停 · 工单待核实", reason, event
                )
            # A later blocked or queued row can repeat the same fault, even
            # under the successor's job number. Still process every new ticket.
            armed = None
        elif kind == "blocked" and armed is not None:
            notify(f"stop:{armed}", "续接受阻", reason, event)
            armed = None

    job, phase = head["job"], head["phase"]
    # Gateway retries may alternate sending and waiting every tick, so the
    # job's updated_at is not the duration of an uninterrupted wait.
    now = int(head["clock"].timestamp())
    if head["enabled"] and job and phase in ("waiting", "sending", "queued"):
        if waiting_job != job:
            waiting_job, since = job, now
    else:
        waiting_job = since = None
    if job and phase not in ("finished", "done"):
        if not head["enabled"]:
            # A pause decision may only enqueue a successor. A failed recheck
            # can switch enabled off without changing the existing blocked row.
            if armed is not None:
                notify(f"stop:{armed}", "自动续接已暂停", head["reason"], head)
                armed = None
        elif (
            not head["heartbeat"]
            or (head["clock"] - head["heartbeat"]).total_seconds() >= 90
        ):
            notify(
                f"heartbeat:{head['heartbeat']}",
                "派发服务失联",
                "超过 90 秒没有收到派发服务心跳，请核对自动续接状态。",
                head,
            )
        elif phase == "waiting" and head["reason"].startswith("本轮中断"):
            notify(f"interrupted:{last}", "本轮中断，需要你继续", head["reason"], head)
        elif since is not None and now - since >= 300:
            notify(
                f"delay:{job}:{since}", "续接等待已超过 5 分钟", head["reason"], head
            )
    db.execute(
        "UPDATE monitor SET last_id=?,armed=?,unavailable=NULL,waiting_job=?,since=?",
        (last, armed, waiting_job, since),
    )


if __name__ == "__main__":
    import psycopg

    sys.path.insert(0, "/opt/server-maintain/monitoring/mail")

    def read(after):
        try:
            return snapshot(after)
        except psycopg.Error as exc:
            print("dispatch database unavailable", type(exc).__name__, file=sys.stderr)
            raise ConnectionError from None

    with sqlite3.connect(
        Path(os.environ["STATE_DIRECTORY"]) / "alerts.sqlite3"
    ) as state:
        watch(state, read)
