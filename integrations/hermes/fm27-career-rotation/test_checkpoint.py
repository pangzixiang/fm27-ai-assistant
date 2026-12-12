import json
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory

from handler import INBOX, read_checkpoint


class CheckpointPathTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        root = Path(tmp.name)
        self.home = root / "profiles" / "fm27"
        self.project = root / "workspace" / "lyon"
        self.other = root / "workspace" / "other"
        self.profile_dir = self.home / INBOX
        self.project_dir = self.project / INBOX
        for directory in (self.profile_dir, self.project_dir, self.other):
            directory.mkdir(parents=True)
        self.token = "a18ace7f-7d23-42a0-826a-044cd413f239"
        self.filename = self.token + ".json"
        self.record = {
            "project": str(self.project),
            "save_branch_key": "lyon",
            "game_date": "2030-08-03",
            "boundary": "week:2030-08-03",
            "objective": "继续",
        }
        self.previous = {"project": str(self.project), "save_branch_key": "lyon"}
        self.write(self.project / "STATE.json", self.record)
        self.write(self.other / "STATE.json", self.record)

    def write(self, path, data):
        path.write_text(json.dumps(data))

    def read(self):
        return read_checkpoint(self.home, self.token, self.previous)

    def test_uses_exact_project_file_when_profile_file_missing(self):
        path = self.project_dir / self.filename
        self.write(path, self.record)
        self.assertEqual(self.read()[0], path)
        with self.assertRaises(ValueError):
            read_checkpoint(self.home, self.token)

    def test_profile_file_has_priority_even_when_invalid(self):
        self.write(self.project_dir / self.filename, self.record)
        path = self.profile_dir / self.filename
        self.write(path, self.record)
        self.assertEqual(self.read()[0], path)
        self.write(path, dict(self.record, game_date="2030-08-04"))
        with self.assertRaisesRegex(ValueError, "project state changed"):
            self.read()

    def test_fallback_matches_preceding_project_and_branch(self):
        for change in ({"project": str(self.other)}, {"save_branch_key": "other"}):
            with self.subTest(change=change):
                self.write(self.project_dir / self.filename, dict(self.record, **change))
                with self.assertRaisesRegex(ValueError, "does not match"):
                    self.read()

    def test_fallback_rejects_blocked_or_stale_state(self):
        self.write(self.project_dir / self.filename, self.record)
        for change in ({"blocker": "pending"}, {"game_date": "2030-08-04"}):
            with self.subTest(change=change):
                self.write(self.project / "STATE.json", dict(self.record, **change))
                with self.assertRaises(ValueError):
                    self.read()

    def test_rejects_redirected_project_inbox(self):
        self.project_dir.rmdir()
        self.project_dir.symlink_to(self.other, target_is_directory=True)
        self.write(self.other / self.filename, self.record)
        with self.assertRaisesRegex(ValueError, "symlink"):
            self.read()
