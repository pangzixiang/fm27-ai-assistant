"""Continue the FM27 career at a checkpoint and rotate the transcript when needed."""

import asyncio
import json
import logging
import re
from datetime import date
from pathlib import Path
from uuid import uuid4

LOG = logging.getLogger("gateway.fm27_career_rotation")
HOOK = "fm27-career-rotation"
TOKEN = re.compile(r"[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}")
READY = "ready"
CONTINUATION = "【FM27 自动续接】"
INBOX = "fm27-rotation"
MAX_CHECKPOINT_SIZE = 64 * 1024
MAX_STATE_SIZE = 4 * 1024 * 1024
MAX_OBJECTIVE_LENGTH = 4000
MATCH_CONTINUATION_TOKEN_LIMIT = 500_000
MAX_MATCHES_PER_TRANSCRIPT = 3
KEEP_RECENT_MATCH_REPORTS = 5
HYGIENE_LIMITS = {
    "STATE.json": 12 * 1024,
    "BRAIN.md": 12 * 1024,
    "PROGRESS.md": 10 * 1024,
    "BUGS.md": 4 * 1024,
}
PLAY_NOTES_LIMIT = 12 * 1024


def _styled(pattern, name):
    """Accept balanced Markdown around a whole field, never inside the ID."""
    return rf"(?P<{name}>\*\*|__|`|\*|_|){pattern}(?P={name})"


MARKER = re.compile(
    r"(?:#{1,6}\s+|[-+*]\s+)?"
    + _styled(
        _styled("FM27-HANDOFF", "label")
        + r"(?:\s*[:：]\s*|\s+)"
        + _styled(rf"(?P<token>{TOKEN.pattern}|{READY})", "value"),
        "line",
    ),
    re.IGNORECASE,
)


def handoff_marker(response):
    """Only the first nonblank line is a command. Never search prose for a UUID."""
    lines = re.sub(r"\A[\s\ufeff]+", "", response).splitlines()
    if not lines:
        return None
    first = MARKER.fullmatch(lines[0].strip())
    if not first:
        if "fm27-handoff" in response.lower():
            LOG.warning("FM27 rotation skipped: malformed or misplaced handoff marker")
        return None
    if any(MARKER.fullmatch(line.strip()) for line in lines[1:]):
        LOG.warning("FM27 rotation skipped: multiple handoff markers")
        return None
    return first["token"].lower()


def read_json(path, max_size):
    with path.open("rb") as stream:
        data = stream.read(max_size + 1)
    if len(data) > max_size:
        raise ValueError(f"{path.name} exceeds the {max_size:,}-byte limit")
    value = json.loads(data)
    if not isinstance(value, dict):
        raise TypeError("expected a JSON object")
    return value


def checked_project(home, value):
    project = Path(value).resolve(strict=True)
    roots = (home / "workspace", home.parent.parent / "workspace")
    if not any(project.is_relative_to(root.resolve()) for root in roots):
        raise ValueError("project outside the FM27 workspaces")
    return project


