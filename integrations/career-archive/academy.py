"""Youth evidence projected from game reads and dated decisions, never writes to FM."""

import json
import re
from collections import Counter, defaultdict
from datetime import date, timedelta
from statistics import median

import coaching
import insights
from archive import encode, season
from collector import mentoring_groups

GROUPS = ("all", "youth", "reserves")
METRICS = {
    "minutes": "联赛分钟",
    "starts": "联赛首发",
    "loan": "外租出场",
    "attribute": "重点属性",
    "position": "位置熟练度",
    "feedback": "训练反馈",
}
HEADER = "<!-- FM27 academy brief -->"
DATE = date.fromisoformat


def integer(v, maximum=200):
    return int(v) if str(v).isdigit() and 1 <= int(v) <= maximum else None


def read_history(db, a):
    b, c, d = (a[k] for k in ("branch", "club", "day"))
    last = (
        db.execute(
            "SELECT MAX(at) FROM packets WHERE branch=? AND club=? AND kind='rewind'",
            (b, c),
        ).fetchone()[0]
        or ""
    )
    history = defaultdict(list)
    for day, kind, body in db.execute(
        """SELECT day,kind,body FROM packets
        WHERE branch=? AND club=? AND day<=? AND at>? AND
        (kind IN ('academy','confidence','squad','player','training_feedback') OR
         (kind='preparation' AND day=? AND body LIKE ?) OR
         (kind='operation' AND body LIKE ?))
        ORDER BY day,at,id""",
        (b, c, d, last, d, "%get_squad%", "%move_player_squad%"),
    ):
        r = json.loads(body)
        if kind == "preparation" and r.get("tool") != "get_squad":
            continue
        section = (
            r.get("section")
            if kind == "academy"
            else {"preparation": "all", "squad": "all", "player": "profile"}.get(
                kind, kind
            )
        )
        if section == "mentors":
            try:
                r["groups"] = mentoring_groups({"data": r})
            except (KeyError, TypeError, ValueError):
                continue
        if section in GROUPS:
            rows = r.get("players") or []
            if (
                r.get("total") != len(rows)
                or not str(r.get("fields", "")).startswith(
                    "id,name,age,position,condition,sharpness,fatigue,injuryRisk,personality,bestIP,bestOOP,perceivedPotential,contract,wage,status,slot"
                )
                or any(len(row) != 16 or not integer(row[0], 2**31 - 1) for row in rows)
                or len({row[0] for row in rows}) != len(rows)
            ):
                continue
        history[section].append((day, r))
    return history, last


def history_for(workspace, a, epoch):
    directory = workspace / "state"
    if directory.is_symlink():
        return
    for p in sorted(directory.glob("academy-*.json")):
        try:
            if (
                not re.fullmatch(r"academy-[a-f0-9]{32}\.json", p.name)
                or p.is_symlink()
                or not p.is_file()
                or p.stat().st_size > 4096
            ):
                continue
            doc = json.loads(p.read_text())
            if (
                not isinstance(doc, dict)
                or any(doc.get(k) != a[k] for k in ("branch", "club"))
                or doc.get("epoch") != epoch
                or DATE(doc["day"]) > DATE(a["day"])
            ):
                continue
            if not all(
                type(v) in (str, int)
                and (not isinstance(v, str) or (v.isprintable() and len(v) <= 250))
                for v in doc.values()
            ):
                continue
            if (
                doc.get("kind")
                in (
                    "decision",
                    "loan",
                    "intake",
                    "mentor",
                    "sale",
                    "staff",
                    "facility",
                    "signing",
                    "minutes",
                    "review",
                )
                and doc.get("action")
                and isinstance(doc["action"], str)
                and type(doc.get("id")) is int
                and doc.get("source")
            ):
                yield doc
        except (ValueError, KeyError, TypeError, OSError):
            continue


def profile(d, raw):
    attrs = {
        k: int(v) for k, v in (raw.get("attributes") or {}).items() if integer(v, 20)
    }
    positions = {
        k: int(v)
        for k, v in (raw.get("positionalAbilities") or {}).items()
        if integer(v, 20)
    }
    return {
        "day": d,
        "attrs": attrs,
        "positions": positions,
        "personality": raw.get("personality"),
        "rating": raw.get("averageRating"),
        "training": (raw.get("individualTraining") or {}).get("positionRoleFocus"),
    }


