"""Optional transcript maintenance only. No authority to schedule or submit prompts."""

import asyncio
import json
import logging
import re

LOG = logging.getLogger("gateway.fm27_career_context")


async def handle(event_type, context):
    if event_type != "agent:end" or context.get("platform") != "local":
        return

    from gateway.session_authorities import authority_for_home
    from gateway.session_display import _submission_turn
    from gateway.session_ingress import executing_admission
    from gateway.session_persistence import authority_persistence
    from hermes_cli import plugins
    from hermes_cli.config import get_hermes_home

    home = get_hermes_home().resolve()
    host = plugins._published_gateway_message_injector
    bound = _submission_turn.get()
    if home.name != "fm27" or not host or not bound or not executing_admission.get():
        return
    runner = host[0]
    authority = authority_for_home(runner, home)
    owner = context.get("chat_id")
    live = authority.sessions.get(owner) if authority else None
    if live is None or live.detached:
        return
    key = live.route
    active = runner.session_store.lookup_by_session_key(key)
    if not active:
        return
    store = authority_persistence(authority)
    binding = store.bindings.receipt(owner)
    if (
        binding.current_target != active.session_id
        or context["session_id"] not in binding.lineage
    ):
        return
    epoch = authority.route_epoch(key)
    generation = runner._current_session_run_generation(key)

    async def rotate():
        row = await asyncio.to_thread(store.admissions.get, admission_id=bound[0])
        if (
            not row
            or row.outcome != "completed"
            or row.target_session_id != owner
            or not re.fullmatch(r"fm27-site-[a-f0-9]{32}", row.request_id or "")
        ):
            return
        entry = runner.session_store.lookup_by_session_key(key)
        if (
            not entry
            or entry.session_id != active.session_id
            or (entry.last_prompt_tokens or 0) < 420_000
        ):
            return
        state = json.loads((home.parent.parent / "workspace/fm/STATE.json").read_text())
        pending = await asyncio.to_thread(store.admissions.list, session_id=owner)
        if state.get("dispatch") != "continue" or any(
            r.status != "terminal" for r in pending
        ):
            return
        if (
            authority.sessions.get(owner) is live
            and not live.detached
            and live.route == key
            and not authority.retiring
            and authority.route_epoch(key) == epoch
            and runner._is_session_run_current(key, generation)
            and runner.session_store.peek_session_id(key) == active.session_id
        ):
            async with runner._plugin_injection_scope(live.source, home):
                target = await runner._hmwa_rotate_exhausted_session(
                    entry, key, live.source
                )
                if target and target.session_id != entry.session_id:
                    LOG.info(
                        "FM27 rotated transcript after %s prompt tokens",
                        entry.last_prompt_tokens,
                    )

    authority.deferred_resets.setdefault(key, rotate)
