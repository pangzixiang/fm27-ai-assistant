"""Durable FM27 archive. All timestamps in the packet log are UTC."""

import datetime as dt
import hashlib
import json
import re
import sqlite3
from contextlib import contextmanager


def encode(value):
    return json.dumps(value, ensure_ascii=False, separators=(",", ":"), allow_nan=False)


def key(*parts):
    return hashlib.sha256(encode(parts).encode()).hexdigest()[:32]


def season(day):
    year = int(day[:4]) - (int(day[5:7]) < 7)
    return f"{year}/{str(year + 1)[-2:]}"


@contextmanager
def connect(path):
    if path == "postgres":
        from pgstore import writer

        with writer() as db:
            yield db
        return
    db = sqlite3.connect(path, timeout=15)
    db.row_factory = sqlite3.Row
    try:
        with db:
            yield db
    finally:
        db.close()


def initialize(path):
    if path == "postgres":
        return  # Schema provisioned by migrate.py before cutover.
    with connect(path) as db:
        db.execute("PRAGMA journal_mode=WAL")
        db.executescript("""
        CREATE TABLE IF NOT EXISTS goal_edits(id INTEGER PRIMARY KEY,base TEXT NOT NULL,content TEXT NOT NULL,
            status TEXT NOT NULL CHECK(status IN ('pending','applied','conflict')));
        CREATE TABLE IF NOT EXISTS branches(branch TEXT PRIMARY KEY,club TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS packets(id TEXT PRIMARY KEY,at TEXT NOT NULL,day TEXT NOT NULL,
            branch TEXT NOT NULL,club TEXT NOT NULL,attempt TEXT NOT NULL,kind TEXT NOT NULL,body TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS packets_scope ON packets(branch,kind,day,at);
        CREATE INDEX IF NOT EXISTS packets_attempt ON packets(attempt,kind);
        CREATE TABLE IF NOT EXISTS matches(attempt TEXT PRIMARY KEY,fixture TEXT NOT NULL,branch TEXT NOT NULL,
            club TEXT NOT NULL,day TEXT NOT NULL,at TEXT NOT NULL,official INTEGER NOT NULL,body TEXT NOT NULL);
        CREATE UNIQUE INDEX IF NOT EXISTS one_result ON matches(fixture) WHERE official=1;
        CREATE TABLE IF NOT EXISTS history(season TEXT,club TEXT,summary TEXT,PRIMARY KEY(season,club));
        CREATE TABLE IF NOT EXISTS meta(name TEXT PRIMARY KEY,value TEXT NOT NULL);
        """)


KINDS = {
    "academy",
    "expectations",
    "confidence",
    "preparation",
    "training_feedback",
    "coach_report",
    "training_edit",
    "transfer",
    "baseline",
    "kickoff",
    "live",
    "events",
    "result",
    "rewind",
    "squad",
    "manager_profile",
    "player_profile",
    "player",
    "standing",
    "competition_table",
    "operation",
    "decision",
    "story",
    "report",
    "window",
    "checkpoint",
    "schedule_read",
}


def validate(p):
    if (
        not isinstance(p, dict)
        or not isinstance(p.get("body"), dict)
        or p.get("kind") not in KINDS
    ):
        raise ValueError("Invalid record")
    for field, limit in (
        ("id", 128),
        ("branch", 200),
        ("club", 200),
        ("at", 50),
        ("day", 10),
    ):
        if not isinstance(p.get(field), str) or not 0 < len(p[field]) <= limit:
            raise ValueError("Invalid " + field)
    dt.date.fromisoformat(p["day"])
    timestamp = dt.datetime.fromisoformat(p["at"])
    if timestamp.utcoffset() != dt.timedelta(0):
        raise ValueError("UTC timestamp required")
    if not isinstance(p.get("attempt", ""), str) or len(p.get("attempt", "")) > 128:
        raise ValueError("Invalid attempt")
    if p["kind"] == "result":
        match = p["body"].get("match")
        if not isinstance(match, dict) or not all(
            isinstance(match.get(k), str) and match[k]
            for k in ("matchId", "matchDate", "opponentName", "finalScore")
        ):
            raise ValueError("Missing final match readback")
        dt.date.fromisoformat(match["matchDate"])