def diff(first, end):
    return {k: v - first[k] for k, v in end.items() if k in first and v != first[k]}


def classify(p):
    # Tier is a review priority, not a prediction of hidden ability.
    value = p["potential"]
    if not value or not p["age"]:
        return "待评估", []
    evidence = []
    if p["age"] <= 18:
        evidence.append("18 岁及以下")
    if p["usage"] and p["usage"]["starts"] >= 3:
        evidence.append("联赛多次首发")
    if p["lack"]:
        evidence.append("一队同位置人选少")
    if (p["attrs"].get("Determination") or 0) >= 15:
        evidence.append("意志力较强")
    if sum(v > 0 for v in p["changes"].values()) >= 3:
        evidence.append("多项属性上升")
    priority = value + min(9, len(evidence) * 3)
    return (
        "S"
        if priority >= 170
        else "A"
        if priority >= 150
        else "B"
        if priority >= 130
        else "C"
    ), evidence


def develop(p, today):
    risks = []
    expires = p["expires"]
    if expires:
        try:
            left = (DATE(expires) - today).days
            if left <= 365:
                risks.append("合同已到期待核" if left < 0 else f"合同余 {left} 天")
            p["days"] = left
        except (ValueError, TypeError):
            pass
    if p["injured"]:
        risks.append("伤停")
    if p["mismatch"]:
        risks.append("实际位置熟练度偏低")
    if sum(v < 0 for v in p["changes"].values()) >= 3:
        risks.append("多项属性下降")
    if p["complaints"]:
        risks.append("训练反馈待复核")
    if p["loan"]:
        path = "外租跟进"
        action = "核租借队位置、约定出场、设施及召回条款，比较两期实际出场"
        if p.get("stalled"):
            risks.append("外租出场未增加")
            action = "先排除伤停、休赛与注册问题，再与租借队沟通并评估召回"
    elif p["group"] == "all":
        if p["usage"] is None:
            action = "核本季参赛记录、资格和可用场次后再安排"
            path = "核出场"
        elif p["recent"]["starts"] == 0 and p["recent"]["minutes"] < 90:
            path = "争取比赛"
            risks.append("近期联赛机会少")
            action = "先核报名和健康，安排合适对手的轮换或梯队比赛，仍无机会再比较外租"
        else:
            path = "一队培养"
            action = "保留有效比赛时间，复核负荷与职责，避免连续疲劳"
    elif p["tier"] == "待评估":
        path = "补教练报告"
        action = "按编号核潜力评价、优势职责和梯队实战，不因缺数放弃"
    elif p["tier"] in ("S", "A") or p["lack"]:
        path = "评估提拔"
        action = "对比一队同位置能力、职责和可得分钟，先评估合练与替补机会"
    elif p["age"] and p["age"] >= 18:
        path = "比较外租"
        action = "逐项核位置竞争、训练设施、联赛水平、约定出场、召回及买断条款"
    else:
        path = "梯队培养"
        action = "优先稳定训练与适龄比赛，月度核成长和导师反馈"
    if p["mismatch"]:
        action = "核实是短期客串还是长期转型，按目标位置协调训练与上场"
    if p.get("days") is not None and p["days"] <= 180:
        action = "先核合同保护、薪资与续签价值，" + action
    if p["injured"]:
        path = "伤后恢复"
        action = "按医疗建议控制分钟，复出后再评估原计划"
    tags = p["tags"]
    role = " ".join(tags)
    focus = (
        ("Reflexes", "Handling", "Decisions")
        if "门将" in role
        else ("Crossing", "Stamina", "Positioning")
        if "翼卫" in role
        else ("Positioning", "Tackling", "Anticipation")
        if "后卫" in role or "后腰" in role
        else ("Off The Ball", "Finishing", "Composure")
        if "前锋" in role
        else ("Passing", "Vision", "Decisions")
    )
    targets = sorted([(p["attrs"][k], k) for k in focus if k in p["attrs"]])
    p.update(
        path=path,
        action=action,
        risks=risks,
        focus=[k for v, k in targets[:2]],
        due=(today + timedelta(days=7 if risks else 30)).isoformat(),
    )


