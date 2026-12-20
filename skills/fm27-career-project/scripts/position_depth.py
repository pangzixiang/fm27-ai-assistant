"""Read-only squad planning. Shared between the archive publisher and Hermes."""

import re
from collections import Counter
from datetime import UTC, date, datetime, timedelta

POSITIONS = [
    "GK",
    "DR",
    "DL",
    "DC",
    "WBR",
    "WBL",
    "DM",
    "MR",
    "ML",
    "MC",
    "AMR",
    "AML",
    "AMC",
    "ST",
]
CENTRAL = {p + side: p for p in ("DC", "DM", "MC", "AMC", "ST") for side in "LR"}
CENTRAL["STC"] = "ST"
BLOCKED = {"injured", "loan", "suspended", "ineligible"}


def family(code):
    key = code.strip().upper()
    key = CENTRAL.get(key, key)
    if key not in POSITIONS:
        raise ValueError("未知位置，需核有球与无球站位")
    return key


def shape(text):
    slots = []
    for token in text.split(","):
        pair = token.split("/")
        if len(pair) not in (1, 2):
            raise ValueError("每席用 IP 或 IP/OOP")
        slots.append((family(pair[0]), family(pair[-1])))
    if (
        len(slots) != 11
        or slots.count(("GK", "GK")) != 1
        or any(ip != oop and "GK" in (ip, oop) for ip, oop in slots)
    ):
        raise ValueError("需要按槽位顺序提供含一名门将的十一席")
    return slots


def key(slot):
    return slot[0] if slot[0] == slot[1] else "/".join(slot)


def level(person, slot):
    values = [person["ratings"].get(k) for k in slot]
    if all(type(v) is int and 1 <= v <= 20 for v in values):
        return min(values)
    return 0


def matches_handoff_time(when, ticks):
    """Compare a handoff time without rounding the file identity used for dispatch."""
    match = re.fullmatch(
        r"\d{4}-\d\d-\d\d[T ]\d\d:\d\d:\d\d(?:[.,](\d{1,7}))?(?:Z|[+-]\d\d:?\d\d)",
        str(when),
    )
    if not match:
        return False
    try:
        recorded = datetime.fromisoformat(when)
        micros, last_tick = divmod(int(ticks), 10)
        actual = datetime.min.replace(tzinfo=UTC) + timedelta(microseconds=micros)
    except (ValueError, OverflowError):
        return False
    fraction = match[1] or ""
    if not fraction:
        return recorded == actual.replace(microsecond=0)
    if len(fraction) == 7:
        # fromisoformat truncates the seventh digit of the .NET timestamp.
        return recorded == actual and int(fraction[-1]) == last_tick
    # Older handoffs used both truncation and rounding to microseconds.
    return recorded == actual or (
        len(fraction) == 6
        and last_tick >= 5
        and recorded - actual == timedelta(microseconds=1)
    )


def confirmed(state, stamp):
    """Cross-check the saved file against any precise evidence at handoff."""
    proof = state.get("last_confirmed_save")
    if not isinstance(proof, dict):
        return True
    if proof.get("game_date") and proof["game_date"] != state["game_date"]:
        return False
    _, modified, size = stamp["stamp"].split("/")
    if proof.get("size_bytes") and str(proof["size_bytes"]) != size:
        return False
    when = proof.get("saved_at_utc")
    return not when or matches_handoff_time(when, modified)


