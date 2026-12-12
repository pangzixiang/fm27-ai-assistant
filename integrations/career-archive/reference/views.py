import json
import re
from collections import Counter, defaultdict
from html import escape
from urllib.parse import urlencode

import goals
import recruitment
from reference.tactics_board import board_html
from archive import score, season


def h(x):
    return escape(str(x if x is not None else ""), quote=True)


def link(text, **kwargs):
    return '<a href="?' + h(urlencode(kwargs)) + '">' + h(text) + "</a>"


def heading(text):
    return "<h2>" + h(text) + "</h2>"


def note(text):
    return '<p class="note">' + h(text) + "</p>"


def table(headers, rows):
    return (
        '<div class="scroll"><table><thead><tr>'
        + "".join("<th>" + h(x) + "</th>" for x in headers)
        + "</tr></thead><tbody>"
        + "".join(
            "<tr>" + "".join("<td>" + v + "</td>" for v in row) + "</tr>"
            for row in rows
        )
        + "</tbody></table></div>"
    )


def detail(label, content):
    return "<details><summary>" + h(label) + "</summary>" + content + "</details>"


def record_rows(db, kinds, club="", start="", end="", attempt=None):
    kinds = kinds.split()
    q = (
        "SELECT p.* FROM packets p JOIN branches b ON p.branch=b.branch AND p.club=b.club WHERE p.kind IN ("
        + ",".join("?" for _ in kinds)
        + ")"
    )
    args = list(kinds)
    for field, op, val in (
        ("club", "=", club),
        ("day", ">=", start),
        ("day", "<=", end),
        ("attempt", "=", attempt),
    ):
        if val or (field == "attempt" and val is not None):
            q += f" AND p.{field}{op}?"
            args.append(val)
    for row in db.execute(q + " ORDER BY p.at,p.id", args):
        yield dict(row, body=json.loads(row["body"]))


def match_rows(db, club="", s=""):
    rows = []
    for r in db.execute(
        "SELECT * FROM matches WHERE official=1 ORDER BY day DESC,at DESC"
    ):
        if (not club or r["club"] == club) and (not s or season(r["day"]) == s):
            rows.append(dict(r, body=json.loads(r["body"])))
    return rows


def fixtures(rows):
    if not rows:
        return note("该赛季尚无采集启用后的正式赛果。")
    return table(
        ["比赛日", "正式赛果", "赛事"],
        [
            (
                h(r["day"]),
                link(r["body"]["match"]["finalScore"], view="match", id=r["attempt"]),
                h(
                    r["body"]["match"]
                    .get("dataHubSummary", {})
                    .get("Competition", "未记录")
                ),
            )
            for r in rows
        ],
    )


def home(db, p):
    items = list(db.execute("SELECT * FROM history ORDER BY season DESC,rowid DESC"))
    rows = match_rows(db)
    for r in rows:
        s = season(r["day"])
        if all((x["season"], x["club"]) != (s, r["club"]) for x in items):
            items.insert(0, {"season": s, "club": r["club"], "summary": ""})
    current = db.execute("SELECT value FROM meta WHERE name='current_club'").fetchone()
    current = json.loads(current[0]) if current else ""
    order = {
        r["name"]: json.loads(r["value"])
        for r in db.execute("SELECT name,value FROM meta WHERE name LIKE 'order:%'")
    }
    items.sort(
        key=lambda x: (
            x["season"],
            x["club"] == current,
            order.get("order:" + x["season"] + ":" + x["club"], 0),
        ),
        reverse=True,
    )
    current_board = db.execute("SELECT value FROM meta WHERE name='coaching_board'").fetchone()
    board = json.loads(current_board[0]) if current_board else {}
    html = ""
    if board.get("club") and board.get("day"):
        html = heading("当前执教") + note(f"{board['club']}　·　游戏日期 {board['day']}")
        upcoming = board.get("next") or {}
        if upcoming.get("opponent"):
            html += note("下一场　" + "　".join(str(upcoming[k]) for k in ("date", "competition", "opponent") if upcoming.get(k)))
    if rows:
        latest = rows[0]
        html += (
            '<div class="score"><p>'
            + h(latest["day"])
            + "　最近正式赛果</p><strong>"
            + link(
                latest["body"]["match"]["finalScore"],
                view="match",
                id=latest["attempt"],
            )
            + "</strong></div>"
        )
    html += heading("执教履历")
    for x in items:
        html += (
            '<article class="tenure"><div class="year">'
            + h(x["season"])
            + "</div><div><h3>"
            + link(x["club"], view="season", club=x["club"], season=x["season"])
            + "</h3><p>"
            + h(x["summary"])
            + "</p></div></article>"
        )
    html += heading("最近归档的比赛") + fixtures(rows[:8])
    pending = list(
        db.execute("""SELECT * FROM matches m WHERE NOT EXISTS
        (SELECT 1 FROM matches f WHERE f.fixture=m.fixture AND f.official=1) ORDER BY day DESC LIMIT 8""")
    )
    if pending:
        html += heading("待核对正式存档") + fixtures(
            [dict(r, body=json.loads(r["body"])) for r in pending]
        )
    return html


