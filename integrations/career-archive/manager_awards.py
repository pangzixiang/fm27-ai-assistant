"""Manager profile and honours from scoped FM inbox receipts, never chat text."""

import datetime as dt
import json
import re

from archive import encode, key

BATCH = 15000


def _profile(body, manager):
    # The profile is a separate FM card after the text of a mail. Discard the
    # question, answers, birthday and every other part of the message.
    match = re.search(
        rf"我的个人资料 {manager} [0-9]{{1,3}}岁 \([0-9]{{4}}-[0-9]{{1,2}}-[0-9]{{1,2}}\) "
        r"声望 ([\u3400-\u9fff]{1,12}) 执教资格 ([\u3400-\u9fff]{1,18}证书)(?= |$)",
        body,
    )
    if not match:
        return
    profile = {"reputation": match[1], "licence": match[2]}
    stats = re.match(
        r" 执教数据 执教俱乐部数量 执教国家/地区队数量 执教一支球队最长时间 "
        r"执教一支球队最短时间 ([0-9]{1,3}) ([0-9]{1,3}) ([0-9]{1,6})天 ([0-9]{1,6})天(?= |$)",
        body[match.end() :],
    )
    if stats and int(stats[3]) >= int(stats[4]):
        profile.update(
            zip(("clubs", "nations", "longest", "shortest"), map(int, stats.groups()))
        )
    return profile


def _items(message, name, club):
    title = message.get("subject")
    if (
        not isinstance(title, str)
        or not 0 < len(title) <= 140
        or not title.isprintable()
    ):
        return
    team, manager = re.escape(club), re.escape(name)
    if re.fullmatch(
        rf"(?:{team}的)?{manager}(?:荣获|赢得|赢下|当选)"
        r"(?:(?:1[0-2]|[1-9])月(?:[\w·]{1,24}联赛)?)?(?:月度|年度|赛季)最佳(?:主教练|教练|主帅)",
        title,
    ):
        yield "awards", {"title": title}
    elif re.fullmatch(
        rf"{manager}(?:接手{team}|在[\u3400-\u9fff]{{1,12}}籍名帅排行榜中登顶)", title
    ):
        yield "highlights", {"title": title}
    else:
        # A cup win and the chairman's reaction can have different message IDs.
        competition = r"([\w·. -]{1,40})"
        win = re.fullmatch(
            rf"{team}(?:举起{competition}奖杯|(?:蝉联|夺得了){competition}冠军|主教练以{competition}优胜征服董事会)",
            title,
        )
        if win:
            yield (
                "honours",
                {"title": title, "competition": next(filter(bool, win.groups()))},
            )

    raw = message.get("body")
    if not isinstance(raw, str) or message.get("found") is not True:
        return
    body = " ".join(raw[:8000].split())
    if title not in body[:180]:
        return
    if profile := _profile(body, manager):
        yield "profile", profile
    # Preserve only an explicit, completed title with the coach, club and
    # year in the same clause. Month-only retrospective reports are ambiguous.
    if win := re.search(
        rf"(?:(?<=想起)|(?<= )|^){manager}曾率领{team}于([0-9]{{4}})年?赢得([\w·. -]{{1,40}})的冠军(?=，|。)",
        body,
    ):
        yield "honours", {"title": win[0], "year": win[1], "competition": win[2]}
    if arrival := re.search(
        rf"[\u3400-\u9fff]{{2,8}}的主帅{manager}在[0-9]{{4}}年[0-9]{{1,2}}月入主[\w·. -]{{1,36}}(?=，至今已执教)",
        body,
    ):
        yield "highlights", {"title": arrival[0]}
    if style := re.search(
        rf"{team}的新任[\u3400-\u9fff]{{2,8}}的主帅{manager}上任后就把工作重心放在[\u3400-\u9fff]{{2,28}}上。",
        body,
    ):
        yield "highlights", {"title": style[0]}


def _collect(events, out, branch, club, day, name):
    data = out.get("data")
    if not isinstance(data, dict) or out.get("truncated") or data.get("truncated"):
        return
    if any(
        obj.get("error")
        or obj.get("found") is False
        or obj.get("saveBranchKey", branch) != branch
        or obj.get("clubName", club) != club
        or obj.get("currentDate", day) != day
        for obj in (out, data)
    ):
        return
    messages = data.get("messages") or data.get("unreadMessageItems") or [data]
    if not isinstance(messages, list):
        return
    for item in messages:
        if not isinstance(item, dict) or item.get("found") is False:
            continue
        mid = str(item.get("messageId"))
        # A changing UI path is not a stable message identifier.
        if not re.fullmatch(r"[1-9][0-9]{0,21}", mid):
            continue
        if any(
            item.get(field, expected) != expected
            for field, expected in (
                ("clubName", club),
                ("saveBranchKey", branch),
                ("currentDate", day),
            )
        ):
            continue
        for kind, evidence in _items(item, name, club):
            events.setdefault(
                key(branch, mid, kind),
                [kind, dict(day=day, club=club, mid=mid, **evidence)],
            )


