"""Small, evidence-only match and training brief for the active Hermes career."""

import datetime as dt
import json
import os
import re
import tempfile
from collections import Counter
from pathlib import Path

import recruitment
from archive import season

HEADER = "<!-- FM27 generated coaching brief -->"
NAME = r"[\u3400-\u9fffA-Za-zÀ-ž·.' -]{2,45}"
PARTS = {"无球阶段": "oop", "有球阶段": "role", "附加": "focus", "额外": "focus"}


def feedback(data):
    """Only extract known complaint templates. No mailbox text or suggested actions."""
    body = data.get("body")
    mid = str(data.get("messageId") or "")
    if not (isinstance(body, str) and re.fullmatch(r"\d{1,22}", mid)):
        return
    # UI readbacks can include other messages or lists of unrelated players.
    if body.count("表达了对最近训练课质量的不满") > 1:
        return {"id": mid, "reason": "混合正文待复查", "names": []}
    specific = re.search(
        rf"({NAME})认为所指定的(无球阶段|有球阶段|附加|额外)(?:个人)?训练项目(?:目前)?(?:没有|毫无)效果",
        body,
    )
    if specific:
        name = specific[1].strip()
        if name + "表达了对最近训练课质量的不满" in body:
            return {"id": mid, "reason": PARTS[specific[2]], "names": [name]}
    group = re.search(r"据说现在(.{2,450}?)等球员都对训练表示了不满", body)
    if group:
        names = [v.strip() for v in re.split("[，、和]", group[1])]
        reason = "原因待查"
        if re.search(
            "个人训练[^。]{0,18}(?:没有效果|毫无效果|不会再产生额外的成果)", body
        ):
            reason = "个人训练收益低，具体项目待查"
        elif "没有一个特别的原因" in body:
            reason = "无共同主因"
        return {
            "id": mid,
            "reason": reason,
            "names": [n for n in names if re.fullmatch(NAME, n)],
        }
    if "表达了对最近训练课质量的不满" in body:
        return {"id": mid, "reason": "个别原因待查", "names": []}


def pair(value, home):
    m = re.fullmatch(r"\s*(\d+(?:\.\d+)?)\s*[-–]\s*(\d+(?:\.\d+)?)\s*", str(value))
    if m:
        a, b = map(float, m.groups())
        return [a, b] if home else [b, a]


def fixture(match, club):
    opponent = match["opponentName"]
    for home in (True, False):
        first, second = (club, opponent) if home else (opponent, club)
        score = re.fullmatch(
            re.escape(first) + r"\s+(\d+)\s*[-–:]\s*(\d+)\s+" + re.escape(second),
            match["finalScore"],
        )
        if score and club != opponent:
            a, b = map(int, score.groups())
            summary = match.get("dataHubSummary") or {}
            return {
                "home": home,
                "gf": a if home else b,
                "ga": b if home else a,
                "opponent": opponent,
                "date": match["matchDate"],
                "xg": pair(summary.get("xG"), home),
                "shots": pair(summary.get("Shots"), home),
                "target": pair(summary.get("ShotsOnTarget"), home),
            }


def timed_goals(game, match, club):
    """Return only minutes and sides that reconcile with the final score."""
    events = []
    for event in match.get("timeline") or []:
        if event.get("eventType") != "Goal":
            continue
        minute = event.get("minute")
        text = str(event.get("summary"))
        if not isinstance(minute, int) or not 1 <= minute <= 90:
            return None
        if text.startswith(f"[{club}]"):
            side = 0
        elif text.startswith(f"[{match['opponentName']}]"):
            side = 1
        else:
            return None
        events.append([minute, side])
    ours = sum(side == 0 for _, side in events)
    if (ours, len(events) - ours) == (game["gf"], game["ga"]):
        return events