CONFIDENCE_AREAS = (
    ("BoardMatchString", "比赛表现"),
    ("BoardSquadConfidenceString", "阵容管理"),
    ("BoardTacticsString", "战术"),
    ("BoardTransferConfidenceOverallSummaryText", "转会"),
    ("BoardVisionString", "俱乐部愿景"),
    ("BoardCultureProgressString", "俱乐部文化"),
)


# FM27's CompManagerJobStatusCollection (translation IDs 19110–19117) and
# GradesDataCollection (1904–1916), checked against Steam build 27154886.
JOB_STATUS = dict(
    enumerate(
        (
            "考察中",
            "岌岌可危",
            "非常不稳",
            "不稳",
            "稳定",
            "稳固",
            "非常稳固",
            "不可动摇",
        )
    )
)
BOARD_GRADES = dict(
    enumerate(("—", "F", "E", "D", "C-", "C", "C+", "B-", "B", "B+", "A-", "A", "A+"))
)


def display_code(raw, mapping):
    text = str(raw).strip() if raw is not None else ""
    if re.fullmatch(r"-?[0-9]+", text):
        return mapping.get(int(text), "未识别（游戏值 " + text + "）")
    return text or "未读到"


def confidence_summary(b):
    grade = display_code(b.get("BoardConfidenceOverallGrade"), BOARD_GRADES)
    rating = b.get("BoardConfidenceOverallString") or "未读到"
    if re.fullmatch(r"[A-F][+-]?", grade):
        rating = f"{grade}　{rating}"
    return (
        rating,
        display_code(b.get("JobSecurityStatus"), JOB_STATUS),
        b.get("SupporterConfidenceOverallString") or "未读到",
    )


def confidence_history(db, club, target):
    history = []
    for row in record_rows(db, "confidence rewind", club):
        if row["kind"] == "rewind":
            history = [
                r
                for r in history
                if r["branch"] != row["branch"] or r["day"] < row["day"]
            ]
        elif not target or season(row["day"]) == target:
            history.append(row)
    return history


def confidence_page(db, p):
    current = db.execute("SELECT value FROM meta WHERE name='current_club'").fetchone()
    club = p.get("club") or (json.loads(current[0]) if current else "")
    target = p.get("season")
    title = heading("董事会与帅位")
    history = confidence_history(db, club, target)
    branch = history[-1]["branch"] if history else None
    period = target or (season(history[-1]["day"]) if history else "")
    expectations = []
    for row in record_rows(db, "expectations rewind", club):
        if row["kind"] == "rewind":
            expectations = [r for r in expectations if r["branch"] != row["branch"] or r["day"] < row["day"]]
        elif (not branch or branch == row["branch"]) and (not period or season(row["day"]) == period):
            expectations.append(row)
    evidence = expectations[-1] if expectations else None
    objectives = heading("董事会目标与期望")
    if evidence:
        objectives += note(f"{evidence['club']}　·　{evidence['day']}　·　{evidence['body']['source']}")
        objectives += table(["类别", "董事会原文"], [(h(k), h(v)) for k, v in evidence["body"]["sections"]])
    else:
        objectives += note("该任期尚无已归档的董事会目标。")
    if not history:
        return title + objectives + note(
            (club + "　" if club else "") + "尚无已归档的董事会与帅位评价。"
        )
    latest = history[-1]
    body = latest["body"]

    board, job, fans = confidence_summary(body)
    out = title + note(
        f"{latest['club']}　·　{season(latest['day'])}　·　游戏日期 {latest['day']}"
    )
    out += table(
        ["项目", "游戏评价"],
        [
            (h(k), h(v))
            for k, v in (
                ("董事会满意度", board),
                ("帅位稳定性", job),
                ("球迷满意度", fans),
            )
        ],
    )
    out += objectives
    areas = [(h(label), h(body[k])) for k, label in CONFIDENCE_AREAS if body.get(k)]
    if areas:
        out += heading("董事会分项评价") + table(["项目", "评价"], areas)
    changes = []
    for r in history:
        if r["branch"] == latest["branch"] and season(r["day"]) == season(
            latest["day"]
        ):
            top = confidence_summary(r["body"])
            if not changes or changes[-1][1] != top:
                changes.append((r["day"], top))
    if len(changes) > 1:
        out += heading("本赛季评价变化") + table(
            ["游戏日期", "董事会", "帅位", "球迷"],
            [[h(day), *(h(v) for v in values)] for day, values in reversed(changes)],
        )
    return out


