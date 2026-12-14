"""Extract only typed player transfer evidence from FM27 inbox receipts."""

import datetime as dt
import json
import re

from evidence import NAME

CLUB = r"[\u3400-\u9fffA-Za-zÀ-ž0-9·.&'’() -]{1,60}"
MONEY = r"€[0-9][0-9.,]*[万亿]?"


def agreement(subject, club):
    match = re.fullmatch(rf"({NAME})与({CLUB})签约", subject)
    loan = re.fullmatch(rf"({NAME})以租借的方式加盟({CLUB})", subject)
    if not (match or loan):
        return
    short, destination = (match or loan).groups()
    incoming = destination == club
    direction = (
        ("loanIn" if incoming else "loanOut")
        if loan
        else ("buy" if incoming else "sell")
    )
    return {
        "short": short,
        "direction": direction,
        "other": None if incoming else destination,
    }


def confirmation(out, club):
    if out.get("status") != "Applied" or out.get("submitted") is not True:
        return
    match = re.match(r"^Submitted '同意' on '(.{1,110})':", out.get("message") or "")
    if match and (deal := agreement(match[1], club)):
        return {"type": "confirmed", **deal}


def mail(data, club):
    subject, text = data.get("subject"), data.get("body")
    mid = str(data.get("messageId") or "")
    if (
        data.get("found") is False
        or not isinstance(subject, str)
        or not subject
        or not isinstance(text, str)
        or not re.fullmatch(r"\d{1,22}", mid)
    ):
        return
    body = " ".join(text[:4000].split())
    if subject not in body[:100]:
        return
    body = re.sub(r"^(?:\d\d?:\d\d|现在) ", "", body.split(subject, 1)[1].strip())
    if subject.endswith("的报价已被接受"):
        bid = re.match(
            rf"({CLUB})接受了对({NAME})提出的报价，这笔交易价值({MONEY})。", body
        ) or re.match(
            rf"({CLUB})已经接受了对于({NAME})的({MONEY})报价，因为报价满足了触发球员解约条款的条件。",
            body,
        )
        if bid:
            return {"type": "bid", "other": bid[1], "name": bid[2], "fee": bid[3]}
        return
    deal = agreement(subject, club)
    if not deal:
        return
    if "已经同意了出任" in body or "的职位任命" in body:
        return {"type": "excluded", "mid": mid}
    incoming = deal["other"] is None
    clause = "加入俱乐部" if incoming else "离开球队加盟" + re.escape(deal["other"])
    player = re.match(rf"({NAME})已经同意{clause}。", body)
    if not player or deal["short"] not in player[1]:
        return
    if deal["direction"] in ("buy", "sell") and (
        "租借已经可以确认" in body or "上场每月租借费用" in body
    ):
        return {"type": "excluded", "mid": mid}
    name = player[1]
    result = {"type": "detail", **deal, "mid": mid, "name": name}
    when = re.search(r"转会将在(\d{4})年(\d{1,2})月(\d{1,2})日(?:星期.)?进行", body)
    if when:
        try:
            result["effective"] = dt.date(*map(int, when.groups())).isoformat()
        except ValueError:
            return
    if incoming:
        profile = re.search(
            rf" {re.escape(name)} \d{{1,2}}岁的\S+ (\S{{1,50}}) \S+ 转会价值 ", body
        )
        if profile and re.fullmatch(CLUB, profile[1]) and profile[1] != club:
            result["other"] = profile[1]
    if deal["direction"] in ("buy", "sell"):
        ceiling = re.search(rf"转会费最终可能达到({MONEY})。", body)
        initial = re.search(rf"报价细节 初步费用 ({MONEY})(?: |$)", body)
        total = re.search(rf"确认 开出报价 总费用 ({MONEY})(?: |$)", body)
        if ceiling:
            result["ceiling"] = ceiling[1]
        if initial:
            result["initial"] = initial[1]
        elif total and not ceiling:
            result["total"] = total[1]
    return result


def original_message_id(src, row):
    """Older response receipts omit the message ID. Match their own tool call."""
    call_id = src.execute(
        "SELECT tool_call_id FROM messages WHERE id=?", (row["id"],)
    ).fetchone()[0]
    if not call_id:
        return
    for (calls,) in src.execute(
        """SELECT tool_calls FROM messages WHERE session_id=? AND id<? AND id>=?
        AND role='assistant' AND tool_calls LIKE '%respond_inbox_message%' ORDER BY id DESC""",
        (row["session_id"], row["id"], row["id"] - 40),
    ):
        try:
            for call in json.loads(calls):
                fn = call.get("function") or {}
                if (call.get("id") or call.get("call_id")) != call_id or fn.get(
                    "name"
                ) != row["tool_name"]:
                    continue
                args = fn.get("arguments")
                if isinstance(args, str):
                    args = json.loads(args)
                if args.get("action_id") == "同意":
                    return args.get("message_id")
        except (ValueError, TypeError, AttributeError):
            continue
