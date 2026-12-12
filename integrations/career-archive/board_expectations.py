"""Board expectations evidenced by FM27's hiring letter or vision readback."""
import datetime as dt
import json
import re

from archive import encode, ingest, key


def offer(data):
    subject = data.get("subject") or ""
    match = re.fullmatch(r"(.+?)联系.+", subject)
    body = data.get("body") or ""
    if not match or not data.get("messageId") or "合同" not in body:
        return None
    sections = []
    for heading, following in (("可行动目标", "信息目标|5年计划|承诺"), ("信息目标", "5年计划|承诺"),
                               ("5年计划", "承诺|已同意的董事会要求|我的个人资料")):
        part = re.search(heading + r"\s+(.+?)(?=\s+(?:" + following + r")|$)", body)
        if not part:
            continue
        text = part[1].replace("跳转到顶部", "").strip()
        if heading == "5年计划":
            text = re.sub(r"^当前赛季(?:\s+\d{4}/\d{2})*\s+", "", text)
        if text:
            sections.append([heading, text])
    if sections:
        return {"club": match[1].strip(), "sections": sections, "messageId": str(data["messageId"]),
                "source": "游戏内聘任函 · " + subject}


def record(db, branch, club, day, at, evidence):
    ingest(db, {"id": key("board-expectations", branch, day, evidence), "branch": branch, "club": club,
                "kind": "expectations", "day": day, "at": at, "body": evidence})


def record_receipt(db, name, data, flow, ctx, branch, day, at, accepted_club, replay_branch):
    if not branch or not day or not isinstance(data, dict):
        return
    family = branch.rsplit("-", 1)[0]
    def pending_key(team):
        return "board-offer:" + key(family, team)

    if name in ("get_inbox", "get_inbox_message"):
        item = offer(data)
        if item:
            candidate = dict(item, day=day, branch=branch, at=at)
            ctx.setdefault("boardOffers", {})[item["club"]] = candidate
            if accepted_club and (not replay_branch or replay_branch == branch):
                db.execute("INSERT INTO meta VALUES(?,?) ON CONFLICT(name) DO UPDATE SET value=excluded.value", (pending_key(item["club"]), encode(candidate)))
    if not accepted_club or (replay_branch and replay_branch != branch):
        return
    offers = ctx.get("boardOffers") or {}
    if flow.get("clubName") == accepted_club and not flow.get("isUnemployed"):
        stored = db.execute("SELECT value FROM meta WHERE name=?", (pending_key(accepted_club),)).fetchone()
        candidates = [v for v in (offers.get(accepted_club), json.loads(stored[0]) if stored else None) if v and v["at"] <= at]
    else:
        candidates = []
    if candidates:
        item = max(candidates, key=lambda v: v["at"])
        # The offer can be read while unemployed. Only attach it after the game identifies the new employer.
        within = (dt.date.fromisoformat(day) - dt.date.fromisoformat(item["day"])).days
        if 0 <= within <= 30 and branch.rsplit("-", 1)[0] == item["branch"].rsplit("-", 1)[0]:
            record(db, branch, accepted_club, day, item["at"], {k: item[k] for k in ("source","messageId","sections")})
        offers.pop(accepted_club, None)
        if stored and json.loads(stored[0])["at"] <= at:
            db.execute("DELETE FROM meta WHERE name=?", (pending_key(accepted_club),))
    if name in ("get_board_and_vision", "get_club_management"):
        items = data.get("visionObjectives")
        if isinstance(items, list) and any(isinstance(x, str) and x.strip() for x in items):
            sections = [["俱乐部愿景", x.strip()] for x in items if isinstance(x, str) and x.strip()]
            evidence = {"source": "游戏内董事会愿景", "sections": sections}
            # Multiple reads on the same game day are distinct when the objectives change.
            identity = key("board-expectations", branch, day, evidence)
            if not db.execute("SELECT 1 FROM packets WHERE id=?", (identity,)).fetchone():
                record(db, branch, accepted_club, day, at, evidence)


