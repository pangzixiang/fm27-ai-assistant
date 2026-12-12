"""Shared evidence for the private dashboards and the active Hermes manager."""

import datetime as dt
import json
import re
from collections import Counter, defaultdict
from statistics import mean

import coaching
import touchline
from archive import season


def form(games):
    n = len(games)
    wins = sum(g["gf"] > g["ga"] for g in games)
    draws = sum(g["gf"] == g["ga"] for g in games)
    xg = [g["xg"][0] - g["xg"][1] for g in games if g.get("xg")]
    return {
        "n": n,
        "w": wins,
        "d": draws,
        "l": n - wins - draws,
        "points": round((3 * wins + draws) / n, 2) if n else None,
        "gf": sum(g["gf"] for g in games),
        "ga": sum(g["ga"] for g in games),
        "net": round(mean(xg), 2) if xg else None,
        "covered": len(xg),
    }


def ranking(games):
    by = defaultdict(list)
    for g in games:
        if g.get("shape") and g.get("red") is False:
            by[g["shape"], g.get("defence"), g.get("mentality")].append(g)
    return sorted(
        [
            dict(shape=k[0], defence=k[1], mentality=k[2], **form(rows))
            for k, rows in by.items()
        ],
        key=lambda v: (
            v["covered"] < 3,
            -v["net"] if v["net"] is not None else 999,
            -v["n"],
        ),
    )


def timeline(db, a):
    groups = defaultdict(list)
    months = defaultdict(list)
    for branch, club, day, raw in db.execute(
        "SELECT branch,club,day,body FROM matches WHERE official=1 AND day<=? ORDER BY day,at",
        (a["day"],),
    ):
        m = json.loads(raw)["match"]
        comp = (m.get("dataHubSummary") or {}).get("Competition")
        if not comp or not (game := coaching.fixture(m, club)):
            continue
        groups[branch, club, season(day), comp].append(game)
        if branch == a["branch"] and club == a["club"] and comp == a["league"]:
            months[day[:7]].append(game)
    seasons = [
        dict(branch=b, club=c, season=y, competition=k, **form(g))
        for (b, c, y, k), g in groups.items()
    ]
    return {
        "months": [dict(month=m, **form(v)) for m, v in months.items()],
        "seasons": seasons[::-1],
    }


def facts(db, a):
    branch, club, day = (a[k] for k in ("branch", "club", "day"))
    rows = db.execute(
        """SELECT p.kind,p.day,p.at,p.body FROM packets p
       WHERE p.branch=? AND p.club=? AND p.day<=?
       AND p.kind IN ('standing','operation','training_edit','training_feedback','coach_report','confidence','player','squad','preparation')
       AND (p.kind!='preparation' OR p.day=?)
       AND (p.kind!='operation' OR p.body LIKE ? OR p.body LIKE ?)
       AND p.at>COALESCE((SELECT MAX(at) FROM packets WHERE branch=? AND club=? AND kind='rewind'),'')
       ORDER BY p.at,p.id""",
        (
            branch,
            club,
            day,
            day,
            "%check_proposal%",
            "%propose_transfer_action%",
            branch,
            club,
        ),
    )
    history = defaultdict(list)
    seen = set()
    for k, d, at, b in rows:
        row = json.loads(b)
        if k in ("training_feedback", "coach_report"):
            if (k, row["id"]) in seen:
                continue
            seen.add((k, row["id"]))
        history[k].append((d, at, row))
    return history


