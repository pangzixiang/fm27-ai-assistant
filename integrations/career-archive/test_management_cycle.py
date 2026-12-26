import json
import runpy
import sqlite3
import tempfile
import unittest
from contextlib import closing
from pathlib import Path

import relay
from capability_audit import audit

SKILL = Path(__file__).resolve().parents[2] / "skills/fm27-career-project"
management = runpy.run_path(str(SKILL / "scripts/management.py"))
calendar = management["calendar"]


class Management(unittest.TestCase):
    def setUp(self):
        self.day = "2035-01-15"
        self.scope = ("main", "Roma", self.day)
        self.state = {"save_branch_key": "main", "club": "Roma", "game_date": self.day}

    def test_scope_and_relay(self):
        with tempfile.TemporaryDirectory() as root:
            path = Path(root) / "STATE.json"
            path.write_text(json.dumps(self.state))
            before = path.read_bytes()
            for scope in [
                ("other", "Roma", self.day),
                ("main", "B", self.day),
                ("main", "Roma", "2035-01-11"),
            ]:
                with self.assertRaises(ValueError):
                    management["read"](Path(root), *scope)
            result = management["read"](Path(root), *self.scope)
            self.assertEqual(set(result["due"]), set(management["PERIODS"]))
            self.assertEqual(path.read_bytes(), before)
        prompt = relay.prompt(self.day, "main")
        for word in (
            "management.py",
            "management-cycle.md",
            "mentoring",
            "management_checks",
        ):
            self.assertIn(word, prompt)
        self.assertTrue((SKILL / "references/management-cycle.md").is_file())

    def test_boundaries_rewind_and_open_items(self):
        last = {
            "club": "Roma",
            "branch": "main",
            "mentoring": "2035-01-01",
            "training": "2035-01-08",
            "squad": "2035-01-09",
            "set_pieces": "2034-12-16",
            "staff_board": "2034-12-17",
        }
        self.state.update(
            management_checks=last,
            open_items=[
                "[管理 2035-01-15] 复核",
                "【报名 2035-01-12】私有文字",
                "[导师 2035-02-30] 注意",
                "[引援 2035-01-21] 留意",
                "普通事项",
                None,
            ],
        )
        r = calendar(self.state, *self.scope)
        self.assertEqual(r["due"], ["mentoring", "training", "set_pieces"])
        self.assertEqual(r["dueItems"], [1, 2])
        self.assertEqual(r["nextDay"], "2035-01-16")
        self.assertEqual(r["undated"], [3])
        self.assertNotIn("私有文字", str(r))
        last.update(training="2035-02-01", mentoring="2035-01-14", set_pieces="bad")
        self.state["open_items"].append("[导师 2035-01-15] 导师离队")
        self.assertEqual(
            set(calendar(self.state, *self.scope)["due"]),
            {"training", "mentoring", "set_pieces"},
        )
        last["branch"] = "other"
        self.assertEqual(len(calendar(self.state, *self.scope)["due"]), 5)
        self.state["club"] = "Unemployed"
        self.assertFalse(calendar(self.state, "main", "Unemployed", self.day)["due"])

    def test_hints_only_for_due_checks_and_early_mentor_review(self):
        checks = {"club": "Roma", "branch": "main"}
        checks.update(dict.fromkeys(management["PERIODS"], self.day))
        self.state["management_checks"] = checks
        self.assertEqual(calendar(self.state, *self.scope)["hints"], {})
        self.state["open_items"] = ["[导师 2035-01-15] 复查人员"]
        hints = calendar(self.state, *self.scope)["hints"]
        self.assertEqual(set(hints), {"mentoring"})
        self.assertIn("sub_operation=create", hints["mentoring"])
        del checks["training"], checks["set_pieces"]
        hints = calendar(self.state, *self.scope)["hints"]
        self.assertIn("coach_assignments", hints["training"])
        self.assertIn("set_piece_takers", hints["set_pieces"])
        self.assertIn("penalties", hints["set_pieces"])

    def test_counts_only_paired_calls_and_separates_batch_steps(self):
        catalog = [
            {"name": name, "inputSchema": {"properties": props}}
            for name, props in [
                (
                    "get_training",
                    {
                        "section": {
                            "enum": ["overview", "mentoring"],
                            "default": "overview",
                        }
                    },
                ),
                ("propose_batch", {}),
                (
                    "propose_tactic_change",
                    {"operation": {"enum": ["batch", "set_role"]}},
                ),
                (
                    "propose_training_change",
                    {"operation": {"enum": ["mentoring", "coach"]}},
                ),
            ]
        ]
        db = self.enterContext(closing(sqlite3.connect(":memory:")))
        db.execute(
            "CREATE TABLE messages(id INTEGER PRIMARY KEY, session_id, role, tool_name,tool_call_id,tool_calls,active)"
        )

        def add(key, name, args, session="a", wrapped=False):
            name = "mcp__fm27__" + name
            fn = {"name": name, "arguments": args}
            if wrapped:
                fn = {"name": "tool_call", "arguments": json.dumps({"calls": [fn]})}
            db.execute(
                "INSERT INTO messages VALUES(NULL,'a','assistant', NULL,NULL,?,1)",
                (json.dumps([{"id": key, "function": fn}]),),
            )
            db.execute(
                "INSERT INTO messages VALUES(NULL,?,'tool',?,?,NULL,1)",
                (session, name, key),
            )

        add("a", "get_training", {}, wrapped=True)
        add("b", "get_training", {"section": "mentoring"}, "b")
        add(
            "c",
            "propose_batch",
            {
                "items": [
                    {
                        "tool": "propose_training_change",
                        "arguments": {"operation": "mentoring", "title": "private"},
                    },
                    {
                        "tool": "propose_tactic_change",
                        "arguments": {
                            "operation": "batch",
                            "changes": [{"operation": "set_role"}],
                        },
                    },
                ]
            },
        )
        db.execute("pragma query_only=1")
        r = audit(db, catalog)
        self.assertNotIn("private", str(r))
        self.assertEqual(r["skipped"], {"unpaired": 1})
        t = r["tools"]
        self.assertEqual(t["get_training"]["section"], {"overview": 1, "mentoring": 0})
        self.assertEqual(t["propose_training_change"]["calls"], 0)
        self.assertEqual(t["propose_training_change"]["steps"], 1)
        self.assertEqual(
            t["propose_tactic_change"]["operation"], {"batch": 1, "set_role": 1}
        )
        self.assertFalse(
            audit(db, catalog, r["through"])["tools"]["get_training"]["calls"]
        )
