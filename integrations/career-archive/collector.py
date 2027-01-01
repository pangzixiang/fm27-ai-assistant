"""Pull read-only FM27 observations from the LAN and commit them with the cursor."""

import argparse
import copy
import datetime as dt
import json
import logging
import os
import time
import uuid
from urllib import request

from archive import connect, encode, ingest, initialize, key

logger = logging.getLogger(__name__)
CURSOR = "collector:cursor"
LIVE_FIELDS = [
    "matchId",
    "minute",
    "homeTeam",
    "awayTeam",
    "homeScore",
    "awayScore",
    "lineup",
    "bench",
    "stats",
    "liveStats",
    "activeTacticSlot",
    "tacticSlots",
    "mentality",
]


class MCP:
    def __init__(self, url):
        self.url = url
        self.session = ""
        self.schemas = None
        self.http = request.build_opener(request.ProxyHandler({}))

    def rpc(self, method, params):
        headers = {
            "Accept": "application/json, text/event-stream",
            "Content-Type": "application/json",
        }
        if self.session:
            headers["Mcp-Session-Id"] = self.session
        payload = {"jsonrpc": "2.0", "id": 1, "method": method, "params": params}
        req = request.Request(self.url, encode(payload).encode(), headers)
        # A full table can spend tens of seconds behind a game write. Do not
        # start the next poll while FM27 is still building the previous table.
        table = (
            method == "tools/call"
            and params.get("name") == "get_schedule_and_standings"
        )
        with self.http.open(req, timeout=75 if table else 18) as response:
            self.session = response.headers.get("Mcp-Session-Id", self.session)
            if response.headers.get_content_type() == "text/event-stream":
                data = next(
                    (
                        line[5:].strip()
                        for line in response
                        if line.startswith(b"data:")
                    ),
                    None,
                )
                if not data:
                    raise ValueError("MCP returned an empty event")
                envelope = json.loads(data)
            else:
                envelope = json.load(response)
        if "error" in envelope:
            raise RuntimeError(envelope["error"].get("message", "RPC failed"))
        return envelope["result"]

    def read(self, name, args=None):
        if not self.session:
            self.rpc(
                "initialize",
                {
                    "protocolVersion": "2025-03-26",
                    "capabilities": {},
                    "clientInfo": {"name": "fm27-career-pull", "version": "1"},
                },
            )
            self.schemas = None
        table_flags = {"include_league_table", "include_competition_tables"}
        wants_table = name == "get_schedule_and_standings" and table_flags.intersection(args or {})
        wants_confidence = (
            name == "get_club_management"
            and (args or {}).get("section") == "confidence"
        )
        passive = name in {
            "get_player_detail",
            "get_transfers_and_contracts",
            "get_club_management",
            "get_opponent_intel",
            "get_inbox",
            "get_training",
            "get_registration_and_numbers",
            "get_ige",
            "search_database",
        }
        if wants_table or wants_confidence or passive or name == "wait_for_match_event":
            if self.schemas is None:
                self.schemas = {
                    t["name"]: t["inputSchema"]["properties"]
                    for t in self.rpc("tools/list", {})["tools"]
                }
            props = self.schemas.get(name, {})
            # Unknown sections can fall back to a different screen on older MCPs.
            if (
                name == "get_club_management"
                and (args or {}).get("section") == "career_profile"
                and (
                    "allow_navigation" not in props
                    or "career_profile" not in props.get("section", {}).get("enum", [])
                    or ("player_id" in args and "player_id" not in props)
                )
            ):
                return {"unsupported": True}
            if passive and "allow_navigation" in props:
                args = dict(args or {}, allow_navigation=False)
            elif passive and (
                name != "get_club_management"
                or (args or {}).get("section") in {
                    "board_and_vision", "responsibilities", "job_centre"
                }
            ):
                return {"data": {}}  # Older builds can move the foreground UI.
            if name == "wait_for_match_event" and "history_mode" in props:
                args = dict(args or {}, history_mode="incremental")
            if wants_table:
                args = {k: v for k, v in args.items() if k not in table_flags or k in props}
            if wants_confidence and "confidence" not in props.get("section", {}).get(
                "enum", []
            ):
                return {"data": {}}
        r = self.rpc("tools/call", {"name": name, "arguments": args or {}})
        v = r.get("structuredContent") or json.loads(r["content"][0]["text"])
        if (
            r.get("isError")
            or v.get("ok") is False
            or v.get("status") == "Busy"
            or v.get("transient")
        ):
            raise RuntimeError(f"{name}: {v.get('status', 'incomplete')}")
        return v