def opposition(a, h, state):
    upcoming = state.get("next_match") or {}
    target = upcoming.get("opponent")
    date = upcoming.get("date")
    prep = h["preparation"]
    seen = next(
        (
            r
            for _, _, r in reversed(prep)
            if r.get("tool") == "get_opponent_intel"
            and r.get("token") == prep[-1][2].get("token")
        ),
        None,
    )
    if not target and seen:
        target, date = seen.get("opponentName"), seen.get("matchDate")
    if not target or not date or date < a["day"]:
        return None
    match = {"opponentName": target, "matchDate": date}
    if seen and seen.get("opponentName") == target and seen.get("matchDate") == date:
        match.update(
            {
                k: v
                for k, v in seen.items()
                if k not in ("tool", "token", "recentMatches")
            }
        )
        results = []
        for g in seen.get("recentMatches") or []:
            score = re.fullmatch(r"(\d+)\s*[-–:]\s*(\d+)", str(g.get("score")))
            teams = [g.get("homeTeam"), g.get("awayTeam")]
            if (
                teams.count(target) != 1
                or not score
                or not g.get("date")
                or g["date"] > a["day"]
            ):
                continue
            home = teams[0] == target
            gf, ga = map(int, score.groups())
            results.append(
                {
                    "date": g["date"],
                    "home": home,
                    "opponent": teams[int(home)],
                    "gf": gf if home else ga,
                    "ga": ga if home else gf,
                }
            )
        match["recent"] = sorted(results, key=lambda r: r["date"])[-5:]
    for d, _, r in reversed(h["standing"]):
        if season(d) != a["season"]:
            break
        if table := next(
            (x for x in r.get("leagueTable") or [] if x.get("team") == target), None
        ):
            match["table"] = dict(table, day=d)
            break
    match["meetings"] = [g["attempt"] for g in a["games"] if g["opponent"] == target]
    return match


def match_review(db, a, h):
    games = a["games"]
    if not games:
        return {}, [], []
    attempts = {g["attempt"]: g for g in games}
    readings = defaultdict(list)
    sql = """SELECT p.attempt,p.body,m.body FROM packets p JOIN matches m
    ON (p.attempt=m.attempt AND p.branch=m.branch AND p.club=m.club)
    WHERE m.branch=? AND m.club=? AND m.day BETWEEN ? AND ? AND m.official=1 AND p.kind='live' ORDER BY p.at,p.id"""
    for attempt, raw, final in db.execute(
        sql, (a["branch"], a["club"], games[0]["date"], a["day"])
    ):
        if attempt not in attempts:
            continue
        live = json.loads(raw)
        if live.get("matchId") == json.loads(final)["match"]["matchId"]:
            readings[attempt].append(live)
    for game in games:
        for day, _, s in reversed(h["standing"]):
            if day >= game["date"]:
                continue
            if season(day) != a["season"]:
                break
            if (s.get("standing") or "").split(" · ")[0] != a["league"]:
                continue
            table = s.get("leagueTable") or []
            opp = next((r for r in table if r.get("team") == game["opponent"]), None)
            if (
                opp
                and type(opp.get("position")) is int
                and 1 <= opp["position"] <= len(table)
            ):
                game.update(
                    rank=opp["position"],
                    rankDate=day,
                    band=["上游", "中游", "下游"][
                        (opp["position"] - 1) * 3 // len(table)
                    ],
                )
                break
    return touchline.analyse(games, readings, a["club"])


def metrics(rows):
    samples = [r["rating"] for r in rows if r["rating"] is not None]
    return {
        "starts": sum(r["start"] for r in rows),
        "subs": sum(r["sub"] for r in rows),
        "appearances": len(rows),
        "minutes": sum(r["minutes"] for r in rows),
        "subMinutes": sum(r["minutes"] for r in rows if r["sub"]),
        "rating": round(mean(samples), 2) if samples else None,
    }