def outcome(row, p, day, feedback, docs):
    """Freeze equal windows around the decision. An unobserved outcome is unknown."""
    start = DATE(row["day"])
    due = start + timedelta(days=30)
    metric = row.get("metric")
    if metric not in METRICS:
        return None
    field = row.get("field", "")
    result = {
        "id": p["id"],
        "name": p["name"],
        "day": row["day"],
        "due": due.isoformat(),
        "action": row["action"],
        "source": row["source"],
        "metric": METRICS[metric],
        "field": field,
        "route": row.get("route", ""),
        "before": None,
        "after": None,
    }
    after = min(DATE(day), due)
    if metric in ("attribute", "position", "loan"):
        samples = p["loans"] if metric == "loan" else p["samples"]

        def number(s):
            if metric == "loan":
                if s.get("loanClub") != row.get("host"):
                    return None
                return s.get("appearances")
            return s["attrs" if metric == "attribute" else "positions"].get(field)

        pairs = [(DATE(s["day"]), number(s)) for s in samples if type(number(s)) is int]
        for d, n in pairs:
            if start - timedelta(days=30) <= d <= start:
                result["before"] = n
            if start < d <= min(DATE(day), due + timedelta(days=14)):
                result["after"] = n
                result["observed"] = d.isoformat()
                if d >= due:
                    break
    else:

        def value(lo, hi):
            if hi <= lo:
                return None
            if metric == "feedback":
                reports = [r for d, r in feedback if lo < DATE(d) <= hi]
                return (
                    len({r["id"] for r in reports if p["name"] in r.get("names", [])})
                    if p["unique"]
                    and any(p["name"] in r.get("names", []) for r in reports)
                    else None
                )
            games = [g for g in p["games"] if lo < DATE(g["day"]) <= hi]
            return (
                sum(g["start"] if metric == "starts" else g["minutes"] for g in games)
                if games
                else None
            )

        result.update(
            before=value(start - timedelta(days=30), start), after=value(start, after)
        )
    status = "观察中" if DATE(day) < due else "待复核"
    b, e = result["before"], result["after"]
    if DATE(day) >= due and (
        b is None
        or e is None
        or (
            metric in ("attribute", "position", "loan")
            and result.get("observed", "") < due.isoformat()
        )
    ):
        status = "样本不足"
    if b is not None and e is not None:
        result["change"] = e - b
        if metric == "loan" and e < b:
            status = "样本不足"  # A counter reset cannot measure playing time.
    if status == "待复核":
        up = e < b if metric == "feedback" else e > b
        result["hint"] = (
            "核职责和健康后考虑保留" if up else "核伤停、赛程与训练负荷，考虑调整或撤回"
        )
    for doc in docs:
        if (
            doc["kind"] == "review"
            and doc.get("anchor") == row["day"]
            and doc["day"] >= due.isoformat()
        ):
            status = "已复核"
            result.update(verdict=doc["action"], reviewDay=doc["day"])
    return dict(result, status=status, comparable="hint" in result)


def learn(tracked):
    groups = defaultdict(list)
    for t in tracked:
        if t.get("comparable") and t.get("route"):
            groups[t["route"], t["metric"], t.get("field", "")].append(t)
    lessons = []
    for (route, metric, field), trials in groups.items():
        good = sum(
            t["change"] < 0 if metric == METRICS["feedback"] else t["change"] > 0
            for t in trials
        )
        n = len(trials)
        tip = (
            "样本少，逐人复核。"
            if len({t["id"] for t in trials}) < 3
            else (
                "优先检查相似人选能否延续，保留对照。"
                if good * 2 > n
                else "优先查未改善案例和干扰因素，调整单一变量。"
            )
        )
        lessons.append(
            {
                "route": route,
                "metric": metric + " " + field,
                "n": n,
                "better": good,
                "tip": tip,
            }
        )
    return sorted(lessons, key=lambda t: -t["n"])


def consolidate(db, a, epoch, tracked, docs):
    # Retain completed comparisons when an older player has moved on or a season rolls over.
    prev = db.execute(
        "SELECT value FROM meta WHERE name=?", ("academy_analysis",)
    ).fetchone()
    by_key = {(t["id"], t["name"], t["day"]): t for t in tracked}
    if prev:
        old = json.loads(prev[0])
        if (
            old
            and old.get("epoch") == epoch
            and old.get("day", "") <= a["day"]
            and all(old.get(k) == a[k] for k in ("branch", "club"))
        ):
            for item in old["tracking"]:
                ident = (item["id"], item["name"], item["day"])
                if item.get("comparable") or item.get("verdict"):
                    by_key[ident] = item
                elif ident not in by_key:
                    by_key[ident] = dict(item, status="样本不足")
    results = []
    for doc in docs:
        ident = (
            doc["id"],
            doc.get("name"),
            doc.get("anchor") if doc["kind"] == "review" else doc["day"],
        )
        if ident not in by_key:
            continue
        entry = by_key[ident]
        if doc["kind"] == "decision" and doc["action"] == entry["action"]:
            results.append(entry)
        elif doc["kind"] == "review" and doc["day"] >= entry["due"]:
            entry.update(verdict=doc["action"], reviewDay=doc["day"], status="已复核")
    return sorted(
        results,
        key=lambda t: (t["status"] != "待复核", t["status"] == "已复核", t["due"]),
    )


