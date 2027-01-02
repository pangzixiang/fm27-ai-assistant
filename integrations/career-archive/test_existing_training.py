"""An already configured individual plan is evidence for exactly one player and part."""

import copy
import unittest

from dispatch_receipts import (
    existing_individual,
    resolved_timeout,
    steps_match,
    training_choice,
)

TOOL = "propose_training_change"
NATIVE = "propose_squad_or_training_action"
SET = "ApplyIndividualTraining"
CLEAR = "ClearIndividualTraining"


def existing(
    player=1, part="focus", wanted="传球", actual="传球", *, clear=False, **fields
):
    return {
        "stepId": f"step-{player}",
        "kind": CLEAR if clear else SET,
        "status": "Applied",
        "submittedToGame": False,
        "alreadyConfigured": True,
        "readbackUnsupported": False,
        "readbackBefore": actual,
        "readbackAfter": actual,
        "evidence": {
            "requestedPlayerId": player,
            "observedPlayerId": player,
            "boundPlayerId": None,
            "part": part,
            "operation": "individual_clear" if clear else "individual_set",
            "requestedValue": wanted,
            "actualValue": actual,
            **fields,
        },
    }


def receipt(*steps):
    return {
        "ok": True,
        "status": "Applied",
        "receiptSource": "cached",
        "canRecheck": False,
        "steps": list(steps),
        "completedSteps": len(steps),
        "totalSteps": len(steps),
        "firstFailedStep": None,
    }