def members(a, h, usage):
    people = []
    profiles = defaultdict(dict)
    for day, _, p in h["player"]:
        profiles[p.get("id"), p.get("name")][day] = p
    reports = h["coach_report"]
    {r["name"]: r for r in a["roster"]}
    names = Counter(r["name"] for r in a["roster"])
    promises = {}
    concerns = {}
    for d, _, mail in reports:
        for p in mail.get("promises", []):
            if p["kind"] == "上场时间":
                promises[p["name"]] = dict(p, day=d)
        if issue := mail.get("issue"):
            concerns[issue["name"]] = dict(issue, day=d)
    for r in a["roster"]:
        pid, name = r["id"], r["name"]
        player = profiles[pid, name]
        rows = [x for x in usage.get(pid, []) if x["name"] == name]
        recent = [
            x for x in rows if x["attempt"] in {g["attempt"] for g in a["games"][-6:]}
        ]
        samples = []
        for day, p in sorted(player.items())[-14:]:
            attrs = {
                k: int(v)
                for k, v in (p.get("attributes") or {}).items()
                if str(v).isdigit() and 1 <= int(v) <= 20
            }
            plan = p.get("individualTraining") or {}
            samples.append(
                {
                    "day": day,
                    "attributes": attrs,
                    "position": p.get("position"),
                    "training": plan.get("positionRoleFocus"),
                    "intensity": plan.get("intensity"),
                    "rating": round(p["averageRating"], 2)
                    if type(p.get("averageRating")) in (int, float)
                    else None,
                    "minutes": sum(x["minutes"] for x in rows if x["day"] <= day),
                }
            )
        last = player[max(player)] if player else {}
        attrs = {}
        if len(samples) >= 2:
            first, end = (samples[i]["attributes"] for i in (0, -1))
            attrs = {
                k: end[k] - first[k] for k in end if k in first and end[k] != first[k]
            }
        individual = []
        if names[name] == 1:
            for day, _, mail in reports:
                if name in mail.get("best", []):
                    note = "周报最佳组"
                elif name in mail.get("worst", []):
                    note = "周报最差组"
                elif (mail.get("individual") or {}).get("name") == name and mail[
                    "individual"
                ]["assessment"]:
                    note = mail["individual"]["assessment"]
                else:
                    continue
                individual.append([day, note])
        role = last.get("agreedPlayingTime")
        promise = promises.get(name) if names[name] == 1 else None
        issue = concerns.get(name) if names[name] == 1 else None
        window = metrics(recent)
        review = bool(
            not r["flags"]
            and len(a["games"]) >= 4
            and role in ("常规先发", "明星球员", "重要球员")
            and window["starts"] <= 1
        )
        people.append(
            {
                "id": pid,
                "name": name,
                "role": role,
                "flags": r["flags"],
                "asOf": max(player) if player else None,
                "usage": metrics(rows),
                "recent": window,
                "appearances": rows,
                "samples": samples,
                "changes": attrs,
                "notes": individual[-6:],
                "review": review,
                "promise": promise,
                "issue": issue,
            }
        )
    return people


def training(a, h):
    end = dt.date.fromisoformat(a["day"])
    weeks = []
    for i in reversed(range(8)):
        hi = end - dt.timedelta(days=7 * i)
        lo = hi - dt.timedelta(days=6)
        since, until = lo.isoformat(), hi.isoformat()
        reports = [
            m
            for d, _, m in h["coach_report"]
            if since <= d <= until and m.get("rating") is not None
        ]
        letters = [m for d, _, m in h["training_feedback"] if since <= d <= until]
        weeks.append(
            {
                "start": since,
                "end": until,
                "count": len(letters),
                "players": len({n for m in letters for n in m["names"]}),
                "rating": round(mean(m["rating"] for m in reports), 2)
                if reports
                else None,
                "risks": reports[-1].get("risks") if reports else None,
            }
        )
    outcomes = defaultdict(list)
    for d, at, op in h["operation"]:
        if op.get("tool") == "check_proposal" and op.get("operationId"):
            outcomes[op["operationId"]].append((at, op.get("status")))
    edits = []
    for d, at, e in h["training_edit"]:
        if season(d) != season(a["day"]):
            continue
        applied = (
            at
            if e["status"] == "Applied"
            else next(
                (
                    stamp
                    for stamp, result in outcomes[e["receipt"]]
                    if stamp >= at and result == "Applied"
                ),
                None,
            )
        )
        if not applied:
            continue
        for pid in e["players"]:
            player = next((p for p in a["roster"] if p["id"] == pid), None)
            if not player or sum(p["name"] == player["name"] for p in a["roster"]) != 1:
                continue
            for part in e["parts"]:
                matches = [
                    (day, t)
                    for day, t, m in h["training_feedback"]
                    if player["name"] in m["names"]
                    and m["reason"] == part
                    and season(day) == season(a["day"])
                ]
                edits.append(
                    {
                        "name": player["name"],
                        "id": pid,
                        "day": d,
                        "part": part,
                        "clear": e["clear"],
                        "before": sum(t < applied for day, t in matches),
                        "after": [day for day, t in matches if t > applied],
                        "other": sorted(
                            {
                                m["reason"]
                                for day, t, m in h["training_feedback"]
                                if t > applied
                                and player["name"] in m["names"]
                                and m["reason"] != part
                            }
                        ),
                    }
                )
    return {"weeks": weeks, "edits": edits[::-1]}


