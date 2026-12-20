"""No live MCP, game writes or actual career files in these tests."""

import hashlib
import json
import runpy
import sqlite3
import subprocess
import sys
import tempfile
import unittest
from datetime import date
from pathlib import Path
from types import SimpleNamespace
from unittest.mock import Mock, patch

import coaching
import dispatch_proof as proof
import import_hermes
import relay

SCRIPTS = Path(__file__).resolve().parents[2] / "skills/fm27-career-project/scripts"
depth = runpy.run_path(str(SCRIPTS / "position_depth.py"))
review = runpy.run_path(str(SCRIPTS / "review.py"))
DAY = "2033-07-05"
SHAPE = "GK,DCR,DC,DCL,WBR,DMR,DML,WBL,AMCR,AMCL,ST"
SLOTS = depth["shape"](SHAPE)


def player(pid, ratings, first=True, flags=()):
    return {
        "id": pid,
        "name": f"P{pid}",
        "first": first,
        "group": "first" if first else "other",
        "ratings": ratings,
        "flags": list(flags),
    }


class PositionDepthTests(unittest.TestCase):
    def setUp(self):
        self.state = {
            "club": "A",
            "save_branch_key": "active",
            "game_date": DAY,
            "save_file": "main.fm",
            "last_confirmed_save": {"game_date": DAY, "size_bytes": 125},
        }
        self.stamp = {"file": "main.fm", "stamp": "1/2/125"}
        self.players = [
            player(i + 1, {slot[0]: 20}) for i, slot in enumerate(SLOTS * 2)
        ]
        self.a = {
            "club": "A",
            "day": DAY,
            "branch": "active",
            "roster": self.players,
            "review": {"guidance": []},
        }
        self.save = {
            "branch": "active",
            "club": "A",
            "day": DAY,
            "saved": "2026-01-01T00:00:00+00:00",
            "plans": [{"slots": [{"ip": i, "oop": o} for i, o in SLOTS]}],
            "players": self.players
            + [
                player(23, {"WBR": 20}, False),
                dict(player(24, {"WBR": 20}), group="loanOut"),
            ],
            "starters": list(range(1, 12)),
            "bench": [12, 13, 14],
        }

    def project(self):
        return depth["project"](self.a, self.state, self.save, self.stamp)

    def report(self, **args):
        return depth["report"]({**self.a, "depth": self.project()}, **args)

    def test_two_sides_phase_minimum_and_unknown_or_shared_players(self):
        slots = depth["shape"]("GK,DCR,DC,DCL,MR/WBR,DMR,DML,WBL,AMCR,AMCL,ST")
        self.assertEqual(slots[4], ("MR", "WBR"))
        self.assertEqual(slots[8], ("AMC", "AMC"))
        self.assertEqual(depth["level"](player(1, {"MR": 20, "WBR": 12}), slots[4]), 12)
        self.assertEqual(depth["level"](player(1, {"MR": 20, "DR": 20}), slots[4]), 0)
        with self.assertRaises(ValueError):
            depth["shape"](SHAPE.replace("WBR", "DRR"))
        # Reassign the versatile defender to cover the wing. Only one simultaneous seat.
        players = [
            player(1, {"DC": 20, "WBR": 20}),
            player(2, {"DC": 19}),
            player(3, {"DC": 18}),
        ]
        case, assigned = depth["coverage"](players, [("DC", "DC"), ("WBR", "WBR")], 18)
        self.assertEqual((case["first"], case["rotation"], len(assigned)), (2, 1, 3))
        both = [player(i, {"DC": 20, "WBR": 20}) for i in (1, 2)]
        case, _ = depth["coverage"](both, [("DC", "DC"), ("WBR", "WBR")], 18)
        self.assertEqual(set(case["shared"]), {"DC", "WBR"})

    def test_availability_is_not_a_permanent_gap_and_sales_recompute(self):
        self.players[4]["flags"] = ["suspended"]
        r = self.report(position="WBR", player=16)
        self.assertEqual(r["squad18"]["rotation"], 11)
        self.assertEqual(r["available18"]["gaps"], {"WBR": 1})
        self.assertEqual(r["afterExit18"]["gaps"], {"WBR": 1})
        self.assertEqual(r["player"]["name"], "P16")
        self.assertIn("WBR", r["savedXI"]["noDirectSub15"])
        self.assertEqual(r["savedXI"]["check"][0]["flags"], ["suspended"])
        self.assertEqual([p["id"] for p in r["candidates12"]], [5, 16, 23])
        r = self.report(out=[5, 16])
        self.assertEqual(r["squad15"]["first"], 10)
        self.assertEqual(r["potential18"]["gaps"], {"WBR": 1})
        with self.assertRaises(ValueError):
            self.report(out=[24])

    def test_lineup_and_bench_check_uses_supplied_ids(self):
        xi = self.save["starters"].copy()
        xi[8] = 999
        self.players[4]["ratings"]["WBR"] = 16
        self.players[9]["ratings"] = {"AMR": 20}
        r = self.report(xi=xi, bench=[12, 16], formation=SHAPE)
        checks = r["proposed"]["check"]
        self.assertEqual(
            [(x["id"], x["fit"]) for x in checks], [(5, 16), (999, None), (10, None)]
        )
        self.assertNotIn("GK", r["proposed"]["noDirectSub15"])
        self.assertNotIn("WBR", r["proposed"]["noDirectSub15"])
        self.assertIn("WBL", r["proposed"]["noDirectSub15"])
        with self.assertRaises(ValueError):
            self.report(xi=xi, bench=[1])
        self.save["plans"].append(
            {
                "slots": [
                    {"ip": i, "oop": o}
                    for i, o in depth["shape"](SHAPE.replace("WBR", "DR"))
                ]
            }
        )
        self.assertNotIn("squad18", self.report())
        self.assertEqual(self.report(formation=SHAPE)["squad15"]["first"], 11)

    def test_stale_scope_file_and_partial_roster(self):
        for field, value in [
            ("club", "B"),
            ("branch", "other"),
            ("day", "2033-07-06"),
            ("day", "2033-06-27"),
        ]:
            with self.subTest(field=field):
                alt = {**self.save, field: value}
                self.assertIsNone(depth["project"](self.a, self.state, alt, self.stamp))
        self.stamp["stamp"] = "1/2/126"
        self.assertIsNone(self.project())
        self.stamp["stamp"] = "1/2/125"
        self.stamp["file"] = "other.fm"
        self.assertIsNone(self.project())
        self.stamp["file"] = "main.fm"
        self.a["roster"] = self.players[1:]
        self.a["truncated"] = True
        self.assertIn(1, self.report()["verify"])
        self.save["day"] = "2033-06-29"
        r = self.report()
        self.assertTrue(r["truncated"])
        self.assertNotIn("savedXI", r)
        self.assertNotIn("potential18", r)
        self.assertIn("上轮参考", r["note"])
        self.assertEqual(r["squad18"]["gaps"], {"GK": 1})

    def test_handoff_time_checks_the_precision_recorded(self):
        # The handoff may truncate or round .1234567 to six decimal places.
        self.stamp["stamp"] = "1/1234567/125"
        for when, expected in (
            ("00Z", True),
            ("00.1234567Z", True),
            ("00.123456+00:00", True),
            ("00.123457+00:00", True),
            ("00.1234566Z", False),
            ("00.1234568Z", False),
            ("00.1234570Z", False),
            ("00.123455Z", False),
            ("00.123458Z", False),
            ("00.000000Z", False),
            ("00.12345678Z", False),
            ("00.123457", False),
            ("01Z", False),
        ):
            with self.subTest(when=when):
                self.state["last_confirmed_save"]["saved_at_utc"] = (
                    "0001-01-01T00:00:" + when
                )
                self.assertEqual(self.project() is not None, expected)
        self.stamp["stamp"] = "1/1234564/125"
        self.state["last_confirmed_save"]["saved_at_utc"] = (
            "0001-01-01T00:00:00.123457Z"
        )
        self.assertIsNone(self.project())
        self.stamp["stamp"] = "1/9999995/125"
        self.state["last_confirmed_save"]["saved_at_utc"] = (
            "0001-01-01T00:00:01.000000Z"
        )
        self.assertIsNotNone(self.project())

    def test_changed_starter_uses_the_final_slot_player_and_side(self):
        xi = self.save["starters"].copy()
        self.players[7]["ratings"] = {"WBL": 15}
        self.players[18]["ratings"] = {"WBL": 20, "WBR": 15}
        before = self.report(xi=xi, bench=[19])["proposed"]
        self.assertEqual(before["lineup"][7]["fit"], 15)
        self.assertEqual(before["directSub15"]["WBR"], [{"id": 19, "fit": 15}])
        xi[7] = 19
        after = self.report(xi=xi, bench=[8])["proposed"]
        self.assertEqual(len(after["lineup"]), 11)
        self.assertEqual(
            after["lineup"][7],
            {"slot": 7, "id": 19, "name": "P19", "at": "WBL", "fit": 20},
        )
        self.assertIn("WBR", after["noDirectSub15"])
        self.assertEqual(after["directSub15"]["WBL"], [{"id": 8, "fit": 15}])
        self.assertFalse(after["check"])
        self.assertNotIn("directSub15", self.report(xi=xi)["proposed"])

    def test_handoff_lineup_requires_consistent_squad_tactics_and_positions(self):
        self.save["day"] = "2033-07-04"
        self.players[8]["ratings"]["AMC"] = 16
        self.save["starters"] = list(range(12, 23))
        self.save["bench"] = [16]
        players = [
            [p["id"], p["name"], *([None] * 12), "first_team", slot]
            for slot, p in enumerate(self.players)
        ]
        # Keep only a reserve goalkeeper and a centre back on the bench, with a gap.
        for row in players[12:]:
            row[15] = None
        players[13][15] = 20
        starters = [
            [i, pos, i + 1, f"P{i + 1}", "", ""]
            for i, pos in enumerate(SHAPE.split(","))
        ]
        prep = {
            "get_squad": {
                "fields": "id,name,age,position,condition,sharpness,fatigue,injuryRisk,personality,bestIP,bestOOP,perceivedPotential,contract,wage,status,slot",
                "players": players,
                "total": len(players),
            },
            "get_tactics": {
                "starterFields": "slot,position,id,name,IP role,OOP role",
                "starters": starters,
            },
        }
        coaching.training_lines(prep, {}, DAY, snapshot=self.a)
        r = self.report()
        self.assertNotIn("savedXI", r)
        x = r["handoffXI"]
        self.assertEqual([row["fit"] for row in x["check"]], [16])
        self.assertNotIn("GK", x["noDirectSub15"])
        self.assertNotIn("DC", x["noDirectSub15"])
        self.assertIn("WBR", x["noDirectSub15"])
        a = {**self.a, "depth": self.project()}
        self.assertIn("交班替补", depth["brief"](a))
        self.assertNotIn("handoffXI", self.report(formation=SHAPE))
        args = SimpleNamespace(
            shape=None,
            xi=None,
            bench=None,
            out=None,
            position=None,
            player=None,
            live_day="2033-07-06",
        )
        with patch.object(sys, "path", [str(SCRIPTS), *sys.path]):
            self.assertNotIn("handoffXI", review["depth_report"](a, args))
        self.a["truncated"] = True
        self.assertNotIn("handoffXI", self.report())
        self.a["truncated"] = False
        for field, value in (("slot", 1), ("family", "MC")):
            with self.subTest(field=field):
                old = self.a["roster"][0]["selection"][field]
                self.a["roster"][0]["selection"][field] = value
                self.assertNotIn("handoffXI", self.report())
                self.a["roster"][0]["selection"][field] = old
        self.a["roster"][13]["slot"] = 11
        self.assertNotIn("handoffXI", self.report())

    def test_multiple_plans_need_both_phases_and_matching_handoff(self):
        alternative = [dict(slot) for slot in self.save["plans"][0]["slots"]]
        alternative[6]["oop"] = "MC"
        self.save["plans"].append({"slots": alternative})
        for ix, label in enumerate(SHAPE.split(",")):
            if ix == 6:
                label += " / 无球:MCR"
            self.players[ix].update(
                slot=ix,
                selection={
                    "slot": ix,
                    "position": label,
                    "family": coaching.CENTRAL.get(label, label),
                },
            )
        self.players[6]["ratings"]["MC"] = 14
        r = self.report()
        self.assertEqual(r["shape"].split(",")[6], "DM/MC")
        self.assertEqual(r["savedXI"]["lineup"][6]["fit"], 14)
        self.assertEqual(self.report(formation=SHAPE)["squad18"]["rotation"], 11)
        self.save["plans"].reverse()
        self.assertEqual(r, self.report())
        self.a["truncated"] = True
        self.assertNotIn("shape", self.report())
        self.a["truncated"] = False
        self.save["starters"][:2] = [2, 1]
        self.assertNotIn("shape", self.report())
        self.save["day"] = "2033-07-04"
        r = self.report()
        self.assertNotIn("savedXI", r)
        self.assertEqual(r["handoffXI"]["lineup"][6]["fit"], 14)
        for label in ("DML / 无球:AMC", "DML / 无球:?", "DML / 无球:"):
            self.players[6]["selection"].update(position=label, family=label)
            self.assertNotIn("shape", self.report())
        self.players[6]["selection"] = None
        self.assertNotIn("shape", self.report())

    def delivery_db(self):
        db = sqlite3.connect(":memory:")
        self.addCleanup(db.close)
        db.execute("CREATE TABLE meta(name TEXT PRIMARY KEY,value TEXT)")
        db.execute("CREATE TABLE packets(branch TEXT,club TEXT,kind TEXT,at TEXT)")
        for name, value in [("save_snapshot", self.save), ("save_file", self.stamp)]:
            import_hermes.save(db, name, value)
        return db

    def test_dispatch_waits_for_both_handoff_and_save(self):
        db = self.delivery_db()
        job = {
            "day": date.fromisoformat(DAY),
            "branch": "active",
            "club": "A",
            "save_stamp": "0001-01-01T00:00:00.0000002Z/125",
        }
        conn = Mock()
        root = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.enterContext(patch.object(proof, "PROJECT", root))
        state = root / "STATE.json"
        md = root / "COACHING.md"

        def publish(stamp):
            import_hermes.save(db, "save_file", stamp)
            conn.execute.return_value.fetchone.return_value = {"source": stamp}
            a, brief = import_hermes.depth_delivery(
                db, self.state, self.a, coaching.HEADER
            )
            coaching.publish(root, self.state, brief, snapshot=a)

        # The save arrived first. A stale STATE prevents publication.
        state.write_text(json.dumps({**self.state, "game_date": "2033-07-04"}))
        publish(self.stamp)
        with self.assertRaises(proof.Waiting):
            proof.require_depth(conn, job, "main.fm")

        # The handoff arrived first. Even a same-day, same-size older save must wait.
        state.write_text(json.dumps(self.state))
        publish({**self.stamp, "stamp": "1/1/125"})
        with self.assertRaises(proof.Waiting):
            proof.require_depth(conn, job, "main.fm")
        conn.execute.return_value.fetchone.return_value = {"source": self.stamp}
        with self.assertRaises(proof.Waiting):
            proof.require_depth(conn, job, "main.fm")

        md.write_text("自定义简报")
        publish(self.stamp)
        with self.assertRaises(proof.Waiting):
            proof.require_depth(conn, job, "main.fm")
        self.assertEqual(md.read_text(), "自定义简报")
        md.unlink()
        publish(self.stamp)
        proof.require_depth(conn, job, "main.fm")

    def test_rounded_handoff_keeps_exact_dispatch_proof(self):
        self.stamp["stamp"] = "1/1234567/125"
        self.state["last_confirmed_save"]["saved_at_utc"] = (
            "0001-01-01T00:00:00.123457Z"
        )
        db = self.delivery_db()
        a, brief = import_hermes.depth_delivery(db, self.state, self.a, coaching.HEADER)
        root = Path(self.enterContext(tempfile.TemporaryDirectory()))
        self.enterContext(patch.object(proof, "PROJECT", root))
        (root / "STATE.json").write_text(json.dumps(self.state))
        coaching.publish(root, self.state, brief, snapshot=a)
        conn = Mock()
        conn.execute.return_value.fetchone.return_value = {"source": self.stamp}
        job = {
            "day": date.fromisoformat(DAY),
            "branch": "active",
            "club": "A",
            "save_stamp": "0001-01-01T00:00:00.1234567Z/125",
        }
        proof.require_depth(conn, job, "main.fm")
        for other in ("1234566", "1234568", "123457"):
            altered = job["save_stamp"].replace("1234567", other)
            with self.assertRaises(proof.Waiting):
                proof.require_depth(conn, dict(job, save_stamp=altered), "main.fm")

    def test_delivery_and_read_only_skill(self):
        db = self.delivery_db()
        a, brief = import_hermes.depth_delivery(
            db, self.state, self.a, "标题\n## 训练与轮换"
        )
        self.assertEqual(a["depth"]["source"], self.stamp)
        self.assertEqual(a["briefSha256"], hashlib.sha256(brief.encode()).hexdigest())
        older = {**self.save, "day": "2033-07-04"}
        import_hermes.save(db, "save_snapshot", older)
        lagged, _ = import_hermes.depth_delivery(db, self.state, self.a, "标题")
        self.assertNotIn("source", lagged["depth"])
        self.assertNotIn("briefSha256", lagged)
        import_hermes.save(db, "save_snapshot", self.save)
        self.assertNotIn("depth", self.a)
        self.assertIn("位置深度与选人", brief)
        self.assertIn("positionDepth", review["select"](a, None, None))
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            (root / "STATE.json").write_text(json.dumps(self.state))
            coaching.publish(root, self.state, brief, snapshot=a)
            before = {p: p.read_bytes() for p in root.iterdir()}
            cmd = [
                sys.executable,
                str(SCRIPTS / "review.py"),
                "--project",
                tmp,
                "--branch",
                "active",
                "--club",
                "A",
                "--day",
                DAY,
                "--topic",
                "depth",
            ]
            result = subprocess.run(
                [*cmd, "--position", "WBR", "--live-day", "2033-07-06", "--out", "5"],
                text=True,
                capture_output=True,
                check=True,
            )
            self.assertIn("跨日参考", json.loads(result.stdout)["note"])
            for more in (
                ["--day", "2033-07-06"],
                ["--live-day", "2033-07-13"],
                ["--out", "5,5"],
                ["--watch", "starts", "--action", "not a write"],
            ):
                self.assertNotEqual(
                    subprocess.run(
                        [*cmd, *more], capture_output=True, check=False
                    ).returncode,
                    0,
                )
            self.assertEqual(before, {p: p.read_bytes() for p in root.iterdir()})
        db.execute("INSERT INTO packets VALUES('active','A','rewind','2026-01-02')")
        self.assertIsNone(
            import_hermes.depth_delivery(db, self.state, self.a, "标题")[0]["depth"]
        )

    def test_instructions_reach_new_context(self):
        text = relay.prompt(DAY, "active")
        for part in (
            "last_confirmed_save.saved_at_utc",
            "lastModifiedUtc",
            "position-depth.md",
            "--topic depth",
            "双阶段熟练度",
            "--shape --xi --bench",
            "proposed.lineup",
            "最终整套名单重算",
            "--out",
            "--player",
            "训练",
            "兼任",
            "离队",
        ):
            self.assertIn(part, text)
