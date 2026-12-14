"""Only the site can request a screen change. No FM27 actions on this path."""

import logging
import time

import psycopg
from psycopg.rows import dict_row

import game
from dispatch_proof import Blocked

LOG = logging.getLogger("fm27.screen")
# A shortcut press is taken exactly once. The active policy, in contrast, is
# a short lease on one game process and can be reconciled after a restart.
STATE = """SELECT s.*,g.instance AS desktop,g.phase='idle' AS idle,d.enabled,
    j.id AS job,j.phase='running' AND j.admission_id IS NOT NULL AS playing,
    j.phase='blocked' OR EXISTS (SELECT FROM dispatch_events
        WHERE job IN (s.auto_job,j.id) AND kind IN ('issue','issue_pending')) AS fault,
    s.requested_at>now()-interval '18 seconds' AS fresh,
    s.seen_at>now()-interval '4 seconds' AS recent,
    s.renewed_at>now()-interval '60 seconds' AS renewed
    FROM screen_control s CROSS JOIN game_control g CROSS JOIN dispatch_control d
    LEFT JOIN (SELECT * FROM dispatch_jobs ORDER BY id DESC LIMIT 1) j ON true
    WHERE s.singleton AND g.singleton AND d.singleton"""


def observe(conn, target, state, reason=""):
    conn.execute(
        """UPDATE screen_control SET
        revision=revision+CASE WHEN instance IS DISTINCT FROM %s OR state IS DISTINCT FROM %s
            THEN 1 ELSE 0 END,instance=%s,state=%s,seen_at=now(),reason=%s
        WHERE singleton AND action IS NULL""",
        (target, state, target, state, reason),
    )
    if state == "changed":
        conn.execute("SELECT pg_notify('fm27_game','status')")


def command(conn, row):
    action, target = row["action"], row["target"]
    # Clear the durable button before the RPC, even on timeout. A later status
    # query can resolve a lost receipt without sending the button again.
    if not conn.execute(
        """UPDATE screen_control SET action=NULL,target=NULL,revision=revision+1,
        state=NULL,seen_at=NULL,reason='正在核对屏幕状态…'
        WHERE singleton AND revision=%s AND action=%s""",
        (row["revision"], action),
    ).rowcount:
        return
    if not row["idle"] or not row["fresh"] or target != row["desktop"]:
        observe(conn, target, None, "请求已过期或游戏已变化，请刷新。")
        return
    try:
        result = game.remote("screen-" + action, target)
        observe(conn, target, result)
    except Blocked:
        observe(conn, target, None, "屏幕操作结果待核对，请稍后查看。")


def tick(conn, refresh=False):
    row = conn.execute(STATE).fetchone()
    if row["action"]:
        return command(conn, row)
    if not row["idle"]:
        return
    bound = row["auto_instance"]
    minutes = row["minutes"]
    # Only an admitted turn starts protection. Bridge gaps between turns and
    # preserve it if the AI stops on an issue. Never adopt a replacement game
    # for an old admission, even if the OS recycles the process number.
    start = row["playing"] and (row["enabled"] or row["fault"])
    if not bound and row["auto_job"] == row["job"]:
        start = False
    keep = bound and (row["enabled"] or row["fault"])
    target = row["desktop"]
    action = "status"
    try:
        if bound and (not minutes or not keep):
            target, action = bound, "stop"
        elif minutes and (start or keep):
            if not bound:
                target = game.remote("status")
                if not game.PROCESS.fullmatch(target):
                    return
                # Remember intent before sending so a concurrent disable or
                # a lost reply can still disarm the original process.
                if not conn.execute(
                    """UPDATE screen_control SET auto_job=%s,auto_instance=%s,renewed_at=NULL
                    WHERE singleton AND revision=%s AND action IS NULL""",
                    (row["job"], target, row["revision"]),
                ).rowcount:
                    return
            else:
                target = bound
                if start and row["auto_job"] != row["job"]:
                    conn.execute(
                        "UPDATE screen_control SET auto_job=%s WHERE singleton",
                        (row["job"],),
                    )
            if not bound or not row["renewed"]:
                action = f"auto{minutes}"
        if action == "status" and (
            not refresh or row["recent"] or not game.PROCESS.fullmatch(target)
        ):
            return
        state = game.remote("screen-" + action, target)
        if state == "changed" or action == "stop":
            conn.execute(
                """UPDATE screen_control SET auto_instance=NULL,renewed_at=NULL,
                auto_job=CASE WHEN %s THEN auto_job END
                WHERE singleton AND auto_instance=%s""",
                (state == "changed", target),
            )
        elif action.startswith("auto"):
            conn.execute(
                """UPDATE screen_control SET renewed_at=now()
                WHERE singleton AND minutes=%s AND auto_instance=%s""",
                (minutes, target),
            )
        observe(conn, target, state)
    except Blocked:
        observe(conn, target, None, "暂时无法核对屏幕，请检查游戏机连接。")


def serve():
    # Do not hold any game/dispatch locks or delay saves for a display RPC.
    while True:
        try:
            with psycopg.connect(
                autocommit=True,
                row_factory=dict_row,
                connect_timeout=6,
                application_name="fm27-screen",
            ) as conn:
                if not conn.execute(
                    "SELECT pg_try_advisory_lock(272703) AS ok"
                ).fetchone()["ok"]:
                    time.sleep(5)
                    continue
                conn.execute("LISTEN fm27_screen")
                refresh = False
                while True:
                    tick(conn, refresh)
                    refresh = any(
                        n.payload == "status"
                        for n in list(conn.notifies(timeout=4, stop_after=1))
                    )
        except Exception:
            LOG.exception("Screen control unavailable")
            time.sleep(5)