def standings_page(db, p):
    club = p.get("club")
    if not club:
        current = db.execute(
            "SELECT value FROM meta WHERE name='current_club'"
        ).fetchone()
        club = json.loads(current[0]) if current else ""
    target = p.get("season")
    records = list(record_rows(db, "standing rewind", club))
    if not target and records:
        target = season(records[-1]["day"])
    latest = None
    full = None
    for row in records:
        if row["kind"] == "rewind":
            if (
                latest
                and latest["branch"] == row["branch"]
                and latest["day"] >= row["day"]
            ):
                latest = None
            if full and full["branch"] == row["branch"] and full["day"] >= row["day"]:
                full = None
            continue
        if season(row["day"]) != target or not row["body"].get("standing"):
            continue
        if latest and (
            latest["branch"] != row["branch"] or latest["club"] != row["club"]
        ):
            full = None
        latest = row
        if row["body"].get("leagueTable"):
            full = row
    if not latest:
        return heading("联赛积分榜") + note("这个赛季还没有归档的联赛排名。")
    summary = latest["body"]["standing"]
    competition, sep, position = summary.rpartition(" · ")
    if not sep:
        competition, position = summary, ""
    club = latest["club"]
    out = heading(competition + "积分榜") + note(
        f"{target}　·　游戏日期 {latest['day']}"
    )
    if position:
        out += "<p><strong>" + h(club) + "　第 " + h(position) + " 名</strong></p>"
    feedback = next(
        (
            r
            for r in reversed(confidence_history(db, club, target))
            if r["branch"] == latest["branch"] and r["day"] <= latest["day"]
        ),
        None,
    )
    if feedback:
        body = feedback["body"]
        grade = display_code(body.get("BoardConfidenceOverallGrade"), BOARD_GRADES)
        job = display_code(body.get("JobSecurityStatus"), JOB_STATUS)
        out += (
            "<p>"
            + link(
                f"董事会 {grade}　·　帅位{job}",
                view="confidence",
                club=club,
                season=target,
            )
            + "　"
            + h(feedback["day"])
            + "</p>"
        )
    if full and full["body"]["standing"].split(" · ")[0] == competition:
        if full["day"] != latest["day"]:
            out += note("最近一次全联赛回读　" + full["day"])
        fields = [
            "position",
            "team",
            "played",
            "won",
            "drawn",
            "lost",
            "goalsFor",
            "goalsAgainst",
            "goalDifference",
            "points",
        ]
        rows = []
        for team in sorted(full["body"]["leagueTable"], key=lambda r: r["position"]):
            values = [h(team[k]) if team.get(k) is not None else "—" for k in fields]
            if team["team"] == club:
                values = ["<strong>" + v + "</strong>" for v in values]
            rows.append(values)
        return out + table(
            ["名次", "球队", "场", "胜", "平", "负", "进", "失", "净胜", "积分"], rows
        )
    out += note("当前快照只记录了本队名次，全联赛积分表待游戏回读。")
    scores = []
    for r in match_rows(db, club, target):
        if r["branch"] != latest["branch"] or r["day"] > latest["day"]:
            continue
        match = r["body"]["match"]
        if (match.get("dataHubSummary") or {}).get("Competition") == competition:
            result = score(match, club)
            if result:
                scores.append(result)
    if scores:
        wins = sum(a > b for a, b in scores)
        draws = sum(a == b for a, b in scores)
        out += heading("已归档的本队联赛比赛") + table(
            ["场", "胜", "平", "负", "进", "失", "这些场次所得积分"],
            [
                [
                    h(v)
                    for v in (
                        len(scores),
                        wins,
                        draws,
                        len(scores) - wins - draws,
                        sum(a for a, b in scores),
                        sum(b for a, b in scores),
                        3 * wins + draws,
                    )
                ]
            ],
        )
    return out


def season_page(db, p):
    club = p.get("club", "")
    s = p.get("season", "")
    rows = match_rows(db, club, s)
    summary = db.execute(
        "SELECT summary FROM history WHERE club=? AND season=?", (club, s)
    ).fetchone()
    source = db.execute(
        "SELECT value FROM meta WHERE name=?", ("source:" + s + ":" + club,)
    ).fetchone()
    w = d = l = 0
    for r in rows:
        result = score(r["body"]["match"], club)
        if result:
            a, b = result
            w += int(a > b)
            d += int(a == b)
            l += int(a < b)
    standings = [r for r in record_rows(db, "standing", club) if season(r["day"]) == s]
    changes = []
    for r in standings:
        standing = r["body"].get("standing")
        if standing and (not changes or standing != changes[-1][1]):
            changes.append((r["day"], standing))
    points = []
    for match in reversed(rows):
        m = match["body"]["match"]
        stats = m.get("dataHubSummary") or {}
        competition = stats.get("Competition")
        standing = str(match["body"].get("standing") or "").split("·")[0].strip()
        result = score(m, club)
        if competition and competition == standing and result:
            a, b = result
            points.append((points[-1] if points else 0) + (3 if a > b else int(a == b)))
    graph = (
        (
            '<figure><figcaption>已归档联赛场次累计得分</figcaption><canvas data-points="'
            + h(json.dumps(points))
            + '" aria-label="按场次累计得分 '
            + h("、".join(map(str, points)))
            + '"></canvas></figure>'
        )
        if points
        else ""
    )
    return (
        heading(s + "　" + club)
        + link("查看联赛积分榜", view="standings", club=club, season=s)
        + "　"
        + link("董事会与帅位", view="confidence", club=club, season=s)
        + graph
        + (note(summary[0]) if summary else "")
        + (
            note(
                "最近一次游戏回读　"
                + standings[-1]["day"]
                + "　"
                + str(standings[-1]["body"].get("standing") or "排名未记录")
            )
            if standings
            else ""
        )
        + (detail("摘要依据", note(json.loads(source[0]))) if source else "")
        + (
            note(f"已归档且可判定胜负的正式比赛　{w} 胜　{d} 平　{l} 负")
            if rows
            else ""
        )
        + fixtures(rows)
        + (
            heading("排名变化")
            + table(["游戏日期", "联赛排名"], [(h(k), h(v)) for k, v in changes])
            if changes
            else ""
        )
    )