def ready(f):
    return (
        f.get("isLoaded")
        and not f.get("isProcessing")
        and not f.get("isSaving")
        and f.get("currentDate")
        and f.get("clubName")
        and f.get("stage") != "MatchReplay"
    )


def scope(f):
    return tuple(
        f.get(k)
        for k in (
            "saveBranchKey",
            "clubName",
            "currentDate",
            "isDuringMatch",
            "matchId",
        )
    )


# One extra read per idle poll. Do not open pages, read mail or delay live events.
PREPARATION = {
    "get_training": (
        {"section": "overview", "include_individual": True},
        ("weeklySchedule", "individualFields", "individualPlans", "isDelegatedToStaff"),
    ),
    "get_squad": ({"limit": 28}, ("players", "fields", "total", "development")),
    "get_tactics": (
        {"section": "overview"},
        ("starters", "starterFields", "ip", "oop", "effectiveness"),
    ),
    "get_opponent_intel": (
        {
            "include_squad": False,
            "include_recent_matches": True,
            "include_report_page": False,
            "include_inbox_reports": False,
            "include_opposition_instructions": False,
        },
        (
            "opponentName",
            "matchDate",
            "competition",
            "isHomeMatch",
            "leaguePosition",
            "inPossessionFormation",
            "outOfPossessionFormation",
            "tacticalStyle",
            "pressingTendency",
            "recentForm",
            "topScorer",
            "topAssists",
            "recentMatches",
        ),
    ),
}


def roster(read, group):
    """Read an atomic membership list. Discard partial or mixed pages."""
    rows, extra, seen = [], [], set()
    first = None
    while True:
        args = {
            "filter": group,
            "limit": 128,
            "offset": len(rows),
            "include_development": True,
        }
        data = read("get_squad", args)["data"]
        if data.get("squadTruncated"):
            raise ValueError("Incomplete FM27 roster")
        batch = data["players"]
        signature = (data["total"], data.get("rosterKey"), data["fields"])
        if first is None:
            first = signature
        if first != signature or data.get("offset", 0) != len(rows):
            raise ValueError("Squad changed during scan")
        for r in batch:
            if len(r) != 16 or type(r[0]) is not int or r[0] <= 0 or r[0] in seen:
                raise ValueError("Incomplete or duplicated player")
            seen.add(r[0])
        rows.extend(batch)
        extra.extend(data.get("development") or [])
        if len(rows) == first[0] and not data.get("hasMore"):
            return dict(data, players=rows, development=extra, offset=0)
        if (
            not batch
            or len(rows) >= first[0]
            or not first[1]
            or not data.get("hasMore")
            or data.get("nextOffset") != len(rows)
        ):
            raise ValueError("No verified continuation for squad")


ACADEMY = {
    "youth": None,
    "reserves": None,
    "loans": (
        "get_inbox",
        {"mode": "alerts"},
        ("playersOutOnLoan", "daysUntilYouthIntake", "developmentOnesToWatch"),
    ),
    "mentors": ("get_training", {"section": "mentoring"}, ("groups",)),
    "staff": (
        "get_club_management",
        {"section": "finances_and_staff"},
        (
            "staff",
            "categoryCoverage",
            "staffBudgetSummary",
            "departments",
            "transferBudgetText",
            "wageBudgetRemainingText",
        ),
    ),
    "board": (
        "get_club_management",
        {"section": "board_and_vision"},
        ("visionObjectives", "availableRequestCategories"),
    ),
}


def idle_daily(flow):
    return (
        flow.get("stage") == "Daily"
        and not flow.get("isDuringMatch")
        and not flow.get("isProcessing")
        and not flow.get("isSaving")
        and not flow.get("activeDialog")
        and not flow.get("activeConversationType")
    )


