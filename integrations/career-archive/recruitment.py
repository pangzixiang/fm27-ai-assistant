"""Import the assessed career report for the selected branch and date."""
import datetime as dt
import json
import re


def texts(obj, keys):
    return isinstance(obj, dict) and all(isinstance(obj.get(k), str) for k in keys.split())


def valid(report):
    if not texts(report, "branch club day coverage") or report.get("schema") != 1:
        return False
    people, plans, needs = (report.get(k) for k in ("people", "plans", "needs"))
    if not isinstance(people, dict) or not all(texts(v, "name evidence") for v in people.values()):
        return False
    if not isinstance(plans, list) or not plans or not isinstance(needs, list):
        return False
    for plan in plans:
        if not texts(plan, "name ip oop source") or not isinstance(plan.get("filled"), int):
            return False
        roles = plan.get("roles")
        if not isinstance(roles, list) or len(roles) != 11:
            return False
        for r in roles:
            if not texts(r, "position ip oop coverage"):
                return False
            for k in ("eligible", "free"):
                if not isinstance(r.get(k), list) or not all(isinstance(p, str) and p in people for p in r[k]):
                    return False
            if r.get("assigned") is not None and r["assigned"] not in r["eligible"]:
                return False
    for n in needs:
        if not texts(n, "role finding decision") or not isinstance(n.get("plans"), list):
            return False
        if not all(isinstance(v, str) for v in n["plans"]) or not isinstance(n.get("options"), list):
            return False
        if not all(texts(o, "name route fit limits fee wage status source") for o in n["options"]):
            return False
    return True


def sync(db, workspace, state):
    retired = state.get("club") == "Unemployed"
    branch = state.get("save_branch_key_previous" if retired else "save_branch_key")
    club = state.get("last_club" if retired else "club")
    cutoff = str(state.get("game_date") or "")
    report = None
    root = workspace / "reports" / "recruitment"
    same_career = state.get("root_save_branch_key")
    if isinstance(branch, str) and re.fullmatch(r"[a-zA-Z0-9_-]{1,180}", branch):
        paths = (root / branch).glob("????-??-??.json")
    elif retired and club and same_career:
        paths = root.glob("*/????-??-??.json")
    else:
        paths = ()
    for path in sorted(paths, key=lambda p: (p.stem, p.parent.name), reverse=True):
        if path.stem > cutoff:
            continue
        try:
            dt.date.fromisoformat(path.stem)
            if path.stat().st_size > 512 * 1024:
                continue
            item = json.loads(path.read_text())
            if not valid(item) or (item["branch"], item["club"], item["day"]) != (path.parent.name, club, path.stem):
                continue
            if not branch and item.get("career_root") != same_career:
                continue
            report = dict(item, historical=retired)
            break
        except (ValueError, OSError, RecursionError):
            continue
    db.execute("INSERT INTO meta(name,value) VALUES('squad_review',?) ON CONFLICT(name) DO UPDATE SET value=excluded.value",
               (json.dumps(report, ensure_ascii=False),))


def current(db):
    row = db.execute("SELECT value FROM meta WHERE name='squad_review'").fetchone()
    return json.loads(row[0]) if row else None
