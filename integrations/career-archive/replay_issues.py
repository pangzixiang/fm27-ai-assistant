"""Compare dispatcher decisions on a fixed range of terminal admissions, without contacting FM27."""

import argparse
import json
import os
import re
from collections import Counter
from itertools import pairwise

from dispatch_issues import PREFIX, missing, report_receipts, round_messages
from dispatch_proof import ledger, require, scoped_request, unpack


def single_pair(call, result):
    """Only perturb adjacent, uniquely paired calls. Skip batches and pruned replies."""
    if call["role"] != "assistant" or result["role"] != "tool":
        return None
    try:
        items = json.loads(call["tool_calls"] or "[]")
        if not isinstance(items, list) or len(items) != 1:
            return None
        item = items[0]
        fn = item["function"]
        if (
            item["id"] is None
            or item["id"] != result["tool_call_id"]
            or fn["name"] != result["tool_name"]
            or not fn["name"].startswith(PREFIX)
        ):
            return None
        args = fn["arguments"]
        if isinstance(args, str):
            args = json.loads(args)
        value = unpack(result["content"])
        if isinstance(args, dict) and isinstance(value, dict):
            return fn["name"][len(PREFIX) :], args, value
    except (ValueError, TypeError, KeyError, AttributeError, IndexError):
        return None


def lookup_probes(messages, job, *, audit_writes=False):
    """Measure sensitivity to lookup syntax, extra polling and missing evidence.

    Change one lookup in a private copy at a time. An empty result only means
    missing() would file no ticket. It is never proof that a write succeeded.
    """
    request, branch = job["request_id"], job["branch"]
    if not branch or not re.fullmatch(r"fm27-site-[a-f0-9]{32}", request or ""):
        return
    scope = request.removeprefix("fm27-site-")
    used = Counter(r["tool_call_id"] for r in messages if r["role"] == "tool")

    def decisions(rows):
        problems = missing(rows, request=request, branch=branch)
        return [msg for msg, _ in problems.values()]

    def by_request(i, query, key):
        call = messages[i]
        items = json.loads(call["tool_calls"])
        params = dict(query, request_id=key)
        del params["proposal_id"]
        fn = items[0]["function"]
        fn["arguments"] = (
            json.dumps(params) if isinstance(fn["arguments"], str) else params
        )
        changed = dict(call, tool_calls=json.dumps(items))
        return decisions(messages[:i] + [changed] + messages[i + 1 :])

    for i in range(2, len(messages) - 1):
        call, receipt = messages[i : i + 2]
        if (
            receipt["role"] != "tool"
            or receipt["tool_name"] != PREFIX + "check_proposal"
        ):
            continue
        check = single_pair(call, receipt)
        start = single_pair(messages[i - 2], messages[i - 1])
        if not start or not check:
            continue
        name, args, initial = start
        _, query, final = check
        rid = scoped_request(scope, args)
        pid = query.get("proposal_id")
        timing = final.get("timing")
        if not (
            re.fullmatch(r"propose_[a-z0-9_]{1,63}", name)
            and initial.get("status") == "Processing"
            and initial.get("ok") is True
            and final.get("status") == "Unverified"
            and final.get("ok") is False
            and query.keys() <= {"proposal_id", "timeout_seconds"}
            and isinstance(pid, str)
            and re.fullmatch(r"[a-f0-9]{10}", pid)
            and isinstance(timing, dict)
            and timing.get("name") == name
            and initial.get("proposalId")
            == final.get("proposalId")
            == timing.get("proposalId")
            == pid
            and rid
            and initial.get("requestId") == final.get("requestId") == rid
            and initial.get("saveBranchKey") == final.get("saveBranchKey") == branch
            and used[receipt["tool_call_id"]]
            == used[messages[i - 1]["tool_call_id"]]
            == 1
        ):
            continue

        # A further poll observes the original Processing payload. Never use
        # an existing tool_call_id or copy the write itself.
        cid = f"replay-poll-{receipt['id']}"
        require(cid not in used, "模拟查询编号与原回执重复。")
        items = json.loads(call["tool_calls"])
        items[0]["id"] = cid
        poll = dict(call, id=-2, tool_calls=json.dumps(items), content="")
        waiting = dict(
            receipt, id=-1, tool_call_id=cid, content=messages[i - 1]["content"]
        )
        removed = messages[: i + 1] + messages[i + 2 :]
        probe = {
            "message": receipt["id"],
            "tool": name,
            "short_request": by_request(i, query, rid[len(scope) + 1 :]),
            "full_request": by_request(i, query, rid),
            "extra_poll": decisions(messages[:i] + [poll, waiting] + messages[i:]),
            "missing_reply": decisions(removed),
        }
        if audit_writes:
            probe["missing_reply_review"] = write_review(removed, job)
        yield probe