def mentoring_plan(day, index, youth, samples, history, loans):
    """Distinguish evidence of group membership from same-day first-team options."""
    observed, groups = (
        (history[-1][0], history[-1][1]["groups"]) if history else (None, [])
    )
    member_ids = {m["playerId"] for g in groups for m in g["members"]}
    changes = []
    for g in groups:
        if len(g["members"]) < 3:
            changes.append({"group": g["name"], "reason": "不足三人"})
        for m in g["members"]:
            pid = m["playerId"]
            row = index.get(pid)
            if (
                not row
                or row[0] != day
                or row[1] != "all"
                or row[2][1] != m["name"]
                or pid in loans
                or "loan" in str(row[2][14])
            ):
                changes.append(
                    {"group": g["name"], "check": pid, "reason": "核本人队籍与外租"}
                )
    pool = [
        {
            "id": p["id"],
            "name": p["name"],
            "age": p["age"],
            "position": p["position"],
            "personality": p["personality"],
            "determination": p["attrs"].get("Determination"),
            "profileDay": p["samples"][-1]["day"] if p["samples"] else None,
            "tier": p["tier"],
            "injured": p["injured"],
        }
        for p in youth
        if p["group"] == "all"
        and p["asOf"] == day
        and not p["loan"]
        and p["id"] not in member_ids | loans
    ]
    mentors = []
    for asof, group, r in index.values():
        age = integer(r[2], 80)
        if (
            asof != day
            or group != "all"
            or not age
            or age < 26
            or not r[8]
            or "loan" in str(r[14])
            or r[0] in member_ids | loans
        ):
            continue
        position = set(insights.position_tags(r[3]))
        data = samples[r[0], r[1]]
        latest = max(data, default=None)
        mentors.append(
            {
                "id": r[0],
                "name": r[1],
                "age": age,
                "position": r[3],
                "personality": r[8],
                "injured": "injured" in str(r[14]),
                "determination": profile(latest, data[latest])["attrs"].get(
                    "Determination"
                )
                if latest
                else None,
                "profileDay": latest,
                "options": [
                    p["id"]
                    for p in pool
                    if position.intersection(insights.position_tags(p["position"]))
                ],
            }
        )
    count = len(groups) if observed else None
    status = "尚无有效回读" if observed is None else f"{observed} 回读 {count} 组"
    if changes:
        status += f"，{len(changes)} 项成员变化待核"
    check = (
        "先复核实际分组"
        if observed != day or changes
        else ("核实空组后自主选人建组" if not groups else "核人员变化、反馈和培养效果")
    )
    return mentors, {
        "asOf": observed,
        "count": count,
        "changes": changes,
        "learners": pool,
        "summary": f"导师小组 · {status}。当日一队未列入已知分组的导师候选 {len(mentors)} 人、U21 学员 {len(pool)} 人。{check}。用 --topic mentors 查人选，以游戏回读为准。",
    }


