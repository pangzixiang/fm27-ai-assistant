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
