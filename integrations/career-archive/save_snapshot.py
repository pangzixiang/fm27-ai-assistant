"""Watch the formal save on Shawn and import only a verified, stable copy."""

import base64
import datetime as dt
import hashlib
import json
import os
import re
import sys
from pathlib import Path

from windows import save_reader
from windows.winpc import PC

READER = Path(save_reader.__file__)
REVISION = hashlib.sha256(READER.read_bytes()).hexdigest()
ROOT = rf"""
$ErrorActionPreference = 'Stop'
if ($env:COMPUTERNAME -ne 'Shawn') {{ throw 'Unexpected host' }}
$base = Join-Path $env:LOCALAPPDATA 'FM27-SaveReader\{REVISION}'
$python = Join-Path $env:LOCALAPPDATA 'Windows-MCP\venv\Scripts\python.exe'
if (!(Test-Path -LiteralPath $python -PathType Leaf)) {{ throw 'Missing runtime' }}
"""


def install(pc, wheel):
    """Explicit one-time provisioning from WSL. Nothing is installed into Python."""
    if hashlib.sha256(wheel.read_bytes()).hexdigest() != save_reader.SHA256:
        raise ValueError("Unexpected wheel")
    root = pc.ps(
        ROOT
        + """
[IO.Directory]::CreateDirectory($base).FullName"""
    )
    for src, name, digest in [
        (wheel, save_reader.WHEEL, save_reader.SHA256),
        (READER, READER.name, REVISION),
    ]:
        check = (
            ROOT
            + rf"""
$file = Join-Path $base '{name}'
if (Test-Path -LiteralPath $file) {{
    if ((Get-FileHash -LiteralPath $file).Hash -ne '{digest}') {{ throw 'Invalid file' }}
    'ok'
    exit 0
}}
"""
        )
        if pc.ps(check + "'missing'") == "ok":
            continue
        pc.call(
            "FileSystem",
            {
                "mode": "write",
                "path": root + "\\" + name + ".b64",
                "content": base64.b64encode(src.read_bytes()).decode(),
                "encoding": "utf-8",
                "overwrite": True,
            },
            55,
        )
        pc.ps(
            check
            + rf"""
$bytes = [Convert]::FromBase64String([IO.File]::ReadAllText($file+'.b64'))
if ([BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($bytes)).Replace('-','') -ne '{digest}') {{
    throw 'Transfer failed'
}}
[IO.File]::WriteAllBytes($file, $bytes)
Remove-Item -LiteralPath ($file+'.b64')
'ok'"""
        )


class CompatibilityError(RuntimeError):
    """Only validated, non-private diagnostics can be logged."""