PROFILE_ROWS = {
    "milestones": (
        ("text", "detail"),
        ("date", "category", "text", "detail", "club", "otherClub"),
    ),
    "jobs": (
        ("year", "club"),
        ("year", "club", "league", "position", "awards", "trophies"),
    ),
    "wonAwards": (("title",), ("title", "period", "club", "league")),
    "timeline": (
        ("title", "subtitle", "description"),
        ("year", "club", "title", "subtitle", "description"),
    ),
    "seasons": (
        ("year", "club"),
        ("year", "club", "division", "nation", "transfer", "apps", "goals"),
    ),
}


def career_profile(read, flow, player_id=None):
    """Read the current manager or one native squad ID without navigating."""
    if not ready(flow) or not idle_daily(flow) or not flow.get("saveBranchKey"):
        raise ValueError("No idle career")
    args = {"section": "career_profile", "allow_navigation": False}
    if player_id is not None:
        if type(player_id) is not int or not 0 < player_id <= 2147483647:
            raise ValueError("Invalid player ID")
        args["player_id"] = player_id
    reply = read("get_club_management", args)
    if not isinstance(reply, dict):
        raise TypeError("Missing career reply")
    if reply.get("unsupported") is True:
        return None
    data = reply.get("data")
    if (
        not isinstance(data, dict)
        or any(
            v.get("error") or v.get("truncated") or v.get("ok") is False
            for v in (reply, data)
        )
        or data.get("found") is not True
        or data.get("branch") != flow["saveBranchKey"]
        or data.get("day") != flow["currentDate"]
        or (player_id is not None and data.get("id") != player_id)
        or not isinstance(data.get("name"), str)
        or not data["name"].strip()
    ):
        raise ValueError("Unverified career profile")
    profile = {k: data[k] for k in ("found", "branch", "day", "name")}
    for k in (
        "id",
        "age",
        "awardCount",
        "honoursCount",
        "milestoneCount",
        "milestoneAwardCount",
        "milestoneHonoursCount",
    ):
        if (v := data.get(k)) is not None:
            if type(v) is not int or v < 0:
                raise ValueError("Invalid career count")
            profile[k] = v
    for k in (
        "national",
        "knownFor",
        "style",
        "description",
        "biography",
        "biographyStats",
        "biographyMilestones",
    ):
        if (v := data.get(k)) is not None:
            if not isinstance(v, str):
                raise ValueError("Invalid career text")
            profile[k] = v
    for section, (identity, fields) in PROFILE_ROWS.items():
        rows, flag = data.get(section), section + "Truncated"
        if section == "wonAwards" and section not in data and flag not in data:
            continue
        # The native reader reports its own list caps explicitly. Preserve them
        # even when a truncated list is empty. A truncated transport is rejected.
        if not isinstance(rows, list) or type(data.get(flag)) is not bool:
            raise ValueError("Missing career list")
        if (
            section == "milestones"
            and not data[flag]
            and profile.get("milestoneCount", 0) > len(rows)
        ):
            raise ValueError("Incomplete career milestones")
        if rows and (
            (player_id is not None and section in ("jobs", "timeline", "wonAwards"))
            or (player_id is None and section == "seasons")
        ):
            raise ValueError("Wrong career type")
        clean = []
        for row in rows:
            if (
                not isinstance(row, dict)
                or any(
                    row.get(k) is not None and not isinstance(row[k], str)
                    for k in fields
                )
                or not any((row.get(k) or "").strip() for k in identity)
            ):
                raise ValueError("Incomplete career row")
            if section == "wonAwards" and not (row.get("period") or "").strip():
                raise ValueError("Missing award period")
            item = {k: row[k] for k in fields if row.get(k) is not None}
            if section == "milestones" and row.get("transfer") is not None:
                if type(row["transfer"]) is not bool:
                    raise ValueError("Invalid transfer flag")
                item["transfer"] = row["transfer"]
            clean.append(item)
        profile[section], profile[flag] = clean, data[flag]
    return profile


