import json
import runpy
import tempfile
import unittest
from pathlib import Path


review = runpy.run_path(
    str(
        Path(__file__).resolve().parents[2]
        / "skills/fm27-career-project/scripts/review.py"
    )
)


class RecruitmentReviewTest(unittest.TestCase):
    def test_follow_up_is_scoped_read_only_and_does_not_replay_text(self):
        state = {
            "club": "主队",
            "game_date": "2033-05-29",
            "save_branch_key": "live",
            "open_items": [
                "下场比赛",
                "夏窗补强，另有合同等球员答复",
                "[引援 2033-05-27] WBR 查考察回执",
                "[引援 2033-05-29] DC 跟进",
                "[引援 2033-06-16] ST",
                "[引援 2033-06-01] DC",
                "[引援 2033-06-01] WBR",
                "[引援 2033-02-30] 待核",
                None,
            ],
        }
        snapshot = {
            "club": "主队",
            "branch": "live",
            "day": "2033-05-29",
            "review": {"guidance": [], "market": []},
        }
        with tempfile.TemporaryDirectory() as temp:
            root = Path(temp)
            (root / "STATE.json").write_text(json.dumps(state))
            (root / "COACHING.json").write_text(
                json.dumps({"generatedBy": "fm27-career-archive", "snapshot": snapshot})
            )
            before = {p: p.read_bytes() for p in root.iterdir()}
            a = review["read"](root, "live", "主队", "2033-05-29")
            info = review["select"](a, None, None)["recruitmentReview"]
            self.assertEqual(info["due"], [3, 4])
            self.assertEqual(info["undated"], [2, 8])
            self.assertEqual(info["nextDay"], "2033-06-01")
            self.assertEqual(info["nextItems"], [6, 7])
            self.assertNotIn("考察回执", str(info))
            self.assertEqual(review["select"](a, "market", None), [])
            for args in [
                ("other", "主队", "2033-05-29"),
                ("live", "另队", "2033-05-29"),
                ("live", "主队", "2033-05-28"),
            ]:
                with self.assertRaises(ValueError):
                    review["read"](root, *args)
            self.assertEqual(before, {p: p.read_bytes() for p in root.iterdir()})

    def test_empty_closed_and_legacy_entries(self):
        check = review["recruitment_review"]
        state = {"game_date": "2033-05-29"}
        for items in [None, [], ["训练", "赛后复核"], "待办"]:
            self.assertIsNone(check(dict(state, open_items=items)))
        state["open_items"] = ["冬窗计划", "主力中锋考虑退役"]
        self.assertEqual(check(state)["undated"], [1, 2])
        self.assertIsNone(check(dict(state, club="Unemployed")))