def read_file(pc, filename, previous, *, watch=False):
    if (
        not re.fullmatch(r"[\w .-]+\.fm", filename)
        or filename.startswith(".")
        or (previous and not re.fullmatch(r"\d+/\d+/\d+", previous))
    ):
        raise ValueError("Invalid save configuration")
    name = base64.b64encode(filename.encode()).decode()
    # Never prevent an autosave or rename. Parse a private copy, then recheck
    # both file times and size before accepting anything from it.
    source = (
        ROOT
        + rf"""
$name = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('{name}'))
$dir = Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'Sports Interactive\Football Manager 27\games'
$path = Join-Path $dir $name
function Get-SaveStamp {{
    if (![IO.File]::Exists($path)) {{ return 'writing' }}
    $f = Get-Item -LiteralPath $path
    if ($f.Attributes -band [IO.FileAttributes]::ReparsePoint) {{ throw 'Invalid save' }}
    if ($f.Length -le 0) {{ return 'writing' }}
    "$($f.CreationTimeUtc.Ticks)/$($f.LastWriteTimeUtc.Ticks)/$($f.Length)"
}}
"""
    )
    if watch and previous:
        # Wait on Shawn so no game API polling is needed. Also check the stamp
        # between waits in case of a rename race or a lost directory event.
        result = pc.ps(
            source
            + rf"""
$watcher = [IO.FileSystemWatcher]::new($dir, $name)
try {{
    $clock = [Diagnostics.Stopwatch]::StartNew()
    while ((Get-SaveStamp) -eq '{previous}') {{
        if ($clock.Elapsed.TotalSeconds -ge 40) {{ 'unchanged'; exit 0 }}
        $null = $watcher.WaitForChanged([IO.WatcherChangeTypes]'Created,Changed,Renamed', 2000)
    }}
    'changed'
}} finally {{ $watcher.Dispose() }}""",
            50,
        )
        if result == "unchanged":
            return None
        if result != "changed":
            raise RuntimeError("Invalid save watch response")
    cmd = (
        source
        + rf"""
$stamp = Get-SaveStamp
if ($stamp -eq '{previous}') {{ 'skip'; exit 0 }}
# A change event may be the start of a write. Require consecutive identical
# observations before copying, then verify again after both copy and decode.
for ($i = 0; $i -lt 6; $i++) {{
    Start-Sleep -Milliseconds 1500
    $observed = Get-SaveStamp
    if ($stamp -ne 'writing' -and $observed -eq $stamp) {{ break }}
    $stamp = $observed
}}
if ($i -eq 6 -or $stamp -eq '{previous}') {{ 'skip'; exit 0 }}
$script = Join-Path $base 'save_reader.py'
if ((Get-FileHash -LiteralPath $script).Hash -ne '{REVISION}') {{ throw 'Unexpected reader' }}
[Diagnostics.Process]::GetCurrentProcess().PriorityClass = 'BelowNormal'
$tmp = Join-Path $base ([IO.Path]::GetRandomFileName())
try {{
    $src = [IO.File]::Open($path,'Open','Read',([IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete))
    try {{
        $dst = [IO.File]::Open($tmp,'CreateNew','Write','None')
        try {{ $src.CopyTo($dst) }} finally {{ $dst.Dispose() }}
    }} finally {{ $src.Dispose() }}
    if ($stamp -ne (Get-SaveStamp)) {{ 'skip'; exit 0 }}
    $row = & $python -I -B -S $script $tmp
    if ($stamp -ne (Get-SaveStamp)) {{ 'skip'; exit 0 }}
    if ($LASTEXITCODE -ne 0) {{ throw 'Save unavailable' }}
    $stamp
    $row
}} finally {{
    if (Test-Path -LiteralPath $tmp) {{ Remove-Item -LiteralPath $tmp }}
}}"""
    )
    parts = pc.call(
        "PowerShell", {"command": cmd, "timeout": 100, "max_output": 256000}, 110
    )
    match = re.fullmatch(
        r"Response: (.+)\r?\nStatus Code: 0", parts[0]["text"], re.DOTALL
    )
    if not match or len(parts) != 1:
        raise RuntimeError("Save unavailable")
    payload = match[1].strip()
    if payload == "skip":
        return None
    stamp, raw = payload.splitlines()
    if not re.fullmatch(r"\d+/\d+/\d+", stamp):
        raise ValueError("Invalid stamp")
    data = json.loads(raw)
    if not isinstance(data, dict) or not data:
        raise ValueError("Invalid reader response")
    if data.get("error") == "reader_check":
        raise CompatibilityError("fmsave reader check failed")
    build = data.get("build")
    if not isinstance(build, str) or not re.fullmatch(
        r"27\.\d{1,3}\.\d{1,3}\+\d{1,12}", build
    ):
        raise ValueError("Invalid save build")
    if (
        build not in save_reader.STEAM_BUILDS.values()
        or data.get("error") == "unverified_build"
    ):
        raise CompatibilityError(f"Unverified FM27 save build {build}")
    if "error" in data:
        raise ValueError("Invalid reader response")
    return stamp, data


def branch_key(filename, created, club_id, club):
    # SaveIdentity.SaveBranchKey for the default FM27 games directory.
    raw = f"{club_id}|{club}|{filename}|{filename}:{created}".lower()
    slug = ""
    for ch in filename.lower():
        if ch.isalnum() or ch in "-_":
            slug += ch
        elif slug and not slug.endswith("-"):
            slug += "-"
        if len(slug) >= 28:
            break
    return (
        (slug.strip("-") or "save")
        + "-"
        + hashlib.sha256(raw.encode()).hexdigest()[:12]
    )


def snapshot(filename, stamp, data, board):
    created, modified, _ = stamp.split("/")
    branch = branch_key(filename, created, data["clubId"], data["club"])
    if branch != board.get("branch") or data["club"] != board.get("club"):
        raise ValueError("Wrong career")
    dt.date.fromisoformat(data["day"])
    saved = dt.datetime(1, 1, 1, tzinfo=dt.UTC) + dt.timedelta(
        microseconds=int(modified) // 10
    )
    return dict(data, branch=branch, saved=saved.isoformat(timespec="seconds"))


def localize(db, data):
    # Only reuse labels, never an older age, squad, contract, or offer.
    rows = db.execute(
        """SELECT DISTINCT ON (kind,body->>'section') body->'players'
        FROM records WHERE branch=%s AND club=%s AND day<=%s
        AND kind IN ('preparation','squad','academy') AND body ? 'players'
        AND body->>'fields' LIKE 'id,name,%%'
        ORDER BY kind,body->>'section',day DESC,at DESC,id DESC""",
        (data["branch"], data["club"], data["day"]),
    )
    names = {
        p[0]: p[1] for (players,) in rows for p in players or [] if len(p) > 1 and p[1]
    }
    for player in data["players"] + data["offers"]:
        if player["id"] in names:
            player["name"] = names[player["id"]]


