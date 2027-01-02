"""Exercise receipt validation, and optionally the real SQL in a rolled-back private schema."""

import hashlib
import json
import os
import sqlite3
import unittest
import uuid
from datetime import date
from pathlib import Path
from tempfile import TemporaryDirectory
from unittest.mock import patch

import dispatch_proof as proof
import relay
from dispatch_writes import verify_completed_writes

FILE = "test.fm"
ROOT = "test-fm-"
START = {
    "day": date(2032, 6, 27),
    "club": "格拉纳达",
    "branch": ROOT + "a" * 12,
    "save_stamp": "2026-01-01T00:00:00.1234567+00:00/100",
    "last_match": "||",
}
END = {
    **START,
    "day": date(2032, 7, 4),
    "club": "Unemployed",
    "branch": ROOT + "b" * 12,
    "save_stamp": "current/200",
}


def status(d):
    return {
        "isLoaded": True,
        "saveBranchKey": d["branch"],
        "clubName": d["club"],
        "currentDate": d["day"].isoformat(),
        "isDuringMatch": False,
    }


def evidence(end=END):
    return [
        ("get_status", status(START)),
        (
            "save",
            {
                "ok": True,
                "status": "Applied",
                "flowState": status(end),
                "requestSaveBranchKey": end["branch"],
            },
        ),
        (
            "list",
            {
                "data": {
                    "isSaveLoaded": True,
                    "currentSaveName": FILE,
                    "saves": [
                        {
                            "isCurrent": True,
                            "fileName": FILE,
                            "lastModifiedUtc": "current",
                            "sizeBytes": 200,
                        }
                    ],
                }
            },
        ),
    ]


SOURCE = {
    "file": FILE,
    "stamp": f"5/{(date(2026, 1, 1) - date.min).days * 864000000000 + 1234567}/100",
    "revision": "v1",
}


def pair(n, name, args=None, **reply):
    tool = "mcp__fm27__" + name
    function = {"name": tool, "arguments": args or {}}
    return [
        {
            "role": "assistant",
            "tool_calls": json.dumps([{"id": n, "function": function}]),
        },
        {
            "role": "tool",
            "tool_call_id": n,
            "tool_name": tool,
            "content": json.dumps({"result": {"ok": True, **reply}}),
        },
    ]


def interrupted_match(request):
    scope = request[-32:]
    end = {**START, "day": END["day"], "save_stamp": END["save_stamp"]}
    _, (_, save), (_, listing) = evidence(end)
    policy = {"policyRevision": 3, "requestScope": scope}
    proposal = {
        "requestId": scope + ".r1",
        "proposalId": "p",
        "saveBranchKey": START["branch"],
    }
    before, after = [], []

    def append(rows, tool, args, value):
        key = f"c{len(before) + len(after)}"
        rows.extend(pair(key, tool, json.dumps(args), **value))

    append(before, "get_status", {}, status(START))
    append(before, "set_autonomy_policy", {"request_scope": scope}, policy)
    append(before, "get_status", {}, {**status(START), **policy})
    append(
        before,
        "propose_match_tweak",
        {"request_id": "r1"},
        {**proposal, "status": "Processing"},
    )
    append(
        after,
        "check_proposal",
        {"proposal_id": "p"},
        {**proposal, "status": "PendingInGame"},
    )
    append(
        after,
        "manage_save_game",
        {"operation": "save", "request_id": "r2"},
        {**save, "submitted": True, "requestId": scope + ".r2"},
    )
    append(after, "manage_save_game", {"operation": "list"}, listing)
    return before, after, end


def interrupted_renewals(request):
    before, after, end = interrupted_match(request)
    tool = "propose_contract_offer"

    def renewal(n, player):
        key = f"q{n:02d}"
        pid = f"{n:010x}"
        ids = {
            "requestId": request[-32:] + "." + key,
            "proposalId": pid,
            "saveBranchKey": START["branch"],
        }
        args = {
            "operation": "start_renewal",
            "request_id": key,
            "player_id": n,
            "player_name": player,
            "title": "续约" + player,
        }
        propose = pair(
            key,
            tool,
            args,
            **ids,
            status="Processing",
            totalSteps=1,
            nextAction="check_proposal",
        )
        step = {
            "stepId": f"{n + 10:08x}",
            "title": args["title"],
            "status": "Failed",
            "submittedToGame": False,
            "message": (
                "FM27 did not expose an enabled renewal action in the requested player's verified menu for "
                f"'{player}' on {START['day']} (CanContinue). FM27 shows an agreed future transfer for this player. "
                "Check the transfer page for the destination and move date."
            ),
        }
        check = pair(
            key + "-check",
            "check_proposal",
            {"proposal_id": pid, "timeout_seconds": 25},
            **ids,
            ok=False,
            status="Failed",
            totalSteps=1,
            completedSteps=0,
            firstFailedStep=1,
            summary=f"应用「{args['title']}」失败：{step['message']}",
            timing={"name": tool, "proposalId": pid, "submitMs": 0},
            steps=[step],
        )
        return propose, check

    first, refused = renewal(1, "前锋甲")
    second, checked = renewal(2, "队长乙")

    # Only q01 is checked before the interruption. The player resumes with q02 pending.
    return before[:6] + first + refused + second, checked + after[2:], end