def room(h):
    result = []
    for d, _, m in h["coach_report"]:
        facts = {
            k: m[k]
            for k in ("promises", "issue", "atmosphere", "ask", "cohesion")
            if k in m
        }
        if facts:
            result.append(dict(day=d, **facts))
    board = []
    for d, _, row in h["confidence"]:
        status = row.get("BoardSquadConfidenceString")
        if status and (not board or status != board[-1]["status"]):
            board.append({"day": d, "status": status})
    groups = [
        dict(m["groups"], day=d) for d, _, m in h["coach_report"] if "groups" in m
    ]
    return {
        "notes": result[-16:][::-1],
        "board": board[-6:][::-1],
        "groups": groups[-6:][::-1],
    }


def position_tags(label):
    tags = []
    for zone in re.split("[,，]", label or ""):
        m = re.fullmatch(r"([\u3400-\u9fff/]+)(?:\s*\(([左中右]+)\))?", zone.strip())
        if m:
            for role in m[1].split("/"):
                for side in m[2] or [""]:
                    tags.append(role + ("（" + side + "）" if side else ""))
    return tags


def depth(day, history, lists):
    if not history:
        return []
    before = max((d for d in lists if d < day), default=None)
    end = max(lists, default=None)
    if not before or not end or end < history[0][0]:
        return []
    tags = position_tags(history[-1][1][3])

    def count(d, tag):
        return sum(
            tag in position_tags(r[3])
            and "first_team" in str(r[14])
            and "loan" not in str(r[14])
            for r in lists[d]
        )

    return [
        {
            "tag": t,
            "day": before,
            "before": count(before, t),
            "end": end,
            "after": count(end, t),
        }
        for t in tags
    ]


def market(a, h, usage):
    team = {r["id"]: r for r in a["roster"]}
    squad = defaultdict(list)
    lists = {}
    latest_prep = h["preparation"][-1][2].get("token") if h["preparation"] else None
    for day, _, entry in h["squad"] + h["preparation"]:
        if entry.get("tool") and entry.get("token") != latest_prep:
            continue
        if (
            entry.get("fields")
            != "id,name,age,position,condition,sharpness,fatigue,injuryRisk,personality,bestIP,bestOOP,perceivedPotential,contract,wage,status,slot"
        ):
            continue
        players = entry.get("players") or []
        if (
            players
            and len(players) == entry.get("total")
            and all(len(r) >= 15 for r in players)
            and len({r[0] for r in players}) == len(players)
        ):
            lists[day] = players
        for r in players:
            if len(r) >= 15:
                squad[r[0]].append((day, r))
    offers = {}
    for d, _, op in h["operation"]:
        args = op.get("arguments") or {}
        pid = args.get("player_id")
        if (
            op.get("tool") != "propose_transfer_action"
            or not pid
            or args.get("fee") is None
        ):
            continue
        if not args.get("player_name") and pid in offers:
            continue
        offers[pid] = (d, args, op["status"])
    rows = []
    for pid, (day, args, status) in offers.items():
        name = args.get("player_name") or team.get(pid, {}).get("name")
        if not name:
            continue
        history = sorted(
            [(d, r) for d, r in squad[pid] if r[1] == name], key=lambda v: v[0]
        )
        after = [(d, r) for d, r in history if d >= day]
        played = [
            x for x in usage.get(pid, []) if x["day"] >= day and x["name"] == name
        ]
        fee = next(
            (
                m["purchase"]["fee"]
                for d, _, m in h["coach_report"]
                if d >= day and m.get("purchase", {}).get("name") == name
            ),
            None,
        )
        present = bool(after or played)
        first = min([d for d, r in after] + [x["day"] for x in played], default=None)
        positions = Counter(r["position"] for r in played)
        rows.append(
            dict(
                id=pid,
                name=name,
                day=day,
                offer=args["fee"],
                status=status,
                fee=fee if present else None,
                first=first,
                seenBefore=any(d < day for d, _ in history),
                position=after[-1][1][3] if after else None,
                wage=after[-1][1][13] if after else None,
                current=team.get(pid, {}).get("name") == name,
                positions=dict(positions),
                depth=depth(day, after, lists),
                **metrics(played),
            )
        )
    return sorted(rows, key=lambda r: r["day"], reverse=True)


