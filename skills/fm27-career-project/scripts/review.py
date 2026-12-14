"""Read a scoped analysis, optionally log one decision hypothesis. No game calls."""

import argparse
import datetime
import hashlib
import json
import os
import re
from pathlib import Path

TOPICS = (
    "opponent",
    "plans",
    "changes",
    "minutes",
    "growth",
    "training",
    "room",
    "market",
    "trend",
)
METRICS = ("net", "shots", "late", "feedback", "starts")


def recruitment_review(state):
    """Flag due items from the scoped project without replaying free text or changing the save."""
    items = state.get("open_items")
    if not isinstance(items, list) or state.get("club") == "Unemployed":
        return None
    today = datetime.date.fromisoformat(state["game_date"])
    due, undated, upcoming = [], [], {}
    for number, item in enumerate(items, 1):
        if not isinstance(item, str) or not re.search(
            r"引援|补强|夏窗|冬窗|转会窗|转会目标|免签|租入|派球探|招募目标|退役|合同到期|到期合同",
            item,
        ):
            continue
        marker = re.match(r"^\s*\[引援 (\d{4}-\d\d-\d\d)\]", item)
        try:
            day = datetime.date.fromisoformat(marker[1]) if marker else None
        except ValueError:
            day = None
        if day is None:
            undated.append(number)
        elif day <= today:
            due.append(number)
        else:
            upcoming.setdefault(day, []).append(number)
    if not (due or undated or upcoming):
        return None
    next_day = min(upcoming, default=None)
    return {
        "due": due,
        "undated": undated,
        "nextDay": next_day.isoformat() if next_day else None,
        "nextItems": upcoming.get(next_day, []),
        "note": "编号对应 STATE.open_items 第几条，从 1 开始。用 fm27-squad-planning 复核到期和无日期项，推进前核最近期限。提示不构成操作授权。",
    }


def read(root, branch, club, day, *, depth_only=False):
    state = json.loads((root / "STATE.json").read_text())
    path = root / "COACHING.json"
    if path.is_symlink() or path.stat().st_size > 8_000_000:
        raise ValueError("分析文件异常")
    obj = json.loads(path.read_text())
    a = obj["snapshot"]
    if (
        obj.get("generatedBy") != "fm27-career-archive"
        or (not depth_only and not a.get("review"))
        or (a["branch"], a["club"], a["day"]) != (branch, club, day)
        or (state["save_branch_key"], state["club"], state["game_date"])
        != (branch, club, day)
    ):
        raise ValueError("分析未与项目和现场同步")
    reminder = recruitment_review(state)
    if reminder:
        a["recruitmentReview"] = reminder
    return a


def segments(rows):
    groups = {}
    for span in rows:
        label = (span["shape"], span["defence"], span["mentality"], span["state"])
        games, minutes, net = groups.get(label, (set(), 0, 0))
        games.add(span["attempt"])
        groups[label] = (
            games,
            minutes + span["end"] - span["start"],
            net + span["xg"][0] - span["xg"][1],
        )
    return [
        {
            "ip": k[0],
            "oop": k[1],
            "mentality": k[2],
            "scoreState": k[3],
            "games": len(games),
            "minutes": minutes,
            "netXgPer90": round(net * 90 / minutes, 2),
            "small": len(games) < 3 or minutes < 90,
        }
        for k, (games, minutes, net) in sorted(groups.items(), key=lambda x: -x[1][1])
        if minutes > 0
    ]


def select(a, topic, player, venue=None, band=None, score=None):
    r = a["review"]
    if not topic:
        result = {"checks": r["guidance"], "review": r.get("trials", [])[:3]}
        if a.get("depthBrief"):
            result["positionDepth"] = a["depthBrief"]
        if "recruitmentReview" in a:
            result["recruitmentReview"] = a["recruitmentReview"]
        return result
    if topic in ("minutes", "growth"):
        rows = [p for p in r["people"] if player is None or p["id"] == player]
        if player is not None:
            if not rows:
                raise ValueError("名单未核到该球员")
            p = rows[0]
            return {
                **p,
                "samples": p["samples"][-2:],
                "appearances": p["appearances"][-6:],
            }
        keys = (
            ("id", "name", "role", "asOf", "review", "recent", "promise")
            if topic == "minutes"
            else ("id", "name", "changes", "notes")
        )
        return [{k: p[k] for k in keys} for p in rows]
    if topic in ("plans", "changes"):
        games = {
            g["attempt"]: g
            for g in a["games"]
            if (not venue or g["home"] == (venue == "home"))
            and (not band or g.get("band") == band)
        }
        if topic == "changes":
            return [
                {
                    **e,
                    "date": games[e["attempt"]]["date"],
                    "opponent": games[e["attempt"]]["opponent"],
                }
                for e in r[topic]
                if e["attempt"] in games
            ][:10]
        return {
            "allOpeningGroups": r[topic],
            "filteredSpells": segments(
                s
                for s in r["spells"]
                if s["attempt"] in games and (not score or s["state"] == score)
            ),
            "recent": [
                {
                    k: g.get(k)
                    for k in (
                        "date",
                        "opponent",
                        "band",
                        "home",
                        "shape",
                        "mentality",
                        "xg",
                        "red",
                    )
                }
                for g in list(games.values())[-8:]
            ],
        }
    if topic == "trend":
        return {
            "months": r["timeline"]["months"][-12:],
            "seasons": r["timeline"]["seasons"][:12],
            "trials": r.get("trials", [])[:5],
        }
    if topic == "room":
        return {
            "reports": r["room"]["notes"][:5],
            "board": r["room"]["board"][:2],
            "groups": r["room"].get("groups", [])[:3],
        }
    return r[topic]


