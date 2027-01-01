"""Import only FM27 tool arguments/receipts and explicit career notes; never store conversation text."""

import argparse
import datetime as dt
import hashlib
import json
import logging
import runpy
import sqlite3
import time
from contextlib import closing
from pathlib import Path

import academy
import board_expectations
import coaching
import evidence
import goals
import insights
import manager_awards
import recruitment
import transfers
from archive import connect, encode, ingest, initialize, key, read_history
from collector import mentoring_groups


def depth_delivery(db, state, snapshot, brief):
    """Publish only to the scoped Hermes brief, never replace game receipts."""
    if not snapshot or snapshot.get("club") == "Unemployed":
        return snapshot, brief
    # A save can commit during this import. Read the pair in one statement.
    pair = {
        name: json.loads(raw)
        for name, raw in db.execute(
            "SELECT name,value FROM meta WHERE name IN ('save_snapshot','save_file')"
        )
    }
    saved, source = pair.get("save_snapshot"), pair.get("save_file")
    if not saved:
        return snapshot, brief
    # One source also powers the read-only elective simulations in review.py.
    script = Path(__file__).with_name("position_depth.py")
    if not script.is_file():
        script = (
            Path(__file__).resolve().parents[2]
            / "skills/fm27-career-project/scripts/position_depth.py"
        )
    module = runpy.run_path(str(script))
    data = module["project"](snapshot, state, saved, source)
    if (
        data
        and db.execute(
            "SELECT 1 FROM packets WHERE branch=? AND club=? AND kind='rewind' AND at>? LIMIT 1",
            (snapshot["branch"], snapshot["club"], saved["saved"]),
        ).fetchone()
    ):
        data = None
    delivery = {**snapshot, "depth": data}
    note = module["brief"](delivery)
    delivery["depthBrief"] = note
    section = "\n\n## 位置深度与选人\n\n" + note + "\n"
    head, marker, rest = brief.partition("## 训练与轮换")
    brief = head.rstrip() + section + "\n" + marker + rest
    if data and data["savedDay"] == snapshot["day"]:
        # The dispatcher reads the actual two published files, even if one
        # replacement was skipped because STATE changed or a file is user-owned.
        data["source"] = source
        delivery["briefSha256"] = hashlib.sha256(brief.encode()).hexdigest()
    return delivery, brief


def stamp(timestamp):
    return dt.datetime.fromtimestamp(timestamp, dt.UTC).isoformat(
        timespec="microseconds"
    )


def value(db, name, default=None):
    r = db.execute("SELECT value FROM meta WHERE name=?", (name,)).fetchone()
    return json.loads(r[0]) if r else default


def save(db, name, v):
    db.execute("INSERT INTO meta VALUES(?,?) ON CONFLICT(name) DO UPDATE SET value=excluded.value", (name, encode(v)))


def unwrap(text):
    try:
        start = text.index("{")
        obj = json.JSONDecoder().raw_decode(text[start:])[0]
        out = obj.get("result", obj)
        return json.loads(out) if isinstance(out, str) else out
    except (ValueError, TypeError, AttributeError):
        return {}


def accepted(db, branch):
    row = db.execute("SELECT club FROM branches WHERE branch=?", (branch,)).fetchone()
    return row[0] if row else None


def schedule_read(db, checkpoint, at):
    """Associate a cached previous-day score with its actual read time, without changing the save receipt."""
    proof = checkpoint["body"].get("lastMatch") or {}
    if not (
        at and at < checkpoint["at"]
        and proof.get("matchDate") and proof["matchDate"] < checkpoint["day"]
        and checkpoint["body"].get("outsideMatch")
    ):
        return
    ingest(db, {
        "id": key("schedule_read", checkpoint["id"]),
        "kind": "schedule_read",
        "at": at,
        "branch": checkpoint["branch"],
        "club": checkpoint["club"],
        "day": checkpoint["day"],
        "body": {"checkpoint": checkpoint["id"], "lastMatch": proof},
    })


def operation_fields(name):
    fields = (
        "operation", "action", "slot", "slot_index", "off_player_id", "on_player_id",
        "player_id", "player_name", "fee", "tweak_id", "bid_type", "target", "title", "rationale",
    )
    if name == "propose_training_change":
        fields += (
            "sub_operation", "player_1", "player_2", "player_3", "group_name", "expected_current",
        )
    return fields


