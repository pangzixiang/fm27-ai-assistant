"""Validate the evidence and compare distinct lineups, including single absences."""
import argparse
import datetime
import json
import os
import re
import tempfile
from pathlib import Path


def assign(roles, absent=None):
    """Maximum-cardinality bipartite matching; prefer free, higher-ranked options."""
    occupied = {}

    def fill(row, visited):
        options = roles[row]["eligible"]
        for p in sorted(options, key=lambda p: p in occupied):
            if p == absent or p in visited:
                continue
            visited.add(p)
            if p not in occupied or fill(occupied[p], visited):
                occupied[p] = row
                return True
        return False

    for row in sorted(range(len(roles)), key=lambda i: len(roles[i]["eligible"])):
        fill(row, set())
    return {i: p for p, i in occupied.items()}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def fields(obj, names):
    require(isinstance(obj, dict), "Expected an object")
    for k in names.split():
        require(isinstance(obj.get(k), str) and obj[k].strip(), "Missing text: " + k)


def assess(report):
    fields(report, "branch club day coverage")
    require(re.fullmatch(r"[A-Za-z0-9_-]{1,180}", report["branch"]), "Invalid branch")
    datetime.date.fromisoformat(report["day"])
    people = report["people"]
    require(isinstance(people, dict), "people must be keyed by player ID")
    for pid, person in people.items():
        require(pid.isdecimal(), "Use the in-game player ID")
        fields(person, "name evidence")
    plans = report["plans"]
    require(isinstance(plans, list) and plans, "Add a formation")
    names = set()
    for plan in plans:
        fields(plan, "name ip oop source")
        require(plan["name"] not in names, "Duplicate formation name")
        names.add(plan["name"])
        roles = plan["roles"]
        require(isinstance(roles, list) and len(roles) == 11, "Need the eleven paired roles")
        for r in roles:
            fields(r, "position ip oop")
            ids = r["eligible"]
            require(isinstance(ids, list) and all(isinstance(p, str) and p in people for p in ids)
                    and len(ids) == len(set(ids)), "Invalid eligible player IDs")
        lineup = assign(roles)
        for i, r in enumerate(roles):
            pid = lineup.get(i)
            r["assigned"] = pid
            r["coverage"] = "名单内无独立人选"
            if pid:
                alternate = assign(roles, absent=pid)
                r["coverage"] = "可重新排齐" if len(alternate) == 11 else (
                    "缺此人再少一席" if len(alternate) < len(lineup) else "仍有其他空位")
            r["free"] = [p for p in r["eligible"] if p not in lineup.values()]
        plan["filled"] = len(lineup)
    comparisons = report["needs"]
    require(isinstance(comparisons, list), "needs must be a list")
    for need in comparisons:
        fields(need, "role finding decision")
        require(isinstance(need["plans"], list) and need["plans"] and
                all(n in names for n in need["plans"]), "Link need to a formation")
        options = need["options"]
        require(isinstance(options, list) and options, "Describe the internal alternative or search result")
        for option in options:
            fields(option, "name route fit limits fee wage status source")
    report["schema"] = 1
    return report


def main():
    p = argparse.ArgumentParser()
    p.add_argument("input", type=Path)
    p.add_argument("--project", required=True, type=Path)
    args = p.parse_args()
    report = assess(json.loads(args.input.read_text()))
    state = json.loads((args.project / "STATE.json").read_text())
    require((report["branch"], report["club"], report["day"]) ==
            (state.get("save_branch_key"), state.get("club"), state.get("game_date")),
            "Project club, branch or date differs; refresh first")
    report["career_root"] = state.get("root_save_branch_key") or report["branch"]
    folder = args.project / "reports" / "recruitment" / report["branch"]
    folder.mkdir(parents=True, exist_ok=True)
    target = folder / (report["day"] + ".json")
    with tempfile.NamedTemporaryFile(mode="w", dir=folder, delete=False) as f:
        json.dump(report, f, ensure_ascii=False, separators=(",", ":"))
    os.replace(f.name, target)
    for plan in report["plans"]:
        print(plan["name"], str(plan["filled"]) + "/11",
              "；".join(r["position"] + " " + r["coverage"] for r in plan["roles"] if r["coverage"] != "可重新排齐"))
    print(target)


if __name__ == "__main__":
    main()