def read_checkpoint(home, token, previous=None):
    if not isinstance(token, str) or not TOKEN.fullmatch(token):
        raise ValueError("invalid checkpoint UUID")
    path = home / INBOX / f"{token}.json"
    expected_project = None
    # Older agents sometimes resolve the inbox relative to their career project.
    # Only the preceding continuation can identify that project and branch.
    if not path.exists() and not path.is_symlink() and previous and previous.get("project"):
        expected_project = checked_project(home, previous["project"])
        inbox = expected_project / INBOX
        if inbox.is_symlink():
            raise ValueError("project checkpoint directory must not be a symlink")
        path = inbox / path.name
    if path.is_symlink() or not path.is_file():
        raise ValueError(f"expected a regular checkpoint file at {path}")
    data = read_json(path, MAX_CHECKPOINT_SIZE)
    project = checked_project(home, data["project"])
    if expected_project is not None and (
        project != expected_project or data["save_branch_key"] != previous["save_branch_key"]
    ):
        raise ValueError("project checkpoint does not match preceding continuation")
    state = read_json(project / "STATE.json", MAX_STATE_SIZE)
    branch, game_date = data["save_branch_key"], data["game_date"]
    if not isinstance(branch, str) or not branch or len(branch) > 240:
        raise ValueError("missing branch")
    if date.fromisoformat(game_date).isoformat() != game_date:
        raise ValueError("invalid game date")
    if state.get("save_branch_key") != branch or state.get("game_date") != game_date:
        raise ValueError("project state changed")
    if state.get("blocker") or state.get("blockers") or state.get("blocking_issue"):
        raise ValueError("checkpoint has unresolved blockers")

    boundary = data["boundary"]
    if not isinstance(boundary, str):
        raise TypeError("invalid checkpoint boundary")
    kind, _, identifier = boundary.partition(":")
    if kind == "match":
        valid = (
            1 <= len(identifier) <= 100
            and identifier.isprintable()
            and identifier == identifier.strip()
        )
    else:
        valid = kind in {"week", "target"} and re.fullmatch(r"[\w.-]{1,100}", identifier)
    if not valid:
        raise ValueError("invalid checkpoint boundary")
    objective = data.get("objective")
    if objective is not None:
        if not isinstance(objective, str) or not objective.strip():
            raise ValueError("missing or empty continuation objective")
        if len(objective) > MAX_OBJECTIVE_LENGTH:
            raise ValueError(
                f"oversized continuation objective ({len(objective)} > {MAX_OBJECTIVE_LENGTH})"
            )
    if objective is not None and boundary.startswith("target:"):
        raise ValueError("a completed target must not continue")
    return path, project, branch, game_date, boundary, objective


def maintain_workspace_hygiene(project, active_branch, home=None):
    """Prune stale match reports/backups and return budget warnings for oversized docs."""
    warnings = []
    matches_root = project / "reports" / "matches"
    if matches_root.is_dir():
        for child in list(matches_root.iterdir()):
            if not child.is_dir() or child.is_symlink():
                continue
            if child.name == active_branch:
                reports = sorted(
                    (p for p in child.iterdir() if p.is_file() and p.suffix == ".md"),
                    key=lambda p: p.name,
                    reverse=True,
                )
                for stale in reports[KEEP_RECENT_MATCH_REPORTS:]:
                    try:
                        stale.unlink()
                    except OSError:
                        pass
            else:
                for stale in child.rglob("*"):
                    if stale.is_file():
                        try:
                            stale.unlink()
                        except OSError:
                            pass
                try:
                    child.rmdir()
                except OSError:
                    pass

    for bak in project.glob("*.bak*"):
        if bak.is_file() and not bak.is_symlink():
            try:
                bak.unlink()
            except OSError:
                pass

    for name, limit in HYGIENE_LIMITS.items():
        path = project / name
        try:
            if path.is_file() and (size := path.stat().st_size) > limit:
                warnings.append(f"{name} ({size // 1024}KB>{limit // 1024}KB)")
        except OSError:
            pass

    if home is not None:
        play_notes = home / "skills" / "fm27-play-notes" / "SKILL.md"
        try:
            if play_notes.is_file() and (size := play_notes.stat().st_size) > PLAY_NOTES_LIMIT:
                warnings.append(f"fm27-play-notes/SKILL.md ({size // 1024}KB>{PLAY_NOTES_LIMIT // 1024}KB)")
        except OSError:
            pass

    return warnings


