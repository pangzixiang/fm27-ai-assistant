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
        self.round_opts = {"request": "fm27-site-" + "a" * 32, "branch": "main"}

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

    def released_player(self, *, recheck=False):
        self.messages.clear()
        request = "a" * 32 + "."
        tool, pid = "propose_transfer_action", "b" * 10
        player = {
            "player_id": 18,
            "player_name": "Alex Lee",
            "expected_current": "Alex Lee",
        }
        ref = {
            "requestId": request + "release",
            "saveBranchKey": "main",
            "proposalId": pid,
            "totalSteps": 1,
        }
        daily = {
            "isLoaded": True,
            "currentDate": "2035-01-04",
            "stage": "Daily",
            "saveBranchKey": "main",
            "clubName": "City",
            "isSaving": False,
            "isProcessing": False,
            "isDuringMatch": False,
            "canContinue": True,
            "mustRespondCount": 0,
            "blockers": [],
        }
        team = [[18, "Alex Lee"], [21, "Bo"], [32, "Ema"]]

        def roster(rows):
            data = {
                "fields": "id,name",
                "players": rows,
                "hasMore": False,
                "offset": 0,
                "total": len(rows),
                "squadSourceCount": len(rows),
                "unresolvedNames": [],
                "squadTruncated": False,
            }
            self.call("get_squad", {"filter": "all"}, {"ok": True, "data": data})

        def lookup(applied=False):
            status = "Applied" if applied else "PendingInGame"
            result = "Free agent" if applied else None
            step = {
                "kind": "ManagePlayerTransferStatus",
                "stepId": "123",
                "status": status,
                "submittedToGame": True,
                "readbackUnsupported": False,
                "message": "FM27 confirms Alex Lee (18) left the squad and is a free agent."
                if applied
                else "Release of Alex Lee (18) is awaiting confirmation.",
                "initialReadbackAfter": "Release Lee?: Release Alex Lee?",
                "readbackAfter": result,
            }
            self.call(
                "check_proposal",
                {"request_id": "release"},
                dict(
                    **ref,
                    ok=True,
                    status=status,
                    completedSteps=1,
                    steps=[step],
                    timing={"name": tool, "proposalId": pid},
                    receiptSource="recheck",
                    canRecheck=not applied,
                ),
            )

        roster(team)
        self.call(
            tool,
            dict(
                **player,
                section="player_status",
                operation="release_free",
                request_id="release",
            ),
            dict(**ref, ok=True, status="Processing"),
        )
        lookup()
        self.call(
            "get_game_flow_state",
            {},
            {
                "ok": True,
                "transient": False,
                "stateEpoch": "game",
                "data": dict(daily, activeDialog=None, activeConversationType=None),
            },
        )
        lookup()
        self.call(
            "respond_dialog",
            {
                "action": "primary",
                "request_id": "answer",
                "expected_title": "Release Lee?",
            },
            {
                "ok": False,
                "status": "Failed",
                "submitted": False,
                "readbackUnsupported": False,
                "message": "No native modal dialog is currently open in FM27.",
                "flowState": daily,
                "requestId": request + "answer",
                "requestTool": "respond_dialog",
                "receiptSource": "execution",
                "canRecheck": False,
                "requestSaveBranchKey": "main",
            },
        )
        if recheck:
            lookup(True)
        else:
            lookup()
            roster(team)
            roster(team[1:])

    def test_release_recheck_must_not_contradict_native_identity_or_outcome(self):
        facts = {
            "requestedPlayerId": 18,
            "freeAgentVerified": True,
            "stillInSquad": False,
        }
        for key, value in (
            ("requestedPlayerId", 99),
            ("stillInSquad", True),
            ("freeAgentVerified", False),
            ("activeDialogKey", "new"),
        ):
            with self.subTest(key=key):
                self.released_player(recheck=True)
                self.change_field(13, "steps.0.evidence", facts)
                self.assertFalse(missing(self.messages, **self.round_opts))
                self.change_field(13, f"steps.0.evidence.{key}", value)
                self.assertTrue(missing(self.messages, **self.round_opts))

    def test_no_dialog_after_release_needs_independent_evidence(self):
        self.released_player()
        self.assertFalse(missing(self.messages, **self.round_opts))
        for rows in (
            self.messages[2:],
            self.messages[10:],
            self.messages[:-2],
            self.messages[:-1],
        ):
            self.assertTrue(missing(rows, **self.round_opts))
        self.assertTrue(missing(self.messages))
        self.call("get_squad", {"filter": "starters"}, {"ok": True, "data": {}})
        self.assertFalse(missing(self.messages, **self.round_opts))
        self.call("get_status", {}, {"ok": True}, "【工具故障】respond_dialog failed")
        self.assertIn(
            ("respond_dialog", "", "助教报告工具异常"),
            missing(self.messages, **self.round_opts),
        )

        self.released_player(recheck=True)
        self.assertFalse(missing(self.messages[2:], **self.round_opts))
        self.change_field(12, "request_id", "a" * 32 + ".release")
        self.assertFalse(missing(self.messages, **self.round_opts))
        self.change_field(13, "steps.0.readbackAfter", "No active dialog")
        self.assertTrue(missing(self.messages, **self.round_opts))

    def test_no_dialog_release_rejects_incomplete_or_conflicting_evidence(self):
        for row, key, value in (
            (1, "data.players.0.1", "Other"),
            (2, "operation", "loan_list"),
            (2, "player_id", 99),
            (2, "expected_current", "Other"),
            (3, "requestId", "foreign"),
            (5, "timing.name", "propose_contract_offer"),
            (5, "steps.0.submittedToGame", False),
            (7, "data.activeDialog", {"isOpen": True}),
            (7, "transient", True),
            (7, "data.isProcessing", True),
            (8, "request_id", "other"),
            (9, "steps.0.initialReadbackAfter", "Release Lee?: Release someone else?"),
            (5, "receiptSource", "cached"),
            (9, "receiptSource", "cached"),
            (9, "journalReplay", True),
            (13, "receiptSource", "journal"),
            (13, "journalReplay", True),
            (10, "action", "secondary"),
            (10, "expected_title", "Delete?"),
            (11, "ok", True),
            (11, "submitted", 0),
            (11, "submitted", True),
            (11, "message", "Could not invoke dialog action"),
            (11, "requestSaveBranchKey", "elsewhere"),
            (11, "requestTool", "control_match_flow"),
            (11, "requestId", "other"),
            (11, "journalReplay", True),
            (11, "readbackAfter", "Closed"),
            (11, "flowState.currentDate", "2035-01-05"),
            (13, "steps.0.stepId", "other"),
            (13, "proposalId", "c" * 10),
            (16, "filter", "starters"),
            (17, "data.squadTruncated", True),
            (17, "data.hasMore", True),
            (17, "data.total", 4),
            (17, "data.unresolvedNames", ["Unknown"]),
            (17, "data.players.0.0", 18),
            (17, "data.players.1.0", 21),
            (17, "data.players.1.1", "Other"),
        ):
            with self.subTest(row=row, key=key):
                self.released_player()
                self.change_field(row, key, value)
                self.assertTrue(missing(self.messages, **self.round_opts))
        for args in (
            {"request_id": "answer"},
            {"request_id": "release"},
            {"player_id": 18},
        ):
            self.released_player()
            self.call(
                "propose_transfer_action", args, {"ok": False, "status": "Rejected"}
            )
            self.assertTrue(missing(self.messages, **self.round_opts))
        self.released_player()
        self.call(
            "report_issue", {"tool_name": "respond_dialog", "title": "failed"}, {}
        )
        self.assertIn(
            ("respond_dialog", "", "上报未获回执"),
            missing(self.messages, **self.round_opts),
        )

    def forced_exit(self):
        self.messages.clear()
        tool = "propose_match_substitution"
        first, second = "1" * 10, "2" * 10
        fixture = "Home_vs_Away_2034-04-16"
        player = "Player 109 (#109, slot 9, AML, Major, must sub off)"
        dialog = {
            "isOpen": True,
            "title": "有受伤的球员",
            "buttons": ["确定"],
            "primaryLabel": "确定",
            "dialogKey": "injury",
        }
        panel = {
            "isDuringMatch": True,
            "isPaused": True,
            "phase": "FirstHalf",
            "minute": 37,
            "score": "Home 0-0 Away",
            "isPanelOpen": True,
            "panelKind": "InMatchTactics",
            "injuryStopPlayer": player,
        }
        xi = list(range(100, 111))

        def row(pid, slot):
            return [
                pid,
                f"Player {pid}",
                "AML",
                90,
                False,
                False,
                pid == 109,
                None,
                slot,
            ]

        def live(phase):
            entered = int(phase == "after")
            gap = phase == "vacant"
            lineup = xi[:9] + ([117] if entered else [] if gap else [109]) + xi[10:]
            injury = {
                "playerId": 109,
                "name": "Player 109",
                "position": "AML",
                "slotIndex": 9,
                "source": "tactics-table" if gap else "binding",
                "mustSubOff": True,
            }
            header = {
                "isDuringMatch": True,
                "isPaused": not entered,
                "matchId": fixture,
                "minute": 37 + entered * 3,
                "period": "FirstHalf",
            }
            match = dict(
                **header,
                homeTeam="Home",
                awayTeam="Away",
                homeScore=0,
                awayScore=0,
                hasLiveLineupReadback=True,
                canMakeSubstitution=True,
                subsRemaining=5 - entered,
                nativeSubsRemaining=5 - entered,
                subsAllowed=5,
                subsUsed=entered,
                substitutionStoppagesRemaining=3 - entered,
                usedSubstituteIds=[117] if entered else [],
                pendingSubstitutions=[],
                injuredPlayers=[] if entered else [injury],
                playerFields="id,name,position,condition,yellow,red,injured,rating,slot",
                lineup=[row(pid, i) for i, pid in enumerate(lineup)],
                bench=[row(116, 16)] + ([] if entered else [row(117, 17)]),
            )
            if gap:
                self.call(
                    "get_live_match_state",
                    {},
                    {"ok": True, "data": dict(match, hasBindingLineupReadback=True)},
                )
            else:
                self.call(
                    "wait_for_match_event", {}, dict(ok=True, **header, liveState=match)
                )

        def req(key):
            return "a" * 32 + "." + key

        def check(pid, pending=True):
            status = "PendingInGame" if pending else "Unverified"
            step = {
                "status": status,
                "stepId": pid[:8],
                "submittedToGame": True,
                "readbackBefore": "#109",
                "readbackAfter": "#117（待生效）" if pending else None,
            }
            self.call(
                "check_proposal",
                {"proposal_id": pid},
                {
                    "ok": pending,
                    "status": status,
                    "proposalId": pid,
                    "requestId": req(pid),
                    "saveBranchKey": "main",
                    "timing": {"name": tool, "proposalId": pid},
                    "totalSteps": 1,
                    "completedSteps": int(pending),
                    "firstFailedStep": None if pending else 1,
                    "steps": [step],
                },
            )

        def propose(pid):
            self.call(
                tool,
                {
                    "slot_index": 9,
                    "off_player_id": 109,
                    "on_player_id": 117,
                    "request_id": pid,
                },
                {
                    "ok": True,
                    "status": "Processing",
                    "proposalId": pid,
                    "requestId": req(pid),
                    "saveBranchKey": "main",
                    "totalSteps": 1,
                },
            )
            check(pid)

        def action(verb, status, state):
            result = {"ok": status == "Applied", "submitted": True, "status": status}
            self.call(
                "control_match_flow",
                {"action": verb, "request_id": status},
                dict(
                    **result,
                    result=result,
                    requestId=req(status),
                    requestSaveBranchKey="main",
                    matchDayFlow=state,
                ),
            )

        live("before")
        propose(first)
        action("resume", "Unverified", panel)
        action("close_panel", "Rejected", dict(panel, activeDialog=dialog))
        self.call(
            "respond_dialog",
            {
                "action": "primary",
                "expected_title": dialog["title"],
                "expected_dialog_key": "injury",
                "request_id": "ack",
            },
            {
                "ok": True,
                "submitted": True,
                "status": "Applied",
                "readbackAfter": "Closed",
                "requestId": req("ack"),
                "requestSaveBranchKey": "main",
                "flowState": {
                    "saveBranchKey": "main",
                    "clubName": "Away",
                    "currentDate": "2034-04-16",
                    "stage": "MatchDay",
                    "matchId": fixture,
                    "isLoaded": True,
                    "isDuringMatch": True,
                },
            },
        )
        live("vacant")
        self.call("get_match_day_flow", {}, {"ok": True, "data": panel})
        check(first, False)
        propose(second)
        action(
            "close_panel",
            "Applied",
            dict(panel, isPanelOpen=False, isPaused=False, minute=39),
        )
        live("after")

    def test_injury_draft_requires_the_actual_single_replacement(self):
        self.forced_exit()
        self.assertFalse(missing(self.messages, **self.round_opts))
        # No need to try resume with tactics open.
        del self.messages[6:8]
        self.assertFalse(missing(self.messages, **self.round_opts))
        self.forced_exit()
        del self.messages[-2:]
        self.call(
            "manage_save_game", {"operation": "save"}, {"ok": True, "status": "Applied"}
        )
        self.assertIn(
            ("propose_match_substitution", "", "Unverified"),
            missing(self.messages, **self.round_opts),
        )

    def test_keep_uncertain_injury_substitutions(self):
        for row, field, value in [
            (1, "liveState.injuredPlayers.0.mustSubOff", False),
            (1, "liveState.isPaused", False),
            (3, "saveBranchKey", "elsewhere"),
            (5, "timing.name", "propose_batch"),
            (5, "steps.0.submittedToGame", False),
            (7, "requestId", "foreign"),
            (8, "confirm_changes", False),
            (9, "result.status", "Applied"),
            (9, "matchDayFlow.activeDialog.title", "确认战术调整"),
            (10, "expected_dialog_key", "other"),
            (11, "flowState.matchId", "different"),
            (11, "flowState.currentDate", "2034-04-17"),
            (11, "submitted", False),
            (13, "data.hasBindingLineupReadback", False),
            (13, "data.pendingSubstitutions", [{}]),
            (13, "data.injuredPlayers.0.source", "commentary"),
            (13, "data.injuredPlayers.0.slotIndex", 10),
            (13, "data.subsRemaining", 4),
            (13, "data.lineup.9.0", 109),
            (13, "data.bench.1.0", 118),
            (15, "data.isPanelOpen", False),
            (17, "steps.0.stepId", "wrong"),
            (17, "steps.0.readbackAfter", "#117"),
            (18, "on_player_id", 116),
            (18, "off_player_id", 110),
            (18, "slot_index", 8),
            (19, "requestId", "a" * 32 + ".other"),
            (21, "steps.0.readbackAfter", "#116（待生效）"),
            (22, "confirm_changes", False),
            (23, "matchDayFlow.isPanelOpen", True),
            (25, "liveState.usedSubstituteIds", []),
            (25, "liveState.subsUsed", 2),
            (25, "liveState.substitutionStoppagesRemaining", 1),
            (25, "liveState.lineup.9.0", 109),
            (25, "liveState.lineup.9.2", "ST"),
            (25, "liveState.bench.0.0", 117),
            (25, "liveState.lineup.2.0", 118),
            (25, "liveState.minute", 37),
            (25, "liveState.hasLiveLineupReadback", False),
            (25, "liveState.matchId", "other"),
        ]:
            with self.subTest(row=row, field=field):
                self.forced_exit()
                self.change_field(row, field, value)
                self.assertIn(
                    ("propose_match_substitution", "", "Unverified"),
                    missing(self.messages, **self.round_opts),
                )

    def test_injury_reconciliation_preserves_separate_faults_and_requires_serial_unique_actions(
        self,
    ):
        self.forced_exit()
        self.messages[-2]["content"] = "【工具故障】propose_match_substitution 操作异常"
        self.assertIn(
            ("propose_match_substitution", "", "助教报告工具异常"),
            missing(self.messages, **self.round_opts),
        )
        self.forced_exit()
        self.call(
            "check_proposal",
            {"proposal_id": "2" * 10},
            {"proposalId": "2" * 10, "status": "Unverified"},
        )
        self.assertEqual(
            next(iter(missing(self.messages, **self.round_opts).values()))[0], 27
        )
        self.forced_exit()
        self.call(
            "advance_game", {"request_id": "ack"}, {"ok": True, "status": "Applied"}
        )
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.forced_exit()
        self.messages.insert(18, {"id": 31, "role": "user", "content": "pause"})
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.forced_exit()
        self.messages[12]["tool_calls"] = json.dumps(
            json.loads(self.messages[12]["tool_calls"])
            + json.loads(self.messages[14]["tool_calls"])
        )
        del self.messages[14]
        self.assertTrue(missing(self.messages, **self.round_opts))

    def chat_close(self, *, read=False):
        self.messages.clear()
        chat = {
            "conversationKey": "chat",
            "isActive": True,
            "conversationType": "PlayerChat",
            "options": [{"index": 2, "text": "结束聊天", "isEnabled": True}],
            "canEndTalk": False,
        }
        ended = {"isActive": False, "conversationType": "None", "options": []}

        def respond(rid, key, after, *, index=None):
            success = index is not None
            args = {
                "request_id": rid,
                "expected_conversation_key": key,
                "action": "reply" if success else "end_talk",
            }
            if success:
                args["option_index"] = index
            result = {
                "ok": success,
                "submitted": success,
                "status": "Applied" if success else "Failed",
            }
            if not success:
                result["message"] = "Could not execute conversation action 'end_talk'."
            nested = result.copy()
            if after is ended:
                nested["readbackAfter"] = "ConversationEnded"
            self.call(
                "respond_conversation",
                args,
                dict(
                    **result,
                    result=nested,
                    requestSaveBranchKey="main",
                    requestId="a" * 32 + "." + rid,
                    conversation=after,
                ),
            )

        if read:
            self.call("get_active_conversation", {}, {"ok": True, "data": chat})
        else:
            respond("r07", "previous", chat, index=0)
        respond("r08", "chat", chat)
        respond("r09", "chat", ended, index=2)

    def test_chat_resolution_requires_live_matching_receipts(self):
        for row, key, value in (
            (1, "requestTool", "respond_dialog"),
            (3, "journalReplay", True),
            (3, "saveBranchKey", "other"),
            (5, "receiptSource", "cached"),
            (5, "flowStateNeedsRefresh", True),
            (5, "result.flowStateNeedsRefresh", True),
            (5, "readbackAfter", "Still active"),
        ):
            with self.subTest(row=row, key=key):
                self.chat_close()
                self.change_field(row, key, value)
                self.assertTrue(missing(self.messages, **self.round_opts))

    def test_only_unsubmitted_end_talk_followed_by_the_closing_reply_is_settled(self):
        for read in (True, False):
            self.chat_close(read=read)
            self.assertEqual(missing(self.messages, **self.round_opts), {})
            self.assertTrue(missing(self.messages))
            for partial in (
                self.messages[2:],
                self.messages[:-2],
                self.messages[:4] + self.messages,
            ):
                self.assertTrue(missing(partial, **self.round_opts))
        self.change_field(4, "request_id", "a" * 32 + ".r09")
        self.assertEqual(missing(self.messages, **self.round_opts), {})
        self.call(
            "respond_conversation",
            {"action": "end_talk", "request_id": "other"},
            {"status": "Failed"},
        )
        errors = missing(self.messages, **self.round_opts)
        self.assertEqual(errors[("respond_conversation", "end_talk", "Failed")][0], 7)

    def test_chat_close_requires_matching_keys_options_and_outcomes(self):
        for row, field, value in (
            (1, "result.submitted", False),
            (1, "result.readbackAfter", "ConversationEnded"),
            (1, "conversation.conversationKey", "other"),
            (1, "requestSaveBranchKey", "other"),
            (2, "expected_conversation_key", "stale"),
            (2, "option_index", 2),
            (3, "requestSaveBranchKey", "other"),
            (3, "requestId", "r08"),
            (3, "submitted", True),
            (3, "result.submitted", True),
            (3, "result", None),
            (3, "result.message", "different failure"),
            (3, "result.readbackAfter", "ConversationEnded"),
            (3, "message", "timeout"),
            (4, "expected_conversation_key", "wrong"),
            (4, "option_index", 0),
            (4, "option_index", 2.0),
            (4, "gesture", "friendly"),
            (4, "action", "delegate"),
            (5, "requestId", "a" * 32 + ".r08"),
            (5, "status", "Rejected"),
            (5, "result.ok", False),
            (5, "submitted", False),
            (5, "result.readbackAfter", ""),
            (5, "conversation.isActive", True),
            (5, "conversation", None),
            (5, "conversation.conversationType", "PlayerChat"),
            (5, "requestSaveBranchKey", "other"),
        ):
            with self.subTest(row=row, field=field, value=value):
                self.chat_close()
                self.change_field(row, field, value)
                self.assertIn(
                    ("respond_conversation", "end_talk", "Failed"),
                    missing(self.messages, **self.round_opts),
                )
        for field, value in (
            ("conversationType", "PressConference"),
            ("canEndTalk", True),
            ("isActive", False),
            ("options.0.isEnabled", False),
            ("options.0.text", "继续"),
            ("options.0.index", 0),
            ("options", []),
            (
                "options",
                [{"index": 2, "text": "结束聊天", "isEnabled": True}, {"index": 3}],
            ),
        ):
            with self.subTest(field=field):
                self.chat_close(read=True)
                self.change_field(1, "data." + field, value)
                self.change_field(3, "conversation." + field, value)
                self.assertTrue(missing(self.messages, **self.round_opts))

    def test_chat_close_never_covers_explicit_faults_gaps_or_reused_requests(self):
        self.chat_close()
        self.messages[4]["content"] = "【工具故障】respond_conversation 对话有异常"
        self.assertIn(
            ("respond_conversation", "", "助教报告工具异常"),
            missing(self.messages, **self.round_opts),
        )
        self.chat_close()
        self.messages[2]["tool_calls"] = json.dumps(
            json.loads(self.messages[2]["tool_calls"])
            + json.loads(self.messages[4]["tool_calls"])
        )
        del self.messages[4]
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.chat_close()
        self.messages.insert(4, {"id": 30, "role": "user", "content": "pause"})
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.chat_close()
        self.call(
            "advance_game", {"request_id": "a" * 32 + ".r09"}, {"status": "Applied"}
        )
        self.assertTrue(missing(self.messages, **self.round_opts))

    def auto_close(self, *, batch=False, reread=False):
        self.messages.clear()
        self.call(
            "control_match_flow", {"action": "leave_match"}, {"status": "Applied"}
        )
        common = {
            "isLoaded": True,
            "isProcessing": False,
            "isSaving": False,
            "isDuringMatch": False,
            "saveBranchKey": "main",
            "currentDate": "2034-12-16",
            "clubName": "Roma",
            "mustRespondCount": 0,
            "activeDialog": None,
        }
        opened = dict(
            common,
            stage="Conversation",
            activeConversationType="PlayerChat",
            blockers=[{"kind": "Conversation"}],
        )
        daily = dict(
            common,
            stage="Daily",
            activeConversationType=None,
            blockers=[],
            canContinue=True,
        )

        def flow(rev, data):
            self.call(
                "get_game_flow_state",
                {},
                {
                    "ok": True,
                    "stateEpoch": "game",
                    "stateRev": rev,
                    "transient": False,
                    "data": data,
                },
            )

        def pair():
            second = self.messages.pop(-2)
            first = self.messages[-3]
            first["tool_calls"] = json.dumps(
                json.loads(first["tool_calls"]) + json.loads(second["tool_calls"])
            )

        flow(10, opened)
        if batch:
            self.call("get_schedule_and_standings", {}, {"ok": True, "data": {}})
            pair()
        active = {
            "isActive": True,
            "conversationType": "PlayerChat",
            "canEndTalk": True,
            "canDelegateToAssistant": False,
        }
        options = [{"index": 0, "text": "回答", "isEnabled": True}]
        pending = dict(active, conversationKey="last", options=[])
        self.call(
            "get_active_conversation",
            {},
            {
                "ok": True,
                "data": dict(active, conversationKey="first", options=options),
            },
        )

        def write(rid, key, chat, *, reply=True):
            args = {
                "action": "reply" if reply else "end_talk",
                "request_id": rid,
                "expected_conversation_key": key,
            }
            result = {
                "ok": reply,
                "submitted": reply,
                "status": "Applied" if reply else "Failed",
            }
            if reply:
                args["option_index"] = 0
                result["message"] = (
                    f"Submitted 'reply'; conversation continues ({len(chat['options'])} options)."
                )
            else:
                result["message"] = "No active conversation in FM27."
            nested = result.copy()
            if reply:
                nested["readbackAfter"] = ""
            self.call(
                "respond_conversation",
                args,
                dict(
                    **result,
                    result=nested,
                    requestSaveBranchKey="main",
                    requestId="a" * 32 + "." + rid,
                    conversation=chat,
                ),
            )

        write("q51", "first", dict(active, conversationKey="next", options=options))
        write("q52", "next", pending)
        if reread:
            self.call("get_active_conversation", {}, {"ok": True, "data": pending})
        write(
            "q53",
            "last",
            {
                "isActive": False,
                "conversationType": "None",
                "options": [],
                "canEndTalk": False,
                "canDelegateToAssistant": False,
                "conversationKey": "inactive",
            },
            reply=False,
        )
        flow(11, daily)
        self.call(
            "get_inbox",
            {"filter": "must_respond", "limit": 10},
            {
                "ok": True,
                "data": {
                    "filter": "must_respond",
                    "mustRespondCount": 0,
                    "messages": [],
                },
            },
        )
        if batch:
            pair()

    def test_chat_auto_close_confirms_only_the_unsubmitted_end(self):
        for batch in (True, False):
            for reread in (True, False):
                self.auto_close(batch=batch, reread=reread)
                self.assertEqual(missing(self.messages, **self.round_opts), {})
                self.assertTrue(missing(self.messages))
                self.assertTrue(missing(self.messages[:-1], **self.round_opts))
        self.call(
            "respond_conversation",
            {"action": "end_talk", "request_id": "other"},
            {"status": "Failed"},
        )
        errors = missing(self.messages, **self.round_opts)
        self.assertEqual(
            errors[("respond_conversation", "end_talk", "Failed")][0],
            self.messages[-1]["id"],
        )

    def test_chat_auto_close_needs_the_same_conversation_and_two_clear_reads(self):
        for row, field, value in (
            (3, "data.activeConversationType", "PressConference"),
            (3, "data.stage", "Daily"),
            (3, "data.blockers", []),
            (3, "stateEpoch", "different"),
            (5, "data.options.0.isEnabled", False),
            (5, "data.conversationKey", "changed"),
            (6, "option_index", True),
            (7, "status", "Rejected"),
            (7, "requestSaveBranchKey", "other"),
            (7, "result.ok", False),
            (8, "expected_conversation_key", "old"),
            (9, "conversation.options", [{"index": 0}]),
            (9, "conversation.canEndTalk", False),
            (9, "conversation.conversationType", "TransferOffer"),
            (9, "conversation.isActive", False),
            (9, "result.readbackAfter", "ConversationEnded"),
            (9, "message", "Submitted 'reply'; conversation ended."),
            (9, "result.message", "Unverified"),
            (9, "result.submitted", False),
            (10, "expected_conversation_key", "other"),
            (10, "option_index", 0),
            (11, "message", "Other failure"),
            (11, "result.message", "Other failure"),
            (11, "result", None),
            (11, "submitted", True),
            (11, "result.submitted", True),
            (11, "requestId", "q53"),
            (11, "requestSaveBranchKey", "other"),
            (11, "conversation.isActive", True),
            (11, "conversation.options", [{}]),
            (11, "conversation.canEndTalk", True),
            (11, "result.readbackAfter", "ConversationEnded"),
            (13, "data.stage", "Conversation"),
            (13, "data.activeDialog", {"isOpen": True}),
            (13, "data.activeConversationType", "PlayerChat"),
            (13, "data.mustRespondCount", 1),
            (13, "data.currentDate", "2034-12-17"),
            (13, "data.clubName", "Other"),
            (13, "data.isDuringMatch", True),
            (13, "data.blockers", [{}]),
            (13, "data.canContinue", False),
            (13, "stateRev", 10),
            (13, "transient", True),
            (13, "data.saveBranchKey", "other"),
            (14, "filter", "unread"),
            (14, "mode", "message"),
            (14, "allow_navigation", True),
            (14, "include_messages", False),
            (15, "ok", False),
            (15, "data.messages", [{}]),
            (15, "data.mustRespondCount", 1),
            (15, "data.filter", "unread"),
        ):
            with self.subTest(row=row, field=field):
                self.auto_close()
                self.change_field(row, field, value)
                self.assertIn(
                    ("respond_conversation", "end_talk", "Failed"),
                    missing(self.messages, **self.round_opts),
                )

    def test_chat_auto_close_preserves_gaps_reused_ids_and_explicit_reports(self):
        for row in (2, 4, 6, 8, 12, 14):
            self.auto_close()
            del self.messages[row : row + 2]
            self.assertTrue(missing(self.messages, **self.round_opts))
        for row in (3, -2):
            self.auto_close(batch=True)
            self.messages[row], self.messages[row + 1] = (
                self.messages[row + 1],
                self.messages[row],
            )
            self.assertTrue(missing(self.messages, **self.round_opts))
        self.auto_close(reread=True)
        self.change_field(11, "data.conversationKey", "changed")
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.auto_close()
        self.call("advance_game", {"request_id": "q52"}, {"status": "Applied"})
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.auto_close()
        self.messages[12]["content"] = "【工具故障】respond_conversation 对话异常"
        self.assertIn(
            ("respond_conversation", "", "助教报告工具异常"),
            missing(self.messages, **self.round_opts),
        )

    def press(
        self,
        *,
        failure=None,
        before=None,
        detail=None,
        opened=None,
        answer=None,
        after=None,
        batch=None,
    ):
        self.messages.clear()
        base = {
            "isLoaded": True,
            "saveBranchKey": "main",
            "currentDate": "2033-09-11",
            "clubName": "Roma",
            "isDuringMatch": False,
        }
        invite = {"messageId": "123", "subject": "赛后新闻发布会即将开始"}
        action = "出席新闻发布会"

        def receipt(rid, **fields):
            return dict(
                ok=True,
                status="Applied",
                submitted=True,
                requestSaveBranchKey="main",
                requestId="a" * 32 + "." + rid,
                **fields,
            )

        def read(tool, data, **args):
            self.call(tool, args, {"ok": True, "data": data})

        flow = dict(
            base,
            stage="Daily",
            continueState="CanContinue",
            mustRespondGrouping="0",
            mustRespondCount=1,
            blockers=[{"kind": "MustRespondMessage"}],
        )
        flow.update(before or {})
        result = receipt(
            "a1",
            flowState=flow,
            message="FM27 did not expose a single required inbox message.",
        )
        result.update(ok=False, status="Failed", submitted=False)
        result.update(failure or {})
        self.call("advance_game", {"mode": "step", "request_id": "a1"}, result)
        read(
            "get_inbox",
            {"mustRespondCount": 0, "messages": []},
            mode="list",
            filter="must_respond",
        )
        read("get_inbox", {"unreadMessageItems": [invite]}, mode="alerts")
        info = dict(
            invite,
            found=True,
            mustRespond=True,
            actions=[{"actionId": action, "isEnabled": True}],
        )
        info.update(detail or {})
        read("get_inbox", info, mode="message", message_id="123")
        opened_flow = dict(
            base,
            stage="Conversation",
            activeConversationType="PlayerChat",
            mustRespondCount=0,
        )
        accepted = receipt(
            "a2",
            flowState=opened_flow,
            messageId="123",
            message=f"Submitted '{action}' on '{invite['subject']}': PlayerChat.",
            readbackAfter="PlayerChat",
        )
        accepted.update(opened or {})
        self.call(
            "respond_inbox_message",
            {
                "request_id": "a2",
                "message_id": "123",
                "expected_subject": invite["subject"],
                "action_id": action,
            },
            accepted,
        )
        chat = {
            "isActive": True,
            "conversationType": "PlayerChat",
            "conversationKey": "q1",
            "options": [{"index": 0, "isEnabled": True}],
        }
        read("get_active_conversation", chat)
        result = {"ok": True, "status": "Applied", "submitted": True}
        self.call(
            "respond_conversation",
            {
                "request_id": "a3",
                "action": "reply",
                "expected_conversation_key": "q1",
                "option_index": 0,
            },
            receipt(
                "a3",
                conversation=dict(chat, conversationKey="q2"),
                result=dict(result, readbackAfter=""),
            ),
        )
        end = receipt(
            "a4",
            conversation={"isActive": False},
            result=dict(result, readbackAfter="ConversationEnded"),
        )
        end.update(answer or {})
        self.call(
            "respond_conversation",
            {
                "request_id": "a4",
                "action": "reply",
                "expected_conversation_key": "q2",
                "option_index": 0,
            },
            end,
        )
        clear = dict(base, stage="Daily", mustRespondCount=0, blockers=[])
        clear.update(after or {})
        read("get_game_flow_state", clear)
        if batch:
            row = self.messages[-2]
            self.call(batch, {}, {"ok": True})
            other = self.messages.pop(-2)
            row["tool_calls"] = json.dumps(
                json.loads(row["tool_calls"]) + json.loads(other["tool_calls"])
            )
        return missing(self.messages, **self.round_opts)

    def test_press_recovery_binds_enabled_options_and_both_reply_layers(self):
        def live():
            self.press()
            for row in (13, 15):
                self.change_field(row, "requestTool", "respond_conversation")
                self.change_field(row, "receiptSource", "execution")

        live()
        self.assertFalse(missing(self.messages, **self.round_opts))
        for row, key, value in (
            (1, "requestTool", "respond_dialog"),
            (3, "journalReplay", True),
            (
                7,
                "data.actions",
                [{"actionId": "出席新闻发布会", "isEnabled": True}] * 2,
            ),
            (9, "receiptSource", "cached"),
            (11, "data.options.0.isEnabled", False),
            (12, "option_index", 8),
            (13, "conversation", "broken"),
            (13, "result.status", "Failed"),
            (13, "result.readbackAfter", "ConversationEnded"),
            (13, "result.submitted", False),
            (14, "expected_conversation_key", "q1"),
            (15, "requestTool", "respond_dialog"),
            (15, "result.ok", False),
            (15, "result", {"readbackAfter": "ConversationEnded"}),
            (17, "transient", True),
        ):
            with self.subTest(row=row, key=key):
                live()
                self.change_field(row, key, value)
                self.assertTrue(missing(self.messages, **self.round_opts))

    def test_press_step_closed_by_exact_invitation_and_serial_interview(self):
        self.assertFalse(self.press())
        named = "Inbox message '赛后新闻发布会即将开始' (123) has an available response. Choose it with respond_inbox_message."
        self.assertFalse(self.press(failure={"message": named}, batch="get_squad"))
        self.messages[-2:] = reversed(self.messages[-2:])
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.assertTrue(self.press(failure={"message": named.replace("123", "456")}))
        self.assertTrue(self.press(batch="manage_save_game"))
        self.assertTrue(self.press(batch="get_inbox"))
        self.press()
        del self.messages[2:6]
        self.assertFalse(missing(self.messages, **self.round_opts))
        self.press()
        self.messages[5]["content"] = self.messages[5]["content"].replace("123", "456")
        self.assertTrue(missing(self.messages, **self.round_opts))

    def test_unverified_press_step_is_still_a_fault(self):
        for change in (
            {"failure": {"submitted": True}},
            {"failure": {"submitted": None}},
            {"failure": {"message": "different failure"}},
            {"failure": {"requestId": "b" * 32 + ".a1"}},
            {"before": {"mustRespondCount": 2}},
            {"before": {"blockers": [{"kind": "ActiveDialog"}]}},
            {"detail": {"mustRespond": False}},
            {"detail": {"messageId": "456"}},
            {"detail": {"subject": "另一场发布会"}},
            {
                "detail": {
                    "actions": [{"actionId": "出席新闻发布会", "isEnabled": False}]
                }
            },
            {"opened": {"readbackAfter": ""}},
            {"opened": {"messageId": "456"}},
            {"answer": {"submitted": False}},
            {"answer": {"requestSaveBranchKey": "other"}},
            {"answer": {"conversation": {"isActive": True}}},
            {"answer": {"result": {}}},
            {"after": {"mustRespondCount": 1}},
            {"after": {"saveBranchKey": "other"}},
            {"after": {"currentDate": "2033-09-12"}},
            {"after": {"clubName": "other"}},
            {"after": {"activeDialog": {"dialogKey": "new"}}},
            {"after": {"blockers": [{"kind": "Match"}]}},
        ):
            with self.subTest(change=change):
                self.assertIn(("advance_game", "", "Failed"), self.press(**change))
        self.press()
        self.messages[-4]["tool_calls"] = self.messages[-4]["tool_calls"].replace(
            "q2", "q1"
        )
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.press()
        del self.messages[-2:]
        self.call("manage_save_game", {"request_id": "save"}, {"status": "Applied"})
        self.assertTrue(missing(self.messages, **self.round_opts))

    def test_press_recovery_does_not_hide_duplicates_other_failures_or_fault_notes(
        self,
    ):
        self.press()
        self.assertTrue(missing(self.messages))
        self.call(
            "advance_game", {"mode": "step", "request_id": "a1"}, {"status": "Applied"}
        )
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.press()
        self.call(
            "advance_game",
            {"mode": "step", "request_id": "a5"},
            {"status": "Failed", "message": "other failure"},
        )
        remaining = missing(self.messages, **self.round_opts)
        self.assertEqual(
            list(remaining.values()),
            [(len(self.messages) - 1, "request_id=a5 other failure")],
        )
        self.press()
        self.messages[-2]["content"] = "【工具故障】advance_game 回执矛盾"
        self.assertIn(
            ("advance_game", "", "助教报告工具异常"),
            missing(self.messages, **self.round_opts),
        )

    def inbox(self, request_id, *, success=False, args=None, result=None):
        call = {
            "message_id": "1676740",
            "expected_subject": "佛罗伦萨求租菲奥里尼",
            "action_id": "拒绝",
            "request_id": request_id,
            **(args or {}),
        }
        mid = call["message_id"]
        receipt = {
            "ok": success,
            "status": "Applied" if success else "Failed",
            "submitted": success,
            "requestId": "a" * 32 + "." + request_id,
            "requestSaveBranchKey": "main",
            "flowState": {
                "isLoaded": True,
                "currentDate": "2033-07-13",
                "saveBranchKey": "main",
            },
            "messageId": mid,
            "message": f"Inbox message '{mid}' not found.",
        }
        if success:
            receipt.update(
                message=f"Submitted '{call['action_id']}' on '{call['expected_subject']}': mustRespond 1->0.",
                readbackAfter="mustRespond 1->0",
            )
        self.call("respond_inbox_message", call, {**receipt, **(result or {})})

    def test_only_same_inbox_lookup_is_grouped_and_exact_verified_retry_clears_it(self):
        opts = {"request": "fm27-site-" + "a" * 32, "branch": "main"}
        self.inbox("a2")
        self.inbox("a3")
        self.assertEqual(len(missing(self.messages)), 2)
        ((_, detail),) = missing(self.messages, **opts).values()
        self.assertIn("request_id=a2", detail)
        self.assertIn("request_id=a3", detail)
        for index, other in enumerate(
            [
                {"message_id": "1678720"},
                {"action_id": "同意"},
                {"expected_subject": "狼队希望租借菲奥里尼"},
            ]
        ):
            self.inbox(f"b{index}", success=True, args=other)
            self.assertTrue(missing(self.messages, **opts))
        for index, other in enumerate(
            [
                {"requestSaveBranchKey": "elsewhere"},
                {"requestId": "b" * 32 + ".a4"},
                {"submitted": False},
                {"readbackAfter": ""},
                {"message": "ok"},
                {
                    "flowState": {
                        "isLoaded": True,
                        "currentDate": "2033-07-14",
                        "saveBranchKey": "main",
                    }
                },
            ]
        ):
            self.inbox(f"c{index}", success=True, result=other)
            self.assertTrue(missing(self.messages, **opts))
        self.inbox("a4", success=True)
        self.assertFalse(missing(self.messages, **opts))

    def test_inbox_lookup_cannot_be_cleared_by_replay_or_unstable_flow(self):
        for key, value in (
            ("journalReplay", True),
            ("receiptSource", "cached"),
            ("flowStateNeedsRefresh", True),
            ("transient", True),
            ("result", {"submitted": False}),
            ("submittedToGame", True),
        ):
            with self.subTest(key=key):
                self.messages.clear()
                self.inbox("old")
                self.inbox("new", success=True, result={key: value})
                self.assertTrue(missing(self.messages, **self.round_opts))

    def test_distinct_or_uncertain_inbox_actions_are_never_coalesced(self):
        opts = {"request": "fm27-site-" + "a" * 32, "branch": "main"}
        self.inbox("a2")
        self.inbox("a3", args={"message_id": "1678720"})
        self.inbox("a4", args={"action_id": "同意"})
        self.inbox("a5", result={"submitted": None})
        self.inbox("a6", result={"message": "inbox button failed"})
        self.inbox("a7", result={"status": "UnknownOutcome"})
        self.assertEqual(len(missing(self.messages, **opts)), 6)
        self.inbox("a8", success=True)
        self.assertEqual(len(missing(self.messages, **opts)), 5)

    def test_only_complete_matching_scoped_receipt_can_settle_a_timeout(self):
        scope, pid = "a" * 32, "0b1c2d3e4f"
        tool = "propose_transfer_action"
        opts = {"request": "fm27-site-" + scope, "branch": "main"}
        args = {"request_id": "r6", "operation": "transfer_list", "player_id": 12}
        timeout = {"error": "MCP call failed: TimeoutError: 60s"}
        check = {"proposal_id": pid}
        outcome = {
            "proposalId": pid,
            "requestId": scope + ".r6",
            "saveBranchKey": "main",
            "timing": {"name": tool, "proposalId": pid},
            "status": "Applied",
            "ok": True,
            "totalSteps": 1,
            "completedSteps": 1,
            "steps": [{"status": "Applied", "submittedToGame": True}],
        }
        self.call(tool, args, timeout)
        self.assertTrue(missing(self.messages, **opts))
        for issue in (
            {"saveBranchKey": "other"},
            {"requestId": "r6"},
            {"requestId": "b" * 32 + ".r6"},
            {"proposalId": "aaaaaaaaaa"},
            {"timing": {"name": "propose_tactic_change", "proposalId": pid}},
            {"status": "Processing"},
            {"ok": False},
            {"totalSteps": 2},
            {"steps": []},
            {"steps": [{"status": "Applied", "submittedToGame": False}]},
            {"steps": [{"status": "Unverified", "submittedToGame": True}]},
        ):
            self.call("check_proposal", check, {**outcome, **issue})
            self.assertTrue(missing(self.messages, **opts), issue)
        self.call("check_proposal", {"request_id": "r7"}, outcome)
        self.assertTrue(missing(self.messages, **opts))
        self.call("check_proposal", check, outcome)
        self.assertTrue(missing(self.messages))
        self.assertFalse(missing(self.messages, **opts))
        self.messages.clear()
        self.call(tool, args, timeout)
        self.call("check_proposal", {"request_id": "r6"}, outcome)
        self.assertFalse(missing(self.messages, **opts))
        self.call(
            tool,
            dict(args, player_id=777),
            {"status": "Rejected", "reason": "RequestIdConflict"},
        )
        self.assertTrue(missing(self.messages, **opts))
        del self.messages[-2:]
        self.call(tool, args, timeout)
        self.call("check_proposal", check, outcome)
        self.assertTrue(missing(self.messages, **opts))

    @patch("dispatch_issues.MCP")
    def test_matching_failures_for_different_players_are_separate_and_repeatable(
        self, mcp
    ):
        tool = "propose_training_change"
        job = {"id": 2, "branch": "main", "request_id": "test", "day": "2031-04-05"}
        for n in (1, 10):
            self.call(
                tool,
                {
                    "operation": "individual_set",
                    "target_player_id": 20 + n,
                    "request_id": f"r{n}",
                },
                {"status": "Failed", "proposalId": f"p{n}"},
            )
        problems = missing(self.messages)
        self.assertEqual(len(problems), 2)
        client = mcp.return_value
        client.read.return_value = {"ok": True, "issueId": "abcdef0123"}
        for _ in range(2):
            self.assertEqual(len(list(file_missing("local", job, problems))), 2)
        keys = [c.args[1]["issue_key"] for c in client.read.call_args_list]
        self.assertNotEqual(keys[0], keys[1])
        self.assertEqual(keys[:2], keys[2:])
        self.call(
            "report_issue",
            {"tool_name": tool, "title": "individual_set r10"},
            {"ok": True, "issueId": "abcdef0123"},
        )
        ((_, info),) = missing(self.messages).values()
        self.assertIn("player_id=21", info)
        self.assertIn("request_id=r1 ", info)

    def test_shared_player_number_cannot_hide_a_second_request(self):
        tool = "propose_training_change"
        for req in ("r1", "r2"):
            self.call(
                tool,
                {
                    "operation": "individual_set",
                    "target_player_id": 21,
                    "request_id": req,
                },
                {"status": "Failed"},
            )
        self.call(
            "report_issue",
            {"tool_name": tool, "title": "individual_set 21 r1"},
            {"ok": True, "issueId": "abcdef0123"},
        )
        ((_, info),) = missing(self.messages).values()
        self.assertIn("request_id=r2 ", info)

    def test_disabled_listing_does_not_mask_a_separate_failed_listing(self):
        tool = "propose_transfer_action"
        args = {
            "section": "player_status",
            "operation": "transfer_list",
            "player_id": 42,
        }
        for pid, status in (("1111111111", "Rejected"), ("2222222222", "Failed")):
            self.call(tool, args, {"status": "Processing", "proposalId": pid})
            self.call(
                "check_proposal",
                {"proposal_id": pid},
                {
                    "proposalId": pid,
                    "status": status,
                    "steps": [{"status": status, "submittedToGame": False}],
                },
            )
            if status == "Rejected":
                self.assertFalse(missing(self.messages))
        self.assertEqual(
            list(missing(self.messages)), [(tool, "transfer_list", "Failed")]
        )

    def test_failures_without_proposal_ids_still_keep_each_target(self):
        for n in (1, 2):
            self.call(
                "move_player_squad",
                {"operation": "reserve", "player_id": n},
                {"status": "Failed"},
            )
        self.assertEqual(len(missing(self.messages)), 2)
        self.messages.clear()
        for n in (1, 2):
            self.call(
                "propose_training_change",
                {"operation": "individual_set", "request_id": f"r{n}"},
                {"status": "Rejected", "proposalId": f"p{n}"},
            )
        self.assertFalse(missing(self.messages))

    def test_squad_direct_writes_require_verified_results_after_submission(self):
        tool = "move_player_squad"
        receipt = {"ok": False, "status": "Unverified", "submitted": True}
        for op in (
            "available_youth",
            "available_reserves",
            "move_youth",
            "move_reserves",
            "promote_first_team",
        ):
            self.messages.clear()
            args = {"operation": op, "player_id": 42}
            if op.startswith("available_"):
                args["availability_path"] = "Squad>Availability>45 minutes"
            self.call(tool, args, receipt)
            self.assertEqual(
                list(missing(self.messages, **self.round_opts)),
                [(tool, op, "Unverified")],
            )
            self.call(tool, args, receipt)
            self.assertEqual(len(missing(self.messages, **self.round_opts)), 2)

    def test_squad_rejections_and_reads_do_not_file_or_hide_menu_failures(self):
        tool = "move_player_squad"
        args = {"operation": "available_youth", "player_id": 42, "request_id": "q24"}
        receipt = {"ok": False, "status": "Unverified"}
        for submitted in (False, None, 1, "true"):
            self.call(tool, args, dict(receipt, submitted=submitted))
        self.call(tool, args, receipt)
        self.call(tool, args, {"status": "Rejected", "submitted": False})
        self.call(
            "check_proposal", {"request_id": "q24"}, dict(receipt, submitted=True)
        )
        self.call("get_squad", {}, dict(receipt, submitted=True))
        self.call(tool, dict(args, operation="list"), dict(receipt, submitted=True))
        self.assertFalse(missing(self.messages, **self.round_opts))
        self.call(
            tool,
            args,
            {
                "ok": False,
                "status": "Failed",
                "submitted": False,
                "message": "Could not execute 'available_youth': Action not found in menu.",
            },
        )
        self.assertEqual(
            list(missing(self.messages, **self.round_opts)),
            [(tool, "available_youth", "Failed")],
        )

    def test_unverified_squad_writes_count_each_request_once(self):
        tool = "move_player_squad"
        args = {
            "operation": "available_youth",
            "player_id": 42,
            "request_id": "q24",
            "availability_path": "Squad>Youth>45 minutes",
        }
        rid = "a" * 32 + ".q24"
        receipt = {
            "ok": False,
            "status": "Unverified",
            "submitted": True,
            "requestId": rid,
            "requestSaveBranchKey": "main",
        }
        self.call(tool, args, receipt)
        self.call("check_proposal", {"request_id": "q24"}, receipt)
        self.call(tool, dict(args, request_id=rid), dict(receipt, journalReplay=True))
        self.call(tool, dict(args, request_id="q25"), {"status": "Applied"})
        ((message, info),) = missing(self.messages, **self.round_opts).values()
        self.assertEqual(message, 1)
        self.assertIn("player_id=42 request_id=q24", info)
        self.call(
            tool,
            dict(args, request_id="q26"),
            dict(receipt, requestId="a" * 32 + ".q26"),
        )
        self.assertEqual(len(missing(self.messages, **self.round_opts)), 2)
        self.call(
            "report_issue",
            {"tool_name": tool, "title": "available_youth 42 q24"},
            {"ok": True, "issueId": "abcdef0123"},
        )
        ((_, info),) = missing(self.messages, **self.round_opts).values()
        self.assertIn("request_id=q26", info)

    def test_unavailable_contract_length_does_not_depend_on_a_later_offer(self):
        tool = "propose_contract_offer"

        def trial(years, status, submitted):
            pid = str(years) * 10
            self.call(
                tool,
                {"operation": "submit_offer", "player_id": 42, "length_years": years},
                {"status": "Processing", "proposalId": pid},
            )
            self.call(
                "check_proposal",
                {"proposal_id": pid},
                {
                    "proposalId": pid,
                    "status": status,
                    "steps": [{"status": status, "submittedToGame": submitted}],
                },
            )

        trial(3, "Rejected", False)
        self.assertFalse(missing(self.messages, **self.round_opts))
        trial(4, "Applied", True)
        self.assertFalse(missing(self.messages, **self.round_opts))

        # A different proposal for the same player cannot settle an uncertain write.
        for submitted in (False, True):
            self.messages.clear()
            trial(3, "Unverified", submitted)
            trial(4, "Applied", True)
            self.assertEqual(
                list(missing(self.messages, **self.round_opts)),
                [(tool, "submit_offer", "Unverified")],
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

    def test_renewal_lock_does_not_cover_another_player_or_submission(self):
        from dispatch_proof import RENEWAL_MENU, TRANSFER_LOCK

        tool = "propose_contract_offer"
        args = {"operation": "start_renewal", "player_id": 42, "player_name": "Lee"}
        reply = {
            "status": "Failed",
            "ok": False,
            "totalSteps": 1,
            "completedSteps": 0,
            "firstFailedStep": 1,
            "saveBranchKey": "main",
            "proposalId": "a" * 10,
            "steps": [
                {
                    "kind": "ManageContractOffer",
                    "status": "Failed",
                    "submittedToGame": False,
                    "message": f"{RENEWAL_MENU}'Lee' on 2033-05-29 (CanContinue). {TRANSFER_LOCK}",
                    "evidence": {
                        "operation": "start_renewal",
                        "requestedPlayerId": 42,
                        "offerSubmitted": None,
                    },
                }
            ],
        }
        self.call(tool, args, reply)
        self.assertFalse(missing(self.messages, **self.round_opts))
        for key, value in (
            ("saveBranchKey", "other"),
            ("ok", True),
            ("submitted", True),
            ("totalSteps", True),
            ("steps.0.kind", "ManageStaffAction"),
            ("steps.0.evidence.operation", "submit_offer"),
            ("steps.0.evidence.requestedPlayerId", 43),
            ("steps.0.evidence.observedPlayerId", 43),
            ("steps.0.evidence.offerSubmitted", True),
        ):
            with self.subTest(key=key):
                self.messages.clear()
                self.call(tool, args, reply)
                self.change_field(1, key, value)
                self.assertTrue(missing(self.messages, **self.round_opts))

        for player in (None, 42):
            reply["steps"][0]["evidence"]["requestedPlayerId"] = player
            for label in ("Lee", "Another"):
                self.messages.clear()
                self.call(
                    tool, {"operation": "start_renewal", "player_name": label}, reply
                )
                self.assertEqual(
                    bool(missing(self.messages, **self.round_opts)), label != "Lee"
                )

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

    def registration(self, *, closed=False, inbox=False):
        self.messages.clear()
        tool = "propose_registration_and_numbers"
        draft = "draft League [1,23]"
        scope = "a" * 32 + "."
        for operation, pid, req in [
            ("register", "1111111111", "edit"),
            ("confirm", "2222222222", "send"),
        ]:
            args = {
                "section": "registration",
                "operation": operation,
                "request_id": req,
            }
            receipt = {
                "proposalId": pid,
                "requestId": scope + req,
                "saveBranchKey": "main",
                "totalSteps": 1,
            }
            self.call(tool, args, dict(receipt, ok=True, status="Processing"))
            applied = operation == "register"
            status = "Applied" if applied else "Unverified"
            step = {"status": status, "submittedToGame": True, "readbackBefore": draft}
            if applied:
                step["readbackAfter"] = (
                    draft
                    + ", allRulesMet=False, canConfirm=True, selected=2/3, rules=[]"
                )
            self.call(
                "check_proposal",
                {"proposal_id": pid},
                dict(
                    receipt,
                    ok=applied,
                    status=status,
                    timing={"name": tool, "proposalId": pid},
                    steps=[step],
                    completedSteps=int(applied),
                    firstFailedStep=None if applied else 1,
                ),
            )
        flow = {
            "isLoaded": True,
            "saveBranchKey": "main",
            "clubName": "A",
            "currentDate": "2032-07-01",
        }
        seen = dict(
            flow,
            stage="Dialog",
            mustRespondCount=1,
            activeDialog={
                "title": "请确定",
                "isOpen": True,
                "body": "提交这个阵容名单吗?",
                "dialogKey": "dialog",
                "primaryLabel": "确定",
            },
        )
        if inbox:
            self.call(
                "respond_inbox_message",
                {
                    "action_id": "确定选择",
                    "expected_subject": "转会截止日已过",
                    "message_id": "42",
                    "request_id": "mail",
                },
                {
                    "ok": True,
                    "status": "Applied",
                    "submitted": True,
                    "message": "Submitted '确定选择' on '转会截止日已过': mustRespond 1->0.",
                    "readbackAfter": "mustRespond 1->0",
                    "messageId": "42",
                    "flowState": seen,
                    "requestId": scope + "mail",
                    "requestSaveBranchKey": "main",
                },
            )
        else:
            self.call("get_game_flow_state", {}, {"ok": True, "data": seen})
        self.call(
            "respond_dialog",
            {
                "request_id": "yes",
                "action": "primary",
                "expected_dialog_key": "dialog",
                "expected_title": "请确定",
            },
            {
                "ok": True,
                "status": "Applied",
                "submitted": True,
                "requestId": scope + "yes",
                "requestSaveBranchKey": "main",
                "readbackBefore": "请确定 (body=提交这个阵容名单吗?, buttons=确定/取消)",
                "readbackAfter": "Closed",
                "flowState": dict(
                    flow, stage="Daily", canContinue=True, mustRespondCount=0
                ),
            },
        )
        players = [{"playerId": i, "isRegistered": i != 8} for i in (23, 8, 1)]
        page = {
            "isPageOpen": not closed,
            "competitionName": "" if closed else "League",
            "players": [] if closed else players,
            "hasUnconfirmedChanges": False,
        }
        self.call(
            "get_registration_and_numbers",
            {"section": "registration", "allow_navigation": False},
            {"ok": True, "data": page},
        )

    def change_field(self, row, field, value):
        message = self.messages[row]
        if message["role"] == "tool":
            data = json.loads(json.loads(message["content"])["result"])
        else:
            calls = json.loads(message["tool_calls"])
            data = json.loads(calls[0]["function"]["arguments"])
        parts = field.split(".")
        item = data
        for key in parts[:-1]:
            item = item[int(key) if key.isdigit() else key]
        key = parts[-1]
        item[int(key) if key.isdigit() else key] = value
        if message["role"] == "tool":
            message["content"] = json.dumps({"result": json.dumps(data)})
        else:
            calls[0]["function"]["arguments"] = json.dumps(data)
            message["tool_calls"] = json.dumps(calls)

    def test_registration_requires_scoped_serial_primary_and_exact_final_roster(self):
        for inbox in (True, False):
            self.registration(inbox=inbox)
            self.assertFalse(missing(self.messages, **self.round_opts))
            self.assertTrue(missing(self.messages[:-1], **self.round_opts))
            self.assertTrue(missing(self.messages))
            self.assertTrue(
                missing(self.messages, **dict(self.round_opts, branch="other"))
            )
        for row, field, value in (
            (4, "section", "shirt_numbers"),
            (4, "expected_competition", "Cup"),
            (5, "requestId", "other"),
            (6, "proposal_id", "1111111111"),
            (7, "saveBranchKey", "other"),
            (7, "steps.0.submittedToGame", False),
            (7, "steps.0.readbackBefore", "draft Cup [1,23]"),
            (7, "totalSteps", 2),
            (9, "data.activeDialog.body", "提交这个交易吗?"),
            (10, "expected_dialog_key", "different"),
            (10, "action", "secondary"),
            (11, "submitted", False),
            (11, "readbackAfter", "Open"),
            (11, "flowState.currentDate", "2032-07-02"),
            (11, "requestId", "yes"),
            (11, "flowState.mustRespondCount", 1),
            (12, "section", "shirt_numbers"),
            (13, "data.hasUnconfirmedChanges", True),
            (13, "data.competitionName", "Cup"),
            (13, "data.players.1.isRegistered", True),
            (13, "data.players.0.playerId", 22),
            (13, "data.players.1.playerId", 1),
            (13, "data.players.0.isRegistered", None),
        ):
            with self.subTest(field=field):
                self.registration()
                self.change_field(row, field, value)
                self.assertTrue(missing(self.messages, **self.round_opts))

    def test_native_confirmation_requires_its_dialog_and_exact_full_list(self):
        def native():
            self.registration()
            draft = {
                "competition": "League",
                "pageOpen": True,
                "playerCount": 3,
                "playerIds": [1, 8, 23],
                "selectedIds": [1, 23],
                "registeredPlayersCount": 2,
                "hasMadeChanges": True,
                "hasUnconfirmedChanges": True,
                "allRulesMet": False,
            }
            self.change_field(
                7, "receiptSource", "cached"
            )  # first query of a completed proposal
            self.change_field(7, "steps.0.kind", "ManageSquadRegistration")
            self.change_field(7, "steps.0.readbackUnsupported", True)
            self.change_field(
                7,
                "steps.0.readbackAfter",
                "draft League [1,23], allRulesMet=False, canConfirm=True, selected=2/3, rules=[pending]",
            )
            self.change_field(
                7,
                "steps.0.evidence",
                {
                    "operation": "confirm",
                    "before": draft,
                    "after": draft,
                    "confirmClicked": True,
                    "dialogAccepted": False,
                    "dialogKey": "dialog",
                },
            )
            self.change_field(11, "receiptSource", "execution")
            self.change_field(11, "readbackUnsupported", False)
            self.change_field(12, "allow_navigation", True)
            for key, value in (
                ("hasMadeChanges", False),
                ("registeredPlayersCount", 2),
                ("rules", ["pending"]),
                ("allRulesMet", False),
                ("canConfirm", False),
            ):
                self.change_field(13, "data." + key, value)

        native()
        self.assertFalse(missing(self.messages, **self.round_opts))
        for row, key, value in (
            (5, "submitted", True),
            (7, "journalReplay", True),
            (7, "receiptSource", "journal"),
            (7, "steps.0.kind", "ManageShirtNumbers"),
            (7, "steps.0.evidence.dialogKey", "another"),
            (7, "steps.0.evidence.confirmClicked", False),
            (7, "steps.0.evidence.dialogAccepted", True),
            (7, "steps.0.evidence.before.selectedIds", [1, 8]),
            (7, "steps.0.evidence.after.playerIds", [1, 9, 23]),
            (9, "transient", True),
            (11, "receiptSource", "cached"),
            (11, "flowStateNeedsRefresh", True),
            (12, "allow_navigation", False),
            (13, "data.registeredPlayersCount", 1),
            (13, "data.hasMadeChanges", None),
            (13, "data.players.1.playerId", 88),
        ):
            with self.subTest(row=row, key=key):
                native()
                self.change_field(row, key, value)
                self.assertTrue(missing(self.messages, **self.round_opts))

    def test_registration_snapshot_preserves_draft_ids_counts_and_rules(self):
        # The check can include the draft while FM waits for the list dialog.
        rules = ["报名人数下限: 2/1 最少 (OK)", "所有球员:  (NOT MET)"]
        snapshot = (
            "draft League [1,23], allRulesMet=False, canConfirm=True, "
            "selected=2/3, rules=[报名人数下限: 2/1 最少 (OK); 所有球员:  (NOT MET)]"
        )

        def pending():
            self.registration()
            self.change_field(7, "steps.0.readbackAfter", snapshot)
            self.change_field(13, "data.allRulesMet", False)
            self.change_field(13, "data.canConfirm", True)
            self.change_field(13, "data.rules", rules)

        pending()
        self.assertFalse(missing(self.messages, **self.round_opts))
        self.assertTrue(missing(self.messages[:-2], **self.round_opts))
        for bad in (
            snapshot.replace("League", "Cup"),
            snapshot.replace("[1,23]", "[1,8]"),
            snapshot.replace("2/3", "1/3"),
            snapshot.replace("2/3", "2/4"),
            snapshot.replace("canConfirm=True", "canConfirm=False"),
            snapshot.split(", rules")[0],
            snapshot + " extra",
            False,
        ):
            with self.subTest(snapshot=bad):
                pending()
                self.change_field(7, "steps.0.readbackAfter", bad)
                self.assertTrue(missing(self.messages, **self.round_opts))
        for row, field, value in (
            (7, "steps.0.readbackBefore", "draft League [1,8]"),
            (10, "expected_dialog_key", "different"),
            (11, "flowState.mustRespondCount", 1),
            (13, "data.hasUnconfirmedChanges", True),
            (13, "data.players.0.isRegistered", False),
            (13, "data.allRulesMet", True),
            (13, "data.allRulesMet", "False"),
            (13, "data.canConfirm", None),
            (13, "data.canConfirm", 0),
            (13, "data.rules", rules[::-1]),
            (13, "data.rules", [None]),
            (13, "data.rules", None),
        ):
            with self.subTest(field=field, value=value):
                pending()
                self.change_field(row, field, value)
                self.assertTrue(missing(self.messages, **self.round_opts))
        self.registration(closed=True)
        self.change_field(7, "steps.0.readbackAfter", snapshot)
        self.assertTrue(missing(self.messages, **self.round_opts))

    def test_closed_registration_page_alone_is_not_confirmation(self):
        self.registration(closed=True)
        self.assertFalse(missing(self.messages, **self.round_opts))
        self.assertTrue(missing(self.messages[4:], **self.round_opts))
        self.registration(closed=True, inbox=True)
        self.assertTrue(missing(self.messages, **self.round_opts))
        for row, field, value in (
            (
                3,
                "steps.0.readbackAfter",
                "draft League [1], allRulesMet=True, canConfirm=True, selected=1/3,",
            ),
            (3, "steps.0.submittedToGame", False),
            (9, "data.mustRespondCount", 0),
            (12, "allow_navigation", True),
            (13, "data.isPageOpen", None),
        ):
            self.registration(closed=True)
            self.change_field(row, field, value)
            self.assertTrue(missing(self.messages, **self.round_opts), field)

    def test_registration_never_masks_interleaving_duplicate_or_explicit_fault(self):
        self.registration()
        self.call("get_status", {}, {"ok": True})
        self.messages = self.messages[:8] + self.messages[-2:] + self.messages[8:-2]
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.registration()
        self.call("respond_dialog", {"request_id": "yes"}, {"status": "Applied"})
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.registration()
        self.call(
            "get_status",
            {},
            {"ok": True},
            "【工具故障】propose_registration_and_numbers 名单异常",
        )
        self.assertTrue(missing(self.messages, **self.round_opts))

    def revised_registration(self, *, compact=False, repeat=True):
        self.registration()
        sample = self.messages
        self.messages = []
        old = "draft League [1]"
        new = "draft League [1,23]"

        def snapshot(draft, count):
            return f"{draft}, allRulesMet=False, canConfirm=True, selected={count}/3, rules=[pending]"

        def emit(index, **changes):
            fn = json.loads(sample[index]["tool_calls"])[0]["function"]
            args = json.loads(fn["arguments"])
            data = json.loads(json.loads(sample[index + 1]["content"])["result"])
            for key, value in changes.items():
                args[key] = value
            if index in (0, 4):
                args["expected_competition"] = "League"
            if index in (8, 10):
                state = data["data"] if index == 8 else data["flowState"]
                state.update(activeScreen="Registration", isDuringMatch=False)
            self.call(fn["name"].removeprefix(PREFIX), args, data)

        def read(added):
            players = [
                {
                    "playerId": i,
                    "name": str(i),
                    "isEligible": True,
                    "isRegistered": i == 1 or added and i == 23,
                }
                for i in (23, 8, 1)
            ]
            self.call(
                "get_registration_and_numbers",
                {"section": "registration", "allow_navigation": True},
                {
                    "ok": True,
                    "data": {
                        "competitionName": "League",
                        "isPageOpen": True,
                        "hasUnconfirmedChanges": not added,
                        "isWindowOpen": True,
                        "canConfirm": True,
                        "allRulesMet": False,
                        "rules": ["pending"],
                        "players": players if added else players[::-1],
                    },
                },
            )

        def check():
            emit(6)
            self.change_field(-1, "steps.0.readbackBefore", old)
            self.change_field(-1, "steps.0.readbackAfter", snapshot(old, 1))

        read(False)  # 1
        emit(4)
        check()  # 5
        emit(8)
        emit(10)
        read(False)  # 11
        if repeat:
            self.call("get_screen_snapshot", {"section": "all"}, {"ok": True})
            check()  # 15
            self.call("get_screen_snapshot", {"section": "text"}, {"ok": True})
        if compact:
            self.messages[5]["content"] = (
                "[Duplicate tool output — same content as a more recent call] — full result: local"
            )
            if repeat:
                self.messages[17]["content"] = (
                    "[mcp__fm27__get_screen_snapshot] truncated"
                )
        emit(0, player_ids="23")
        emit(2)
        self.change_field(-1, "steps.0.readbackBefore", old)
        self.change_field(-1, "steps.0.readbackAfter", snapshot(new, 2))
        flow = json.loads(json.loads(self.messages[9]["content"])["result"])[
            "flowState"
        ]
        flow.update(activeDialog=None, activeConversationType=None, matchId=None)
        self.call("get_game_flow_state", {}, {"ok": True, "data": flow})
        emit(4, request_id="final")
        self.change_field(-1, "requestId", "a" * 32 + ".final")
        self.change_field(-1, "proposalId", "3333333333")
        emit(6, proposal_id="3333333333")
        self.change_field(-1, "requestId", "a" * 32 + ".final")
        self.change_field(-1, "proposalId", "3333333333")
        self.change_field(-1, "timing.proposalId", "3333333333")
        self.change_field(-1, "steps.0.readbackAfter", snapshot(new, 2))
        emit(8)
        emit(10, request_id="again")
        self.change_field(-1, "requestId", "a" * 32 + ".again")
        read(True)  # 33

    def reopened_registration(self, next_day=False):
        self.revised_registration(repeat=False)
        # Re-emit just one edit, one confirm and the expected roster with fresh IDs.
        rows = self.messages[10:16] + self.messages[18:]
        self.messages = []
        for call, reply in zip(rows[::2], rows[1::2], strict=True):
            fn = json.loads(call["tool_calls"])[0]["function"]
            self.call(
                fn["name"].removeprefix(PREFIX),
                json.loads(fn["arguments"]),
                json.loads(json.loads(reply["content"])["result"]),
            )
        self.change_field(1, "data.canUndoChanges", True)
        self.change_field(11, "data.mustRespondCount", 0)
        self.change_field(11, "stateEpoch", "game")
        self.change_field(11, "transient", False)
        self.change_field(13, "flowState.blockers", [])
        self.change_field(13, "flowState.isSaving", False)
        self.change_field(13, "flowState.isProcessing", False)
        self.change_field(15, "data.hasUnconfirmedChanges", True)
        page = json.loads(json.loads(self.messages[15]["content"])["result"])["data"]
        flow = {
            "stage": "Daily",
            "isLoaded": True,
            "isSaving": False,
            "isProcessing": False,
            "isDuringMatch": False,
            "saveBranchKey": "main",
            "clubName": "A",
            "currentDate": "2032-07-02" if next_day else "2032-07-01",
            "activeScreen": "Portal",
            "activeDialog": None,
            "activeConversationType": None,
            "canContinue": True,
            "mustRespondCount": 0,
            "blockers": [],
        }

        if next_day:
            self.call(
                "advance_game",
                {"request_id": "next"},
                {
                    "ok": True,
                    "requestId": "a" * 32 + ".next",
                    "requestSaveBranchKey": "main",
                    "status": "Applied",
                    "submitted": True,
                    "daysElapsed": 1,
                    "flowState": flow,
                },
            )
        else:
            self.call(
                "navigate_to_screen",
                {"screen": "portal"},
                {
                    "ok": True,
                    "data": {"screen": "portal", "navigated": True, "pageReady": True},
                },
            )

        def observe():
            self.call(
                "get_game_flow_state",
                {},
                {"ok": True, "transient": False, "stateEpoch": "game", "data": flow},
            )

        observe()
        self.call(
            "get_registration_and_numbers",
            {"section": "registration", "allow_navigation": True},
            {
                "ok": True,
                "data": dict(page, hasUnconfirmedChanges=False, hasMadeChanges=False),
            },
        )
        flow["activeScreen"] = "Registration"
        observe()

    def registration_step_evidence(self, original, draft):
        for row, confirm in ((5, False), (9, True)):
            self.change_field(row, "steps.0.kind", "ManageSquadRegistration")
            self.change_field(row, "steps.0.readbackUnsupported", confirm)
            self.change_field(
                row,
                "steps.0.evidence",
                {
                    "operation": "confirm" if confirm else "register",
                    "before": draft if confirm else original,
                    "after": draft,
                    "confirmClicked": confirm,
                    "dialogKey": "dialog" if confirm else None,
                    "dialogAccepted": False,
                },
            )
        self.change_field(13, "receiptSource", "execution")
        self.change_field(13, "readbackUnsupported", False)

    def clean_registration_additions(self, *, paired=True):
        self.reopened_registration()
        original = "draft League [1]"
        changed = "draft League [1,8,23]"
        snapshot = (
            changed
            + ", allRulesMet=False, canConfirm=True, selected=3/3, rules=[pending]"
        )
        self.change_field(2, "player_ids", "23,8")
        for row in (1, 15, 21):
            self.change_field(row, "data.hasUnconfirmedChanges", row == 15)
            self.change_field(row, "data.hasMadeChanges", None if row == 15 else False)
            self.change_field(row, "data.registeredPlayersCount", 1 if row == 1 else 3)
            if row != 1:
                self.change_field(row, "data.players.1.isRegistered", True)
        self.change_field(
            15,
            "data.note",
            "Registration editor or selected IDs could not be verified. Treat the selection as a possible draft.",
        )
        fn = json.loads(self.messages[14]["tool_calls"])
        fn[0]["function"]["arguments"] = json.dumps({"section": "registration"})
        self.messages[14]["tool_calls"] = json.dumps(fn)

        def evidence(edited):
            return {
                "pageOpen": True,
                "competition": "League",
                "playerCount": 3,
                "selectedIds": [1, 8, 23] if edited else [1],
                "registeredPlayersCount": 3 if edited else 1,
                "allRulesMet": False,
                "hasMadeChanges": edited,
                "hasUnconfirmedChanges": edited,
            }

        self.registration_step_evidence(evidence(False), evidence(True))
        for row, before in ((5, original), (9, changed)):
            self.change_field(row, "steps.0.readbackBefore", before)
            self.change_field(row, "steps.0.readbackAfter", snapshot)
        for rev, row in enumerate((11, 19, 23), start=1):
            self.change_field(row, "stateRev", rev)
            self.change_field(row, "data.continueState", "CanContinue")
        for key, value in (
            ("canContinue", False),
            ("isProcessing", False),
            ("isSaving", False),
            ("mustRespondGrouping", "0"),
            ("blockers", [{"kind": "Dialog"}]),
            ("activeDialog.buttons", ["确定", "取消"]),
        ):
            self.change_field(11, "data." + key, value)
        self.change_field(13, "flowState.mustRespondGrouping", "0")
        self.change_field(13, "flowState.continueState", "CanContinue")
        if paired:
            self.call(
                "get_training",
                {"section": "overview", "include_individual": True},
                {"ok": True, "data": {"matchesThisWeek": 1}},
            )
            first, second = self.messages[22], self.messages.pop(24)
            first["tool_calls"] = json.dumps(
                json.loads(first["tool_calls"]) + json.loads(second["tool_calls"])
            )

    def test_clean_additions_require_the_same_reopened_list_and_dialog(self):
        for paired in (True, False):
            self.clean_registration_additions(paired=paired)
            self.assertFalse(missing(self.messages, **self.round_opts))
            self.assertTrue(missing(self.messages[:22], **self.round_opts))
        for row, field, value in (
            (0, "allow_navigation", False),
            (1, "data.hasMadeChanges", True),
            (1, "data.hasUnconfirmedChanges", True),
            (2, "player_ids", "8"),
            (2, "player_ids", "8,23,23"),
            (5, "steps.0.evidence.before.playerIds", [1, 9, 23]),
            (9, "steps.0.evidence.after.playerIds", [True, 8, 23]),
            (5, "steps.0.evidence.before.selectedIds", [8]),
            (5, "steps.0.evidence.after.registeredPlayersCount", 2),
            (9, "steps.0.evidence.dialogKey", "another"),
            (9, "steps.0.evidence.confirmClicked", False),
            (9, "steps.0.evidence.dialogAccepted", True),
            (9, "steps.0.evidence.after.selectedIds", [1, 23]),
            (11, "data.activeDialog.body", "其他操作"),
            (13, "receiptSource", "cached"),
            (14, "allow_navigation", False),
            (15, "data.hasMadeChanges", True),
            (15, "data.players.0.name", "other"),
            (15, "data.registeredPlayersCount", 4),
            (19, "stateEpoch", "other"),
            (20, "allow_navigation", False),
            (21, "data.hasUnconfirmedChanges", True),
            (21, "data.hasMadeChanges", True),
            (21, "data.registeredPlayersCount", 2),
            (21, "data.players.2.isRegistered", False),
            (21, "data.competitionName", "Cup"),
            (23, "stateRev", 2),
            (24, "ok", False),
            (24, "data.saveBranchKey", "other"),
            (23, "data.saveBranchKey", "other"),
            (23, "data.currentDate", "2032-07-03"),
        ):
            with self.subTest(row=row, field=field):
                self.clean_registration_additions()
                self.change_field(row, field, value)
                self.assertTrue(missing(self.messages, **self.round_opts))

    def test_reopened_roster_ids_are_present_on_all_four_snapshots_or_none(self):
        self.clean_registration_additions()
        self.assertFalse(missing(self.messages, **self.round_opts))
        for i, (row, phase) in enumerate(
            ((5, "before"), (5, "after"), (9, "before"), (9, "after"))
        ):
            self.change_field(row, f"steps.0.evidence.{phase}.playerIds", [1, 8, 23])
            self.assertEqual(bool(missing(self.messages, **self.round_opts)), i != 3)

    def test_proving_one_of_two_lists_preserves_the_other_issue_key(self):
        self.clean_registration_additions(paired=False)
        for i in (6, 8):
            fn = json.loads(self.messages[i]["tool_calls"])[0]["function"]
            args = (
                fn["arguments"]
                .replace("final", "next")
                .replace("3333333333", "4444444444")
            )
            raw = (
                self.messages[i + 1]["content"]
                .replace(".final", ".next")
                .replace("3333333333", "4444444444")
            )
            self.call(
                fn["name"].removeprefix(PREFIX),
                json.loads(args),
                json.loads(json.loads(raw)["result"]),
            )
        one = missing(self.messages, **self.round_opts)
        self.change_field(21, "data.hasMadeChanges", True)
        both = missing(self.messages, **self.round_opts)
        self.assertEqual(len(both), 2)
        remaining = (
            "propose_registration_and_numbers",
            "confirm",
            "Unverified",
            "4444444444",
        )
        self.assertEqual(one, {remaining: both[remaining]})
        self.assertEqual(
            list(missing(self.messages[24:], **self.round_opts)), [remaining[:3]]
        )

    def test_dirty_reopen_or_unordered_last_read_is_not_confirmation(self):
        self.clean_registration_additions()
        self.messages[23], self.messages[24] = self.messages[24], self.messages[23]
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.clean_registration_additions()
        self.messages.pop()
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.clean_registration_additions()
        self.call("respond_dialog", {"request_id": "again"}, {"status": "Applied"})
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.clean_registration_additions(paired=False)
        for row in (1, 15, 21):
            self.change_field(row, "data.hasMadeChanges", True)
            self.change_field(row, "data.hasUnconfirmedChanges", True)
        self.call(
            "navigate_to_screen",
            {"screen": "portal"},
            {
                "ok": True,
                "data": {"navigated": True, "pageReady": True, "screen": "portal"},
            },
        )
        self.call(
            "get_registration_and_numbers",
            {"section": "registration"},
            json.loads(json.loads(self.messages[21]["content"])["result"]),
        )
        self.assertTrue(missing(self.messages, **self.round_opts))

    def test_unknown_daily_draft_needs_a_new_clean_editor(self):
        for next_day in (False, True):
            self.reopened_registration(next_day)
            self.assertFalse(missing(self.messages, **self.round_opts))
            for stop in (16, 18, 20, 22):
                self.assertTrue(missing(self.messages[:stop], **self.round_opts))
        for row, key, value in (
            (1, "data.canUndoChanges", False),
            (1, "data.hasMadeChanges", True),
            (2, "player_ids", "23,8"),
            (5, "steps.0.readbackAfter", "wrong"),
            (6, "expected_competition", "Cup"),
            (11, "data.activeDialog.dialogKey", "bad"),
            (11, "stateEpoch", "old"),
            (12, "expected_dialog_key", "bad"),
            (13, "flowState.blockers", ["Dialog"]),
            (14, "allow_navigation", False),
            (15, "data.hasMadeChanges", True),
            (15, "data.players.1.name", "other"),
            (17, "data.pageReady", False),
            (19, "data.activeScreen", "Registration"),
            (19, "data.activeDialog", {"isOpen": True}),
            (19, "data.saveBranchKey", "other"),
            (20, "allow_navigation", False),
            (21, "data.hasMadeChanges", None),
            (21, "data.hasMadeChanges", True),
            (21, "data.hasUnconfirmedChanges", True),
            (21, "data.rules", ["changed"]),
            (21, "data.competitionName", "Cup"),
            (21, "data.players.0.isRegistered", False),
            (23, "data.mustRespondCount", 1),
            (23, "data.activeScreen", "Portal"),
            (23, "data.currentDate", "2032-07-02"),
            (23, "stateEpoch", "other"),
        ):
            with self.subTest(row=row, key=key):
                self.reopened_registration()
                self.change_field(row, key, value)
                self.assertTrue(missing(self.messages, **self.round_opts))
        for key, value in (
            ("submitted", False),
            ("requestId", "wrong"),
            ("daysElapsed", 2),
            ("flowState.currentDate", "2032-07-01"),
        ):
            self.reopened_registration(next_day=True)
            self.change_field(17, key, value)
            self.assertTrue(missing(self.messages, **self.round_opts))

    def deadline_registration(self, *, repeated):
        # Reuse the two independent confirmations without the intervening edit.
        self.revised_registration(repeat=False)
        rows, self.messages = self.messages, []

        def result(i):
            return json.loads(json.loads(rows[i]["content"])["result"])

        def emit(i, **changes):
            fn = json.loads(rows[i]["tool_calls"])[0]["function"]
            self.call(
                fn["name"].removeprefix(PREFIX),
                json.loads(fn["arguments"]),
                dict(result(i + 1), **changes),
            )

        page = result(1)["data"]
        page.update(
            registeredPlayersCount=1,
            canUndoChanges=True,
            hasMadeChanges=True,
            additionalRules=["exemption"],
        )
        flow = result(9)["flowState"]
        flow.update(
            isSaving=False,
            isProcessing=False,
            blockers=[],
            continueState="CanContinue",
            mustRespondGrouping="0",
        )
        dialog = result(7)["data"]["activeDialog"]
        dialog.update(
            buttons=["确定", "取消"], secondaryLabel="取消", cancelLabel="取消"
        )

        def observe(rev, **changes):
            state = dict(flow, activeDialog=None, activeConversationType=None)
            state.update(changes)
            emit(6, stateEpoch="game", transient=False, stateRev=rev, data=state)

        emit(0, data=page)
        if repeated:
            # round_messages keeps all calls but filters non-FM tool responses.
            calls = json.loads(self.messages[0]["tool_calls"])
            guide = {
                "name": "skill_view",
                "arguments": json.dumps(
                    {
                        "name": "fm27-career-project",
                        "file_path": "references/registration.md",
                    }
                ),
            }
            calls.insert(0, {"id": "guide", "function": guide})
            self.messages[0]["tool_calls"] = json.dumps(calls)
        page["players"].reverse()
        for start in [2, 18] if repeated else [2]:
            emit(start)
            emit(start + 2, steps=result(5)["steps"])
            blockers = [{"kind": "Dialog"}]
            if start == 2:
                blockers.append({"kind": "NativeResponseRequired", "groupingCode": "1"})
            observe(
                181 if start == 2 else 183,
                stage="Dialog",
                activeDialog=dialog,
                canContinue=False,
                mustRespondGrouping="1" if start == 2 else "0",
                continueState="NeedAction" if start == 2 else "CanContinue",
                blockers=blockers,
            )
            emit(start + 6, flowState=flow)
            if start == 18:
                del page["hasMadeChanges"]  # the old editor could not read back IDs
            emit(0, data=page)
        self.call(
            "navigate_to_screen",
            {"screen": "portal"},
            {
                "ok": True,
                "data": {
                    "screen": "portal",
                    "navigated": True,
                    "pageReady": True,
                    "route": "primary-tab",
                },
            },
        )
        if not repeated:
            observe(183, activeScreen="Portal")
        page["players"].reverse()
        emit(0, data=dict(page, hasMadeChanges=False, hasUnconfirmedChanges=False))
        if not repeated:
            observe(184)

    def test_deadline_registration_requires_a_fresh_verified_list(self):
        for repeated in (False, True):
            self.deadline_registration(repeated=repeated)
            self.assertFalse(missing(self.messages, **self.round_opts))
            for end in range(22 if repeated else 12, len(self.messages), 2):
                self.assertEqual(
                    len(missing(self.messages[:end], **self.round_opts)),
                    2 if repeated else 1,
                )
            self.assertTrue(
                missing(self.messages, **dict(self.round_opts, branch="other"))
            )
            self.call(
                "get_status",
                {},
                {"ok": True},
                "【工具故障】propose_registration_and_numbers 名单异常",
            )
            self.assertIn(
                ("propose_registration_and_numbers", "", "助教报告工具异常"),
                missing(self.messages, **self.round_opts),
            )

    def test_deadline_registration_rejects_conflicting_evidence(self):
        # Each row number is relative to its own serial or historical sequence.
        single = [
            (1, "data.hasMadeChanges", None),
            (1, "data.canUndoChanges", False),
            (3, "saveBranchKey", "other"),
            (5, "steps.0.readbackAfter", ""),
            (7, "data.activeDialog.buttons", ["取消", "确定"]),
            (7, "data.blockers.1.groupingCode", "0"),
            (7, "data.continueState", "CanContinue"),
            (7, "data.mustRespondGrouping", "0"),
            (7, "data.blockers", [{"kind": "Dialog"}]),
            (8, "action", "secondary"),
            (9, "flowState.blockers", [{"kind": "Dialog"}]),
            (11, "data.players.1.name", "other"),
            (13, "data.pageReady", False),
            (15, "data.activeScreen", "Registration"),
            (15, "data.currentDate", "2032-07-02"),
            (16, "allow_navigation", False),
            (17, "data.hasMadeChanges", None),
            (17, "data.registeredPlayersCount", 2),
            (19, "stateEpoch", "other"),
            (19, "data.clubName", "B"),
            (19, "data.activeScreen", "Portal"),
            (19, "data.activeDialog", {"isOpen": True}),
        ]
        repeated = [
            (1, "data.players.0.isRegistered", False),
            (2, "expected_competition", "Cup"),
            (4, "proposal_id", "3333333333"),
            (5, "steps.0.submittedToGame", False),
            (7, "data.activeDialog.body", "提交这个交易吗?"),
            (9, "flowState.mustRespondGrouping", "1"),
            (11, "data.rules", []),
            (12, "operation", "register"),
            (15, "steps.0.readbackBefore", "draft League [8]"),
            (15, "requestId", "wrong"),
            (17, "stateRev", 181),
            (17, "stateEpoch", "other"),
            (17, "transient", True),
            (17, "data.continueState", "NeedAction"),
            (17, "data.mustRespondGrouping", "1"),
            (18, "expected_dialog_key", "other"),
            (19, "readbackAfter", "Open"),
            (19, "flowState.isSaving", True),
            (21, "data.players.1.playerId", 9),
            (23, "data.navigated", False),
            (25, "data.competitionName", "Cup"),
            (25, "data.additionalRules", []),
            (25, "data.players.0.isRegistered", False),
            (25, "data.hasMadeChanges", True),
            (25, "data.hasUnconfirmedChanges", True),
            (25, "data.note", "Cannot verify the editor"),
        ]
        for repeat, changes in ((False, single), (True, repeated)):
            for row, key, value in changes:
                with self.subTest(repeated=repeat, row=row, key=key):
                    self.deadline_registration(repeated=repeat)
                    self.change_field(row, key, value)
                    self.assertEqual(
                        len(missing(self.messages, **self.round_opts)),
                        2 if repeat else 1,
                    )

    def test_deadline_registration_requires_independent_serial_proposals(self):
        for name in ("terminal", PREFIX + "advance_game", PREFIX + "get_player_detail"):
            self.deadline_registration(repeated=True)
            calls = json.loads(self.messages[0]["tool_calls"])
            calls[0]["function"]["name"] = name
            self.messages[0]["tool_calls"] = json.dumps(calls)
            self.assertEqual(len(missing(self.messages, **self.round_opts)), 2)
        self.deadline_registration(repeated=True)
        self.call("advance_game", {}, {"status": "Applied"})
        self.messages = self.messages[:12] + self.messages[-2:] + self.messages[12:-2]
        self.assertEqual(len(missing(self.messages, **self.round_opts)), 2)
        self.deadline_registration(repeated=True)
        self.call("respond_dialog", {"request_id": "yes"}, {"status": "Applied"})
        self.assertEqual(len(missing(self.messages, **self.round_opts)), 2)

    def locked_registration(
        self,
        *,
        navigate=True,
        hide_limits=True,
        initial_count=23,
        submitted_limits=None,
    ):
        self.reopened_registration()
        # The primary answer returned directly to Inbox. No stale page read.
        rows = self.messages
        self.messages = rows[:14] + (rows[16:18] if navigate else []) + rows[20:22]
        competition = "欧洲冠军联赛"
        limits = ["增补球员: 0/3 最多 (OK)", "替换人员: 0/3 最多 (OK)"]

        def page(count):
            pending = count == initial_count
            rules = [
                f"报名人数下限: {count}/15 最少 (OK)",
                f"报名人数上限: {count}/25 最多 (OK)",
                "国内培养青训: 8/8 最少 (OK)",
                "俱乐部青训: 7/4 最少 (OK)",
                "名单里的门将: 1/2 最少 (NOT MET)"
                if pending
                else "名单里的门将: 2/2 最少 (OK)",
                "所有球员:  (NOT MET)",
            ]
            players = [
                {
                    "playerId": i,
                    "name": str(i),
                    "isRegistered": i <= count,
                    "position": "门将" if i in (1, 24) else "中场",
                    "isEligible": True,
                }
                for i in range(1, 42)
            ]
            self.change_field(
                1 if pending else -1,
                "data",
                dict(
                    isPageOpen=True,
                    competitionName=competition,
                    registeredPlayersCount=count,
                    players=players,
                    allRulesMet=False,
                    canConfirm=pending,
                    hasUnconfirmedChanges=pending,
                    canUndoChanges=True,
                    hasMadeChanges=pending,
                    rules=limits + rules if pending or not hide_limits else rules,
                    additionalRules=["豁免条款", f"还能再选入{25 - count}名球员。"],
                    **({"isWindowOpen": True} if pending else {}),
                ),
            )
            draft = f"draft {competition} [{','.join(map(str, range(1, count + 1)))}]"
            self.change_field(5 if pending else 9, "steps.0.readbackBefore", draft)
            if not pending:
                submitted_rules = (submitted_limits or limits) + rules
                for row in (5, 9):
                    self.change_field(
                        row,
                        "steps.0.readbackAfter",
                        f"{draft}, allRulesMet=False, canConfirm=True, selected=24/41, rules=[{'; '.join(submitted_rules)}]",
                    )

        page(initial_count)
        page(24)
        self.change_field(
            2, "player_ids", ",".join(map(str, range(initial_count + 1, 25)))
        )
        for row in (2, 6):
            self.change_field(row, "expected_competition", competition)
        self.change_field(11, "stateRev", 261)
        for key, value in {
            "activeScreen": "Portal",
            "isSaving": False,
            "isProcessing": False,
            "canContinue": False,
            "continueState": "NeedAction",
            "mustRespondGrouping": "1",
            "mustRespondCount": 1,
            "blockers": [
                {"kind": "Dialog"},
                {"kind": "MustRespondMessage", "groupingCode": "1"},
            ],
        }.items():
            self.change_field(11, "data." + key, value)
        self.change_field(11, "data.activeDialog.buttons", ["确定", "取消"])
        self.change_field(13, "flowState.activeScreen", "Inbox")
        self.change_field(13, "flowState.mustRespondGrouping", "0")
        self.change_field(13, "flowState.continueState", "CanContinue")

    def locked_quota_change(
        self,
        addition="增补球员: 1/3 最多 (OK)",
        replacement="替换人员: 0/3 最多 (OK)",
        *,
        include_ids=True,
    ):
        # Two players join the list. FM may count only one against the quota.
        self.locked_registration(
            navigate=False, initial_count=22, submitted_limits=[addition, replacement]
        )

        def evidence(count):
            return {
                "competition": "欧洲冠军联赛",
                "pageOpen": True,
                "playerCount": 41,
                **({"playerIds": list(range(1, 42))} if include_ids else {}),
                "selectedIds": list(range(1, count + 1)),
                "registeredPlayersCount": count,
                "allRulesMet": False,
                "hasMadeChanges": True,
                "hasUnconfirmedChanges": True,
            }

        self.registration_step_evidence(evidence(22), evidence(24))

    def test_locked_quota_can_increase_by_up_to_the_actual_additions(self):
        for old, new in ((0, 1), (0, 2), (1, 3)):
            with self.subTest(old=old, new=new):
                self.locked_quota_change(f"增补球员: {new}/3 最多 (OK)")
                self.change_field(1, "data.rules.0", f"增补球员: {old}/3 最多 (OK)")
                self.assertTrue(missing(self.messages[:-2], **self.round_opts))
                self.assertFalse(missing(self.messages, **self.round_opts))

    def test_locked_quota_must_keep_the_same_limits_order_and_replacement_count(self):
        unchanged = "替换人员: 0/3 最多 (OK)"
        for old, addition, replacement in (
            (0, "增补球员: 3/3 最多 (OK)", unchanged),
            (2, "增补球员: 1/3 最多 (OK)", unchanged),
            (2, "增补球员: 4/3 最多 (OK)", unchanged),
            (0, "增补球员: 1/4 最多 (OK)", unchanged),
            (0, "增补球员: 1/3 最多 (NOT MET)", unchanged),
            (0, "增补球员: 1/3 最多 (OK)", "替换人员: 1/3 最多 (OK)"),
            (0, unchanged, "增补球员: 1/3 最多 (OK)"),
        ):
            with self.subTest(old=old, addition=addition, replacement=replacement):
                self.locked_quota_change(addition, replacement)
                self.change_field(1, "data.rules.0", f"增补球员: {old}/3 最多 (OK)")
                self.assertIn(
                    ("propose_registration_and_numbers", "confirm", "Unverified"),
                    missing(self.messages, **self.round_opts),
                )

    def test_locked_quota_change_requires_native_evidence_for_both_steps(self):
        for row, field, value in (
            (5, "steps.0.evidence", None),
            (5, "steps.0.evidence.operation", "unregister"),
            (5, "steps.0.evidence.before.selectedIds", list(range(1, 25))),
            (5, "steps.0.evidence.before.playerIds", None),
            (5, "steps.0.evidence.after.playerIds.40", 42),
            (5, "steps.0.evidence.after.registeredPlayersCount", 23),
            (9, "steps.0.readbackAfter", ""),
            (9, "steps.0.evidence", None),
            (9, "steps.0.evidence.before.competition", "League"),
            (9, "steps.0.evidence.before.hasMadeChanges", None),
            (9, "steps.0.evidence.before.playerCount", 40),
            (9, "steps.0.evidence.after.pageOpen", False),
            (9, "steps.0.evidence.after.allRulesMet", True),
            (9, "steps.0.evidence.after.hasUnconfirmedChanges", False),
            (9, "steps.0.evidence.after.selectedIds.23", 25),
            (9, "steps.0.evidence.dialogKey", "other"),
            (9, "steps.0.evidence.confirmClicked", False),
            (9, "steps.0.evidence.dialogAccepted", True),
            (9, "journalReplay", True),
            (13, "journalReplay", True),
            (15, "journalReplay", True),
            (15, "data.saveBranchKey", "other"),
            (15, "data.rules.4", "名单里的门将: 1/2 最少 (NOT MET)"),
        ):
            with self.subTest(row=row, field=field):
                self.locked_quota_change()
                self.change_field(row, field, value)
                self.assertIn(
                    ("propose_registration_and_numbers", "confirm", "Unverified"),
                    missing(self.messages, **self.round_opts),
                )

    def test_locked_quota_change_needs_full_ids_even_with_legacy_evidence(self):
        self.locked_quota_change(include_ids=False)
        self.assertIn(
            ("propose_registration_and_numbers", "confirm", "Unverified"),
            missing(self.messages, **self.round_opts),
        )
        for include_ids in (False, True):
            with self.subTest(include_ids=include_ids):
                self.locked_quota_change(
                    "增补球员: 0/3 最多 (OK)", include_ids=include_ids
                )
                self.assertFalse(missing(self.messages, **self.round_opts))
                self.change_field(9, "steps.0.evidence.dialogKey", "other")
                self.assertIn(
                    ("propose_registration_and_numbers", "confirm", "Unverified"),
                    missing(self.messages, **self.round_opts),
                )

    def test_locked_registration_verifies_the_addition_after_inbox_return(self):
        for navigate in (True, False):
            for hide in (True, False):
                with self.subTest(navigate=navigate, hide=hide):
                    self.locked_registration(navigate=navigate, hide_limits=hide)
                    self.assertTrue(missing(self.messages[:-2], **self.round_opts))
                    self.assertFalse(missing(self.messages, **self.round_opts))
                    self.change_field(-1, "data.isWindowOpen", False)
                    self.assertFalse(missing(self.messages, **self.round_opts))

    def test_locked_registration_preserves_unresolved_confirmations(self):
        for row, key, value in (
            (1, "data.rules.0", "增补球员: 0/4 最多 (OK)"),
            (1, "data.registeredPlayersCount", 24),
            (1, "data.players.23.isEligible", False),
            (2, "player_ids", "25"),
            (3, "saveBranchKey", "other"),
            (5, "steps.0.readbackAfter", ""),
            (6, "expected_competition", "League"),
            (9, "requestId", "wrong"),
            (11, "data.mustRespondCount", 0),
            (11, "data.blockers.1.kind", "TransferOffer"),
            (11, "data.activeDialog.buttons", ["取消"]),
            (11, "transient", True),
            (11, "stateEpoch", ""),
            (12, "expected_dialog_key", "other"),
            (13, "flowState.mustRespondGrouping", "1"),
            (13, "flowState.mustRespondCount", 1),
            (15, "data.pageReady", False),
            (17, "data.hasMadeChanges", None),
            (17, "data.hasUnconfirmedChanges", True),
            (17, "data.canConfirm", True),
            (17, "data.isWindowOpen", True),
            (17, "data.registeredPlayersCount", 23),
            (17, "data.players.23.isRegistered", False),
            (17, "data.players.25.name", "other"),
            (17, "data.additionalRules.0", "other"),
            (17, "data.additionalRules.1", "还能再选入2名球员。"),
            (17, "data.rules.4", "名单里的门将: 1/2 最少 (NOT MET)"),
            (17, "data.allRulesMet", True),
        ):
            with self.subTest(row=row, key=key):
                self.locked_registration()
                self.change_field(row, key, value)
                self.assertTrue(missing(self.messages, **self.round_opts))
        self.locked_registration()
        self.call("advance_game", {}, {"status": "Applied"})
        self.messages = self.messages[:14] + self.messages[-2:] + self.messages[14:-2]
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.locked_registration()
        self.call(
            "get_status",
            {},
            {"ok": True},
            "【工具故障】propose_registration_and_numbers 人数异常",
        )
        self.assertIn(
            ("propose_registration_and_numbers", "", "助教报告工具异常"),
            missing(self.messages, **self.round_opts),
        )

    def edited_deadline_registration(self):
        # The mandatory reply returns to Inbox. The league editor remains
        # open for changes after a trip to Portal, unlike a locked cup list.
        self.locked_registration()
        rows, self.messages = self.messages[2:], []  # No contiguous initial read.
        competition = "意大利足球甲级联赛"
        added = [25, 3, 20, 10, 22, 7]
        selected = range(1, 26)
        old = ",".join(str(i) for i in selected if i not in added)
        draft = f"draft {competition} [{','.join(map(str, selected))}]"
        rules = [
            "报名人数下限: 25/15 最少 (OK)",
            "报名人数上限: 25/25 最多 (OK)",
            "国内培养青训: 8/8 最少 (OK)",
            "俱乐部青训: 7/4 最少 (OK)",
            "所有球员:  (NOT MET)",
        ]
        snapshot = (
            f"{draft}, allRulesMet=False, canConfirm=True, "
            f"selected=25/41, rules=[{'; '.join(rules)}]"
        )
        for call, reply in zip(rows[::2], rows[1::2], strict=True):
            fn = json.loads(call["tool_calls"])[0]["function"]
            name = fn["name"].removeprefix(PREFIX)
            args = json.loads(fn["arguments"])
            result = json.loads(json.loads(reply["content"])["result"])
            if args.get("operation") == "register":
                args.update(
                    player_ids=",".join(map(str, added)),
                    expected_competition=competition,
                )
            elif args.get("operation") == "confirm":
                del args["expected_competition"]
            elif name == "check_proposal":
                result["steps"][0].update(
                    readbackBefore=f"draft {competition} [{old}]"
                    if result["status"] == "Applied"
                    else draft,
                    readbackAfter=snapshot,
                )
            elif name == "get_registration_and_numbers":
                page = result["data"]
                page.update(
                    competitionName=competition,
                    registeredPlayersCount=25,
                    canConfirm=True,
                    isWindowOpen=True,
                    rules=rules,
                    additionalRules=[
                        "在2035-1-1时年龄未超过21岁的球员无需注册即可参赛。",
                        "如果无法达到最低要求，就要在球队选择中留出空位。",
                        "还能再选入0名球员。",
                        "自由转会球员可以在任何时候注册。",
                    ],
                )
                for player in page["players"]:
                    registered = player["playerId"] in selected
                    player.update(isRegistered=registered, isEligible=registered)
            self.call(name, args, result)

    def auto_selected_registration(self):
        """A full editor can omit a player included by the native auto selection."""
        self.reopened_registration()
        rows, self.messages = self.messages, []

        def restore(index):
            fn = json.loads(rows[index]["tool_calls"])[0]["function"]
            self.call(
                fn["name"].removeprefix(PREFIX),
                json.loads(fn["arguments"]),
                json.loads(json.loads(rows[index + 1]["content"])["result"]),
            )

        def page(done):
            players = [
                {
                    "playerId": i,
                    "name": str(i),
                    "isRegistered": done and i < 4,
                    "isEligible": not done or i < 4,
                }
                for i in (2, 1, 3, 4)
            ]
            count = 3 if done else 0
            self.call(
                "get_registration_and_numbers",
                {"allow_navigation": True, "section": "registration"},
                {
                    "ok": True,
                    "data": {
                        "competitionName": "League",
                        "isPageOpen": True,
                        "hasUnconfirmedChanges": not done,
                        "hasMadeChanges": not done,
                        "canUndoChanges": True,
                        "canConfirm": False,
                        "allRulesMet": False,
                        "players": players,
                        "registeredPlayersCount": count,
                        "rules": [f"球员 {count}/3"],
                        "additionalRules": ["豁免", f"还能再选入{3 - count}名球员。"],
                    },
                },
            )

        page(False)
        previous = ""
        tool = "propose_registration_and_numbers"
        for i, (op, requested, selected) in enumerate(
            (
                ("auto_select", None, "1,5"),
                ("unregister", "5", "1"),
                ("register", "3, 2", "1,2,3"),
                ("confirm", None, "1,2,3"),
            ),
            1,
        ):
            req, pid = f"p{i}", str(i) * 10
            args = {
                "section": "registration",
                "operation": op,
                "expected_competition": "League",
                "request_id": req,
            }
            if requested:
                args["player_ids"] = requested
            identity = {
                "proposalId": pid,
                "requestId": "a" * 32 + "." + req,
                "saveBranchKey": "main",
                "totalSteps": 1,
            }
            self.call(tool, args, dict(identity, ok=True, status="Processing"))
            applied = op != "confirm"
            status = "Applied" if applied else "Unverified"
            count = len(selected.split(","))
            step = {
                "status": status,
                "submittedToGame": True,
                "readbackBefore": f"draft League [{previous}]",
                "readbackAfter": f"draft League [{selected}], allRulesMet=False, canConfirm=True, selected={count}/5, rules=[球员 {count}/3]",
            }
            self.call(
                "check_proposal",
                {"proposal_id": pid},
                dict(
                    identity,
                    ok=applied,
                    status=status,
                    steps=[step],
                    timing={"name": tool, "proposalId": pid},
                    completedSteps=int(applied),
                    firstFailedStep=None if applied else 1,
                ),
            )
            previous = selected

        restore(10)  # dialog
        restore(12)  # answer
        restore(16)  # leave
        restore(18)  # portal
        page(True)
        restore(22)  # registration
        for row, rev in ((19, 210), (25, 211), (29, 212)):
            self.change_field(row, "stateRev", rev)
            self.change_field(row, "data.continueState", "Messages")
            self.change_field(row, "data.mustRespondGrouping", "0")
        self.change_field(21, "flowState.continueState", "Messages")
        self.change_field(21, "flowState.mustRespondGrouping", "0")
        for key, value in {
            "canContinue": False,
            "isProcessing": False,
            "isSaving": False,
            "blockers": [{"kind": "Dialog"}],
        }.items():
            self.change_field(19, "data." + key, value)
        self.change_field(19, "data.activeDialog.buttons", ["确定", "取消"])

    def test_reopen_proves_each_auto_selected_addition_and_removal(self):
        from replay_issues import lookup_probes

        self.auto_selected_registration()
        self.assertFalse(missing(self.messages, **self.round_opts))
        (probe,) = lookup_probes(
            self.messages, {"request_id": self.round_opts["request"], "branch": "main"}
        )
        for key in ("short_request", "full_request", "extra_poll"):
            self.assertEqual(probe[key], [], key)
        for index, field, value in (
            (1, "data.players.0.playerId", 99),
            (1, "data.registeredPlayersCount", 1),
            (2, "operation", "register"),
            (5, "steps.0.readbackBefore", "draft League [7]"),
            (6, "player_ids", "4"),
            (9, "steps.0.readbackBefore", "draft League [1,4]"),
            (10, "player_ids", "3,3,2"),
            (12, "proposal_id", "1111111111"),
            (13, "steps.0.readbackAfter", ""),
            (14, "expected_competition", "Other"),
            (17, "steps.0.readbackAfter", ""),
            (19, "data.mustRespondCount", 1),
            (20, "expected_dialog_key", "other"),
            (23, "data.navigated", False),
            (25, "stateEpoch", "other"),
            (25, "stateRev", 212),
            (25, "data.activeScreen", "Inbox"),
            (27, "data.players.1.isRegistered", False),
            (27, "data.rules.0", "different"),
            (27, "data.hasUnconfirmedChanges", True),
            (27, "data.hasMadeChanges", True),
            (27, "data.hasMadeChanges", None),
            (27, "data.registeredPlayersCount", 4),
            (29, "data.currentDate", "2032-07-02"),
            (29, "data.blockers", [{"kind": "Dialog"}]),
        ):
            old = self.messages[index].copy()
            self.change_field(index, field, value)
            self.assertTrue(missing(self.messages, **self.round_opts), (index, field))
            self.messages[index] = old
        self.assertTrue(missing(self.messages[:-2], **self.round_opts))
        self.messages[9]["content"] = "[pruned]"
        self.assertTrue(missing(self.messages, **self.round_opts))

    def test_edited_deadline_registration_matches_reopened_editable_roster(self):
        self.edited_deadline_registration()
        for end in (8, 10, 12, 14):
            self.assertTrue(missing(self.messages[:end], **self.round_opts))
        self.assertTrue(missing(self.messages[4:], **self.round_opts))
        self.assertFalse(missing(self.messages, **self.round_opts))
        self.change_field(4, "expected_competition", "意大利足球甲级联赛")
        self.assertFalse(missing(self.messages, **self.round_opts))

    def test_edited_deadline_registration_rejects_conflicting_evidence(self):
        for row, field, value in (
            (0, "operation", "unregister"),
            (0, "expected_competition", "Cup"),
            (0, "player_ids", "25,3,20,10,22,7,3"),
            (0, "player_ids", "25,3,20,10,22,7,26"),
            (0, "player_ids", "25,3,20,10,22,8"),
            (0, "player_ids", ""),
            (1, "saveBranchKey", "other"),
            (3, "steps.0.submittedToGame", False),
            (3, "steps.0.readbackBefore", "draft 意大利足球甲级联赛 [1,2]"),
            (3, "steps.0.readbackAfter", "different"),
            (4, "expected_competition", "Cup"),
            (7, "requestId", "wrong"),
            (7, "steps.0.readbackAfter", ""),
            (9, "data.mustRespondCount", 0),
            (9, "data.blockers.1.kind", "TransferOffer"),
            (9, "transient", True),
            (9, "stateEpoch", ""),
            (10, "expected_dialog_key", "other"),
            (11, "flowState.mustRespondCount", 1),
            (11, "flowState.activeScreen", "Registration"),
            (12, "screen", "squad"),
            (13, "data.pageReady", False),
            (13, "data.navigated", False),
            (14, "allow_navigation", False),
            (15, "data.hasMadeChanges", None),
            (15, "data.hasMadeChanges", True),
            (15, "data.hasUnconfirmedChanges", None),
            (15, "data.hasUnconfirmedChanges", True),
            (15, "data.canConfirm", False),
            (15, "data.isWindowOpen", False),
            (15, "data.registeredPlayersCount", 24),
            (15, "data.competitionName", "Cup"),
            (15, "data.players.24.isRegistered", False),
            (15, "data.players.25.playerId", 25),
            (15, "data.rules.2", "国内培养青训: 7/8 最少 (OK)"),
            (15, "data.allRulesMet", True),
            (15, "data.note", "Incomplete roster"),
        ):
            with self.subTest(row=row, field=field, value=value):
                self.edited_deadline_registration()
                self.change_field(row, field, value)
                self.assertTrue(missing(self.messages, **self.round_opts))
        self.edited_deadline_registration()
        for row in (3, 7):
            self.change_field(row, "steps.0.readbackAfter", "")
        self.assertTrue(missing(self.messages, **self.round_opts))

    def test_edited_deadline_registration_requires_serial_unique_actions(self):
        self.edited_deadline_registration()
        self.call("advance_game", {}, {"status": "Applied"})
        self.messages = self.messages[:12] + self.messages[-2:] + self.messages[12:-2]
        self.assertTrue(missing(self.messages, **self.round_opts))
        for req in ("edit", "final", "again"):
            self.edited_deadline_registration()
            self.call("respond_dialog", {"request_id": req}, {"status": "Applied"})
            self.assertTrue(missing(self.messages, **self.round_opts), req)
        self.edited_deadline_registration()
        for row, key in (
            (1, "proposalId"),
            (2, "proposal_id"),
            (3, "proposalId"),
            (3, "timing.proposalId"),
        ):
            self.change_field(row, key, "3333333333")
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.edited_deadline_registration()
        self.call(
            "get_status",
            {},
            {"ok": True},
            "【工具故障】propose_registration_and_numbers 名单异常",
        )
        self.assertIn(
            ("propose_registration_and_numbers", "", "助教报告工具异常"),
            missing(self.messages, **self.round_opts),
        )

    def test_registration_final_controls_can_lock_after_submission(self):
        # The same dialog and list can end with Confirm enabled (league) or
        # disabled and no window flag (Champions League).
        for button, window in (
            (True, True),
            (False, None),
            (False, False),
            (False, True),
        ):
            for revised in (False, True):
                with self.subTest(button=button, window=window, revised=revised):
                    if revised:
                        self.revised_registration(compact=True)
                    else:
                        self.registration()
                        self.change_field(
                            7,
                            "steps.0.readbackAfter",
                            "draft League [1,23], allRulesMet=False, canConfirm=True, selected=2/3, rules=[pending]",
                        )
                        self.change_field(12, "allow_navigation", True)
                        self.change_field(13, "data.allRulesMet", False)
                        self.change_field(13, "data.rules", ["pending"])
                    self.change_field(-1, "data.canConfirm", button)
                    if window is not None or revised:
                        self.change_field(-1, "data.isWindowOpen", window)
                    self.assertFalse(missing(self.messages, **self.round_opts))
                    self.change_field(-1, "data.hasUnconfirmedChanges", True)
                    self.assertTrue(missing(self.messages, **self.round_opts))

    def test_disabled_confirm_is_not_itself_a_registration_receipt(self):
        for row, field, value in (
            (1, "data.canConfirm", False),
            (11, "data.isWindowOpen", False),
            (27, "steps.0.submittedToGame", False),
            (29, "data.activeDialog.body", "提交这个交易吗?"),
            (30, "expected_dialog_key", "other"),
            (31, "flowState.mustRespondCount", 1),
            (33, "data.players.0.isRegistered", False),
            (33, "data.rules", ["changed"]),
            (33, "data.competitionName", "Cup"),
            (33, "data.canConfirm", "False"),
        ):
            with self.subTest(row=row, field=field):
                self.revised_registration()
                self.change_field(33, "data.canConfirm", False)
                self.change_field(33, "data.isWindowOpen", None)
                self.change_field(row, field, value)
                self.assertTrue(missing(self.messages, **self.round_opts))

    def test_revised_registration_needs_both_dialogs_and_exact_final_addition(self):
        for compact, repeat in ((False, False), (False, True), (True, True)):
            self.revised_registration(compact=compact, repeat=repeat)
            self.assertFalse(missing(self.messages, **self.round_opts))
            self.assertTrue(missing(self.messages[:-2], **self.round_opts))
        for row, field, value in (
            (1, "data.players.2.isRegistered", True),
            (3, "saveBranchKey", "other"),
            (4, "proposal_id", "other"),
            (5, "steps.0.submittedToGame", False),
            (7, "data.activeDialog.dialogKey", "wrong"),
            (8, "action", "secondary"),
            (9, "flowState.mustRespondCount", 1),
            (11, "data.hasUnconfirmedChanges", False),
            (11, "data.rules", []),
            (11, "data.players.2.isEligible", False),
            (14, "proposal_id", "other"),
            (15, "steps.0.readbackAfter", "unknown"),
            (18, "player_ids", "8"),
            (18, "operation", "unregister"),
            (21, "steps.0.readbackBefore", "draft League [8]"),
            (21, "steps.0.readbackAfter", "other"),
            (23, "data.currentDate", "2032-07-02"),
            (23, "data.activeDialog", {"isOpen": True}),
            (24, "expected_competition", "Cup"),
            (29, "data.currentDate", "2032-07-02"),
            (31, "readbackAfter", "Open"),
            (33, "data.players.1.playerId", 12),
            (33, "data.players.0.name", "other"),
            (33, "data.hasUnconfirmedChanges", True),
        ):
            with self.subTest(row=row, field=field):
                self.revised_registration()
                self.change_field(row, field, value)
                self.assertTrue(missing(self.messages, **self.round_opts))

    def test_revised_registration_preserves_other_faults_and_rejects_interleaving(self):
        for tool, args in (
            ("advance_game", {}),
            ("respond_dialog", {"request_id": "yes"}),
        ):
            self.revised_registration(compact=True)
            self.call(tool, args, {"status": "Applied"})
            self.messages = (
                self.messages[:14] + self.messages[-2:] + self.messages[14:-2]
            )
            self.assertTrue(missing(self.messages, **self.round_opts))
        self.revised_registration()
        self.call("respond_dialog", {"request_id": "yes"}, {"status": "Applied"})
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.revised_registration()
        self.call(
            "get_status",
            {},
            {"ok": True},
            "【工具故障】propose_registration_and_numbers 名单异常",
        )
        self.assertIn(
            ("propose_registration_and_numbers", "", "助教报告工具异常"),
            missing(self.messages, **self.round_opts),
        )
        self.revised_registration()
        self.messages[15]["content"] = "timeout"
        self.assertTrue(missing(self.messages, **self.round_opts))

    def matchday_registration(self, *, batch=True):
        self.registration()
        # Start from the daily fixture's exact proposal and request identifiers.
        rows = self.messages
        self.messages = []
        league = "意大利足球甲级联赛"
        player = {
            "playerId": 23,
            "age": 28,
            "name": "W",
            "isRegistered": False,
            "isEligible": True,
        }
        page = {
            "competitionName": league,
            "isPageOpen": True,
            "hasUnconfirmedChanges": True,
            "isWindowOpen": True,
            "canConfirm": True,
            "additionalRules": ["在2031-1-1时年龄未超过21岁的球员无需注册即可参赛。"],
            "players": [
                player,
                {"playerId": 8, "isRegistered": False},
                {"playerId": 1, "isRegistered": True},
            ],
        }

        def read(tool, data, **args):
            self.call(tool, args, {"ok": True, "data": data})

        read("get_player_detail", {"id": 23}, player_id=23)
        read(
            "get_registration_and_numbers",
            page,
            section="registration",
            allow_navigation=True,
        )
        for i in range(0, 12, 2):
            fn = json.loads(rows[i]["tool_calls"])[0]["function"]
            args = json.loads(fn["arguments"])
            data = json.loads(json.loads(rows[i + 1]["content"])["result"])
            if i in (0, 4):
                args["expected_competition"] = league
                if i == 0:
                    args["player_ids"] = "23"
            elif i in (2, 6):
                step = data["steps"][0]
                if i == 2:
                    step.update(
                        readbackBefore=f"draft {league} [1]",
                        readbackAfter=step["readbackAfter"].replace("League", league),
                    )
                else:
                    step["readbackBefore"] = f"draft {league} [1,23]"
            else:
                flow = data["data"] if i == 8 else data["flowState"]
                flow.update(
                    isDuringMatch=False,
                    mustRespondCount=0,
                    activeScreen="Registration",
                    nextMatchOpponent="B",
                )
                if i == 10:
                    flow.update(stage="MatchDay", blockers=[{"kind": "MatchDay"}])
            self.call(fn["name"].removeprefix(PREFIX), args, data)
            if i == 8:
                read(
                    "get_match_day_flow",
                    {
                        "isMatchDay": True,
                        "isDuringMatch": False,
                        "phase": "PreMatchLineup",
                        "activeDialog": flow["activeDialog"],
                    },
                )
        player["isRegistered"] = True
        page["players"].reverse()
        read(
            "get_registration_and_numbers",
            page,
            section="registration",
            allow_navigation=True,
        )
        match_id = "B_vs_A_2032-07-01"
        lineup = [
            [100 + i, "P", "MC", 88, False, False, False, 7, i] for i in range(11)
        ]
        lineup[9][:2] = [23, "W"]
        read(
            "get_live_match_state",
            {
                "matchId": match_id,
                "isDuringMatch": True,
                "minute": 53,
                "homeTeam": "B",
                "awayTeam": "A",
                "hasLiveLineupReadback": True,
                "hasBindingLineupReadback": True,
                "playerFields": "id,name,position,condition,yellow,red,injured,rating,slot",
                "lineup": lineup,
            },
        )
        read(
            "get_game_flow_state",
            {
                "matchId": match_id,
                "isLoaded": True,
                "isDuringMatch": True,
                "saveBranchKey": "main",
                "currentDate": "2032-07-01",
                "clubName": "A",
            },
        )
        read(
            "get_schedule_and_standings",
            {
                "lastMatchAvailable": True,
                "lastMatch": {
                    "matchId": match_id,
                    "matchDate": "2032-07-01",
                    "opponentName": "B",
                    "dataHubSummary": {"Competition": "意甲联赛"},
                },
            },
            include_last_match=True,
        )
        if batch:
            for i in (12, 0):
                first, second = self.messages[i], self.messages.pop(i + 2)
                first["tool_calls"] = json.dumps(
                    json.loads(first["tool_calls"]) + json.loads(second["tool_calls"])
                )

    def test_matchday_snapshot_still_requires_the_verified_appearance(self):
        self.matchday_registration(batch=False)
        self.change_field(
            11,
            "steps.0.readbackAfter",
            "draft 意大利足球甲级联赛 [1,23], allRulesMet=True, canConfirm=True, selected=2/3, rules=[]",
        )
        self.change_field(19, "data.allRulesMet", True)
        self.change_field(19, "data.rules", [])
        self.assertFalse(missing(self.messages, **self.round_opts))
        self.assertTrue(missing(self.messages[:20], **self.round_opts))
        self.change_field(19, "data.rules", ["different"])
        self.assertTrue(missing(self.messages, **self.round_opts))

    def test_preexisting_native_draft_flags_still_need_match_evidence(self):
        self.matchday_registration(batch=False)
        self.change_field(19, "data.hasMadeChanges", True)
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.change_field(3, "data.hasMadeChanges", True)
        self.assertTrue(missing(self.messages[:20], **self.round_opts))
        self.assertFalse(missing(self.messages, **self.round_opts))

    def test_revert_enabled_requires_an_actual_same_league_appearance(self):
        for batch in (True, False):
            self.matchday_registration(batch=batch)
            self.assertFalse(missing(self.messages, **self.round_opts))
            for n in range(1, 7):
                self.assertTrue(missing(self.messages[:-n], **self.round_opts))
            self.assertTrue(
                missing(self.messages, **dict(self.round_opts, branch="other"))
            )
        for row, field, value in (
            (3, "data.hasUnconfirmedChanges", False),
            (19, "data.hasMadeChanges", True),
            (3, "data.players.0.isRegistered", True),
            (3, "data.additionalRules", []),
            (3, "data.players.0.isEligible", False),
            (4, "player_ids", "23,8"),
            (7, "steps.0.readbackBefore", "draft 意大利足球甲级联赛 [1,8]"),
            (8, "expected_competition", "Other"),
            (11, "requestId", "wrong"),
            (13, "data.activeDialog.dialogKey", "not-the-same"),
            (15, "data.phase", "InMatch"),
            (15, "data.activeDialog.body", "请确认"),
            (16, "action", "secondary"),
            (17, "flowState.mustRespondCount", 1),
            (17, "flowState.blockers.0.kind", "Dialog"),
            (18, "allow_navigation", False),
            (19, "data.players.1.isRegistered", True),
            (19, "data.players.1.playerId", 9),
            (19, "data.players.2.statusTag", "U21Exempt"),
            (
                19,
                "data.additionalRules",
                ["在2030-1-1时年龄未超过21岁的球员无需注册即可参赛。"],
            ),
            (21, "data.minute", 0),
            (21, "data.hasBindingLineupReadback", False),
            (21, "data.hasLiveLineupReadback", False),
            (21, "data.lineup.9.0", 101),
            (21, "data.lineup.9.1", "another"),
            (21, "data.lineup.9.8", 14),
            (23, "data.saveBranchKey", "other"),
            (23, "data.matchId", "other"),
            (23, "data.clubName", "B"),
            (25, "data.lastMatch.opponentName", "C"),
            (25, "data.lastMatch.matchDate", "2032-07-02"),
            (25, "data.lastMatch.dataHubSummary.Competition", "意大利杯"),
        ):
            with self.subTest(row=row, field=field):
                self.matchday_registration(batch=False)
                self.change_field(row, field, value)
                self.assertTrue(missing(self.messages, **self.round_opts))

    def test_matchday_does_not_clear_ambiguous_or_explicit_issues(self):
        self.matchday_registration(batch=False)
        for row, idx in [(3, 0), (19, 2)]:
            self.change_field(row, f"data.players.{idx}.age", 23)
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.matchday_registration()
        self.messages[12:14] = reversed(self.messages[12:14])
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.matchday_registration()
        self.call("respond_dialog", {"request_id": "yes"}, {"status": "Applied"})
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.matchday_registration()
        self.call(
            "get_status",
            {},
            {"ok": True},
            "【工具故障】propose_registration_and_numbers 参赛名单异常",
        )
        self.assertTrue(missing(self.messages, **self.round_opts))
        for tool, args in [
            ("manage_save_game", {"operation": "load"}),
            (
                "propose_registration_and_numbers",
                {"section": "registration", "operation": "unregister"},
            ),
        ]:
            self.matchday_registration(batch=False)
            self.call(tool, args, {"status": "Applied"})
            self.messages = (
                self.messages[:20] + self.messages[-2:] + self.messages[20:-2]
            )
            self.assertTrue(missing(self.messages, **self.round_opts))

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

    def test_tactic_wizard_refusal_does_not_hide_a_failed_cancel(self):
        def wizard(pid, status):
            self.call(
                "propose_setup_wizard",
                {"target": "tactics", "request_id": pid},
                {"proposalId": pid, "status": "Processing"},
            )
            self.call(
                "check_proposal",
                {"proposal_id": pid},
                {
                    "proposalId": pid,
                    "status": status,
                    "summary": "战术向导第 3 步（无球阵型）",
                },
            )

        wizard("1111111111", "Rejected")
        wizard("2222222222", "Applied")
        self.assertFalse(missing(self.messages, **self.round_opts))
        wizard("3333333333", "Failed")
        wizard("4444444444", "Applied")
        faults = missing(self.messages, **self.round_opts)
        self.assertEqual(list(faults), [("propose_setup_wizard", "", "Failed")])
        self.assertIn("3333333333", next(iter(faults.values()))[1])

    def test_wizard_keeps_a_cleared_bench_visible_after_a_separate_xi_repair(self):
        for pid, status in (("1111111111", "Rejected"), ("2222222222", "Unverified")):
            self.call(
                "propose_setup_wizard",
                {"target": "tactics", "quick_pick": True, "request_id": pid},
                {"proposalId": pid, "status": "Processing"},
            )
            self.call(
                "check_proposal",
                {"proposal_id": pid},
                {"proposalId": pid, "status": status},
            )
        self.call(
            "propose_tactic_change",
            {"operation": "batch", "request_id": "repair"},
            {"proposalId": "3333333333", "status": "Applied"},
        )
        self.call(
            "get_tactics",
            {"section": "overview"},
            {
                "ok": True,
                "data": {"tacticCount": 3, "starters": list(range(11)), "bench": []},
            },
        )
        faults = missing(self.messages, **self.round_opts)
        self.assertEqual(list(faults), [("propose_setup_wizard", "", "Unverified")])
        self.assertIn("2222222222", next(iter(faults.values()))[1])

    def test_normal_rejections_and_waits_do_not_create_tickets(self):
        for status in (
            "Busy",
            "Rejected",
            "PendingInGame",
            "Stale",
            "Processing",
            "NotReady",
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

    def test_replay_uses_only_the_closed_admission_and_keeps_unknown_versions(self):
        from dispatch_proof import Blocked
        from replay_issues import replay

        job = {
            "id": 9,
            "admission_id": "a",
            "generation": 3,
            "issues": 1,
            "request_id": "r",
            "branch": "main",
        }
        with sqlite3.connect(":memory:") as db:
            db.row_factory = sqlite3.Row
            db.executescript("""
                CREATE TABLE session_admissions
                    (target_session_id, admission_id, request_id, generation, seq, status, outcome);
                INSERT INTO session_admissions VALUES ('chat','a','r',3,7,'terminal','interrupted');
                CREATE TABLE messages (id INTEGER PRIMARY KEY, session_id DEFAULT 'chat',
                    role,display_kind,tool_name,tool_call_id,tool_calls,content,
                    active DEFAULT 1,platform_message_id);
                INSERT INTO messages(role,platform_message_id) VALUES ('user','a');
                INSERT INTO messages(role,tool_name,content) VALUES ('tool','mcp__fm27__get_status','timeout');
                INSERT INTO messages(role,platform_message_id) VALUES ('user','later');
                INSERT INTO messages(role,tool_name,content) VALUES ('tool','mcp__fm27__get_status','{"gameVersion":"later"}');
                PRAGMA query_only=1;
            """)
            with patch("dispatch_issues.MCP") as mcp:
                result = replay(db, "chat", job)
                mcp.assert_not_called()
            self.assertEqual(result["outcome"], "interrupted")
            self.assertEqual(result["tools"], 1)
            self.assertEqual(result["versions"], [])
            self.assertEqual(result["issue_events"], 1)
            self.assertEqual(result["missing"], [])
            self.assertNotIn("lookup_probes", result)
            self.assertEqual(
                replay(db, "chat", job, probe_lookups=True),
                dict(result, lookup_probes=[]),
            )
            with self.assertRaises(Blocked):
                replay(db, "other", job)
            with self.assertRaises(Blocked):
                replay(db, "chat", dict(job, generation=4))

    def test_lookup_probes_change_one_lookup_and_never_replay_a_write(self):
        from copy import deepcopy

        from replay_issues import lookup_probes

        self.edited_deadline_registration()
        original = deepcopy(self.messages)
        job = {"request_id": self.round_opts["request"], "branch": "main"}
        with (
            patch("dispatch_issues.MCP") as mcp,
            patch("replay_issues.missing", wraps=missing) as check,
        ):
            (probe,) = lookup_probes(self.messages, job)
            mcp.assert_not_called()
        self.assertEqual(self.messages, original)
        self.assertEqual(probe["message"], 7)
        for key in ("short_request", "full_request", "extra_poll"):
            self.assertEqual(probe[key], [], key)
        self.assertNotIn("request_id", json.dumps(probe))
        self.assertEqual(check.call_count, 4)
        short, full, extra, omitted = [c.args[0] for c in check.call_args_list]

        def arguments(rows):
            return json.loads(
                json.loads(rows[6]["tool_calls"])[0]["function"]["arguments"]
            )

        rid = json.loads(json.loads(original[5]["content"])["result"])["requestId"]
        for rows, token in ((short, rid[33:]), (full, rid)):
            self.assertEqual(rows[:6] + rows[7:], original[:6] + original[7:])
            expected = arguments(original)
            del expected["proposal_id"]
            self.assertEqual(arguments(rows), dict(expected, request_id=token))
        self.assertEqual(extra[:6] + extra[8:], original)
        self.assertEqual(arguments(extra), arguments(original))
        self.assertEqual(extra[7]["tool_name"], PREFIX + "check_proposal")
        self.assertEqual(extra[7]["content"], original[5]["content"])
        self.assertEqual(
            json.loads(extra[6]["tool_calls"])[0]["id"], extra[7]["tool_call_id"]
        )
        self.assertNotIn(
            extra[7]["tool_call_id"], [r.get("tool_call_id") for r in original]
        )
        self.assertEqual(omitted, original[:7] + original[8:])

    def test_registration_allows_only_equivalent_waits_and_lookups(self):
        self.edited_deadline_registration()
        first = json.loads(json.loads(self.messages[5]["content"])["result"])
        self.change_field(0, "player_ids", " 25 ,3, 20,10,22 , 7 ")
        self.change_field(2, "proposal_id", "bad")
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.change_field(2, "proposal_id", "1111111111")
        self.assertFalse(missing(self.messages, **self.round_opts))
        for changes in (
            {},
            {"completedSteps": 1},
            {"saveBranchKey": "other"},
            {"submitted": True},
            {"status": "Queued"},
            {"proposalId": "aaaaaaaaaa"},
            {"recovery": {"resubmit": True}},
            {"nextAction": "advance_game"},
            {"requestId": "b" * 32 + ".final"},
        ):
            wait = dict(
                first,
                receiptSource="cached",
                nextAction="check_proposal",
                recovery={
                    "code": "wait_for_receipt",
                    "tool": "check_proposal",
                    "resubmit": False,
                    "arguments": {"proposal_id": "3333333333", "timeout_seconds": 25},
                },
            )
            self.call(
                "check_proposal",
                {"request_id": "final", "timeout_seconds": 25},
                wait | changes,
            )
            rows = self.messages[:6] + self.messages[-2:] + self.messages[6:-2]
            self.assertEqual(
                bool(missing(rows, **self.round_opts)), bool(changes), changes
            )
            del self.messages[-2:]
        for query in (
            {"request_id": "other"},
            {"request_id": first["requestId"], "proposal_id": first["proposalId"]},
            {"proposal_id": first["proposalId"], "timeout_seconds": 41},
        ):
            self.call("check_proposal", query, first)
            rows = self.messages[:6] + self.messages[-2:] + self.messages[6:-2]
            self.assertTrue(missing(rows, **self.round_opts), query)
            del self.messages[-2:]

    def test_passive_status_after_registration_must_agree_with_dialog(self):
        self.edited_deadline_registration()
        status = {
            "ok": True,
            "isLoaded": True,
            "requestScope": "a" * 32,
            "saveBranchKey": "main",
            "stateEpoch": "game",
            "clubName": "A",
            "currentDate": "2032-07-01",
            "activeScreen": "Inbox",
            "continueFlowState": "CanContinue",
            "gameplayPaused": False,
            "activeProposalId": None,
            "busyTool": None,
            "blockingIssueId": None,
        }
        for change in (
            {},
            {"activeScreen": "Portal"},
            {"currentDate": "2032-07-02"},
            {"busyTool": "advance_game"},
            {"requestScope": "b" * 32},
            {"stateEpoch": "other"},
            {"activeProposalId": "1"},
        ):
            self.call("get_status", {}, status | change)
            rows = self.messages[:12] + self.messages[-2:] + self.messages[12:-2]
            self.assertEqual(
                bool(missing(rows, **self.round_opts)), bool(change), change
            )
            del self.messages[-2:]

    def focus_recovery(self, other_changes=True):
        self.messages.clear()
        training = "propose_training_change"

        def snapshot(first, second):
            plans = [[1, "One", "AM", first], [2, "Two", "ST", second]]
            self.call(
                "get_training",
                {},
                {
                    "ok": True,
                    "data": {
                        "weekLabel": "2035-10-08",
                        "individualFields": "id,name,role,focus",
                        "individualPlans": plans,
                        "individualCount": 2,
                        "squadSourceCount": 2,
                        "squadTruncated": False,
                    },
                },
            )

        def navigate(name):
            self.call(
                "navigate_to_screen",
                {"screen": "player_training", "player": name},
                {
                    "ok": True,
                    "data": {
                        "screen": "player_training",
                        "target": name,
                        "pageReady": True,
                        "navigated": True,
                    },
                },
            )

        def act(number, targets, status, *, batch=False):
            tool = "propose_batch" if batch else training
            pid = str(number) * 10
            key = "q" + str(number)
            args = (
                {"items": [{"tool": training, "arguments": a} for a in targets]}
                if batch
                else targets[0]
            )
            common = {
                "requestId": "a" * 32 + "." + key,
                "proposalId": pid,
                "saveBranchKey": "main",
                "totalSteps": len(targets),
            }
            self.call(
                tool,
                dict(args, request_id=key),
                dict(common, ok=True, status="Processing"),
            )
            done = status == "Applied"
            clear = targets[0]["operation"] == "individual_clear"
            step = {
                "kind": "ClearIndividualTraining"
                if clear
                else "ApplyIndividualTraining",
                "status": status,
                "submittedToGame": done,
                "message": "未找到「无 / None」选项；请检查页面。"
                if status == "Failed"
                else "",
                "readbackBefore": "AM | 控球" if clear else "ST | 无",
                "readbackAfter": targets[0].get("additional_focus", "无")
                if done
                else None,
            }
            self.call(
                "check_proposal",
                {"proposal_id": pid},
                dict(
                    common,
                    ok=done,
                    status=status,
                    completedSteps=int(done),
                    firstFailedStep=None if done else 1,
                    steps=[step],
                    receiptSource="cached",
                    timing={"name": tool, "proposalId": pid},
                ),
            )

        clear = {
            "operation": "individual_clear",
            "part": "focus",
            "target_player_id": 1,
        }
        other = {
            "operation": "individual_set",
            "part": "focus",
            "target_player_id": 2,
            "additional_focus": "护球",
        }
        snapshot("控球", "无")
        calls = json.loads(self.messages[0]["tool_calls"])
        calls.insert(
            0, {"id": "docs", "function": {"name": "skill_view", "arguments": "{}"}}
        )
        self.messages[0]["tool_calls"] = json.dumps(calls)
        act(1, [clear, other], "Failed", batch=True)
        navigate("One")
        act(2, [clear], "Applied")
        if other_changes:
            navigate("Two")
            act(3, [other], "Rejected")
            act(4, [dict(other, additional_focus="控球")], "Applied", batch=True)
        snapshot("无", "控球" if other_changes else "无")

    def test_first_unsubmitted_focus_failure_can_be_resolved_independently(self):
        for others in (True, False):
            self.focus_recovery(others)
            self.assertFalse(missing(self.messages, **self.round_opts))
            self.assertTrue(missing(self.messages[:-2], **self.round_opts))
            self.assertTrue(
                missing(self.messages, **dict(self.round_opts, branch="other"))
            )
            self.assertTrue(missing(self.messages))
            calls = json.loads(self.messages[10]["tool_calls"])
            calls[0]["function"]["arguments"] = json.dumps({"request_id": "q2"})
            self.messages[10]["tool_calls"] = json.dumps(calls)
            self.assertFalse(missing(self.messages, **self.round_opts))
        self.messages[10]["content"] = "【工具故障】propose_batch 明确报告"
        self.assertIn(
            ("propose_batch", "", "助教报告工具异常"),
            missing(self.messages, **self.round_opts),
        )

    def test_focus_repair_needs_same_player_clean_navigation_and_independent_readback(
        self,
    ):
        for row, field, value in [
            (22, "include_individual", False),
            (1, "data.individualPlans.0.3", "无"),
            (2, "items.0.arguments.target_player_id", 2),
            (2, "items.0.arguments.part", "role"),
            (2, "items.1.tool", "propose_tactic_change"),
            (3, "totalSteps", 1),
            (4, "proposal_id", "2" * 10),
            (5, "firstFailedStep", 2),
            (5, "completedSteps", 1),
            (5, "steps.0.message", "调用异常"),
            (5, "steps.0.submittedToGame", True),
            (5, "steps.0.status", "Unverified"),
            (5, "steps.0.readbackBefore", "ST | 控球"),
            (5, "journalReplay", True),
            (6, "player", "Two"),
            (6, "player_id", 2),
            (7, "data.target", "Two"),
            (7, "data.saveBranchKey", "other"),
            (7, "journalReplay", True),
            (7, "data.pageReady", False),
            (8, "target_player_id", 2),
            (8, "target_player_ids", [1, 2]),
            (8, "part", "intensity"),
            (9, "requestId", "b" * 32 + ".q2"),
            (10, "proposal_id", "1" * 10),
            (11, "receiptSource", "journal"),
            (11, "timing.name", "propose_batch"),
            (11, "saveBranchKey", "other"),
            (11, "submitted", False),
            (11, "steps.0.readbackUnsupported", True),
            (11, "steps.0.submittedToGame", False),
            (11, "steps.0.readbackAfter", None),
            (11, "steps.0.readbackBefore", "AM | 速度"),
            (11, "steps.0.alreadyConfigured", True),
            (13, "data.target", "One"),
            (14, "target_player_id", 1),
            (17, "steps.0.submittedToGame", True),
            (18, "items.0.arguments.target_player_id", 1),
            (21, "steps.0.readbackAfter", "护球"),
            (21, "steps.0.submittedToGame", False),
            (23, "data.individualPlans.0.0", 2),
            (23, "data.individualPlans.0.3", "控球"),
            (23, "data.individualPlans.1.3", "护球"),
            (23, "data.squadTruncated", True),
            (23, "receiptSource", "journal"),
            (23, "data.weekLabel", "2035-10-15"),
            (23, "data.individualFields", "id,focus,name,role"),
        ]:
            with self.subTest(row=row, field=field):
                self.focus_recovery()
                self.change_field(row, field, value)
                self.assertIn(
                    ("propose_batch", "", "Failed"),
                    missing(self.messages, **self.round_opts),
                )

    def test_focus_repair_preserves_partial_stops_ambiguous_writes_and_other_issues(
        self,
    ):
        self.focus_recovery()
        self.change_field(5, "status", "PartialStopped")
        self.assertIn(
            ("propose_batch", "", "PartialStopped"),
            missing(self.messages, **self.round_opts),
        )
        self.focus_recovery()
        self.call("propose_training_change", {"request_id": "q2"}, {"status": "Busy"})
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.focus_recovery()
        self.call(
            "advance_game", {"request_id": "go"}, {"status": "Applied", "ok": True}
        )
        self.messages[-4:] = self.messages[-2:] + self.messages[-4:-2]
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.focus_recovery()
        self.call(
            "propose_batch",
            {"request_id": "independent"},
            {"status": "Failed", "proposalId": "8" * 10},
        )
        self.assertEqual(
            missing(self.messages, **self.round_opts)[("propose_batch", "", "Failed")][
                0
            ],
            self.messages[-1]["id"],
        )

    def test_partial_batch_needs_the_original_submitted_steps_in_order(self):
        pid = "abcde12345"
        a = {"stepId": "a", "status": "Applied", "submittedToGame": True}
        b = {**a, "stepId": "b"}
        first = {
            "ok": False,
            "status": "PartialStopped",
            "proposalId": pid,
            "requestId": "a" * 32 + ".q3",
            "saveBranchKey": "main",
            "totalSteps": 2,
            "steps": [a, {**b, "status": "Unverified"}],
            "timing": {"name": "propose_batch", "proposalId": pid},
        }
        final = {
            **first,
            "ok": True,
            "status": "Applied",
            "completedSteps": 2,
            "steps": [a, b],
            "receiptSource": "recheck",
        }
        for start, change, success in [
            (first, {}, True),
            (first, {"steps": [b, a]}, False),
            (first, {"receiptSource": "cached"}, False),
            (first, {"steps": [a, a]}, False),
            (first, {"saveBranchKey": "away"}, False),
            ({**first, "steps": [a]}, {}, False),
            ({**first, "steps": [a, {**b, "submittedToGame": False}]}, {}, False),
        ]:
            self.messages = []
            self.call("propose_batch", {"request_id": "q3"}, start)
            self.call("check_proposal", {"proposal_id": pid}, final | change)
            self.assertEqual(
                not missing(self.messages, **self.round_opts), success, change
            )

    def test_busy_cannot_own_a_proposal_or_clear_an_unverified_action(self):
        self.registration()
        self.messages = self.messages[:8]
        pid = "2222222222"
        tool = "propose_registration_and_numbers"
        fault = json.loads(json.loads(self.messages[7]["content"])["result"])
        self.call(
            "propose_tactic_change",
            {"request_id": "other", "operation": "set_starter"},
            {
                "ok": False,
                "status": "Busy",
                "proposalId": pid,
                "blockingProposalId": pid,
            },
        )
        self.call("check_proposal", {"proposal_id": pid}, dict(fault, status="Failed"))
        self.assertIn(
            (tool, "confirm", "Failed"), missing(self.messages, **self.round_opts)
        )
        del self.messages[-2:]
        result = dict(
            fault,
            ok=True,
            status="Applied",
            completedSteps=1,
            firstFailedStep=None,
            steps=[dict(fault["steps"][0], status="Applied")],
            receiptSource="recheck",
        )
        for bad in (
            {"requestId": "other"},
            {"saveBranchKey": "other"},
            {"requestTool": "propose_tactic_change"},
            {"ok": False},
            {"receiptSource": "cached"},
            {"receiptSource": "journal"},
            {"status": "Rejected"},
            {"status": "Cancelled"},
            {"completedSteps": 0},
            {"steps": [{"status": "Applied", "submittedToGame": False}]},
        ):
            self.call("check_proposal", {"proposal_id": pid}, result | bad)
            self.assertTrue(missing(self.messages, **self.round_opts), bad)
        self.call("check_proposal", {"proposal_id": "1111111111"}, result)
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.call("check_proposal", {"request_id": "send"}, result)
        self.assertFalse(missing(self.messages, **self.round_opts))
        self.messages.append(dict(self.messages[-1], id=99))
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.messages.pop()
        self.call(
            tool,
            {"request_id": "send"},
            {"status": "Rejected", "reason": "RequestIdConflict"},
        )
        self.assertTrue(missing(self.messages, **self.round_opts))

    def test_queued_receipt_has_one_owner_and_requires_complete_terminal_evidence(self):
        self.edited_deadline_registration()
        self.change_field(5, "status", "Queued")
        self.assertFalse(missing(self.messages, **self.round_opts))
        self.call(
            "propose_tactic_change",
            {"request_id": "other"},
            {"status": "Processing", "proposalId": "3333333333"},
        )
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.edited_deadline_registration()
        self.change_field(5, "requestTool", "propose_tactic_change")
        self.assertTrue(missing(self.messages, **self.round_opts))

    def test_direct_action_classification_respects_read_only_parameters(self):
        from dispatch_receipts import is_direct_write

        for tool, args, write in (
            ("manage_save_game", {"operation": "list"}, False),
            ("manage_save_game", {"operation": "save"}, True),
            ("manage_shortlist_and_scouting", {"operation": "scout_player"}, True),
            ("manage_shortlist_and_scouting", {"operation": "get_scout_report"}, False),
            ("move_player_squad", {"operation": "available_youth"}, False),
            (
                "move_player_squad",
                {"operation": "available_reserves", "availability_path": ""},
                True,
            ),
            (
                "wait_for_match_event",
                {"timeout_seconds": 0, "resume_first": True},
                False,
            ),
            ("wait_for_match_event", {}, True),
            ("wait_for_match_event", {"auto_pause_on_event": False}, False),
            (
                "wait_for_match_event",
                {"auto_pause_on_event": False, "resume_first": True},
                True,
            ),
        ):
            self.assertIs(is_direct_write(tool, args), write, (tool, args))

    def test_cached_proposal_cannot_reopen_a_verified_list_or_hide_changed_evidence(
        self,
    ):
        self.edited_deadline_registration()
        original = json.loads(json.loads(self.messages[7]["content"])["result"])
        self.call(
            "check_proposal",
            {"request_id": "final"},
            dict(original, receiptSource="cached"),
        )
        self.assertFalse(missing(self.messages, **self.round_opts))
        self.change_field(-1, "steps.0.readbackAfter", "other")
        self.assertTrue(missing(self.messages, **self.round_opts))
        self.change_field(
            -1, "steps.0.readbackAfter", original["steps"][0]["readbackAfter"]
        )
        self.change_field(-1, "receiptSource", "recheck")
        self.assertTrue(missing(self.messages, **self.round_opts))

    def test_direct_failure_and_cached_rechecks_are_one_incident(self):
        args = {"operation": "available_youth", "player_id": 42, "request_id": "q24"}
        failed = {
            "ok": False,
            "status": "Failed",
            "submitted": False,
            "requestSaveBranchKey": "main",
            "requestId": "a" * 32 + ".q24",
            "requestTool": "move_player_squad",
            "receiptSource": "execution",
            "canRecheck": False,
        }
        self.call("move_player_squad", args, failed)
        self.call(
            "check_proposal",
            {"request_id": "q24"},
            dict(failed, receiptSource="cached"),
        )
        self.call(
            "check_proposal",
            {"request_id": failed["requestId"]},
            dict(failed, receiptSource="journal", journalReplay=True),
        )
        ((message, _),) = missing(self.messages, **self.round_opts).values()
        self.assertEqual(message, 1)
        self.call(
            "check_proposal",
            {"request_id": "q24"},
            dict(failed, message="different failure"),
        )
        self.assertEqual(len(missing(self.messages, **self.round_opts)), 2)
        self.messages.clear()
        for _ in range(2):
            self.call(
                "respond_dialog",
                {"action": "primary"},
                {"ok": False, "status": "Failed"},
            )
        self.assertEqual(len(missing(self.messages, **self.round_opts)), 2)

    def test_orphan_report_waits_for_terminal_and_only_same_key_success_reconciles(
        self,
    ):
        from dispatch_issues import report_receipts

        args = {
            "category": "bug",
            "tool_name": "get_squad",
            "title": "missing row",
            "issue_key": "x",
            "expected_save_branch": "main",
        }
        job = {"admission_id": "admit", "request_id": "R", "status": "terminal"}
        ticket = {"ok": True, "active": True, "issueId": "123456789a"}
        self.call("report_issue", args, {"ok": False})

        def notices(status="terminal"):
            with sqlite3.connect(":memory:") as db:
                db.row_factory = sqlite3.Row
                db.executescript("""
                    CREATE TABLE messages(id INTEGER PRIMARY KEY, session_id DEFAULT 'a', role,display_kind,
                        tool_name,tool_call_id,tool_calls,content,active DEFAULT 1,platform_message_id);
                    INSERT INTO messages(role,platform_message_id) VALUES('user','admit');
                """)
                for row in self.messages:
                    db.execute(
                        "INSERT INTO messages(role,content,tool_name,tool_call_id,tool_calls) VALUES(?,?,?,?,?)",
                        [
                            row.get(k)
                            for k in (
                                "role",
                                "content",
                                "tool_name",
                                "tool_call_id",
                                "tool_calls",
                            )
                        ],
                    )
                return [
                    kind for kind, _ in report_receipts(db, dict(job, status=status))
                ]

        result = self.messages.pop()
        self.assertEqual(notices("started"), [])
        self.assertEqual(notices(), ["issue_pending"])
        self.messages.append(result)
        self.assertEqual(notices(), ["issue_pending"])
        for change in (
            {"issue_key": "y"},
            {"expected_save_branch": "other"},
            {"tool_name": "get_inbox"},
        ):
            self.call("report_issue", args | change, ticket)
            self.assertEqual(notices(), ["issue", "issue_pending"])
        self.call("report_issue", args, ticket)
        self.assertEqual(notices(), ["issue"])
        self.messages.append(self.messages[-1])
        self.assertEqual(notices(), ["issue", "issue_pending"])

    def test_readback_ticket_must_explicitly_link_the_originating_write(self):
        write, read = "propose_contract_offer", "get_transfers_and_contracts"
        self.call(
            write,
            {"operation": "start_renewal", "request_id": "r1", "player_id": 42},
            {"status": "Unverified", "proposalId": "1111111111"},
        )
        self.call(read, {"section": "contract_negotiation"}, {"ok": True})
        report = "propose_contract_offer(operation=start_renewal) status=Unverified（proposalId 1111111111）随后 get_transfers_and_contracts 缺 playerId"
        ticket = {"issueId": "123456789a", "ok": True, "active": True}
        for token in (
            write,
            read,
            "start_renewal",
            "Unverified",
            "1111111111",
            "proposalId",
        ):
            self.call(
                "report_issue",
                {"tool_name": read, "description": report.replace(token, "other")},
                ticket,
            )
            self.assertTrue(missing(self.messages, **self.round_opts), token)
        self.call("report_issue", {"tool_name": read, "description": report}, ticket)
        self.assertFalse(missing(self.messages, **self.round_opts))

    def test_report_target_activity_and_operation_boundaries(self):
        self.call(
            "propose_registration_and_numbers",
            {"operation": "register", "request_id": "r6"},
            {"status": "Failed", "proposalId": "1111111111"},
        )
        ticket = {"issueId": "123456789a", "ok": True}
        for tool, title, active in (
            ("propose_registration_and_numbers", "unregister", True),
            ("propose_tactic_change", "register", True),
            ("propose_registration_and_numbers", "register", False),
            ("propose_registration_and_numbers", "register request_id=q77", True),
            (
                "propose_registration_and_numbers",
                "register proposalId=2222222222",
                True,
            ),
        ):
            self.call(
                "report_issue",
                {"tool_name": tool, "title": title},
                dict(ticket, active=active),
            )
            self.assertTrue(missing(self.messages, **self.round_opts))
        self.call(
            "report_issue",
            {"tool_name": "propose_registration_and_numbers", "title": "register"},
            ticket,
        )
        self.assertFalse(missing(self.messages, **self.round_opts))

    def test_lookup_probes_skip_ambiguous_or_unrelated_receipts(self):
        from replay_issues import lookup_probes

        job = {"request_id": self.round_opts["request"], "branch": "main"}
        for row, field, value in (
            (5, "saveBranchKey", "other"),
            (5, "status", "Busy"),
            (6, "proposal_id", "aaaabbbbaa"),
            (6, "request_id", "also-set"),
            (7, "status", "Applied"),
            (7, "requestId", "other"),
            (7, "timing.name", "propose_transfer_action"),
            (7, "timing.proposalId", "aaaabbbbaa"),
        ):
            with self.subTest(field=field, value=value):
                self.edited_deadline_registration()
                self.change_field(row, field, value)
                self.assertEqual(list(lookup_probes(self.messages, job)), [])
        self.edited_deadline_registration()
        for i in (6, 7):
            key = "tool_calls" if i == 6 else "content"
            for text in ("...", "[]", "{}"):
                rows = list(self.messages)
                rows[i] = dict(rows[i], **{key: text})
                self.assertEqual(list(lookup_probes(rows, job)), [])
        self.assertEqual(list(lookup_probes(self.messages + self.messages, job)), [])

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
