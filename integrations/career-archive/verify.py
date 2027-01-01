"""Owner-only acceptance against the loopback port. Pipe --fixtures directly into check.mjs."""

import argparse
import json
import os
import sys
from urllib.error import HTTPError
from urllib.parse import urlencode
from urllib.request import Request, urlopen

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--port", type=int, default=9157)
parser.add_argument(
    "--steam-build",
    help="After a game update, require a matching save layout and handoff date",
)
parser.add_argument(
    "--fixtures",
    action="store_true",
    help="Private JSON for the browser check, never log it",
)
options = parser.parse_args()
origin = f"http://127.0.0.1:{options.port}/"
owner = {
    "X-Archive-Gateway": os.environ["ARCHIVE_GATEWAY_TOKEN"],
    "X-Authenticated-Email": os.environ["ARCHIVE_OWNER"],
}


def get(path, headers=owner, expected=200):
    try:
        response = urlopen(Request(origin + path, headers=headers), timeout=15)
    except HTTPError as exc:
        response = exc
    with response:
        body = response.read()
        name = path.split("&")[0]
        if response.status != expected or "no-store" not in response.headers.get(
            "Cache-Control", ""
        ):
            raise RuntimeError(f"Unexpected response for {name} ({response.status})")
        if not options.fixtures:
            print(name or "/", response.status, len(body), file=sys.stderr)
        if expected == 200 and path.startswith("api?"):
            return json.loads(body)
        return body


def api(view, **params):
    return get("api?" + urlencode(dict(view=view, **params)))


for path in ("", "main.js", "main.css"):
    get(path)
get("api?view=home", {}, 403)
get("api?view=save", {}, 403)
get("api?view=player&id=1", {}, 403)
get("api?view=coach", {}, 403)
get("api?view=academy", {}, 403)
get("api?view=standings", {}, 403)
get("api?view=transfers", {}, 403)
get("api?view=goals", {**owner, "X-Authenticated-Email": "unrelated.invalid"}, 403)
pages = {
    v: api(v)
    for v in [
        "home",
        "save",
        "coach",
        "academy",
        "standings",
        "confidence",
        "goals",
        "squad",
        "tactics",
        "transfers",
        "decisions",
        "quality",
        "stories",
    ]
}
offline = pages["save"]["save"]
if options.steam_build:
    from windows.save_reader import STEAM_BUILDS

    expected = STEAM_BUILDS.get(options.steam_build)
    if not expected:
        sys.exit("Steam build has no verified save reader")
    if not offline or offline.get("build") != expected:
        sys.exit(f"Awaiting a verified FM27 {expected} save snapshot")
    if offline.get("day") != pages["save"]["board"]["day"]:
        sys.exit("Save snapshot and handoff date differ")
    if not offline.get("players") or not any(
        p.get("first") for p in offline["players"]
    ):
        sys.exit("Missing first-team roster")
if offline:
    assert offline["branch"] == pages["save"]["board"]["branch"]
    assert len({p["id"] for p in offline["players"]}) == len(offline["players"])
    assert all(
        not p.get("end") or p["start"] <= offline["day"] <= p["end"]
        for p in offline["players"]
    )
    assert all(f["day"] >= offline["day"] for f in offline["fixtures"])
    assert api("save", club="__other__")["save"] is None
    # Keep a real detail response for each origin, including the original
    # unfiltered player check. Older saves may have neither tag nor history.
    pages["playerSamples"] = {}
    for person in offline["players"]:
        assert person.get("academyOrigin") in (None, "intake", "likely")
        if person.get("academyOrigin") == "intake":
            assert person["academySeen"] <= offline["day"]
        for row in person.get("clubHistory") or []:
            assert row["club"] and row["year"] <= int(offline["day"][:4])
            assert all(row[k] is None or row[k] >= 0 for k in ("apps", "goals"))
    for tag in (None, "intake", "likely"):
        person = next(
            (p for p in offline["players"] if not tag or p.get("academyOrigin") == tag),
            None,
        )
        if person is None or str(person["id"]) in pages["playerSamples"]:
            continue
        detail = api("player", id=person["id"])
        assert detail["save"]["player"] == person
        if profile := detail.get("playerProfile"):
            assert profile["found"] and profile["id"] == person["id"]
            assert profile["branch"] == detail["board"]["branch"]
            assert profile["day"] <= detail["board"]["day"]
        pages["playerSamples"][str(person["id"])] = detail
assert isinstance(pages["transfers"]["transfers"], list)
assert all(
    r["kind"] in ("transfer", "story") and r["branch"] and r["club"]
    for r in pages["transfers"]["transfers"]
)
home = pages["home"]
if profile := home.get("managerProfile"):
    assert profile["found"] and profile["name"]
    assert profile["branch"] == home["board"]["branch"]
    assert profile["day"] <= home["board"]["day"]
if mail := home.get("managerAwards"):
    assert mail["branch"] == home["board"]["branch"]
    assert mail["club"] == home["board"]["club"] and mail["day"] == home["save"]["day"]
    assert all(
        row["day"] <= mail["day"]
        for k in ("awards", "honours", "highlights")
        for row in mail[k]
    )
if home["history"]:
    first = home["history"][0]
    pages["season"] = api("season", club=first["club"], season=first["season"])
if pages["squad"]["squads"]:
    pages["player"] = api(
        "player", id=pages["squad"]["squads"][-1]["body"]["players"][0][0]
    )
match = next((m for m in home["matches"] if m["official"]), None)
if match:
    pages["match"] = api("match", id=match["attempt"])
shootout = next(
    (m for m in home["matches"] if m.get("annotation", {}).get("penalties")), None
)
if shootout:
    day = shootout["day"]
    year = int(day[:4]) - (day[5:7] < "07")
    params = {"club": shootout["club"], "season": f"{year}/{(year + 1) % 100:02d}"}
    pages["cupMatch"] = api("match", id=shootout["attempt"])
    pages["cupStandings"] = api("standings", **params)
    pages["cupSeason"] = api("season", **params)
    assert (
        pages["cupMatch"]["match"]["attempts"][0]["annotation"]
        == shootout["annotation"]
    )
pages["quality2"] = api("quality", page=2)
if options.fixtures:
    pages["goals"]["csrf"] = ""
    json.dump(pages, sys.stdout, ensure_ascii=False)
