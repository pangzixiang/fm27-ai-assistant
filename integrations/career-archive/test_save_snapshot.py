import datetime as dt
import unittest
from types import SimpleNamespace as Row
from unittest.mock import Mock, patch

import save_snapshot as worker
from windows.save_reader import formation, lineup, member, terms


class SaveTests(unittest.TestCase):
    def setUp(self):
        self.day = dt.date(2033, 7, 5)
        self.start = dt.date(2033, 7, 2)
        self.end = dt.date(2038, 6, 30)
        self.next = dt.date(2034, 7, 1)
        self.contract = Row(
            club_uid=4, start=self.start, end=self.end, end_source="contract", chain=()
        )

    def test_current_contract_and_future_terms_are_separate(self):
        c = self.contract
        c.chain = [
            Row(club_uid=4, start=self.next, end=self.end, has_terms=True),
            Row(club_uid=4, start=self.start, end=dt.date(2035, 6, 30), has_terms=True),
            Row(club_uid=9, start=self.next, end=self.end, has_terms=True),
        ]
        self.assertEqual(
            terms(c, self.day, 4),
            {
                "start": self.start,
                "end": self.end,
                "nextStart": self.next,
                "nextEnd": self.end,
            },
        )
        self.assertEqual(terms(c, self.day, 9), {})
        self.assertEqual(terms(c, self.end + dt.timedelta(days=1), 4), {})
        c.start = self.next
        self.assertNotIn("end", terms(c, self.day, 4))
        c.start = self.start
        c.end_source = "player_record"
        self.assertNotIn("end", terms(c, self.day, 4))

    def test_loan_keeps_parent_end_and_external_player_id(self):
        p = Row(
            club_uid=8,
            team_slot=0,
            unique_id=102,
            uid=44,
            name="Lee",
            age=19,
            birth_date=None,
            height_cm=None,
            contract=self.contract,
            club_short_name="B",
            loan_parent_club_uid=4,
            loan_parent_club_name="A",
            loan_end=self.next,
            on_loan=True,
            positions=Row(stc=20, wbr=15, dc=45),
            left_foot=10,
            right_foot=20,
            attributes=None,
        )
        row = member(p, 4, self.day)
        self.assertEqual(
            (row["id"], row["end"], row["loanEnd"]), (102, self.end, self.next)
        )
        self.assertEqual(row["group"], "loanOut")
        self.assertFalse(row["first"])
        self.assertEqual(row["ratings"]["ST"], 20)
        self.assertIsNone(row["ratings"]["DC"])
        self.assertEqual(member(p, 8, self.day)["group"], "loanIn")
        self.assertIsNone(member(p, 7, self.day))

    def test_formation_uses_phase_mapping_and_selections_are_scoped(self):
        slots = [
            Row(
                number=i,
                in_possession_positions=[Row(raw=bit)],
                out_of_possession_positions=[Row(raw=bit)],
                out_of_possession_position_index=i,
            )
            for i, bit in enumerate((0, 4, 4, 4, 5, 7, 7, 6, 13, 13, 14))
        ]
        slots[4].out_of_possession_position_index = 7
        slots[7].out_of_possession_position_index = 4
        tactic = Row(slots=slots, team_slot=0, club_uid=4, index=0, name="Plan")
        self.assertEqual(formation(tactic)[4], {"ip": "WBR", "oop": "WBL"})
        save = Mock()
        save.tactics.return_value = [tactic]
        save.selections.return_value = [
            Row(club_uid=4, team_slot=0, player_uid=1, slot=4, substitute=False),
            Row(club_uid=4, team_slot=0, player_uid=2, slot=0, substitute=True),
            Row(club_uid=4, team_slot=0, player_uid=3, slot=1, substitute=True),
            Row(club_uid=4, team_slot=1, player_uid=1, slot=0, substitute=False),
        ]
        picks = lineup(
            save,
            4,
            {i: Row(unique_id=i + 10) for i in (1, 2, 3)},
            [
                {"id": 11, "group": "first"},
                {"id": 12, "group": "first"},
                {"id": 13, "group": "loanOut"},
            ],
        )
        self.assertEqual(picks["starters"][4], 11)
        self.assertIsNone(picks["starters"][0])
        self.assertEqual(picks["bench"], [12])
        slots[7].out_of_possession_position_index = 7
        self.assertEqual(formation(tactic), [])

    def test_creation_time_is_part_of_identity_even_for_same_file_and_club(self):
        file = "Career.fm"
        data = {"day": self.day.isoformat(), "club": "Club", "clubId": 4}
        board = {"club": "Club", "branch": worker.branch_key(file, "10", 4, "Club")}
        stamp = "10/639320123456789000/1024"
        self.assertEqual(
            worker.snapshot(file, stamp, data, board)["branch"], board["branch"]
        )
        with self.assertRaises(ValueError):
            worker.snapshot(file, "11" + stamp[2:], data, board)
        with self.assertRaises(ValueError):
            worker.snapshot("copy.fm", stamp, data, board)
        with self.assertRaises(ValueError):
            worker.snapshot(file, stamp, data, {**board, "club": "Other"})

    def test_invalid_paths_and_incomplete_replies_do_not_publish(self):
        pc = Mock()
        for name in ("../copy.fm", "copy.ps1", r"dir\career.fm", "$file.fm"):
            with self.assertRaises(ValueError):
                worker.read_file(pc, name, "")
        pc.call.assert_not_called()
        pc.call.return_value = [{"text": "Response: skip\r\nStatus Code: 0"}]
        self.assertIsNone(worker.read_file(pc, "career.fm", ""))
        pc.call.return_value = [{"text": "Response: file changed\r\nStatus Code: 1"}]
        with self.assertRaises(RuntimeError):
            worker.read_file(pc, "career.fm", "")

    @patch("save_snapshot.PC")
    def test_use_cache_if_unchanged(self, client):
        db = Mock()
        key = {"stamp": "1/2/3", "file": "career.fm", "revision": worker.REVISION}
        db.execute.return_value.fetchone.return_value = (key,)
        pc = client.return_value.__enter__.return_value
        pc.call.return_value = [{"text": "Response: skip\r\nStatus Code: 0"}]
        worker.sync(db, "career.fm")
        self.assertIn("'1/2/3'", pc.call.call_args.args[1]["command"])
        db.transaction.assert_not_called()
