"""Start a fresh Hermes transcript at an FM27 career checkpoint."""

import asyncio
from datetime import date
import json
import logging
from pathlib import Path
import re

LOG = logging.getLogger(__name__)
HOOK = "fm27-career-rotation"
MARKER = re.compile(r"FM27-HANDOFF ([0-9a-f-]{36})")
CONTINUATION = "【FM27 自动续接】"
INBOX = "fm27-rotation"
MAX_CHECKPOINT_SIZE = 64 * 1024
MAX_STATE_SIZE = 4 * 1024 * 1024


def read_json(path, max_size):
    with path.open("rb") as stream:
        data = stream.read(max_size + 1)
    if len(data) > max_size:
        raise ValueError(f"{path.name} exceeds the {max_size:,}-byte limit")
    value = json.loads(data)
    if not isinstance(value, dict):
        raise ValueError("expected a JSON object")
    return value


def read_checkpoint(home, token):
    path = home / INBOX / f"{token}.json"
    if path.is_symlink():
        raise ValueError("checkpoint must be a regular file")
    data = read_json(path, MAX_CHECKPOINT_SIZE)
    project = Path(data["project"]).resolve(strict=True)
    roots = (home / "workspace", home.parent.parent / "workspace")
    if not any(project.is_relative_to(root.resolve()) for root in roots):
        raise ValueError("project outside the FM27 workspaces")
    state = read_json(project / "STATE.json", MAX_STATE_SIZE)
    branch, game_date = data["save_branch_key"], data["game_date"]
    if not isinstance(branch, str) or not branch or len(branch) > 240:
        raise ValueError("missing branch")
    if date.fromisoformat(game_date).isoformat() != game_date:
        raise ValueError("invalid game date")
    if state.get("save_branch_key") != branch or state.get("game_date") != game_date:
        raise ValueError("project state changed")
    if state.get("blocker") or state.get("blockers"):
        raise ValueError("checkpoint has unresolved blockers")

    boundary = data["boundary"]
    if not isinstance(boundary, str) or not re.fullmatch(r"(match|week|target):[\w.-]{1,100}", boundary):
        raise ValueError("invalid checkpoint boundary")
    objective = data.get("objective")
    if objective is not None and (
        not isinstance(objective, str) or not objective.strip() or len(objective) > 1200
    ):
        raise ValueError("missing or oversized continuation objective")
    if objective is not None and boundary.startswith("target:"):
        raise ValueError("a completed target must not continue")
    return path, project, branch, game_date, boundary, objective


def continuation(project, branch, game_date, boundary, objective):
    payload = json.dumps(
        {"project": str(project), "save_branch_key": branch, "game_date": game_date,
         "boundary": boundary, "objective": objective},
        ensure_ascii=False,
    )
    return (
        f"{CONTINUATION}\n{payload}\n"
        "按原玩家授权恢复该生涯。先加载 fm27-career-project，回读 get_status 和 "
        "get_game_flow_state，核对项目、分支、日期和阶段，再读 GOALS.md、STATE.json 和 BRAIN.md。"
        "有分支或日期冲突、未知写入结果、待确认或已达到目标时停下。"
        "目标仍未达到时最多完成下一场比赛或无比赛时推进七个游戏日，先到目标则立即停止。"
        "下一次交接必须有新比赛或游戏日期进展，遵守本 profile 的会话轮换规则。"
    )


def previous_boundary(request):
    if request.startswith(CONTINUATION + "\n"):
        payload = json.loads(request.splitlines()[1])
        return payload["game_date"], payload["boundary"]
    return None