def project(snapshot, state, saved, stamp):
    """Only join matching identities. Last cycle's ratings are leads, not a fresh XI."""
    if not saved or not stamp:
        return None
    branch, club, day = (snapshot[k] for k in ("branch", "club", "day"))
    if (
        not branch
        or not club
        or club == "Unemployed"
        or (branch, club, day)
        != (state.get("save_branch_key"), state.get("club"), state.get("game_date"))
        or (branch, club) != (saved.get("branch"), saved.get("club"))
        or (state.get("save_file") and state["save_file"] != stamp.get("file"))
    ):
        return None
    lag = (date.fromisoformat(day) - date.fromisoformat(saved["day"])).days
    if not 0 <= lag <= 7 or (not lag and not confirmed(state, stamp)):
        return None
    roster = {r["id"]: r for r in snapshot.get("roster", [])}
    players = {}
    for p in saved["players"]:
        pid = p["id"]
        if type(pid) is not int or pid <= 0 or pid in players:
            raise ValueError("存档球员编号重复或不可用")
        current = roster.get(pid)
        if lag and (not current or not p["first"]):
            continue
        if p["group"] == "loanOut" or "loan" in (current or {}).get("flags", []):
            continue
        row = {
            k: p.get(k)
            for k in (
                "id",
                "name",
                "first",
                "age",
                "end",
                "loanEnd",
                "ratings",
                "left",
                "right",
                "skills",
            )
        }
        row["flags"] = current["flags"] if current else ["unverified"]
        if current:
            row["name"] = current["name"]
        players[pid] = row
    if not players:
        return None
    plans = []
    for plan in saved["plans"]:
        position_list = ",".join(key((s["ip"], s["oop"])) for s in plan["slots"])
        if position_list not in plans:
            shape(position_list)
            plans.append(position_list)
    return {
        "savedDay": saved["day"],
        "players": list(players.values()),
        "plans": plans,
        "starters": [] if lag else saved["starters"],
        "bench": [] if lag else saved["bench"],
        "missing": sorted(
            i
            for i, r in roster.items()
            if i not in players and "loan" not in r["flags"]
        ),
        "truncated": bool(snapshot.get("truncated") or not roster),
    }


def options(pool, slot, minimum):
    return sorted(
        (p for p in pool if level(p, slot) >= minimum),
        key=lambda p: (-level(p, slot), not p["first"], p["id"]),
    )


def coverage(players, slots, minimum):
    """Same scarcity order and augmenting paths as web/depth.js. One player, one seat."""
    needs = Counter(slots)
    eligible = {s: [p["id"] for p in options(players, s, minimum)] for s in needs}
    order = sorted(needs, key=lambda s: len(eligible[s]) / needs[s])
    used = {}

    def place(slot, side, visited):
        for pid in eligible[slot]:
            if pid not in used:
                used[pid] = (slot, side)
                return True
        for pid in eligible[slot]:
            if pid in visited:
                continue
            visited.add(pid)
            if place(*used[pid], visited):
                used[pid] = (slot, side)
                return True
        return False

    for side in (0, 1):
        for slot in order:
            for _ in range(needs[slot]):
                place(slot, side, set())
    first = sum(side == 0 for _, side in used.values())
    gaps = {}
    shared = []
    for slot, n in needs.items():
        missing = n * 2 - sum(at == slot for at, _ in used.values())
        if missing:
            gaps[key(slot)] = missing
            if missing > max(0, 2 * n - len(eligible[slot])):
                shared.append(key(slot))
    result = {"first": first, "rotation": len(used) - first, "gaps": gaps}
    if shared:
        result["shared"] = shared
    return result, used


def audit(ids, bench, slots, roster, out):
    if len(ids) != 11 or len(set(ids + bench)) != len(ids + bench):
        raise ValueError("首发需十一人，首发和替补编号均不可重复")
    findings, lineup = [], []
    for i, pid in enumerate(ids + bench):
        p = roster.get(pid)
        flags = list(p["flags"]) if p else ["unknown"]
        if pid in out:
            flags.append("excluded")
        if p and not p["first"]:
            flags.append("verifyPromotion")
        if i < 11:
            score = level(p, slots[i]) if p else 0
            seat = {"slot": i, "id": pid, "at": key(slots[i]), "fit": score or None}
            lineup.append({**seat, "name": p.get("name") if p else None})
            if score < 18 or flags:
                findings.append({**seat, "flags": flags})
        elif flags:
            findings.append({"bench": pid, "flags": flags})
    subs = [
        roster[i]
        for i in bench
        if i in roster
        and i not in out
        and roster[i]["first"]
        and not roster[i]["flags"]
    ]
    direct = {
        key(s): [{"id": p["id"], "fit": level(p, s)} for p in options(subs, s, 15)]
        for s in dict.fromkeys(slots)
    }
    return {
        "lineup": lineup,
        "check": findings,
        "noDirectSub15": [pos for pos, ready in direct.items() if not ready],
        "directSub15": direct,
    }