def queue_profiles(cursor, ids):
    # JSON object keys remain strings after a collector restart. Zero is a new
    # request, a positive timestamp is its retry, None retires it for the month.
    for pid in ids:
        if type(pid) is int and 0 < pid <= 2147483647:
            cursor["players"].setdefault(str(pid), 0)


def profile_cursor(state, flow, snapshot):
    day = flow["currentDate"]
    token = key(flow["saveBranchKey"], flow["clubName"], day[:7])
    if state.get("profiles", {}).get("month") != token:
        cursor = state["profiles"] = {"month": token, "players": {}}
        # Bootstrap an already running career even if this month's normal
        # detail queues have drained. The save supplies IDs only, never content.
        if (
            isinstance(snapshot, dict)
            and isinstance(snapshot.get("players"), list)
            and snapshot.get("branch") == flow["saveBranchKey"]
            and snapshot.get("club") == flow["clubName"]
            and isinstance(snapshot.get("day"), str)
            and day[:7] == snapshot["day"][:7]
            and snapshot["day"] <= day
        ):
            queue_profiles(
                cursor,
                (p.get("id") for p in snapshot["players"] if isinstance(p, dict)),
            )
    return state["profiles"]


def sample_profile(read, state, flow, record, now):
    if not idle_daily(flow):
        return False
    cursor = state["profiles"]
    day = flow["currentDate"]
    if now < cursor.get("unsupportedUntil", 0):
        return False
    pid = None
    if cursor.get("managerDay") == day or (
        cursor.get("failedDay") == day and now < cursor["managerRetry"]
    ):
        # Give existing detail reads the first turn and alternate when both
        # queues have work. Never add a second read to an idle scheduling slot.
        details_pending = state.get("players") or state.get("academyQueue")
        if details_pending and not cursor.get("turn"):
            return False
        pid = next(
            (k for k, v in cursor["players"].items() if v is not None and now >= v),
            None,
        )
        if pid is None:
            return False
        cursor["turn"] = False
    try:
        profile = career_profile(read, flow, int(pid) if pid else None)
    except (KeyError, TypeError, ValueError, RuntimeError, OSError):
        if pid:
            cursor["players"][pid] = now + 180 if not cursor["players"][pid] else None
        else:
            cursor.update(failedDay=day, managerRetry=now + 180)
        return True
    if profile is None:
        cursor["unsupportedUntil"] = now + 300
    elif pid:
        record("player_profile", profile)
        cursor["players"][pid] = None
    else:
        record("manager_profile", profile)
        cursor["managerDay"] = day
    return True


def mentoring_groups(reply):
    # An explicit empty list is an observation. Missing or malformed groups
    # must not replace the last observation or mark the day as collected.
    data = reply["data"]
    if not isinstance(data, dict) or any(
        obj.get("truncated") or obj.get("error") or obj.get("ok") is False
        for obj in (reply, data)
    ):
        raise ValueError("Incomplete mentoring response")
    groups = data.get("groups")
    if not isinstance(groups, list):
        raise TypeError("Missing mentoring groups")
    clean, seen = [], set()
    for group in groups:
        if not isinstance(group, dict) or not isinstance(group.get("name", ""), str):
            raise TypeError("Malformed mentoring group")
        if "index" in group and type(group["index"]) is not int:
            raise TypeError("Malformed mentoring group index")
        if not group.get("name", "").strip():
            raise ValueError("Missing mentoring group identity")
        members = group.get("members")
        if not isinstance(members, list) or not members:
            raise ValueError("Missing mentoring group members")
        row = {k: group[k] for k in ("index", "name") if k in group}
        row["members"] = []
        for member in members:
            if (
                not isinstance(member, dict)
                or not isinstance(member.get("name"), str)
                or not member["name"].strip()
                or not isinstance(member.get("personality", ""), str)
                or type(member.get("playerId")) is not int
                or member["playerId"] <= 0
                or member["playerId"] in seen
            ):
                raise ValueError("Malformed or duplicate mentoring group member")
            seen.add(member["playerId"])
            row["members"].append(
                {
                    k: member[k]
                    for k in ("name", "playerId", "personality")
                    if k in member
                }
            )
        clean.append(row)
    return clean