def continuation(project, branch, game_date, boundary, objective, *, checkpoint_dir, transcript_id=None, matches=0, hygiene_warnings=None):
    # The admission stores the exact outgoing text. Bind READY to that turn's
    # file instead of requiring the model to generate and repeat a long UUID.
    checkpoint_id = str(uuid4())
    payload = json.dumps(
        {"project": str(project), "save_branch_key": branch, "game_date": game_date,
         "boundary": boundary, "objective": objective,
         "next_checkpoint_id": checkpoint_id,
         "transcript_id": transcript_id, "matches_in_transcript": matches},
        ensure_ascii=False,
    )
    hygiene_note = (
        f"【文档瘦身提醒】以下文件超出上下文预算：{', '.join(hygiene_warnings)}；本回合收尾写盘前先删掉已修 bug、前俱乐部/旧赛季资料并压缩至预算内。"
        if hygiene_warnings
        else ""
    )
    return (
        f"{CONTINUATION}\n{payload}\n"
        "按原玩家授权恢复该生涯。先加载 fm27-career-project，回读 get_status 和 "
        "get_game_flow_state，核对项目、分支、日期和阶段，再读 GOALS.md、STATE.json 和 BRAIN.md。"
        "有分支或日期冲突、未知写入结果、待确认或已达到目标时停下。"
        "在本次 MCP 连接上按原授权核对自治策略和赛前备份设置，重连后须重新核实。"
        "目标仍未达到时最多完成下一场比赛或无比赛时推进七个游戏日，先到目标则立即停止。"
        "下一次交接必须有新比赛或游戏日期进展，遵守本 profile 的会话轮换规则。"
        f"本轮交接文件的绝对路径为 `{checkpoint_dir}/{checkpoint_id}.json`。"
        "在可交接的安全停点，用 write_file 原子写入该文件，read_file 回读核对后，"
        "最终回复首行只写 FM27-HANDOFF READY，下一行起汇报。无需自行生成或复述 UUID。"
        "遇阻、审批未通过或玩家要求暂停时，不发交接标记，直接说明原因并停下。"
        f"{hygiene_note}"
    )


def previous_checkpoint(request):
    if request.startswith(CONTINUATION + "\n"):
        previous = json.loads(request.split("\n", 2)[1])
        if not isinstance(previous, dict):
            raise ValueError("invalid preceding continuation")
        return previous
    return {}


def resolve_handoff(home, marker, admission, key):
    previous = previous_checkpoint(admission.payload.get("text") or "")
    token = marker
    if marker == READY:
        # Ordinary user turns can contain quoted continuation text. Require
        # Hermes's plugin admission identity as well as the issued UUID.
        request = json.loads(admission.request_id)
        if (
            not isinstance(request, list)
            or len(request) != 4
            or request[:3] != ["plugin", HOOK, key]
            or admission.principal_id != "automation:" + key
        ):
            raise ValueError("READY requires a rotation admission for this route")
        token = previous.get("next_checkpoint_id")
    elif "next_checkpoint_id" in previous and marker != previous["next_checkpoint_id"]:
        raise ValueError("marker does not match the assigned checkpoint")
    checkpoint = read_checkpoint(home, token, previous)
    _, project, branch, game_date, boundary, objective = checkpoint
    if "next_checkpoint_id" in previous and (
        project != checked_project(home, previous["project"]) or branch != previous["save_branch_key"]
    ):
        raise ValueError("checkpoint does not match the assigned project and branch")
    if objective is not None and previous and (
        game_date < previous["game_date"] or boundary == previous["boundary"]
        or (boundary.startswith("week:") and game_date == previous["game_date"])
    ):
        raise ValueError("career did not progress")
    return previous, checkpoint


def matches_at_checkpoint(previous, transcript_id, boundary):
    matches = previous.get("matches_in_transcript", 0)
    if previous.get("transcript_id") != transcript_id or type(matches) is not int or not 0 <= matches < MAX_MATCHES_PER_TRANSCRIPT:
        matches = 0
    return matches + int(boundary.startswith("match:"))


def keep_match_transcript(boundary, matches, prompt_tokens):
    return (
        boundary.startswith("match:")
        and 1 <= matches < MAX_MATCHES_PER_TRANSCRIPT
        and 0 < prompt_tokens < MATCH_CONTINUATION_TOKEN_LIMIT
    )