def mentoring_scope(name, out, flow, ctx, branch, club, day, at):
    # The group list usually carries no save identity. Require one complete
    # loaded observation in this session, never assemble a scope from fragments.
    if name in (
        "get_status", "get_game_flow_state", "advance_game", "manage_save_game",
        "wait_for_state_change",
    ) or "flowState" in out:
        ctx.pop("mentorScope", None)
        source = out if name == "get_status" else flow
        if (
            source.get("isLoaded") is True and not source.get("isUnemployed")
            and not source.get("isDuringMatch") and not source.get("isProcessing")
            and not source.get("isSaving") and not out.get("flowStateNeedsRefresh")
            and not out.get("transient") and not out.get("cached")
            and not out.get("truncated") and not out.get("error")
            and out.get("ok") is not False and out.get("status") not in ("Busy", "Failed")
            and club and source.get("clubName") == club
            and source.get("saveBranchKey") == branch
            and source.get("currentDate") == day and isinstance(day, str) and len(day) == 10
        ):
            try:
                dt.date.fromisoformat(day)
            except ValueError:
                return
            ctx["mentorScope"] = [branch, club, day, at]
    scope = ctx.get("mentorScope")
    if scope and (
        scope[:3] != [branch, club, day] or out.get("clubName", club) != club
        or out.get("isLoaded") is False or out.get("isDuringMatch")
        or out.get("flowStateNeedsRefresh")
    ):
        ctx.pop("mentorScope", None)


def mentoring_readback(db, out, ctx, packet):
    scope = ctx.get("mentorScope")
    if (
        not scope or out.get("ok") is not True or out.get("cached") or out.get("transient")
        or out.get("status") in ("Busy", "Failed") or scope[3] > packet["at"]
    ):
        return None
    try:
        groups = mentoring_groups(out)
    except (KeyError, TypeError, ValueError):
        return None
    for fields in (out, out["data"]):
        if (
            fields.get("saveBranchKey", packet["branch"]) != packet["branch"]
            or fields.get("clubName", packet["club"]) != packet["club"]
            or fields.get("currentDate", packet["day"]) != packet["day"]
        ):
            ctx.pop("mentorScope", None)
            return None
    if db.execute(
        """SELECT 1 FROM packets WHERE branch=? AND club=? AND at>? AND at<=?
        AND (kind='rewind' OR (kind='standing' AND day<>?)) LIMIT 1""",
        (packet["branch"], packet["club"], scope[3], packet["at"], packet["day"]),
    ).fetchone():
        ctx.pop("mentorScope", None)
        return None
    return {"section": "mentors", "groups": groups}


