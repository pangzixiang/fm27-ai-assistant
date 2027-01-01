"""Replaying the manager's inbox must not import chat, reactions or other saves."""

import json
import sqlite3
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import manager_awards
from archive import connect, enroll, initialize
from import_hermes import save, scoped_mail, value

CURRENT = "career-aaaaaaaaaaaa"
EARLIER = "career-bbbbbbbbbbbb"
NAME = "李 星"
CLUB = "本队"
MONTH = "本队的李 星赢下月度最佳主教练"
YEAR = "李 星赢得年度最佳教练"
CARD = (
    "我的个人资料 李 星 36岁 (1999-2-5) 声望 全球范围 执教资格 洲际职业证书 "
    "执教数据 执教俱乐部数量 执教国家/地区队数量 执教一支球队最长时间 "
    "执教一支球队最短时间 8 0 1234天 78天 相关信息 待回应信息"
)


def message(mid, title, body=None):
    item = {"messageId": str(mid), "subject": title}
    if body is not None:
        item.update(body=title + " 现在 " + body, found=True)
    return item


class TestManagerAwards(unittest.TestCase):
    def setUp(self):
        path = Path(self.enterContext(tempfile.TemporaryDirectory())) / "test.db"
        initialize(path)
        self.db = self.enterContext(connect(path))
        for branch, club in [
            (CURRENT, CLUB),
            (EARLIER, "上一队"),
            ("test-aaaaaaaaaaaa", CLUB),
        ]:
            enroll(self.db, branch, club)
        self.snapshot = {
            "branch": CURRENT,
            "club": CLUB,
            "day": "2036-01-01",
            "manager": {"name": NAME},
        }
        save(self.db, "save_snapshot", self.snapshot)
        self.src = sqlite3.connect(":memory:")
        self.addCleanup(self.src.close)
        self.src.row_factory = sqlite3.Row
        self.src.execute(
            "CREATE TABLE messages(id INTEGER PRIMARY KEY,session_id,role,tool_name,timestamp,content)"
        )
        self.cursor = 0

    def add(self, tool, out, session="chat", role="tool", timestamp=1):
        self.cursor = self.src.execute(
            "INSERT INTO messages VALUES(NULL,?,?,?,?,?)",
            (session, role, "mcp__fm27__" + tool, timestamp, json.dumps(out)),
        ).lastrowid

    def status(self, branch=CURRENT, club=CLUB, day="2035-06-01", **kwargs):
        self.add(
            "get_status",
            {
                "isLoaded": True,
                "saveBranchKey": branch,
                "clubName": club,
                "currentDate": day,
            },
            **kwargs,
        )

    def inbox(self, *messages, tool="get_inbox", **kwargs):
        self.add(tool, {"ok": True, "data": {"messages": list(messages)}}, **kwargs)

    def sync(self):
        return manager_awards.sync(self.db, self.src, 0, self.cursor, scoped_mail)

    def test_enrollment_identity_and_first_date(self):
        self.inbox(message(1, YEAR))
        self.status(EARLIER, "上一队", "2031-01-01")
        self.inbox(
            message(21, "上一队的李 星荣获12月西甲联赛月度最佳教练"),
            tool="list_inbox_messages",
        )
        self.status("test-aaaaaaaaaaaa")
        self.inbox(message(2, MONTH))
        self.status("career-cccccccccccc")
        self.inbox(message(3, MONTH))
        self.status(CURRENT, "他队")
        self.inbox(message(4, YEAR))
        self.status()
        self.inbox(message(5, YEAR), session="other")
        self.inbox(message(6, YEAR), role="assistant")
        self.inbox(
            message(7, "他队的李 星赢下月度最佳主教练"),
            message(8, "本队的李辰赢下月度最佳主教练"),
            message(9, "董事对于李 星赢下月度最佳主教练深感欣慰"),
            message(10, "李 星入围年度最佳教练"),
            message("Portal.NewsItem", YEAR),
            dict(message(11, MONTH), clubName="他队"),
            message(31, MONTH),
        )
        self.status(day="2035-06-04")
        self.inbox(message(31, MONTH))
        self.add(
            "get_inbox", {"result": json.dumps({"ok": True, "data": message(32, YEAR)})}
        )
        self.add("get_inbox", {"data": dict(message(33, MONTH), clubName="他队")})
        self.add("get_inbox", {"error": "not loaded"})
        self.add(
            "get_inbox", {"ok": True, "data": dict(message(34, MONTH), found=False)}
        )
        self.add("get_status", {"isLoaded": False})
        self.inbox(message(35, YEAR))
        with patch.object(manager_awards, "BATCH", 3):
            result = self.sync()
            self.assertFalse(result["complete"])
            while not result["complete"]:
                result = self.sync()
        self.assertEqual(
            [(x["mid"], x["club"], x["day"]) for x in result["awards"]],
            [
                ("32", CLUB, "2035-06-04"),
                ("31", CLUB, "2035-06-01"),
                ("21", "上一队", "2031-01-01"),
            ],
        )
        self.assertEqual(self.sync(), result)
        self.assertEqual(value(self.db, "manager_awards"), result)
        self.assertIsNone(value(self.db, "hermes_cursor"))

    def test_legacy_rows_are_opt_in(self):
        self.status()
        self.inbox(message(1, YEAR), tool="list_inbox_messages")
        self.add("get_inbox_message", {"data": message(2, "提问", CARD)})
        self.inbox(message(3, MONTH))
        rows = list(scoped_mail(self.db, self.src, 0, 0, self.cursor, {}))
        self.assertEqual([row[0]["id"] for row in rows], [4])
        self.assertEqual(len(self.sync()["awards"]), 2)

    def test_profile_fields_and_short_excerpts_only(self):
        self.status()
        self.add("get_inbox_message", {"data": message(13, "提问", "不可复制 " + CARD)})
        self.add(
            "get_inbox",
            {
                "data": message(
                    15,
                    "联赛前瞻",
                    "谈笑风生的主帅李 星在2032年8月入主本队，至今已执教2 年。",
                )
            },
        )
        self.add(
            "get_inbox",
            {
                "data": message(
                    16,
                    "专访",
                    "本队的新任谈笑风生的主帅李 星上任后就把工作重心放在稳固球队后防上。",
                )
            },
        )
        self.inbox(
            message(17, "李 星在中国籍名帅排行榜中登顶"),
            message(18, "李 星接手本队"),
            message(19, "李 星决定在会谈后接手他队"),
        )
        self.add("get_inbox", {"data": message(20, "提问", CARD.replace(NAME, "王甲"))})
        self.add(
            "get_inbox",
            {
                "data": message(
                    22,
                    "回顾",
                    "受人欢迎的主帅李 星在2032年8月入主本队，至今已执教3 年。",
                )
            },
        )
        self.add(
            "get_inbox",
            {"data": dict(message(21, "问题", CARD), body="其他标题 " + CARD)},
        )
        result = self.sync()
        self.assertEqual(
            result["profile"],
            {
                "mid": "13",
                "club": CLUB,
                "day": "2035-06-01",
                "reputation": "全球范围",
                "licence": "洲际职业证书",
                "clubs": 8,
                "nations": 0,
                "longest": 1234,
                "shortest": 78,
            },
        )
        self.assertEqual(
            {x["mid"] for x in result["highlights"]}, {"16", "17", "18", "22"}
        )
        for secret in ("不可复制", "1999-2-5", "已执教", "待回应信息", "王甲", "他队"):
            self.assertNotIn(secret, str(value(self.db, "manager_awards_scan")))

    def test_honours_distinguish_achievements_from_coverage(self):
        self.status()
        self.inbox(
            message(60, "本队主教练以意大利杯优胜征服董事会"),
            message(61, "本队举起意大利杯奖杯"),
            message(62, "本队蝉联意甲联赛冠军"),
            message(63, "本队登顶意甲联赛"),
            message(64, "本队18岁以下青年队举起青年杯奖杯"),
            message(65, "本队的夺冠次数排名提升"),
        )
        self.add(
            "get_inbox",
            {
                "data": message(
                    66,
                    "回顾",
                    "让人想起李 星曾率领本队于2032赢得超级杯的冠军，在任期间。",
                )
            },
        )
        self.add(
            "get_inbox",
            {"data": message(67, "回顾", "李 星曾率领本队于12月赢得超级杯的冠军。")},
        )
        self.add(
            "get_inbox",
            {"data": message(69, "回顾", "王李 星曾率领本队于2034赢得超级杯的冠军。")},
        )
        self.add(
            "get_inbox",
            {"data": message(70, "回顾", "李 星曾率领本队于2037赢得超级杯的冠军。")},
        )
        self.status(day="2035-12-18")
        self.inbox(message(68, "本队举起超级杯奖杯"))
        result = self.sync()
        self.assertEqual(
            {x["mid"] for x in result["honours"]}, {"60", "62", "66", "68"}
        )
        self.assertFalse(result["awards"])

    def test_rewind_omits_abandoned_events_and_reprojects_after_next_save(self):
        self.status()
        self.inbox(message(71, MONTH))
        self.status(day="2035-07-01")
        self.inbox(message(72, MONTH))
        self.status(day="2036-01-03")
        self.inbox(message(73, MONTH))
        self.assertEqual([r["mid"] for r in self.sync()["awards"]], ["72", "71"])
        self.db.execute(
            "INSERT INTO packets VALUES(?,?,?,?,?,?,?,?)",
            (
                "rew",
                "1970-01-01T00:00:02+00:00",
                "2035-07-01",
                CURRENT,
                CLUB,
                "",
                "rewind",
                "{}",
            ),
        )
        self.status(day="2036-01-07", timestamp=3)
        self.inbox(message(74, YEAR), timestamp=3)
        self.assertEqual([r["mid"] for r in self.sync()["awards"]], ["71"])
        save(self.db, "save_snapshot", dict(self.snapshot, day="2036-01-08"))
        self.assertEqual([r["mid"] for r in self.sync()["awards"]], ["74", "71"])
        save(self.db, "save_snapshot", dict(self.snapshot, manager={"name": "张三"}))
        self.assertEqual(self.sync()["awards"], [])
        save(self.db, "save_snapshot", dict(self.snapshot, manager=None))
        self.assertIsNone(self.sync())
        self.assertIsNone(value(self.db, "manager_awards"))