def timeline(events):
    return (
        '<ol class="events">'
        + "".join(
            "<li><time>"
            + h(str(e.get("minute", "—")) + "′")
            + "</time><span>"
            + h(
                e.get("summary")
                or e.get("description")
                or e.get("message")
                or e.get("kind")
                or e.get("eventType")
            )
            + "</span></li>"
            for e in events
        )
        + "</ol>"
    )


def lineup_html(rows):
    names = []
    for r in rows or []:
        if isinstance(r, list) and len(r) > 1:
            names.append(link(r[1], view="player", id=r[0]))
        elif isinstance(r, dict):
            names.append(h(r.get("name") or r.get("playerName")))
    return '<p class="lineup">' + "　".join(names) + "</p>"


def number(v):
    return re.sub(r"\d+\.\d{3,}", lambda m: f"{float(m[0]):.2f}", str(v))


def tactic_name(body):
    slot = body.get("activeTacticSlot")
    return next(
        (
            x["name"]
            for x in (body.get("tacticSlots") or [])
            if isinstance(x, dict) and x.get("slot") == slot and x.get("name")
        ),
        str(slot) if slot is not None else "未记录",
    )


def compare_stat(value):
    raw = str(value)
    nums = re.fullmatch(r"\s*(\d+(?:\.\d+)?)%?\s*[-–]\s*(\d+(?:\.\d+)?)%?\s*", raw)
    if not nums:
        return h(number(value))
    home, away = map(float, nums.groups())
    caption = h(number(raw))
    if not home + away:
        return caption
    return (
        caption
        + '<meter class="pair" min="0" max="1" value="'
        + str(home / (home + away))
        + '" aria-label="主队占比"></meter>'
    )


def observed_switches(db, matches):
    rows = []
    for match in matches:
        previous = None
        changes = []
        for slot, minute in db.execute(
            """SELECT json_extract(body,'$.activeTacticSlot'), json_extract(body,'$.minute')
               FROM packets WHERE attempt=? AND branch=? AND club=? AND kind='live'
               ORDER BY at,id""", (match["attempt"], match["branch"], match["club"])
        ):
            if slot not in (1, 2, 3) or minute is None:
                continue
            if previous is not None and previous != slot:
                changes.append(f"{minute}′　槽 {previous} → {slot}")
            previous = slot
        label = match["body"]["match"]["finalScore"]
        if changes:
            summary = h("；".join(changes))
        else:
            summary = "未观测到切槽" if previous is not None else "缺少战术槽采样"
        rows.append((h(match["day"]), link(label, view="match", id=match["attempt"]), summary))
    return table(["比赛日", "比赛详情", "首次读到新槽的分钟"], rows) if rows else note("尚无已归档的正式比赛。")


def attempt_page(db, r):
    m = r["body"]["match"]
    stats = m.get("dataHubSummary") or {}
    labels = {
        "Shots": "射门",
        "ShotsOnTarget": "射正",
        "Possession": "控球",
        "xG": "预期进球",
        "PlayerOfTheMatch": "全场最佳",
    }
    out = (
        '<div class="score"><p>'
        + h(r["day"])
        + "　"
        + h(stats.get("Competition", ""))
        + "</p><strong>"
        + h(m["finalScore"])
        + "</strong></div>"
    )
    out += table(
        ["赛后统计", "主队 / 客队"],
        [(h(labels[k]), compare_stat(v)) for k, v in stats.items() if k in labels],
    )
    live = list(record_rows(db, "live", attempt=r["attempt"]))
    if live:
        first = next((v["body"] for v in live if v["body"].get("lineup")), None)
        if first:
            out += heading("首次读回的场上阵容") + lineup_html(first["lineup"])
            if first.get("bench"):
                out += detail("替补席", lineup_html(first["bench"]))
        states = []
        last = None
        for sample in live:
            b = sample["body"]
            shape = (tactic_name(b), b.get("mentality"))
            if shape != last and any(x is not None for x in shape):
                states.append(
                    (h(str(b.get("minute", "—")) + "′"), h(shape[0]), h(shape[1]))
                )
                last = shape
        if states:
            out += heading("战术读回时间线") + table(["观测分钟", "当前战术", "心态"], states)
    out += heading("比赛时间线") + timeline(m.get("timeline") or [])
    seen = set()
    events = []
    for pack in record_rows(db, "events", attempt=r["attempt"]):
        if pack["body"].get("gap"):
            out += note("赛中采集曾中断，以下事件存在缺口。")
        for e in pack["body"].get("events") or []:
            if e.get("matchId") != m["matchId"]:
                continue
            k = (pack["body"].get("epoch"), e.get("seq"), str(e.get("minute")))
            if k not in seen:
                events.append(e)
                seen.add(k)
    if events:
        out += detail(f"赛中事件记录（{len(events)}）", timeline(events))
    # The wall-clock interval binds same-day actions to the correct playthrough.
    kick = next(record_rows(db, "kickoff", attempt=r["attempt"]), None)
    if kick:
        ops = [
            v
            for v in record_rows(
                db, "operation decision", r["club"], r["day"], r["day"]
            )
            if kick["at"] <= v["at"] <= r["at"] and v["branch"] == r["branch"]
        ]
        if ops:
            out += heading("本次比赛的 AI 决策") + operations(ops)
    return out