def academy(read, state, flow, record, now):
    if not idle_daily(flow):
        return False
    day = flow["currentDate"]
    month = key(flow["clubName"], day[:7], state.get("epoch"))
    if state.get("academyMonth") != month:
        state.update(
            academyMonth=month,
            academyDone={},
            academyRetry={},
            academyQueue=[],
            academyRead=[],
            academyFailures={},
        )
    done, retry = state["academyDone"], state["academyRetry"]
    for name, spec in ACADEMY.items():
        if (
            now < retry.get(name, 0)
            or done.get(name) == day
            or (name == "staff" and name in done)
        ):
            continue
        try:
            if spec is None:
                data = roster(read, name)
                for r in data["players"]:
                    if (
                        r[0] not in state["academyQueue"]
                        and r[0] not in state["academyRead"]
                    ):
                        state["academyQueue"].append(r[0])
            else:
                tool, args, fields = spec
                reply = read(tool, args)
                data = (
                    {"groups": mentoring_groups(reply)}
                    if name == "mentors"
                    else reply["data"]
                )
                if (
                    name == "board"
                    and not data.get("isPageOpen")
                    and not data.get("visionObjectives")
                ):
                    retry[name] = now + 180
                    return True
                data = {k: data[k] for k in fields if k in data}
                if not data:
                    raise ValueError("No academy fields")
            record("academy", dict(section=name, **data))
            done[name] = day
        except (KeyError, TypeError, OSError, ValueError, RuntimeError) as exc:
            retry[name] = now + 180
            logger.warning("Academy %s unavailable (%s)", name, type(exc).__name__)
        return True
    return False


def prepare(read, state, flow, record, now):
    if not idle_daily(flow):
        return False
    token = key(
        flow["currentDate"],
        flow["clubName"],
        state.get("epoch"),
        state.get("lastReport"),
    )
    if state.get("prepToken") != token:
        state.update(prepToken=token, prepDone=[], prepRetry={})
    retries = state.setdefault("prepRetry", {})
    for tool, (args, fields) in PREPARATION.items():
        if tool in state["prepDone"] or now < retries.get(tool, 0):
            continue
        try:
            data = (
                roster(read, "all")
                if tool == "get_squad"
                else read(tool, args).get("data") or {}
            )
        except (OSError, KeyError, TypeError, ValueError, RuntimeError):
            data = {}
        if isinstance(data, dict) and data.get(fields[0]):
            record(
                "preparation",
                {"tool": tool, "token": token, **{k: data.get(k) for k in fields}},
            )
        elif tool not in retries:
            retries[tool] = now + 60
            return True
        state["prepDone"].append(tool)
        return True
    return False


def competition_tables(schedule, club):
    """Only accept complete native rankings for our club, independently of domestic results."""
    division = (schedule.get("leagueStandingSummary") or "").split("·")[0].strip()
    for table in schedule.get("competitionTables") or []:
        name = table.get("competition")
        rows = table.get("rows") or []
        if not name or name == division or not 2 <= len(rows) <= 128:
            continue
        teams = {r.get("team") for r in rows}
        if not all(teams) or len(teams) != len(rows) or club not in teams:
            continue
        if all(
            row.get("position") == index
            and isinstance(row.get("points"), int)
            and isinstance(row.get("played"), int)
            and row["played"] >= 0
            for index, row in enumerate(rows, 1)
        ):
            yield name, rows