def goal_times(games):
    goals = [[0, 0] for _ in range(6)]
    covered = 0
    for game in games:
        if game["goals"] is None:
            continue
        covered += 1
        for minute, side in game["goals"]:
            goals[(minute - 1) // 15][side] += 1
    if not covered:
        return ""
    totals = [
        f"{label}′ {a}∶{b}"
        for label, (a, b) in zip(
            ("1–15", "16–30", "31–45", "46–60", "61–75", "76–90"), goals
        )
    ]
    return (
        f"按游戏分钟记进失球（与赛果相符 {covered}/{len(games)} 场，按回读分钟分组）"
        + "，".join(totals)
    )


def summary(label, games):
    n = len(games)
    if not n:
        return f"{label}无已核实场次"
    wins = sum(g["gf"] > g["ga"] for g in games)
    draws = sum(g["gf"] == g["ga"] for g in games)
    parts = [
        f"{label}{n}场 {wins}胜{draws}平{n - wins - draws}负",
        f"场均{(3 * wins + draws) / n:.2f}分",
        f"进失球 {sum(g['gf'] for g in games)}∶{sum(g['ga'] for g in games)}",
    ]
    for k, name in (("shots", "射门"), ("target", "射正"), ("xg", "xG")):
        rows = [g[k] for g in games if g[k] is not None]
        if not rows:
            parts.append(name + "未知")
            continue
        a, b = (sum(col) for col in zip(*rows))
        text = (
            f"xG {a:.2f}∶{b:.2f}，场均净值 {(a - b) / len(rows):+.2f}"
            if k == "xg"
            else f"{name} {a:g}∶{b:g}"
        )
        parts.append(text if len(rows) == n else f"{text}（{len(rows)}场）")
    joint = [g for g in games if g["xg"] and g["shots"]]
    if joint and all(sum(g["shots"][i] for g in joint) for i in range(2)):
        ratios = [
            sum(g["xg"][i] for g in joint) / sum(g["shots"][i] for g in joint)
            for i in range(2)
        ]
        parts.append(f"每射 {ratios[0]:.3f}∶{ratios[1]:.3f}（{len(joint)}场）")
    return "，".join(parts)


def intervals(readings, match, club):
    """Report observed cumulative deltas only. No interpolation or causal labels."""
    initial = None
    segments = []
    for live in readings:
        if live.get("matchId") != match["matchId"]:
            continue
        home = live.get("homeTeam") == club
        teams = (club, match["opponentName"])
        if (live.get("homeTeam"), live.get("awayTeam")) != (
            teams if home else teams[::-1]
        ):
            continue
        minute = live.get("minute")
        stats = live.get("stats") or {}
        shots, xg = pair(stats.get("Shots"), home), pair(stats.get("xG"), home)
        if not isinstance(minute, int) or not shots or not xg:
            continue
        metrics = (*shots, *xg)
        if (
            not initial
            or minute < initial[0]
            or any(a < b for a, b in zip(metrics, initial[1]))
        ):
            initial = minute, metrics
            continue
        if minute - initial[0] >= 15:
            a, b, x, y = (u - v for u, v in zip(metrics, initial[1]))
            segments.append(
                {
                    "start": initial[0],
                    "end": minute,
                    "shots": [a, b],
                    "xg": [round(x, 2), round(y, 2)],
                }
            )
            initial = minute, metrics
    return segments


def rows_by_id(data, fields, key, prefix):
    if data.get(fields) != prefix:
        return {}
    rows = [
        p
        for p in data.get(key) or []
        if isinstance(p, list) and len(p) >= len(prefix.split(","))
    ]
    ix = prefix.split(",").index("id")
    ids = Counter(p[ix] for p in rows if isinstance(p[ix], int))
    return {p[ix]: p for p in rows if isinstance(p[ix], int) and ids[p[ix]] == 1}


# Adjacent central slots share a position family. AMCR is not AMR.
CENTRAL = {
    root + side: root for root in ("DC", "DM", "MC", "AMC", "ST") for side in ("L", "R")
}


def positions(xi, team, profiles):
    def ability(pid, position):
        player = team[pid]
        when, detail = profiles.get(pid, (None, {}))
        if not when or detail.get("name") != player[1]:
            return
        score = str((detail.get("positionalAbilities") or {}).get(position, ""))
        if score.isdigit() and 1 <= int(score) <= 20:
            return int(score)

    rows = {}
    for pid, slot in xi.items():
        if pid not in team or team[pid][1] != slot[3]:
            continue
        pos = CENTRAL.get(slot[1], slot[1])
        level = ability(pid, pos)
        row = rows[pid] = {
            "slot": slot[0],
            "position": slot[1],
            "family": pos,
            "ip": slot[4],
            "oop": slot[5],
            "level": level,
            "asOf": profiles[pid][0] if level else None,
            "review": level is not None and level < 15,
            "options": [],
        }
        if not row["review"]:
            continue
        others = []
        for other, player in team.items():
            status = str(player[14])
            if (
                other == pid
                or (other in xi and xi[other][3] != player[1])
                or "first_team" not in status
                or any(
                    k in status for k in ("injured", "loan", "suspended", "ineligible")
                )
            ):
                continue
            fit = ability(other, pos)
            if fit and fit >= 15:
                others.append((other in xi, -fit, other))
        for occupied in (False, True):
            pool = [p for busy, _, p in sorted(others) if busy == occupied]
            for p in pool[: 1 if occupied else 2]:
                row["options"].append(
                    {
                        "id": p,
                        "name": team[p][1],
                        "level": ability(p, pos),
                        "from": xi[p][1] if occupied else None,
                        "asOf": profiles[p][0],
                    }
                )
    return rows


def position_checks(rows, team, profiles):
    flags = []
    for pid, row in rows.items():
        if not row["review"]:
            continue
        choices = []
        for option in row["options"]:
            source = (
                f"从{option['from']}调位，需补原位"
                if option["from"]
                else "未选入十一人"
            )
            choices.append(f"{option['name']} {option['level']}（{source}）")
        level = row["level"]
        flags.append(
            (
                level,
                f"{row['position']} {team[pid][1]} {level}/20，复查 "
                + ("、".join(choices) or "候选不足或资料缺失"),
            )
        )
    if not flags:
        return []
    dates = sorted({d for d, _ in profiles.values()})
    return [
        f"位置初筛（{dates[0]} 至 {dates[-1]} 档案，15/20 仅作提醒）。先重读当日熟练度、比赛资格和医疗限制，候选不可重复占位。",
        *(line for _, line in sorted(flags)[:4]),
    ]


def training_lines(prep, messages, day, profiles=None, snapshot=None):
    profiles = profiles or {}
    if snapshot is None:
        snapshot = {}
    training = prep.get("get_training", {})
    tactics = prep.get("get_tactics", {})
    squad = prep.get("get_squad", {})
    plans = rows_by_id(
        training,
        "individualFields",
        "individualPlans",
        "id,name,role,focus,intensity,intensity code,is automatic,can edit intensity",
    )
    team = rows_by_id(
        squad,
        "fields",
        "players",
        "id,name,age,position,condition,sharpness,fatigue,injuryRisk,personality,bestIP,bestOOP,perceivedPotential,contract,wage,status,slot",
    )
    xi = rows_by_id(
        tactics, "starterFields", "starters", "slot,position,id,name,IP role,OOP role"
    )
    lines = []
    slots = [
        s for s in training.get("weeklySchedule") or [] if s.get("date", "") >= day
    ]
    selection = positions(xi, team, profiles)
    roster = {}
    for pid, player in team.items():
        flags = str(player[14])
        entry = roster[pid] = {
            "id": pid,
            "name": player[1],
            "condition": player[4],
            "sharpness": player[5],
            "fatigue": player[6],
            "risk": player[7],
            "slot": player[15],
            "selection": selection.get(pid),
            "flags": [
                k for k in ("injured", "loan", "suspended", "ineligible") if k in flags
            ],
        }
        plan = plans.get(pid)
        if plan and plan[1] == player[1]:
            ip, _, oop = str(plan[2] or "").partition(" / OOP: ")
            entry["plan"] = {
                "ip": ip,
                "oop": oop,
                "focus": plan[3],
                "intensity": plan[4],
            }
    snapshot.update(
        roster=list(roster.values()),
        truncated=squad.get("total", 0) > len(team),
        formation={"ip": tactics.get("ip"), "oop": tactics.get("oop")},
        delegated=training.get("isDelegatedToStaff"),
        calendar=[
            {
                k: slot.get(k)
                for k in ("date", "slot", "name", "locked", "match", "recovery")
            }
            for slot in slots
        ],
        mailCount=len(messages),
        feedback=[],
    )
    if slots:
        match_days = sorted({s["date"] for s in slots if s.get("match")})
        free = [
            s
            for s in slots
            if s.get("date") > day
            and s.get("locked") is False
            and s.get("match") is False
            and s.get("recovery") is False
        ]
        lines.append(
            f"周历比赛日 {'、'.join(match_days) or '未显示'}。明日起可复核 {len(free)} 节，"
            + "、".join(f"{s['date'][5:]} {s.get('name')}" for s in free[:8])
            + "。保留恢复和比赛准备。"
        )
    if training.get("isDelegatedToStaff"):
        lines.append("训练目前为委派状态，核对玩家授权。")
    if not plans:
        lines.append(
            "当日个人计划缺失，读取 get_training(overview, include_individual=true)。"
        )
    if team and squad.get("total", 0) > len(team):
        lines.append("名单有截断，按分组补查。")
    if xi:
        lines.append(
            f"战术页 {tactics.get('ip')} / {tactics.get('oop')}，效能 {tactics.get('effectiveness') or '未知'}。仅为当前选择。"
        )
    if team:
        out = [p[1] for p in team.values() if "injured" in str(p[14])]
        if out:
            lines.append("伤病标记 " + "、".join(out[:6]) + "。复核医疗限制和替补席。")
        fatigue = sorted(
            (
                p
                for p in team.values()
                if isinstance(p[6], (float, int))
                and p[6] > 0
                and "loan" not in str(p[14])
                and "injured" not in str(p[14])
            ),
            key=lambda p: -p[6],
        )
        if fatigue:
            lines.append(
                "队内疲劳较高者（疲劳值 / 体况）"
                + "、".join(f"{p[1]} {p[6]}/{p[4]}" for p in fatigue[:3])
            )
    lines.extend(position_checks(selection, team, profiles))
    different = []
    for pid, slot in xi.items():
        plan, player = plans.get(pid), team.get(pid)
        if not plan or not player or slot[3] != player[1] or player[1] != plan[1]:
            continue
        if any(tag in str(player[14]) for tag in ("injured", "loan")):
            continue
        ip, _, oop = str(plan[2] or "").partition(" / OOP: ")
        ip_diff = "场上位置" not in ip and ip not in ("", "无", "-", "None", slot[4])
        oop_diff = oop not in ("", "无", "-", "None", slot[5])
        roster[pid]["different"] = ip_diff or oop_diff
        if not ip_diff and not oop_diff:
            continue
        both = ip_diff and oop_diff
        different.append(
            (
                (slot[0] == 0, not both, slot[0]),
                f"{slot[1]} {slot[3]} 上阵 {slot[4]}/{slot[5]}，训练 {ip}/{oop or '未知'}",
            )
        )
    if different:
        lines.append(
            "职责名称差异，仅复核长期培养目标和位置熟练度。优先看 "
            + "；".join(v for _, v in sorted(different)[:6])
        )
    if not messages:
        lines.append("近期未匹配到已读投诉，满意度未知。")
        return lines
    complaints = Counter()
    dates = {}
    for when, item in messages.values():
        reason = item["reason"]
        for name in dict.fromkeys(item["names"] or ["待核对"]):
            complaints[name, reason] += 1
            dates.setdefault((name, reason), []).append(when)
    lines.append(
        f"近八周匹配 {len(messages)} 封反馈，按邮件编号去重。日期为读取时游戏日，未再次提及不代表满意。"
    )
    for name, reason in sorted(
        complaints,
        key=lambda k: (
            k[1] not in PARTS.values(),
            -complaints[k],
            -int(max(dates[k]).replace("-", "")),
        ),
    ):
        pid = None
        current = None
        status = "unmatched"
        ids = [pid for pid, p in plans.items() if p[1] == name]
        if len(ids) == 1 and [i for i, p in team.items() if p[1] == name] == ids:
            pid = ids[0]
            plan = plans[pid]
            ip, _, oop = str(plan[2] or "").partition(" / OOP: ")
            current = {"oop": oop, "role": ip, "focus": plan[3]}.get(reason)
            status = "unknown"
            if current in ("无", "None", "—"):
                status = "empty"
                evidence = "该项已空，勿重清，等新反馈"
            elif current and current != "-":
                status = "check"
                evidence = f"目前 {current}，先核是否仍为原项目"
            else:
                evidence = "逐项核实，勿批量改强度"
        else:
            evidence = "身份或计划待核实"
        reads = sorted(dates[name, reason], reverse=True)
        snapshot["feedback"].append(
            {
                "name": name,
                "id": pid,
                "reason": reason,
                "dates": reads,
                "status": status,
                "current": current,
            }
        )
        if len(snapshot["feedback"]) <= 6:
            lines.append(
                f"{name} · {reason} ×{len(reads)}（末次 {reads[0]}）{evidence}"
            )
    return lines


def build(db, state, snapshot=None):
    if snapshot is None:
        snapshot = {}
    snapshot.clear()
    branch, club, day = (state.get(k) for k in ("save_branch_key", "club", "game_date"))
    if not branch or not club or not day:
        return ""
    today = dt.date.fromisoformat(day)
    cutoff = (today - dt.timedelta(days=55)).isoformat()
    lines = [
        HEADER,
        f"# {club} · {day} · {branch}",
        "只读快照。先用游戏核对分支、日期与名单。统计均按我方∶对方，训练与赛况不能直接证明因果。",
    ]
    latest = {}
    prep = {}
    messages = {}
    profiles = {}
    token = None
    # Results already use the archive's official attempt projection. Reject stale
    # snapshots / mailbox reads from before the last rewind independently.
    rows = db.execute(
        """SELECT day,kind,body FROM packets WHERE branch=? AND club=?
        AND kind IN ('standing','confidence','preparation','training_feedback','player')
        AND day BETWEEN ? AND ? AND (kind!='preparation' OR day=?) AND at>COALESCE((SELECT MAX(at) FROM packets
        WHERE branch=? AND club=? AND kind='rewind'),'') ORDER BY at DESC,id DESC""",
        (branch, club, cutoff, day, day, branch, club),
    )
    for when, kind, raw in rows:
        if kind == "preparation":
            if when == day:
                body = json.loads(raw)
                token = token or body["token"]
                if token == body["token"]:
                    prep.setdefault(body["tool"], body)
        elif kind == "player":
            detail = json.loads(raw)
            if isinstance(detail.get("id"), int) and detail.get("positionalAbilities"):
                profiles.setdefault(detail["id"], (when, detail))
        elif kind == "training_feedback":
            item = json.loads(raw)
            messages[item["id"]] = (when, item)
        elif kind not in latest:
            latest[kind] = when, json.loads(raw)
    # A dated depth review may contain fresher, explicitly verified ability values.
    review = recruitment.current(db) or {}
    if (
        review.get("club") == club
        and review.get("branch") == branch
        and cutoff <= str(review.get("day")) <= day
        and not review.get("historical")
        and not db.execute(
            "SELECT 1 FROM packets WHERE branch=? AND club=? AND kind='rewind' AND day>=? LIMIT 1",
            (branch, club, review["day"]),
        ).fetchone()
    ):
        for pid, detail in review["people"].items():
            if (
                pid.isdecimal()
                and isinstance(detail.get("positionalAbilities"), dict)
                and review["day"] >= profiles.get(int(pid), ("",))[0]
            ):
                profiles[int(pid)] = (review["day"], detail)
    date, standing = latest.get("standing", ("", {}))
    league = (standing.get("standing") or "").split(" · ")[0].strip()
    table = standing.get("leagueTable") or []
    team = next((p for p in table if p.get("team") == club), None)
    if team:
        lines.append(
            f"## {date} {league}第{team.get('position')}，{team.get('played')}场{team.get('points')}分"
        )
        close = [
            f"{p.get('position')}.{p.get('team')} {p.get('played')}场{p.get('points')}分"
            for p in table
            if isinstance(p.get("position"), int)
            and isinstance(team.get("position"), int)
            and abs(p["position"] - team["position"]) == 1
        ]
        if close:
            lines.append("相邻 " + "、".join(close) + "。升降级与同分规则另核。")
    games = []
    snapshot.update(
        branch=branch,
        club=club,
        day=day,
        season=season(day),
        league=league,
        played=team.get("played") if team else None,
        games=games,
    )
    start = season(day)[:4] + "-07-01"
    for attempt, raw in db.execute(
        """SELECT attempt,body FROM matches WHERE club=? AND branch=?
               AND official=1 AND day BETWEEN ? AND ? ORDER BY day,at""",
        (club, branch, start, day),
    ):
        m = json.loads(raw)["match"]
        if (m.get("dataHubSummary") or {}).get("Competition") != league or not league:
            continue
        g = fixture(m, club)
        if g:
            g.update(attempt=attempt, goals=timed_goals(g, m, club))
            games.append(g)
            last = attempt, m
    if games:
        lines.append(f"## {season(day)} 同分支已保存联赛，含不同对手、人员及打法")
        if team and team.get("played") != len(games):
            lines.append("与榜单场数不一致，以下仅为可核实样本。")
        for label, subset in (
            ("共", games),
            ("主场", [g for g in games if g["home"]]),
            ("客场", [g for g in games if not g["home"]]),
            ("最近", games[-5:]),
        ):
            lines.append(summary(label, subset))
        timing = goal_times(games)
        if timing:
            lines.append(timing)
        attempt, m = last
        recent = games[-1]
        live = (
            json.loads(row[0])
            for row in db.execute(
                """SELECT body FROM packets
                WHERE kind='live' AND branch=? AND club=? AND attempt=? ORDER BY at,id""",
                (branch, club, attempt),
            )
        )
        parts = intervals(live, m, club)
        if parts:
            recent["intervals"] = parts
            lines.append(
                f"{recent['date']} 对{recent['opponent']}，分段新增射门 / xG（仅采到的区间）"
            )
            lines.append(
                "；".join(
                    f"{p['start']}–{p['end']}′ {p['shots'][0]:g}∶{p['shots'][1]:g} / {p['xg'][0]:.2f}∶{p['xg'][1]:.2f}"
                    for p in parts[:8]
                )
            )
    else:
        lines.append("无可核对的本季同分支联赛结果。")
    upcoming = [
        f"{f['date']} {f.get('sessionName')}"
        for f in standing.get("upcoming") or []
        if f.get("date", "") >= day
    ]
    if upcoming:
        lines.append("赛程 " + "、".join(upcoming[:3]))
    lines.append("## 训练与轮换（当日采样，操作前重读）")
    lines.extend(training_lines(prep, messages, day, profiles, snapshot))
    board_day, board = latest.get("confidence", ("", {}))
    if board.get("BoardCultureProgressString"):
        lines.append(
            f"董事会文化目标（{board_day}）{board['BoardCultureProgressString']}"
        )
    return "\n\n".join(lines) + "\n"


def publish(workspace, state, text, *, snapshot=None):
    """Replace only the generated file and only if STATE has not changed."""
    if snapshot is not None:
        marker = '{"generatedBy":"fm27-career-archive",'
        payload = json.dumps(
            {"generatedBy": "fm27-career-archive", "snapshot": snapshot},
            ensure_ascii=False,
            allow_nan=False,
            separators=(",", ":"),
        )
        publish_file(workspace, state, "COACHING.json", marker, payload)
    publish_file(
        workspace,
        state,
        "COACHING.md",
        HEADER,
        text or HEADER + "\n当前无有效生涯快照。\n",
    )


def publish_file(workspace, state, name, marker, text):
    path = workspace / name
    if path.is_symlink():
        return
    if path.exists():
        old = path.read_text()
        if old == text or not old.startswith(marker):
            return
    with tempfile.NamedTemporaryFile(
        dir=workspace, prefix=".brief-", delete=False
    ) as f:
        stage = Path(f.name)
        try:
            f.write(text.encode())
            f.flush()
            if json.loads((workspace / "STATE.json").read_text()) == state:
                os.replace(stage, path)
        finally:
            stage.unlink(missing_ok=True)
