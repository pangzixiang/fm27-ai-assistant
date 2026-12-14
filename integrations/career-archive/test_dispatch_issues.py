import json
import sqlite3
import unittest
from unittest.mock import patch

from dispatch_issues import PREFIX, file_missing, missing, round_messages


class Reports(unittest.TestCase):
    def test_receipts_are_filtered_after_maintenance(self):
        from dispatch_issues import active_notices

        with patch("dispatch_issues.MCP") as mcp:
            mcp.return_value.read.return_value = {
                "ok": True,
                "issueFilter": "active",
                "recentIssues": [
                    {"issueId": "1111111111", "saveBranchKey": "main"},
                    {"issueId": "2222222222", "saveBranchKey": "other"},
                ],
            }
            self.assertEqual(
                active_notices(
                    "test",
                    "main",
                    ["1111111111", "2222222222", "3333333333", "pending"],
                ),
                ["1111111111", "pending"],
            )

    def setUp(self):
        self.messages = []

    def call(self, tool, args, result, text=""):
        name = PREFIX + tool
        index = len(self.messages)
        fn = {"name": name, "arguments": json.dumps(args)}
        self.messages.extend(
            [
                {
                    "id": index,
                    "role": "assistant",
                    "tool_calls": json.dumps([{"id": index, "function": fn}]),
                    "content": text,
                },
                {
                    "id": index + 1,
                    "role": "tool",
                    "tool_name": name,
                    "tool_call_id": index,
                    "content": json.dumps({"result": json.dumps(result)}),
                },
            ]
        )

    def test_renewal_transfer_lock_requires_an_explicit_unsubmitted_verified_step(self):
        args = {"operation": "start_renewal"}
        reason = (
            "FM27 did not expose an enabled renewal action in the requested player's verified menu for "
            "'Player' on 2033-05-29 (CanContinue). FM27 shows an agreed future transfer for this player. "
            "Check the transfer page for the destination and move date."
        )
        step = {"submittedToGame": False, "status": "Failed", "message": reason}
        failed = {
            "proposalId": "p",
            "status": "Failed",
            "totalSteps": 1,
            "completedSteps": 0,
            "firstFailedStep": 1,
            "steps": [step],
        }
        self.call(
            "propose_contract_offer", args, {"status": "Unverified", "proposalId": "p"}
        )
        self.call("check_proposal", {}, failed)
        self.assertFalse(missing(self.messages))
        self.messages.clear()
        previous = {**failed, "timing": {"name": "propose_contract_offer"}}
        self.call("check_proposal", {"proposal_id": "p"}, previous)
        self.assertFalse(missing(self.messages))
        self.call("check_proposal", {"proposal_id": "p"}, failed)
        self.assertTrue(missing(self.messages))
        for bad in (
            {"completedSteps": 1},
            {"steps": []},
            {"steps": [step, step]},
            {"steps": [dict(step, submittedToGame=True)]},
            {"steps": [dict(step, submittedToGame=None)]},
            {"steps": [dict(step, message="Unverified future transfer")]},
            {
                "steps": [
                    dict(
                        step,
                        message=reason.replace(
                            "requested player's verified", "visible profile"
                        ),
                    )
                ]
            },
            {"status": "UnknownOutcome"},
        ):
            self.messages.clear()
            self.call("propose_contract_offer", args, {**failed, **bad})
            self.assertTrue(missing(self.messages), bad)
        self.messages.clear()
        self.call("propose_contract_offer", {"operation": "ask_agent"}, failed)
        self.assertTrue(missing(self.messages))
        self.messages.clear()
        self.call(
            "propose_contract_offer",
            args,
            failed,
            "【工具故障】propose_contract_offer unexpected dialog",
        )
        self.assertTrue(missing(self.messages))

    def test_scout_abbreviation_only_clears_after_verified_read_of_same_player(self):
        tool = "manage_shortlist_and_scouting"
        args = {
            "operation": "get_scout_report",
            "player_id": 42,
            "player_name": "Smith",
        }
        failed = {
            "status": "Failed",
            "submitted": False,
            "message": "Could not verify this profile. Provide the permanent player_id and exact name.",
        }
        full = {**args, "player_name": "John Smith"}
        ok = {
            "ok": True,
            "status": "Applied",
            "submitted": False,
            "details": {"id": 42, "name": "John Smith"},
        }
        self.call(tool, args, failed)
        self.call(tool, full, {**ok, "details": {"id": 43, "name": "John Smith"}})
        self.assertTrue(missing(self.messages))
        self.call(tool, full, ok)
        self.assertFalse(missing(self.messages))
        for fields in (
            {"operation": "scout_player"},
            {"player_id": 41},
            {"player_name": "John Smith"},
            {"player_name": "Other"},
        ):
            self.messages.clear()
            self.call(tool, {**args, **fields}, failed)
            self.call(tool, full, ok)
            self.assertTrue(missing(self.messages))
        self.messages.clear()
        self.call(tool, args, {**failed, "submitted": True})
        self.call(tool, full, ok)
        self.assertTrue(missing(self.messages))

    def test_five_independent_problems_and_partial_reports(self):
        self.call(
            "get_set_pieces_and_roles",
            {"section": "routines"},
            {
                "ok": True,
                "data": {
                    "routines": [{"kind": "corner", "duties": [{}], "aimChoices": []}]
                },
            },
        )
        self.call(
            "propose_tactic_change",
            {"operation": "set_starter"},
            {"status": "Applied"},
            "一处失误：player_id 不是想选的人",
        )
        self.call(
            "get_inbox",
            {},
            {"data": {"body": "已回应 你亲自出席了新闻发布会。", "isUnread": True}},
        )
        self.call(
            "propose_club_management",
            {"operation": "hold_team_meeting"},
            {"status": "Failed"},
        )
        self.call(
            "propose_set_pieces_and_roles",
            {"operation": "move"},
            {"error": "MCP call failed: TimeoutError: 60s"},
        )
        self.call(
            "report_issue",
            {"title": "hold_team_meeting"},
            {"ok": False, "status": "Busy"},
        )
        self.assertEqual(len(missing(self.messages)), 5)
        self.call(
            "report_issue",
            {"title": "hold_team_meeting"},
            {"ok": True, "issueId": "123456789a"},
        )
        self.call(
            "report_issue",
            {
                "title": "aimChoices 和 set_starter",
                "description": "propose_set_pieces_and_roles 不可设落点",
            },
            {"ok": True, "issueId": "123456789b"},
        )
        self.assertEqual(
            {k[0] for k in missing(self.messages)},
            {"get_inbox", "propose_set_pieces_and_roles"},
        )

    def test_failed_ticket_without_structured_failure_can_be_recovered(self):
        self.call("get_tactics", {}, {"ok": True})
        args = {
            "title": "角色空缺",
            "tool_name": "get_tactics",
            "description": "选定槽为空",
        }
        self.call("report_issue", args, {"ok": False, "status": "Busy"})
        self.assertEqual(
            list(missing(self.messages)), [("get_tactics", "", "上报未获回执")]
        )
        self.call("report_issue", args, {"ok": True, "issueId": "012345abcd"})
        self.assertFalse(missing(self.messages))

    def test_normal_rejections_waits_and_successful_recheck_do_not_create_tickets(self):
        for status in (
            "Busy",
            "Rejected",
            "PendingInGame",
            "Stale",
            "Processing",
            "NotReady",
            "Unverified",
            "Applied",
        ):
            self.call("check_proposal", {}, {"proposalId": "1", "status": status})
        self.call("wait_for_match_event", {}, {"timedOut": True})
        self.call(
            "get_set_pieces_and_roles",
            {"section": "routines"},
            {
                "data": {
                    "routines": [
                        {
                            "kind": "corner",
                            "duties": [{}],
                            "aimChoices": [],
                            "aimUnavailableReason": "defence",
                        }
                    ]
                }
            },
        )
        self.assertFalse(missing(self.messages))

    def test_chat_only_notice_must_match_a_tool_in_this_turn(self):
        self.call(
            "get_tactics",
            {},
            {"ok": True},
            "【工具故障】get_tactics 角色缺失\n【工具故障】get_inbox 缺字段",
        )
        self.assertEqual(
            list(missing(self.messages)), [("get_tactics", "", "助教报告工具异常")]
        )

    def test_confine_to_active_admission_and_ignore_user_text(self):
        with sqlite3.connect(":memory:") as db:
            db.row_factory = sqlite3.Row
            db.execute(
                "create table messages (id integer primary key, session_id default 'a', role, display_kind, tool_name, tool_call_id, tool_calls, content, active default 1, platform_message_id)"
            )
            db.executescript("""
                insert into messages(role,platform_message_id) values('user','admission');
                insert into messages(role,content,display_kind) values('user','【工具故障】get_inbox 错误','steer');
                insert into messages(role,content) values('assistant','this');
                insert into messages(role,content,session_id) values('assistant','other','b');
                insert into messages(role,content,active) values('assistant','inactive',0);
                insert into messages(role,platform_message_id) values('user','later');
                insert into messages(role,content) values('assistant','outside');
            """)
            scope = {"admission_id": "admission", "request_id": "req"}
            self.assertEqual(
                [r["content"] for r in round_messages(db, scope)], ["this"]
            )

    @patch("dispatch_issues.MCP")
    def test_recheck_uses_same_key_no_game_writes_or_false_success(self, mcp):
        job = {"id": 3, "request_id": "turn", "branch": "original", "day": "2033-05-03"}
        for _ in range(2):
            self.call(
                "propose_club_management",
                {"operation": "hold_team_meeting"},
                {"status": "Failed"},
            )
        client = mcp.return_value
        client.read.side_effect = [
            TimeoutError(),
            {"ok": True},
            {"ok": True, "issueId": "abcdef0123"},
        ]
        for kind in ["issue_pending", "issue_pending", "issue"]:
            (result,) = file_missing("local", job, missing(self.messages))
            self.assertEqual(result[0], kind)
        keys = set()
        for call in client.read.call_args_list:
            name, args = call.args
            self.assertEqual(name, "report_issue")
            self.assertEqual(args["expected_save_branch"], "original")
            self.assertFalse(args["include_diagnostics"])
            keys.add(args["issue_key"])
        self.assertEqual(len(keys), 1)