def record(db, name, args, out, row, ctx, replay_branch=None):
    if not isinstance(out, dict):
        ctx.pop("mentorScope", None)
        return
    data = out.get("data") or {}
    flow = out.get("flowState") or (data if name == "get_game_flow_state" else {})
    if not isinstance(flow, dict):
        ctx.pop("mentorScope", None)
        return
    info = out.get("moment") or {}
    if flow.get("isLoaded") is False:
        ctx.clear()
        return
    branch = (
        flow.get("saveBranchKey")
        or out.get("saveBranchKey")
        or info.get("saveBranchKey")
        or ctx.get("branch")
    )
    if branch != ctx.get("branch"):
        offers = ctx.get("boardOffers", {})
        ctx.clear()
        if offers:
            ctx["boardOffers"] = offers
    day = (
        flow.get("currentDate")
        or out.get("currentDate")
        or info.get("gameDate")
        or ctx.get("day")
    )
    ctx.update(branch=branch, day=day)
    club = accepted(db, branch)
    at = stamp(row["timestamp"])
    mentoring_scope(name, out, flow, ctx, branch, club, day, at)
    board_expectations.record_receipt(db, name, data, flow, ctx, branch, day, at, club, replay_branch)
    if not club or not day or (replay_branch and branch != replay_branch):
        return
    if name == "get_live_match_state" and isinstance(data, dict):
        ctx["minute"] = data.get("minute") if data.get("isDuringMatch") else None
        a, b = data.get("homeScore"), data.get("awayScore")
        if (
            isinstance(a, int)
            and isinstance(b, int)
            and club in (data.get("homeTeam"), data.get("awayTeam"))
        ):
            ours, theirs = (a, b) if club == data.get("homeTeam") else (b, a)
            ctx["situation"] = (
                "领先" if ours > theirs else "落后" if ours < theirs else "平局"
            )
    if name == "wait_for_match_event" and out.get("isDuringMatch"):
        ctx["minute"] = out.get("minute")
    if flow and not flow.get("isDuringMatch"):
        ctx.pop("minute", None)
        ctx.pop("situation", None)
    packet = {
        "id": key("hermes", row["session_id"], row["id"]),
        "branch": branch,
        "club": club,
        "day": day[:10],
        "at": at,
        "attempt": "",
    }
    if name == "get_schedule_and_standings":
        last = data.get("lastMatch") if isinstance(data, dict) else None
        if isinstance(last, dict):
            ctx["scheduleDay"] = day
            ctx["scheduleAt"] = at
            ctx["lastMatch"] = {
                k: last.get(k) for k in ("matchId", "matchDate", "finalScore")
            }
        return
    if name == "get_training" and args.get("section") == "mentoring":
        body = mentoring_readback(db, out, ctx, packet)
        if body is None:
            return
        packet.update(kind="academy", body=body)
    elif (
        name == "manage_save_game"
        and args.get("operation") == "save"
        and out.get("status") == "Applied"
        and flow.get("isLoaded")
    ):
        packet.update(
            kind="checkpoint",
            body={
                "outsideMatch": flow.get("isDuringMatch") is False,
                "lastMatch": ctx.get("lastMatch")
                if ctx.get("scheduleDay") == day
                else None,
            },
        )
    elif name == "story_moment" and info.get("momentId"):
        if "career_no_action" in (info.get("tags") or []):
            packet.update(
                kind="decision",
                body={
                    "decision": info.get("title"),
                    "reason": info.get("summary"),
                    "minute": ctx.get("minute"),
                },
            )
        else:
            packet.update(
                kind="story",
                body={
                    k: info.get(k)
                    for k in (
                        "momentId",
                        "title",
                        "summary",
                        "category",
                        "players",
                        "gameDate",
                    )
                },
            )
    elif (
        name in ("get_transfer_offers", "get_transfers_and_contracts")
        and isinstance(data, dict)
        and ("offers" in data or "transferBudgetText" in data)
    ):
        packet.update(kind="window", body=data)
    elif (
        name == "move_player_squad"
        and args.get("operation") in ("available_youth", "available_reserves")
        and out.get("status") == "Applied"
        and out.get("submitted") is False
        and isinstance(out.get("details"), dict)
        and out["details"].get("inspectionOnly") is True
    ):
        # Applied describes a successful menu read. Older failed attempts remain evidence.
        return
    elif (
        (
            name == "manage_shortlist_and_scouting"
            and args.get("operation") not in ("list_shortlist", "get_scout_report")
        )
        or name.startswith("propose_")
        or name
        in {
            "confirm_proposal",
            "check_proposal",
            "cancel_proposal",
            "move_player_squad",
            "respond_dialog",
            "advance_game",
            "respond_inbox_message",
            "respond_conversation",
            "handle_dugout_advice",
            "reset_match_tweaks",
            "control_match_flow",
        }
    ):
        details = out.get("result")
        details = details if isinstance(details, dict) else {}
        identifier = (
            out.get("proposalId")
            or args.get("proposal_id")
            or out.get("requestId")
            or args.get("request_id")
            or row["tool_call_id"]
        )
        if name == "check_proposal" and not identifier:
            return
        fields = operation_fields(name)
        body = {
            "tool": name,
            "operationId": identifier,
            "minute": ctx.get("minute"),
            "situation": ctx.get("situation"),
            "arguments": {k: args[k] for k in fields if k in args},
            "status": out.get("status")
            or details.get("observedStatus")
            or details.get("status")
            or ("Rejected" if out.get("ok") is False else "Unverified"),
            "summary": out.get("summary")
            or out.get("message")
            or details.get("message")
            or out.get("error"),
            "steps": out.get("steps") or [],
        }
        packet.update(kind="operation", body=body)
    else:
        return
    if replay_branch and db.execute("SELECT 1 FROM packets WHERE id=?", (packet["id"],)).fetchone():
        return
    if packet["kind"] == "checkpoint":
        schedule_read(db, packet, ctx.get("scheduleAt"))
    ingest(db, packet)