def write_review(messages, job):
    from dispatch_proof import Blocked
    from dispatch_writes import verify_completed_writes

    try:
        verify_completed_writes(
            messages,
            job["request_id"],
            job["branch"],
            job.get("next_branch") or job["branch"],
        )
    except Blocked as exc:
        return str(exc)


def replay(db, chat, job, *, probe_lookups=False, audit_writes=False):
    admission = db.execute(
        """SELECT * FROM session_admissions
           WHERE target_session_id=? AND admission_id=? AND request_id=?
             AND generation=? AND status='terminal'""",
        (chat, job["admission_id"], job["request_id"], job["generation"]),
    ).fetchone()
    require(admission, f"第 {job['id']} 轮未找到匹配的已结束准入。")
    messages = list(round_messages(db, admission))
    versions = set()
    tools = 0
    for row in messages:
        if row["role"] != "tool":
            continue
        tools += 1
        if row["tool_name"] != PREFIX + "get_status":
            continue
        try:
            version = unpack(row["content"]).get("gameVersion")
        except (ValueError, TypeError, AttributeError, IndexError):
            continue
        if isinstance(version, str) and version:
            versions.add(version)
    problems = missing(messages, request=job["request_id"], branch=job["branch"])
    # Keep the original admission separate from a later player-led continuation.
    summary = {
        "job": job["id"],
        "seq": admission["seq"],
        "outcome": admission["outcome"],
        "versions": sorted(versions),
        "tools": tools,
        "issue_events": job["issues"],
        "reported": Counter(kind for kind, _ in report_receipts(db, admission)),
        "missing": [[msg, *key[:3]] for key, (msg, _) in problems.items()],
    }
    if audit_writes and admission["outcome"] == "completed":
        from dispatch_receipts import is_direct_write

        summary["write_review"] = write_review(messages, job)
        summary["last_save_message"] = None
        summary["last_write_message"] = None
        for call, reply in pairwise(messages):
            pair = single_pair(call, reply)
            if not pair:
                continue
            name, args, _ = pair
            if name == "manage_save_game" and args.get("operation") == "save":
                summary["last_save_message"] = reply["id"]
            elif (
                name.startswith("propose_")
                or is_direct_write(name, args)
                or name in ("confirm_proposal", "cancel_proposal")
            ):
                summary["last_write_message"] = reply["id"]
    if probe_lookups:
        summary["lookup_probes"] = list(
            lookup_probes(messages, job, audit_writes=audit_writes)
        )
    return summary


def main():
    import psycopg
    from psycopg.rows import dict_row

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("first", type=int)
    parser.add_argument("last", type=int)
    parser.add_argument(
        "--probe-lookups",
        action="store_true",
        help="Also replay isolated in-memory variants of paired Processing to Unverified lookups.",
    )
    parser.add_argument(
        "--audit-writes",
        action="store_true",
        help="Check write receipts before handoff, separately from automatic bug reports.",
    )
    parser.add_argument(
        "--include-blocked",
        action="store_true",
        help="Also audit the final blocked job if its original admission has ended.",
    )
    args = parser.parse_args()
    if args.include_blocked and not args.audit_writes:
        parser.error("--include-blocked requires --audit-writes")
    if not 1 <= args.first <= args.last:
        parser.error("expected 1 <= first <= last")
    with psycopg.connect(row_factory=dict_row, connect_timeout=6) as conn:
        conn.read_only = True
        jobs = conn.execute(
            """SELECT j.id,j.admission_id,j.request_id,j.generation,j.branch,
                      (SELECT branch FROM dispatch_jobs WHERE id > j.id ORDER BY id LIMIT 1) AS next_branch,
                      count(e.id) AS issues
               FROM dispatch_jobs j LEFT JOIN dispatch_events e
                    ON e.job=j.id AND e.kind='issue'
               WHERE j.id BETWEEN %s AND %s
                 AND (j.phase IN ('finished','done') OR (j.phase='blocked' AND j.id=%s))
               GROUP BY j.id ORDER BY j.id""",
            (args.first, args.last, args.last if args.include_blocked else None),
        ).fetchall()
    require(len(jobs) == args.last - args.first + 1, "范围内有缺失或未结束的轮次。")
    with ledger() as db:
        for job in jobs:
            row = replay(
                db,
                os.environ["FM27_CHAT"],
                job,
                probe_lookups=args.probe_lookups,
                audit_writes=args.audit_writes,
            )
            print(json.dumps(row, ensure_ascii=False))


if __name__ == "__main__":
    main()
