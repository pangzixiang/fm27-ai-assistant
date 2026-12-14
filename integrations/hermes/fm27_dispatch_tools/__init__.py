"""Reduce the model's tool list for a verified site dispatch, never the registry."""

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


def register(ctx):
    from hermes_constants import get_hermes_home

    home = get_hermes_home().resolve()
    if home.name == "fm27" and home.parent.name == "profiles":
        ctx.register_middleware("llm_request", partial(filter_request, home))