def match_page(db, p):
    r = db.execute(
        "SELECT * FROM matches WHERE attempt=?", (p.get("id", ""),)
    ).fetchone()
    if not r:
        return note("没有找到这场比赛。")
    html = attempt_page(db, dict(r, body=json.loads(r["body"])))
    for other in db.execute(
        "SELECT * FROM matches WHERE fixture=? AND attempt<>? ORDER BY at DESC",
        (r["fixture"], r["attempt"]),
    ):
        t = dict(other, body=json.loads(other["body"]))
        html += detail(
            ("正式结果" if other["official"] else "此前尝试")
            + "　"
            + t["body"]["match"]["finalScore"],
            attempt_page(db, t),
        )
    known = {
        v[0]
        for v in db.execute(
            "SELECT attempt FROM matches WHERE fixture=?", (r["fixture"],)
        )
    }
    match_id = json.loads(r["body"])["match"]["matchId"]
    for kickoff in record_rows(db, "kickoff", r["club"], r["day"], r["day"]):
        if kickoff["body"].get("fixture") != match_id or kickoff["attempt"] in known:
            continue
        samples = list(record_rows(db, "live", attempt=kickoff["attempt"]))
        if not samples:
            continue
        last = samples[-1]["body"]
        html += detail(
            "未取得终场赛果的尝试",
            note(
                f"最后一次场上回读　{last.get('minute', '—')}′　{last.get('homeScore', '—')}–{last.get('awayScore', '—')}"
            )
            + lineup_html(samples[0]["body"].get("lineup")),
        )
    if not next(record_rows(db, "kickoff", attempt=r["attempt"]), None):
        html += note("本次只有赛后回读，比赛过程与此前尝试的对应关系未核实。")
    reports = list(record_rows(db, "report", r["club"], r["day"], r["day"]))
    if reports:
        html += detail(
            "当日 Hermes 赛报（按游戏日期关联）",
            "<pre>" + h(reports[-1]["body"]["text"]) + "</pre>",
        )
    return html


def review_caption(report):
    scope = "已结束任期 · 历史评估" if report.get("historical") else "最近一次阵容审阅"
    return note(" · ".join([report["club"], report["day"], scope])) + note(report["coverage"])


def depth_page(db):
    report = recruitment.current(db)
    out = '<section id="depth"><h2>按阵型看深度</h2>'
    if not report:
        return out + note("本任期尚无阵容审阅；完成评估后将显示各位置和队内替代者。") + "</section>"
    people = report["people"]
    out += review_caption(report)
    for i, plan in enumerate(report["plans"]):
        assigned = {r["assigned"]: r["position"] for r in plan["roles"] if r.get("assigned")}
        shared_free = Counter(p for role in plan["roles"] for p in role["free"])
        def names(ids):
            return "、".join(people[p]["name"] + ("（共用）" if shared_free[p] > 1 else "") for p in ids) or "无"
        rows = []
        for role in plan["roles"]:
            pid = role.get("assigned")
            shared = [p for p in role["eligible"] if p in assigned and p != pid]
            alternatives = "、".join(people[p]["name"] + "（" + assigned[p] + "）" for p in shared)
            rows.append((
                h(role["position"]) + "<small>" + h(role["ip"]) + " / " + h(role["oop"]) + "</small>",
                link(people[pid]["name"], view="player", id=pid) if pid else "空缺",
                h(names(role["free"])) + ("<small>需调位：" + h(alternatives) + "</small>" if shared else ""),
                h(role["coverage"]),
            ))
        out += ("<details" + (" open" if i == 0 else "") + "><summary>" + h(plan["name"]) +
                " · 可排 " + h(plan["filled"]) + "/11 人</summary>" +
                note("共用替补同场只能顶一席；单人缺阵按整套十一人重新排阵。") +
                note("有球 " + plan["ip"] + " / 无球 " + plan["oop"] + " · " + plan["source"]) +
                table(["席位 · 有球 / 无球职责", "可行人选", "直接替代与共用人选", "单人缺阵复算"], rows) + "</details>")
    return out + '<p><a href="?view=transfers#targets">查看这些缺口的候选对比</a></p></section>'


def targets_page(db):
    report = recruitment.current(db)
    out = '<section id="targets"><h2>候选对比</h2>'
    if not report:
        return out + note("本任期尚无引援评估。") + "</section>"
    out += review_caption(report)
    for need in report["needs"]:
        out += ("<h3>" + h(need["role"]) + "</h3>" + note(" / ".join(need["plans"])) +
                "<p>" + h(need["finding"]) + "</p>")
        options = []
        for o in need["options"]:
            options.append("<article><h4>" + h(o["name"]) + " · " + h(o["route"]) + "</h4><dl>" +
                           "".join("<dt>" + label + "</dt><dd>" + h(o[key]) + "</dd>" for key, label in
                                   [("fit", "职责适配"), ("limits", "限制与待查"), ("fee", "引进费用"),
                                    ("wage", "工资"), ("status", "当前状态"), ("source", "依据")]) + "</dl></article>")
        out += '<div class="candidate-options">' + "".join(options) + "</div><p><strong>取舍　</strong>" + h(need["decision"]) + "</p>"
    if not report["needs"]:
        out += note("本次审阅未列出需跟进的缺口。")
    return out + '<p><a href="?view=squad#depth">核对各阵型的队内深度</a></p></section>'


