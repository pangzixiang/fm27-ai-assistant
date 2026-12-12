import copy
import json
import runpy
import tempfile
import unittest
from collections import defaultdict
from pathlib import Path
from unittest.mock import Mock

import coaching
import collector
import evidence
import insights
import touchline
from archive import connect, encode, enroll, ingest, initialize, key
from test_coaching import DAY, FLOW, MATCH, PREP, STATE

script = runpy.run_path(
    str(
        Path(__file__).resolve().parents[2]
        / "skills/fm27-career-project/scripts/review.py"
    )
)


def frame(minute, xg, change=False, red=False):
    lineup = [
        [i + 1, str(i + 1), p]
        for i, p in enumerate(
            ["GK", "DR", "DC", "DC", "DL", "DM", "DM", "AMR", "AMC", "AML", "ST"]
        )
    ]
    if change:
        lineup[-1] = [30, "新前锋", "ST"]
    return {
        "matchId": "m",
        "homeTeam": "对手",
        "awayTeam": "测试队",
        "minute": minute,
        "homeScore": 0,
        "awayScore": 0,
        "lineup": lineup,
        "activeTacticSlot": 1,
        "mentality": "均衡",
        "stats": {
            "xG": f"0 - {xg}",
            "Shots": f"0 - {minute}",
            "RedCards": "1 - 0" if red else "0 - 0",
        },
    }


