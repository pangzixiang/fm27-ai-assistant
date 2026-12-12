"""Use changes actually seen in one saved attempt. A pending proposal is not a change."""

import itertools
import re
from collections import defaultdict

from coaching import pair


def shape(rows, defending=False):
    lines = [0] * 6
    if len(rows) != 11:
        return
    for row in rows.values():
        ip, _, oop = str(row[2]).partition(" / 无球:")
        pos = oop if defending and oop else ip
        match = re.fullmatch(r"(GK|WB|DM|AM|ST|D|M)(?:C?[LR]?|C)?", pos)
        if not match:
            return
        lines[
            {"GK": 0, "D": 1, "WB": 2, "DM": 2, "M": 3, "AM": 4, "ST": 5}[match[1]]
        ] += 1
    if lines[0] == 1:
        return "-".join(str(n) for n in lines[1:] if n)


def reading(body, game, club):
    home = game["home"]
    teams = (club, game["opponent"])
    if (body.get("homeTeam"), body.get("awayTeam")) != (teams if home else teams[::-1]):
        return
    minute = body.get("minute")
    players = body.get("lineup") or []
    rows = {
        r[0]: r
        for r in players
        if isinstance(r, list) and len(r) >= 3 and type(r[0]) is int and r[0] > 0
    }
    if not (
        type(minute) is int
        and 0 <= minute <= 110
        and 7 <= len(rows) <= 11
        and len(rows) == len(players)
    ):
        return
    stats = body.get("stats") or {}
    score = [body.get("homeScore"), body.get("awayScore")]
    if not all(type(n) is int and n >= 0 for n in score):
        return
    if not home:
        score.reverse()
    return {
        "minute": minute,
        "players": rows,
        "ip": shape(rows),
        "oop": shape(rows, True),
        "slot": body.get("activeTacticSlot"),
        "mentality": body.get("mentality"),
        "score": score,
        "shots": pair(stats.get("Shots"), home),
        "xg": pair(stats.get("xG"), home),
        "red": pair(stats.get("RedCards"), home),
    }


def changes(a, b):
    labels = []
    before, after = a["players"], b["players"]
    off = before.keys() - after.keys()
    on = after.keys() - before.keys()
    if off and len(off) == len(on):
        labels.append(
            "换人 "
            + "、".join(before[i][1] for i in sorted(off))
            + " → "
            + "、".join(after[i][1] for i in sorted(on))
        )
    elif off or on:
        labels.append("场上人数变化")
    for k, label in (
        ("ip", "有球"),
        ("oop", "无球"),
        ("mentality", "心态"),
        ("slot", "战术槽"),
    ):
        if a[k] and b[k] and a[k] != b[k]:
            if k == "oop" and (a[k], b[k]) == (a["ip"], b["ip"]):
                continue
            labels.append(f"{label} {a[k]} → {b[k]}")
    return labels


def delta(series):
    if len(series) < 2 or any(x.get("uncertain") for x in series):
        return
    start, end = series[0], series[-1]
    if end["minute"] <= start["minute"]:
        return
    for a, b in itertools.pairwise(series):
        if not 0 <= b["minute"] - a["minute"] <= 15:
            return
        for k in ("shots", "xg", "score"):
            if not a[k] or not b[k] or any(u > v for u, v in zip(a[k], b[k])):
                return
    return dict(
        start=start["minute"],
        end=end["minute"],
        **{
            k: [round(y - x, 3) for x, y in zip(start[k], end[k])]
            for k in ("xg", "shots", "score")
        },
    )


def context(score):
    return "领先" if score[0] > score[1] else "落后" if score[0] < score[1] else "平局"


def window(series, i, direction):
    start = series[i]
    choices = []
    j = i
    while 0 <= j + direction < len(series):
        j += direction
        t = series[j]
        length = abs(t["minute"] - start["minute"])
        if length > 18 or changes(series[j - direction], t):
            break
        if length >= 6:
            choices.append((abs(10 - length), j))
    if choices:
        j = min(choices)[1]
        return delta(series[min(i, j) : max(i, j) + 1])


def lineup_time(series, game, usage):
    if not series:
        return
    opener = (
        series[0]
        if series[0]["minute"] <= 1 and len(series[0]["players"]) == 11
        else None
    )
    ids = set().union(*(r["players"] for r in series))
    for pid in ids:
        snapshots = [r for r in series if pid in r["players"]]
        p = snapshots[0]["players"][pid]
        starts = opener and pid in opener["players"]
        sub = any(
            pid not in a["players"]
            and pid in b["players"]
            and len(a["players"]) == len(b["players"])
            for a, b in itertools.pairwise(series)
        )
        minutes = sum(
            max(0, min(90, b["minute"]) - a["minute"])
            for a, b in itertools.pairwise(series)
            if 0 < b["minute"] - a["minute"] <= 15
            and pid in a["players"]
            and pid in b["players"]
        )
        last = snapshots[-1]["players"][pid]
        rating = (
            last[7]
            if len(last) > 7 and type(last[7]) in (int, float) and 0 < last[7] <= 10
            else None
        )
        usage[pid].append(
            {
                "name": p[1],
                "day": game["date"],
                "attempt": game["attempt"],
                "position": p[2],
                "start": bool(starts),
                "sub": bool(sub and not starts),
                "minutes": minutes,
                "rating": round(rating, 2) if rating else None,
            }
        )