def ingest(db, p):
    validate(p)
    if p["kind"] == "events":
        body = p["body"]
        p = dict(
            p,
            body=dict(
                body,
                events=[
                    e
                    for e in body.get("events", [])
                    if isinstance(e, dict)
                    and body.get("fixture")
                    and e.get("matchId") == body["fixture"]
                ],
            ),
        )
    at = dt.datetime.fromisoformat(p["at"]).isoformat(timespec="microseconds")
    values = (
        p["id"],
        at,
        p["day"],
        p["branch"],
        p["club"],
        p.get("attempt", ""),
        p["kind"],
        encode(p["body"]),
    )
    added = db.execute(
        "INSERT INTO packets VALUES(?,?,?,?,?,?,?,?) ON CONFLICT DO NOTHING", values
    ).rowcount
    if not added:
        old = db.execute("SELECT * FROM packets WHERE id=?", (p["id"],)).fetchone()
        if tuple(old) != values:
            raise ValueError("Conflicting record id")
        return
    if db.execute(
        "SELECT 1 FROM branches WHERE branch=? AND club=?", (p["branch"], p["club"])
    ).fetchone():
        project(db, p, at)


def project(db, p, at):
    if p["kind"] not in {"result", "rewind", "checkpoint", "kickoff", "schedule_read"}:
        return
    # A save receipt and a match observation can arrive in either order. Rebuild from the
    # small lifecycle stream, never from the much larger minute/player tables.
    attempts = {}
    active = {}
    official = {}
    changed = {}
    proofs = {}
    kickoff = {}
    saved_attempt = {}
    schedule_reads = {}
    rows = db.execute("""SELECT p.* FROM packets p JOIN branches b USING(branch,club)
        WHERE kind IN ('result','rewind','checkpoint','kickoff','schedule_read') ORDER BY at,id""")
    for row in rows:
        branch = row["branch"]
        body = json.loads(row["body"])
        current = active.setdefault(branch, {})
        dirty = changed.setdefault(branch, set())
        kind = row["kind"]
        if kind == "schedule_read":
            schedule_reads[(branch, row["day"], body["checkpoint"])] = (row["at"], body["lastMatch"])
        elif kind == "kickoff":
            proofs.pop(branch, None)
            saved_attempt.pop(branch, None)
            kickoff[branch] = (row["attempt"], row["day"], body.get("fixture"))
        elif kind == "rewind":
            proofs.pop(branch, None)
            kickoff.pop(branch, None)
            saved_attempt.pop(branch, None)
            last_day = body.get("lastDate")
            for fixture, attempt in list(current.items()):
                day = attempts[attempt]["day"]
                if day > last_day if last_day else day >= row["day"]:
                    del current[fixture]
                    dirty.add(fixture)
        elif kind == "checkpoint":
            proof = body.get("lastMatch") or {}
            observed = kickoff.get(branch)
            read = schedule_reads.pop((branch, row["day"], row["id"]), None)
            # A pre-final schedule can still show yesterday's fixture. Only
            # discard it when this exact game's kickoff, final and subsequent
            # outside-match save agree. A later conflicting read still wins.
            if read and observed and body.get("outsideMatch") and read[1] == proof:
                attempt, day, match_id = observed
                final = attempts.get(attempt)
                if (
                    final and final["branch"] == branch
                    and final["day"] == day == row["day"]
                    and final["match"]["matchId"] == match_id
                    and current.get(final["fixture"]) == attempt
                    and proof.get("matchDate") and proof["matchDate"] < day
                    and read[0] < final["at"] < row["at"]
                ):
                    proof = {}
            proofs[branch] = proof
            if (
                not proof
                and observed
                and observed[1] == row["day"]
                and body.get("outsideMatch")
            ):
                saved_attempt[branch] = observed
            else:
                saved_attempt.pop(branch, None)
            latest_day = proof.get("matchDate") or row["day"]
            for fixture, attempt in list(current.items()):
                played = attempts[attempt]
                if played["day"] > latest_day:
                    del current[fixture]
                    dirty.add(fixture)
                elif (
                    proof.get("matchId") == played["match"]["matchId"]
                    and proof.get("finalScore") != played["match"]["finalScore"]
                ):
                    # The saved schedule can point back to an earlier playthrough.
                    candidates = [
                        k
                        for k, v in attempts.items()
                        if v["fixture"] == fixture
                        and v["branch"] == branch
                        and v["match"]["finalScore"] == proof.get("finalScore")
                    ]
                    if len(candidates) == 1:
                        current[fixture] = candidates[0]
                    else:
                        current.pop(fixture)
                    dirty.add(fixture)
            for fixture in dirty:
                if fixture in current:
                    official[fixture] = current[fixture]
                elif (
                    fixture in official
                    and attempts[official[fixture]]["branch"] == branch
                ):
                    del official[fixture]
            dirty.clear()
        else:
            match = body["match"]
            fixture = key(
                row["club"],
                match["matchDate"],
                match["opponentName"],
                (match.get("dataHubSummary") or {}).get("Competition", ""),
            )
            attempt = row["attempt"] or key("readback", row["id"])
            previous = current.get(fixture)
            if not row["attempt"] and previous and attempts[previous]["match"] == match:
                attempt = previous
            attempts[attempt] = {
                "fixture": fixture,
                "branch": branch,
                "club": row["club"],
                "day": match["matchDate"],
                "at": row["at"],
                "match": match,
                "body": row["body"],
            }
            current[fixture] = attempt
            dirty.add(fixture)
            proof = proofs.get(branch) or {}
            if (
                proof.get("matchId") == match["matchId"]
                and proof.get("finalScore") == match["finalScore"]
            ) or (
                saved_attempt.get(branch)
                == (attempt, match["matchDate"], match["matchId"])
            ):
                official[fixture] = attempt
    db.execute("DELETE FROM matches")
    db.executemany(
        "INSERT INTO matches VALUES(?,?,?,?,?,?,?,?)",
        (
            (
                attempt,
                v["fixture"],
                v["branch"],
                v["club"],
                v["day"],
                v["at"],
                int(official.get(v["fixture"]) == attempt),
                v["body"],
            )
            for attempt, v in attempts.items()
        ),
    )