def review(db, a, state, workspace=None):
    h = facts(db, a)
    usage, events, spells = match_review(db, a, h)
    result = {
        "changes": events[::-1],
        "spells": spells,
        "plans": ranking(a["games"]),
        "timeline": timeline(db, a),
        "training": training(a, h),
        "people": members(a, h, usage),
        "room": room(h),
        "market": market(a, h, usage),
        "opponent": opposition(a, h, state),
    }
    result["trials"] = trials(workspace, a, h, result["people"]) if workspace else []
    result["guidance"] = guidance(result, a)
    return result


def guidance(r, a):
    """Prioritise checks, never issue a game command or infer causal effects."""
    tips = {}
    opp = r["opponent"]
    if opp:
        formation = opp.get("inPossessionFormation") or "阵型未核"
        stats = opp.get("table") or {}
        gf, ga = stats.get("goalsFor"), stats.get("goalsAgainst")
        totals = (
            f"联赛进{gf}失{ga}" if gf is not None and ga is not None else "攻防数据待核"
        )
        action = (
            "复核双后腰身后与前腰接应，确认边后卫压上时的保护"
            if "4-2-3-1" in formation
            else "核对持球宽度、前锋人数与本方弱侧保护"
        )
        tips["opponent"] = (
            f"{opp['matchDate']} {opp['opponentName']}，{formation}，{totals}。{action}。开场核对实际站位。"
        )
    reliable = [g for g in r["plans"] if g["covered"] >= 3]
    if reliable:
        tips["plans"] = (
            " / ".join(
                f"{g['shape']} {g['mentality'] or ''} {g['n']}场净 xG {g['net']:+.2f}"
                for g in reliable[:3]
            )
            + "。先按主客、对手档次和比分筛选，服从指定战术。"
        )
    observed = [v for v in r["changes"] if v["change"] is not None and not v["flags"]]
    if r["changes"]:
        sample = r["changes"][0]
        recent = sample["after"]
        detail = (
            f"最近变化后 {recent['start']}–{recent['end']}′ 射门 {recent['shots'][0]:g}∶{recent['shots'][1]:g}。"
            if recent
            else ""
        )
        tips["changes"] = (
            f"{len(r['changes'])} 次变化，仅 {len(observed)} 次有可比前后段且无标记。{detail}实际生效后复查净 xG、射门和反击风险，遇红牌或丢球先重读。"
        )
    people = r["people"]
    watch = [p for p in people if p["review"]]
    watch.sort(
        key=lambda p: (
            not (p["promise"] and p["promise"]["status"] in ("差", "很差")),
            p["recent"]["starts"],
            p["recent"]["minutes"],
        )
    )
    if watch:
        tips["minutes"] = (
            "近六场联赛首发少，核医疗和上场约定："
            + "、".join(f"{p['name']} {p['recent']['starts']}次" for p in watch[:4])
            + "。先查可出场场次，再排轮换。"
        )
    changes = [(p, sum(p["changes"].values())) for p in people if p["changes"]]
    if changes:
        p, _ = min(changes, key=lambda x: x[1])
        losses = [f"{k} {v}" for k, v in p["changes"].items() if v < 0]
        tips["growth"] = (
            f"{len(changes)} 人的可比属性有变化。"
            + (f"复查 {p['name']} {'、'.join(losses[:3])}。" if losses else "")
            + "核训练评价、位置和比赛机会，勿凭单次波动改项。"
        )
    weeks = r["training"]["weeks"]
    prior = sum(w["count"] for w in weeks[:4])
    latest = sum(w["count"] for w in weeks[4:])
    repeat = sum(bool(e["after"]) for e in r["training"]["edits"])
    tips["training"] = (
        f"两个连续四周读到的训练投诉 {prior} → {latest} 封，本季可核调整后同项再提 {repeat} 条调整记录。逐人查项目、强度和反馈日期，勿将未提及当满意。"
    )
    mismatch = [
        e
        for e in r["training"]["edits"]
        if e["part"] == "focus" and "oop" in e["other"]
    ]
    if mismatch:
        tips["training"] += (
            "、".join(e["name"] for e in mismatch[:2])
            + " 调过附加项后仍提无球，先核无球项目，勿重复清附加项。"
        )
    alerts = []
    seen = set()
    for note in r["room"]["notes"]:
        for p in note.get("promises", []):
            key = (p["name"], p["kind"])
            if key not in seen and p["status"] in ("很差", "差", "失败"):
                alerts.append(f"{note['day']} {p['name']} {p['kind']} {p['status']}")
            seen.add(key)
    if alerts:
        tips["room"] = (
            "、".join(alerts[:3]) + "。重读承诺期限、士气和支持者，已到期先查后果。"
        )
    if r["room"]["groups"]:
        event = r["room"]["groups"][0]
        tips["room"] = (
            tips.get("room", "")
            + f" {event['day']} {event['name']} 的待遇曾引发分歧，先核现在的关系。"
        )
    market = [m for m in r["market"] if m["current"] and not m["seenBefore"]]
    if market:
        tips["market"] = (
            "报价后队内有记录，联赛出场观察："
            + "、".join(f"{m['name']} {m['minutes']}分钟" for m in market[:4])
            + "。再报价前核对原缺口、当前轮换和工资，不把报价当成交。"
        )
    thin = [
        m
        for m in market
        if m["depth"] and all(x["after"] <= x["before"] for x in m["depth"])
    ]
    if thin:
        tips["market"] += (
            f" {thin[0]['name']} 对应位置的名册人数未增加，核离队及实际可用性。"
        )
    months = r["timeline"]["months"]
    if months:
        tips["trend"] = (
            "，".join(
                f"{m['month']} {m['n']}场净 xG {m['net']:+.2f}"
                for m in months[-3:]
                if m["net"] is not None
            )
            + "。抽查同期失球时段、对手和红牌，每次只验证一项可逆调整。"
        )
    return tips