def squad(db, p):
    clubs = {}
    for row in record_rows(db, "squad"):
        clubs[row["club"]] = row
    html = heading("球员与阵容") + depth_page(db)
    for club, row in reversed(list(clubs.items())):
        b = row["body"]
        html += (
            "<h3>"
            + h(club)
            + "</h3>"
            + note(
                f"{row['day']}　读回 {len(b['players'])} / {b.get('total', len(b['players']))} 名球员"
            )
        )
        players = [dict(zip(b["fields"].split(","), v)) for v in b["players"]]
        html += table(
            ["球员", "位置", "年龄", "合同到期"],
            [
                (
                    link(x["name"], view="player", id=x["id"]),
                    h(x.get("position")),
                    h(x.get("age")),
                    h(x.get("contract")),
                )
                for x in players
            ],
        )
    return html if clubs else html + note("首次阵容快照归档后，这里会出现球员名单。")


def player(db, p):
    pid = p.get("id", "")
    snap = []
    details = []
    for r in record_rows(db, "squad player"):
        b = r["body"]
        if r["kind"] == "player":
            if str(b.get("id")) == pid:
                details.append((r["day"], b))
        else:
            for raw in b["players"]:
                v = dict(zip(b["fields"].split(","), raw))
                if str(v["id"]) == pid:
                    snap.append((r["day"], r["club"], v))
    if not snap and not details:
        return note("这名球员还没有档案。")
    name = (snap[-1][2] if snap else details[-1][1])["name"]
    out = heading(name) + table(
        ["游戏日期", "俱乐部", "位置", "薪资", "阵容槽位"],
        [
            (h(d), h(c), h(v.get("position")), h(v.get("wage")), h(v.get("slot")))
            for d, c, v in snap
        ],
    )
    appearances = []
    for match in match_rows(db):
        samples = list(record_rows(db, "live", attempt=match["attempt"]))
        relevant = [
            v["body"]
            for v in samples
            if any(
                isinstance(x, list) and str(x[0]) == pid
                for x in (v["body"].get("lineup") or [])
            )
        ]
        if relevant:
            minute = relevant[0].get("minute")
            role = "首发" if minute in (0, 1) else "场上回读 " + str(minute) + "′"
            appearances.append(
                (
                    h(match["day"]),
                    link(
                        match["body"]["match"]["finalScore"],
                        view="match",
                        id=match["attempt"],
                    ),
                    h(role),
                )
            )
    if appearances:
        out += heading("有场上记录的正式比赛") + table(
            ["比赛日", "赛果", "使用情况"], appearances
        )
    if details:
        out += heading("成长记录") + table(
            ["日期", "出场分钟", "平均评分", "最佳角色"],
            [
                (
                    h(d),
                    h(v.get("minutesPlayed")),
                    h(v.get("averageRating")),
                    h(v.get("bestRole")),
                )
                for d, v in details
            ],
        )
        first, last = details[0], details[-1]
        out += heading("属性快照") + table(
            ["属性", first[0], last[0] if len(details) > 1 else "变化"],
            [
                (
                    h(k),
                    h(first[1].get("attributes", {}).get(k, "—")),
                    h(v) if len(details) > 1 else "—",
                )
                for k, v in (last[1].get("attributes") or {}).items()
            ],
        )
    related = [
        r
        for r in record_rows(db, "operation")
        if pid
        in [
            str(r["body"].get("arguments", {}).get(k))
            for k in ("player_id", "on_player_id", "off_player_id")
        ]
    ]
    if related:
        out += heading("关联操作") + operations(related)
    return out


STATUS = {
    "Applied": "已生效",
    "Rejected": "被拒绝",
    "Cancelled": "已取消",
    "Canceled": "已取消",
    "Stale": "已失效",
    "Unverified": "待核实",
    "Failed": "失败",
    "Processing": "处理中",
    "PendingInGame": "等待游戏执行",
    "PendingConfirmation": "待确认",
    "UnknownOutcome": "结果未知",
}


def grouped(rows):
    groups = defaultdict(list)
    for r in rows:
        groups[(r["branch"], r["body"].get("operationId") or r["id"])].append(r)
    return sorted(groups.values(), key=lambda g: g[-1]["at"], reverse=True)