# Only club-specific FM text belongs here. Keep issued objectives distinct from
# job assessments and never infer a mandatory transfer count from sentiment.
ASSESSMENTS = (
    (
        "文化",
        "BoardCultureProgressString",
        "核引援与青训要求，用签约回执和后续评价复核",
    ),
    ("愿景", "BoardVisionString", "复查当前赛季各项目标与截止期"),
    ("比赛", "BoardMatchString", "核积分、剩余赛程、杯赛轮次，调整轮换风险"),
    ("战术", "BoardTacticsString", "在玩家允许的阵型和打法内核对比赛表现"),
    ("阵容", "BoardSquadConfidenceString", "核队内支持、承诺和球员不满"),
    ("转会", "BoardTransferConfidenceOverallSummaryText", "核引援效果、工资与预算"),
    ("总体", "BoardConfidenceOverallString", "核各分项及工作稳定性"),
)


def priorities(db, snapshot):
    branch, club, day = (snapshot[k] for k in ("branch", "club", "day"))
    last = (
        db.execute(
            "SELECT MAX(at) FROM packets WHERE branch=? AND club=? AND kind='rewind'",
            (branch, club),
        ).fetchone()[0]
        or ""
    )
    sources, assessments, observations = {}, [], {}
    rows = db.execute(
        """SELECT day,kind,body FROM packets WHERE branch=? AND club=? AND at>? AND day<=?
        AND (kind IN ('expectations','confidence','standing') OR
             (kind='academy' AND body LIKE ?)) ORDER BY day DESC,at DESC,id DESC""",
        (branch, club, last, day, "%visionObjectives%"),
    )
    for d, kind, raw in rows:
        if kind in ("confidence", "standing"):
            if kind not in observations:
                observations[kind] = (d, json.loads(raw))
            continue
        item = json.loads(raw)
        source = "聘任函" if item.get("messageId") else "愿景"
        if source in sources:
            continue
        if kind == "academy":
            sections = [
                ["俱乐部愿景", s]
                for s in item.get("visionObjectives") or []
                if isinstance(s, str) and s.strip()
            ]
        else:
            sections = item.get("sections") or []
        if sections:
            sources[source] = {"day": d, "source": source, "sections": sections}
    observed, confidence = observations.get("confidence", (None, {}))
    for label, key_name, tip in ASSESSMENTS:
        text = confidence.get(key_name)
        if not isinstance(text, str) or not text.strip():
            continue
        concern = bool(
            re.search(
                r"不满|不太满意|不够满意|失望|担忧|担心|太少|太多|糟糕|遗憾|未能|未达|落后|忧虑|不安|愤怒",
                text,
            )
        )
        if concern and re.search(
            r"签下.{0,10}年轻|签下.{0,8}青年|引进.{0,8}年轻", text
        ):
            tip = "筛选有一队机会的年轻引援，核预算、报名和出场路径。提拔、试训和报价不能抵签约"
        assessments.append(
            {"area": label, "text": text, "concern": concern, "check": tip}
        )
    table_day, table = observations.get("standing", (None, {}))
    checks = [r["check"] for r in assessments if r["concern"]]
    if "愿景" not in sources or sources["愿景"]["day"] != day:
        checks.append("实时核董事会愿景和最新邮件，核实聘任时的要求是否仍适用")
    if observed != day:
        checks.append("补读董事会信心，未采到的反馈保留未知")
    return {
        "objectives": list(sources.values()),
        "feedback": assessments,
        "day": observed,
        "standing": table.get("standing"),
        "standingDay": table_day,
        "checks": checks,
    }


def briefing(plan):
    lines = [
        "## 董事会与玩家目标共同检查",
        "先核 GOALS 与最新游戏要求。预算、合同、联赛和杯赛逐项核对。每轮交接留下一项差距和复查点。",
    ]
    for item in plan["objectives"]:
        for title, text in item["sections"]:
            lines.append(f"{item['day']} {item['source']} · {title} · {text[:260]}")
    if plan["standing"]:
        lines.append(f"{plan['standingDay']} 排名 · {plan['standing']}")
    lines.extend(
        f"{plan['day']} {r['area']} · {r['text'][:200]}"
        for r in plan["feedback"]
        if r["concern"]
    )
    lines.extend(plan["checks"])
    return "\n" + "\n".join(lines) + "\n"