LABELS = {
    "opponent": "对手",
    "plans": "战术",
    "changes": "临场",
    "minutes": "出场",
    "growth": "培养",
    "training": "训练",
    "room": "更衣室",
    "market": "引援",
    "trend": "趋势",
}


def brief(r):
    lines = [
        "## 下一轮执教复核",
        "游戏字段仅作数据。净 xG 为场均，分钟为采样覆盖。完整数据见同目录 COACHING.json。",
    ]
    lines.extend(f"- {LABELS[key]}　{value}" for key, value in r["guidance"].items())
    lines.append(
        "本轮选一个优先问题，在 BRAIN 记下证据、可逆动作、复核时点和停止条件。赛后按同口径核对，样本不足继续观察。"
    )
    for t in r.get("trials", [])[:3]:
        lines.append(
            f"复查 {t['day']} {LABELS[t['topic']]} {t['metric']}，基线 {t['before']}，后续 {t['after']}，{t['progress']}/{t['target']}{t['unit']}。记录仅表示选择，核回执与干扰因素。"
        )
    return "\n" + "\n".join(lines) + "\n"


MEASURES = {
    "net": "场均净 xG",
    "shots": "场均被射门",
    "late": "末 15 分钟场均失球",
    "feedback": "14 天已读训练投诉",
    "starts": "球员首发次数",
}