def operations(rows):
    out = []
    for group in grouped(rows):
        r = group[0]
        b = r["body"]
        args = b.get("arguments") or {}
        if r["kind"] == "decision":
            out.append(
                detail(
                    r["day"] + "　" + str(b.get("decision", "主动取舍")),
                    note(b.get("reason", "")),
                )
            )
            continue
        end = group[-1]["body"]
        status = end.get("status", "Unverified")
        name = (
            args.get("title")
            or args.get("operation")
            or args.get("action")
            or b.get("tool")
        )
        minute = b.get("minute")
        label = "　".join(
            filter(
                None,
                [
                    r["day"],
                    str(minute) + "′" if minute is not None else "",
                    b.get("situation"),
                    str(name),
                    STATUS.get(status, status),
                ],
            )
        )
        content = note(args.get("rationale") or "未记录当时理由")
        targets = []
        for field, title in (
            ("player_id", "球员"),
            ("on_player_id", "换上"),
            ("off_player_id", "换下"),
        ):
            if args.get(field):
                targets.append(
                    title
                    + " "
                    + link(
                        args.get("player_name") or args[field],
                        view="player",
                        id=args[field],
                    )
                )
        if args.get("fee") is not None:
            targets.append("报价 " + h(args["fee"]))
        if targets:
            content += "<p>" + "　".join(targets) + "</p>"
        for item in group:
            entry = item["body"]
            content += note(
                str(entry.get("status", "")) + "　" + str(entry.get("summary") or "")
            )
            for step in entry.get("steps") or []:
                diff = step.get("diff") or {}
                content += note(
                    " ".join(
                        str(x)
                        for x in (
                            step.get("title") or step.get("kind"),
                            step.get("readbackBefore") or diff.get("before"),
                            step.get("readbackAfter") or diff.get("after"),
                            step.get("message"),
                        )
                        if x is not None
                    )
                )
        out.append(detail(label, content))
    return "".join(out) or note("还没有符合条件的记录。")


def analysis_page(db, view):
    rows = list(record_rows(db, "operation decision"))
    if view == "decisions":
        return heading("AI 决策") + operations(
            [
                r
                for group in grouped(rows)
                if any(
                    v["kind"] == "decision"
                    or v["body"].get("arguments", {}).get("rationale")
                    for v in group
                )
                for r in group
            ]
        )
    if view == "quality":
        groups = grouped([r for r in rows if r["kind"] == "operation"])
        groups = [
            g
            for g in groups
            if any(
                v["body"].get("tool")
                not in ("check_proposal", "confirm_proposal", "cancel_proposal")
                for v in g
            )
        ]
        counts = Counter(g[-1]["body"].get("status", "Unverified") for g in groups)
        verified = counts.get("Applied", 0)
        rate = (
            f"已回读生效 {verified} 项（{verified / len(groups):.0%}）。"
            if groups
            else ""
        )
        return (
            heading("操作质量")
            + note(
                f"已发起 {len(groups)} 项操作。" + rate + "重复查询同一回执合并计数。"
            )
            + table(
                ["最终状态", "次数"],
                [(h(STATUS.get(k, k)), h(v)) for k, v in counts.items()],
            )
            + operations([r for r in rows if r["kind"] == "operation"])
        )
    if view == "transfers":
        transfer = [
            r
            for group in grouped(rows)
            if any(
                re.search(r"transfer|contract|loan", str(v["body"].get("tool", "")))
                for v in group
            )
            for r in group
        ]
        out = heading("转会与建队") + targets_page(db) + heading("转会操作记录") + operations(transfer)
        for r in reversed(list(record_rows(db, "window"))):
            b = r["body"]
            content = note(
                "转会预算　"
                + str(b.get("transferBudgetText") or "未记录")
                + "　　工资预算　"
                + str(b.get("wageBudgetText") or "未记录")
            )
            offers = b.get("offers") or []
            if offers:
                content += table(
                    ["球员", "报价", "状态"],
                    [
                        (
                            link(
                                x.get("playerName") or x["playerId"],
                                view="player",
                                id=x["playerId"],
                            )
                            if x.get("playerId")
                            else h(x.get("playerName") or x.get("player")),
                            h(x.get("feeText") or x.get("fee") or x.get("summary")),
                            h(x.get("status") or x.get("stage")),
                        )
                        for x in offers
                        if isinstance(x, dict)
                    ],
                )
            else:
                content += note("本次回读没有列出报价。")
            out += detail(r["day"] + "　转会窗口快照", content)
        changes = []
        previous = {}
        for row in record_rows(db, "squad"):
            roster = {
                str(v[0]): v[1] for v in row["body"].get("players", []) if len(v) > 1
            }
            before = previous.get(row["club"])
            if before:
                for pid in roster.keys() - before.keys():
                    changes.append(
                        (
                            h(row["day"]),
                            h(row["club"]),
                            link(roster[pid], view="player", id=pid),
                            "新进入阵容名单",
                        )
                    )
                for pid in before.keys() - roster.keys():
                    changes.append(
                        (
                            h(row["day"]),
                            h(row["club"]),
                            link(before[pid], view="player", id=pid),
                            "离开本次名单",
                        )
                    )
            previous[row["club"]] = roster
        if changes:
            out += heading("阵容名单变化") + table(
                ["日期", "球队", "球员", "变化"], reversed(changes)
            )
        return out
    if view == "tactics":
        changes = Counter()
        tactics = defaultdict(Counter)
        matches = match_rows(db)
        for match in matches:
            first = next(record_rows(db, "live", attempt=match["attempt"]), None)
            result = score(match["body"]["match"], match["club"])
            if first and first["body"].get("minute") in (0, 1) and result:
                a, b = result
                tactics[tactic_name(first["body"])][
                    "胜" if a > b else "负" if a < b else "平"
                ] += 1
        opening = (
            table(
                ["开场战术", "胜", "平", "负"],
                [
                    (h(name), h(count["胜"]), h(count["平"]), h(count["负"]))
                    for name, count in tactics.items()
                ],
            )
            if tactics
            else ""
        )
        for g in grouped(rows):
            b = g[0]["body"]
            if (
                b.get("tool")
                in (
                    "propose_match_substitution",
                    "propose_tactic_change",
                    "propose_match_tweak",
                )
                and b.get("minute") is not None
            ):
                changes[
                    (
                        b.get("situation") or "比分未读回",
                        g[-1]["body"].get("status") or "Unverified",
                    )
                ] += 1
        breakdown = (
            table(
                ["决策时比分", "最终状态", "临场调整次数"],
                [
                    (h(s), h(STATUS.get(status, status)), h(n))
                    for (s, status), n in changes.items()
                ],
            )
            if changes
            else ""
        )
        return (
            board_html(db)
            + '<p class="planning-links"><a href="?view=squad#depth">按阵型看人员深度</a> · <a href="?view=transfers#targets">比较引援与队内方案</a></p>'
            + heading("最近比赛的变阵记录")
            + observed_switches(db, matches[:5])
            + '<h2 id="tactic-history">战术与用人</h2>'
            + opening
            + breakdown
            + operations(
                [
                    r
                    for group in grouped(rows)
                    if any(
                        re.search(
                            r"tactic|tweak|substitution|squad",
                            str(v["body"].get("tool", "")),
                        )
                        for v in group
                    )
                    for r in group
                ]
            )
            + heading("逐场阵容与比赛事件")
            + fixtures(matches[:40])
        )