def arguments(row):
    for call in json.loads(row["tool_calls"] or "[]"):
        fn = call.get("function") or {}
        name = fn.get("name", "")
        if not name.startswith("mcp__fm27__") and name != "tool_call":
            continue
        try:
            raw = fn.get("arguments", {})
            args = json.loads(raw) if isinstance(raw, str) else raw
            if name == "tool_call":
                # A single wrapped training call has one unambiguous receipt.
                calls = args.get("calls") if isinstance(args, dict) else None
                if not isinstance(calls, list) or len(calls) != 1 or not isinstance(calls[0], dict):
                    continue
                name = calls[0].get("name")
                if name not in ("mcp__fm27__get_training", "mcp__fm27__propose_training_change"):
                    continue
                raw = calls[0].get("arguments", {})
                args = json.loads(raw) if isinstance(raw, str) else raw
        except ValueError:
            continue
        if not isinstance(args, dict):
            continue
        name = name.removeprefix("mcp__fm27__")
        identifier = call.get("id") or call.get("call_id")
        if name == "get_training" and not identifier:
            continue
        keep = ("section",) if name == "get_training" else (
            *operation_fields(name), "proposal_id", "request_id"
        )
        yield str(identifier), {k: args[k] for k in keep if k in args}


TOOL_ROWS = """SELECT id,session_id,role,tool_name,tool_call_id,timestamp,
    CASE WHEN tool_name GLOB 'mcp__fm27__*' THEN content END AS receipt,tool_calls
    FROM messages WHERE (tool_name GLOB 'mcp__fm27__*' OR tool_calls LIKE '%mcp__fm27__%')"""


def recover_enrollment(db, src, since, cursor):
    # A new manager job can appear in game receipts before Hermes updates STATE.json.
    # Replay the affected sessions with independent context, including arguments paired across rows.
    for (branch,) in db.execute("SELECT branch FROM branches"):
        marker = "recovered-board-receipts:" + branch
        if value(db, marker):
            continue
        sessions = src.execute("""SELECT DISTINCT session_id FROM messages
            WHERE timestamp>=? AND id<=? AND tool_name IN ('mcp__fm27__get_status',
            'mcp__fm27__get_game_flow_state','mcp__fm27__manage_save_game') AND instr(content,?)>0""",
            (since, cursor, branch))
        for (session,) in sessions:
            ctx, pending = {}, {}
            for row in src.execute(TOOL_ROWS + " AND session_id=? AND timestamp>=? AND id<=? ORDER BY id",
                                   (session, since, cursor)):
                if row["role"] == "assistant":
                    pending.update(arguments(row))
                elif row["role"] == "tool" and row["tool_name"]:
                    record(db, row["tool_name"].removeprefix("mcp__fm27__"),
                           pending.pop(row["tool_call_id"], {}), unwrap(row["receipt"] or ""),
                           row, ctx, replay_branch=branch)
        save(db, marker, True)


def scoped_mail(db, src, since, start, cursor, scopes, replies=False, legacy=False):
    """A session must identify an enrolled save before its inbox can supply evidence."""
    rows = src.execute(
        """SELECT id, session_id, tool_name, timestamp, content FROM messages
        WHERE id>? AND id<=? AND timestamp>=? AND role='tool' AND tool_name IN (
        'mcp__fm27__get_status','mcp__fm27__get_game_flow_state','mcp__fm27__advance_game',
        'mcp__fm27__manage_save_game','mcp__fm27__get_inbox',?,?,?) ORDER BY id""",
        (
            start, cursor, since,
            "mcp__fm27__respond_inbox_message" if replies else None,
            "mcp__fm27__list_inbox_messages" if legacy else None,
            "mcp__fm27__get_inbox_message" if legacy else None,
        ),
    )
    for row in rows:
        session = row["session_id"]
        name = row["tool_name"].removeprefix("mcp__fm27__")
        if legacy and name in ("list_inbox_messages", "get_inbox_message"):
            name = "get_inbox"
        out = unwrap(row["content"] or "")
        if not isinstance(out, dict):
            scopes.pop(session, None)
            continue
        data = out.get("data") or {}
        if name != "get_inbox":
            flow = (
                out
                if name == "get_status"
                else data
                if name == "get_game_flow_state"
                else out.get("flowState")
            )
            scopes.pop(session, None)
            if isinstance(flow, dict) and flow.get("isLoaded") is True:
                scopes[session] = [
                    flow.get(k) for k in ("saveBranchKey", "clubName", "currentDate")
                ]
            if name != "respond_inbox_message":
                continue
        if (
            session not in scopes
            or not isinstance(data, dict)
            or out.get("ok") is False
        ):
            continue
        branch, club, day = scopes[session]
        if not all(isinstance(s, str) and s for s in (branch, club, day)):
            continue
        if len(day) != 10 or accepted(db, branch) != club:
            continue
        try:
            dt.date.fromisoformat(day)
        except (ValueError, TypeError):
            continue
        yield row, name, out, branch, club, day


