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
# Only surface page prerequisites and conditional fields for checks due now.
ROUTE_HINTS = {
    "mentoring": (
        "先查 get_training(section=mentoring)。确需新建时核 mentoring 页，"
        "propose_training_change 同传 operation=mentoring、sub_operation=create 和"
        " player_1、player_2、player_3 三个不同的一队编号。按实际回读核成员，不重复提交。"
    ),
    "registration": (
        "先核本赛事的报名必回、真实截止日和下一场资格要求。首读已带草稿或状态未知且可延期，只读核对，"
        "勿改动、撤销或重交。逐人记编号和下一复查日。已选不证明报名生效或具备资格。"
    ),
    "interview": (
        "旧合并项拆开，保留原管理期限。按 interviewItems 逐家核邮件、get_club_management(section=job_centre) 的 vacancies 和 security。"
        "缺行或传闻不能定案。核实面试后另聘、拒信或聘约及条款，向玩家报告。"
        "未决按实查日更新上查，3 个游戏日内再核。"
    ),
    "training": "查九区教练前先开 coach_assignments，确认 pageReady 后读 get_training(section=coaches)。",
    "set_pieces": (
        "主罚名单和点球分属 set_piece_takers 与 penalties。"
        "逐页 navigate_to_screen，核 pageReady 后分别读 section=takers、penalties，勿并行切页。"
    ),
}
MARK = re.compile(
    r"^\s*(?:\[|【)(导师|管理|青训|引援|冬窗|夏窗|报名|承诺|复查|更衣室)(?:\s+(\d{4}-\d\d-\d\d))?[\]】]"
)
INTERVIEW_MARK = re.compile(r"^\s*[\[【]面试([^\]】]*)[\]】]")
# Some old handoffs put several clubs after an unrelated board deadline.
BUNDLED_INTERVIEW = re.compile(
    r"^\s*[\[【]管理[^\]】]*[\]】].*(?:主帅面试|执教面试|面试[（(][^）)]+[）)]已答).*待回复"
)
INTERVIEW_PERIOD = timedelta(days=3)


def parse(value):
    try:
        result = date.fromisoformat(value)
        return result if result.isoformat() == value else None
    except (TypeError, ValueError):
        return None


def interview_schedule(state, today):
    """Map open item numbers to deadlines. None means verify the entry immediately."""
    pending = state.get("open_items")
    schedule = {}
    for number, text in enumerate(pending if isinstance(pending, list) else [], 1):
        tag = INTERVIEW_MARK.match(text) if isinstance(text, str) else None
        if not tag:
            if isinstance(text, str) and BUNDLED_INTERVIEW.match(text):
                schedule[number] = None
            continue
        # Only trust a dated single-club entry. Legacy combined reminders must be split.
        schedule[number] = None
        target = parse(tag[1].strip())
        fields = [v.strip() for v in re.split("[｜|]", text[tag.end() :])]
        if (
            not target
            or len(fields) < 2
            or not fields[0]
            or not fields[1].startswith("面试 ")
        ):
            continue
        first = parse(fields[1].removeprefix("面试 ").strip())
        checks = [v for v in fields[2:] if v.startswith("上查")]
        if len(checks) > 1 or any(v.startswith("面试 ") for v in fields[2:]):
            continue
        last = parse(checks[0].removeprefix("上查 ").strip()) if checks else first
        if first and last and first <= last <= today:
            schedule[number] = (
                target if target - last <= INTERVIEW_PERIOD else last + INTERVIEW_PERIOD
            )
    return schedule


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
    previous = state.get("management_checks")
    if not isinstance(previous, dict) or (
        previous.get("branch"),
        previous.get("club"),
    ) != (branch, club):
        previous = {}
    due, later, items, undated = [], {}, [], []
    periods = {} if club == "Unemployed" else PERIODS
    for key, period in periods.items():
        last = parse(previous.get(key))
        if not last or last > today or (today - last).days >= period:
            due.append(key)
        else:
            later[key] = (last + timedelta(days=period)).isoformat()
    pending = state.get("open_items")
    interviews = interview_schedule(state, today)
    interview_items = []
    registration_items = []
    for number, text in enumerate(pending if isinstance(pending, list) else [], 1):
        if number in interviews:
            target = interviews[number]
            if not target or target <= today:
                interview_items.append(number)
                items.append(number)
                if not target:
                    undated.append(number)
                    # Leave the independent board date visible until the entry is split.
                    board = MARK.match(text)
                    if club != "Unemployed" and board and board[1] == "管理":
                        board_day = parse(board[2])
                        if board_day and board_day > today:
                            later["#" + str(number)] = board_day.isoformat()
            else:
                later["#" + str(number)] = target.isoformat()
            continue
        if club == "Unemployed":
            continue
        match = MARK.match(text) if isinstance(text, str) else None
        if not match:
            continue
        target = parse(match[2])
        if match[1] == "报名" and (not target or target <= today):
            registration_items.append(number)
        if not target:
            undated.append(number)
        elif target <= today:
            items.append(number)
            if match[1] == "导师" and "mentoring" not in due:
                due.append("mentoring")
                later.pop("mentoring", None)
        else:
            later["#" + str(number)] = target.isoformat()
    if registration_items:
        due.append("registration")
    if interview_items:
        due.append("interview")
    return {
        "day": day,
        "registrationItems": registration_items,
        "interviewItems": interview_items,
        "interviewNextDay": min(
            (v.isoformat() for v in interviews.values() if v and v > today),
            default=None,
        ),
        "due": due,
        "hints": {key: ROUTE_HINTS[key] for key in due if key in ROUTE_HINTS},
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