def build(db, a, workspace):
    h, epoch = read_history(db, a)
    docs = sorted(history_for(workspace, a, epoch), key=lambda x: x["day"])
    day = a["day"]
    today = DATE(day)
    index = {}
    samples = defaultdict(dict)
    names = Counter()
    loans = defaultdict(dict)
    debut = {}
    additions = set()
    extras = {}
    coverage = {}
    notes = defaultdict(list)
    for record in docs:
        notes[record["id"]].append(record)
    for d, r in h["profile"]:
        if r.get("id") and r.get("name"):
            samples[r["id"], r["name"]][d] = r
    for d, r in h["loans"]:
        for item in r.get("playersOutOnLoan") or []:
            if item.get("playerId") and item.get("name"):
                loans[item["playerId"], item["name"]][d] = dict(item, day=d)

    def last(k):
        return h[k][-1][1] if h[k] else {}

    for group in GROUPS:
        if not h[group]:
            continue
        seen = set()
        for d, record in h[group]:
            for r in record["players"]:
                if group == "youth":
                    debut.setdefault((r[0], r[1]), d)
                    if seen and d > h[group][0][0] and r[0] not in seen:
                        additions.add(r[0])
                seen.add(r[0])
        scanned, record = h[group][-1]
        coverage[group] = {
            "day": scanned,
            "total": record["total"],
            "count": len(record["players"]),
        }
        more = {m["id"]: m for m in record.get("development") or []}
        for r in record["players"]:
            if r[0] not in index or index[r[0]][0] < scanned:
                index[r[0]] = (scanned, group, r)
                extras[r[0]] = more.get(r[0], {})
    for item in last("loans").get("playersOutOnLoan") or []:
        pid = item.get("playerId")
        if pid and pid > 0 and pid not in index and item.get("name"):
            index[pid] = (
                h["loans"][-1][0],
                "loan",
                [pid, item["name"], item.get("age"), item.get("position")]
                + [None] * 10
                + ["loan", None],
            )
    info = {r["id"]: r for r in a.get("roster", [])}
    usage = {r["id"]: r for r in a.get("review", {}).get("people", [])}
    names.update(row[1] for _, _, row in index.values())
    senior = defaultdict(list)
    for d, group, row in index.values():
        if group == "all" and "loan" not in str(row[14]):
            for tag in set(insights.position_tags(row[3])):
                senior[tag].append(
                    {"id": row[0], "name": row[1], "age": row[2], "expires": row[12]}
                )
    candidates = []
    tracked = []
    alerts = last("loans")
    watched = {x.get("playerId") for x in alerts.get("developmentOnesToWatch", [])}
    for pid, (asof, group, r) in index.items():
        name = r[1]
        age = integer(r[2], 80)
        flags = str(r[14]).split(",")
        player = usage.get(pid, {})
        if player.get("name") != name:
            player = {}
        observed = info.get(pid, {})
        if observed.get("name") != name:
            observed = {}
        sel = observed.get("selection") or {}
        docs_for = [x for x in notes[pid] if x.get("name") == name]
        data = samples[pid, name]
        past = sorted(data.items())[-14:]
        log = [profile(d, v) for d, v in past]
        attrs = log[-1]["attrs"] if log else {}
        previous = log[0]["attrs"] if len(log) >= 2 else {}
        change = diff(previous, attrs)
        old = data[max(data)] if data else {}
        extra = extras.get(pid, {})
        loanlog = list(loans[pid, name].values())
        loan = loanlog[-1] if loanlog and loanlog[-1]["day"] >= asof else {}
        away = "loan" in flags or bool(loan)
        if not away and group == "all" and age and age > 21 and not docs_for:
            continue
        target = loan.get("loanClub") or extra.get("loanClub")
        earlier = [
            m
            for m in loanlog
            if target
            and m.get("loanClub") == target
            and (today - DATE(m["day"])).days >= 28
        ]
        stalled = bool(
            earlier
            and type(loan.get("appearances")) is int
            and earlier[-1].get("appearances") == loan["appearances"]
        )
        tags = insights.position_tags(r[3])
        complaints = [
            {"day": d, "reason": m.get("reason")}
            for d, m in h["training_feedback"]
            if (today - DATE(d)).days < 56
            and names[name] == 1
            and name in m.get("names", [])
        ]
        p = {
            "id": pid,
            "name": name,
            "unique": names[name] == 1,
            "age": age,
            "group": group,
            "asOf": asof,
            "position": r[3],
            "tags": tags,
            "loan": away,
            "host": target,
            "loanData": loan,
            "loans": loanlog[-90:],
            "stalled": stalled,
            "personality": r[8] or old.get("personality"),
            "best": r[9] or old.get("bestRole"),
            "oop": r[10] or old.get("bestOopRole"),
            "potential": integer(r[11]) or integer(old.get("perceivedPotential")),
            "potentialDay": asof if integer(r[11]) else max(data, default=None),
            "expires": r[12],
            "days": None,
            "role": extra.get("agreedPlayingTime") or player.get("role"),
            "rating": extra.get("averageRating"),
            "condition": r[4],
            "sharpness": r[5],
            "fatigue": r[6],
            "injured": "injured" in flags,
            "flags": flags,
            "training": observed.get("plan"),
            "selected": sel,
            "usage": player.get("usage"),
            "recent": player.get("recent"),
            "games": player.get("appearances", []),
            "mismatch": bool(
                sel.get("review")
                or (
                    observed.get("different") and sel.get("level") and sel["level"] < 15
                )
            ),
            "attrs": attrs,
            "samples": log,
            "changes": change,
            "notes": player.get("notes", []),
            "complaints": complaints,
            "lack": any(len(senior[t]) <= 1 for t in tags),
            "seen": debut.get((pid, name)),
            "new": pid in additions,
            "watch": pid in watched,
            "records": docs_for,
        }
        if p["games"] and log:
            for s in log:
                s["minutes"] = (
                    sum(z["minutes"] for z in p["games"] if z["day"] <= s["day"])
                    if season(s["day"]) == a["season"]
                    else None
                )
        p["tier"], p["evidence"] = classify(p)
        develop(p, today)
        p["priority"] = sum(
            [
                5 * (p["days"] is not None and p["days"] <= 180),
                4 * p["injured"],
                4 * p["mismatch"],
                4 * p["stalled"],
                3 * ("近期联赛机会少" in p["risks"]),
                2 * bool(complaints),
                int(p["new"]),
            ]
        )
        for doc in docs_for:
            if doc["kind"] == "decision":
                entry = outcome(doc, p, day, h["training_feedback"], docs_for)
                if entry:
                    tracked.append(entry)
        candidates.append(p)
    candidates.sort(
        key=lambda p: (
            ["S", "A", "B", "C", "待评估"].index(p["tier"]),
            -(p["potential"] or 0),
            p["id"],
        )
    )
    for p in candidates:
        peers = [
            other
            for other in candidates
            if other["age"]
            and p["age"]
            and abs(p["age"] - other["age"]) <= 1
            and set(other["tags"]) & set(p["tags"])
            and p != other
        ]
        p["peers"] = {
            k: median(values)
            for k in p["attrs"]
            if len(
                values := [other["attrs"][k] for other in peers if k in other["attrs"]]
            )
            >= 2
        }
    successors = []
    for tag, older in sorted(senior.items()):
        retiring = [
            m
            for m in older
            if m["age"]
            and m["age"] >= 29
            or m["expires"]
            and str(m["expires"]) <= str(today + timedelta(days=730))
        ]
        pool = [
            p
            for p in candidates
            if tag in p["tags"] and p.get("age") and p["age"] <= 21
        ]
        options = [
            {
                "id": p["id"],
                "when": "现在核轮换"
                if p["group"] == "all" and not p["loan"] and not p["injured"]
                else "下季复查"
                if p["age"] >= 18
                else "两至三季跟踪",
            }
            for p in pool
        ]
        successors.append(
            {"tag": tag, "team": older, "review": retiring, "options": options}
        )
    by_id = {p["id"]: p for p in candidates}
    youth = [p for p in candidates if p["age"] and p["age"] <= 21]
    total = sum(p["usage"]["minutes"] for p in usage.values())
    mins = sum(p["usage"]["minutes"] for p in youth if p.get("usage"))
    promotions = {}
    for d, r in h["operation"]:
        arg = r.get("arguments") or {}
        if (
            r.get("status") == "Applied"
            and arg.get("operation") == "promote_first_team"
            and arg.get("player_id") in by_id
            and season(d) == a["season"]
        ):
            promotions[arg["player_id"]] = d
    board = []
    for d, row in h["confidence"]:
        status = row.get("BoardCultureProgressString")
        if status and (not board or status != board[-1]["status"]):
            board.append({"day": d, "status": status})
    focus = sorted(candidates, key=lambda p: (-p["priority"], -(p["potential"] or 0)))
    suggestions = []
    for p in focus:
        if p["age"] and p["age"] > 21:
            continue
        if p["risks"] or p["tier"] in ("S", "A"):
            suggestions.append(
                {
                    "id": p["id"],
                    "text": f"{p['name']} · {'、'.join(p['risks']) or p['tier']} · {p['action']}",
                }
            )
    if not h["youth"] or h["youth"][-1][0] != day:
        suggestions.insert(
            0, {"id": None, "text": "尚无当日青年名单。先读全队，核编号和在队状态。"}
        )
    results = consolidate(db, a, epoch, tracked, docs)
    for t in reversed(results):
        if t["status"] == "待复核":
            suggestions.insert(
                0,
                {
                    "id": t["id"] if t["id"] in by_id else None,
                    "text": f"{t['name']} · {t['metric']} {t['before']} → {t['after']} · {t['hint']}",
                },
            )
    lessons = learn(results)
    for p in candidates:
        plans = [
            r
            for r in results
            if r["id"] == p["id"] and r["name"] == p["name"] and r["status"] != "已复核"
        ]
        if plans:
            p["due"] = plans[0]["due"]
        p["reviews"] = plans
        p["lessons"] = [
            l for l in lessons if any(t["route"] == l["route"] for t in plans)
        ]
    mentors, mentoring = mentoring_plan(
        day,
        index,
        youth,
        samples,
        h["mentors"],
        {item.get("playerId") for item in alerts.get("playersOutOnLoan") or []}
        if h["loans"] and h["loans"][-1][0] == day
        else set(),
    )
    return {
        "branch": a["branch"],
        "club": a["club"],
        "day": day,
        "season": a["season"],
        "league": a.get("league"),
        "epoch": epoch,
        "coverage": coverage,
        "players": candidates,
        "alumni": [
            {"id": pid, "name": name, "seen": seen}
            for (pid, name), seen in debut.items()
            if pid not in index
        ],
        "successors": successors,
        "board": board[-6:][::-1],
        "mandate": a.get("mandate", {}),
        "boardDay": h["confidence"][-1][0] if h["confidence"] else None,
        "resources": last("staff"),
        "vision": last("board"),
        "dates": {
            k: h[k][-1][0] for k in ("loans", "staff", "board", "mentors") if h[k]
        },
        "groups": last("mentors").get("groups", []),
        "intake": 0
        if alerts.get("daysUntilYouthIntake") == 0
        else integer(alerts.get("daysUntilYouthIntake"), 366),
        "counts": {
            "tiers": dict(Counter(p["tier"] for p in youth)),
            "u21": len(youth),
            "minutes": mins,
            "total": total,
            "promotions": [{"id": i, "day": d} for i, d in promotions.items()],
            "starts": sum(p["usage"]["starts"] for p in youth if p["usage"]),
            "playersUsed": sum(bool(p.get("games")) for p in youth),
            "loan": sum(p["loan"] for p in candidates),
        },
        "suggestions": suggestions,
        "tracking": results,
        "lessons": lessons,
        "records": docs,
        "mentors": mentors,
        "mentoring": mentoring,
    }