def training_receipts(db, src, since, cursor, reports=False):
    # An independent cursor allows a bounded first pass on previously enrolled careers.
    prefix = "reports_v2_" if reports else "training_"
    start = value(db, prefix + "cursor", max(0, cursor - (60000 if reports else 15000)))
    if start >= cursor:
        return
    scopes = value(db, prefix + "scopes", {})
    for row, _, out, branch, club, day in scoped_mail(
        db, src, since, start, cursor, scopes
    ):
        session, data = row["session_id"], out.get("data") or {}
        body = evidence.report(data, club) if reports else coaching.feedback(data)
        if not body:
            continue
        packet = {
            "id": key("report_mail" if reports else "training", session, row["id"]),
            "at": stamp(row["timestamp"]),
            "branch": branch,
            "club": club,
            "day": day,
            "kind": "coach_report" if reports else "training_feedback",
            "attempt": "",
            "body": body,
        }
        ingest(db, packet)
        if reports and (relations := evidence.groups(data, body)):
            ingest(
                db, dict(packet, id=key("groups", session, row["id"]), body=relations)
            )
    save(db, prefix + "cursor", cursor)
    save(db, prefix + "scopes", dict(list(scopes.items())[-32:]))


def transfer_receipts(db, src, since, cursor):
    # Revisit earlier careers once. Bound each pass so a backlog cannot hold
    # the shared writer lock indefinitely or change the main import cursor.
    start = value(db, "transfer_cursor")
    if start is None:
        start = src.execute(
            "SELECT COALESCE(MAX(id),0) FROM messages WHERE timestamp<?", (since,)
        ).fetchone()[0]
    if start >= cursor:
        return
    end = min(cursor, start + 5000)
    scopes = value(db, "transfer_scopes", {})
    for row, name, out, branch, club, day in scoped_mail(
        db, src, since, start, end, scopes, replies=True
    ):
        if name == "get_inbox":
            body = transfers.mail(out.get("data") or {}, club)
        else:
            body = transfers.confirmation(out, club)
            if body:
                mid = out.get("messageId") or transfers.original_message_id(src, row)
                if not mid or not str(mid).isdigit():
                    continue
                body["mid"] = str(mid)
        if body:
            ingest(
                db,
                {
                    "id": key("transfer", row["session_id"], row["id"]),
                    "at": stamp(row["timestamp"]),
                    "branch": branch,
                    "club": club,
                    "day": day,
                    "kind": "transfer",
                    "attempt": "",
                    "body": body,
                },
            )
    save(db, "transfer_cursor", end)
    save(db, "transfer_scopes", dict(list(scopes.items())[-32:]))