class ReviewTest(unittest.TestCase):
    def setUp(self):
        root = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.root = root
        self.path = root / "db"
        initialize(self.path)
        self.db = self.enterContext(connect(self.path))
        enroll(self.db, "a", "测试队")
        (root / "STATE.json").write_text(encode(STATE))
        self.game = dict(coaching.fixture(MATCH, "测试队"), attempt="x")
        self.data = {
            "day": DAY,
            "club": "测试队",
            "season": "2030/31",
            "branch": "a",
            "games": [self.game],
            "roster": [],
            "league": "联赛",
        }

    def test_observation_is_not_an_order_and_does_not_interpolate(self):
        series = [
            frame(0, 0),
            frame(10, 0.1),
            frame(11, 0.2, True),
            frame(21, 0.6, True),
            frame(90, 0.6, True),
        ]
        people, events, spells = touchline.analyse([self.game], {"x": series}, "测试队")
        self.assertEqual(self.game["shape"], "4-2-3-1")
        self.assertEqual(events[0]["change"], 0.3)
        self.assertEqual(events[0]["flags"], [])
        self.assertEqual(events[0]["before"]["xg"], [0.1, 0])
        self.assertEqual(people[30][0]["minutes"], 10)
        self.assertTrue(people[30][0]["sub"])
        self.assertTrue(people[11][0]["start"])
        self.assertEqual(len(spells), 3)
        self.assertEqual(
            touchline.analyse([self.game], {"x": series[:2]}, "测试队")[1], []
        )
        series[-1] = frame(90, 0.6, True, red=True)
        _, events, _ = touchline.analyse([self.game], {"x": series}, "测试队")
        self.assertTrue(events[0]["flags"])
        self.assertEqual(insights.ranking([self.game]), [])

    def test_reversed_clock_and_rescinded_goal(self):
        frames = [frame(i, i / 100) for i in [0, 10, 20, 30, 47, 45, 56, 70, 90]]
        frames[1]["homeScore"] = 1
        people, _, spells = touchline.analyse([self.game], {"x": frames}, "测试队")
        self.assertTrue(people[1][0]["start"])
        self.assertTrue(all(x["start"] >= 30 and x["end"] > x["start"] for x in spells))
        self.assertFalse(
            touchline.reading(dict(frames[0], awayTeam="别队"), self.game, "测试队")
        )

    def test_minimal_reports_reject_mixed_bodies(self):
        mail = {
            "subject": "球员目标与承诺更新",
            "body": "球员目标与承诺更新 承诺 目标俱乐部 进程 球员 甲乙 23岁的边锋 给予甲乙和他在队内重要性相符的上场时间 7天 差",
            "messageId": 23,
        }
        out = evidence.report(mail, "测试队")
        self.assertEqual(out["promises"][0]["status"], "差")
        self.assertNotIn("body", out)
        self.assertIsNone(evidence.report(dict(mail, subject="别的报告"), "测试队"))
        self.assertIsNone(
            evidence.report(
                dict(mail, body=mail["body"].replace("给予甲乙", "给予乙丙")), "测试队"
            )
        )
        rating = {
            "subject": "测试队训练报告",
            "body": "测试队训练报告 平均训练评分 7.10 表现最佳 球员 甲乙 24岁的前锋",
            "messageId": 24,
        }
        self.assertEqual(evidence.report(rating, "测试队")["best"], ["甲乙"])
        self.assertIsNone(evidence.report(rating, "对手"))
        self.assertEqual(
            evidence.edit_args(
                {
                    "operation": "individual_clear",
                    "target_player_id": 77,
                    "part": "focus",
                }
            )["parts"],
            ["focus"],
        )

    def test_relation_sections_and_multi_position_depth(self):
        mail = {
            "body": "存在分歧的球员（1） 认为甲·乙处理不当 姓名 小·王 跳转到顶部 已达成一致的球员（1） 认为甲·乙受到了不公正待遇 大·刘 相关信息 个人情绪 2位不满的球员 25名阵容中球员"
        }
        group = evidence.groups(mail, {"id": "2", "issue": {"name": "甲·乙"}})["groups"]
        self.assertEqual(group["split"], ["小·王"])
        self.assertEqual(group["agreed"], ["大·刘"])
        self.assertEqual(group["unhappy"], 2)
        self.assertEqual(
            insights.position_tags("后卫/翼卫 (右), 后腰"),
            ["后卫（右）", "翼卫（右）", "后腰"],
        )
        p = [1, "甲", 19, "门将"] + [0] * 10 + ["first_team"]
        v = insights.depth(
            "2031-01-05", [(DAY, p)], {"2031-01-01": [p], DAY: [p, [2, *p[1:]]]}
        )
        self.assertEqual((v[0]["before"], v[0]["after"]), (1, 2))

    def test_distinct_recurrence_and_unconfirmed(self):
        h = defaultdict(list)
        h["training_edit"] = [
            (
                DAY,
                "01",
                {
                    "players": [77],
                    "receipt": "x",
                    "parts": ["oop"],
                    "clear": True,
                    "status": "PendingInGame",
                },
            )
        ]
        h["training_feedback"] = [
            (DAY, "03", {"reason": "focus", "names": ["甲乙"]}),
            (DAY, "04", {"reason": "oop", "names": ["甲乙"]}),
        ]
        a = dict(self.data, roster=[{"id": 77, "name": "甲乙"}])
        self.assertEqual(insights.training(a, h)["edits"], [])
        h["operation"] = [
            (
                DAY,
                "02",
                {"tool": "check_proposal", "operationId": "x", "status": "Applied"},
            )
        ]
        train = insights.training(a, h)
        self.assertEqual(train["edits"][0]["after"], [DAY])
        self.assertEqual(train["edits"][0]["other"], ["focus"])
        self.assertEqual(train["weeks"][-1]["count"], 2)

    def test_opponent_guard_and_collector(self):
        ob = {
            "tool": "get_opponent_intel",
            "token": "abc",
            "opponentName": "球队甲",
            "matchDate": "2031-01-15",
            "inPossessionFormation": "4-3-3",
        }
        h = defaultdict(list, preparation=[(DAY, "", ob)])
        state = {"next_match": {"date": "2031-01-15", "opponent": "球队乙"}}
        self.assertNotIn(
            "inPossessionFormation", insights.opposition(self.data, h, state)
        )
        state["next_match"]["opponent"] = "球队甲"
        self.assertIn("inPossessionFormation", insights.opposition(self.data, h, state))
        read = Mock(return_value={"data": dict(ob, inboxReports=["private"])})
        record = Mock()
        s = {
            "prepDone": list(collector.PREPARATION)[:-1],
            "prepToken": key(DAY, "测试队", None, None),
        }
        self.assertTrue(collector.prepare(read, s, FLOW, record, 1))
        self.assertEqual(read.call_args.args[0], "get_opponent_intel")
        self.assertFalse(read.call_args.args[1]["include_report_page"])
        self.assertFalse(read.call_args.args[1]["include_inbox_reports"])
        self.assertNotIn("inboxReports", record.call_args.args[1])

    def test_agent_plan_filters_use_duration_and_keep_overall_reference(self):
        span = {
            "attempt": "x",
            "shape": "4-4-2",
            "defence": "4-4-2",
            "mentality": "均衡",
            "state": "落后",
            "start": 0,
            "end": 10,
            "xg": [0.3, 0.1],
        }
        data = dict(
            self.data,
            review={
                "plans": [{"n": 3}],
                "spells": [span, dict(span, start=10, end=30, xg=[0.2, 0.4])],
            },
        )
        data["games"][0]["band"] = "中游"
        select = script["select"]
        self.assertFalse(select(data, "plans", None, venue="home")["filteredSpells"])
        result = select(data, "plans", None, venue="away", band="中游", score="落后")
        self.assertEqual(result["filteredSpells"][0]["minutes"], 30)
        self.assertEqual(result["filteredSpells"][0]["netXgPer90"], 0)
        self.assertEqual(result["allOpeningGroups"], [{"n": 3}])

    def test_history_and_profile_scope(self):
        for n, (tool, body) in enumerate(PREP.items()):
            ingest(
                self.db,
                {
                    "id": str(n),
                    "at": "2026-12-11T00:00:00+00:00",
                    "day": DAY,
                    "branch": "a",
                    "club": "测试队",
                    "kind": "preparation",
                    "body": dict(body, tool=tool, token="one"),
                },
            )
        for i, (k, v) in enumerate((("a", "9"), ("b", "17"), ("a", "12"))):
            ingest(
                self.db,
                {
                    "id": "p" + str(i),
                    "at": f"2026-12-11T00:0{i}:00+00:00",
                    "day": f"2031-01-0{i + 1}",
                    "branch": k,
                    "club": "测试队",
                    "kind": "player",
                    "body": {
                        "id": 77,
                        "name": "球员甲",
                        "attributes": {"Pace": v, "Flair": "1-10"},
                    },
                },
            )
        data = {}
        coaching.build(self.db, STATE, data)
        r = insights.review(self.db, data, STATE, self.root)
        self.assertEqual(r["people"][0]["changes"], {"Pace": 3})
        self.assertEqual(len(r["people"][0]["samples"]), 2)
        self.assertIn("复核", insights.brief(r))
        self.assertEqual(json.loads(encode(r)), r)

    def test_agent_read_repeat_scope_and_automatic_review(self):
        snapshot = dict(self.data, review={"guidance": {}, "trials": []})
        coaching.publish(self.root, STATE, coaching.HEADER, snapshot=snapshot)
        data = script["read"](self.root, "a", "测试队", DAY)
        self.assertEqual(data, snapshot)
        with self.assertRaises(ValueError):
            script["read"](self.root, "b", "测试队", DAY)
        for _ in range(2):
            script["record"](self.root, data, "plans", "net", None, "调整防线")
        later = copy.deepcopy(data)
        later["day"] = "2031-01-21"
        later["games"].append(
            dict(self.game, attempt="y", date="2031-01-20", xg=[2, 1])
        )
        trials = insights.trials(self.root, later, {}, [])
        self.assertEqual(len(trials), 1)
        self.assertEqual(
            (trials[0]["before"], trials[0]["after"], trials[0]["progress"]),
            (-0.91, 1, 1),
        )
        self.assertFalse(
            insights.trials(self.root, dict(later, branch="other"), {}, [])
        )
        self.assertFalse(insights.trials(self.root, dict(later, games=[]), {}, []))
        (self.root / "COACHING.json").write_text("{}")
        coaching.publish(self.root, STATE, coaching.HEADER, snapshot=data)
        self.assertEqual((self.root / "COACHING.json").read_text(), "{}")
