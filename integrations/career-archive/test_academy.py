import importlib.util
import json
import tempfile
import unittest
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock

import academy as projection
import archive
import board_expectations
import touchline
from collector import academy, roster


def page(i, n, total=56, key="abc"):
    rows = [
        [j, "青训" + str(j), 17, "门将"] + [None] * 10 + ["youth", None]
        for j in range(i + 1, i + n + 1)
    ]
    return {
        "data": {
            "players": rows,
            "fields": "id,name",
            "total": total,
            "offset": i,
            "rosterKey": key,
            "hasMore": i + n < total,
            "nextOffset": i + n,
            "development": [{"id": r[0]} for r in rows],
        }
    }


class Scan(unittest.TestCase):
    def test_pages(self):
        read = Mock(side_effect=[page(0, 28), page(28, 28)])
        r = roster(read, "youth")
        self.assertEqual([p[0] for p in r["players"]], list(range(1, 57)))
        self.assertEqual(len(r["development"]), 56)
        self.assertEqual(read.call_args.args[1]["offset"], 28)

    def test_changed_duplicate_empty_partial(self):
        duplicate = page(28, 28)
        duplicate["data"]["players"][0][0] = 1
        for second in [
            duplicate,
            page(28, 28, key="other"),
            page(0, 28),
            page(28, 0),
            page(28, 28, 57),
        ]:
            with self.assertRaises(ValueError):
                roster(Mock(side_effect=[page(0, 28), second]), "youth")

    def test_skip_matches_and_no_mixed_generation(self):
        state = {}
        read = Mock(return_value=page(0, 2, 2))
        record = Mock()
        flow = {"stage": "Daily", "clubName": "队", "currentDate": "2032-01-29"}
        for more in [
            {"stage": "MatchDay"},
            {"activeDialog": "d"},
            {"activeConversationType": "talk"},
        ]:
            self.assertFalse(academy(read, state, {**flow, **more}, record, 10))
        read.assert_not_called()
        self.assertTrue(academy(read, state, flow, record, 10))
        self.assertEqual(state["academyQueue"], [1, 2])
        self.assertEqual(record.call_args.args[1]["section"], "youth")