def training_edits(db, src, since, cursor):
    start = value(db, "edit_cursor", max(0, cursor - 60000))
    if start >= cursor:
        return
    for row in src.execute(
        """SELECT id,session_id,tool_call_id FROM messages
        WHERE id>? AND id<=? AND timestamp>=? AND role='tool'
        AND tool_name='mcp__fm27__propose_training_change' ORDER BY id""",
        (start, cursor, since),
    ):
        sid = row["session_id"]
        ref = key("hermes", sid, row["id"])
        found = db.execute(
            "SELECT at,branch,club,day,body FROM packets WHERE id=? AND kind='operation'",
            (ref,),
        ).fetchone()
        if not found:
            continue
        at, branch, club, day, raw = found
        receipt = json.loads(raw)
        if receipt.get("tool") != "propose_training_change":
            continue
        for (calls,) in src.execute(
            """SELECT tool_calls FROM messages WHERE session_id=? AND id<? AND id>=?
                AND role='assistant' AND tool_calls LIKE '%propose_training_change%' ORDER BY id DESC LIMIT 5""",
            (sid, row["id"], row["id"] - 40),
        ):
            try:
                entries = json.loads(calls)
            except (TypeError, ValueError):
                continue
            fn = next(
                (
                    e.get("function")
                    for e in entries or []
                    if isinstance(e, dict)
                    and (e.get("id") or e.get("call_id")) == row["tool_call_id"]
                ),
                None,
            )
            if not fn or fn.get("name") != "mcp__fm27__propose_training_change":
                continue
            args = fn.get("arguments")
            if isinstance(args, str):
                try:
                    args = json.loads(args)
                except ValueError:
                    continue
            if isinstance(args, dict) and (edit := evidence.edit_args(args)):
                ingest(
                    db,
                    {
                        "id": key("edit", ref),
                        "branch": branch,
                        "club": club,
                        "day": day,
                        "at": at,
                        "kind": "training_edit",
                        "attempt": "",
                        "body": dict(
                            edit,
                            receipt=receipt["operationId"],
                            status=receipt["status"],
                        ),
                    },
                )
            break
    save(db,"edit_cursor",cursor)


def tool_rows(db, source, since):
    src = sqlite3.connect(f"file:{source}?mode=ro", uri=True, timeout=3)
    src.row_factory = sqlite3.Row
    try:
        cursor = value(db, "hermes_cursor")
        if cursor is None:
            cursor = src.execute(
                "SELECT COALESCE(MAX(id),0) FROM messages WHERE timestamp<?", (since,)
            ).fetchone()[0]
        recover_enrollment(db, src, since, cursor)
        rows = src.execute(TOOL_ROWS + " AND id>? ORDER BY id LIMIT 1000", (cursor,))
        for row in rows:
            session = row["session_id"]
            if row["role"] == "assistant":
                for call_id, args in arguments(row):
                    save(db, "args:" + session + ":" + call_id, args)
            elif row["tool_name"] and row["role"] == "tool":
                argname = "args:" + session + ":" + str(row["tool_call_id"])
                ctx = value(db, "context:" + session, {})
                record(
                    db,
                    row["tool_name"].removeprefix("mcp__fm27__"),
                    value(db, argname, {}),
                    unwrap(row["receipt"] or ""),
                    row,
                    ctx,
                )
                save(db, "context:" + session, ctx)
                db.execute("DELETE FROM meta WHERE name=?", (argname,))
            cursor = row["id"]
        training_receipts(db, src, since, cursor)
        save(db, "hermes_cursor", cursor)
    finally:
        src.close()


def documents(db, workspace, state, since):
    branch = state.get("save_branch_key", "")
    club = accepted(db, branch)
    if not club:
        return
    root = workspace / "reports" / "matches" / branch
    cutoff = value(db, "first_game_day")
    if cutoff is None:
        cutoff = state.get("game_date")
        if cutoff:
            save(db, "first_game_day", cutoff)
    for path in sorted(root.glob("*.md")):
        day = path.name[:10]
        if not cutoff or day < cutoff or path.stat().st_mtime < since:
            continue
        try:
            dt.date.fromisoformat(day)
        except ValueError:
            continue
        text = path.read_text()[:60000]
        ingest(
            db,
            {
                "id": key("report", branch, path.name, text, path.stat().st_mtime_ns),
                "at": stamp(path.stat().st_mtime),
                "kind": "report",
                "day": day,
                "branch": branch,
                "club": club,
                "body": {"name": path.name, "text": text},
            },
        )


