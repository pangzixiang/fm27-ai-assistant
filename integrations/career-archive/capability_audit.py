"""Compare the deployed FM27 tools/list with paired Hermes calls. Read-only, no game actions."""

import argparse
import json
import sqlite3
from collections import Counter
from contextlib import closing
from pathlib import Path

PREFIX = "mcp__fm27__"
DIMENSIONS = (
    "section",
    "operation",
    "sub_operation",
    "mode",
    "action",
    "scope",
    "target",
    "entity",
    "filter",
    "op_action",
    "bid_type",
    "view",
)


def routes(name, args):
    """Count requests inside proposals, including unexecuted batch steps, separately."""
    yield name, args, False
    if name == "propose_batch":
        for item in args.get("items") or []:
            if not isinstance(item, dict):
                continue
            op = item.get("tool")
            if (
                isinstance(op, str)
                and isinstance(item.get("arguments"), dict)
                and op != name
            ):
                for tool, data, _ in routes(op.removeprefix(PREFIX), item["arguments"]):
                    yield tool, data, True
    if name == "propose_tactic_change" and args.get("operation") == "batch":
        for entry in args.get("changes") or []:
            if isinstance(entry, dict):
                yield name, entry, True


def audit(db, tools, start=0):
    catalog = {t["name"]: t["inputSchema"].get("properties", {}) for t in tools}
    pending, stats = {}, {}
    for name, fields in catalog.items():
        stats[name] = {
            "calls": 0,
            "steps": 0,
            **{
                k: dict.fromkeys(fields[k]["enum"], 0)
                for k in DIMENSIONS
                if k in fields and fields[k].get("enum")
            },
        }
    skipped = Counter()
    high = db.execute("SELECT coalesce(max(id),0) FROM messages").fetchone()[0]
    for mid, session, role, name, cid, calls in db.execute(
        """SELECT id,session_id,role,tool_name,tool_call_id,tool_calls
           FROM messages WHERE active=1 AND id>? AND id<=? AND
           ((role='tool' AND tool_name GLOB 'mcp__fm27__*') OR
            (role='assistant' AND tool_calls GLOB '*mcp__fm27__*'))
           ORDER BY id""",
        (start, high),
    ):
        if role == "assistant":
            try:
                for call in json.loads(calls):
                    fn = call["function"]
                    if (
                        fn["name"].startswith(PREFIX) or fn["name"] == "tool_call"
                    ) and call.get("id"):
                        args = fn["arguments"]
                        if isinstance(args, str):
                            args = json.loads(args)
                        if isinstance(args, dict):
                            if fn["name"] == "tool_call":
                                batch = args.get("calls")
                                if not isinstance(batch, list) or len(batch) != 1:
                                    continue
                                fn = batch[0]
                                args = fn.get("arguments")
                            if fn["name"].startswith(PREFIX) and isinstance(args, dict):
                                pending[session, call["id"]] = (fn["name"], args)
            except (ValueError, KeyError, TypeError, AttributeError):
                skipped["malformed"] += 1
            continue
        pair = pending.pop((session, cid), None)
        if not pair or name != pair[0]:
            skipped["unpaired"] += 1
            continue
        for tool, args, nested in routes(name.removeprefix(PREFIX), pair[1]):
            if tool not in stats:
                skipped["outsideCatalog"] += 1
                continue
            row = stats[tool]
            row["steps" if nested else "calls"] += 1
            for k in DIMENSIONS:
                if k not in row:
                    continue
                if k == "view" and args.get("section") != "job_centre":
                    continue
                if (
                    k == "scope"
                    and tool == "control_match_flow"
                    and args.get("action") != "reset_tweaks"
                ):
                    continue
                if (
                    k == "scope"
                    and tool == "get_tactics"
                    and args.get("section") != "instructions"
                ):
                    continue
                if (
                    k == "filter"
                    and tool == "get_inbox"
                    and args.get("mode", "list") != "list"
                ):
                    continue
                val = args.get(k, catalog[tool][k].get("default"))
                if isinstance(val, str) and val in row[k]:
                    row[k][val] += 1
    return {
        "after": start,
        "through": high,
        "skipped": dict(skipped),
        "unanswered": len(pending),
        "tools": stats,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("db", type=Path)
    parser.add_argument(
        "manifest", type=Path, help="JSON tools/list result or tools array"
    )
    parser.add_argument("--after", type=int, default=0)
    args = parser.parse_args()
    tools = json.loads(args.manifest.read_text())
    if isinstance(tools, dict):
        tools = tools["tools"]
    with closing(
        sqlite3.connect(args.db.resolve().as_uri() + "?mode=ro", uri=True)
    ) as db:
        db.execute("PRAGMA query_only=1")
        db.execute("BEGIN")
        print(json.dumps(audit(db, tools, args.after), ensure_ascii=False))


if __name__ == "__main__":
    main()