def intake_batches(history):
    """First sightings in an unsigned youth cohort near a prior intake forecast."""
    seen = set()
    previous = expected = forecast = None
    for day, body in history:
        try:
            day = dt.date.fromisoformat(day)
        except ValueError:
            continue
        if body["section"] == "loans":
            # Zero can mean unavailable. After intake FM counts upwards again.
            # Require two different days pointing to the same upcoming date.
            days = body.get("daysUntilYouthIntake")
            if type(days) is int and 1 <= days <= 31:
                target = day + dt.timedelta(days=days)
                if forecast and forecast[0] < day and forecast[1] == target:
                    expected = target
                forecast = day, target
            continue
        rows = body.get("players")
        if (
            not rows
            or not isinstance(rows, list)
            or body.get("offset", 0) != 0
            or not str(body.get("fields")).startswith("id,name,age,")
            or body["fields"].split(",")[12:] != ["contract", "wage", "status", "slot"]
            or body.get("total") != len(rows)
            or body.get("squadTruncated")
            or body.get("hasMore")
            or any(
                not isinstance(p, list)
                or len(p) != 16
                or type(p[0]) is not int
                or p[0] <= 0
                for p in rows
            )
            or len({p[0] for p in rows}) != len(rows)
        ):
            continue
        if (
            previous
            and 0 < (day - previous).days <= 21
            and expected
            and 0 <= (day - expected).days <= 7
        ):
            batch = {
                p[0]: p[2]
                for p in rows
                if p[0] not in seen
                and type(p[2]) is int
                and 14 <= p[2] <= 17
                and p[12] is None
                and p[13] == "无"
                and "youth" in str(p[14]).split(",")
            }
            if len(batch) >= 5:
                expected = forecast = None
                yield day, batch
        seen.update(p[0] for p in rows)
        previous = day


def mark_intakes(db, data):
    candidates = {
        p["id"]: p for p in data["players"] if p.get("academyOrigin") == "likely"
    }
    if not candidates:
        return
    history = db.execute(
        """SELECT day, body - 'development' - 'playersOutOnLoan' - 'developmentOnesToWatch'
        FROM records r WHERE branch=%s AND club=%s AND day<=%s AND kind='academy'
        AND body->>'section' IN ('loans','youth')
        AND NOT EXISTS (SELECT FROM records w WHERE w.kind='rewind'
            AND w.branch=r.branch AND w.club=r.club AND w.day<=r.day
            AND (w.at,w.id)>(r.at,r.id))
        ORDER BY day,at,id""",
        (data["branch"], data["club"], data["day"]),
    )
    for day, batch in intake_batches(history):
        for pid in candidates.keys() & batch.keys():
            p = candidates[pid]
            birth = dt.date.fromisoformat(p["birth"])
            age = (
                day.year
                - birth.year
                - ((day.month, day.day) < (birth.month, birth.day))
            )
            if age == batch[pid]:
                p.update(academyOrigin="intake", academySeen=day.isoformat())


def sync(db, filename, *, watch=False):
    old = db.execute("SELECT value::json FROM meta WHERE name='save_file'").fetchone()
    key = old[0] if old else {}
    previous = (
        key.get("stamp", "")
        if key.get("revision") == REVISION and key.get("file") == filename
        else ""
    )
    with PC() as pc:
        result = read_file(pc, filename, previous, watch=watch)
    if not result:
        return False
    stamp, data = result
    with db.transaction():
        (board,) = db.execute(
            "SELECT value::json FROM meta WHERE name='coaching_board' FOR SHARE"
        ).fetchone()
        data = snapshot(filename, stamp, data, board)
        localize(db, data)
        mark_intakes(db, data)
        for name, value in [
            ("save_snapshot", data),
            ("save_file", {"file": filename, "stamp": stamp, "revision": REVISION}),
        ]:
            db.execute(
                """INSERT INTO meta(name,value) VALUES(%s,%s)
                ON CONFLICT(name) DO UPDATE SET value=excluded.value""",
                (name, json.dumps(value, ensure_ascii=False, separators=(",", ":"))),
            )
    print(
        "Saved offline roster, offers and schedule",
        len(data["players"]),
        len(data["offers"]),
        len(data["fixtures"]),
        flush=True,
    )
    return True


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "--install":
        with PC() as pc:
            install(pc, Path(sys.argv[2]))
    elif sys.argv[1:] in ([], ["--watch"]):
        import psycopg

        try:
            with psycopg.connect(autocommit=True) as db:
                watch = sys.argv[1:] == ["--watch"]
                while True:
                    changed = sync(db, os.environ["FM27_SAVE_NAME"], watch=watch)
                    if not watch:
                        break
                    if changed:
                        (Path(os.environ["RUNTIME_DIRECTORY"]) / "synced").write_text(
                            "ready"
                        )
        except OSError:
            print("Game PC unavailable. Preserved last snapshot.")
        except CompatibilityError as exc:
            sys.exit(
                f"{exc}. Verify windows/save_reader.py and wheel. Preserved last snapshot."
            )
        except (RuntimeError, ValueError, KeyError, psycopg.Error) as exc:
            sys.exit(
                f"Save import failed ({type(exc).__name__}). Preserved last snapshot."
            )
    else:
        sys.exit("Usage: save_snapshot.py [--watch | --install WHEEL]")