class ExistingTraining(unittest.TestCase):
    def test_public_and_raw_parameters_resolve_the_same_field(self):
        for args, raw, step in [
            ({"additional_focus": " 传球 "}, {"AdditionalFocus": "传球"}, existing()),
            (
                {"position_role_focus": "Anchor", "phase": "ip"},
                {"positionRoleFocus": "Anchor"},
                existing(1, "role", "Anchor", "ANCHOR"),
            ),
            (
                {"position_role_focus": "ST", "phase": "oop"},
                {"positionRoleFocus": "ST", "phase": "oop"},
                existing(1, "oop", "ST", "ST"),
            ),
            (
                {"part": "oop"},
                {"Part": "oop"},
                existing(1, "oop", "None", "无 (None selected)", clear=True),
            ),
            (
                {"part": "focus"},
                {},
                existing(1, "focus", "None", "None", clear=True),
            ),
            (
                {"intensity_level": 1},
                {"intensityLevel": "1"},
                existing(
                    1,
                    "intensity",
                    "1",
                    "普通强度",
                    intensityCode=1,
                    isIntensityAutomatic=False,
                ),
            ),
        ]:
            public = dict(
                args, target_player_id=1, operation=step["evidence"]["operation"]
            )
            native = {
                "target_player_id": 1,
                "action_kind": step["kind"].lower(),
                "parameters": raw,
            }
            for tool, params in ((TOOL, public), (NATIVE, native)):
                with self.subTest(tool=tool, params=params):
                    self.assertTrue(existing_individual(step, params))
                    self.assertTrue(steps_match(tool, params, receipt(step)))
                    self.assertTrue(resolved_timeout(tool, params, receipt(step)))

    def test_intensity_distinguishes_automatic_from_the_underlying_level(self):
        for value, label in [
            (0, "一半强度"),
            (1, "Normal intensity"),
            (2, "Double intensity"),
            (-1, "Automatic"),
        ]:
            args = {
                "operation": "individual_set",
                "target_player_id": 1,
                "intensity_level": value,
            }
            step = existing(
                1,
                "intensity",
                str(value),
                label,
                intensityCode=max(0, value),
                isIntensityAutomatic=value == -1,
            )
            self.assertTrue(existing_individual(step, args))
            for patch in [
                {"intensityCode": True},
                {"intensityCode": "1"},
                {"isIntensityAutomatic": None},
                {"isIntensityAutomatic": value != -1},
                {"intensityCode": 9 if value == -1 else (value + 1) % 3},
            ]:
                with self.subTest(value=value, patch=patch):
                    bad = dict(step, evidence=step["evidence"] | patch)
                    self.assertFalse(existing_individual(bad, args))
                    self.assertFalse(resolved_timeout(TOOL, args, receipt(bad)))
            legacy = copy.deepcopy(step)
            del (
                legacy["evidence"]["intensityCode"],
                legacy["evidence"]["isIntensityAutomatic"],
            )
            self.assertFalse(existing_individual(legacy, args))
        clear = {
            "operation": "individual_clear",
            "part": "intensity",
            "target_player_id": 1,
        }
        step = existing(
            1,
            "intensity",
            "-1",
            "Automatic",
            clear=True,
            intensityCode=None,
            isIntensityAutomatic=True,
        )
        self.assertTrue(existing_individual(step, clear))
        self.assertFalse(existing_individual(dict(step, kind=SET), clear))

    def test_missing_unverified_or_contradictory_observation_cannot_resolve_timeout(
        self,
    ):
        args = {
            "operation": "individual_set",
            "target_player_id": 1,
            "additional_focus": "传球",
        }
        step = existing()
        for patch in [
            {"submittedToGame": True},
            {"alreadyConfigured": None},
            {"readbackUnsupported": True},
            {"verification": "appliedButUnconfirmed"},
            {"readbackBefore": "停球"},
            {"readbackAfter": "停球"},
            {"nextAction": "get_training"},
            {"evidence": None},
            {"kind": CLEAR},
            *(
                {"evidence": step["evidence"] | change}
                for change in (
                    {"requestedPlayerId": True},
                    {"boundPlayerId": 2},
                    {"observedPlayerId": 0},
                    {"operation": "individual_clear"},
                    {"requestedValue": "停球"},
                    {"part": "role"},
                )
            ),
        ]:
            with self.subTest(patch=patch):
                bad = step | patch
                self.assertFalse(existing_individual(bad, args))
                self.assertFalse(resolved_timeout(TOOL, args, receipt(bad)))

    def test_native_and_public_choices_reject_conflicts(self):
        public = {"operation": "individual_set", "additional_focus": "传球"}
        native = {"action_kind": SET}
        for params in [
            dict(public, part="role"),
            dict(public, intensity_level=1),
            dict(public, phase="oop"),
            {"operation": "individual_set", "intensity_level": True},
            {"operation": "individual_clear", "part": "unknown"},
            dict(native, parameters={"bindingPath": "arbitrary", "value": "传球"}),
            dict(native, parameters={"part": "focus", "Part": "role", "value": "传球"}),
            dict(
                native,
                parameters={"positionRoleFocus": "ST", "phase": "oop", "part": "role"},
            ),
        ]:
            with self.subTest(params=params):
                self.assertEqual((None, None), training_choice(params))

    def test_only_independent_plans_can_continue_past_an_existing_target(self):
        first = {
            "tool": TOOL,
            "arguments": {
                "target_player_ids": [1, 2],
                "operation": "individual_set",
                "additional_focus": "传球",
            },
        }
        last = {
            "tool": NATIVE,
            "arguments": {
                "target_player_id": 3,
                "action_kind": CLEAR,
                "parameters": {"part": "role"},
            },
        }
        batch = {"items": [first, last]}
        submitted = {
            "stepId": "step-2",
            "kind": SET,
            "status": "Applied",
            "submittedToGame": True,
        }
        third = existing(3, "role", "None", "无", clear=True)
        result = receipt(existing(), submitted, third)
        self.assertTrue(steps_match("propose_batch", batch, result))
        self.assertTrue(resolved_timeout("propose_batch", batch, result))
        last["arguments"]["target_player_id"] = 1
        third["evidence"].update(requestedPlayerId=1, observedPlayerId=1)
        self.assertFalse(steps_match("propose_batch", batch, result))
        batch["items"][-1] = {
            "tool": "propose_tactic_change",
            "arguments": {"operation": "set_mentality"},
        }
        result["steps"][-1] = dict(
            submitted, stepId="tactic", kind="SetTacticMentality"
        )
        self.assertFalse(steps_match("propose_batch", batch, result))
