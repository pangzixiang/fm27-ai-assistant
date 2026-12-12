import json
import unittest
from sqlite3 import connect

from reference.tactics_board import board_html, phases, pitch
from reference.views import observed_switches


class TacticsBoardTests(unittest.TestCase):
    def test_phase_labels_and_missing_evidence(self):
        self.assertEqual(phases("4-3-3 控球，IP/OOP 4-1-2-3"), ["4-1-2-3"] * 2)
        self.assertEqual(phases("4-2-3-1 后腰拉开(IP)/4-1-4-1 后腰(OOP)"), ["4-2-3-1", "4-1-4-1"])
        self.assertEqual(phases("IP 3-4-3 / OOP 5-4-1"), ["3-4-3", "5-4-1"])
        self.assertEqual(phases("原名 4-4-2；无球 5-4-1"), ["", "5-4-1"])
        self.assertEqual(phases("IP 4-4-4"), ["", ""])
        self.assertEqual(pitch("3-4-3").count('class="player-dot"'), 11)

    def test_old_slots_and_escaped_notes(self):
        with connect(":memory:") as db:
            db.execute("CREATE TABLE meta(name,value)")
            self.assertIn("尚未记录", board_html(db))
            snap = {"tactic": {"active_slot": 2, "slot2_away": "<角度> IP 4-2-3-1"}}
            db.execute("INSERT INTO meta VALUES('coaching_board',?)", (json.dumps(snap),))
            result = board_html(db)
            self.assertIn("&lt;角度&gt;", result)
            self.assertIn('value="2" selected', result)
            self.assertIn("此阶段尚无", result)

    def test_switches_use_observed_slots_in_same_attempt(self):
        with connect(":memory:") as db:
            db.execute("CREATE TABLE packets(id,at,attempt,branch,club,kind,body)")
            for i,(attempt,slot) in enumerate([("a",1),("b",3),("a",None),("a",2),("a",2)]):
                db.execute("INSERT INTO packets VALUES(?,?,?,'br','队','live',?)",
                           (i,i,attempt,json.dumps({"activeTacticSlot":slot,"minute":i})))
            match = {"attempt":"a","day":"2030-10-13","club":"队","branch":"br","body":{"match":{"finalScore":"1-0"}}}
            page=observed_switches(db,[match])
            self.assertIn("3′　槽 1 → 2",page)
            self.assertNotIn("槽 3",page)