async def rotate(authority, ref, key, entry, admission_id, run_generation, epoch, token, home):
    from gateway.config import Platform
    from gateway.session_persistence import authority_persistence

    runner = authority.runner
    store = authority_persistence(authority)
    live = authority.sessions.get(ref.session_id)

    def current(expected):
        return (
            live is not None and authority.sessions.get(ref.session_id) is live
            and live.route == key and not live.detached
            and not authority.retiring and runner._plugin_injection_accepting()
            and authority.route_epoch(key) == epoch
            and runner._is_session_run_current(key, run_generation)
            and runner.session_store.peek_session_id(key) == expected
        )

    async def has_pending(owner):
        rows = await asyncio.to_thread(store.admissions.list, session_id=owner)
        return any(row.status in {"queued", "started", "unknown"} for row in rows)

    if not current(entry.session_id):
        return
    admission = await asyncio.to_thread(store.admissions.get, admission_id=admission_id)
    if admission.outcome != "completed" or await has_pending(ref.session_id):
        return

    try:
        path, project, branch, game_date, boundary, objective = await asyncio.to_thread(
            read_checkpoint, home, token
        )
        previous = previous_boundary(admission.payload.get("text") or "")
        if objective is not None and previous and (
            game_date < previous[0] or boundary == previous[1]
            or (boundary.startswith("week:") and game_date == previous[0])
        ):
            raise ValueError("career did not progress")
    except (OSError, ValueError, TypeError, KeyError, IndexError) as exc:
        LOG.warning("FM27 rotation skipped: %s", exc)
        return

    source = live.source
    async with runner._plugin_injection_scope(source, home):
        if source.platform != Platform.LOCAL and not runner._plugin_injection_authorized(
            source, plugin_id=HOOK, target=key
        ):
            return
        if not current(entry.session_id):
            return

        # Consume before switching so a lost outcome cannot replay a game segment on restart.
        path.unlink()
        fresh = await runner._hmwa_rotate_exhausted_session(entry, key, source)
        if fresh is None or fresh.session_id == entry.session_id:
            raise RuntimeError("FM27 fresh transcript was not created")
        LOG.info("FM27 rotation %s -> %s (%s)", entry.session_id, fresh.session_id, boundary)

        if objective is None:
            return
        owner = ref.session_id if source.platform == Platform.LOCAL else authority.logical_owner(fresh.session_id)
        if await has_pending(owner) or not current(fresh.session_id):
            return
        admitted = await runner._admit_plugin_injection(
            runner._adapter_for_source(source), source, session_key=key,
            session_id=fresh.session_id,
            content=continuation(project, branch, game_date, boundary, objective),
            plugin_id=HOOK,
        )
        if not admitted:
            LOG.warning("FM27 rotation finished but continuation was not admitted")


async def handle(event_type, context):
    from gateway.session_contract import SessionRef
    from gateway.session_display import _submission_turn
    from gateway.session_ingress import executing_admission
    from hermes_cli.config import get_hermes_home
    from hermes_cli import plugins

    response = str(context.get("response") or "")
    marker = MARKER.fullmatch(response.partition("\n")[0].strip())
    bound = _submission_turn.get()
    host = plugins._published_gateway_message_injector
    home = get_hermes_home().resolve()
    if (event_type != "agent:end" or not marker or not executing_admission.get()
            or not bound or host is None or home.name != "fm27"):
        return

    from gateway.session_authorities import authority_for_home
    runner = host[0]
    authority = authority_for_home(runner, home)
    if authority is None:
        return
    session_id = context["session_id"]
    platform = context.get("platform")
    if platform in {"api_server", "webhook"}:
        return
    # A local chat keeps its admission owner across resets, while the active
    # transcript starts a new compression lineage each time.
    owner = context.get("chat_id") if platform == "local" else authority.logical_owner(session_id)
    live = authority.sessions.get(owner)
    if live is None or live.detached:
        return
    key = live.route
    entry = runner.session_store.lookup_by_session_key(key)
    if entry is None:
        return
    if platform == "local":
        from gateway.session_persistence import authority_persistence
        receipt = authority_persistence(authority).bindings.receipt(owner)
        if receipt.current_target != entry.session_id or session_id not in receipt.lineage:
            return
    elif authority.logical_owner(entry.session_id) != owner:
        return

    # The same settlement slot Hermes uses for a local post-turn reset. The callback is
    # discarded by the gateway if execution is lost. Existing native recovery wins.
    ref = SessionRef(authority.profile_id, owner)
    generation = runner._current_session_run_generation(key)
    epoch = authority.route_epoch(key)
    authority.deferred_resets.setdefault(
        key, lambda: rotate(authority, ref, key, entry, bound[0], generation, epoch,
                            marker[1], home)
    )
