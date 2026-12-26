"""Dispatch notifications do not depend on a live phone or database."""

import contextlib
import io
import sqlite3
import unittest
from datetime import UTC, datetime, timedelta
from unittest.mock import patch

import dispatch_alerts as alerts


class AlertTests(unittest.TestCase):
    def setUp(self):
        self.db = sqlite3.connect(":memory:")
        self.addCleanup(self.db.close)
        self.events = []
        self.sent = []
        now = datetime(2026, 12, 26, tzinfo=UTC)
        self.head = {
            "job": 1,
            "club": "罗马",
            "day": "2035-01-14",
            "enabled": True,
            "phase": "running",
            "reason": "正在执行",
            "heartbeat": now,
            "clock": now,
            "updated_at": now,
            "last_id": 0,
        }
        self.event("issue", "旧工单 0000000000")
        self.event("resume")
        self.poll()
        self.assertFalse(self.sent)

    def event(self, kind, reason=""):
        self.head["last_id"] += 1
        self.events.append(
            dict(self.head, id=self.head["last_id"], kind=kind, reason=reason)
        )

    def read(self, after):
        return self.head, [
            e for e in self.events if after is not None and e["id"] > after
        ]

    def poll(self, read=None, deliver=None):
        with self.db, contextlib.redirect_stdout(io.StringIO()):
            alerts.watch(
                self.db,
                read or self.read,
                deliver or (lambda *args: self.sent.append(args)),
            )

    def test_auto_report_followed_by_next_job(self):
        detail = "已补报 propose_batch · PartialStopped，工单 123456789a"
        self.event("issue", detail)
        self.event("running", "已暂停执教。" + detail)
        self.head.update(enabled=False)
        self.poll()
        self.event("finished")
        self.head.update(job=2, phase="queued")
        self.event("queued", detail)
        self.poll()
        self.assertEqual(len(self.sent), 1)
        key, title, body = self.sent[0]
        self.assertTrue(key.endswith("issue:123456789a"))
        self.assertIn("暂停", title)
        for text in (detail, "第 1 轮", "罗马", "2035-01-14", alerts.PAGE):
            self.assertIn(text, body)

    def test_multiple_tickets_one_block_and_no_resend(self):
        for ticket in ("1111111111", "2222222222", "1111111111"):
            self.event("issue", "Hermes 已上报 test，工单 " + ticket)
        self.event("blocked")
        self.head.update(enabled=False, phase="blocked")
        self.poll()
        self.poll()
        self.assertEqual(len(self.sent), 2)

    def test_pending_receipt_and_later_ticket(self):
        for _ in range(2):
            self.event("issue_pending", "无法核对工单回执")
        self.head.update(enabled=False)
        self.poll()
        self.event("issue", "已补报 test，工单 abcde12345")
        self.poll()
        self.assertEqual(len(self.sent), 2)
        self.assertIn("待核实", self.sent[0][1])

    def test_manual_pause_normal_completion_and_maintenance(self):
        for action in ("pause", "maintenance", "done"):
            self.event("resume")
            self.event(action)
            self.event("finished")
            self.event("queued", "已按玩家要求暂停。")
            self.head.update(enabled=False, phase="queued")
            self.poll()
        self.assertFalse(self.sent)
        self.event("issue", "已补报 test，工单 0123456789")
        self.poll()
        self.assertEqual(len(self.sent), 1)

    def test_pause_has_no_blocked_event(self):
        self.event("finished")
        self.event("queued")
        self.head.update(enabled=False, phase="queued", reason="需要确认合同")
        self.poll()
        self.poll()
        self.assertEqual(len(self.sent), 1)
        self.assertIn("需要确认合同", self.sent[0][2])

    def test_block_then_same_block_with_no_new_status_row(self):
        self.event("blocked", "请核对存档")
        self.head.update(phase="blocked", enabled=False, reason="请核对存档")
        self.poll()
        self.event("recheck")
        self.poll()
        self.poll()
        self.assertEqual(len(self.sent), 2)
        self.assertNotEqual(self.sent[0][0], self.sent[1][0])

    def test_block_preserved_across_quick_recovery(self):
        self.event("blocked", "请核对存档")
        self.event("recheck")
        self.event("running")
        self.poll()
        self.assertEqual(len(self.sent), 1)

    def test_wait_and_interrupt(self):
        self.head.update(phase="waiting", reason="等待同步")
        self.poll()
        self.head["clock"] += timedelta(seconds=299)
        self.head.update(phase="sending", heartbeat=self.head["clock"])
        self.event("sending")
        self.poll()
        self.assertFalse(self.sent)
        self.head["clock"] += timedelta(seconds=1)
        self.head.update(phase="waiting", updated_at=self.head["clock"])
        self.event("waiting")
        self.poll()
        self.poll()
        self.assertEqual(len(self.sent), 1)
        self.event("waiting")
        self.head.update(
            reason="本轮中断，请在原会话让助教继续工作。", updated_at=self.head["clock"]
        )
        self.poll()
        self.poll()
        self.assertEqual(len(self.sent), 2)
        self.assertIn("中断", self.sent[1][1])

    def test_heartbeat_once_per_outage(self):
        self.head["heartbeat"] -= timedelta(seconds=89)
        self.poll()
        self.assertFalse(self.sent)
        self.head["clock"] += timedelta(seconds=2)
        self.poll()
        self.poll()
        self.head.update(heartbeat=self.head["clock"])
        self.poll()
        self.head["clock"] += timedelta(seconds=90)
        self.poll()
        self.assertEqual(len(self.sent), 2)
        self.event("pause")
        self.head.update(enabled=False, heartbeat=None)
        self.poll()
        self.assertEqual(len(self.sent), 2)

    def test_database_outage_does_not_advance_cursor(self):
        def offline(_):
            raise ConnectionError

        self.event("issue", "已补报 test，工单 a123456789")
        with patch("dispatch_alerts.time.time", side_effect=[10, 99, 100, 120]):
            self.poll(read=offline)
            self.poll(read=offline)
            self.assertFalse(self.sent)
            self.poll(read=offline)
            self.poll(read=offline)
        self.poll()
        self.assertEqual(len(self.sent), 2)
        self.assertIn("a123456789", self.sent[1][1])

    def test_failed_spool_rolls_back_and_uses_same_key(self):
        def fail(*args):
            self.sent.append(args)
            raise OSError

        self.event("issue", "已补报 test，工单 c123456789")
        with self.assertRaises(OSError):
            self.poll(deliver=fail)
        self.poll()
        self.poll()
        self.assertEqual(len(self.sent), 2)
        self.assertEqual(self.sent[0], self.sent[1])

    def test_suppress_private_text(self):
        for text in (
            "C:\\Users\\private",
            "https://example.org",
            "token=secret",
            "me@example.org",
        ):
            self.assertNotIn(text, alerts.clean(text))
        self.assertEqual(alerts.clean("待核实\n\n操作"), "待核实 操作")
