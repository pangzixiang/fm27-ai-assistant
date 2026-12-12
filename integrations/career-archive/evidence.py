"""Reduce known FM readbacks to small typed records. Never copy messages or free text."""

import re

NAME = r"[\u3400-\u9fffA-Za-zÀ-ž·.'-]{2,40}"
ROLES = "常规先发|重要球员|明星球员|有用一员|替补|突破新星|边缘球员|应急替补|杯赛门将"


def promises(body):
    parts = list(re.finditer(rf"({NAME}) \d{{1,2}}岁的\S+ ", body))
    items = []
    for i, m in enumerate(parts):
        name = m[1]
        segment = (
            body[m.end() : parts[i + 1].start() if i + 1 < len(parts) else len(body)]
            .split("跳转到顶部")[0]
            .strip()
        )
        # A clipped or interleaved report must not assign another player's outcome.
        if re.search(r"\S+ (?:给予|在挑战目标期间|为球员找到|改善俱乐部)", segment):
            continue
        match = re.fullmatch(
            r"(.+?) (?:已完成 |(\d{1,3})天 )?(很差|差|可以接受|一般|尚不能判断|很好|好|成功|失败)",
            segment,
        )
        if not match:
            continue
        what = match[1]
        if what == f"给予{name}和他在队内重要性相符的上场时间":
            kind = "上场时间"
        elif what == "改善俱乐部更衣室气氛":
            kind = "更衣室气氛"
        elif what == "为球员找到一个合适的租借去处":
            kind = "租借"
        elif role := re.fullmatch(
            r"在挑战目标期间至少一半可参加比赛内安排他打喜欢的([\u3400-\u9fff ()]{2,15})位置和([\u3400-\u9fff]{2,10})角色",
            what,
        ):
            kind = role[1] + " · " + role[2]
        elif what.startswith("招纳给力新援补强一线队"):
            kind = "引援"
        else:
            continue
        items.append(
            {
                "name": name,
                "kind": kind,
                "status": match[3],
                "remaining": int(match[2]) if match[2] else None,
            }
        )
    return items


def report(data, club):
    mid = str(data.get("messageId") or "")
    subject = data.get("subject")
    text = data.get("body")
    if not (
        isinstance(text, str)
        and isinstance(subject, str)
        and subject
        and re.fullmatch(r"\d{1,22}", mid)
    ):
        return
    body = " ".join(text.split())[:3000]
    if subject not in body[:90]:
        return
    body = body.split(subject, 1)[1]
    out = {}
    if (
        subject == "球员目标与承诺更新"
        and "承诺 目标俱乐部 进程" in body
        and (entries := promises(body))
    ):
        out["promises"] = entries
    if subject == club + "训练报告" and body.count("平均训练评分") == 1:
        rating = re.search(r"平均训练评分 (\d\.\d{1,2})(?!\d)", body)
        if rating:
            out["rating"] = float(rating[1])
        risks = re.search(r"有受伤风险的球员（(\d{1,2})）", body)
        if risks:
            out["risks"] = int(risks[1])
        for label, key in [("表现最佳", "best"), ("表现最差", "worst")]:
            if body.count(label) == 1:
                group = (
                    body.split(label)[1]
                    .split("跳转到顶部")[0]
                    .split("相关信息")[0]
                    .split("表现最差")[0]
                )
                out[key] = re.findall(rf"({NAME}) \d{{1,2}}岁的", group[:210])[:3]
    if "训练报告" in subject and (
        m := re.search(rf"整理了一份({NAME})的训练报告", body[:135])
    ):
        out["individual"] = {
            "name": m[1],
            "assessment": next(
                (
                    w
                    for w in ["非常好", "比较出色", "不理想", "很差"]
                    if ("训练表现" + w) in body[:260]
                ),
                None,
            ),
        }
    if subject == "培养建议":
        if "更衣室内的氛围总体让人满意" in body:
            out["atmosphere"] = "总体满意"
            if m := re.search(rf"值得询问一下({NAME})是否存在", body):
                out["ask"] = m[1]
        if "球队凝聚力" in body and (
            m := re.search(r"球队凝聚力 (非常好|很好|好|一般|较差|很差)(?: |$)", body)
        ):
            out["cohesion"] = m[1]
    if (
        m := re.fullmatch(rf"球队对({NAME})受到的待遇不满", subject)
    ) and f"处理{m[1]}的方法" in body[:150]:
        player = m[1]
        mood = re.search(
            rf"不满 球员 {re.escape(player)} (?:{ROLES}) (.+?) 士气 (\S{{1,10}}) 层级 (\S{{1,12}})",
            body[:320],
        )
        if mood:
            reason = next(
                (
                    v
                    for k, v in [
                        ("先发", "先发机会"),
                        ("上场", "上场时间"),
                        ("合同", "合同待遇"),
                        ("融入", "适应生活"),
                        ("转会", "转会"),
                    ]
                    if k in mood[1]
                ),
                "待遇",
            )
            count = re.search(r"存在分歧的球员（(\d{1,2})）", body)
            out["issue"] = {
                "name": player,
                "mood": mood[2],
                "role": mood[3],
                "reason": reason,
                "split": int(count[1]) if count else None,
            }
    if (
        "职员报告" not in body
        and ("签下" in subject or "转会" in subject)
        and club in subject
    ):
        m = re.search(
            rf"({NAME})以(€[\d.,]+[万亿]?)的转会费(?:从\S+?)?加盟了?{re.escape(club)}(?:[ 。]|$)",
            body[:360],
        )
        if m:
            out["purchase"] = {"name": m[1], "fee": m[2]}
    if out:
        return {"id": mid, **out}