def sync(database, workspace, source):
    initialize(database)
    with connect(database) as db:
        since = value(db, "collection_since")
        if since is None:
            since = time.time()
            save(db, "collection_since", since)
        state = read_history(db, workspace)
        verified = (Path("/var/lib/fm27-career-archive/season-summaries.json")
                    if database == "postgres" else Path(database).with_name("season-summaries.json"))
        if verified.exists():
            for item in json.loads(verified.read_text()):
                db.execute(
                    "INSERT INTO history VALUES(?,?,?) ON CONFLICT(season,club) DO UPDATE SET summary=excluded.summary WHERE history.summary<>excluded.summary",
                    (item["season"], item["club"], item["summary"]),
                )
                save(
                    db, "source:" + item["season"] + ":" + item["club"], item["source"]
                )
                save(db, "order:" + item["season"] + ":" + item["club"], item["order"])
        save(db, "current_club", state.get("club"))
        tactic = state.get("tactic")
        upcoming = state.get("next_match")
        board = {
            "branch": state.get("save_branch_key"),
            "club": state.get("club"), "day": state.get("game_date"),
            "tactic": tactic if isinstance(tactic, dict) else {},
            "next": upcoming if isinstance(upcoming, dict) else {},
        }
        save(db, "coaching_board", board)
        recruitment.sync(db, workspace, state)
        goals.sync(db, workspace)
        documents(db, workspace, state, since)
        tool_rows(db, source, since)
    # Transfer evidence is independent of collection and coaching.
    try:
        with (
            connect(database) as db,
            closing(
                sqlite3.connect(f"file:{source}?mode=ro", uri=True, timeout=3)
            ) as src,
        ):
            src.row_factory = sqlite3.Row
            transfer_receipts(db, src, since, value(db, "hermes_cursor", 0))
    except Exception:
        logging.getLogger(__name__).exception("FM27 transfer evidence skipped")
    # Keep historical mail replay independent of the live coaching and transfer cursors.
    try:
        with (
            connect(database) as db,
            closing(
                sqlite3.connect(f"file:{source}?mode=ro", uri=True, timeout=3)
            ) as src,
        ):
            src.row_factory = sqlite3.Row
            manager_awards.sync(db, src, since, value(db, "hermes_cursor", 0), scoped_mail)
    except Exception:
        logging.getLogger(__name__).exception("FM27 manager evidence skipped")
    # The brief must never block archival, save receipts or owner goal changes.
    try:
        with connect(database) as db:
            cursor = value(db, "hermes_cursor", 0)
            with closing(
                sqlite3.connect(f"file:{source}?mode=ro", uri=True, timeout=3)
            ) as src:
                src.row_factory = sqlite3.Row
                training_receipts(db, src, since, cursor, reports=True)
                training_edits(db, src, since, cursor)
    except Exception:
        logging.getLogger(__name__).exception("FM27 extra evidence skipped")
    try:
        with connect(database) as db:
            snapshot = {}
            brief = coaching.build(db, state, snapshot)
            if snapshot:
                try:
                    snapshot["mandate"] = board_expectations.priorities(db, snapshot)
                    brief += board_expectations.briefing(snapshot["mandate"])
                except Exception:
                    logging.getLogger(__name__).exception("FM27 board brief skipped")
                try:
                    advanced = insights.review(db, snapshot, state, workspace)
                    brief += insights.brief(advanced)
                    snapshot["review"] = advanced
                except Exception:
                    logging.getLogger(__name__).exception(
                        "FM27 advanced review skipped"
                    )
            if value(db, "coaching_analysis") != snapshot:
                save(db, "coaching_analysis", snapshot)
            delivery = snapshot
            try:
                delivery, brief = depth_delivery(db, state, snapshot, brief)
            except (KeyError, TypeError, ValueError, OSError, OverflowError):
                logging.getLogger(__name__).exception("FM27 depth projection skipped")
        coaching.publish(workspace, state, brief, snapshot=delivery)
        if snapshot.get("review"):
            try:
                with connect(database) as db:
                    youth = academy.build(db, snapshot, workspace)
                    if value(db, "academy_analysis") != youth:
                        save(db, "academy_analysis", youth)
                academy.publish(workspace, state, youth)
            except Exception:
                logging.getLogger(__name__).exception("FM27 academy skipped")
    except Exception:
        logging.getLogger(__name__).exception("FM27 coaching brief skipped")


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("database")
    p.add_argument("workspace", type=Path)
    p.add_argument("source", type=Path)
    args = p.parse_args()
    sync(args.database, args.workspace, args.source)