class ProofTests(unittest.TestCase):
    def test_only_restore_the_archived_copy_of_a_deduplicated_read(self):
        from dispatch_issues import round_messages

        db = sqlite3.connect(":memory:")
        self.addCleanup(db.close)
        db.row_factory = sqlite3.Row
        session = "a" * 32
        tool = "mcp__fm27__get_game_flow_state"
        raw = json.dumps({"ok": True, "data": {"stage": "Daily"}})
        digest = hashlib.sha256(raw.encode()).hexdigest()[:16]
        marker = (
            "[Duplicate tool output — same content as a more recent call] — full result: "
            f"~/profiles/fm27/cache/pruned/{session}_20270101T000000Z_{tool}_11223344_{digest}.txt"
        )
        db.execute("""CREATE TABLE messages(
            id INTEGER PRIMARY KEY, session_id,role,tool_name,tool_call_id,content,
            active,compacted,tool_call_uid,message_uid,tool_calls,platform_message_id,display_kind)""")
        db.execute(
            "INSERT INTO messages(id,session_id,role,active,platform_message_id) VALUES (1,?,'user',1,'admission')",
            (session,),
        )
        db.executemany(
            """INSERT INTO messages VALUES (?,?,'tool',?,'call',?,?,?,'uid','msg',NULL,NULL,NULL)""",
            [(2, session, tool, marker, 1, 0), (3, session, tool, raw, 0, 1)],
        )
        r = {"admission_id": "admission", "request_id": "request"}
        self.assertEqual(next(round_messages(db, r))["content"], raw)
        self.assertEqual(
            list(proof.receipts(db, r)), [("get_game_flow_state", json.loads(raw))]
        )
        self.assertEqual(
            db.execute("SELECT content FROM messages WHERE id=2").fetchone()[0], marker
        )
        for column, value in (
            ("content", raw + " "),
            ("tool_call_uid", "other"),
            ("message_uid", "other"),
            ("tool_call_id", "different"),
            ("session_id", "b" * 32),
            ("tool_name", "mcp__fm27__get_status"),
            ("role", "assistant"),
            ("compacted", 0),
            ("active", 1),
        ):
            with self.subTest(column=column):
                db.execute("SAVEPOINT sample")
                db.execute(f"UPDATE messages SET {column}=? WHERE id=3", (value,))
                self.assertEqual(next(round_messages(db, r))["content"], marker)
                db.execute("ROLLBACK TO sample")
                db.execute("RELEASE sample")
        for invalid in (
            marker.replace(session, "b" * 32),
            marker.replace(digest, "0" * 16),
            marker.replace("_" + digest, ""),
            marker.replace("cache/pruned", "cache/../pruned"),
        ):
            self.assertEqual(
                proof.original_observation(db, session, 2, tool, invalid), invalid
            )
        db.execute(
            "INSERT INTO messages SELECT 4,session_id,role,tool_name,tool_call_id,content,active,compacted,tool_call_uid,message_uid,tool_calls,platform_message_id,display_kind FROM messages WHERE id=3"
        )
        self.assertEqual(next(round_messages(db, r))["content"], marker)
        db.execute("DELETE FROM messages WHERE id=4")
        for name in ("get_squad", "check_proposal", "get_status"):
            read = "mcp__fm27__" + name
            db.execute("UPDATE messages SET tool_name=? WHERE role='tool'", (read,))
            db.execute(
                "UPDATE messages SET content=? WHERE id=2",
                (marker.replace(tool, read),),
            )
            self.assertEqual(next(round_messages(db, r))["content"], raw)
        for name in ("respond_dialog", "propose_transfer_action", "manage_save_game"):
            write = "mcp__fm27__" + name
            updated = marker.replace(tool, write)
            db.execute("UPDATE messages SET tool_name=? WHERE role='tool'", (write,))
            db.execute("UPDATE messages SET content=? WHERE id=2", (updated,))
            self.assertEqual(next(round_messages(db, r))["content"], updated)

    def verify_writes(self, messages):
        verify_completed_writes(
            messages, "fm27-site-" + "a" * 32, START["branch"], START["branch"]
        )

    def test_conversation_cannot_hide_a_native_submission_or_pending_reply(self):
        args = {
            "action": "reply",
            "option_index": 1,
            "expected_conversation_key": "A" * 24,
        }

        def call(**outcome):
            return pair(1, "respond_conversation", args, **outcome)

        applied = {"status": "Applied", "ok": True, "submitted": True}
        unknown = dict(applied, ok=False, status="Unverified")
        # Older MCPs also returned flat results without journal metadata.
        self.verify_writes(call(**applied))
        self.verify_writes(call(**applied, result=applied))
        for status in ("Busy", "Rejected", "Failed"):
            refusal = {"status": status, "ok": False, "submitted": False}
            self.verify_writes(call(**refusal))
            for native in (unknown, applied, {"submitted": True}):
                with (
                    self.subTest(status=status, native=native),
                    self.assertRaises(proof.Blocked),
                ):
                    self.verify_writes(call(**refusal, result=native))
            with self.subTest(status=status), self.assertRaises(proof.Blocked):
                self.verify_writes(call(**dict(refusal, submitted=True)))

        for bad in (
            dict(applied, result=dict(applied, ok=1)),
            dict(applied, submitted=False, result=dict(applied, submitted=False)),
            dict(applied, message="ended", result=dict(applied, message="unchanged")),
            dict(applied, result={"readbackAfter": "A"}, readbackAfter="B"),
            dict(applied, readbackUnsupported=True),
            dict(applied, conversation={"isActive": True, "conversationKey": "A" * 24}),
            dict(applied, status="PendingInGame"),
            dict(applied, status="PendingInGame", conversation={"note": "unchanged"}),
        ):
            with self.subTest(bad=bad), self.assertRaises(proof.Blocked):
                self.verify_writes(call(**bad))

        # Opening a native dialog can leave the same conversation mounted behind it.
        self.verify_writes(
            call(
                **applied,
                result=dict(applied, readbackAfter="Dialog:确认"),
                conversation={"isActive": True, "conversationKey": "A" * 24},
            )
        )
        amount = "Review the amount. Only confirm with explicit authority and this conversation key. Do not repeat the underlying reply."
        pending = dict(applied, status="PendingInGame", message=amount)
        self.verify_writes(
            call(
                **pending,
                result=pending,
                conversation={"note": amount, "conversationType": "PlayerChat"},
            )
        )

    def test_press_follow_up_requires_distinct_ordered_evidence(self):
        tool = "respond_conversation"
        scope = "a" * 32 + "."
        a, b, c, d = (letter * 24 for letter in "ABCD")

        def state(key, speaker, question):
            return {
                "conversationKey": key,
                "isActive": True,
                "conversationType": "PlayerChat",
                "title": "PlayerChat",
                "speaker": speaker,
                "promptText": "",
                "transcriptTail": [],
                "availableGestures": [],
                "targetGroups": [],
                "canDelegateToAssistant": False,
                "canEndTalk": True,
                "options": [
                    {"index": i, "text": f"{question}回答{i}", "isEnabled": True}
                    for i in range(5)
                ],
            }

        before = state(b, "积极", "原题")
        follow_up = state(c, "略微积极", "原题")
        after = state(d, "略微积极", "新题")

        def reply(n, expected, slot, current, applied=True, *, rid=None, **changes):
            rid = rid or f"q{n}"
            args = {
                "request_id": rid,
                "expected_conversation_key": expected,
                "action": "reply",
                "option_index": slot,
            }
            result = {
                "ok": applied,
                "status": "Applied" if applied else "Unverified",
                "submitted": True,
                "readbackUnsupported": False,
                "message": (
                    "Submitted 'reply'; conversation continues (5 options)."
                    if applied
                    else "Submitted 'reply' but FM27 did not change the conversation state (5 options)."
                ),
            }
            receipt = dict(
                result,
                result=dict(result, readbackBefore="", readbackAfter=""),
                requestId=scope + rid,
                requestSaveBranchKey=START["branch"],
                requestTool=tool,
                receiptSource="execution",
                canRecheck=False,
                conversation=current,
            )
            if not applied:
                receipt.update(
                    nextAction="get_active_conversation",
                    recovery={
                        "code": "verify_in_game",
                        "tool": "get_active_conversation",
                        "arguments": {},
                        "resubmit": False,
                    },
                )
            return pair(n, tool, args, **(receipt | changes))

        def screen(rows, *, table=2, index=0, duplicate=False, **extra):
            items = [
                {"name": name, "role": "text", "text": text} for name, text in rows
            ]
            items[-1].update(tableId=table, rowIndex=index)
            if duplicate:
                items.append(dict(items[-1], text="你期待下场比赛吗？"))
            return pair(
                4,
                "get_screen_snapshot",
                {"section": "text", "limit": 60},
                data={
                    "activeScreen": "Messages",
                    "scope": "screen",
                    "items": items,
                    "matched": len(items),
                    "nextOffset": None,
                    "scanTruncated": False,
                    **extra,
                },
            )

        rows = [
            (None, "新闻发布会"),
            (None, "新闻发布室"),
            (None, "新闻记者"),
            ("FinishedText", "媒体问题3 (共6条)"),
            ("continue-text", "离开发布会"),
            ("MainTabText", "新闻发布会"),
            ("text", "肢体语言"),
            ("text", follow_up["speaker"]),
            ("text", "公众希望你做出一个明确的回答。 你觉得进攻更重要吗？"),
        ]
        initial = reply(1, a, 1, before)
        pending = reply(2, b, 2, follow_up, False)
        observed = pair(3, "get_active_conversation", data=follow_up)
        text = screen(rows)
        answer = reply(5, c, 1, after)
        save = pair(
            6,
            "manage_save_game",
            {"operation": "save", "request_id": "save"},
            status="Applied",
            submitted=True,
            requestId=scope + "save",
        )
        start = initial + pending
        reads = observed + text
        prefix = start + reads
        self.verify_writes(prefix + answer + save)

        # FM also identifies the press room directly instead of using PlayerChat.
        def press(chat):
            return dict(
                chat, conversationType="PressConference", title="PressConference"
            )

        press_start = reply(1, a, 1, press(before))
        press_pending = reply(2, b, 2, press(follow_up), False)
        press_read = pair(3, "get_active_conversation", data=press(follow_up))
        press_answer = reply(5, c, 1, press(after))
        press_turn = press_start + press_pending + press_read
        press_prefix = press_turn + text
        press_screen = screen(rows, activeScreen="PressConference")
        self.verify_writes(press_prefix + press_answer + save)
        self.verify_writes(press_turn + press_screen + press_answer + save)
        # The same question submitted again under a new id is not a follow-up.
        repeated = (
            press_start
            + reply(2, b, 2, press(before), False)
            + pair(3, "get_active_conversation", data=press(before))
            + reply(5, b, 2, press(after))
        )
        for chain in (
            press_prefix + answer,
            prefix + press_answer,
            start + observed + press_screen + answer,
            press_turn + screen(rows, activeScreen="Other") + press_answer,
            repeated,
        ):
            with self.assertRaises(proof.Blocked):
                self.verify_writes(chain + save)

        # round_messages includes the request to read a manual, but no non-FM results.
        def external(n, name):
            return [
                {
                    "role": "assistant",
                    "tool_calls": json.dumps([{"id": n, "function": {"name": name}}]),
                }
            ]

        self.verify_writes(
            start
            + observed
            + external(7, "skill_view")
            + text
            + external(8, "skill_view")
            + answer
            + save
        )
        with self.assertRaises(proof.Blocked):
            self.verify_writes(prefix + answer)
        with self.assertRaises(proof.Blocked):
            verify_completed_writes(
                prefix + answer + save,
                "fm27-site-" + "a" * 32,
                START["branch"],
                END["branch"],
            )

        # Interleaved calls can return in the right order without proving causality.
        def parallel(left, right):
            return left[:1] + right[:1] + left[1:] + right[1:]

        wrong = pair(
            3, "get_active_conversation", data=dict(follow_up, options=after["options"])
        )
        invalid = pair(3, "get_active_conversation", data=dict(follow_up, isActive=1))
        recovery = dict(proof.unpack(pending[1]["content"])["recovery"], resubmit=0)
        bad_flag = reply(2, b, 2, follow_up, False, recovery=recovery)
        same_reaction = dict(before, speaker=follow_up["speaker"])
        other_options = dict(before, options=after["options"])
        same_options = dict(after, options=before["options"])
        tail = reads + answer
        for label, chain in (
            ("no prior state", pending + tail),
            ("no readback", start + text + answer),
            ("no screen", start + observed + answer),
            ("no answer", prefix),
            ("wrong order", start + text + observed + answer),
            ("overlapping reads", start + parallel(observed, text) + answer),
            ("answer already issued", start + observed + parallel(text, answer)),
            ("wrong readback", start + wrong + text + answer),
            ("duplicate read", prefix + answer + wrong[1:]),
            ("duplicate text", prefix + answer + text[1:]),
            (
                "other operation",
                start + observed + external(7, "terminal") + text + answer,
            ),
            (
                "missing native receipt",
                initial
                + reply(2, b, 2, follow_up, False, submitted=False, result=None)
                + tail,
            ),
            ("invalid readback flag", start + invalid + text + answer),
            ("invalid recovery flag", initial + bad_flag + tail),
            ("unchanged reaction", reply(1, a, 1, same_reaction) + pending + tail),
            ("different options", reply(1, a, 1, other_options) + pending + tail),
            ("wrong initial key", initial + reply(2, a, 2, follow_up, False) + tail),
            (
                "foreign scope",
                initial
                + reply(2, b, 2, follow_up, False, requestId="b" * 32 + ".q2")
                + tail,
            ),
            ("old answer key", prefix + reply(5, b, 1, after)),
            ("same slot", prefix + reply(5, c, 2, after)),
            ("noninteger slot", prefix + reply(5, c, True, after)),
            ("unknown slot", prefix + reply(5, c, 6, after)),
            ("still same options", prefix + reply(5, c, 1, same_options)),
            ("no new key", prefix + reply(5, c, 1, dict(after, conversationKey=c))),
            ("reused request", prefix + reply(5, c, 1, after, rid="q2")),
            ("executed twice", prefix + answer + reply(7, c, 1, after, rid="q5")),
        ):
            with self.subTest(label=label), self.assertRaises(proof.Blocked):
                self.verify_writes(chain + save)

        # A changed reaction, a different answer and a later save alone prove nothing.
        for label, snapshot in (
            ("no question", screen(rows[:-1])),
            ("no follow-up", screen(rows[:-1] + [("text", "你觉得进攻更重要吗？")])),
            ("no progress", screen(rows[:3] + rows[4:])),
            ("no exit", screen(rows[:4] + rows[5:])),
            ("no press tab", screen(rows[:5] + rows[6:])),
            ("missing reaction", screen(rows[:-2] + rows[-1:])),
            ("no question table", screen(rows, table=None)),
            ("wrong question row", screen(rows, index=1)),
            ("conflicting question", screen(rows, duplicate=True)),
            ("foreign branch", screen(rows, saveBranchKey="other")),
        ):
            with self.subTest(screen=label), self.assertRaises(proof.Blocked):
                self.verify_writes(start + observed + snapshot + answer + save)

        for change in (
            {"receiptSource": "cached"},
            {"journalReplay": True},
            {"requestSaveBranchKey": "foreign"},
            {"requestTool": "respond_dialog"},
            {"submitted": False},
            {"result": {"submitted": False}},
            {"readbackUnsupported": True},
        ):
            for n, chain in (
                (1, reply(1, a, 1, before, **change) + pending + tail),
                (2, initial + reply(2, b, 2, follow_up, False, **change) + tail),
                (5, prefix + reply(5, c, 1, after, **change)),
            ):
                with (
                    self.subTest(call=n, change=change),
                    self.assertRaises(proof.Blocked),
                ):
                    self.verify_writes(chain + save)

    def test_refreshed_dialog_needs_its_own_confirmed_answer(self):
        tool = "respond_dialog"
        old, new = "A" * 24, "B" * 24
        modal = {
            "isOpen": True,
            "title": "确认微调",
            "body": "继续执行微调吗？",
            "dialogKey": new,
            "buttons": ["是", "否"],
            "primaryLabel": "是",
            "secondaryLabel": "否",
        }
        flow = dict(
            status(START),
            isDuringMatch=True,
            matchId="game-1",
            stage="Dialog",
            activeDialog=modal,
            isProcessing=False,
            isSaving=False,
        )
        closed = dict(flow, stage="MatchDay", activeDialog=None)
        scope = "a" * 32 + "."
        initial = {
            "request_id": "first",
            "expected_dialog_key": old,
            "action": "primary",
            "expected_title": modal["title"],
        }
        fresh = dict(initial, request_id="second", expected_dialog_key=new)
        direct = {
            "requestTool": tool,
            "requestSaveBranchKey": START["branch"],
            "receiptSource": "execution",
            "canRecheck": False,
            "readbackUnsupported": False,
        }
        refusal = dict(
            direct,
            requestId=scope + "first",
            status="Stale",
            ok=False,
            submitted=False,
            flowState=flow,
        )
        success = dict(
            direct,
            requestId=scope + "second",
            status="Applied",
            ok=True,
            submitted=True,
            flowState=closed,
            readbackAfter="Closed",
            readbackBefore="确认微调 (body=继续执行微调吗？, buttons=是/否)",
        )
        refused = pair(1, tool, initial, **refusal)
        answered = pair(2, tool, fresh, **success)
        observed = pair(3, "get_game_flow_state", transient=False, data=flow)
        save = pair(4, "manage_save_game", {"operation": "save"})
        self.verify_writes(refused + answered + save)
        self.verify_writes(refused + observed + answered + save)
        self.verify_writes(
            refused
            + pair(2, tool, dict(fresh, request_id=scope + "second"), **success)
            + save
        )
        for change in (
            {"submitted": True},
            {"submitted": None},
            {"submitted": 0},
            {"ok": True},
            {"steps": [{"submittedToGame": True}]},
            {"receiptSource": "cached"},
            {"journalReplay": True},
            {"result": {"submitted": True}},
            {"requestId": "b" * 32 + ".first"},
            {"requestSaveBranchKey": "foreign"},
            {"requestTool": "respond_conversation"},
            {"flowState": None},
            {"flowState": dict(flow, activeDialog=dict(modal, dialogKey=old))},
            {"flowState": dict(flow, activeDialog=dict(modal, primaryLabel="取消"))},
        ):
            with self.subTest(refusal=change), self.assertRaises(proof.Blocked):
                self.verify_writes(
                    pair(1, tool, initial, **(refusal | change)) + answered + save
                )
        for change in (
            {"submitted": False},
            {"readbackAfter": "Open"},
            {"readbackBefore": "other"},
            {"flowState": dict(closed, matchId="another")},
            {"flowState": flow},
            {"requestId": scope + "first"},
            {"receiptSource": "journal"},
            {"status": "Unverified"},
        ):
            with self.subTest(answer=change), self.assertRaises(proof.Blocked):
                self.verify_writes(
                    refused + pair(2, tool, fresh, **(success | change)) + save
                )
        for rows in (
            refused + save,
            refused + answered[:1] + save,
            refused + save + answered,
            refused
            + pair(5, "get_game_flow_state", transient=False, data=closed)
            + answered
            + save,
            refused
            + pair(5, "advance_game", status="Applied", submitted=True)
            + answered
            + save,
            refused + pair(5, tool, fresh, **success) + answered + save,
            refused
            + pair(2, tool, dict(fresh, expected_dialog_key=old), **success)
            + save,
            refused + pair(2, tool, dict(fresh, action="secondary"), **success) + save,
            refused + answered + save + pair(6, tool, status="Applied", submitted=True),
            pair(
                1,
                "propose_batch",
                initial,
                **dict(refusal, requestTool="propose_batch"),
            )
            + answered
            + save,
        ):
            with self.assertRaises(proof.Blocked):
                self.verify_writes(rows)

    def test_query_and_intermediate_wait_cannot_replace_final_receipt(self):
        tool = "propose_batch"
        branch = START["branch"]
        rid = "a" * 32 + ".q3"
        pid = "1234567890"
        keys = {"requestId": rid, "proposalId": pid, "saveBranchKey": branch}
        start = pair(1, tool, {"request_id": "q3"}, status="Processing", **keys)
        mid = pair(
            2, "check_proposal", {"proposal_id": pid}, status="Processing", **keys
        )
        stamp = {"name": tool, "proposalId": pid}
        final = dict(
            **keys,
            status="Applied",
            timing=stamp,
            totalSteps=1,
            completedSteps=1,
            steps=[{"status": "Applied", "submittedToGame": True}],
        )
        for q in (
            {"proposal_id": pid},
            {"request_id": rid},
            {"request_id": "q3", "timeout_seconds": 25},
        ):
            end = pair(3, "check_proposal", q, **final)
            self.verify_writes(start + mid + end)
            lost = pair(4, tool, {"request_id": "q3"})
            lost[1]["content"] = json.dumps(
                {"error": "MCP call failed: TimeoutError: 60s"}
            )
            self.verify_writes(lost + mid + end)
            with self.assertRaises(proof.Blocked):
                self.verify_writes(
                    lost
                    + pair(5, "respond_dialog", status="Applied", submitted=True)
                    + end
                )
            with self.assertRaises(proof.Blocked):
                self.verify_writes(
                    lost
                    + pair(
                        5,
                        "check_proposal",
                        q,
                        **(
                            final
                            | {
                                "steps": [
                                    {"status": "Applied", "submittedToGame": False}
                                ]
                            }
                        ),
                    )
                )
            for mutation in (
                {"steps": []},
                {"totalSteps": 2},
                {"requestId": rid + "x"},
                {"timing": dict(stamp, name="propose_match_tweak")},
                {"saveBranchKey": "other"},
                {"ok": False},
            ):
                with self.assertRaises(proof.Blocked):
                    self.verify_writes(
                        start + mid + pair(3, "check_proposal", q, **(final | mutation))
                    )
            for sequence in [
                start + mid + end[:1],
                start + mid,
                start + mid + pair(4, "manage_save_game", {"operation": "save"}) + end,
            ]:
                with self.assertRaises(proof.Blocked):
                    self.verify_writes(sequence)

    def test_unverified_step_stopped_at_mail_needs_independent_same_day_before(self):
        def step(i, days, **overrides):
            stamp = status(START)
            flow = dict(
                stamp,
                isProcessing=False,
                isSaving=False,
                stage="Daily",
                continueState="Messages",
            )
            if days:
                flow["currentDate"] = "2032-06-29"
            reply = {
                "ok": bool(days),
                "status": "Applied" if days else "Unverified",
                "requestId": "a" * 32 + ".q" + str(i),
                "requestSaveBranchKey": START["branch"],
                "submitted": True,
                "daysElapsed": days,
                "flowState": flow,
                "readbackBefore": "2032-06-27 (CanContinue)"
                if days
                else "2032-06-27 (Messages)",
                "readbackAfter": flow["currentDate"] + " (Daily / Messages)",
            }
            return pair(
                i,
                "advance_game",
                {"mode": "step", "request_id": "q" + str(i)},
                **(reply | overrides),
            )

        start = step(1, 0) + pair(2, "get_inbox")
        end = step(3, 2)
        self.verify_writes(start + end)
        implicit = [
            dict(row, tool_calls=row["tool_calls"].replace('"mode": "step", ', ""))
            if "tool_calls" in row
            else row
            for row in start + end
        ]
        self.verify_writes(implicit)
        for tail in [
            [],
            step(3, 1),
            step(3, 2, readbackBefore="2032-06-28 (CanContinue)"),
            pair(4, "respond_dialog", status="Applied", submitted=True) + end,
            pair(4, "get_inbox", {"allow_navigation": True}) + end,
        ]:
            with self.assertRaises(proof.Blocked):
                self.verify_writes(start + tail)

    def test_wait_exits_before_native_resume_need_explicit_no_effect(self):
        wait = "wait_for_match_event"
        args = {"resume_first": True}
        obs = {
            "triggered": False,
            "isDuringMatch": False,
            "resumedBeforeWait": False,
            "pausedByTrigger": False,
            "isPaused": False,
            "minute": 0,
            "events": [],
            "matchId": "",
        }
        save = pair(2, "manage_save_game", {"operation": "save"})
        for reason in ("not_in_match", "match_changed"):
            receipt = dict(obs, reason=reason, ok=reason == "not_in_match")
            self.verify_writes(save + pair(3, wait, args, **receipt))
            for key in (
                "resumedBeforeWait",
                "isDuringMatch",
                "triggered",
                "pausedByTrigger",
                "submitted",
                "submittedToGame",
            ):
                with (
                    self.subTest(reason=reason, key=key),
                    self.assertRaises(proof.Blocked),
                ):
                    self.verify_writes(pair(1, wait, args, **(receipt | {key: True})))
            for changes in (
                {"ok": not receipt["ok"]},
                {"events": [{}]},
                {"status": "UnknownOutcome"},
                {"matchId": "other"},
                {"minute": 1},
                {"activeDialog": {"isOpen": True}},
            ):
                with self.subTest(changes=changes), self.assertRaises(proof.Blocked):
                    self.verify_writes(pair(1, wait, args, **(receipt | changes)))
        action = pair(3, "respond_dialog", status="Applied", submitted=True)
        self.verify_writes(
            save + action + pair(4, "manage_save_game", {"operation": "save"})
        )
        with self.assertRaises(proof.Blocked):
            self.verify_writes(save + action)
        self.verify_writes(save + pair(4, wait, {"timeout_seconds": 0}, ok=True))

    def test_auto_close_may_have_confirmed_even_if_playback_was_rejected(self):
        panel = {"isDuringMatch": True, "isPanelOpen": True}
        opened = pair(1, "get_match_day_flow", data=panel)
        save = pair(4, "manage_save_game", {"operation": "save"})
        for action in ("resume", "proceed_stage"):
            resume = pair(
                3,
                "control_match_flow",
                {"action": action},
                ok=False,
                status="Rejected",
                submitted=False,
            )
            with self.assertRaises(proof.Blocked):
                self.verify_writes(opened + resume + save)
            closed = pair(
                2,
                "control_match_flow",
                {"action": "close_panel"},
                status="Applied",
                submitted=True,
                matchDayFlow=dict(panel, isPanelOpen=False),
            )
            self.verify_writes(opened + closed + resume + save)
        with self.assertRaises(proof.Blocked):
            self.verify_writes(
                opened
                + pair(
                    2,
                    "wait_for_match_event",
                    {"resume_first": True},
                    matchId="a",
                    pausedByTrigger=True,
                    resumedBeforeWait=False,
                )
                + save
            )

    def test_late_wait_exit_requires_live_match_break_and_later_save(self):
        wait = "wait_for_match_event"
        args = {"resume_first": True}
        teams = START["club"] + "_vs_蓝队"
        match = teams + "_" + START["day"].isoformat()
        before = pair(
            1,
            wait,
            args,
            reason="checkpoint",
            isDuringMatch=True,
            matchId=match,
            triggered=True,
            pausedByTrigger=True,
            resumedBeforeWait=True,
        )
        flow = dict(
            status(START),
            isProcessing=False,
            isSaving=False,
            isDuringMatch=True,
            matchId=match,
            matchPeriod="FullTime",
            matchIsPaused=True,
            nextMatchOpponent="蓝队",
        )

        def read(**change):
            return pair(3, "get_game_flow_state", transient=False, data=flow | change)

        save = pair(
            4,
            "manage_save_game",
            {"operation": "save"},
            status="Applied",
            submitted=True,
        )
        for reason in ("match_changed", "match_ended"):
            ended = reason == "match_ended"
            result = {
                "ok": ended,
                "triggered": ended,
                "reason": reason,
                "matchId": "" if ended else teams,
                "pausedByTrigger": False,
                "resumedBeforeWait": ended,
                "isDuringMatch": False,
            }
            receipt = pair(2, wait, args, **result)
            self.verify_writes(before + receipt + read() + save)
            halftime = read(matchPeriod="HalfTime")
            if ended:
                with self.assertRaises(proof.Blocked):
                    self.verify_writes(before + receipt + halftime + save)
            else:
                self.verify_writes(before + receipt + halftime + save)
                panel = pair(
                    8,
                    "get_match_day_flow",
                    data={"isDuringMatch": True, "isPaused": True, "phase": "FullTime"},
                )
                self.verify_writes(before + receipt + panel + read() + save)
                with self.assertRaises(proof.Blocked):
                    self.verify_writes(before + receipt + panel + halftime + save)
            for rows in (
                receipt,
                receipt + read() + save,
                before + receipt + read(),
                before + save + receipt + read(),
                before + receipt + save,
                before + receipt + read(saveBranchKey="other") + save,
                before + receipt + read(matchId="other") + save,
                before + receipt + read(matchPeriod="FirstHalf") + save,
                before
                + pair(2, wait, args, **dict(result, matchId="other"))
                + read()
                + save,
            ):
                with self.subTest(reason=reason), self.assertRaises(proof.Blocked):
                    self.verify_writes(rows)

    def test_lost_direct_write_is_not_a_schema_error_or_a_cached_success(self):
        rows = pair(1, "wait_for_match_event", {"start_seq": 12})
        error = "start_seq: not a parameter of mcp__fm27__wait_for_match_event. The tool was NOT invoked. Valid parameters: since_seq, timeout_seconds."
        rows[1]["content"] = json.dumps({"error": error})
        self.verify_writes(rows)
        for bad in [
            {"error": error, "submitted": True},
            {"error": "The tool was NOT invoked."},
            {"status": "UnknownOutcome"},
            {"status": "Busy", "submitted": True},
        ]:
            rows[1]["content"] = json.dumps(bad)
            with self.assertRaises(proof.Blocked):
                self.verify_writes(rows)
        for tool in (
            "respond_inbox_message",
            "respond_conversation",
            "manage_shortlist_and_scouting",
        ):
            rows = pair(
                1,
                tool,
                {"request_id": "q1"},
                status="Unverified",
                submitted=True,
                ok=False,
                requestId="a" * 32 + ".q1",
                requestSaveBranchKey=START["branch"],
            )
            with self.assertRaises(proof.Blocked):
                self.verify_writes(
                    rows
                    + pair(
                        2,
                        "check_proposal",
                        {"request_id": "q1"},
                        receiptSource="cached",
                        status="Applied",
                    )
                )

    def test_continuation_means_an_unambiguous_player_instruction(self):
        for text in [
            "继续",
            "  继续！ ",
            "请继续工作。",
            "请你继续执教",
            "接着来",
            "接着干吧",
            "往下跑",
            "往下走",
            "接着做",
            "继续推进赛程",
            "继续你刚才没做完的工作",
            "继续上一轮",
            "继续刚才的比赛",
            "继续执行之前的任务",
            "接着上次的任务",
            "恢复自动执教",
            "恢复自动续接",
            "麻烦你接着踢",
            "帮我把刚才的比赛踢完",
            "把剩下的做完",
            "接着把这场比赛打完",
            "继续踢完这场比赛",
            "续上",
            "续上刚才的进度",
            "刚才掉线了，请从断点接着跑",
            "从刚才断的地方接着做",
            "从刚才中断的地方继续",
            "从中断处继续执行",
            "从上次停下的位置继续",
            "按原计划往下进行",
            "让她接着带队",
            "模型 API 中断了，接着干",
            "自动接着踢吧",
            "继续干下去",
            "把刚才的工作接上",
            "恢复工作",
            "keep going",
            "Resume",
            "Please carry on!",
            "continue where you left off",
            "Pick up from where we left off",
            "接着干活",
            "继续踢下去",
            "继续自动托管",
            "恢复托管",
            "接着模拟比赛",
            "请接着之前的进度执行",
            "继续往下做",
            "断了，续接吧",
            "继续刚刚中断的任务",
            "接着往下踢",
            "从上次停下的地方接着干活",
            "照原计划执行下去",
            "往下继续",
            "把之前没做完的事情做完",
            "接着上次的继续",
            "按原计划执行",
            "继续完成未完成的工作",
            "再继续工作吧",
            "重新续接",
            "请恢复自动执教",
            "继续上次未完成的任务",
            "请你接着干",
            "继续上一场比赛",
            "keep it going",
            "please pick up where you left off",
        ]:
            with self.subTest(command=text):
                self.assertTrue(proof.continuation_request(text))
        for text in [
            "先别继续",
            "不要再继续了",
            "暂停自动执教",
            "继续前先暂停",
            "先暂停一下再继续",
            "可以继续吗？",
            "可以继续吗",
            "继续？",
            "继续了吗",
            "现在继续了吗",
            "为什么没有继续",
            "怎么让它接着跑",
            "等我让你继续",
            "他说继续",
            "上一段说的是“继续”",
            "‘接着做’",
            "把‘继续工作’写进去",
            "如果赢了就继续",
            "继续，但不要自动续接",
            "接着来，先换个存档",
            "接着踢到月底停止",
            "换个档接着来",
            "重开比赛",
            "再来一遍",
            "不打了",
            "你好",
            "好",
            "准备好了",
            "恢复出厂设置",
            "resume?",
            "should we keep going",
            "do not continue",
            "continue if approved",
            "continue and quit",
            "",
            None,
            0,
        ]:
            with self.subTest(other=text):
                self.assertFalse(proof.continuation_request(text))

    def test_interrupted_native_actions_require_fresh_flow_and_cannot_lose_journal_ids(
        self,
    ):
        request = "fm27-site-" + "a" * 32
        before, after, end = interrupted_match(request)
        opening = before[:6]  # original status, scoped policy and its readback
        closing = after[2:]  # keyed save followed by list
        flow = {
            **status(START),
            "isSaving": False,
            "isProcessing": False,
            "stage": "Daily",
        }

        def verify(old, new=(), save=None):
            proof.verify_continued_writes(
                (opening + list(old), list(new) + (closing if save is None else save)),
                request,
                START["branch"],
                FILE,
            )

        native = {"status": "Applied", "submitted": True, "flowState": flow}
        mail = pair("mail", "respond_inbox_message", **native)
        advance = pair("move", "advance_game", **native)
        verify(mail, advance)
        direct = pair(
            "save",
            "manage_save_game",
            {"operation": "save"},
            **{**native, "flowState": {**flow, **status(end)}},
        )
        verify(mail, advance, direct + closing[2:])
        for change in (
            {"submitted": False},
            {"requestId": None},
            {"requestSaveBranchKey": START["branch"]},
            {"flowState": {}},
            {"flowState": {**flow, "saveBranchKey": "other"}},
            {"flowState": {**flow, "isProcessing": True}},
            {"flowState": {**flow, "isSaving": True}},
        ):
            with self.subTest(change=change), self.assertRaises(proof.Blocked):
                verify(pair("move", "advance_game", **{**native, **change}))
        with self.assertRaises(proof.Blocked):
            verify(pair("move", "advance_game", {"request_id": "lost"}, **native))

        pending = pair(
            "timeout",
            "advance_game",
            status="PendingInGame",
            submitted=True,
            flowState=flow,
            flowStateNeedsRefresh=True,
            message="Time budget reached.",
        )
        fresh = pair(
            "settle", "wait_for_state_change", flowState={**flow, **status(end)}
        )
        verify(pending, fresh)
        with self.assertRaises(proof.Blocked):
            verify(pending, fresh + mail)  # stale date after the independent read
        for bad in (
            [],
            pair("stale", "wait_for_state_change", flowState=flow),
            pair(
                "wrong",
                "get_game_flow_state",
                data={**flow, **status(end), "clubName": "other"},
            ),
        ):
            with self.assertRaises(proof.Blocked):
                verify(pending, bad + mail)

        day = flow["currentDate"]
        unread = pair(
            "inbox",
            "advance_game",
            {"mode": "until_match"},
            ok=False,
            status="Rejected",
            submitted=True,
            flowState=flow,
            daysElapsed=0,
            targetReached=False,
            readbackBefore=f"{day} (Messages)",
            message=f"Continue did not advance at {day} (Messages). FM27 holds Continue until these unread messages are read.",
        )
        args = {"mode": "until_match", "mark_read_before_continue": True}
        applied = {
            **native,
            "targetReached": True,
            "readbackBefore": f"{day} (CanContinue)",
            "flowState": {**flow, "stage": "MatchDay"},
        }
        verify(unread, pair("match", "advance_game", args, **applied))
        for bad in (
            [],
            advance,
            pair("wrong", "advance_game", args, **{**applied, "targetReached": False}),
            pair("wrong", "advance_game", args, **{**applied, "flowState": flow}),
        ):
            with self.assertRaises(proof.Blocked):
                verify(unread, bad)

    def test_interrupted_numbered_advance_stopped_by_unread_messages(self):
        scope = "a" * 32
        request = "fm27-site-" + scope
        before, after, _ = interrupted_match(request)
        branch = START["branch"]
        args = {"mode": "until_date", "target_date": "2032-06-29", "max_days": 3}
        first, last = "2032-06-28", args["target_date"]
        flow = {
            **status(START),
            "currentDate": first,
            "stage": "Daily",
            "isProcessing": False,
            "isSaving": False,
            "continueState": "Messages",
            "mustRespondCount": 0,
            "unreadInboxCount": 2,
            "blockers": [],
            "canContinue": True,
        }
        shared = {
            "submitted": True,
            "receiptSource": "execution",
            "requestTool": "advance_game",
            "requestSaveBranchKey": branch,
            "readbackUnsupported": False,
            "canRecheck": False,
            "daysElapsed": 1,
        }
        first_result = dict(
            shared,
            ok=False,
            status="Rejected",
            targetReached=False,
            flowState=flow,
            requestId=scope + ".q01",
            readbackBefore="2032-06-27 (CanContinue)",
            readbackAfter=f"{first} (Daily / Messages)",
            nextAction="get_inbox",
            stopReason=f"Continue was triggered at {first} (Messages), but state did not advance.",
            message=f"Continue did not advance at {first} (Messages). FM27 holds Continue until these unread messages are read and handled: "
            """'A' (id 101); 'B' (id 102). Read each with get_inbox(mode="message"), answer with respond_inbox_message where a response is offered, then call advance_game again.""",
        )
        last_result = dict(
            shared,
            status="Applied",
            targetReached=True,
            flowState=dict(flow, currentDate=last),
            requestId=scope + ".q02",
            readbackBefore=f"{first} (CanContinue)",
            readbackAfter=f"{last} (Daily / Messages)",
            stopReason="Reached target date.",
            message="Reached target date.",
        )
        details = [
            {
                "messageId": n,
                "subject": title,
                "found": True,
                "isUnread": False,
                "mustRespond": False,
                "actions": [],
            }
            for n, title in (("101", "A"), ("102", "B"))
        ]

        def read(k, query=None, **change):
            data = details[k] | change
            return pair(
                "mail" + str(k),
                "get_inbox",
                {"mode": "message", "message_id": query or data["messageId"]},
                data=data,
            )

        def grouped(a, b):
            calls = json.loads(a[0]["tool_calls"]) + json.loads(b[0]["tool_calls"])
            return [dict(a[0], tool_calls=json.dumps(calls)), a[1], b[1]]

        def chain(initial=None, reads=None, retry=None, query=None):
            return (
                pair(
                    "start",
                    "advance_game",
                    dict(args, request_id="q01"),
                    **(first_result | (initial or {})),
                )
                + (grouped(read(0), read(1)) if reads is None else reads)
                + pair(
                    "finish",
                    "advance_game",
                    dict(args, request_id="q02", max_days=2) | (query or {}),
                    **(last_result | (retry or {})),
                )
            )

        def verify(rows, tail=None):
            proof.verify_continued_writes(
                (before[:6] + rows, after[2:] if tail is None else tail),
                request,
                branch,
                FILE,
            )

        verify(chain())
        verify(chain(reads=read(0) + read(1)))
        for rows in (
            chain()[:-2],
            chain(reads=[]),
            chain(reads=read(0)),
            chain(reads=read(0) + read(1, messageId="101")),
            chain(reads=read(0, query="103") + read(1)),
            chain(reads=read(0, subject="C") + read(1)),
            chain(reads=read(0, isUnread=True) + read(1)),
            chain(reads=read(0, mustRespond=True) + read(1)),
            chain(reads=read(0, actions=[{}]) + read(1)),
            chain(reads=read(0, transient=True) + read(1)),
            chain(reads=read(0, requestSaveBranchKey="other") + read(1)),
            chain(reads=read(0, submitted=True) + read(1)),
            chain(initial={"flowState": dict(flow, mustRespondCount=False)}),
            chain(reads=read(0) + read(1) + pair("other", "get_squad")),
            chain(reads=read(0) + grouped(read(1), chain()[-2:]))[:-2],
            chain(query={"target_date": "2032-06-30"}),
            chain(query={"request_id": "q01"}, retry={"requestId": scope + ".q01"}),
            chain(initial={"readbackBefore": "2032-06-28 (CanContinue)"}),
            chain(
                initial={"message": first_result["message"].replace("id 101", "id 103")}
            ),
            chain(initial={"flowState": dict(flow, unreadInboxCount=3)}),
            chain(retry={"readbackBefore": f"{first} (Messages)"}),
            chain(retry={"flowState": dict(flow, currentDate=last, clubName="Other")}),
            chain(retry={"targetReached": False}),
            *(
                chain(**{side: {key: value}})
                for side in ("initial", "retry")
                for key, value in (
                    ("submitted", False),
                    ("daysElapsed", True),
                    ("receiptSource", "cached"),
                    ("journalReplay", True),
                    ("transient", True),
                    ("requestSaveBranchKey", "other"),
                    ("requestTool", "respond_dialog"),
                    ("readbackUnsupported", True),
                )
            ),
        ):
            with self.assertRaises(proof.Blocked):
                verify(rows)
        with self.assertRaises(proof.Blocked):
            verify(chain(), [])
        with self.assertRaises(proof.Blocked):
            verify(chain()[:5], chain()[5:] + after[2:])

    def test_interrupted_renewals_require_verified_transfer_locks_and_a_fresh_save(
        self,
    ):
        request = "fm27-site-" + "a" * 32
        before, after, _ = interrupted_renewals(request)
        opening, closing = before[:6], after[2:]
        first, refused, second = before[6:8], before[8:10], before[10:]
        checked = after[:2]

        def verify(old=first + refused + second, new=checked, save=closing):
            proof.verify_continued_writes(
                (opening + old, new + save), request, START["branch"], FILE
            )

        with self.subTest(case="both transfer locks verified"):
            verify()

        def change_result(rows, **changes):
            value = proof.unpack(rows[1]["content"])
            content = json.dumps({"result": {**value, **changes}})
            return [rows[0], dict(rows[1], content=content)]

        for flag in ("submitted", "submittedToGame"):
            with self.subTest(q01=flag), self.assertRaises(proof.Blocked):
                verify(old=change_result(first, **{flag: True}) + refused + second)
            with self.subTest(q02=flag), self.assertRaises(proof.Blocked):
                verify(old=first + refused + change_result(second, **{flag: True}))

        reply = proof.unpack(checked[1]["content"])
        step = reply["steps"][0]
        wrong_player = step["message"].replace("队长乙", "前锋甲")
        wrong_day = step["message"].replace(str(START["day"]), str(END["day"]))
        for change in (
            {"requestId": request[-32:] + ".q01"},
            {"proposalId": "0000000001"},
            {"saveBranchKey": END["branch"]},
            {"timing": dict(reply["timing"], name="propose_transfer_action")},
            {"timing": dict(reply["timing"], proposalId="0000000001")},
            {"timing": dict(reply["timing"], submitMs=1)},
            {"status": "Unverified"},
            {"submitted": True},
            {"ok": True},
            {"completedSteps": 1},
            {"steps": [step, step]},
            {"steps": [dict(step, title="另一提案")]},
            {"steps": [dict(step, submittedToGame=True)]},
            {"steps": [{k: v for k, v in step.items() if k != "submittedToGame"}]},
            {"steps": [dict(step, message=wrong_player)]},
            {"steps": [dict(step, message=wrong_day)]},
            {"steps": [dict(step, message="No renewal action available.")]},
        ):
            with self.subTest(change=change), self.assertRaises(proof.Blocked):
                verify(new=change_result(checked, **change))

        def other_check(state):
            return pair(
                "other-" + state,
                "check_proposal",
                {"proposal_id": reply["proposalId"]},
                status=state,
                requestId=reply["requestId"],
                proposalId=reply["proposalId"],
                saveBranchKey=START["branch"],
            )

        def change_args(rows, **changes):
            data = json.loads(rows[0]["tool_calls"])
            data[0]["function"]["arguments"].update(changes)
            return [dict(rows[0], tool_calls=json.dumps(data)), rows[1]]

        applied = other_check("Applied")
        polling = change_result(other_check("Processing"), totalSteps=1)
        verify(new=polling + checked)
        previous = first + refused
        for label, changes in (
            ("no originating proposal", {"old": previous}),
            ("no q01 check", {"old": first + second}),
            ("no q02 check", {"new": []}),
            (
                "call crosses interruption",
                {"old": previous + second + checked[:1], "new": checked[1:]},
            ),
            (
                "different operation",
                {"old": previous + change_args(second, operation="submit_offer")},
            ),
            ("no player ID", {"old": previous + change_args(second, player_id=None)}),
            ("ambiguous lookup", {"new": change_args(checked, request_id="q01")}),
            (
                "no title",
                {
                    "old": previous + change_args(second, title=None),
                    "new": change_result(checked, steps=[dict(step, title=None)]),
                },
            ),
            (
                "submitted while polling",
                {"new": change_result(polling, submitted=True) + checked},
            ),
            ("already applied", {"new": applied + checked}),
            (
                "reopened after applying",
                {"new": applied + polling + checked},
            ),
            ("later applied", {"new": checked + applied}),
            ("no save", {"save": []}),
            ("save not listed", {"save": closing[:2]}),
        ):
            with self.subTest(case=label), self.assertRaises(proof.Blocked):
                verify(**changes)

    def test_reconnect_requires_the_original_process_and_a_new_verified_grant(self):
        request = "fm27-site-" + "a" * 32
        scope = request[-32:]
        before, after, _ = interrupted_renewals(request)
        common = dict(
            status(START),
            stateEpoch="same-process",
            canApplyWrites=True,
            canConfirmProposals=True,
            policyScope="mcp_session",
            gameplayPaused=False,
            autoCheckpointBeforeMatch=False,
            busyTool=None,
            blockingIssueId=None,
            activeProposalId=None,
        )
        old = dict(
            common,
            autonomyPolicy="full_auto",
            requestScope=scope,
            directActionsEnabled=True,
            policyRevision=3,
        )
        before[4:6] = pair("old", "get_status", **old)
        fresh = dict(
            common,
            autonomyPolicy="assisted",
            requestScope=None,
            directActionsEnabled=False,
            policyRevision=0,
        )
        args = {
            "policy": "full_auto",
            "request_scope": scope,
            "auto_checkpoint_before_match": False,
        }
        grant = {
            "policy": "full_auto",
            "requestScope": scope,
            "autoCheckpointBeforeMatch": False,
            "policyScope": "mcp_session",
            "policyRevision": 1,
        }
        restored = dict(old, policyRevision=1)

        def reconnect(first=fresh, policy=grant, last=restored, settings=args):
            return (
                pair("fresh", "get_status", **first)
                + pair("grant", "set_autonomy_policy", settings, **policy)
                + pair("check", "get_status", **last)
            )

        def verify(original, follow):
            proof.verify_continued_writes(
                (original, follow), request, START["branch"], FILE
            )

        checked, save = after[:2], after[2:]
        rows = reconnect()
        verify(before, checked + rows + save)
        for key, item, fields in (
            (
                "first",
                fresh,
                {
                    "requestScope": "b" * 32,
                    "policyRevision": 2,
                    "autonomyPolicy": "full_auto",
                    "stateEpoch": "restart",
                    "canApplyWrites": False,
                    "canConfirmProposals": False,
                    "directActionsEnabled": True,
                    "activeProposalId": "x",
                    "gameplayPaused": True,
                    "blockingIssueId": "bug",
                    "saveBranchKey": "other",
                },
            ),
            (
                "settings",
                args,
                {
                    "policy": "assisted",
                    "request_scope": "b" * 32,
                    "auto_checkpoint_before_match": True,
                },
            ),
            (
                "policy",
                grant,
                {"policyRevision": 2, "requestScope": "b" * 32, "policy": "supervised"},
            ),
            (
                "last",
                restored,
                {
                    "requestScope": None,
                    "policyRevision": 2,
                    "currentDate": "2032-06-28",
                    "stateEpoch": "restart",
                    "clubName": "another",
                    "autoCheckpointBeforeMatch": True,
                },
            ),
        ):
            for field, value in fields.items():
                change = {key: dict(item, **{field: value})}
                with (
                    self.subTest(key=key, field=field),
                    self.assertRaises(proof.Blocked),
                ):
                    verify(before, checked + reconnect(**change) + save)
        for bad in (
            rows[2:],  # a revision reset cannot pass as a regular policy update
            rows[:2],
            rows[:4],
            rows[:2] + rows[4:],
            rows[:2] + save + rows[2:],
        ):
            with self.assertRaises(proof.Blocked):
                verify(before, checked + bad + save)
        with self.assertRaises(proof.Blocked):
            verify(before + checked + rows, save)  # not at an interruption
        with self.assertRaises(proof.Blocked):
            verify(before, rows + checked + save)  # previous proposal still outstanding

    def test_navigation_only_proves_the_requested_page(self):
        request = "fm27-site-" + "a" * 32
        before, after, _ = interrupted_match(request)
        page = {"screen": "staff", "navigated": True, "pageReady": True}

        def verify(reply):
            nav = pair("nav", "navigate_to_screen", {"screen": "staff"}, **reply)
            proof.verify_continued_writes(
                (before, after[:2] + nav + after[2:]), request, START["branch"], FILE
            )

        verify({"data": page})
        for reply in (
            {"data": dict(page, screen="captains")},
            {"data": dict(page, navigated=False)},
            {"data": dict(page, pageReady=False)},
            {"data": page, "submitted": True},
            {"data": page, "proposalId": "p"},
            {"data": page, "ok": False},
        ):
            with self.subTest(reply=reply), self.assertRaises(proof.Blocked):
                verify(reply)

    def test_numbered_timeout_requires_a_settled_read_at_the_requested_date(self):
        request = "fm27-site-" + "a" * 32
        before, after, end = interrupted_match(request)
        before[4:6] = pair(
            "verified",
            "get_status",
            **status(START),
            policyRevision=3,
            requestScope=request[-32:],
            stateEpoch="same",
        )
        flow = dict(
            status(START),
            stage="Daily",
            continueState="CanContinue",
            isProcessing=False,
            isSaving=False,
        )
        target = dict(flow, **status(end))
        args = {
            "mode": "until_date",
            "target_date": target["currentDate"],
            "request_id": "advance",
        }
        result = {
            "requestId": request[-32:] + ".advance",
            "requestSaveBranchKey": START["branch"],
            "status": "PendingInGame",
            "submitted": True,
            "message": f"Time budget reached. Last verified date: {START['day']}; Continue presses submitted: 1.",
            "readbackAfter": f"{START['day']} (Daily / CanContinue)",
            "flowStateNeedsRefresh": True,
            "flowState": flow,
        }

        def settled(read=target, **change):
            value = {
                "flowState": read,
                "transient": False,
                "reason": "settled",
                "stateEpoch": "same",
            }
            return pair(
                "wait",
                "wait_for_state_change",
                {"until": "settled"},
                **dict(value, **change),
            )

        def verify(rows, reply=result, move=args):
            advance = pair("step", "advance_game", move, **reply)
            proof.verify_continued_writes(
                (before, after[:2] + advance + rows + after[2:]),
                request,
                START["branch"],
                FILE,
            )

        verify(settled())
        verify(
            pair(
                "flow",
                "get_game_flow_state",
                data=target,
                transient=False,
                stateEpoch="same",
            )
        )
        for bad in (
            [],
            settled(flow),
            settled(dict(target, currentDate="2032-07-03")),
            settled(dict(target, currentDate="2032-07-05")),
            settled(dict(target, isProcessing=True)),
            settled(dict(target, saveBranchKey="other")),
            settled(dict(target, clubName="other")),
            settled(transient=True),
            settled(stateEpoch="restart"),
            settled(reason="timeout"),
            pair(
                "write",
                "respond_inbox_message",
                flowState=flow,
                submitted=True,
                status="Applied",
            )
            + settled(),
        ):
            with self.subTest(rows=bad), self.assertRaises(proof.Blocked):
                verify(bad)
        for k, v in {
            "requestId": None,
            "requestSaveBranchKey": "other",
            "submitted": False,
            "flowStateNeedsRefresh": False,
            "message": result["message"].replace("1.", "0."),
            "readbackAfter": "other",
            "targetReached": True,
            "proposalId": "other",
        }.items():
            with self.subTest(field=k), self.assertRaises(proof.Blocked):
                verify(settled(), dict(result, **{k: v}))
        with self.assertRaises(proof.Blocked):
            verify(settled(), move=dict(args, request_id="r1"))

    def test_continuation_requires_all_pairs_and_preserves_request_identity(self):
        request = "fm27-site-" + "a" * 32
        before, after, _ = interrupted_match(request)

        def verify(first, last):
            proof.verify_continued_writes((first, last), request, START["branch"], FILE)

        verify(before, after)
        for i in range(len(before)):
            with self.subTest(before=i), self.assertRaises(proof.Blocked):
                verify(before[:i] + before[i + 1 :], after)
        for i in range(len(after)):
            with self.subTest(after=i), self.assertRaises(proof.Blocked):
                verify(before, after[:i] + after[i + 1 :])
        for index, changes in (
            (1, {"proposalId": "different"}),
            (1, {"status": "Processing"}),
            (1, {"status": "Failed"}),
            (1, {"requestId": "a" * 32 + ".r3"}),
            (1, {"saveBranchKey": "wrong"}),
            (3, {"requestId": "b" * 32 + ".r2"}),
            (3, {"requestSaveBranchKey": "wrong"}),
            (3, {"submitted": False}),
            (3, {"status": "Unverified"}),
        ):
            revised = [dict(m) for m in after]
            v = json.loads(revised[index]["content"])
            v["result"].update(changes)
            revised[index]["content"] = json.dumps(v)
            with self.subTest(change=changes), self.assertRaises(proof.Blocked):
                verify(before, revised)
        for first, last in (
            (before[:-1], before[-1:] + after),
            (before, after[2:]),
            (before, after + after[-2:]),
            (
                before,
                [
                    *after[:1],
                    {**after[1], "tool_name": "mcp__fm27__get_status"},
                    *after[2:],
                ],
            ),
            (before, json.loads(json.dumps(after).replace("r2", "r1"))),
            (
                before[:5]
                + [
                    {
                        **before[5],
                        "content": before[5]["content"].replace(
                            '"policyRevision": 3', '"policyRevision": 4'
                        ),
                    }
                ]
                + before[6:],
                after,
            ),
        ):
            with self.assertRaises(proof.Blocked):
                verify(first, last)

    def test_file_proof_checks_the_seventh_tick_and_size(self):
        stamp = START["save_stamp"]
        self.assertTrue(proof.matches_file(SOURCE, FILE, stamp))
        self.assertTrue(proof.matches_file(SOURCE, FILE, stamp.replace("+00:00", "Z")))
        for altered in ("1234568", "123456", "12345670"):
            self.assertFalse(
                proof.matches_file(SOURCE, FILE, stamp.replace("1234567", altered))
            )
        self.assertFalse(
            proof.matches_file(SOURCE, FILE, stamp.replace("/100", "/101"))
        )
        self.assertFalse(proof.matches_file(SOURCE, "other.fm", stamp))
        self.assertFalse(proof.matches_file(SOURCE, FILE, stamp.replace("+00:00", "")))

    def test_calendar_budget_across_new_year(self):
        self.assertIn("2032-01-05", relay.prompt("2031-12-29", START["branch"]))

    def test_cup_deadline_does_not_end_league_recruitment(self):
        text = relay.prompt("2033-06-11", START["branch"])
        self.assertIn("本队联赛主转会窗、临时短窗、杯赛报名与到队日", text)
        self.assertIn("不能证明主窗关闭", text)
        self.assertIn("保留引援待办", text)
        self.assertIn("先核在途交易", text)
        self.assertIn("不能重复报价", text)

    def test_registration_prompt_routes_stale_draft_to_readback(self):
        text = relay.prompt("2035-02-02", START["branch"])
        self.assertIn("同份名单只提交一次", text)
        self.assertIn("已回收件箱就直接用 allow_navigation=true", text)
        self.assertIn("核其余规则、剩余名额和指定变更", text)
        self.assertIn("旧页仍有草稿时勿重交", text)
        self.assertIn("portal、查流程、重读名单、再查流程", text)
        self.assertIn("hasMadeChanges=false 且 hasUnconfirmedChanges=false", text)

    def test_registration_prompt_distinguishes_first_edit_from_pending_submission(self):
        text = relay.prompt(
            "2036-02-01", START["branch"], request="fm27-site-" + "a" * 32
        )
        before, after = text.split("报名提交后", 1)
        for instruction in (
            "人员变化后重读全表",
            "转会关窗不等于报名截止",
            "首读任一草稿标志为真或缺失",
            "只读并留带日期的【报名】待办",
            "同赛事必回、实际报名截止或临赛确需，且无待核提交",
            "核原回执、全表和授权",
        ):
            self.assertIn(instruction, before)
        for instruction in (
            "答完先在原页读全表",
            "按顺序复查一次",
            "单独 report_issue 并写 dispatch=pause",
            "不得以待办代替暂停",
            "禁止 advance_game、比赛或改名单",
            "即使后来出现必回也不得改点邮件「确定选择」",
        ):
            self.assertIn(instruction, after)

    def test_recovery_prompt_distinguishes_waiting_from_faults(self):
        text = relay.prompt("2035-08-25", START["branch"])
        for instruction in (
            "Busy 中的提案号属于阻塞者",
            "等待到时仍在处理不算失败",
            "传输超时先停写",
            "无新证据不循环",
            "审批被拒、超时或未确认立即停手",
            "PartialStopped 逐步核已提交、待核和未执行，不自动补交",
            "submitted=true 且 Unverified 先停写",
            "勿为清空普通未读反复改每月发送频率",
            "结果无法核实不得继续交班",
            "编辑与确认都带 expected_competition",
            "故障、结果未知、授权冲突、审批受阻或需玩家决定时写 dispatch=pause",
        ):
            self.assertIn(instruction, text)

    def test_injury_prompt_checks_pending_draft_before_resuming(self):
        text = relay.prompt("2034-04-16", START["branch"])
        self.assertIn("mustSubOff 的 ID 和战术槽位", text)
        self.assertIn("换人 PendingInGame 先查面板", text)
        self.assertIn("close_panel 确认，勿先 resume", text)
        self.assertIn("查原提案。结果不明禁止重发", text)

    def test_close_player_chat_using_the_enabled_reply(self):
        text = relay.prompt("2034-02-01", START["branch"])
        self.assertIn("仅 canEndTalk=true 时用 end_talk", text)
        self.assertIn("结束聊天", text)
        self.assertIn("action=reply", text)
        self.assertIn("option_index", text)
        self.assertIn("ConversationEnded", text)

    def test_recheck_an_empty_chat_before_ending_it(self):
        text = relay.prompt("2034-12-16", START["branch"])
        self.assertIn("options 为空，先单独重读 get_active_conversation", text)
        self.assertIn("已关就查流程，不再 end_talk", text)
        self.assertIn("明确未提交并提示 No active conversation in FM27.", text)
        self.assertIn(
            "不重试，依次核对 get_game_flow_state 和 get_inbox(filter=must_respond)",
            text,
        )

    def test_after_leaving_match_verify_required_message_before_advancing(self):
        text = relay.prompt(
            "2033-09-11", START["branch"], request="fm27-site-" + "a" * 32
        )
        self.assertIn("leave_match 成功后先读 get_game_flow_state", text)
        self.assertIn(
            "must_respond 列表，列表空则查 alerts 的 unreadMessageItems", text
        )
        self.assertIn("按 message_id 读 message 详情", text)
        self.assertIn("勿用 advance_game 试探", text)
        self.assertIn("逐题核对最新 conversationKey 串行回答，结束再读流程", text)

    def test_only_validated_ticket_ids_cross_the_reset(self):
        payload = {
            "request": "fm27-site-" + "a" * 32,
            "source": 4,
            "probe": False,
            "branch": START["branch"],
            "day": START["day"].isoformat(),
        }
        with patch.dict(os.environ, FM27_BRANCH_PREFIX=ROOT):
            relay.check_request(dict(payload, notices=["abcde01234", "pending"]))
            for value in [
                "abcde01234",
                ["load"],
                ["123456789a\n"],
                ["pending"] * 21,
                [3],
            ]:
                with self.assertRaises(ValueError):
                    relay.check_request(dict(payload, notices=value))
        prompt = relay.prompt(payload["day"], payload["branch"], ["abcde01234"])
        self.assertIn("abcde01234", prompt)
        self.assertIn("report_issue", prompt)

    def test_policy_readback_follows_the_dispatch_scoped_set(self):
        request = "fm27-site-" + "a" * 32
        text = relay.prompt("2033-06-11", START["branch"], request=request)
        before, scope, after = text.partition(f'request_scope="{request[-32:]}"')
        self.assertTrue(scope)
        self.assertLess(
            before.index("单独只读 get_status"), before.index("set_autonomy_policy")
        )
        self.assertIn("禁止并行设置授权", before)
        readback = after.index("单独调用 get_status")
        self.assertIn("requestScope", after[readback:])
        self.assertIn("policyRevision", after[readback:])
        recovery = after[readback:]
        for condition in (
            "首次未核准就停手",
            "本轮已核准后",
            "assisted、policyRevision=0、requestScope 为空",
            "stateEpoch、分支、球队、当前日期、流程和目标未变",
            "无暂停、故障和未决操作",
            "原范围、模式和备份",
            "整轮最多两次",
            "每次单独设置并单独回读",
            "不重放写入",
            "原号结果不明、提案待核、保存被拒、范围冲突或超限立即停手",
            "禁止反复设置或尝试保存",
            "get_status 复核本轮授权",
        ):
            self.assertIn(condition, recovery)
        self.assertEqual(1, text.count(request[-32:]))
        self.assertNotIn("恢复授权", relay.prompt("2033-06-11", START["branch"]))

    def test_dispatch_separates_live_dialog_from_release_history(self):
        text = relay.prompt(
            "2033-06-11", START["branch"], request="fm27-site-" + "a" * 32
        )
        self.assertIn("传 expected_dialog_key", text)
        self.assertIn("无弹窗不点击", text)
        self.assertIn("initialReadbackAfter 是历史记录", text)
        self.assertIn("按原号核实离队与自由身", text)

    def test_dispatch_identity_and_active_log(self):
        a = "fm27-site-" + "a" * 32
        b = "fm27-site-" + "b" * 32
        text = relay.prompt("2033-05-29", START["branch"], request=a)
        self.assertIn(a[-32:], text)
        self.assertEqual(text, relay.prompt("2033-05-29", START["branch"], request=a))
        self.assertNotIn(
            a[-32:], relay.prompt("2033-05-29", START["branch"], request=b)
        )
        self.assertIn("dispatch=pause", text)
        with TemporaryDirectory() as root:
            file = Path(root) / "BUGS.md"
            file.write_text("# 活跃\\n")
            for _ in range(2):
                relay.append_tickets(file, ["bad", "abcdef1234", "pending"])
            self.assertEqual(file.read_text().count("abcdef1234"), 1)
            self.assertEqual(file.read_text().count("待补报"), 1)
            self.assertNotIn("bad", file.read_text())
            alias = Path(root) / "link"
            alias.symlink_to(file)
            with self.assertRaises(OSError):
                relay.append_tickets(alias, ["0123456789"])

    def test_same_save_can_change_club(self):
        self.assertTrue(proof.verify_round(START, END, evidence(), FILE))
        same = {**END, "club": START["club"], "branch": START["branch"]}
        self.assertFalse(proof.verify_round(START, same, evidence(same), FILE))

    def test_no_rewind_replacement_or_empty_run(self):
        for edit in (
            {"branch": "other-fm-" + "a" * 12},
            {"club": START["club"]},
            {"day": date(2032, 5, 30)},
            {"day": START["day"]},
            {"save_stamp": START["save_stamp"]},
            {"save_stamp": "changed/200"},
        ):
            end = {**END, **edit}
            with self.subTest(edit=edit), self.assertRaises(proof.Blocked):
                proof.verify_round(START, end, evidence(end), FILE)

    def test_missing_or_failed_receipt(self):
        failed = evidence()
        failed[1][1]["status"] = "Pending"
        for e in (evidence()[1:], evidence()[:-1], failed, evidence()[::-1]):
            with self.assertRaises(proof.Blocked):
                proof.verify_round(START, END, e, FILE)

    def test_direct_save_must_prove_native_submission_and_current_file(self):
        e = evidence()
        item = e[1][1]
        del item["requestSaveBranchKey"]
        item["submitted"] = True
        item["flowState"]["isSaving"] = False
        self.assertTrue(proof.verify_round(START, END, e, FILE))
        for edit in (
            {"submitted": False},
            {"requestId": "keyed"},
            {"requestSaveBranchKey": START["branch"]},
            {"requestSaveBranchKey": None},
            {"flowState": status(END)},
            {"flowState": {**status(END), "isSaving": True}},
            {"flowState": {**status(END), "isDuringMatch": True}},
        ):
            bad = [e[0], ("save", {**item, **edit}), e[2]]
            with self.subTest(edit=edit), self.assertRaises(proof.Blocked):
                proof.verify_round(START, END, bad, FILE)
        for bad in (e[:-1], e + [("save", {"ok": False})]):
            with self.assertRaises(proof.Blocked):
                proof.verify_round(START, END, bad, FILE)
        with self.assertRaises(proof.Blocked):
            proof.verify_round(START, {**END, "save_stamp": "another/200"}, e, FILE)

    def test_only_fixed_relay_input(self):
        data = {
            "request": "fm27-site-" + "c" * 32,
            "source": 4,
            "day": "2032-07-04",
            "probe": False,
            "branch": END["branch"],
        }
        with patch.dict(os.environ, FM27_BRANCH_PREFIX=ROOT):
            relay.check_request(data)
            for extra in (
                {"chat": "another"},
                {"text": "test"},
                {"day": "2032-07-32"},
                {"branch": "another"},
                {"request": "test"},
                {"source": True},
                {"probe": "true"},
            ):
                with self.assertRaises(ValueError):
                    relay.check_request({**data, **extra})