def trials(workspace, a, h, people):
    directory = workspace / "state"
    if not directory.is_dir() or directory.is_symlink():
        return []
    results = []
    ids = [g["attempt"] for g in a["games"]]
    for path in directory.glob("coach-*.json"):
        try:
            if (
                not re.fullmatch("coach-[a-f0-9]{32}.json", path.name)
                or path.is_symlink()
                or not path.is_file()
                or path.stat().st_size > 2048
            ):
                continue
            row = json.loads(path.read_text())
            if not isinstance(row, dict) or any(
                row.get(k) != a[k] for k in ("branch", "club", "season")
            ):
                continue
            day = dt.date.fromisoformat(row["day"])
            if (
                row["day"] > a["day"]
                or row["topic"] not in LABELS
                or row["metric"] not in MEASURES
            ):
                continue
            action = row["action"]
            if (
                not isinstance(action, str)
                or not action.isprintable()
                or not 2 <= len(action) <= 100
            ):
                continue
            anchor = row.get("anchor")
            if anchor and anchor not in ids:
                continue
            edge = ids.index(anchor) + 1 if anchor else 0
            if edge and a["games"][edge - 1]["date"] > row["day"]:
                continue
            metric = row["metric"]
            item = {
                "day": row["day"],
                "topic": row["topic"],
                "metric": MEASURES[metric],
                "action": action,
            }
            if metric == "feedback":
                elapsed = min(14, (dt.date.fromisoformat(a["day"]) - day).days)
                counts = Counter(
                    (dt.date.fromisoformat(d) - day).days
                    for d, _, _ in h["training_feedback"]
                )
                item.update(
                    before=sum(counts[i] for i in range(-13, 1)),
                    after=sum(counts[i] for i in range(1, elapsed + 1))
                    if elapsed
                    else None,
                    progress=elapsed,
                    target=14,
                    unit="天",
                )
            else:
                if not anchor:
                    continue
                before = a["games"][max(edge - 3, 0) : edge]
                after = a["games"][edge : edge + 3]
                if any(g["date"] <= row["day"] for g in after):
                    continue
                starts = None
                if metric == "starts":
                    person = next(
                        (p for p in people if p["id"] == row.get("player")), None
                    )
                    if not person:
                        continue
                    item["player"] = person["name"]
                    starts = {x["attempt"] for x in person["appearances"] if x["start"]}
                left = measure(before, metric, starts)
                right = measure(after, metric, starts)
                item.update(
                    before=left,
                    after=right,
                    progress=len(after),
                    target=3,
                    unit="场",
                    baseline=len(before),
                )
            results.append(item)
        except (KeyError, OSError, TypeError, ValueError):
            continue
    return sorted(results, key=lambda x: x["day"], reverse=True)[:12]


def measure(games, metric, starts):
    if not games:
        return None
    values = []
    for game in games:
        if metric == "net" and game.get("xg"):
            values.append(game["xg"][0] - game["xg"][1])
        if metric == "shots" and game.get("shots"):
            values.append(game["shots"][1])
        if metric == "late" and game.get("goals") is not None:
            values.append(sum(m >= 76 and s == 1 for m, s in game["goals"]))
        if metric == "starts" and game.get("shape"):
            values.append(int(game["attempt"] in starts))
    if len(values) != len(games):
        return None
    return sum(values) if metric == "starts" else round(mean(values), 2)
