import json
import runpy
import sqlite3
import tempfile
import unittest
from contextlib import closing
from datetime import date
from pathlib import Path
from unittest.mock import patch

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

    def test_interview_preserves_feasible_board_expectations_before_any_invitation(
        self,
    ):
        # New offers can arrive mid-round, even without any outstanding interviews.
        for pending in ((), (9,)):
            text = relay.prompt(self.day, "main", interviews=pending)
            for word in (
                "拒信明示原因",
                "沿用董事会原目标",
                "不改预期",
                "all 和 tasks",
            ):
                self.assertIn(word, text)
        guide = (SKILL / "references/management-cycle.md").read_text()
        for word in ("比预期好", "只表达信心", "目标不可行", "明示原因", "固定评分"):
            self.assertIn(word, guide)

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
        self.assertEqual(
            r["due"], ["mentoring", "training", "set_pieces", "registration"]
        )
        self.assertEqual(r["dueItems"], [1, 2])
        self.assertEqual(r["nextDay"], "2035-01-16")
        self.assertEqual(r["undated"], [3])
        self.assertNotIn("私有文字", str(r))
        last.update(training="2035-02-01", mentoring="2035-01-14", set_pieces="bad")
        self.state["open_items"].append("[导师 2035-01-15] 导师离队")
        self.assertEqual(
            set(calendar(self.state, *self.scope)["due"]),
            {"training", "mentoring", "set_pieces", "registration"},
        )
        last["branch"] = "other"
        self.assertEqual(len(calendar(self.state, *self.scope)["due"]), 6)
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

    def test_registration_review_does_not_assume_accepted_or_overwrite_draft(self):
        self.state["open_items"] = [
            "【报名 2035-01-15】联赛核对私有甲",
            "[报名 2035-01-21] 杯赛",
            "[报名] 旧项",
            "【面试 2035-01-18】私有乙｜面试 2035-01-15",
        ]
        r = calendar(self.state, *self.scope)
        self.assertEqual(r["registrationItems"], [1, 3])
        self.assertEqual(r["interviewItems"], [])
        self.assertEqual(r["upcoming"]["#2"], "2035-01-21")
        self.assertNotIn("私有", str(r))
        self.assertIn("只读核对", r["hints"]["registration"])
        self.assertIn("已选不证明", r["hints"]["registration"])
        self.assertIn("同赛事必回", relay.prompt(self.day, "main"))
        self.assertIn("提交后仍不明立即报障停手", relay.prompt(self.day, "main"))
        self.state["club"] = "Unemployed"
        self.assertEqual(
            calendar(self.state, "main", "Unemployed", self.day)["registrationItems"],
            [],
        )

    def test_interview_reminder_only_passes_current_item_numbers_and_bounded_dates(
        self,
    ):
        with tempfile.TemporaryDirectory() as d:
            path = Path(d) / "STATE.json"
            with patch.object(relay, "PROJECT_STATE", path):
                self.assertEqual(relay.pending_interviews(self.day, "main"), ())
                self.state["open_items"] = [
                    "职员招聘面试",
                    "【面试 2035-01-22】私人甲和乙",
                    None,
                    " [面试]私人丙",
                ]
                path.write_text(json.dumps(self.state))
                self.assertFalse(relay.pending_interviews("2035-01-14", "main"))
                self.assertFalse(relay.pending_interviews(self.day, "other"))
                numbers = relay.pending_interviews(self.day, "main")
                self.assertEqual(numbers, (2, 4))
                text = relay.prompt(self.day, "main", interviews=numbers)
                self.assertNotIn("私人", text)
                self.assertIn("#2、#4", text)
                self.assertIn("首段推进最迟到 2035-01-18", text)
                self.assertIn("2035-01-22", text)
                normal = relay.prompt(self.day, "main")
                self.assertNotIn("首段推进", normal)
                for word in (
                    "interviewItems",
                    "interviewNextDay",
                    "实际选项",
                    "逐题",
                    "无业",
                    "聘约",
                ):
                    self.assertIn(word, normal)
                for data in ("bad", "[]", '{"open_items":null}'):
                    path.write_text(data)
                    self.assertFalse(relay.pending_interviews(self.day, "main"))
                path.unlink()
                path.symlink_to(Path(d) / "other")
                self.assertFalse(relay.pending_interviews(self.day, "main"))

    def test_split_legacy_interview_from_board_item_without_losing_board_date(self):
        self.state["open_items"] = [
            "【管理 2035-01-20】董事会/职员复核；面试(甲/乙)已答待回复",
            "【管理 2035-01-21】守门员教练招聘面试待回复",
        ]
        r = calendar(self.state, *self.scope)
        self.assertEqual(r["interviewItems"], [1])
        self.assertEqual(r["dueItems"], [1])
        self.assertEqual(r["upcoming"], {"#1": "2035-01-20", "#2": "2035-01-21"})
        self.assertNotIn("甲", str(r))
        with tempfile.TemporaryDirectory() as d:
            path = Path(d) / "STATE.json"
            path.write_text(json.dumps(self.state))
            with patch.object(relay, "PROJECT_STATE", path):
                self.assertEqual(relay.pending_interviews(self.day, "main"), (1,))

    def test_interviews_follow_each_club_by_actual_game_day(self):
        self.state["open_items"] = [
            "[引援 2035-01-15] 处理报价",
            "【面试 2035-01-22】私有甲｜面试 2035-01-12｜查聘约",
            "[面试 2035-01-22]私有乙 | 面试 2035-01-03 | 上查 2035-01-14 | 待回复",
            "【面试 2035-01-16】私有丙｜面试 2035-01-14｜上查 2035-01-15｜待回复",
            "【面试 2035-01-22】私有丁｜面试 2035-01-02｜上查 2035-01-11｜待回复",
        ]
        before = json.dumps(self.state)
        r = calendar(self.state, *self.scope)
        self.assertEqual(r["interviewItems"], [2, 5])
        self.assertEqual(r["dueItems"], [1, 2, 5])
        self.assertEqual(r["due"].count("interview"), 1)
        for word in (
            "邮件",
            "job_centre",
            "vacancies",
            "security",
            "缺行",
            "3 个游戏日",
        ):
            self.assertIn(word, r["hints"]["interview"])
        self.assertEqual(r["upcoming"], {"#3": "2035-01-17", "#4": "2035-01-16"})
        self.assertEqual(r["interviewNextDay"], "2035-01-16")
        self.assertEqual(r["nextDay"], "2035-01-16")
        self.assertNotIn("私有", str(r))
        self.assertEqual(json.dumps(self.state), before)
        # One outcome was confirmed. A late check of the other resets only its timer.
        self.state["open_items"] = [
            self.state["open_items"][2],
            "【面试 2035-01-22】私有丁｜面试 2035-01-02｜上查 2035-01-15｜待回复",
        ]
        r = calendar(self.state, *self.scope)
        self.assertEqual(r["interviewItems"], [])
        self.assertNotIn("interview", r["hints"])
        self.assertEqual(r["upcoming"], {"#1": "2035-01-17", "#2": "2035-01-18"})

    def test_legacy_and_invalid_interview_dates_require_immediate_review(self):
        self.state["open_items"] = [
            "【面试 2035-01-22】私有甲(01-02)、私有乙(01-03)面试已答待回复",
            "[面试]私有甲｜面试 2035-01-15",
            "【面试 2035-02-30】私有甲｜面试 2035-01-15",
            "【面试 01-22】私有甲｜面试 2035-01-15",
            "【面试 2035-01-22】私有甲｜面试 2035-01-16",
            "【面试 2035-01-22】私有甲｜面试 2035-01-14｜上查 2035-01-16",
            "【面试 2035-01-22】私有甲｜面试 2035-01-15｜上查 2035-01-14",
            "【面试 2035-01-22】私有甲｜面试 2035-01-15｜上查 待核",
            "【面试 2035-01-22】私有甲｜面试 2035-01-14｜上查 2035-01-14｜上查 2035-01-15",
            "【岗位 2035-01-15】预约职员面试",
        ]
        r = calendar(self.state, *self.scope)
        self.assertEqual(r["interviewItems"], list(range(1, 10)))
        self.assertEqual(r["dueItems"], r["interviewItems"])
        self.assertEqual(r["undated"], r["interviewItems"])
        self.assertIsNone(r["interviewNextDay"])
        self.assertNotIn("私有", str(r))

    def test_unemployed_only_tracks_interviews_and_honors_year_rollover(self):
        self.state.update(
            club="Unemployed",
            game_date="2034-12-31",
            open_items=[
                "[导师 2034-12-28] 旧队",
                "【面试 2035-01-05】私有甲｜面试 2034-12-30｜待回复",
                "[管理 2035-01-01] 旧队",
            ],
        )
        self.assertEqual(
            management["interview_schedule"](self.state, date(2034, 12, 31)),
            {2: date(2035, 1, 2)},
        )
        r = calendar(self.state, "main", "Unemployed", "2034-12-31")
        self.assertEqual(r["due"], [])
        self.assertEqual(r["nextDay"], "2035-01-02")
        self.state["game_date"] = "2035-01-02"
        r = calendar(self.state, "main", "Unemployed", "2035-01-02")
        self.assertEqual(r["due"], ["interview"])
        self.assertEqual(r["dueItems"], [2])
        self.assertIsNone(r["nextDay"])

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