@unittest.skipUnless(os.environ.get("FM27_TEST_DISPATCH") == "1", "requires PostgreSQL")
class QueueTests(unittest.TestCase):
    def setUp(self):
        import psycopg
        from psycopg.rows import dict_row

        import dispatcher as worker

        self.w = worker
        self.c = psycopg.connect(autocommit=True, row_factory=dict_row)
        self.addCleanup(self.c.close)
        self.enterContext(self.c.transaction(force_rollback=True))
        schema = "test_fm27_" + uuid.uuid4().hex
        self.c.execute("CREATE SCHEMA " + schema)
        self.c.execute("SET LOCAL search_path = " + schema)
        self.c.execute("CREATE TABLE goal_edits(id integer, status text)")
        self.c.execute(Path(__file__).with_name("dispatch.sql").read_text())
        self.enterContext(
            patch.dict(
                os.environ,
                FM27_CHAT="chat",
                FM27_SAVE_NAME=FILE,
                FM27_MCP_URL="test",
                FM27_BRANCH_PREFIX=ROOT,
            )
        )
        self.folder = Path(self.enterContext(TemporaryDirectory()))
        self.enterContext(patch.object(proof, "PROFILE", self.folder))
        self.db = sqlite3.connect(self.folder / "state.db")
        self.addCleanup(self.db.close)
        self.db.executescript("""
            CREATE TABLE session_admissions(seq,status,outcome,admission_id,request_id,generation,target_session_id);
            INSERT INTO session_admissions VALUES (4,'terminal','completed','old','previous',1,'chat');
            CREATE TABLE messages(id INTEGER PRIMARY KEY,session_id DEFAULT 'chat',role,tool_name,tool_call_id,tool_calls,content,active DEFAULT 1,platform_message_id,display_kind);
        """)
        self.enterContext(patch.object(proof, "PROJECT", self.folder))
        self.c.execute("CREATE TABLE meta(name text PRIMARY KEY, value text NOT NULL)")
        self.c.execute("INSERT INTO meta VALUES('save_file',%s)", (json.dumps(SOURCE),))
        self.publish_depth()
        self.job = worker.enqueue(self.c, 4, START, "test")
        self.live = self.enterContext(
            patch.object(worker, "observe", return_value=(START, {}))
        )
        self.exchange = self.enterContext(
            patch.object(worker, "exchange", return_value="synced")
        )
        self.send = self.enterContext(
            patch.object(worker, "send", return_value="accepted")
        )

    def publish_depth(self, **changes):
        day = START["day"].isoformat()
        brief = "已核实的当日阵容"
        snapshot = {
            "club": START["club"],
            "branch": START["branch"],
            "day": day,
            "depth": {
                "savedDay": day,
                "players": [{"first": True, "ratings": {"GK": 20}}],
                "source": SOURCE,
                "truncated": False,
                **changes,
            },
            "depthBrief": brief,
            "briefSha256": hashlib.sha256(brief.encode()).hexdigest(),
        }
        (self.folder / "COACHING.json").write_text(
            json.dumps({"generatedBy": "fm27-career-archive", "snapshot": snapshot})
        )
        (self.folder / "COACHING.md").write_text(brief)

    def test_wait_for_exact_save_and_both_published_files_before_sending(self):
        self.enable()
        self.c.execute(
            "UPDATE meta SET value=%s WHERE name='save_file'",
            (json.dumps({**SOURCE, "stamp": "5/2/100"}),),
        )
        first = self.tick()
        self.assertEqual(first["phase"], "waiting")
        self.assertIn("深度数据", first["reason"])
        self.assertEqual(first, self.tick())
        self.c.execute(
            "UPDATE meta SET value=%s WHERE name='save_file'", (json.dumps(SOURCE),)
        )
        for changes in (
            {"source": {**SOURCE, "revision": "older"}},
            {"savedDay": "2032-06-26"},
            {"truncated": True},
            {"players": []},
        ):
            self.publish_depth(**changes)
            self.assertIn("深度简报", self.tick()["reason"])
        self.publish_depth()
        (self.folder / "COACHING.md").write_text("old")
        self.assertEqual(self.tick()["phase"], "waiting")
        (self.folder / "COACHING.json").unlink()
        self.assertEqual(self.tick()["phase"], "waiting")
        self.enable(False)
        self.publish_depth()
        self.tick()
        self.send.assert_not_called()
        self.enable()
        self.assertEqual(self.tick()["phase"], "sending")
        self.send.assert_called_once()
        self.assertEqual(self.send.call_args.args[0]["request_id"], first["request_id"])
        self.c.execute("DELETE FROM meta")
        self.admit()
        self.assertEqual(self.tick()["phase"], "running")
        self.send.assert_called_once()

    def test_tick_rechecks_live_save_while_waiting_for_depth(self):
        self.enable()
        self.c.execute("DELETE FROM meta")
        self.assertEqual(self.tick()["phase"], "waiting")
        self.live.return_value = ({**START, "save_stamp": "other/123"}, {})
        self.assertEqual(self.tick()["phase"], "blocked")
        self.send.assert_not_called()

    def tick(self):
        self.w.Dispatcher(self.c).tick()
        return self.w.current(self.c)

    def test_desktop_controls_respect_active_admissions_and_dispatch(self):
        self.admit()
        for enabled in (False, True):
            self.enable(enabled)
            self.c.execute("""UPDATE game_control SET action='start',phase='queued',instance='off',
                 target='off',seen_at=now(),changed_at=now()""")
            self.tick()
            r = self.c.execute("SELECT phase,reason FROM game_control").fetchone()
            self.assertEqual(r["phase"], "idle")
            self.assertIn("暂停" if enabled else "未完成", r["reason"])
            self.send.assert_not_called()

    def test_only_web_demand_probes_and_coalesces(self):
        with patch("game.remote", side_effect=["1-2", "activation"]) as desktop:
            self.tick()
            desktop.assert_not_called()
            self.w.game.observe_desktop(self.c, user_request=True)
            self.w.game.observe_desktop(self.c, user_request=True)
            self.assertEqual(
                [c.args for c in desktop.call_args_list],
                [("status",), ("startup", "1-2")],
            )
            row = self.c.execute("select * from game_control").fetchone()
            self.assertEqual(row["instance"], "1-2")
            self.assertIn("Denuvo 激活", row["reason"])
        self.c.execute("UPDATE game_control SET seen_at=NULL")
        with patch("game.remote", side_effect=["1-2", "unknown"]):
            self.w.game.observe_desktop(self.c, user_request=True)
        after = self.c.execute("select * from game_control").fetchone()
        self.assertEqual(after["reason"], "")
        self.assertEqual(row["revision"], after["revision"])

    def test_idle_hint_preserves_action_receipt_and_skips_automatic_play(self):
        self.c.execute("UPDATE game_control SET instance='1-2',reason='receipt'")
        with patch("game.remote", side_effect=["1-2", "activation"]):
            self.w.game.observe_desktop(self.c, user_request=True)
        self.assertEqual(
            self.c.execute("select reason from game_control").fetchone()["reason"],
            "receipt",
        )
        self.c.execute(
            "UPDATE game_control SET seen_at=NULL,changed_at=now()-interval '3 minutes'"
        )
        with patch("game.remote", side_effect=["1-2", "unsupported-27314995"]):
            self.w.game.observe_desktop(self.c, user_request=True)
        self.assertIn(
            "27314995",
            self.c.execute("select reason from game_control").fetchone()["reason"],
        )
        self.enable()
        self.c.execute("UPDATE game_control SET seen_at=NULL")
        with patch("game.remote", return_value="1-2") as desktop:
            self.w.game.observe_desktop(self.c, user_request=True)
        desktop.assert_called_once_with("status")

    def test_idle_hint_is_ready_when_the_observation_becomes_fresh(self):
        def reading(action, target=None):
            if action == "status":
                return "1-2"
            self.assertIsNone(
                self.c.execute("SELECT seen_at FROM game_control").fetchone()["seen_at"]
            )
            return "activation"

        with patch("game.remote", side_effect=reading):
            self.w.game.observe_desktop(self.c, user_request=True)
        row = self.c.execute("SELECT seen_at,reason FROM game_control").fetchone()
        self.assertIsNotNone(row["seen_at"])
        self.assertEqual(row["reason"], self.w.game.ACTIVATION)

    def test_idle_probe_does_not_publish_a_replaced_process(self):
        with patch("game.remote", side_effect=["1-2", "changed"]):
            self.w.game.observe_desktop(self.c, user_request=True)
        row = self.c.execute("SELECT seen_at,instance FROM game_control").fetchone()
        self.assertIsNone(row["seen_at"])
        self.assertEqual(row["instance"], "off")

    def test_idle_hint_leaves_a_new_command_untouched(self):
        def reading(action, target=None):
            if action == "status":
                return "1-2"
            self.c.execute("""UPDATE game_control SET phase='queued',action='exit',
                reason='pending',target=instance,revision=revision+1""")
            return "activation"

        with patch("game.remote", side_effect=reading):
            self.w.game.observe_desktop(self.c, user_request=True)
        self.assertEqual(
            self.c.execute("select reason from game_control").fetchone()["reason"],
            "pending",
        )

    def test_unknown_desktop_action_is_only_followed_by_status(self):
        self.c.execute("""UPDATE game_control SET action='start',phase='queued',instance='off',
                 target='off',seen_at=now(),changed_at=now()""")
        with patch(
            "game.remote", side_effect=[proof.Blocked("timeout"), "1-2"]
        ) as desktop:
            self.tick()
            self.tick()
            self.assertEqual(
                [c.args[0] for c in desktop.call_args_list], ["start", "status"]
            )
            current = self.c.execute(
                "select phase,instance from game_control"
            ).fetchone()
            self.assertEqual(current, {"phase": "idle", "instance": "1-2"})

    def test_interrupted_desktop_offer_does_not_replay(self):
        self.c.execute("""UPDATE game_control SET action='exit',phase='sent',instance='1-3',
             target='1-3',seen_at=now(),changed_at=now()""")
        job = self.tick()
        r = self.c.execute("SELECT phase,reason FROM game_control").fetchone()
        self.assertEqual(r["phase"], "idle")
        self.assertIn("中断", r["reason"])
        self.assertEqual(job["phase"], "queued")
        self.send.assert_not_called()

    def enable(self, mode=True):
        self.c.execute("UPDATE dispatch_control SET enabled=%s", (mode,))

    def admit(self, status="started"):
        self.db.execute(
            "INSERT INTO session_admissions VALUES (5,?,NULL,'admit',?,2,'chat')",
            (status, self.job["request_id"]),
        )
        self.db.commit()

    def complete(self, op="save", decision="continue"):
        self.db.execute(
            "UPDATE session_admissions SET status='terminal',outcome='completed' WHERE seq=5"
        )
        self.db.execute(
            "INSERT INTO messages(role,platform_message_id) VALUES ('user','admit')"
        )
        for i, (name, detail) in enumerate(evidence()):
            if name in ("save", "list"):
                f = {
                    "name": "mcp__fm27__manage_save_game",
                    "arguments": {"operation": op if name == "save" else name},
                }
                self.db.execute(
                    "INSERT INTO messages(role,tool_calls) VALUES ('assistant',?)",
                    (json.dumps([{"function": f, "id": i}]),),
                )
                name = "manage_save_game"
            self.db.execute(
                "INSERT INTO messages(role,tool_call_id,tool_name,content) VALUES ('tool',?,?,?)",
                (i, "mcp__fm27__" + name, json.dumps({"result": detail})),
            )
        self.db.commit()
        self.live.return_value = (END, {"dispatch": decision})

    def test_missing_issue_is_reported_before_reset_without_replaying_actions(self):
        self.admit()
        self.complete()
        fn = {
            "name": "mcp__fm27__propose_club_management",
            "arguments": {"operation": "hold_team_meeting"},
        }
        self.db.execute(
            "INSERT INTO messages(role,tool_calls) VALUES ('assistant',?)",
            (json.dumps([{"function": fn, "id": 11}]),),
        )
        self.db.execute(
            "INSERT INTO messages(role,tool_call_id,tool_name,content) VALUES ('tool',11,?,?)",
            (
                fn["name"],
                json.dumps({"result": {"status": "Failed", "submitted": False}}),
            ),
        )
        self.db.commit()
        with patch("dispatch_issues.MCP") as mcp:
            mcp.return_value.read.return_value = {"ok": True, "issueId": "012345abcd"}
            self.enable()
            successor = self.tick()
            self.assertFalse(self.w.control(self.c)["enabled"])
            self.assertEqual(self.exchange.call_args.args[0]["notices"], ["012345abcd"])
            self.assertEqual(successor["phase"], "queued")
            mcp.return_value.read.assert_called_once()
            self.assertEqual(mcp.return_value.read.call_args.args[0], "report_issue")
            self.assertEqual(
                self.w.previous_notices(
                    self.c, dict(successor, branch=START["branch"])
                ),
                ["012345abcd"],
            )
            self.assertFalse(self.w.previous_notices(self.c, successor))
            self.send.assert_not_called()

    def report(self, category="bug", active=True, call=34):
        fn = {
            "name": "mcp__fm27__report_issue",
            "arguments": {"category": category, "tool_name": "get_inbox"},
        }
        self.db.execute(
            "INSERT INTO messages(role,tool_calls) VALUES ('assistant',?)",
            (json.dumps([{"function": fn, "id": call}]),),
        )
        self.db.execute(
            "INSERT INTO messages(role,tool_call_id,tool_name,content) VALUES ('tool',?,?,?)",
            (
                call,
                fn["name"],
                json.dumps(
                    {"result": {"ok": True, "issueId": "012345abcd", "active": active}}
                ),
            ),
        )
        self.db.commit()

    def test_live_receipt_disables_dispatch_before_end_and_preserves_ticket(self):
        self.admit()
        self.enable()
        self.db.execute(
            "INSERT INTO messages(role,platform_message_id) VALUES ('user','admit')"
        )
        self.report("feature_request")
        self.report(active=False, call=35)
        self.tick()
        self.assertTrue(self.w.control(self.c)["enabled"])
        self.report(call=36)
        job = self.tick()
        self.assertFalse(self.w.control(self.c)["enabled"])
        self.assertIn("012345abcd", job["reason"])
        self.assertEqual(job, self.tick())
        self.exchange.assert_not_called()
        self.db.execute(
            "UPDATE session_admissions SET status='terminal',outcome='completed' WHERE seq=5"
        )
        self.db.commit()
        job = self.tick()
        self.assertEqual(job["phase"], "blocked")
        self.assertIn("012345abcd", job["reason"])
        self.assertEqual(self.exchange.call_args.args[0]["notices"], ["012345abcd"])
        self.send.assert_not_called()

    def stopped_report(self):
        self.admit()
        self.complete()
        self.report()
        self.enable()
        self.live.side_effect = proof.Waiting("等待载入")
        self.assertEqual(self.tick()["phase"], "blocked")
        self.exchange.assert_called_once()
        self.exchange.reset_mock()
        self.live.side_effect = None

    def test_completed_recheck_keeps_historical_ticket_out_of_active_notes(self):
        self.stopped_report()
        self.assertEqual(self.recheck()["phase"], "queued")
        self.assertFalse(self.w.control(self.c)["enabled"])
        self.assertEqual(
            self.c.execute(
                "SELECT count(*) AS n FROM dispatch_events WHERE kind='issue'"
            ).fetchone()["n"],
            1,
        )
        self.exchange.assert_not_called()
        self.send.assert_not_called()

    def test_completed_recheck_checks_manual_activity_before_old_reports(self):
        self.stopped_report()
        self.db.execute(
            "INSERT INTO session_admissions VALUES (6,'started',NULL,'player','manual',3,'chat')"
        )
        self.db.commit()
        self.assertIn("仍在执行", self.recheck()["reason"])
        self.db.execute(
            "UPDATE session_admissions SET status='terminal',outcome='completed' WHERE seq=6"
        )
        self.db.execute(
            "INSERT INTO messages(role,platform_message_id) VALUES ('user','player')"
        )
        self.db.execute(
            "INSERT INTO messages(role,tool_calls) VALUES ('assistant',?)",
            (pair("load", "manage_save_game", {"operation": "load"})[0]["tool_calls"],),
        )
        self.db.commit()
        with patch.object(self.w.Dispatcher, "reconcile_issues") as sync:
            job = self.recheck()
            sync.assert_not_called()
        self.assertEqual(job["phase"], "blocked")
        self.assertIn("另有游戏操作", job["reason"])
        self.assertFalse(self.w.control(self.c)["enabled"])
        self.assertEqual(job["id"], self.job["id"])
        self.exchange.assert_not_called()
        self.send.assert_not_called()

    def test_closed_or_feature_ticket_does_not_pause_or_sync(self):
        self.admit()
        self.complete()
        self.enable()
        self.report("feature_request")
        self.report(active=False, call=35)
        self.assertEqual(self.tick()["phase"], "queued")
        self.exchange.assert_not_called()
        self.assertTrue(self.w.control(self.c)["enabled"])

    def test_save_scope_must_be_this_dispatch(self):
        self.admit()
        self.complete()
        fn = {
            "name": "mcp__fm27__manage_save_game",
            "arguments": {"operation": "save", "request_id": "save-a"},
        }
        self.db.execute(
            "UPDATE messages SET tool_calls=? WHERE role='assistant' AND tool_calls LIKE '%\"save\"%'",
            (json.dumps([{"function": fn, "id": 1}]),),
        )
        row = {"request_id": self.job["request_id"], "admission_id": "admit"}
        self.db.row_factory = sqlite3.Row
        for scope in ["d" * 32, row["request_id"][-32:]]:
            self.db.execute(
                "UPDATE messages SET content=? WHERE role='tool' AND tool_call_id=1",
                (
                    json.dumps(
                        {
                            "result": {
                                "requestId": scope + ".save-a",
                                "requestSaveBranchKey": START["branch"],
                            }
                        }
                    ),
                ),
            )
            if scope == "d" * 32:
                with self.assertRaises(proof.Blocked):
                    list(proof.receipts(self.db, row))
            else:
                self.assertIn("save", dict(proof.receipts(self.db, row)))

    def write_receipts(self, rows):
        self.db.executemany(
            "INSERT INTO messages(role,tool_calls,tool_name,tool_call_id,content) VALUES (?,?,?,?,?)",
            [
                tuple(
                    m.get(k)
                    for k in (
                        "role",
                        "tool_calls",
                        "tool_name",
                        "tool_call_id",
                        "content",
                    )
                )
                for m in rows
            ],
        )
        self.db.commit()

    def interrupt(
        self, outcome="failed", decision="continue", scenario=interrupted_match
    ):
        self.enable()
        self.admit()
        self.assertEqual(self.tick()["phase"], "running")
        before, after, end = scenario(self.job["request_id"])
        self.db.executescript("""
            ALTER TABLE session_admissions ADD COLUMN principal_id DEFAULT 'local';
            ALTER TABLE session_admissions ADD COLUMN intent DEFAULT 'queue';
            ALTER TABLE session_admissions ADD COLUMN payload_json;
            ALTER TABLE session_admissions ADD COLUMN transcript_mark;
            INSERT INTO messages(role,platform_message_id) VALUES ('user','admit');
        """)
        self.db.execute(
            "UPDATE session_admissions SET status='terminal',outcome=? WHERE seq=5",
            (outcome,),
        )
        self.write_receipts(before)
        self.live.return_value = (end, {"dispatch": decision})
        return after

    def follow(self, rows=(), text="继续", outcome="completed"):
        seq = self.db.execute("SELECT max(seq)+1 FROM session_admissions").fetchone()[0]
        aid = "follow" if seq == 6 else f"follow-{seq}"
        self.db.execute(
            """INSERT INTO session_admissions
            (seq,status,outcome,admission_id,request_id,generation,target_session_id,payload_json,transcript_mark)
            VALUES(?,?,?,?,?,?,'chat',?,(SELECT max(id) FROM messages))""",
            (
                seq,
                "terminal" if outcome else "started",
                outcome,
                aid,
                f"player-{seq}",
                seq - 3,
                json.dumps({"text": text}),
            ),
        )
        self.db.execute(
            "INSERT INTO messages(role,platform_message_id,content) VALUES ('user',?,?)",
            (aid, text),
        )
        self.write_receipts(rows)

    def failed_and_continued(self, decision="continue"):
        self.follow(self.interrupt(decision=decision))

    def recheck(self):
        self.w.event(self.c, self.job, "recheck", "test")
        self.enable()
        return self.tick()

    def test_player_completion_retains_the_failed_admission_and_advances_once(self):
        self.failed_and_continued()
        new = self.tick()
        self.assertEqual((new["phase"], new["source_seq"]), ("queued", 6))
        old = self.c.execute(
            "SELECT * FROM dispatch_jobs WHERE id=%s", (self.job["id"],)
        ).fetchone()
        self.assertEqual(
            (old["phase"], old["admission_id"], old["generation"]),
            ("finished", "admit", 2),
        )
        self.assertEqual(
            self.db.execute(
                "SELECT outcome FROM session_admissions WHERE seq=5"
            ).fetchone()[0],
            "failed",
        )
        self.assertIn("5", old["reason"])
        self.assertIn("6", old["reason"])
        # The reader still has the old save. The next turn must wait for depth.
        self.assertEqual(self.tick()["phase"], "waiting")
        self.assertEqual(self.tick()["id"], new["id"])
        self.send.assert_not_called()

    def test_transfer_locks_wait_for_the_player_then_queue_only_their_save(self):
        after = self.interrupt(scenario=interrupted_renewals)
        self.assertEqual(self.tick()["phase"], "waiting")
        self.assertTrue(self.w.control(self.c)["enabled"])
        self.follow(after)
        new = self.tick()
        self.assertEqual((new["phase"], new["source_seq"]), ("queued", 6))
        self.assertEqual(self.tick()["id"], new["id"])
        self.send.assert_not_called()

    def test_interruption_waits_for_player_and_automatic_completion_without_a_click(
        self,
    ):
        after = self.interrupt("interrupted")
        self.assertEqual(self.tick()["phase"], "waiting")
        self.assertTrue(self.w.control(self.c)["enabled"])
        self.assertIn("继续", self.tick()["reason"])
        self.follow(outcome=None)
        self.assertIn("正在继续", self.tick()["reason"])
        self.live.assert_not_called()
        self.send.assert_not_called()
        self.write_receipts(after)
        self.assertEqual(
            self.tick()["phase"], "waiting"
        )  # save exists, turn still running
        self.db.execute(
            "UPDATE session_admissions SET status='terminal',outcome='completed' WHERE seq=6"
        )
        self.db.commit()
        new = self.tick()
        self.assertEqual((new["phase"], new["source_seq"]), ("queued", 6))
        self.assertTrue(self.w.control(self.c)["enabled"])
        self.assertEqual(self.tick()["id"], new["id"])
        self.send.assert_not_called()

    def test_two_interruptions_and_a_failed_retry_then_continue_working(self):
        after = self.interrupt("failed")
        self.assertEqual(self.tick()["phase"], "waiting")
        self.follow(outcome="failed")
        self.assertEqual(self.tick()["phase"], "waiting")
        self.follow(after[:2], outcome="interrupted")
        self.assertEqual(self.tick()["phase"], "waiting")
        self.follow(after[2:], text="从刚才断的地方接着做")
        new = self.tick()
        self.assertEqual((new["phase"], new["source_seq"]), ("queued", 8))
        self.send.assert_not_called()

    def later_match(self, with_save=True):
        scope = self.job["request_id"][-32:]
        live, _ = self.live.return_value
        later = {**live, "day": date(2032, 7, 5), "save_stamp": "later/201"}
        self.live.return_value = (later, {"dispatch": "continue"})
        _, (_, save), (_, listing) = evidence(later)
        listing["data"]["saves"][0].update(lastModifiedUtc="later", sizeBytes=201)
        turns = []

        def pair(name, args, value):
            key = f"second{len(turns)}"
            fn = {"name": "mcp__fm27__" + name, "arguments": args}
            turns.extend(
                [
                    {
                        "role": "assistant",
                        "tool_calls": json.dumps([{"id": key, "function": fn}]),
                    },
                    {
                        "role": "tool",
                        "tool_call_id": key,
                        "tool_name": fn["name"],
                        "content": json.dumps({"result": {"ok": True, **value}}),
                    },
                ]
            )

        pair(
            "get_status",
            {},
            {**status(live), "policyRevision": 3, "requestScope": scope},
        )
        pair(
            "advance_game",
            {"request_id": "r3"},
            {
                "status": "Applied",
                "submitted": True,
                "requestId": scope + ".r3",
                "requestSaveBranchKey": later["branch"],
            },
        )
        if with_save:
            pair(
                "manage_save_game",
                {"operation": "save", "request_id": "r4"},
                {**save, "submitted": True, "requestId": scope + ".r4"},
            )
            pair("manage_save_game", {"operation": "list"}, listing)
            pair("story_moment", {"operation": "record"}, {"moment": {"title": "夺冠"}})
        return turns

    def test_two_player_turns_use_only_latest_verified_save(self):
        self.follow(self.interrupt("interrupted"))
        self.follow(text="接着来吧", outcome=None)
        self.assertEqual(self.tick()["phase"], "waiting")
        self.live.assert_not_called()
        self.write_receipts(self.later_match())
        self.db.execute(
            "UPDATE session_admissions SET status='terminal',outcome='completed' WHERE seq=7"
        )
        self.db.commit()
        new = self.tick()
        self.assertEqual(
            (new["source_seq"], new["day"], new["save_stamp"]),
            (7, date(2032, 7, 5), "later/201"),
        )
        self.assertEqual(
            self.tick()["phase"], "waiting"
        )  # depth still belongs to the old save
        self.assertEqual(
            self.c.execute("SELECT count(*) AS n FROM dispatch_jobs").fetchone()["n"], 2
        )
        self.send.assert_not_called()

    def test_older_save_never_covers_more_writes(self):
        self.failed_and_continued()
        old = self.live.return_value
        self.follow(self.later_match(with_save=False))
        self.live.return_value = old
        self.assertEqual(self.tick()["phase"], "blocked")
        self.assertFalse(self.w.control(self.c)["enabled"])
        self.send.assert_not_called()

    def test_interrupt_between_save_and_list_can_be_completed_without_resaving(self):
        after = self.interrupt()
        self.follow(after[:-2], outcome="interrupted")
        self.assertEqual(self.tick()["phase"], "waiting")
        self.follow(after[-2:])
        new = self.tick()
        self.assertEqual((new["phase"], new["source_seq"]), ("queued", 7))
        self.send.assert_not_called()

    def test_site_pause_remains_off_after_user_continue(self):
        after = self.interrupt("interrupted")
        self.assertEqual(self.tick()["phase"], "waiting")
        self.enable(False)
        self.follow(after)
        self.assertEqual(self.tick()["phase"], "waiting")
        self.assertFalse(self.w.control(self.c)["enabled"])
        self.live.assert_not_called()
        self.send.assert_not_called()
        self.enable()
        self.assertEqual(self.tick()["source_seq"], 6)

    def test_recheck_previously_blocked_interruption_while_player_is_still_running(
        self,
    ):
        after = self.interrupt("interrupted")
        self.w.stop(self.c, self.w.current(self.c), "blocked", "old version")
        self.follow(outcome=None)
        self.assertEqual(self.tick()["phase"], "blocked")
        self.assertEqual(self.recheck()["phase"], "waiting")
        self.write_receipts(after)
        self.db.execute(
            "UPDATE session_admissions SET status='terminal',outcome='completed' WHERE seq=6"
        )
        self.db.commit()
        self.assertEqual(self.tick()["source_seq"], 6)
        self.send.assert_not_called()

    def test_another_instruction_is_not_automatic_permission(self):
        after = self.interrupt()
        self.follow(after, text="继续之前先暂停")
        self.assertEqual(self.tick()["phase"], "blocked")
        self.assertFalse(self.w.control(self.c)["enabled"])
        self.send.assert_not_called()

    def test_recheck_observes_website_pause_or_new_chat_during_live_read(self):
        self.failed_and_continued()
        live = self.live.return_value

        def pause(*args):
            self.enable(False)
            return live

        def chat(*args):
            self.db.execute(
                """INSERT INTO session_admissions
                (seq,status,outcome,admission_id,request_id,generation,target_session_id)
                VALUES(7,'terminal','completed','new-chat','extra',4,'chat')"""
            )
            self.db.execute(
                "INSERT INTO messages(role,platform_message_id) VALUES ('user','new-chat')"
            )
            self.db.commit()
            return live

        self.live.side_effect = pause
        self.assertEqual(self.tick()["phase"], "waiting")
        self.assertFalse(self.w.control(self.c)["enabled"])
        self.assertEqual(self.tick()["id"], self.job["id"])
        self.enable()
        self.live.side_effect = chat
        self.assertEqual(self.tick()["phase"], "waiting")
        self.assertEqual(self.tick()["phase"], "blocked")
        self.assertFalse(self.w.control(self.c)["enabled"])
        self.assertEqual(self.w.current(self.c)["id"], self.job["id"])
        self.send.assert_not_called()

    def test_recheck_respects_completed_players_pause(self):
        self.failed_and_continued("pause")
        self.assertEqual(self.recheck()["phase"], "queued")
        self.assertFalse(self.w.control(self.c)["enabled"])
        self.assertEqual(self.tick()["phase"], "queued")
        self.send.assert_not_called()

    def test_recheck_rejects_unrelated_admissions_and_changed_save(self):
        self.failed_and_continued()
        original = sqlite3.connect(":memory:")
        self.addCleanup(original.close)
        self.db.backup(original)
        for sql in (
            "UPDATE session_admissions SET principal_id='other' WHERE seq=6",
            "UPDATE session_admissions SET generation=5 WHERE seq=6",
            "UPDATE session_admissions SET outcome='cancelled' WHERE seq=6",
            "UPDATE session_admissions SET status='unknown' WHERE seq=6",
            "UPDATE session_admissions SET request_id='fm27-site-other' WHERE seq=6",
            "UPDATE session_admissions SET payload_json='{}' WHERE seq=6",
            "UPDATE session_admissions SET transcript_mark=1 WHERE seq=6",
            "UPDATE messages SET session_id='other' WHERE platform_message_id='follow'",
            "UPDATE messages SET content='你好' WHERE platform_message_id='follow'",
            "INSERT INTO messages(role,platform_message_id) VALUES ('user','extra')",
            "INSERT INTO session_admissions(seq,target_session_id) VALUES(7,'chat')",
            "DELETE FROM messages WHERE role='tool' AND tool_name LIKE '%save_game'",
        ):
            with self.subTest(sql=sql):
                self.db.execute(sql)
                self.db.commit()
                self.assertEqual(self.recheck()["phase"], "blocked")
                self.assertFalse(self.w.control(self.c)["enabled"])
                self.assertEqual(self.w.current(self.c)["id"], self.job["id"])
                self.send.assert_not_called()
                # Restore the fixture for the next independent rejection.
                original.backup(self.db)
        live, snap = self.live.return_value
        for change in (
            {"save_stamp": "current/201"},
            {"blocking_issue": "ticket"},
            {"active_proposal": "pending"},
            {"gameplay_paused": True},
            {"branch": "another"},
            {"club": "other"},
        ):
            with self.subTest(change=change):
                self.live.return_value = ({**live, **change}, snap)
                self.assertEqual(self.recheck()["phase"], "blocked")
                self.send.assert_not_called()

    def test_recheck_direct_save_advances_once_without_resubmission(self):
        self.admit()
        self.complete()
        direct = {
            "ok": True,
            "status": "Applied",
            "submitted": True,
            "flowState": {**status(END), "isSaving": False},
        }
        self.db.execute(
            "UPDATE messages SET content=? WHERE role='tool' AND tool_call_id=1",
            (json.dumps({"result": json.dumps(direct)}),),
        )
        self.db.commit()
        self.enable()
        new = self.tick()
        self.assertEqual((new["phase"], new["source_seq"]), ("queued", 5))
        self.send.assert_not_called()

    def test_missing_journal_fields_cannot_downgrade_a_keyed_save(self):
        self.admit()
        self.complete()
        call = {
            "id": 1,
            "function": {
                "name": "mcp__fm27__manage_save_game",
                "arguments": json.dumps({"operation": "save", "request_id": "keyed"}),
            },
        }
        self.db.execute(
            "UPDATE messages SET tool_calls=? WHERE role='assistant' AND tool_calls LIKE '%\"save\"%'",
            (json.dumps([call]),),
        )
        self.db.commit()
        self.enable()
        self.assertEqual(self.tick()["phase"], "blocked")
        self.send.assert_not_called()

    def test_lost_receipt_restart_and_pause_during_run(self):
        self.assertEqual(self.tick()["phase"], "queued")
        self.send.assert_not_called()
        self.enable()
        self.send.side_effect = TimeoutError
        self.assertEqual(self.tick()["phase"], "waiting")
        self.admit()
        self.assertEqual(self.tick()["phase"], "running")
        self.enable(False)
        self.complete()
        new = self.tick()
        self.assertEqual(
            (new["phase"], new["source_seq"], new["branch"]),
            ("queued", 5, END["branch"]),
        )
        self.assertEqual(self.tick(), new)
        self.send.assert_called_once()
        self.enable()
        self.send.side_effect = None
        self.tick()
        self.assertEqual(self.send.call_args.args[0]["request_id"], new["request_id"])

    def test_idempotent_retry_before_admission(self):
        self.enable()
        self.send.side_effect = TimeoutError
        for _ in range(3):
            self.tick()
        self.assertEqual(
            [x.args[0]["request_id"] for x in self.send.call_args_list],
            [self.job["request_id"]] * 3,
        )

    def test_parked_tools_wait_and_respect_pause_without_duplicate_job(self):
        self.enable()
        self.send.side_effect = ["tools", "tools", "accepted"]
        waiting = self.tick()
        self.assertEqual(waiting["phase"], "waiting")
        self.assertIn("等待 Hermes", waiting["reason"])
        self.assertEqual(waiting, self.tick())
        self.enable(False)
        self.tick()
        self.assertEqual(self.send.call_count, 2)
        self.enable()
        self.tick()
        self.assertEqual(
            [c.args[0]["request_id"] for c in self.send.call_args_list],
            [self.job["request_id"]] * 3,
        )
        self.admit()
        self.assertEqual(self.tick()["phase"], "running")
        self.assertEqual(self.send.call_count, 3)

    def test_unknown_is_never_replayed(self):
        self.admit("unknown")
        for _ in range(2):
            self.enable()
            self.assertEqual(self.tick()["phase"], "blocked")
            self.assertFalse(self.w.control(self.c)["enabled"])
        self.send.assert_not_called()

    def test_new_player_turn_is_respected(self):
        self.enable()
        self.db.execute(
            "INSERT INTO session_admissions VALUES (6,'terminal','completed','player','message',3,'chat')"
        )
        self.db.commit()
        self.assertEqual(self.tick()["phase"], "blocked")
        self.send.assert_not_called()

    def test_load_rejected(self):
        self.admit()
        self.complete(op="load")
        self.assertEqual(self.tick()["phase"], "blocked")
        self.send.assert_not_called()

    def test_wait_for_goals_and_mcp(self):
        self.enable()
        self.c.execute("INSERT INTO goal_edits VALUES(1,'pending')")
        self.assertEqual(self.tick()["phase"], "waiting")
        self.c.execute("UPDATE goal_edits SET status='applied'")
        self.live.side_effect = ConnectionError
        self.assertEqual(self.tick()["phase"], "waiting")
        self.live.side_effect = None
        self.assertEqual(self.tick()["phase"], "sending")
        self.send.assert_called_once()

    def test_complete_intent(self):
        self.enable()
        self.admit()
        self.complete(decision="done")
        self.assertEqual(self.tick()["phase"], "done")
        self.assertFalse(self.w.control(self.c)["enabled"])
        self.send.assert_not_called()

    def test_inline_steering_never_pauses_or_replays_a_saved_turn(self):
        self.enable()
        self.admit()
        self.complete()
        self.db.execute(
            "INSERT INTO messages(role,display_kind) VALUES ('user','steer')"
        )
        self.db.commit()
        job = self.tick()
        self.assertEqual((job["phase"], job["source_seq"]), ("queued", 5))
        self.assertTrue(self.w.control(self.c)["enabled"])
        self.send.assert_not_called()

    def player_message(self, tool="get_status", status="terminal", seq=6):
        admit = f"player-{seq}"
        outcome = "completed" if status == "terminal" else None
        self.db.execute(
            "INSERT INTO session_admissions VALUES (?,?,?,?,?,3,'chat')",
            (seq, status, outcome, admit, f"msg-{seq}"),
        )
        self.db.execute(
            "INSERT INTO messages(role,platform_message_id) VALUES ('user',?)", (admit,)
        )
        if tool:
            calls = [{"function": {"name": "mcp__fm27__" + tool, "arguments": {}}}]
            self.db.execute(
                "INSERT INTO messages(role,tool_calls) VALUES ('assistant',?)",
                (json.dumps(calls),),
            )
        self.db.commit()

    def test_chat_between_turns_waits_then_reuses_request(self):
        self.enable()
        self.player_message(status="started")
        self.assertEqual(self.tick()["phase"], "waiting")
        self.send.assert_not_called()
        self.db.execute(
            "UPDATE session_admissions SET status='terminal',outcome='completed' WHERE seq=6"
        )
        self.db.commit()
        self.player_message(tool=None, seq=7)
        self.tick()
        self.send.assert_called_once()
        submitted = self.send.call_args.args[0]
        self.assertEqual(submitted["source_seq"], 7)
        self.assertEqual(submitted["request_id"], self.job["request_id"])

    def test_messages_after_save_are_not_part_of_the_game_turn(self):
        self.enable()
        self.admit()
        self.complete()
        self.player_message()
        self.db.execute(
            "INSERT INTO messages(role,tool_name,content) VALUES ('tool','mcp__fm27__get_status','outside original receipt')"
        )
        self.db.commit()
        new = self.tick()
        self.assertEqual((new["phase"], new["source_seq"]), ("queued", 6))
        self.assertTrue(self.w.control(self.c)["enabled"])
        self.send.assert_not_called()

    def test_message_during_submit_race_retains_request(self):
        self.enable()
        self.send.side_effect = ["changed", "accepted"]
        self.assertEqual(self.tick()["phase"], "waiting")
        self.player_message()
        self.tick()
        self.assertEqual(
            [x.args[0]["source_seq"] for x in self.send.call_args_list], [4, 6]
        )
        self.assertEqual(
            len({x.args[0]["request_id"] for x in self.send.call_args_list}), 1
        )

    def test_external_game_mutation_still_requires_evidence(self):
        self.enable()
        self.player_message(tool="advance_game")
        self.assertEqual(self.tick()["phase"], "blocked")
        self.send.assert_not_called()

    def test_passive_chat_cannot_resume_explicit_pause(self):
        self.enable()
        self.player_message()
        self.live.return_value = (START, {"dispatch": "pause"})
        self.assertEqual(self.tick()["phase"], "queued")
        self.assertFalse(self.w.control(self.c)["enabled"])
        self.send.assert_not_called()
        self.enable()
        self.tick()
        self.send.assert_called_once()

    def test_stop_when_confirmed_admission_changes(self):
        self.enable()
        self.admit()
        self.assertEqual(self.tick()["phase"], "running")
        self.complete()
        self.db.execute("UPDATE session_admissions SET generation=3 WHERE seq=5")
        self.db.commit()
        stopped = self.tick()
        self.assertEqual(stopped["phase"], "blocked")
        self.assertIn("代次", stopped["reason"])
        self.assertEqual(stopped["generation"], 2)
        self.send.assert_not_called()

    def test_saved_round_cannot_cover_a_later_unsettled_write(self):
        self.enable()
        self.admit()
        self.complete()
        self.write_receipts(
            pair(
                "later",
                "respond_dialog",
                {"action": "primary"},
                status="Applied",
                submitted=True,
            )
        )
        stopped = self.tick()
        self.assertEqual(stopped["phase"], "blocked")
        self.assertIn("保存后", stopped["reason"])
        self.send.assert_not_called()

    def test_terminal_write_with_no_reply_never_queues_a_successor(self):
        self.enable()
        self.admit()
        self.complete()
        self.write_receipts(pair("lost", "advance_game")[:1])
        stopped = self.tick()
        self.assertEqual(stopped["phase"], "blocked")
        self.assertFalse(self.w.control(self.c)["enabled"])
        self.send.assert_not_called()

    def test_wait_that_can_resume_the_match_is_not_passive_chat(self):
        self.enable()
        self.player_message(tool=None, seq=5)
        self.write_receipts(
            pair(
                "wait",
                "wait_for_match_event",
                {"resume_first": True, "timeout_seconds": 20},
            )
        )
        self.assertEqual(self.tick()["phase"], "blocked")
        self.send.assert_not_called()

    def test_steering_cannot_override_website_pause(self):
        self.enable(False)
        self.admit()
        self.complete()
        self.db.execute(
            "INSERT INTO messages(role,display_kind) VALUES ('user','steer')"
        )
        self.db.commit()
        self.assertEqual(self.tick()["phase"], "queued")
        self.assertFalse(self.w.control(self.c)["enabled"])
        self.send.assert_not_called()

    def test_recheck_cannot_consume_another_player_message(self):
        self.enable()
        self.admit()
        self.complete()
        self.db.execute(
            "INSERT INTO messages(role,platform_message_id) VALUES ('user','other')"
        )
        self.db.commit()
        for _ in range(2):
            self.enable()
            self.assertEqual(self.tick()["phase"], "blocked")
        self.send.assert_not_called()