def sample(read, old, prefix, now, observation=None, snapshot=None):
    if observation is None:
        observation = read("get_game_flow_state")
    flow = observation.get("data") or {}
    branch = flow.get("saveBranchKey") or ""
    if not ready(flow) or not branch.startswith(prefix):
        return old, []
    day = flow["currentDate"]
    s = copy.deepcopy(old) if old.get("branch") == branch else {"branch": branch}
    packets = []
    profile_poll = False

    def record(kind, body):
        packets.append(
            {
                "id": uuid.uuid4().hex,
                "at": dt.datetime.now(dt.UTC).isoformat(),
                "kind": kind,
                "body": body,
                "day": day,
                "club": flow["clubName"],
                "branch": branch,
                "attempt": s.get("attempt", ""),
            }
        )

    epoch = observation.get("stateEpoch")
    if epoch != s.get("epoch"):
        s.update(epoch=epoch, cursor=0)
        if flow.get("isDuringMatch"):
            s["live"] = False
    if flow.get("isDuringMatch"):
        fixture = flow.get("matchId")
        if not fixture:
            return old, []
        if not s.get("live") or fixture != s.get("fixture"):
            s.update(
                live=True,
                fixture=fixture,
                attempt=uuid.uuid4().hex,
                kickoffDay=day,
                settling="",
                lastLive="",
            )
            record("kickoff", {"fixture": fixture})
        cursor = s.get("cursor", 0)
        batch = read(
            "wait_for_match_event",
            {"since_seq": cursor, "timeout_seconds": 0, "limit": 200},
        )
        events = batch.get("events") or []
        if events:
            current = [e for e in events if e.get("matchId") == fixture]
            if current:
                record(
                    "events",
                    {
                        "fixture": fixture,
                        "events": current,
                        "epoch": epoch,
                        "gap": bool(batch.get("gap") or (cursor and events[0]["seq"] > cursor + 1)),
                    },
                )
        if events or batch.get("cursorReset"):
            s["cursor"] = batch["cursorSeq"]
        live = read("get_live_match_state")["data"]
        if live.get("isDuringMatch") and live.get("matchId") == fixture:
            marker = "|".join(
                str(live[k]) if live.get(k) is not None else ""
                for k in (
                    "minute",
                    "homeScore",
                    "awayScore",
                    "activeTacticSlot",
                    "subsUsed",
                )
            )
            if live.get("mentality") or live.get("lineup"):
                marker += "|" + key(
                    live.get("mentality"),
                    [
                        row[:3]
                        for row in live.get("lineup") or []
                        if isinstance(row, list)
                    ],
                )
            if marker != s["lastLive"]:
                record("live", {k: live.get(k) for k in LIVE_FIELDS})
                s["lastLive"] = marker
        # The result of a later match or reload must never be attributed to this attempt.
        check = read("get_game_flow_state")
        if (
            check.get("stateEpoch") != epoch
            or check["data"].get("saveBranchKey") != branch
        ):
            return old, []
        return s, packets

    if day != s.get("day") or s.get("live") or now >= s.get("nextSchedule", 0):
        schedule = read(
            "get_schedule_and_standings",
            {
                "future_count": 20,
                "include_league_table": True,
                "include_competition_tables": True,
            },
        )["data"]
        last = schedule.get("lastMatch") or {}
        match = last.get("matchId")
        match_day = last.get("matchDate")
        standing = schedule.get("leagueStandingSummary")
        if not s.get("anchored") and not s.get("live"):
            s.update(firstMatch=match, anchored=True)
            record("baseline", {"previous": match, "standing": standing})
        if (s.get("day") and day < s["day"]) or (
            match_day and s.get("lastMatchDate") and match_day < s["lastMatchDate"]
        ):
            record(
                "rewind",
                {"previous": s.get("day"), "lastMatch": match, "lastDate": match_day},
            )
            s.pop("profiles", None)
            s.update(
                academyMonth="",
                month="",
                windowPeriod="",
                confidenceDay="",
                confidenceKey="",
                confidenceRetry=0,
                lastReport="",
                competitionKeys={},
                prepToken="",
                attempt="",
                players=[],
                live=False,
                fixture="",
            )
        sig = f"{match}|{last.get('finalScore')}"
        pending = s.get("live")
        if pending and (
            not last.get("finalScore")
            or (match != s.get("fixture") and match_day != s.get("kickoffDay"))
        ):
            since = s.get("settling")
            if not isinstance(since, (int, float)):
                s["settling"] = now
            elif now - since >= 75:
                s.update(live=False, attempt="", fixture="", settling="")
        else:
            if (
                match
                and last.get("finalScore")
                and (match != s.get("firstMatch") or pending)
                and (sig != s.get("lastReport") or pending)
            ):
                record(
                    "result",
                    {
                        "match": last,
                        "standing": standing,
                        "fixture": s.get("fixture", ""),
                    },
                )
                s.update(lastReport=sig, attempt="", fixture="", anchored=True)
            rows = schedule.get("leagueTable") or []
            signature = key(day, standing, rows) if rows else None
            upcoming = schedule.get("upcomingFixtures") or []
            # Draws and postponements can change the cup schedule without moving the table.
            fixtures_key = key(upcoming)
            if (
                day != s.get("day")
                or fixtures_key != s.get("fixturesKey")
                or (signature and signature != s.get("leagueTableKey"))
                or standing != s.get("leagueSummary")
            ):
                record(
                    "standing",
                    {
                        "standing": standing,
                        "upcoming": upcoming,
                        "leagueTable": rows,
                    },
                )
            if signature:
                s["leagueTableKey"] = signature
            # A day can contain several kickoffs. Keep same-day corrections, but
            # retain the last complete table if FM switches to a knockout stage.
            previous = s.get("competitionKeys", {}) if day == s.get("day") else {}
            for name, ranking in competition_tables(schedule, flow["clubName"]):
                digest = key(flow["clubName"], ranking)
                if previous.get(name) != digest:
                    record("competition_table", {"competition": name, "rows": ranking})
                    previous[name] = digest
            s["competitionKeys"] = previous
            if s.get("day") != day:
                # A failed read must not delay a different game day's snapshot.
                s.get("academyRetry", {}).pop("mentors", None)
            s.update(
                leagueSummary=standing,
                fixturesKey=fixtures_key,
                live=False,
                settling="",
                day=day,
                lastMatchDate=match_day,
                nextSchedule=now + 35,
            )
    else:
        if idle_daily(flow):
            profile_cursor(s, flow, snapshot)
        period = day if day[5:] in ("01-31", "08-31") else day[:7]
        if (
            s.get("confidenceDay") != day or now >= s.get("nextConfidence", 0)
        ) and now >= s.get("confidenceRetry", 0):
            # The confidence section reads the managed team directly, without opening any game menus.
            try:
                feedback = (
                    read("get_club_management", {"section": "confidence"}).get("data")
                    or {}
                )
            except (OSError, ValueError, RuntimeError):
                feedback = {}
            if any(feedback.values()):
                signature = key(day, flow["clubName"], feedback)
                if signature != s.get("confidenceKey"):
                    record("confidence", feedback)
                s.update(
                    confidenceKey=signature,
                    confidenceDay=day,
                    nextConfidence=now + 300,
                    confidenceRetry=0,
                )
            else:
                s["confidenceRetry"] = now + 60
        elif prepare(read, s, flow, record, now) or academy(read, s, flow, record, now):
            pass
        elif s.get("month") != period:
            squad = roster(read, "all")
            if squad.get("players"):
                record("squad", squad)
                s.update(month=period, players=[row[0] for row in squad["players"]])
        elif s.get("windowPeriod") != period and now >= s.get("windowRetry", 0):
            offers = read("get_transfers_and_contracts", {"section": "offers"}).get(
                "data"
            )
            if offers and (offers.get("pageReady") or offers.get("offers")):
                record("window", offers)
                s["windowPeriod"] = period
            else:
                s["windowRetry"] = now + 180
        elif sample_profile(read, s, flow, record, now):
            profile_poll = True
        elif s.get("players") or (s.get("academyQueue") and idle_daily(flow)):
            if idle_daily(flow):
                s["profiles"]["turn"] = True
            is_academy = bool(
                s.get("academyQueue")
                and (not s.get("players") or not s.get("lastAcademy"))
                and idle_daily(flow)
            )
            s["lastAcademy"] = is_academy
            player = s["academyQueue" if is_academy else "players"].pop(0)
            try:
                detail = read("get_player_detail", {"query": str(player)})["data"]
            except (OSError, ValueError, KeyError, RuntimeError):
                detail = {}
            if str((detail or {}).get("id")) == str(player):
                if is_academy:
                    s["academyRead"].append(player)
                    record("academy", dict(detail, section="profile"))
                else:
                    record("player", detail)
            elif is_academy:
                failures = s.setdefault("academyFailures", {})
                count = failures[str(player)] = failures.get(str(player), 0) + 1
                if count < 3:
                    s["academyQueue"].append(player)
                else:
                    s["academyRead"].append(player)
                logger.warning("Skipping unverified academy detail (attempt %d)", count)
            elif not detail:
                s["players"].append(player)
                logger.warning(
                    "Player read pending; retrying after other squad members"
                )
        else:
            return old, []
    check = read("get_game_flow_state")
    if (
        (
            (
                profile_poll
                or (packets and packets[0]["kind"] in ("preparation", "academy"))
            )
            and not idle_daily(check["data"])
        )
        or not ready(check["data"])
        or scope(check["data"]) != scope(flow)
        or check.get("stateEpoch") != epoch
    ):
        return old, []
    for packet in packets:
        if packet["kind"] in ("squad", "preparation", "academy"):
            body = packet["body"]
            cursor = profile_cursor(s, flow, snapshot)
            queue_profiles(cursor, (r[0] for r in body.get("players") or []))
            queue_profiles(
                cursor,
                (
                    v.get("playerId")
                    for v in body.get("playersOutOnLoan") or []
                    if isinstance(v, dict)
                ),
            )
    return s, packets