async def settle_checkpoint(authority, ref, key, entry, admission_id, run_generation, epoch, marker, home):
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
        LOG.info("FM27 rotation skipped: session changed before settlement")
        return
    admission = await asyncio.to_thread(store.admissions.get, admission_id=admission_id)
    if admission is None or admission.outcome != "completed":
        LOG.info("FM27 rotation skipped: admission missing or incomplete")
        return
    if await has_pending(ref.session_id):
        LOG.info("FM27 rotation skipped: pending input")
        return

    try:
        previous, checkpoint = await asyncio.to_thread(
            resolve_handoff, home, marker, admission, key
        )
        path, project, branch, game_date, boundary, objective = checkpoint
    except (OSError, ValueError, TypeError, KeyError, IndexError) as exc:
        LOG.warning("FM27 rotation skipped: %s", exc)
        return

    source = live.source
    async with runner._plugin_injection_scope(source, home):
        if source.platform != Platform.LOCAL and not runner._plugin_injection_authorized(
            source, plugin_id=HOOK, target=key
        ):
            return
        if await has_pending(ref.session_id) or not current(entry.session_id):
            LOG.info("FM27 rotation skipped: session changed or pending input during validation")
            return

        active = runner.session_store.lookup_by_session_key(key)
        if active is None or active.session_id != entry.session_id:
            return
        matches = matches_at_checkpoint(previous, active.session_id, boundary)
        prompt_tokens = active.last_prompt_tokens
        reuse = objective is not None and keep_match_transcript(boundary, matches, prompt_tokens)

        # Consume before the next admission so an unknown outcome cannot replay the segment.
        try:
            path.unlink()
        except FileNotFoundError:
            LOG.warning("FM27 rotation skipped: checkpoint already consumed")
            return
        LOG.info(
            "FM27 checkpoint consumed (file=%s, marker=%s)", path.name, "READY" if marker == READY else "UUID"
        )
        try:
            hygiene_warnings = await asyncio.to_thread(maintain_workspace_hygiene, project, branch, home)
        except OSError as exc:
            LOG.warning("FM27 optional workspace cleanup failed: %s", exc)
            hygiene_warnings = []
        if objective is None:
            LOG.info(
                "FM27 checkpoint stopped without rotation (%s, session=%s)",
                boundary, active.session_id,
            )
            return
        if await has_pending(ref.session_id) or not current(entry.session_id):
            LOG.info("FM27 continuation skipped: session changed or pending input before rotation")
            return
        if reuse:
            target = active
            LOG.info("FM27 continuing in transcript %s after %d match(es), prompt tokens=%d",
                     active.session_id, matches, prompt_tokens)
        else:
            target = await runner._hmwa_rotate_exhausted_session(active, key, source)
            if target is None or target.session_id == active.session_id:
                raise RuntimeError("FM27 fresh transcript was not created")
            LOG.info("FM27 rotation %s -> %s (%s, matches=%d, prompt tokens=%d)",
                     active.session_id, target.session_id, boundary, matches, prompt_tokens)
            matches = 0

        owner = ref.session_id if source.platform == Platform.LOCAL else authority.logical_owner(target.session_id)
        if await has_pending(owner) or not current(target.session_id):
            LOG.info("FM27 continuation skipped: session changed or pending input after rotation")
            return
        admitted = await runner._admit_plugin_injection(
            runner._adapter_for_source(source), source, session_key=key,
            session_id=target.session_id,
            content=continuation(project, branch, game_date, boundary, objective,
                                 transcript_id=target.session_id, matches=matches,
                                 hygiene_warnings=hygiene_warnings, checkpoint_dir=home / INBOX),
            plugin_id=HOOK,
        )
        if not admitted:
            LOG.warning("FM27 continuation was not admitted")


async def handle(event_type, context):
    from gateway.session_contract import SessionRef
    from gateway.session_display import _submission_turn
    from gateway.session_ingress import executing_admission
    from hermes_cli import plugins
    from hermes_cli.config import get_hermes_home

    response = str(context.get("response") or "")
    bound = _submission_turn.get()
    host = plugins._published_gateway_message_injector
    home = get_hermes_home().resolve()
    if (event_type != "agent:end" or not executing_admission.get()
            or not bound or host is None or home.name != "fm27"):
        return
    marker = handoff_marker(response)
    if not marker:
        if str(context.get("message") or "").startswith(CONTINUATION + "\n"):
            LOG.info("FM27 automatic turn ended without a usable handoff (session=%s)",
                     context.get("session_id"))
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
        key, lambda: settle_checkpoint(authority, ref, key, entry, bound[0], generation, epoch,
                            marker, home)
    )
