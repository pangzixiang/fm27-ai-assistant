"""Read youth evidence or log a scoped decision or observation. No calls to FM."""

import argparse
import hashlib
import json
import os
import tempfile
from datetime import date
from pathlib import Path

TOPICS = (
    "overview",
    "prospects",
    "plans",
    "growth",
    "loans",
    "mentors",
    "intake",
    "succession",
    "contracts",
    "results",
    "board",
    "resources",
)
KINDS = (
    "decision",
    "review",
    "loan",
    "intake",
    "mentor",
    "sale",
    "staff",
    "facility",
    "signing",
    "minutes",
)
METRICS = ("minutes", "starts", "loan", "attribute", "position", "feedback")


def read(root, branch, club, day):
    path = root / "ACADEMY.json"
    if path.is_symlink() or path.stat().st_size > 16000000:
        raise ValueError("青训档案异常")
    a = json.loads(path.read_text())
    s = json.loads((root / "STATE.json").read_text())
    x = a["snapshot"]
    date.fromisoformat(day)
    if (
        a.get("generatedBy") != "fm27-career-archive"
        or (branch, club, day) != (x["branch"], x["club"], x["day"])
        or (branch, club, day) != (s["save_branch_key"], s["club"], s["game_date"])
    ):
        raise ValueError("青训档案与项目或现场不一致")
    return x


def select(x, t, player=None, offset=0):
    if player and t == "mentors":
        groups = [
            g for g in x["groups"] if any(m["playerId"] == player for m in g["members"])
        ]
        possible = next((m for m in x["mentors"] if m["id"] == player), None)
        if groups or possible:
            return {
                "groups": groups,
                "asOf": x["dates"].get("mentors"),
                "candidate": possible,
            }
    if player:
        p = next((p for p in x["players"] if p["id"] == player), None)
        if p is None:
            raise ValueError("青训名单中未核到编号")
        return dict(
            p,
            samples=p["samples"][-2:],
            loans=p["loans"][-2:],
            games=p["games"][-6:],
            tracking=[r for r in x["tracking"] if r["id"] == player],
        )

    def records(*kinds):
        return [r for r in reversed(x["records"]) if r["kind"] in kinds][:16]

    if t == "overview":
        return {
            "day": x["day"],
            "coverage": x["coverage"],
            "counts": x["counts"],
            "checks": x["suggestions"][:8],
            "reviews": x["tracking"][:6],
            "mentoring": x.get("mentoring", {}).get("summary"),
            "board": x["board"][:1],
            "boardChecks": x["mandate"].get("checks", []),
            "intake": x["intake"],
            "lessons": x.get("lessons", [])[:5],
        }
    if t == "board":
        return {
            "requirements": x["mandate"],
            "history": x["board"],
            "vision": x["vision"],
            "signings": records("signing"),
        }
    if t == "resources":
        return {
            "resources": x["resources"],
            "vision": x["vision"],
            "evidence": records("staff", "facility"),
        }
    if t == "mentors":
        return {
            **x.get("mentoring", {}),
            "groups": x["groups"],
            "candidates": x["mentors"],
            "evidence": records("mentor"),
        }
    if t == "results":
        return {
            "counts": x["counts"],
            "tracking": x["tracking"][offset : offset + 25],
            "nextOffset": offset + 25 if len(x["tracking"]) > offset + 25 else None,
            "comparison": x.get("lessons", []),
            "reviews": records("review", "sale"),
        }
    if t == "succession":
        return x["successors"]
    items = x["players"]
    if t == "loans":
        items = [p for p in items if p["loan"]]
    if t == "intake":
        items = [
            p
            for p in items
            if p["new"] or any(r["kind"] == "intake" for r in p["records"])
        ]
    if t == "contracts":
        items = sorted(
            items, key=lambda p: p["days"] if p["days"] is not None else 10**6
        )
    if t == "plans":
        items = sorted(items, key=lambda p: -p["priority"])
    columns = [
        "id",
        "name",
        "group",
        "asOf",
        "position",
        "age",
        "potential",
        "tier",
        "risks",
    ]
    columns += {
        "growth": ["changes", "focus", "notes"],
        "loans": ["host", "loanData", "stalled"],
        "intake": ["seen", "new"],
        "plans": ["action", "due", "path"],
        "contracts": ["expires", "days"],
        "prospects": ["evidence", "watch", "recent"],
    }.get(t, [])
    return {
        "total": len(items),
        "nextOffset": offset + 15 if len(items) > offset + 15 else None,
        "rows": [{k: p[k] for k in columns} for p in items[offset : offset + 15]],
    }


