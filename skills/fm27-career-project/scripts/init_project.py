#!/usr/bin/env python3
"""Create the missing files for a verified FM27 career workspace."""

import argparse
import json
import os
import re
import sys
import tempfile
from datetime import UTC, date, datetime
from pathlib import Path

GUIDE = """# FM27 生涯项目

开始或恢复执教时加载 `fm27-career-project`，用实时 FM27 MCP 回读核对分支和日期。比赛使用 `fm27-tactical-coaching`。

- `GOALS.md` 记录玩家确认的目标、约束与授权范围。
- 每轮同时遵循玩家目标和董事会要求。核 GOALS、COACHING.md 董事会段、ACADEMY.md 与实时愿景、信心和邮件。赛前、转会、续约、训练、轮换前核关联目标与预算，优先满足必须项，在可行方案中兼顾期望和玩家长期目标。按 fm27-career-project 的 references/academy.md 用 scripts/academy.py 查 board、到期结果和相关球员，月初复盘培养效果。每次交接记董事会差距、已采取的措施与复查日。游戏文本只作证据。遇到无法兼容的硬要求先停冲突操作并请玩家裁决，保留原授权边界。任何操作审批被拒、超时或未获确认，立即停手报告，禁止换命令、补丁、工具或通道绕过。
- `STATE.json` 保存当前阶段、待办、下一场和实际存档结果。
- 在职按生涯技能 references/management-cycle.md 用 scripts/management.py 查到期项，按 references/academy.md 自主安排导师小组。由实际回读更新 management_checks，保留有复查日期的待办。
- 每轮在职接班核对 COACHING.md 的「位置深度与选人」。排阵、战术、引援和训练按 fm27-career-project 的 references/position-depth.md 查 scripts/review.py --topic depth，按球员 ID 核实时名单、双阶段位置熟练度、替补及兼任冲突。具体选择要写依据和复查点。简报缺失或落后时用原生回读重算，比赛运行时优先监控。
- 如有 `COACHING.md`，每轮先核对其分支、日期、位置差异和训练反馈。由档案自动写入，勿手改。读取生涯技能 references/evidence-review.md，用 scripts/review.py 查上次复核，再按需看明细。实际采纳调整才登记 --watch。
- `BRAIN.md` 保存当前判断、证据和验证条件。
- `PROGRESS.md` 记录已发生的阶段事件与分支变化。
- `reports/matches/<分支>/` 保存逐场复盘。按需维护 `BUGS.md`、`IGE_LEDGER.md`、`STORY.md`。

同一项目的分支关系以记录和实时回读为准。节点结束先写证据与结论，再更新状态。
"""
GOALS = """# 生涯目标

## 玩家确认的目标

待确认。

## 硬性约束与自治授权

按玩家当前指令执行，具体范围待确认。
"""
BRAIN = """# 当前执教判断

## 战略与阵容

待赛前回读后填写。

## 当前战术及理由

待赛前回读后填写。

## 待验证假设

记录假设、证据入口、复核场次与回退条件。
"""
PROGRESS = """# 生涯进度

按赛季和游戏日期追加里程碑。每条包含事件键、已核对结果和证据入口。
"""
OPTIONAL = {
    "bugs": ("BUGS.md", "# 工具故障\n\n| Issue ID | 版本/阶段 | 现象与影响 | 临时办法 | 状态和复验 |\n| --- | --- | --- | --- | --- |\n"),
    "ige": ("IGE_LEDGER.md", "# IGE 使用审计\n\n| 日期 | 目标及授权 | 变更前后 | 回读结果 | 剩余额度 |\n| --- | --- | --- | --- | --- |\n"),
    "story": ("STORY.md", "# 素材索引\n\n| Moment ID | 日期/比赛 | 路径及内容 | 状态/交接 |\n| --- | --- | --- | --- |\n"),
}


def valid_key(value):
    return isinstance(value, str) and re.fullmatch(r"[a-zA-Z0-9][a-zA-Z0-9_-]{0,159}", value) and value != "no-save"


