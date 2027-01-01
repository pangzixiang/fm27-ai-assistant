import datetime as dt
import json
import re
import sys
import unittest
from pathlib import Path
from types import SimpleNamespace as Row
from unittest.mock import MagicMock, Mock, patch

import save_snapshot as worker
from windows import save_reader
from windows.save_reader import formation, lineup, member, terms


def young(pid):
    return [pid, "同名", 16, *([None] * 9), None, "无", "injured,youth", None]


def youth(rows):
    return {
        "section": "youth",
        "fields": "id,name,age,position,condition,sharpness,fatigue,injuryRisk,personality,bestIP,bestOOP,perceivedPotential,contract,wage,status,slot",
        "total": len(rows),
        "players": rows,
    }


class SaveTests(unittest.TestCase):
    def setUp(self):
        self.day = dt.date(2033, 7, 5)
        self.start = dt.date(2033, 7, 2)
        self.end = dt.date(2038, 6, 30)
        self.next = dt.date(2034, 7, 1)
        self.contract = Row(
            club_uid=4, start=self.start, end=self.end, end_source="contract", chain=()
        )

    def test_new_steam_build_requires_save_reader_review(self):
        gate = (
            Path(__file__).resolve().parents[2]
            / "src/Fm27AiAssistant.Bootstrap/SteamBuildGate.cs"
        )
        builds = set(re.findall(r'\[\s*"([0-9]+)"\s*\]\s*=', gate.read_text()))
        # The 27.1.1 plugin predates the archive reader. No verified save sample.
        self.assertEqual(
            builds - {"26797085"},
            set(save_reader.STEAM_BUILDS),
            "Verify a private save, update windows/save_reader.py and check Hermes depth delivery per README.md",
        )

    def test_reader_only_opens_verified_layouts_and_keeps_strict_checks(self):
        class ReaderCheckError(Exception):
            pass

        lib = MagicMock()
        lib.UnknownBuildWarning = type("UnknownBuildWarning", (Warning,), {})
        lib.ReaderCheckWarning = type("ReaderCheckWarning", (Warning,), {})
        lib.ReaderCheckError = ReaderCheckError
        save = lib.open.return_value.__enter__.return_value
        save.managed_clubs.side_effect = ReaderCheckError("private path")
        with patch.dict(sys.modules, fmsave=lib):
            save.info = Row(game="FM27", build="27.2.2+9999999", game_date=self.day)
            self.assertEqual(
                save_reader.response("copy"),
                {"error": "unverified_build", "build": save.info.build},
            )
            lib.open.assert_called_once_with("copy", strict=True)
            save.info.game = "FM26"
            save.info.build = "27.2.1+2536568"
            with self.assertRaises(ValueError):
                save_reader.response("copy")
            save.managed_clubs.assert_not_called()
            save.info.game = "FM27"
            for build in ("27.2.0+2531741", "27.2.1+2536568"):
                save.info.build = build
                self.assertEqual(
                    save_reader.response("copy"), {"error": "reader_check"}
                )
            self.assertEqual(save.managed_clubs.call_count, 2)

    @patch("save_snapshot.PC")
    def test_incompatible_reader_or_save_never_replaces_cached_data(self, client):
        db = Mock()
        db.execute.return_value.fetchone.return_value = None
        pc = client.return_value.__enter__.return_value
        for data, error in (
            ([], "Invalid reader response"),
            ({}, "Invalid reader response"),
            ({"error": "unverified_build", "build": "27.2.2+9999999"}, "27.2.2"),
            ({"build": "27.2.2+9999999"}, "27.2.2"),
            ({"error": "reader_check"}, "reader check"),
            (
                {"error": "unverified_build", "build": "private path"},
                "Invalid save build",
            ),
            ({"error": "other", "build": "27.2.1+2536568"}, "Invalid reader response"),
        ):
            with self.subTest(data=data):
                pc.call.return_value = [
                    {"text": f"Response: 1/2/3\r\n{json.dumps(data)}\r\nStatus Code: 0"}
                ]
                with self.assertRaisesRegex(
                    (worker.CompatibilityError, ValueError), error
                ):
                    worker.sync(db, "career.fm")
                db.transaction.assert_not_called()
        data = {"build": "27.2.1+2536568"}
        pc.call.return_value = [
            {"text": f"Response: 1/2/3\r\n{json.dumps(data)}\r\nStatus Code: 0"}
        ]
        self.assertEqual(worker.read_file(pc, "career.fm", ""), ("1/2/3", data))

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
            birth_date=dt.date(2014, 4, 3),
            home_grown_club_uids=(4,),
            club_join_date=None,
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
        self.assertEqual(row["academyOrigin"], "likely")
        self.assertNotIn("academyOrigin", member(p, 8, self.day))
        for clubs in ((), (8,), (4, 8), (None, 4), (None,)):
            p.home_grown_club_uids = clubs
            self.assertNotIn("academyOrigin", member(p, 4, self.day))
        p.home_grown_club_uids = (4,)
        p.club_join_date = dt.date(2030, 8, 10)
        self.assertNotIn("academyOrigin", member(p, 4, self.day))

    def test_intakes_need_a_recent_complete_roster_forecast_and_unsigned_group(self):
        early = ("2034-03-12", youth([young(1)]))
        notice = ("2034-03-08", {"section": "loans", "daysUntilYouthIntake": 10})
        forecast = ("2034-03-12", {"section": "loans", "daysUntilYouthIntake": 6})
        cohort = [young(pid) for pid in range(2, 7)]
        signed, paid, senior, adult = [young(pid) for pid in range(7, 11)]
        signed[12], paid[13], senior[14], adult[2] = "2038-01-01", "€100", "injured", 22
        roster = youth([young(1), *cohort, signed, paid, senior, adult])
        day = "2034-03-23"
        history = [notice, early, forecast, (day, roster)]
        self.assertEqual(
            list(worker.intake_batches(history)),
            [(dt.date(2034, 3, 23), {pid: 16 for pid in range(2, 7)})],
        )
        for invalid in [
            history[1:],
            [notice, forecast, (day, roster)],
            [notice, early, notice, (day, roster)],
            [early, forecast, forecast, (day, roster)],
            [
                notice,
                early,
                ("2034-03-18", {"section": "loans", "daysUntilYouthIntake": 0}),
                (day, roster),
            ],
            [
                notice,
                early,
                ("2034-03-12", {"section": "loans", "daysUntilYouthIntake": 14}),
                (day, roster),
            ],
            [notice, ("2034-03-12", youth([])), forecast, (day, roster)],
            [notice, early, forecast, (day, {**roster, "offset": 1})],
            [*history[:3], ("2034-04-01", roster)],
            [*history[:3], (day, youth(cohort[1:]))],
            [*history[:3], (day, youth(cohort + [young(4)]))],
            [*history[:3], (day, {**roster, "squadTruncated": True})],
            [*history[:3], (day, {**roster, "fields": "id,name,age,other"})],
            [*history[:3], (day, youth([*cohort, []]))],
        ]:
            with self.subTest(bad=invalid):
                self.assertEqual(list(worker.intake_batches(invalid)), [])

    def test_intake_matches_club_evidence_id_and_birth_age_after_promotion(self):
        db = Mock()
        db.execute.return_value = [
            ("2034-03-08", {"section": "loans", "daysUntilYouthIntake": 10}),
            ("2034-03-12", youth([young(100)])),
            ("2034-03-12", {"section": "loans", "daysUntilYouthIntake": 6}),
            ("2034-03-23", youth([young(pid) for pid in range(1, 7)])),
        ]
        likely = {"name": "同名", "birth": "2018-03-23", "academyOrigin": "likely"}
        players = [
            dict(likely, id=1, group="first"),
            dict(likely, id=2, group="loanOut"),
            dict(likely, id=3, group="other"),
            dict(likely, id=4, group="other", birth="2018-03-24"),
            {"id": 5, "group": "other", "name": "同名", "birth": "2018-03-23"},
            dict(likely, id=99, group="first"),
        ]
        data = {"branch": "one", "club": "A", "day": "2036-03-31", "players": players}
        worker.mark_intakes(db, data)
        self.assertEqual(db.execute.call_args.args[1], ("one", "A", data["day"]))
        self.assertEqual(
            [p.get("academyOrigin") for p in players],
            ["intake", "intake", "intake", "likely", None, "likely"],
        )
        self.assertEqual(
            [p.get("academySeen") for p in players],
            ["2034-03-23"] * 3 + [None] * 3,
        )

    def test_club_history_uses_save_uids_and_unique_first_team_league_lines(self):
        roster = {5: {"id": 42, "birth": dt.date(2014, 4, 3)}, 8: {"birth": None}}
        base = {
            "player_uid": 5,
            "season_year": 2032,
            "club_uid": 0,
            "club_short_name": "索肖",
            "club_name": "FC Sochaux",
            "team_slot": 0,
            "kind": "league",
            "starts": 2,
            "substitute_appearances": 3,
            "goals": 1,
        }
        rows = [Row(**base)] + [
            Row(**{**base, **change})
            for change in (
                {"kind": "cup", "goals": 9},
                {"kind": "overall", "starts": 7},
                {"team_slot": 1, "starts": 20},
                {
                    "season_year": 2031,
                    "starts": 0,
                    "substitute_appearances": 0,
                    "goals": 0,
                },
                {"season_year": 2032, "club_uid": 1, "club_short_name": "AS罗马"},
                {
                    "season_year": 2033,
                    "club_uid": 1,
                    "club_short_name": "AS罗马",
                    "kind": "continental",
                },
                {"season_year": 2030, "club_short_name": None},
                {"season_year": 2030, "club_short_name": None, "starts": 4},
                {"season_year": 2029, "team_slot": 1},
                {"season_year": 2028, "kind": "international"},
                {"season_year": 2027, "kind": "calendar_year_international"},
                {"season_year": 2026, "kind": "non_competitive"},
                {"season_year": 2025, "club_uid": None},
                {"season_year": 2024, "club_short_name": None, "club_name": None},
                {"season_year": 2023, "player_uid": 42},
                {"season_year": 2013},
                {"season_year": 65535},
            )
        ]
        expected = [
            {"year": 2033, "club": "AS罗马", "apps": None, "goals": None},
            {"year": 2032, "club": "AS罗马", "apps": 5, "goals": 1},
            {"year": 2032, "club": "索肖", "apps": 5, "goals": 1},
            {"year": 2031, "club": "索肖", "apps": 0, "goals": 0},
            {"year": 2030, "club": "FC Sochaux", "apps": None, "goals": None},
            {"year": 2029, "club": "索肖", "apps": None, "goals": None},
        ]
        for stream in (rows, reversed(rows)):
            self.assertEqual(
                save_reader.club_history(stream, roster, self.day), {5: expected, 8: []}
            )

    def test_history_keeps_all_ownership_checks_and_excludes_other_clubs(self):
        fm = MagicMock()
        cache = {
            fm.HISTORY_SELECTORS_CACHE_KEY: {1: 10, 2: 20, 3: 30},
            fm.OMITTED_HISTORY_SELECTORS_CACHE_KEY: frozenset({10, 40}),
        }
        fm.find_season_stats_layout.return_value.unsupported_fields = ()
        fm.build_history.return_value = (("selected",), "counts")
        save = MagicMock()
        save._container_index.sections = {fm.ARCHIVE_SECTION}
        save._context.cached_value.side_effect = cache.get
        save._season_players_and_clubs.return_value = (
            [
                Row(uid=i, name="同名", team_id=i + 50, natural_positions=())
                for i in (1, 2, 3)
            ],
            Mock(),
        )
        with (
            patch.dict(sys.modules, fmsave=Row(_save=fm)),
            patch.object(save_reader, "replace"),
        ):
            self.assertEqual(save_reader.season_rows(save, {1, 2}), ("selected",))
        args, kwargs = fm.build_history.call_args
        self.assertEqual(args[2], {1: 10, 2: 20, 3: 30})
        self.assertEqual(set(args[3]), {1, 2, 3})
        self.assertEqual(kwargs["omitted_selectors"], {10, 30, 40})
        fm._checks.check_season_history.assert_called_once_with("counts")
        save._enforce_checks.assert_called_once_with(
            (fm._checks.check_season_history.return_value,)
        )

    @patch("windows.save_reader.member")
    @patch("windows.save_reader.season_rows")
    def test_missing_history_preserves_verified_snapshot_and_manager(
        self, history, roster
    ):
        lib = MagicMock()
        lib.UnknownBuildWarning = type("UnknownBuildWarning", (Warning,), {})
        lib.ReaderCheckWarning = type("ReaderCheckWarning", (Warning,), {})
        lib.ReaderCheckError = type("ReaderCheckError", (Exception,), {})
        lib.UnsupportedGameError = type("UnsupportedGameError", (Exception,), {})
        save = lib.open.return_value.__enter__.return_value
        save.info = Row(game="FM27", build="27.2.1+2536568", game_date=self.day)
        save.managed_clubs.return_value = [Row(club_uid=0, manager_name="徐杰")]
        save.clubs.return_value = [Row(uid=0, short_name="本队", unique_id=123)]
        save.players.return_value = [Row(uid=10)]
        roster.side_effect = lambda *_: {"id": 45, "name": "球员", "group": "first"}
        with patch.dict(sys.modules, fmsave=lib):
            for failure in (
                lib.ReaderCheckError,
                lib.ReaderCheckWarning,
                lib.UnsupportedGameError,
                ImportError,
                AttributeError,
            ):
                history.side_effect = failure("private path")
                data = save_reader.response("copy")
                self.assertEqual(data["manager"], {"name": "徐杰"})
                self.assertEqual(
                    data["players"], [{"id": 45, "name": "球员", "group": "first"}]
                )
            history.side_effect = None
            history.return_value = ()
            self.assertEqual(
                save_reader.response("copy")["players"][0]["clubHistory"], []
            )
            save.staff.assert_not_called()

    def test_oversized_history_is_dropped_as_a_unit_before_mcp_truncation(self):
        player = {"id": 123, "clubHistory": [{"club": "本队"}]}
        data = {"players": [player]}
        self.assertEqual(json.loads(save_reader.encode(data)), data)
        data["players"].append({"id": 456, "clubHistory": [{"club": "A" * 256000}]})
        self.assertEqual(
            json.loads(save_reader.encode(data)),
            {"players": [{"id": 123}, {"id": 456}]},
        )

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
    def test_watch_unchanged_does_not_copy_and_change_rechecks_before_use(self, client):
        pc = client.return_value
        pc.ps.return_value = "unchanged"
        self.assertIsNone(worker.read_file(pc, "career.fm", "1/2/3", watch=True))
        pc.call.assert_not_called()
        self.assertIn("WaitForChanged", pc.ps.call_args.args[0])
        pc.ps.return_value = "changed"
        pc.call.return_value = [{"text": "Response: skip\r\nStatus Code: 0"}]
        self.assertIsNone(worker.read_file(pc, "career.fm", "1/2/3", watch=True))
        cmd = pc.call.call_args.args[1]["command"]
        self.assertIn("Start-Sleep -Milliseconds 1500", cmd)
        self.assertEqual(cmd.count("$stamp -ne (Get-SaveStamp)"), 2)
        pc.ps.return_value = "unexpected"
        with self.assertRaises(RuntimeError):
            worker.read_file(pc, "career.fm", "1/2/3", watch=True)
        pc.call.assert_called_once()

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