class Development(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        dbfile = self.root / "data"
        archive.initialize(dbfile)
        self.db = self.enterContext(archive.connect(dbfile))
        self.a = {"branch": "B", "club": "队", "day": "2032-01-01", "season": "2031/32"}
        path = (
            Path(__file__).resolve().parents[2]
            / "skills/fm27-career-project/scripts/academy.py"
        )
        spec = importlib.util.spec_from_file_location("academy_cli", path)
        self.cli = importlib.util.module_from_spec(spec)
        spec.loader.exec_module(self.cli)
        self.count = 0

    def add(self, kind, body, branch="B", day=None):
        self.count += 1
        archive.ingest(
            self.db,
            {
                "id": str(self.count),
                "at": f"2032-01-01T00:00:{self.count:02d}Z",
                "day": day or self.a["day"],
                "branch": branch,
                "club": "队",
                "kind": kind,
                "body": body,
            },
        )

    def sample(self, v):
        rows = page(0, 1, 1)["data"]
        rows["fields"] = (
            "id,name,age,position,condition,sharpness,fatigue,injuryRisk,personality,bestIP,bestOOP,perceivedPotential,contract,wage,status,slot"
        )
        rows["players"][0][11] = 169
        rows["players"][0][12] = "2032-06-01"
        self.add("academy", dict(rows, section="youth"))
        self.add(
            "academy",
            {
                "section": "profile",
                "id": 1,
                "name": "青训1",
                "attributes": {"Reflexes": v, "Pace": "?"},
            },
        )
        self.add("academy", dict(rows, section="youth", players=[]))
        return self.build()

    def build(self):
        state = {"save_branch_key": "B", "club": "队", "game_date": self.a["day"]}
        (self.root / "STATE.json").write_text(json.dumps(state))
        x = projection.build(self.db, self.a, self.root)
        projection.publish(self.root, state, x)
        return self.cli.read(self.root, "B", "队", self.a["day"])

    def test_scope_decision_growth_review_and_rewind(self):
        x = self.sample(10)
        p = x["players"][0]
        self.assertEqual(
            (p["tier"], p["attrs"], p["due"]), ("S", {"Reflexes": 10}, "2032-01-08")
        )
        for topic in self.cli.TOPICS:
            self.cli.select(x, topic)
        with self.assertRaises(ValueError):
            self.cli.read(self.root, "wrong", "队", self.a["day"])
        arg = SimpleNamespace(
            kind="decision",
            player=1,
            source="一月档案",
            action="处理反应",
            route="training",
            metric="attribute",
            field="Pace",
        )
        with self.assertRaises(ValueError):
            self.cli.log(self.root, x, arg)
        arg.field = "Reflexes"
        self.cli.log(self.root, x, arg)
        self.assertIn("已存在", self.cli.log(self.root, x, arg))
        arg.action = "另一方案"
        with self.assertRaises(ValueError):
            self.cli.log(self.root, x, arg)
        self.a["day"] = "2032-02-01"
        updated = self.sample(12)
        self.assertEqual(updated["tracking"][0]["change"], 2)
        self.assertEqual(updated["lessons"][0]["better"], 1)
        arg.kind = "review"
        arg.anchor = "2032-01-01"
        self.cli.log(self.root, updated, arg)
        self.assertEqual(self.build()["tracking"][0]["status"], "已复核")
        self.add("rewind", {})
        self.assertEqual(self.build()["tracking"], [])
        self.assertEqual(self.build()["players"], [])

    def test_mentoring_current_first_team_receipts_and_candidate_lookup(self):
        x = self.sample(10)
        self.assertIsNone(x["mentoring"]["count"])
        senior = page(1, 6, 6)["data"]
        senior["fields"] = (
            "id,name,age,position,condition,sharpness,fatigue,injuryRisk,personality,bestIP,bestOOP,perceivedPotential,contract,wage,status,slot"
        )
        for row in senior["players"]:
            row[2] = 31 if row[0] in (2, 6, 7) else 21
            row[8] = "专业"
            row[14] = "first_team"
        self.add("academy", dict(senior, section="all"))
        self.add(
            "academy",
            {
                "section": "loans",
                "playersOutOnLoan": [
                    {"playerId": 5, "name": "青训5"},
                    {"playerId": 7, "name": "青训7"},
                ],
            },
        )
        self.add("academy", {"section": "mentors", "groups": []})
        x = self.build()
        self.assertIn("回读 0 组", projection.brief(x))
        self.assertEqual(x["mentoring"]["count"], 0)
        self.assertEqual([m["id"] for m in x["mentors"]], [2, 6])
        self.assertEqual(
            self.cli.select(x, "mentors", 2)["candidate"]["options"], [3, 4]
        )
        self.assertEqual(
            [m["id"] for m in self.cli.select(x, "mentors")["learners"]], [3, 4]
        )
        group = {
            "name": "甲",
            "members": [{"playerId": i, "name": "青训" + str(i)} for i in (2, 3, 4)],
        }
        self.add("academy", {"section": "mentors", "groups": [group]})
        self.add("academy", {"section": "mentors", "groups": [{"name": "损坏"}]})
        x = self.build()
        self.assertEqual(self.cli.select(x, "mentors", 2)["groups"], [group])
        self.assertEqual(x["mentoring"]["count"], 1)
        self.assertEqual(x["mentors"][0]["options"], [])
        self.assertEqual(x["mentoring"]["learners"], [])
        self.a["day"] = "2032-01-02"
        x = self.build()
        self.assertFalse(x["mentors"])
        self.assertIn("先复核实际分组", projection.brief(x))
        self.assertEqual(len(x["mentoring"]["changes"]), 3)
        self.add("rewind", {})
        self.assertIsNone(self.build()["mentoring"]["count"])

    def test_goals_confidence_and_hiring_are_distinct(self):
        self.add("expectations", {"messageId": "8", "sections": [["约束", "不超预算"]]})
        self.add(
            "academy",
            {
                "section": "board",
                "visionObjectives": [],
                "availableRequestCategories": ["错误"],
            },
        )
        self.add(
            "confidence",
            {
                "BoardConfidenceOverallString": "满意",
                "BoardCultureProgressString": "签下的年轻球员太少",
            },
        )
        self.add("confidence", {"BoardCultureProgressString": "错误"}, "other")
        self.add("confidence", {"BoardCultureProgressString": "错误"}, day="2032-02-01")
        plan = board_expectations.priorities(self.db, self.a)
        text = board_expectations.briefing(plan)
        self.assertNotIn("错误", text)
        self.assertIn("不超预算", text)
        self.assertIn("提拔", text)
        self.assertEqual(len(plan["feedback"]), 2)
        self.add("academy", {"section": "board", "visionObjectives": ["保级"]})
        self.assertIn(
            "保级",
            board_expectations.briefing(board_expectations.priorities(self.db, self.a)),
        )

    def test_missing_or_reset_samples_do_not_count_as_success(self):
        p = {
            "id": 7,
            "name": "甲",
            "unique": True,
            "loans": [
                {"day": "2032-01-01", "loanClub": "租", "appearances": 4},
                {"day": "2032-02-01", "loanClub": "租", "appearances": 1},
            ],
        }
        row = {
            "day": "2032-01-01",
            "metric": "loan",
            "host": "租",
            "action": "外租",
            "source": "回执",
            "route": "loan",
        }
        self.assertFalse(projection.outcome(row, p, "2032-02-01", [], [])["comparable"])
        row.update(metric="feedback", route="training")
        mail = [
            ("2032-01-01", {"id": "1", "names": ["甲"]}),
            ("2032-01-31", {"id": "2", "names": ["乙"]}),
        ]
        self.assertFalse(
            projection.outcome(row, p, "2032-02-01", mail, [])["comparable"]
        )
        p.update(
            games=[
                {"day": "2031-12-20", "minutes": 25, "start": False},
                {"day": "2032-01-31", "minutes": 56, "start": True},
                {"day": "2032-02-01", "minutes": 90, "start": True},
            ]
        )
        row.update(metric="minutes")
        self.assertEqual(projection.outcome(row, p, "2032-02-01", [], [])["change"], 31)

    def test_zero_clock_only_when_surrounded_by_matching_state(self):
        game = {
            "attempt": "1",
            "home": True,
            "opponent": "客",
            "date": "2032-01-01",
            "gf": 1,
            "ga": 0,
        }
        players = [[i, str(i), "GK" if i == 1 else "DC"] for i in range(1, 12)]
        series = [
            {
                "homeTeam": "队",
                "awayTeam": "客",
                "homeScore": 1,
                "awayScore": 0,
                "minute": m,
                "lineup": players,
                "stats": {"Shots": "4 - 3", "xG": "0.17 - 0.4"},
            }
            for m in (0, 12, 24, 34, 0, 36)
        ]
        usage = touchline.analyse([game], {"1": series}, "队")[0]
        self.assertEqual(usage[1][0]["minutes"], 36)
        series[4]["homeScore"] = 0
        self.assertFalse(touchline.analyse([game], {"1": series}, "队")[0])
