import tempfile
import unittest
from pathlib import Path

import goals
from archive import connect, initialize
from reference.views import render


class GoalsTest(unittest.TestCase):
    def setUp(self):
        temp = self.enterContext(tempfile.TemporaryDirectory())
        self.root = Path(temp)
        self.file = self.root / "GOALS.md"
        self.file.write_text("原目标\n")
        self.database = self.root / "test.sqlite"
        initialize(self.database)
        with connect(self.database) as db:
            goals.sync(db, self.root)

    def edit(self, content):
        with connect(self.database) as db:
            goals.submit(db, goals.revision("原目标\n"), content)

    def test_edit_and_restart(self):
        self.edit("新目标\r\n")
        self.edit("新目标\n")
        with connect(self.database) as db:
            self.assertEqual(
                db.execute("select count(*) from goal_edits").fetchone()[0], 1
            )
            self.assertIn("正在同步", render(db, {"view": "goals"}))
            goals.sync(db, self.root)
        self.assertEqual(self.file.read_text(), "新目标\n")
        with connect(self.database) as db:
            goals.sync(db, self.root)
            self.assertEqual(goals.recent(db)["status"], "applied")
            self.assertIn("已写入", render(db, {"view": "goals"}))
        with self.assertRaises(RuntimeError):
            self.edit("过期页面提交")

    def test_concurrent_file_edit_preserves_draft(self):
        self.edit("玩家编辑<script>")
        self.file.write_text("Hermes 刚刚换队\n")
        with connect(self.database) as db:
            goals.sync(db, self.root)
            self.assertEqual(goals.recent(db)["status"], "conflict")
            page = render(db, {"view": "goals"})
            self.assertIn("玩家编辑&lt;script&gt;", page)
            self.assertIn("Hermes 刚刚换队", page)
        self.assertEqual(self.file.read_text(), "Hermes 刚刚换队\n")

    def test_noop_and_validation(self):
        self.edit("原目标\r\n")
        with connect(self.database) as db:
            self.assertIsNone(goals.recent(db))
        with self.assertRaises(ValueError):
            self.edit("   ")
