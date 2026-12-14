"""FM27 career dispatches use the profile’s own live MCP session."""

import asyncio
import re
import sqlite3
from contextlib import closing
from functools import partial

# Exact names only. New capabilities, game tools, notifications and file access
# remain available even when a provider adds more tools to the session.
OMIT = frozenset(
    [
        "annotate_preview",
        "conduit_call_watch",
        "conduit_location",
        "conduit_maps",
        "conduit_show",
        "conduit_watch_report",
        "cronjob_manage",
        "desktop_preview",
        "drive_preview",
        "focus_pane",
        "gui_tour",
        "set_theme",
        "work_ask",
        "work_close",
        "work_directory",
        "work_list",
        "work_note",
        "work_progress",
        "work_propose",
        "work_read",
        "work_reply",
        "work_send",
        "work_start",
        "work_stop",
        "work_tell",
    ]
)
HEADER = "【FM27 助教站续接】正式分支 "
SCOPE = re.compile(r'\brequest_scope="([a-f0-9]{32})"')


def active_dispatch(home, session_id, text):
    """The physical session belongs to the local chat that accepted this exact prompt."""
    match = SCOPE.search(text)
    if not match or HEADER not in text:
        return False
    try:
        with closing(
            sqlite3.connect(
                (home / "state.db").as_uri() + "?mode=ro", uri=True, timeout=0.1
            )
        ) as db:
            row = db.execute(
                """SELECT json_extract(a.payload_json,'$.text')
                   FROM sessions s JOIN session_admissions a ON a.target_session_id=s.chat_id
                   WHERE s.id=? AND s.source='local' AND s.ended_at IS NULL
                     AND a.status='started' AND a.intent='queue' AND a.request_id=?""",
                (session_id, "fm27-site-" + match[1]),
            ).fetchone()
    except sqlite3.Error:
        return False
    # Hermes may attach context to the user message before constructing the API request.
    return bool(
        row and isinstance(row[0], str) and row[0].startswith(HEADER) and row[0] in text
    )


def filter_request(home, *, request, session_id="", **_):
    tools = request.get("tools")
    messages = request.get("messages")
    if not session_id or not isinstance(tools, list) or not isinstance(messages, list):
        return
    if request.get("tool_choice") not in (None, "auto", "required"):
        return
    text = next(
        (
            m.get("content")
            for m in reversed(messages)
            if isinstance(m, dict) and m.get("role") == "user"
        ),
        None,
    )
    if not isinstance(text, str) or not active_dispatch(home, session_id, text):
        return
    kept = [
        tool
        for tool in tools
        if not (
            isinstance(tool, dict)
            and tool.get("type") == "function"
            and isinstance(tool.get("function"), dict)
            and tool["function"].get("name") in OMIT
        )
    ]
    if kept and len(kept) < len(tools):
        return {"request": {**request, "tools": kept}, "source": "fm27_dispatch_tools"}


def idle_owner(home, session_id, source):
    """Only the LOCAL chat at the dispatcher's completed cursor may request a wake."""
    try:
        with closing(
            sqlite3.connect(
                (home / "state.db").as_uri() + "?mode=ro", uri=True, timeout=0.1
            )
        ) as db:
            # session.resume only mounts a chat. Hermes may have reaped the last
            # viewer and won't reopen the row until a turn is admitted. Follow
            # the LOCAL receipt across resets, never an arbitrary history row.
            return db.execute(
                """SELECT a.seq, a.outcome FROM session_admissions a
                   JOIN state_meta b ON b.key='gateway.local_policy.v1:' || a.target_session_id
                   JOIN sessions s ON s.id=json_extract(b.value,'$.entry.session_id')
                   WHERE a.target_session_id=?
                     AND json_extract(b.value,'$.session_id')=a.target_session_id
                     AND json_extract(b.value,'$.entry.suspended')=0
                     AND s.chat_id=a.target_session_id AND s.archived=0
                     AND (s.source='local' OR (s.source='gui' AND s.created_source='desktop'))
                     AND ((s.ended_at IS NULL AND s.end_reason IS NULL)
                          OR (s.ended_at IS NOT NULL AND s.end_reason IN
                              ('ws_orphan_reap','startup_orphan_reap')))
                     AND NOT EXISTS (SELECT 1 FROM session_admissions WHERE status!='terminal')
                   ORDER BY a.seq DESC LIMIT 1""",
                (session_id,),
            ).fetchone() == (source, "completed")
    except sqlite3.Error:
        return False


async def probe_transport(lookup, can_reconnect):
    """Run on Hermes' own MCP loop, under the same lock as the normal heartbeat."""
    server = lookup()
    if server is None or server._rpc_lock.locked():
        return "waiting"
    session = server.session

    def unchanged():
        return (
            session is not None
            and lookup() is server
            and server.session is session
            and server._ready.is_set()
            and not server._shutdown_event.is_set()
            and not server._reconnect_event.is_set()
            and not server._in_connect_attempt
            and not any(not task.done() for task in server._inflight_tasks)
        )

    async with server._rpc_lock:
        if (
            not unchanged()
            or not server._is_http()
            or server._sse_fallback
            or server._config.get("protocol") != "handshake"
        ):
            return "waiting"
        try:
            await asyncio.wait_for(server._keepalive_probe(), timeout=4)
        except Exception as exc:  # noqa: BLE001 - Hermes classifies SDK transport errors across versions.
            # A stale HTTP session can still advertise every tool. Wake this
            # exact client only. Never retry a policy change or any game tool.
            if (
                unchanged()
                and await asyncio.to_thread(can_reconnect, exc)
                and unchanged()
            ):
                server._reconnect_event.set()
                return "reconnecting"
            return "waiting"
        return "ready" if unchanged() else "waiting"


def check_connection(home, params, *, session_id, **_):
    """Fixed-scope plugin RPC. Accept no endpoint, tool name or game arguments."""
    from hermes_constants import get_hermes_home
    from tools.mcp import errors, models, runtime
    from tools.registry import registry

    source = params.get("source")
    repair = params.get("repair")
    scope = models._mcp_registry_scope()
    if (
        not session_id
        or params.get("session_id", session_id) != session_id
        or set(params) - {"session_id", "source", "repair"}
        or type(source) is not int
        or type(repair) is not bool
        or get_hermes_home().resolve() != home
        or not scope
        or scope != registry.current_scope_key()
        or not idle_owner(home, session_id, source)
    ):
        return "waiting"

    def lookup():
        # Never follow a server adopted from another profile.
        servers = runtime.live_mcp_servers_in_scope(["fm27"], scope)
        return servers[0] if len(servers) == 1 else None

    def can_reconnect(exc):
        return (
            repair
            and not errors._is_auth_error(exc)
            and (
                errors._is_session_expired_error(exc)
                or errors._is_ts_session_gate_error(exc)
                or isinstance(exc, (TimeoutError, ConnectionError))
            )
            and idle_owner(home, session_id, source)
        )

    return runtime._run_on_mcp_loop(
        lambda: probe_transport(lookup, can_reconnect), timeout=6
    )


def register(ctx):
    from hermes_constants import get_hermes_home

    home = get_hermes_home().resolve()
    if home.name == "fm27" and home.parent.name == "profiles":
        ctx.register_middleware("llm_request", partial(filter_request, home))
        ctx.register_rpc("check_connection", partial(check_connection, home))