def _project(events, saved, name):
    latest = {
        "branch": saved["branch"],
        "club": saved["club"],
        "day": saved["day"],
        "name": name,
        "profile": None,
    }
    rows = {"awards": {}, "honours": {}, "highlights": {}}
    for kind, item in sorted(events.values(), key=lambda row: row[1]["day"]):
        if item["day"] > saved["day"] or item.get("year", "") > item["day"][:4]:
            continue
        if kind == "profile":
            latest["profile"] = item
        else:
            if kind == "honours":
                # One prize can be announced by a headline and by a board
                # reaction. Keep the first source, never count stories as wins.
                identity = (
                    item["club"],
                    item["competition"],
                    item.get("year", item["day"][:4]),
                )
            elif kind == "highlights":
                # FM can update its description while repeating the same
                # appointment month. Show one excerpt per appointment.
                identity = (item["club"], item["title"].rpartition("的主帅")[-1])
            else:
                identity = (item["club"], item["mid"])
            if kind == "highlights" and identity in rows[kind]:
                del rows[kind][identity]
            rows[kind].setdefault(identity, item)
    for kind, items in rows.items():
        latest[kind] = list(reversed(items.values()))
    return latest


def sync(db, src, since, cursor, scoped_mail):
    """Replay one bounded tranche, independent of the main import cursor."""

    def value(k):
        row = db.execute("SELECT value FROM meta WHERE name=?", (k,)).fetchone()
        return json.loads(row[0]) if row else None

    def put(k, v):
        db.execute(
            "INSERT INTO meta VALUES(?,?) ON CONFLICT(name) DO UPDATE SET value=excluded.value WHERE meta.value<>excluded.value",
            (k, encode(v)),
        )

    saved = value("save_snapshot") or {}
    name = (saved.get("manager") or {}).get("name")
    branch = saved.get("branch")
    if (
        not isinstance(name, str)
        or not name.strip()
        or not branch
        or not saved.get("day")
    ):
        put("manager_awards", None)
        return
    # Same filename family, only separately enrolled clubs. Never add a QA
    # copy, a lookalike filename or a previous employer inferred from a title.
    family = re.sub(r"-[0-9a-f]{12}$", "", branch)
    clubs = {
        b: c
        for b, c in db.execute("SELECT branch,club FROM branches ORDER BY branch")
        if b == branch
        or (family != branch and re.fullmatch(re.escape(family) + "-[0-9a-f]{12}", b))
    }
    if not saved.get("club") or clubs.get(branch) != saved["club"]:
        put("manager_awards", None)
        return
    rewinds = [
        (b, day, dt.datetime.fromisoformat(at).timestamp())
        for b, day, at in db.execute(
            "SELECT branch,day,at FROM packets WHERE kind='rewind' ORDER BY at,id"
        )
        if b in clubs
    ]
    token = key(name, clubs, rewinds, since)
    state = value("manager_awards_scan") or {}
    if state.get("token") != token:
        start = src.execute(
            "SELECT COALESCE(MAX(id),0) FROM messages WHERE timestamp<?", (since,)
        ).fetchone()[0]
        state = {"token": token, "cursor": start, "events": {}, "scopes": {}}
    start = state["cursor"]
    end = min(cursor, start + BATCH)
    if end > start:
        scopes = state["scopes"]
        for row, _, out, b, c, d in scoped_mail(
            db, src, since, start, end, scopes, legacy=True
        ):
            if (
                clubs.get(b) != c
                or c == "Unemployed"
                or any(
                    b == rb and d >= rd and row["timestamp"] <= rat
                    for rb, rd, rat in rewinds
                )
            ):
                continue
            _collect(state["events"], out, b, c, d, name)
        owned = [
            (sid, scope)
            for sid, scope in scopes.items()
            if all(isinstance(part, str) and part for part in scope)
            and clubs.get(scope[0]) == scope[1]
        ]
        state.update(cursor=end, scopes=dict(owned[-32:]))
        put("manager_awards_scan", state)
    result = _project(state["events"], saved, name)
    result["complete"] = end >= cursor
    put("manager_awards", result)
    return result