def stories_page(db, p):
    stories = list(record_rows(db, "story"))
    matches = match_rows(db)
    by_day = defaultdict(list)
    for match in matches:
        by_day[match["club"], match["day"]].append(match)
    out = heading("生涯故事与纪录")
    for r in reversed(stories):
        b = r["body"]
        out += detail(
            r["day"] + "　" + str(b.get("title") or "里程碑"),
            note(b.get("summary"))
            + "".join(
                link(m["body"]["match"]["finalScore"], view="match", id=m["attempt"])
                for m in by_day[r["club"], r["day"]]
            ),
        )
    wins = []
    for r in matches:
        sc = score(r["body"]["match"], r["club"])
        if sc and sc[0] > sc[1]:
            wins.append((sc[0] - sc[1], r))
    if wins:
        best = max(x[0] for x in wins)
        out += heading("已归档比赛最大净胜球") + fixtures(
            [r for margin, r in wins if margin == best]
        )
    return (
        out if stories or wins else out + note("新里程碑和正式赛果归档后会出现在这里。")
    )


def goals_page(db, p):
    row = goals.current(db)
    out = heading("生涯目标")
    if not row:
        return out + note("等待 Hermes 生涯工作区同步目标。")
    edit = goals.recent(db)
    pending = edit and edit["status"] == "pending"
    if pending:
        out += note("修改已提交，正在同步到 Hermes。") + link("刷新状态", view="goals")
    elif edit and edit["status"] == "conflict":
        out += note("同步时原文件已更新。请按当前版本合并后保存。")
        out += detail("查看上次提交的草稿", "<pre>" + h(edit["content"]) + "</pre>")
    elif edit and row[0] == edit["content"]:
        out += note("修改已写入 Hermes 生涯目标文件。")
    out += note("Hermes 在下次生涯续接时读取这些目标。")
    marker = goals.revision(row[0])
    return out + (
        '<form method="post" action="goals"><input type="hidden" name="base" value="'
        + h(marker)
        + '"><input type="hidden" name="csrf" value="'
        + h(p.get("_csrf", ""))
        + '">'
        + '<label for="goals-text">目标与执教要求</label><textarea id="goals-text" name="content" rows="24" required'
        + (" readonly" if pending else "")
        + ">"
        + h(edit["content"] if pending else row[0])
        + "</textarea>"
        + '<button type="submit"'
        + (" disabled" if pending else "")
        + ">保存目标</button></form>"
    )


NAV = {
    "home": "生涯",
    "standings": "积分榜",
    "confidence": "董事会与帅位",
    "goals": "目标",
    "squad": "球员",
    "tactics": "战术",
    "transfers": "转会",
    "decisions": "决策",
    "quality": "操作",
    "stories": "故事",
}


def render(db, p):
    view = p.get("view", "home")
    pages = {
        "home": home,
        "season": season_page,
        "standings": standings_page,
        "confidence": confidence_page,
        "goals": goals_page,
        "match": match_page,
        "squad": squad,
        "player": player,
        "stories": stories_page,
    }
    html = (
        pages[view](db, p)
        if view in pages
        else analysis_page(db, view)
        if view in NAV
        else note("页面不存在。")
    )
    active = {"season": "home", "match": "home", "player": "squad"}.get(view, view)
    nav = "".join(
        "<a "
        + ('aria-current="page" ' if k == active else "")
        + 'href="?view='
        + k
        + '">'
        + h(v)
        + "</a>"
        for k, v in NAV.items()
    )
    return (
        '<!doctype html><html lang="zh-CN"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>FM27 执教档案</title><link rel="stylesheet" href="archive.css"><script src="archive.js" defer></script></head><body><header><div class="wrap"><a class="brand" href="./">FM27 <span>执教档案</span></a><nav aria-label="主导航">'
        + nav
        + '</nav></div></header><main class="wrap">'
        + html
        + "</main></body></html>"
    )
