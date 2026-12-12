import json
import sqlite3
import tempfile
import unittest
from pathlib import Path

from archive import connect, enroll, initialize
from import_hermes import tool_rows
from reference.views import render


class BoardEnrollmentTest(unittest.TestCase):
    def test_hiring_letter_and_save_before_workspace_enrolls_club(self):
        with tempfile.TemporaryDirectory() as tmp:
            src, archive = Path(tmp) / "source.db", Path(tmp) / "career.db"
            initialize(archive)
            with sqlite3.connect(src) as source, connect(archive) as db:
                source.execute("CREATE TABLE messages(id INTEGER PRIMARY KEY, session_id,role,tool_name,tool_call_id,timestamp,content,tool_calls)")
                def receipt(name, evidence, callid=""):
                    source.execute("INSERT INTO messages VALUES(NULL,'s','tool',?,?,1,?,NULL)",
                                   ("mcp__fm27__" + name, callid, json.dumps(evidence, ensure_ascii=False)))
                def flow(branch, club):
                    return dict(saveBranchKey=branch, clubName=club, isLoaded=True, isDuringMatch=False,
                                currentDate="2030-12-05")
                receipt("get_game_flow_state", {"data": flow("career-fm-aaa", "无业")})
                for club in ("甲", "乙"):
                    receipt("get_inbox", {"data": dict(subject=club + "联系主帅", messageId=club,
                        body="合同 可行动目标 " + club + "队预算 不容有失 5年计划 当前赛季 2031/32 保级 承诺 暂无")})
                receipt("get_game_flow_state", {"data": flow("career-fm-bbb", "乙")})
                args = [{"id": "save", "function": {"name": "mcp__fm27__manage_save_game", "arguments": {"operation": "save"}}}]
                source.execute("INSERT INTO messages VALUES(NULL,'s','assistant',NULL,NULL,1,NULL,?)", (json.dumps(args),))
                receipt("manage_save_game", {"status": "Applied", "flowState": flow("career-fm-bbb", "乙")}, "save")
                # Hermes can compact into a new session between reading an offer and starting the job.
                source.execute("UPDATE messages SET session_id='new' WHERE id>=4")
                source.commit()
                enroll(db, "career-fm-aaa", "无业")
                tool_rows(db, src, 0)
                self.assertFalse(db.execute("SELECT 1 FROM packets WHERE kind='expectations'").fetchone())
                enroll(db, "career-fm-bbb", "乙")
                for _ in range(2):
                    tool_rows(db, src, 0)
                self.assertEqual([("checkpoint", 1), ("expectations", 1)], [tuple(x) for x in db.execute(
                    "SELECT kind,count(*) FROM packets GROUP BY kind ORDER BY kind")])
                html = render(db, {"view": "confidence", "club": "乙", "season": "2030/31"})
                self.assertIn("乙队预算", html)
                self.assertNotIn("甲队预算", html)
                self.assertNotIn("乙队预算", render(db, {"view": "confidence", "club": "乙", "season": "2029/30"}))