def log(root, x, args):
    item = {k: x[k] for k in ("branch", "club", "day", "epoch", "season")}
    player = next((p for p in x["players"] if p["id"] == args.player), None)
    if not player and args.kind in ("sale", "review"):
        history = x.get("alumni", []) if args.kind == "sale" else x["tracking"]
        names = {r["name"] for r in history if r["id"] == args.player}
        if len(names) == 1:
            player = {"id": args.player, "name": names.pop()}
    if args.kind not in ("staff", "facility") and (
        not player
        or (args.kind not in ("review", "sale") and player["asOf"] != x["day"])
    ):
        raise ValueError("必须先核实当日球员身份")
    for v in (args.action, args.source):
        if not v or not v.isprintable() or not 2 <= len(v) <= 160:
            raise ValueError("须提供简短事实与来源")
    item.update(
        kind=args.kind,
        action=args.action,
        source=args.source,
        id=player["id"] if player else 0,
        name=player["name"] if player else x["club"],
    )
    if args.kind == "decision":
        if not args.metric or not args.route:
            raise ValueError("需给出培养路径和复核指标")
        if args.metric in ("minutes", "starts") and player["group"] != "all":
            raise ValueError("一队联赛指标仅适用于一队")
        if args.metric == "loan" and not (player["loan"] and player["host"]):
            raise ValueError("尚未核到租借队")
        if args.metric in ("position", "attribute") and (
            not player["samples"]
            or args.field
            not in player["samples"][-1][
                "positions" if args.metric == "position" else "attrs"
            ]
        ):
            raise ValueError("需给出已采集属性或位置名")
        item.update(
            metric=args.metric,
            route=args.route,
            field=args.field if args.metric in ("attribute", "position") else "",
            host=player["host"] or "",
        )
    if args.kind == "review":
        if not any(
            r["id"] == args.player and r["day"] == args.anchor and r["due"] <= x["day"]
            for r in x["tracking"]
        ):
            raise ValueError("找不到到期的原决策")
        item.update(anchor=args.anchor)
    if args.kind == "sale":
        if args.eur is None or not 0 <= args.eur <= 10**10:
            raise ValueError("仅登记已确认青训出售收入，单位欧元")
        item.update(eur=args.eur)
    path = root / "state"
    if path.is_symlink():
        raise ValueError("记录目录异常")
    path.mkdir(exist_ok=True, mode=0o700)
    keys = (
        ["branch", "club", "epoch", "id", "anchor", "kind"]
        if args.kind == "review"
        else ["branch", "club", "epoch", "id", "day", "kind"]
        if args.kind in ("decision", "sale")
        else sorted(item)
    )
    token = hashlib.sha256(json.dumps([item[k] for k in keys]).encode()).hexdigest()[
        :32
    ]
    file = path / ("academy-" + token + ".json")
    with tempfile.NamedTemporaryFile(dir=path, mode="w", delete=False) as f:
        tmp = Path(f.name)
        json.dump(item, f, ensure_ascii=False)
    try:
        current = read(root, x["branch"], x["club"], x["day"])
        if current["epoch"] != x["epoch"]:
            raise ValueError("已回档")
        os.link(tmp, file)
    except FileExistsError:
        if file.is_symlink() or json.loads(file.read_text()) != item:
            raise ValueError("该日已有不同记录，请先复核")
        return "同一记录已存在"
    finally:
        tmp.unlink(missing_ok=True)
    return "已登记青训复查，实际操作以游戏回执为准"


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--project", type=Path, required=True)
    for k in ("branch", "club", "day"):
        p.add_argument("--" + k, required=True)
    p.add_argument("--topic", choices=TOPICS, default="overview")
    p.add_argument("--player", type=int)
    p.add_argument("--offset", type=int, default=0)
    p.add_argument("--kind", choices=KINDS)
    p.add_argument("--metric", choices=METRICS)
    p.add_argument(
        "--route",
        choices=(
            "rotation",
            "training",
            "promotion",
            "loan",
            "mentor",
            "conversion",
            "recovery",
        ),
    )
    for k in ("field", "anchor", "action", "source"):
        p.add_argument("--" + k)
    p.add_argument("--eur", type=int)
    args = p.parse_args()
    try:
        x = read(args.project, args.branch, args.club, args.day)
        if args.offset < 0:
            raise ValueError("页码无效")
        result = (
            log(args.project, x, args)
            if args.kind
            else select(x, args.topic, args.player, args.offset)
        )
        print(json.dumps(result, ensure_ascii=False, separators=(",", ":")))
    except (OSError, ValueError, KeyError, TypeError) as exc:
        p.error(str(exc))


if __name__ == "__main__":
    main()