def brief(x):
    lines = [
        HEADER,
        f"# 青训中心 · {x['club']} · {x['day']} · {x['branch']}",
        "数据仅用于复查，先核现场与名单。潜力为评价值。按编号查 scripts/academy.py，采纳后记录，次月复核。",
    ]
    if x.get("mentoring"):
        lines.append(x["mentoring"]["summary"])
    lines.extend(
        f"{label} {c['count']}/{c['total']} 人 · {c['day']}"
        for k, label in zip(GROUPS, ("一队", "青年", "预备"))
        if (c := x["coverage"].get(k))
    )
    if x["board"]:
        lines.append(x["board"][0]["status"])
    lines.extend(x["mandate"].get("checks", []))
    lines.extend(t["text"] for t in x["suggestions"][:5])
    lines.extend(
        f"{r['route']} · {r['metric']} 向好 {r['better']}/{r['n']} · {r['tip']}"
        for r in x["lessons"][:4]
    )
    lines.extend(
        f"{p['id']} {p['name']} · {p['tier']} · {p['path']} · {p['due']}"
        for p in x["players"][:5]
    )
    lines.extend(
        f"{r['name']} {r['metric']} · {r['before']} → {r['after']} · {r['status']} · {r.get('verdict') or r.get('hint', '')}"
        for r in x["tracking"][:6]
    )
    return "\n".join(lines) + "\n"


def publish(root, state, x):
    marker = '{"generatedBy":"fm27-career-archive",'
    coaching.publish_file(
        root,
        state,
        "ACADEMY.json",
        marker,
        encode({"generatedBy": "fm27-career-archive", "snapshot": x}),
    )
    coaching.publish_file(
        root,
        state,
        "ACADEMY.md",
        HEADER,
        brief(x) if x else HEADER + "\n等待当日档案。\n",
    )
