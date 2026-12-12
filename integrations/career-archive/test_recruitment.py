import json
import sqlite3
import sys
import tempfile
import unittest
from pathlib import Path

import recruitment
from reference.views import depth_page, targets_page

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "skills/fm27-squad-planning/scripts"))
from assess import assess, assign


class PlanningTests(unittest.TestCase):
    def test_shared_fullback_and_conditional_academy_cover(self):
        seats = [{"eligible": [str(i)]} for i in range(8)]
        roles = seats + [{"eligible": ["left"]}, {"eligible": ["dm", "left"]}, {"eligible": ["left", "dm"]}]
        self.assertEqual(len(assign(roles)), 10)
        roles[-1]["eligible"].append("academy")
        self.assertEqual(len(assign(roles)), 11)
        self.assertEqual(len(assign(roles, "academy")), 10)

    def test_augmenting_path_and_shared_free(self):
        roles = [{"eligible": choices} for choices in [["a","b"], ["b","c"], ["c","d"]]]
        self.assertEqual(len(assign(roles, "a")), 3)

    def test_scoped_report_import_and_render(self):
        roles = [dict(eligible=[str(i)], position=str(i), ip="role", oop="role") for i in range(11)]
        plan = dict(name="A", ip="4-3-3", oop="4-4-2", source="游戏", roles=roles)
        report = dict(club="队", branch="live", day="2030-01-05", coverage="已覆盖",
                      people={str(i):dict(name="名字",evidence="档案") for i in range(11)},
                      plans=[plan], needs=[])
        with self.assertRaises(ValueError):
            assess(dict(report, plans=[plan,plan]))
        report = dict(assess(report), career_root="root")
        with tempfile.TemporaryDirectory() as folder, sqlite3.connect(":memory:") as db:
            db.execute("CREATE TABLE meta(name PRIMARY KEY,value)")
            root=Path(folder)
            path=root/"reports/recruitment/live"
            path.mkdir(parents=True)
            (path/"2030-01-05.json").write_text(json.dumps(report))
            (path/"2030-01-06.json").write_text("{")
            state=dict(save_branch_key="live", club="队", game_date="2030-01-06")
            recruitment.sync(db, root, state)
            self.assertIn("11/11",depth_page(db))
            self.assertIn("未列出",targets_page(db))
            for change in [dict(game_date="2030-01-04"),dict(save_branch_key="other"),dict(club="别队")]:
                recruitment.sync(db,root,dict(state,**change))
                self.assertIsNone(recruitment.current(db))
            recruitment.sync(db,root,dict(state,club="Unemployed",save_branch_key_previous="live",last_club="队"))
            self.assertIn("历史评估",depth_page(db))
            for root_key, expected in [("root",True),("another",False)]:
                recruitment.sync(db,root,dict(state,club="Unemployed",last_club="队",root_save_branch_key=root_key))
                self.assertEqual(bool(recruitment.current(db)), expected)