def save(db, state, packets):
    for packet in packets:
        ingest(db, packet)
    db.execute(
        "INSERT INTO meta VALUES(?,?) ON CONFLICT(name) DO UPDATE SET value=excluded.value",
        (CURSOR, encode(state)),
    )


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--probe", action="store_true")
    args = parser.parse_args()
    mcp = MCP(os.environ["FM27_MCP_URL"])
    if args.probe:
        flow = mcp.read("get_game_flow_state")["data"]
        print({k: flow.get(k) for k in ("isLoaded", "currentDate", "stage")})
        return
    prefix = os.environ["FM27_BRANCH_PREFIX"].strip()
    if not prefix:
        raise ValueError("Missing career branch prefix")
    path = os.environ.get("ARCHIVE_DB", "/data/career.sqlite")
    initialize(path)
    with connect(path) as db:
        row = db.execute("SELECT value FROM meta WHERE name=?", (CURSOR,)).fetchone()
        state = json.loads(row[0]) if row else {}
        row = db.execute("SELECT value FROM meta WHERE name='save_snapshot'").fetchone()
        snapshot = json.loads(row[0]) if row else None
    failures = 0
    connected = False
    next_health = 0
    while True:
        try:
            observation = mcp.read("get_game_flow_state")
            now = time.time()
            if now >= next_health:
                flow = observation.get("data") or {}
                status = {
                    "at": dt.datetime.now(dt.UTC).isoformat(),
                    "loaded": bool(flow.get("isLoaded")),
                }
                if (flow.get("saveBranchKey") or "").startswith(prefix):
                    status.update(day=flow.get("currentDate"), stage=flow.get("stage"))
                with connect(path) as db:
                    db.execute(
                        "INSERT INTO meta VALUES(?,?) ON CONFLICT(name) DO UPDATE SET value=excluded.value",
                        ("collector:connection", encode(status)),
                    )
                next_health = now + 60
            current, packets = sample(
                mcp.read, state, prefix, now, observation, snapshot
            )
            if current != state or packets:
                with connect(path) as db:
                    save(db, current, packets)
                state = current
            if failures or not connected:
                logger.info("Polling FM27 over MCP")
                connected = True
            failures = 0
            delay = 3 if state.get("live") else 9
        except (OSError, ValueError, KeyError, RuntimeError, TimeoutError) as exc:
            mcp.session = ""
            failures += 1
            if failures in (1, 5) or failures % 60 == 0:
                logger.warning("Read unavailable (%s), keeping previous cursor", exc)
            delay = min(45, 3 * failures)
        time.sleep(delay)


if __name__ == "__main__":
    logging.basicConfig(level=logging.INFO)
    main()