def enroll(db, branch, club):
    if not branch or not club:
        return
    if db.execute(
        "INSERT INTO branches VALUES(?,?) ON CONFLICT DO NOTHING", (branch, club)
    ).rowcount:
        project(db, {"kind": "checkpoint"}, "")


def score(match, club):
    raw = match["finalScore"]
    m = re.fullmatch(r"(.*?)\s*(\d+)\s*[-–:]\s*(\d+)\s*(.*?)", raw)
    if not m:
        return None
    home, a, b, away = m.groups()
    if home.strip() == club:
        return int(a), int(b)
    if away.strip() == club:
        return int(b), int(a)
    return None


def read_history(db, workspace):
    state = json.loads((workspace / "STATE.json").read_text())
    enroll(db, state.get("save_branch_key"), state.get("club"))
    text = (workspace / "PROGRESS.md").read_text()
    old = re.search(
        r"^## [^\n]*过往履历[^\n]*\n(.*?)(?=^## |\Z)", text, re.MULTILINE | re.DOTALL
    )
    if old:
        for line in old[1].splitlines():
            m = re.match(r"^- \*\*(\d{4}/\d\d)\s+([^（(＊*]+).*?\*\*[：:]\s*(.+)", line)
            if m:
                s, club, summary = m.groups()
                # Preserve source wording and visibly flag inconsistent historical totals.
                count = re.search(r"前\s*(\d+)\s*轮\s*(\d+)\s*胜\s*(\d+)\s*平", summary)
                if count and int(count[2]) + int(count[3]) > int(count[1]):
                    summary = re.sub(
                        r"前\s*\d+\s*轮\s*\d+\s*胜\s*\d+\s*平",
                        "阶段战绩待核对，",
                        summary,
                    )
                db.execute(
                    "INSERT INTO history VALUES(?,?,?) ON CONFLICT(season,club) DO UPDATE SET summary=excluded.summary",
                    (s, club.strip(), summary.replace("**", "")),
                )
    day = state.get("game_date", "")
    club = state.get("club")
    if club and re.fullmatch(r"\d{4}-\d{2}-\d{2}", day or ""):
        declared = str(state.get("season", "")).split()
        current_season = declared[0] if declared and re.fullmatch(r"\d{4}/\d{2}", declared[0]) else season(day)
        db.execute("INSERT INTO history VALUES(?,?,?) ON CONFLICT DO NOTHING", (current_season, club, ""))
    return state