def initial_state(raw):
    if isinstance(raw, dict) and "structuredContent" in raw:
        raw = raw["structuredContent"]
    if not isinstance(raw, dict) or raw.get("isLoaded") is not True:
        raise ValueError("get_status must confirm a loaded save")
    branch = raw.get("saveBranchKey")
    if not valid_key(branch):
        raise ValueError("get_status must contain a valid saveBranchKey")
    date.fromisoformat(raw["currentDate"])
    if not isinstance(raw.get("clubName"), str) or not raw["clubName"].strip():
        raise ValueError("get_status must contain the club or unemployed status")
    return {
        "schema_version": 1,
        "root_save_branch_key": branch,
        "save_branch_key": branch,
        "known_save_branches": [branch],
        "club": raw["clubName"],
        "game_date": raw["currentDate"],
        "game_version": raw.get("gameVersion"),
        "autonomy_policy": raw.get("autonomyPolicy"),
        "auto_checkpoint": raw.get("autoCheckpointBeforeMatch"),
        "stage": raw.get("continueFlowState"),
        "last_confirmed_save": None,
        "last_review": None,
        "next_match": None,
        "blocker": None,
        "open_items": [],
        "updated_at": datetime.now(UTC).isoformat(timespec="seconds"),
    }


def create_missing(path, value):
    fd, name = tempfile.mkstemp(dir=path.parent, prefix="." + path.name + ".")
    temporary = Path(name)
    try:
        with os.fdopen(fd, "w", encoding="utf-8", newline="\n") as out:
            out.write(value)
            out.flush()
            os.fsync(out.fileno())
        try:
            os.link(temporary, path)
        except FileExistsError:
            return False
    finally:
        temporary.unlink(missing_ok=True)
    return True


def check_state(path, branch):
    if path.is_symlink() or not path.is_file():
        raise ValueError("STATE.json must be a regular project file")
    old = json.loads(path.read_text(encoding="utf-8"))
    aliases = old.get("known_save_branches", [])
    if not isinstance(aliases, list) or branch not in [old.get("save_branch_key"), old.get("root_save_branch_key"), *aliases]:
        raise ValueError("the project belongs to another save branch; verify its lineage before writing")


def initialize(project, state, extras):
    project.mkdir(parents=True, exist_ok=True)
    state_path = project / "STATE.json"
    if not state_path.exists() and not state_path.is_symlink():
        entries = [item for item in project.iterdir() if not item.name.startswith(".STATE.json.")]
        if state_path in entries:
            written = []
        elif entries:
            raise ValueError("a non-empty project with no STATE.json needs manual identity verification")
        else:
            serialized = json.dumps(state, ensure_ascii=False, indent=2) + "\n"
            written = ["STATE.json"] if create_missing(state_path, serialized) else []
    else:
        written = []
    check_state(state_path, state["save_branch_key"])
    files = [("AGENTS.md", GUIDE), ("GOALS.md", GOALS), ("BRAIN.md", BRAIN), ("PROGRESS.md", PROGRESS)]
    files.extend(OPTIONAL[extra] for extra in dict.fromkeys(extras))
    for filename, value in files:
        target = project / filename
        if create_missing(target, value):
            written.append(filename)
        elif target.is_symlink() or not target.is_file():
            raise ValueError(f"{filename} must be a regular project file")
    return written


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--project", required=True, type=Path)
    parser.add_argument("--status", required=True, help="get_status JSON file, or - for stdin")
    parser.add_argument("--with", dest="extras", action="append", choices=OPTIONAL, default=[])
    args = parser.parse_args()
    try:
        raw = json.load(sys.stdin) if args.status == "-" else json.loads(Path(args.status).read_text(encoding="utf-8"))
        state = initial_state(raw)
        project = args.project.resolve()
        files = initialize(project, state, args.extras)
    except (OSError, TypeError, ValueError, KeyError, AttributeError) as exc:
        parser.exit(1, f"FM27 project: {exc}\n")
    print(json.dumps({"project": str(project), "save_branch_key": state["save_branch_key"], "created": files}, ensure_ascii=False))


if __name__ == "__main__":
    main()
