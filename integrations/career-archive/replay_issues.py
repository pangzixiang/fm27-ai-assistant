"""Compare dispatcher decisions on a fixed range of closed jobs, without contacting FM27."""

import argparse
import json
import os
from collections import Counter

from dispatch_issues import PREFIX, missing, report_receipts, round_messages
from dispatch_proof import ledger, require, unpack


def replay(db, chat, job):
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
    return {
        "job": job["id"],
        "seq": admission["seq"],
        "outcome": admission["outcome"],
        "versions": sorted(versions),
        "tools": tools,
        "issue_events": job["issues"],
        "reported": Counter(kind for kind, _ in report_receipts(db, admission)),
        "missing": [[msg, *key[:3]] for key, (msg, _) in problems.items()],
    }


def main():
    import psycopg
    from psycopg.rows import dict_row

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("first", type=int)
    parser.add_argument("last", type=int)
    args = parser.parse_args()
    if not 1 <= args.first <= args.last:
        parser.error("expected 1 <= first <= last")
    with psycopg.connect(row_factory=dict_row, connect_timeout=6) as conn:
        conn.read_only = True
        jobs = conn.execute(
            """SELECT j.id,j.admission_id,j.request_id,j.generation,j.branch,
                      count(e.id) AS issues
               FROM dispatch_jobs j LEFT JOIN dispatch_events e
                    ON e.job=j.id AND e.kind='issue'
               WHERE j.id BETWEEN %s AND %s AND j.phase IN ('finished','done')
               GROUP BY j.id ORDER BY j.id""",
            (args.first, args.last),
        ).fetchall()
    require(len(jobs) == args.last - args.first + 1, "范围内有缺失或未结束的轮次。")
    with ledger() as db:
        for job in jobs:
            print(
                json.dumps(replay(db, os.environ["FM27_CHAT"], job), ensure_ascii=False)
            )


if __name__ == "__main__":
    main()
