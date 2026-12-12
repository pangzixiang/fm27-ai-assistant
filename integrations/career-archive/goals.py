"""Synchronize owner edits to the career project's GOALS.md at the archive import interval."""

import hashlib
import os
import tempfile
from pathlib import Path

LIMIT = 32768


def revision(text):
    return hashlib.sha256(text.encode()).hexdigest()


def current(db):
    return db.execute("SELECT value FROM meta WHERE name='career_goals'").fetchone()


def recent(db):
    return db.execute("SELECT * FROM goal_edits ORDER BY id DESC LIMIT 1").fetchone()


def submit(db, base, text):
    text = text.replace("\r\n", "\n").replace("\r", "\n")
    if not text.strip() or len(text.encode()) > LIMIT or "\x00" in text:
        raise ValueError("目标不能为空，最多可保存 32 KiB 文本。")
    db.execute("BEGIN IMMEDIATE")
    row = current(db)
    if not row or revision(row[0]) != base:
        raise RuntimeError("目标已更新，请按最新内容重新编辑。")
    pending = recent(db)
    if pending and pending["status"] == "pending":
        if pending["base"] == base and pending["content"] == text:
            return
        raise RuntimeError("上一笔修改正在同步，请稍后再编辑。")
    if row[0] != text:
        db.execute(
            "INSERT INTO goal_edits(base,content,status) VALUES(?,?,'pending')",
            (base, text),
        )


def sync(db, workspace):
    path = workspace / "GOALS.md"
    if not path.is_file():
        db.execute("DELETE FROM meta WHERE name='career_goals'")
        return
    text = path.read_text(encoding="utf-8")
    edit = recent(db)
    if edit and edit["status"] == "pending":
        if text == edit["content"]:
            status = "applied"
        elif revision(text) != edit["base"]:
            status = "conflict"
        else:
            with tempfile.NamedTemporaryFile(
                dir=workspace, prefix=".career-goals-", delete=False
            ) as tmp:
                stage = Path(tmp.name)
                try:
                    os.fchmod(tmp.fileno(), path.stat().st_mode & 0o777)
                    tmp.write(edit["content"].encode())
                    tmp.flush()
                    os.fsync(tmp.fileno())
                    text = path.read_text(encoding="utf-8")
                    if revision(text) == edit["base"]:
                        os.replace(stage, path)
                        text = path.read_text(encoding="utf-8")
                    status = "applied" if text == edit["content"] else "conflict"
                finally:
                    stage.unlink(missing_ok=True)
        db.execute("UPDATE goal_edits SET status=? WHERE id=?", (status, edit["id"]))
    db.execute(
        "INSERT INTO meta VALUES('career_goals',?) ON CONFLICT(name) DO UPDATE SET value=excluded.value WHERE meta.value<>excluded.value",
        (text,),
    )