def evaluate(game, series, usage):
    lineup_time(series, game, usage)
    if not series:
        return [], []
    opener = series[0]
    if opener["minute"] <= 1 and opener["ip"]:
        game["shape"] = opener["ip"]
        game["defence"] = opener["oop"]
        game["mentality"] = opener["mentality"]
    events = []
    spells = []
    for i, (a, b) in enumerate(itertools.pairwise(series)):
        labels = changes(a, b)
        if labels:
            before, after = window(series, i, -1), window(series, i + 1, 1)
            flags = []
            if a.get("uncertain") or b.get("uncertain"):
                flags.append("比分回退")
            if not before or not after:
                flags.append("观察不足")
            if len(labels) > 1:
                flags.append("多项同时变化")
            if a["score"] != b["score"] or any(
                x and sum(x["score"]) for x in (before, after)
            ):
                flags.append("比分变化")
            if game.get("red") is not False:
                flags.append("红牌或人数待核")
            if b["minute"] - a["minute"] > 10:
                flags.append("采样间隔长")
            value = None
            if before and after:

                def net(x):
                    return (x["xg"][0] - x["xg"][1]) * 10 / (x["end"] - x["start"])

                value = round(net(after) - net(before), 2)
            events.append(
                {
                    "attempt": game["attempt"],
                    "start": a["minute"],
                    "minute": b["minute"],
                    "labels": labels,
                    "score": b["score"],
                    "flags": flags,
                    "before": before,
                    "after": after,
                    "change": value,
                }
            )
        if (
            not a["ip"]
            or a["ip"] != b["ip"]
            or a["oop"] != b["oop"]
            or a["mentality"] != b["mentality"]
            or a["slot"] != b["slot"]
        ):
            continue
        if (
            a["red"] != [0, 0]
            or b["red"] != [0, 0]
            or len(a["players"]) != 11
            or len(b["players"]) != 11
        ):
            continue
        if not (span := delta([a, b])):
            continue
        spells.append(
            dict(
                attempt=game["attempt"],
                shape=a["ip"],
                defence=a["oop"],
                mentality=a["mentality"],
                state=context(a["score"]),
                **span,
            )
        )
    return events, spells


def analyse(games, readings, club):
    usage = defaultdict(list)
    changeset = []
    spells = []
    for game in games:
        series = []
        packets = readings.get(game["attempt"], [])
        for index, body in enumerate(packets):
            r = reading(body, game, club)
            if not r:
                continue
            if series and r["minute"] < series[-1]["minute"]:
                # A substitution screen can emit a lone zero clock. Require the
                # same on-field state on entry and a prompt return to that clock.
                prev = series[-1]
                if r["minute"] == 0 and index + 1 < len(packets):
                    nxt = reading(packets[index + 1], game, club)
                    if (
                        nxt
                        and prev["minute"] >= 5
                        and prev["minute"] <= nxt["minute"] <= prev["minute"] + 5
                        and r["shots"] is not None
                        and r["xg"] is not None
                        and r["players"].keys() == prev["players"].keys()
                        and all(
                            r[k] == prev[k] for k in ("score", "shots", "xg", "red")
                        )
                    ):
                        continue
                if r["minute"] >= 90:
                    continue
                if r["minute"] == 45 and series[-1]["minute"] <= 58:
                    # First-half stoppage time runs past 45 and then resets.
                    for previous in reversed(series):
                        if previous["minute"] <= 45:
                            break
                        previous["minute"] = 45
                else:
                    series = []
                    break
            # A rescinded goal is not a usable score state. Mark both ends so
            # neither adjacent interval can inherit that state.
            r["uncertain"] = r["score"][0] > game["gf"] or r["score"][1] > game["ga"]
            if series and any(x > y for x, y in zip(series[-1]["score"], r["score"])):
                series[-1]["uncertain"] = True
                r["uncertain"] = True
            series.append(r)
        card = any(r["red"] and sum(r["red"]) for r in series)
        game["red"] = (
            True
            if card
            else False
            if series and series[-1]["minute"] >= 89 and series[-1]["red"] == [0, 0]
            else None
        )
        events, parts = evaluate(game, series, usage)
        changeset.extend(events)
        spells.extend(parts)
    return usage, changeset, spells