def handoff_selection(a):
    """Use a complete same-token get_squad + get_tactics pair from the handoff."""
    if a.get("truncated"):
        return None
    by_slot = {}
    positions = {}
    for row in a.get("roster", []):
        ix = row.get("slot")
        selection = row.get("selection")
        if ix is None and not selection:
            continue
        if type(ix) is not int or ix < 0 or ix in by_slot:
            return None
        if ix < 11:
            if not selection or selection.get("slot") != ix:
                return None
            # GameStateReader combines IP and OOP only when they differ.
            label = selection.get("position")
            if not isinstance(label, str) or selection.get("family") != CENTRAL.get(
                label, label
            ):
                return None
            ip, split, oop = label.partition(" / 无球:")
            try:
                positions[ix] = (family(ip), family(oop if split else ip))
            except ValueError:
                return None
        elif selection:
            return None
        by_slot[ix] = row["id"]
    if not all(i in by_slot for i in range(11)):
        return None
    if len(set(by_slot.values())) != len(by_slot):
        return None
    return [by_slot[i] for i in sorted(by_slot)], [positions[i] for i in range(11)]


def report(
    a, *, formation=None, xi=None, bench=None, out=(), position=None, player=None
):
    d = a.get("depth")
    if not d:
        return {"status": "深度数据未同步，按现场名单、双阶段站位和球员详情核查"}
    plans = d["plans"]
    fresh = d["savedDay"] == a["day"]
    result = {
        "savedDay": d["savedDay"],
        "asOf": a["day"],
        "missing": d["missing"],
        "truncated": d["truncated"],
        "note": "同日存档，赛前另核名单、报名、体况与当前槽位"
        if fresh
        else "上轮参考，仅保留当日名单交集，必须重新核对变动",
    }
    handoff = handoff_selection(a) if formation is None else None
    if formation is not None:
        slots = shape(formation)
    elif len(plans) == 1:
        slots = shape(plans[0])
    else:
        # Never infer the active tactic from plan order, a name, or IP alone.
        if (
            not handoff
            or (fresh and handoff[0][:11] != d["starters"])
            or sum(shape(plan) == handoff[1] for plan in plans) != 1
        ):
            return {**result, "plans": plans, "status": "按实机槽位指定 --shape"}
        slots = handoff[1]
        result["note"] += "。交班首发双阶段站位匹配唯一存档阵型"
    result["shape"] = ",".join(map(key, slots))
    people = {p["id"]: p for p in d["players"]}
    if player is not None and player not in people:
        raise ValueError("该球员未在本队已核名单中，重读游戏档案")
    if set(out) - people.keys():
        raise ValueError("排除名单含当前数据未覆盖的编号")
    senior = [p for p in people.values() if p["first"] and p["id"] not in out]
    ready = [p for p in senior if not p["flags"]]
    youth = [
        p
        for p in people.values()
        if not p["first"]
        and p["id"] not in out
        and not BLOCKED.intersection(p["flags"])
    ]
    result["excluded"] = sorted(out)
    result["verify"] = {p["id"]: p["flags"] for p in senior if p["flags"]}
    result["squad18"], used = coverage(senior, slots, 18)
    result["squad15"] = coverage(senior, slots, 15)[0]
    result["available18"] = coverage(ready, slots, 18)[0]
    result["available15"], rotation = coverage(ready, slots, 15)
    result["example15"] = [
        {
            key(s): [
                pid for pid, assignment in rotation.items() if assignment == (s, side)
            ]
            for s in dict.fromkeys(slots)
        }
        for side in (0, 1)
    ]
    if fresh:
        result["potential18"] = coverage(senior + youth, slots, 18)[0]
    if xi is not None:
        proposed = audit(xi, bench or [], slots, people, set(out))
        if bench is None:
            proposed.pop("noDirectSub15")
            proposed.pop("directSub15")
        result["proposed"] = proposed
    elif bench is not None:
        raise ValueError("检查替补需要同时提交 --xi")
    elif fresh and not formation and len(d["starters"]) == 11 and all(d["starters"]):
        result["savedXI"] = audit(d["starters"], d["bench"], slots, people, set(out))
    elif not formation:
        if handoff and handoff[1] == slots:
            selected = handoff[0]
            result["handoffXI"] = audit(
                selected[:11], selected[11:], slots, people, set(out)
            )
            result["note"] += "。交班名单按存档站位试算，需核当前双阶段及变动"
        else:
            result["note"] += "。首发替补待核，按现场传 --shape --xi --bench"
    if player is not None:
        p = people[player]
        result["player"] = p
        result["afterExit18"] = coverage(
            [r for r in senior if r["id"] != player], slots, 18
        )[0]
        result["afterExit15"] = coverage(
            [r for r in senior if r["id"] != player], slots, 15
        )[0]
    if position:

        def pick(p):
            assignment = used.get(p["id"])
            info = {
                k: p.get(k)
                for k in ("id", "name", "first", "age", "end", "loanEnd", "flags")
            }
            return {
                **info,
                "fit": level(p, slot),
                "covers": [key(s) for s in dict.fromkeys(slots) if level(p, s) >= 15],
                "assigned18": key(assignment[0]) if assignment else None,
            }

        pair = position.split("/")
        if len(pair) > 2:
            raise ValueError("位置用 IP 或 IP/OOP")
        slot = (family(pair[0]), family(pair[-1]))
        choices = options(senior + youth, slot, 12)
        result["position"] = key(slot)
        result["candidates12"] = [pick(p) for p in choices]
        focus = {p["id"] for p in choices}
    elif player is not None:
        focus = {player}
    else:
        focus = set()
    if focus:
        result["live"] = [
            {
                k: r.get(k)
                for k in (
                    "id",
                    "condition",
                    "sharpness",
                    "fatigue",
                    "risk",
                    "plan",
                    "selection",
                )
            }
            for r in a["roster"]
            if r["id"] in focus
        ]
    return result