def edit_args(args):
    op = args.get("operation")
    if op not in ("individual_set", "individual_clear"):
        return
    ids = args.get("target_player_ids") or [args.get("target_player_id")]
    if (
        not isinstance(ids, list)
        or not ids
        or not all(type(pid) is int and pid > 0 for pid in ids)
    ):
        return
    parts = []
    if op == "individual_clear":
        if args.get("part") in ("role", "oop", "focus", "intensity"):
            parts = [args["part"]]
    else:
        if args.get("additional_focus") is not None:
            parts.append("focus")
        if args.get("position_role_focus") is not None:
            parts.append("oop" if args.get("phase") == "oop" else "role")
        if args.get("intensity_level") is not None:
            parts.append("intensity")
    if parts:
        return {"players": ids, "parts": parts, "clear": op == "individual_clear"}


def groups(data, report):
    """Keep only visible roster names from explicitly labelled disagreement lists."""
    if "issue" not in report:
        return
    text = " ".join(data["body"].split())[:1700]
    player = report["issue"]["name"]
    if text.count("存在分歧的球员（") != 1 or text.count("已达成一致的球员（") != 1:
        return
    split, other = text.split("已达成一致的球员（")
    if "存在分歧的球员（" not in split:
        return
    split = split.split("存在分歧的球员（")[1].split("跳转到顶部")[0]
    agreed = other.split("相关信息")[0].split("跳转到顶部")[0]
    result = {"name": player}
    for label, section in (("split", split), ("agreed", agreed)):
        count = re.match(r"(\d{1,2})）", section)
        if not count or "认为" + player not in section:
            return
        names = list(
            dict.fromkeys(
                n
                for n in section.split()
                if "·" in n
                and player not in n
                and not n.startswith("认为")
                and re.fullmatch(NAME, n)
            )
        )
        if len(names) > int(count[1]):
            return
        result[label] = names
        result[label + "Count"] = int(count[1])
    if m := re.search(r"个人情绪 (\d+)位不满的球员 (\d+)名阵容中球员", other):
        result["unhappy"], result["total"] = map(int, m.groups())
    return {"id": report["id"] + ":groups", "groups": result}
