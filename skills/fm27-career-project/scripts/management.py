"""Read the career check calendar. Does not modify STATE, advance FM or issue proposals."""

import argparse
import json
import re
from datetime import date, timedelta
from pathlib import Path

PERIODS = {
    "mentoring": 14,
    "training": 7,
    "squad": 7,
    "set_pieces": 30,
    "staff_board": 30,
}
MARK = re.compile(
    r"^\s*(?:\[|【)(导师|管理|青训|引援|冬窗|夏窗|报名|承诺|复查|更衣室)(?:\s+(\d{4}-\d\d-\d\d))?[\]】]"
)


def parse(value):
    try:
        result = date.fromisoformat(value)
        return result if result.isoformat() == value else None
    except (TypeError, ValueError):
        return None


def calendar(state, branch, club, day):
    today = parse(day)
    if (
        not today
        or not branch
        or not club
        or (state.get("save_branch_key"), state.get("club"), state.get("game_date"))
        != (branch, club, day)
    ):
        raise ValueError("需核对交班存档、球队和游戏日")
    if club == "Unemployed":
        return {"day": day, "due": [], "nextDay": None}
    previous = state.get("management_checks")
    if not isinstance(previous, dict) or (
        previous.get("branch"),
        previous.get("club"),
    ) != (branch, club):
        previous = {}
    due, later, items, undated = [], {}, [], []
    for key, period in PERIODS.items():
        last = parse(previous.get(key))
        if not last or last > today or (today - last).days >= period:
            due.append(key)
        else:
            later[key] = (last + timedelta(days=period)).isoformat()
    pending = state.get("open_items")
    for number, text in enumerate(pending if isinstance(pending, list) else [], 1):
        match = MARK.match(text) if isinstance(text, str) else None
        if not match:
            continue
        target = parse(match[2])
        if not target:
            undated.append(number)
        elif target <= today:
            items.append(number)
            if match[1] == "导师" and "mentoring" not in due:
                due.append("mentoring")
                later.pop("mentoring", None)
        else:
            later["#" + str(number)] = target.isoformat()
    return {
        "day": day,
        "due": due,
        "dueItems": items,
        "undated": undated,
        "nextDay": min(later.values(), default=None),
        "upcoming": later,
        "note": "按 open_items 从 1 起核原文。先核到期、无日期项和突发情况。只记实际核查日期，未到期也要处理新变化。",
    }


def read(project, branch, club, day):
    path = project / "STATE.json"
    if path.is_symlink() or path.stat().st_size > 4_000_000:
        raise ValueError("项目状态文件异常")
    return calendar(json.loads(path.read_text()), branch, club, day)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project", type=Path, required=True)
    for key in ("branch", "club", "day"):
        parser.add_argument("--" + key, required=True)
    args = parser.parse_args()
    try:
        print(json.dumps(read(**vars(args)), ensure_ascii=False, separators=(",", ":")))
    except (ValueError, TypeError, AttributeError, OSError) as exc:
        parser.error(str(exc))


if __name__ == "__main__":
    main()