def record(root, a, topic, metric, player, action):
    if (
        topic not in TOPICS
        or metric not in METRICS
        or not action
        or not 2 <= len(action) <= 100
        or not action.isprintable()
    ):
        raise ValueError("需填写主题、复核指标和简短的执教选择")
    if metric == "starts" and not any(x["id"] == player for x in a["roster"]):
        raise ValueError("复核首发需要当日球员编号")
    if metric != "feedback" and not a["games"]:
        raise ValueError("缺少联赛基线")
    item = {k: a[k] for k in ("branch", "club", "day", "season")}
    item.update(
        topic=topic,
        metric=metric,
        player=player,
        action=action,
        anchor=a["games"][-1]["attempt"] if a["games"] else None,
    )
    path = root / "state"
    if path.is_symlink():
        raise ValueError("拒绝链接目录")
    path.mkdir(mode=0o700, exist_ok=True)
    key = hashlib.sha256(json.dumps(item, sort_keys=True).encode()).hexdigest()[:32]
    file = path / ("coach-" + key + ".json")
    try:
        fd = os.open(file, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600)
    except FileExistsError:
        if not file.is_symlink() and json.loads(file.read_text()) == item:
            return "已记录相同选择"
        raise ValueError("已有文件不匹配")
    with os.fdopen(fd, "w") as f:
        json.dump(item, f, ensure_ascii=False)
    return "已登记复查，不代表游戏已执行"


def ids(text):
    values = [int(v) for v in text.split(",")]
    if not values or min(values) <= 0 or len(set(values)) != len(values):
        raise ValueError("名单需用不重复的正整数编号")
    return values


def depth_report(a, args):
    from position_depth import report

    result = report(
        a,
        formation=args.shape,
        xi=args.xi,
        bench=args.bench,
        out=args.out or (),
        position=args.position,
        player=args.player,
    )
    if args.live_day:
        live = datetime.date.fromisoformat(args.live_day)
        delta = (live - datetime.date.fromisoformat(a["day"])).days
        if not 0 <= delta <= 7 or (
            result.get("savedDay")
            and (live - datetime.date.fromisoformat(result["savedDay"])).days > 7
        ):
            raise ValueError("现场日期已超出当前接班周期")
        if delta:
            result.pop("savedXI", None)
            result.pop("handoffXI", None)
            result["note"] = (
                "跨日参考，按当日游戏核名单、阵型、伤停、报名、体况和熟练度。未核的人选不计可用。"
            )
            result["liveDay"] = args.live_day
    return result


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--project", type=Path, required=True)
    for k in ("branch", "club", "day"):
        p.add_argument("--" + k, required=True)
    p.add_argument("--topic", choices=(*TOPICS, "depth"))
    p.add_argument("--position")
    p.add_argument("--shape")
    p.add_argument("--xi", type=ids)
    p.add_argument("--bench", type=ids)
    p.add_argument("--out", type=ids)
    p.add_argument("--live-day")
    p.add_argument("--player", type=int)
    p.add_argument("--venue", choices=["home", "away"])
    p.add_argument("--band", choices=["上游", "中游", "下游"])
    p.add_argument("--score", choices=["领先", "平局", "落后"])
    p.add_argument("--watch", choices=METRICS)
    p.add_argument("--action")
    args = p.parse_args()
    try:
        a = read(
            args.project,
            args.branch,
            args.club,
            args.day,
            depth_only=args.topic == "depth",
        )
        if args.topic == "depth":
            if any((args.watch, args.action, args.score, args.band, args.venue)):
                raise ValueError("位置深度只读，请单独查询")
            print(
                json.dumps(
                    depth_report(a, args), ensure_ascii=False, separators=(",", ":")
                )
            )
        elif any(
            (args.position, args.shape, args.xi, args.bench, args.out, args.live_day)
        ):
            raise ValueError("试排参数只适用 --topic depth")
        elif args.watch or args.action:
            print(
                record(
                    args.project, a, args.topic, args.watch, args.player, args.action
                )
            )
        else:
            print(
                json.dumps(
                    select(
                        a, args.topic, args.player, args.venue, args.band, args.score
                    ),
                    ensure_ascii=False,
                    separators=(",", ":"),
                )
            )
    except (KeyError, ValueError, TypeError, OSError) as exc:
        p.exit(2, f"需复核分析或重新读取现场。{exc}\n")


if __name__ == "__main__":
    main()
