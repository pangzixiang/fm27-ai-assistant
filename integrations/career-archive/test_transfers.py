"""Transfer evidence must be replayable without copying mail or chat text."""

import json
import sqlite3
import tempfile
import unittest
from pathlib import Path

from archive import connect, enroll, initialize
from import_hermes import transfer_receipts
from transfers import mail

FLOW = {
    "isLoaded": True,
    "saveBranchKey": "one",
    "clubName": "本队",
    "currentDate": "2031-06-18",
}
SUBJECT = "甲乙与本队签约"
TEXT = (
    "史某 甲乙与本队签约 08:10 李·甲乙已经同意加入俱乐部。"
    " 根据合同中的附加条款，转会费最终可能达到€1.5亿。"
    " 转会将在2031年7月1日星期二进行。 将从€2亿的转会预算中扣除€8200万。"
    " 李·甲乙 23岁的中锋 东城 联赛 转会价值 €6000万 确认 开出报价 总费用 €1.5亿 已提供合同 €50万/周"
)
REPLY = {
    "status": "Applied",
    "submitted": True,
    "message": "Submitted '同意' on '甲乙与本队签约': mustRespond 1->0.",
    "flowState": FLOW,
}


def extract(subject, body):
    return mail(
        {"messageId": "11", "subject": subject, "body": subject + " 10:00 " + body},
        "本队",
    )


class EvidenceTest(unittest.TestCase):
    def test_purchase_uses_effective_date_not_budget_salary_or_value(self):
        data = {"subject": SUBJECT, "body": TEXT, "messageId": "11"}
        detail = mail(data, "本队")
        self.assertEqual(
            detail,
            {
                "type": "detail",
                "direction": "buy",
                "mid": "11",
                "short": "甲乙",
                "name": "李·甲乙",
                "other": "东城",
                "effective": "2031-07-01",
                "ceiling": "€1.5亿",
            },
        )
        self.assertIsNone(mail(dict(data, body="另一封邮件"), "本队"))
        self.assertIsNone(mail(dict(data, found=False), "本队"))
        self.assertIsNone(
            mail(dict(data, body=TEXT.replace("7月1日", "2月31日")), "本队")
        )
        self.assertIsNone(mail(data, "别队"))
        bid = extract(
            "给甲乙的报价已被接受",
            "东城接受了对李·甲乙提出的报价，这笔交易价值€8000万。",
        )
        self.assertEqual(
            bid, {"type": "bid", "other": "东城", "name": "李·甲乙", "fee": "€8000万"}
        )

    def test_sales_loans_and_staff(self):
        out = "李·甲乙已经同意离开球队加盟西城。"
        sale = extract(
            "甲乙与西城签约",
            out
            + " 转会费最终可能达到€500万。 确认 开出报价 总费用 €500万 报价细节 初步费用 €350万 ",
        )
        self.assertEqual(
            (sale["direction"], sale["other"], sale["initial"], sale["ceiling"]),
            ("sell", "西城", "€350万", "€500万"),
        )
        self.assertNotIn("total", sale)
        self.assertIsNone(extract("甲乙与南城签约", out))
        borrow = extract("甲乙以租借的方式加盟本队", "李·甲乙已经同意加入俱乐部。")
        self.assertEqual(borrow["direction"], "loanIn")
        loan = extract(
            "甲乙以租借的方式加盟西城",
            out + " 确认 开出报价 总费用 €100万 报价细节 初步买断条款 €500万",
        )
        self.assertEqual(loan["direction"], "loanOut")
        self.assertNotIn("total", loan)
        self.assertEqual(
            extract(SUBJECT, "李·甲乙已经同意了出任助理教练的协议。")["type"],
            "excluded",
        )
        self.assertEqual(
            extract(SUBJECT, "李·甲乙已经同意加入俱乐部。 上场每月租借费用 €5000")[
                "type"
            ],
            "excluded",
        )

    def test_incremental_session_scope_and_old_reply_identity(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        path = Path(tmp.name) / "test.sqlite"
        initialize(path)
        db = self.enterContext(connect(path))
        enroll(db, "one", "本队")
        src = sqlite3.connect(":memory:")
        self.addCleanup(src.close)
        src.row_factory = sqlite3.Row
        src.execute(
            "CREATE TABLE messages(id INTEGER PRIMARY KEY,session_id,role,tool_name,timestamp,content,tool_call_id,tool_calls)"
        )

        def add(name, payload, sid="s", ref=None):
            return src.execute(
                "INSERT INTO messages VALUES(NULL,?,'tool',?,1,?,?,NULL)",
                (sid, "mcp__fm27__" + name, json.dumps(payload), ref),
            ).lastrowid

        detail = {"data": {"subject": SUBJECT, "body": TEXT, "messageId": "11"}}
        add("get_status", FLOW)
        add("get_inbox", detail, "another-session")
        last = add("get_inbox", detail)
        transfer_receipts(db, src, 0, last)
        add("respond_inbox_message", dict(REPLY, status="Rejected", messageId="91"))
        add("respond_inbox_message", dict(REPLY, submitted=False, messageId="92"))
        add(
            "respond_inbox_message",
            dict(
                REPLY,
                message="Submitted '取消' on '甲乙与本队签约': changed",
                messageId="93",
            ),
        )
        add(
            "respond_inbox_message",
            dict(REPLY, flowState=dict(FLOW, saveBranchKey="test"), messageId="94"),
        )
        add("get_inbox", detail)
        calls = [
            {
                "id": key,
                "function": {
                    "name": "mcp__fm27__respond_inbox_message",
                    "arguments": json.dumps({"message_id": mid, "action_id": "同意"}),
                },
            }
            for key, mid in [("wrong", "95"), ("right", "11")]
        ]
        src.execute(
            "INSERT INTO messages VALUES(NULL,'s','assistant',NULL,1,'private',NULL,?)",
            (json.dumps(calls),),
        )
        add("respond_inbox_message", REPLY, ref="right")
        last = add("respond_inbox_message", dict(REPLY, messageId="12"))
        for _ in range(2):
            transfer_receipts(db, src, 0, last)
        records = [
            json.loads(r[0])
            for r in db.execute(
                "SELECT body FROM packets WHERE kind='transfer' ORDER BY rowid"
            )
        ]
        self.assertEqual(
            [(r["type"], r["mid"]) for r in records],
            [("detail", "11"), ("confirmed", "11"), ("confirmed", "12")],
        )
        for text in ("private", "史某", "工资", "预算", "mustRespond"):
            self.assertNotIn(text, json.dumps(records, ensure_ascii=False))