def brief(a):
    r = report(a)
    if "status" in r:
        return r["status"]

    def describe(name):
        case = r[name]
        gaps = (
            "、".join(
                f"{pos}缺{v}" + ("含兼任冲突" if pos in case.get("shared", []) else "")
                for pos, v in case["gaps"].items()
            )
            or "齐"
        )
        return f"{case['first']}+{case['rotation']}（{gaps}）"

    lines = [
        f"{r['savedDay']} {r['note']}。先排十一人再配独立轮换，未达标不等于不能上场。",
        f"在册 18 分 {describe('squad18')}，15 分 {describe('squad15')}。",
        f"去除已知伤停、资格受限及未核名单后 18 分 {describe('available18')}，15 分 {describe('available15')}。",
    ]
    if r["missing"] or r["truncated"]:
        lines.append("名单未覆盖完整，补核缺员后再判断。")
    if "potential18" in r:
        lines.append(
            "计入其他梯队试算 18 分 "
            + describe("potential18")
            + "，先查是否可提拔、可报名。"
        )
    people = {p["id"]: p for p in a["depth"]["players"]}
    if r["squad18"]["gaps"]:
        for code in list(r["squad18"]["gaps"])[:3]:
            bits = code.split("/")
            slot = (bits[0], bits[-1])
            pool = options(
                [p for p in people.values() if p["first"] and not p["flags"]], slot, 15
            )
            choices = "、".join(f"#{p['id']} {level(p, slot)}" for p in pool[:4])
            if choices:
                lines.append(f"{code} 可复核 {choices}。")
    if xi := r.get("savedXI") or r.get("handoffXI"):
        source = "存档" if "savedXI" in r else "交班"
        checks = "、".join(
            f"{x['at']}#{x['id']} {x['fit'] or '未知'}"
            for x in xi["check"]
            if "slot" in x
        )
        if checks:
            lines.append(source + "首发低于18或状态需核 " + checks + "。")
        if xi["noDirectSub15"]:
            lines.append(
                source + "替补缺15分直接覆盖 " + "、".join(xi["noDirectSub15"]) + "。"
            )
    lines.append(
        "按实际阵型用 review.py --topic depth 核首发和替补，--position 查候选，--out 试算缺阵或离队。优先核兼任和提拔，再比较职责、训练与引援。"
    )
    return "\n".join(lines)
