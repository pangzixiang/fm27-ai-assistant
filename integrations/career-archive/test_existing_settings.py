"""A no-click receipt proves one existing setting, never a dependent change."""

import unittest
from typing import NamedTuple

from dispatch_receipts import resolved_timeout, steps_match


class Setting(NamedTuple):
    tool: str
    kind: str
    args: dict
    display: str
    proof: dict

    def step(self, **changes):
        return {
            "stepId": "a1",
            "kind": self.kind,
            "status": "Applied",
            "submittedToGame": False,
            "alreadyConfigured": True,
            "readbackUnsupported": False,
            "readbackBefore": self.display,
            "readbackAfter": self.display,
            "evidence": self.proof,
            **changes,
        }

    def variant(self, args, proof, display=None):
        return self._replace(
            args=self.args | args,
            proof=self.proof | proof,
            display=display or self.display,
        )


TRAINING = "propose_training_change"
PIECES = "propose_set_pieces_and_roles"
NATIVE = "propose_squad_or_training_action"
ROLE = Setting(
    "propose_tactic_change",
    "ApplyPreMatchRole",
    {"operation": "set_role", "slot_index": 6, "player_id": 17, "role": "Anchor"},
    "防守中场",
    {
        "slotIndex": 6,
        "observedPlayerId": 17,
        "phase": "ip",
        "role": "Anchor",
        "requestedMask": "16",
        "observedMask": "16",
        "roleName": "防守中场",
    },
)
SESSION = Setting(
    TRAINING,
    "ApplyTeamTrainingSession",
    {
        "operation": "team_session",
        "date": "2036-02-29",
        "slot_index": 1,
        "session_name": "Recovery",
    },
    "Recovery",
    {"date": "2036-02-29", "slotIndex": 1, "sessionName": "Recovery"},
)
INTENSITY = Setting(
    TRAINING,
    "ApplyTeamTrainingIntensity",
    {"operation": "team_intensity", "condition_band": 4, "level": 2},
    "普通强度",
    {"conditionBand": 4, "level": 2, "displayName": "普通强度"},
)
DUTY = Setting(
    "propose_club_management",
    "ManageStaffResponsibility",
    {"section": "responsibility", "duty": "Media", "assignee": "human"},
    "Media: human",
    {"duty": "Media", "human": True, "clean": True},
)
LISTING = Setting(
    "propose_transfer_action",
    "ManagePlayerTransferStatus",
    {
        "section": "player_status",
        "operation": "transfer_list",
        "player_id": 17,
        "player_name": "Mina Ray",
    },
    "transfer_list",
    {
        "operation": "transfer_list",
        "observedPlayerId": 17,
        "observedPlayerName": "Mina Ray",
        "listed": True,
    },
)
TAKERS = Setting(
    PIECES,
    "ManageSetPieceTakers",
    {
        "section": "takers",
        "operation": "move",
        "kind": "corner",
        "side": "left",
        "player": "17",
        "to_order": 1,
    },
    "1. Mina Ray, 2. Jo Dunn",
    {
        "operation": "move",
        "kind": "corner",
        "side": "left",
        "player": "17",
        "fromOrder": None,
        "toOrder": 1,
        "observedOrder": 1,
        "observedPlayerId": 17,
        "observedPlayerName": "Mina Ray",
    },
)
PENALTIES = Setting(
    PIECES,
    "ManagePenalties",
    {
        "section": "penalties",
        "operation": "set_rule",
        "rule": "change_if_missed",
        "enabled": False,
    },
    "change_if_missed=off",
    {
        "operation": "set_rule",
        "rule": "change_if_missed",
        "enabled": False,
        "observedEnabled": False,
    },
)
COACH = Setting(
    TRAINING,
    "ManageCoachAssignments",
    {
        "operation": "coach",
        "sub_operation": "assign",
        "coach": "Mina Ray",
        "area": "fitness",
    },
    "Mina Ray / fitness: assigned",
    {
        "operation": "assign",
        "coach": "Mina Ray",
        "area": "fitness",
        "observedCoach": "Mina Ray",
        "observedArea": "fitness",
        "observedAssigned": True,
    },
)

# One independent change and one conflicting change for each native control.
PLANS = [
    (ROLE, {"phase": "oop"}, {"role": "Half Back", "phase": "ip"}),
    (SESSION, {"date": "2036-03-01"}, {"session_name": "Rest"}),
    (INTENSITY, {"condition_band": 0}, {"level": 1}),
    (DUTY, {"duty": "Scouting"}, {"duty": "media", "assignee": "delegate"}),
    (LISTING, {"player_id": 18, "player_name": "Jo Dunn"}, {"operation": "loan_list"}),
    (TAKERS, {"side": "right"}, {"player": "19", "to_order": 2}),
    (PENALTIES, {"rule": "allow_two_goals"}, {"enabled": True}),
    (COACH, {"area": "gk"}, {"coach": "Ray", "sub_operation": "unassign"}),
]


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


def batch(first, second, **changes):
    items = [{"tool": s.tool, "arguments": s.args} for s in (first, second)]
    done = {
        "stepId": "b2",
        "kind": second.kind,
        "status": "Applied",
        "submittedToGame": True,
    }
    return "propose_batch", {"items": items}, receipt(first.step(**changes), done)


class ExistingSettings(unittest.TestCase):
    def check(self, tool, args, reply, expected=True):
        for predicate in (steps_match, resolved_timeout):
            with self.subTest(check=predicate.__name__):
                self.assertEqual(predicate(tool, args, reply), expected)

    def test_independent_controls_may_continue_after_no_click(self):
        for setting, independent, conflict in PLANS:
            with self.subTest(kind=setting.kind):
                self.check(setting.tool, setting.args, receipt(setting.step()))
                self.check(*batch(setting, setting.variant(independent, {})))
                for patch in ({}, conflict):
                    self.check(*batch(setting, setting.variant(patch, {})), False)
                other = ROLE if setting is not ROLE else SESSION
                self.check(*batch(setting, other), False)

    def test_native_registry_arguments_and_aliases(self):
        for setting, raw in [
            (ROLE, {"SlotIndex": "6", "value": "Anchor"}),
            (
                SESSION,
                {"date": "2036-02-29", "slotIndex": "1", "sessionName": "Recovery"},
            ),
            (INTENSITY, {"conditionBand": "4", "level": "2"}),
        ]:
            native = {"action_kind": setting.kind.lower(), "parameters": raw}
            if setting is ROLE:
                native["target_player_id"] = 17
            with self.subTest(kind=setting.kind):
                self.check(NATIVE, native, receipt(setting.step()))
                alias = setting._replace(tool=NATIVE, args=native)
                self.check(*batch(setting, alias), False)
                for key in ("bindingPath", next(iter(raw)).upper()):
                    bad = dict(native, parameters=dict(raw, **{key: "override"}))
                    self.check(NATIVE, bad, receipt(setting.step()), False)
        for setting, tool in [
            (DUTY, "propose_staff_responsibility"),
            (LISTING, "propose_player_transfer_status"),
            (TAKERS, "propose_set_piece_takers_change"),
            (PENALTIES, "propose_penalties_change"),
            (COACH, "propose_coach_assignments_change"),
        ]:
            args = dict(setting.args)
            args.pop("section", None)
            if setting is COACH:
                args["operation"] = args.pop("sub_operation")
            if setting is LISTING:
                args["expected_current"] = args.pop("player_name")
            with self.subTest(tool=tool):
                self.check(tool, args, receipt(setting.step()))
                alias = setting._replace(tool=tool, args=args)
                self.check(*batch(setting, alias), False)

    def test_each_field_is_required_and_typed_before_continuing(self):
        for setting, independent, _ in PLANS:
            second = setting.variant(independent, {})
            for key, value in setting.proof.items():
                missing = dict(setting.proof)
                del missing[key]
                wrong = {
                    str: "",
                    int: str(value),
                    bool: int(bool(value)),
                    type(None): 2,
                }[type(value)]
                for proof in (missing, setting.proof | {key: wrong}):
                    with self.subTest(
                        kind=setting.kind, field=key, missing=key not in proof
                    ):
                        self.check(*batch(setting, second, evidence=proof), False)

    def test_only_original_passive_native_readbacks_can_continue(self):
        for setting, independent, _ in PLANS:
            second = setting.variant(independent, {})
            for patch in [
                {"submittedToGame": True},
                {"alreadyConfigured": False},
                {"readbackUnsupported": True},
                {"verification": "notApplied"},
                {"flowStateNeedsRefresh": True},
                {"stopReason": "Stopped"},
                {"journalReplay": True},
                {"nextAction": "check_proposal"},
                {"initialEvidence": setting.proof},
                {"readbackBefore": "other"},
                {"readbackAfter": "other"},
                {"stepId": "b2"},
                {"evidence": None},
            ]:
                with self.subTest(kind=setting.kind, patch=next(iter(patch))):
                    self.check(*batch(setting, second, **patch), False)

    def test_timeout_requires_complete_non_journal_receipt(self):
        for setting, _, _ in PLANS:
            reply = receipt(setting.step())
            for source in ("execution", "cached", "recheck"):
                with self.subTest(kind=setting.kind, source=source):
                    self.check(
                        setting.tool, setting.args, dict(reply, receiptSource=source)
                    )
            for patch in [
                {"receiptSource": "journal"},
                {"receiptSource": None},
                {"canRecheck": True},
                {"journalReplay": True},
                {"ok": False},
                {"firstFailedStep": 1},
                {"completedSteps": 0},
                {"totalSteps": 2},
                {"status": "PartialStopped"},
            ]:
                with self.subTest(kind=setting.kind, patch=patch):
                    self.assertFalse(
                        resolved_timeout(setting.tool, setting.args, reply | patch)
                    )
            # A historical terminal step without evidence may be read but cannot resolve lost delivery.
            legacy = setting.step()
            del legacy["alreadyConfigured"], legacy["evidence"]
            for key in (None, "kind"):
                if key:
                    del legacy[key]
                self.assertTrue(
                    steps_match(setting.tool, setting.args, receipt(legacy))
                )
                self.assertFalse(
                    resolved_timeout(setting.tool, setting.args, receipt(legacy))
                )

    def test_tactic_batch_can_prove_both_phases_for_one_slot(self):
        other = ROLE.variant({"phase": "oop"}, {"phase": "oop"})
        args = {"operation": "batch", "changes": [ROLE.args, other.args]}
        reply = receipt(ROLE.step(), other.step(stepId="b2", verification="applied"))
        self.check(ROLE.tool, args, reply)
        self.check(ROLE.tool, dict(args, changes=[other.args, ROLE.args]), reply, False)
        for mask, valid in [
            ("0", False),
            (16, False),
            (str(2**64), False),
            (str(2**64 - 1), True),
        ]:
            proof = dict(ROLE.proof, requestedMask=mask, observedMask=mask)
            with self.subTest(mask=mask):
                self.check(
                    ROLE.tool, ROLE.args, receipt(ROLE.step(evidence=proof)), valid
                )

    def test_localized_role_requires_matching_native_masks_and_both_labels(self):
        role = ROLE.variant(
            {"role": "Centre Back"},
            {"role": "Centre Back", "roleName": "中后卫"},
            "中后卫",
        )
        for before in ("Centre Back", "中后卫"):
            proof = dict(role.proof, beforeRoleName=before, beforeMask="16")
            step = role.step(readbackBefore=before, evidence=proof)
            with self.subTest(before=before):
                self.check(role.tool, role.args, receipt(step))
                self.check(
                    *batch(
                        role,
                        ROLE.variant({"phase": "oop"}, {}),
                        readbackBefore=before,
                        evidence=proof,
                    )
                )
                # A legacy role without either field still requires identical labels.
                self.check(
                    role.tool,
                    role.args,
                    receipt(dict(step, evidence=role.proof)),
                    before == role.display,
                )
            for invalid in (
                dict(proof, beforeRoleName="Anchor"),
                dict(proof, roleName="Anchor"),
                dict(proof, beforeMask="8"),
                dict(proof, beforeMask=16),
                dict(proof, requestedMask="8"),
                dict(proof, observedMask="8"),
                *(
                    {k: v for k, v in proof.items() if k != missing}
                    for missing in ("beforeMask", "beforeRoleName")
                ),
            ):
                with self.subTest(before=before, proof=invalid):
                    self.check(
                        role.tool,
                        role.args,
                        receipt(dict(step, evidence=invalid)),
                        False,
                    )
        for before in ("  ", None):
            proof = dict(role.proof, beforeRoleName=before, beforeMask="16")
            self.check(
                role.tool,
                role.args,
                receipt(role.step(readbackBefore=before, evidence=proof)),
                False,
            )
        # Role-specific evidence cannot relax the rule for a different control.
        proof = dict(
            SESSION.proof,
            beforeRoleName="恢复",
            beforeMask="16",
            requestedMask="16",
            observedMask="16",
        )
        self.check(
            SESSION.tool,
            SESSION.args,
            receipt(SESSION.step(readbackBefore="恢复", evidence=proof)),
            False,
        )

    def test_reverse_and_alternative_settings(self):
        for setting in [
            ROLE.variant({"slot_index": 0}, {"slotIndex": 0}),
            SESSION.variant(
                {"slot_index": 0, "session_name": "recovery"}, {"slotIndex": 0}
            ),
            INTENSITY.variant(
                {"condition_band": 0, "level": 0},
                {"conditionBand": 0, "level": 0, "displayName": "休息"},
                "休息",
            ),
            DUTY.variant(
                {"assignee": "delegate"}, {"human": False}, "Media: delegate Staff"
            ),
            LISTING.variant(
                {"operation": "loan_list", "expected_current": "mina ray"},
                {"operation": "loan_list"},
                "loan_list",
            ),
            TAKERS.variant({"player": "Mina Ray"}, {"player": "Mina Ray"}),
            COACH.variant(
                {"sub_operation": "unassign"},
                {"operation": "unassign", "observedAssigned": False},
                "Mina Ray / fitness: unassigned",
            ),
        ]:
            with self.subTest(args=setting.args):
                self.check(setting.tool, setting.args, receipt(setting.step()))
        for rule in ("allow_two_goals", "change_already_taken", "change_if_missed"):
            on = PENALTIES.variant(
                {"rule": rule, "enabled": True},
                {"rule": rule, "enabled": True, "observedEnabled": True},
                f"{rule}=on",
            )
            self.check(on.tool, on.args, receipt(on.step()))

    def test_from_order_binds_the_named_source_and_cannot_move_it(self):
        for kind in ("corner", "freekick", "wide", "deep", "throw"):
            source = TAKERS.variant(
                {"kind": kind, "from_order": 1},
                {"kind": kind, "player": "Mina Ray", "fromOrder": 1},
            )
            unnamed = dict(source.args)
            del unnamed["player"]
            with self.subTest(kind=kind):
                self.check(source.tool, source.args, receipt(source.step()))
                self.check(source.tool, unnamed, receipt(source.step()))
                self.check(
                    source.tool,
                    dict(unnamed, player="19"),
                    receipt(source.step()),
                    False,
                )
                moved = source.variant({"from_order": 2}, {"fromOrder": 2})
                self.check(moved.tool, moved.args, receipt(moved.step()), False)

    def test_penalty_order_is_terminal_only_and_requires_actual_taker(self):
        order = Setting(
            PIECES,
            "ManagePenalties",
            {
                "section": "penalties",
                "operation": "move",
                "player": "17",
                "to_order": 1,
            },
            "1. Mina Ray, 2. Jo Dunn",
            {
                "operation": "move",
                "player": "17",
                "fromOrder": None,
                "toOrder": 1,
                "observedOrder": 1,
                "observedPlayerId": 17,
                "observedPlayerName": "Mina Ray",
            },
        )
        self.assertTrue(steps_match(PIECES, order.args, receipt(order.step())))
        self.assertFalse(resolved_timeout(PIECES, order.args, receipt(order.step())))
        raw = {k: v for k, v in order.args.items() if k != "section"}
        self.assertTrue(
            steps_match("propose_penalties_change", raw, receipt(order.step()))
        )
        self.check(*batch(order, PENALTIES), False)
        self.check(*batch(PENALTIES, order), False)
        legacy = order.step()
        del legacy["alreadyConfigured"], legacy["evidence"]
        self.assertTrue(steps_match(PIECES, order.args, receipt(legacy)))
        self.assertFalse(resolved_timeout(PIECES, order.args, receipt(legacy)))
        for patch in (
            {"alreadyConfigured": None},
            {"evidence": None},
            {"readbackBefore": "1. Jo Dunn", "readbackAfter": "1. Jo Dunn"},
            *(
                {"evidence": order.proof | change}
                for change in (
                    {"operation": "add"},
                    {"player": "Mina Ray"},
                    {"toOrder": 2},
                    {"fromOrder": 2},
                    {"observedOrder": 9},
                    {"observedPlayerId": 999},
                    {"observedPlayerName": "Jo Dunn"},
                    {"observedPlayerId": True},
                )
            ),
        ):
            with self.subTest(patch=patch):
                self.check(PIECES, order.args, receipt(order.step(**patch)), False)
        self.check(
            PIECES, dict(order.args, to_order=True), receipt(order.step()), False
        )
        bound = order.variant(
            {"from_order": 1, "player": "Mina Ray"},
            {"fromOrder": 1, "player": "Mina Ray"},
        )
        self.assertTrue(steps_match(PIECES, bound.args, receipt(bound.step())))
        self.check(PIECES, dict(bound.args, player=None), receipt(bound.step()), False)

    def test_malformed_native_coach_request_cannot_fall_back_to_public_operation(self):
        args = {"coach": "Mina Ray", "area": "fitness", "sub_operation": "assign"}
        for action in (args, dict(args, operation="unassign")):
            with self.subTest(action=action):
                self.check(
                    "propose_coach_assignments_change",
                    action,
                    receipt(COACH.step()),
                    False,
                )

    def test_display_must_not_contradict_the_observed_control(self):
        for setting, display in (
            (PENALTIES, "change_if_missed=on"),
            (DUTY, "Media: delegate Staff"),
            (DUTY, "Scouting: human"),
            (COACH, "Mina Ray / fitness: unassigned"),
            (TAKERS, "1. Jo Dunn, 2. Mina Ray"),
        ):
            with self.subTest(kind=setting.kind):
                self.check(
                    setting.tool,
                    setting.args,
                    receipt(
                        setting.step(readbackBefore=display, readbackAfter=display)
                    ),
                    False,
                )
        delegate = DUTY.variant(
            {"assignee": "delegate"}, {"human": False}, "Media: delegate "
        )
        self.check(delegate.tool, delegate.args, receipt(delegate.step()))
        spelled_id = TAKERS.variant({"player": "017"}, {"player": "017"})
        self.check(spelled_id.tool, spelled_id.args, receipt(spelled_id.step()))

    def test_consistent_but_impossible_requests_cannot_settle_a_timeout(self):
        for setting in [
            ROLE.variant({"slot_index": 11}, {"slotIndex": 11}),
            ROLE.variant({"player_id": 0}, {"observedPlayerId": 0}),
            SESSION.variant({"slot_index": 3}, {"slotIndex": 3}),
            SESSION.variant({"date": "2035-02-29"}, {"date": "2035-02-29"}),
            INTENSITY.variant({"condition_band": 5}, {"conditionBand": 5}),
            INTENSITY.variant({"level": 4}, {"level": 4}),
            DUTY.variant({"assignee": "unknown"}, {"human": False}),
            LISTING.variant(
                {"operation": "release_free"},
                {"operation": "release_free"},
                "release_free",
            ),
            LISTING.variant({"asking_price": 1000}, {}),
            LISTING.variant({"expected_current": "Jo Dunn"}, {}),
            TAKERS.variant({"to_order": 21}, {"observedOrder": 21, "toOrder": 21}),
            TAKERS.variant({"side": "both"}, {"side": "both"}),
            TAKERS.variant({"operation": "add"}, {"operation": "add"}),
            PENALTIES.variant({"enabled": 0}, {"enabled": 0, "observedEnabled": 0}),
            PENALTIES.variant({"rule": "unknown"}, {"rule": "unknown"}),
            COACH.variant(
                {"area": "unknown"}, {"area": "unknown", "observedArea": "unknown"}
            ),
        ]:
            with self.subTest(args=setting.args):
                self.check(setting.tool, setting.args, receipt(setting.step()), False)

    def test_substituting_a_different_player_control_or_value_is_not_proof(self):
        for setting, patch in [
            (ROLE, {"observedPlayerId": 18}),
            (ROLE, {"observedMask": "8"}),
            (ROLE, {"phase": "oop"}),
            (SESSION, {"date": "2036-03-01"}),
            (SESSION, {"slotIndex": 2}),
            (INTENSITY, {"level": 3}),
            (INTENSITY, {"conditionBand": 1}),
            (DUTY, {"human": False}),
            (DUTY, {"clean": False}),
            (DUTY, {"duty": "Scouting"}),
            (LISTING, {"listed": False}),
            (LISTING, {"observedPlayerId": 19}),
            (LISTING, {"observedPlayerName": "Jo Dunn"}),
            (TAKERS, {"observedOrder": 2}),
            (TAKERS, {"observedPlayerId": 19}),
            (TAKERS, {"kind": "deep"}),
            (PENALTIES, {"observedEnabled": True}),
            (PENALTIES, {"rule": "allow_two_goals"}),
            (COACH, {"observedCoach": "Ray"}),
            (COACH, {"observedArea": "gk"}),
            (COACH, {"observedAssigned": False}),
        ]:
            with self.subTest(kind=setting.kind, patch=patch):
                changed = setting.step(evidence=setting.proof | patch)
                self.check(setting.tool, setting.args, receipt(changed), False)

    def test_other_coach_areas_are_independent_for_the_same_coach(self):
        for area in (
            "att_tact",
            "att_tech",
            "def_tact",
            "def_tech",
            "poss_tact",
            "poss_tech",
            "gk",
            "set_pieces",
        ):
            other = COACH.variant(
                {"area": area},
                {"area": area, "observedArea": area},
                f"Mina Ray / {area}: assigned",
            )
            with self.subTest(area=area):
                self.check(*batch(other, COACH))

    def test_alias_collisions_are_not_independent(self):
        for name, independent in [
            ("Mina Ray Jr", False),
            ("mina ray", False),
            ("Jo Dunn", True),
        ]:
            self.check(*batch(COACH, COACH.variant({"coach": name}, {})), independent)
        for setting, other, _ in PLANS:
            second = setting.variant(other, {})
            key = next(iter(setting.proof))
            duplicate = setting.proof | {key.upper(): "conflict"}
            with self.subTest(kind=setting.kind):
                self.check(*batch(setting, second, evidence=duplicate), False)
                self.check(*batch(setting, second, stepId="B2"), False)

    def test_penalty_order_and_captains_cannot_resolve_timeouts(self):
        order = Setting(
            PIECES,
            "ManagePenalties",
            {
                "section": "penalties",
                "operation": "move",
                "player": "17",
                "to_order": 1,
            },
            TAKERS.display,
            {k: v for k, v in TAKERS.proof.items() if k not in ("kind", "side")},
        )
        self.check(*batch(order, PENALTIES), False)
        self.assertFalse(
            resolved_timeout(order.tool, order.args, receipt(order.step()))
        )
        for op in ("set_captain", "set_vice_captain"):
            captain = Setting(
                PIECES,
                "ManageCaptains",
                {"section": "captains", "operation": op, "player": "17"},
                "Mina Ray",
                {
                    "operation": op,
                    "player": "17",
                    "observedPlayerId": 17,
                    "observedPlayerName": "Mina Ray",
                },
            )
            self.assertFalse(
                resolved_timeout(captain.tool, captain.args, receipt(captain.step()))
            )
            self.check(*batch(captain, PENALTIES), False)
            self.assertTrue(
                steps_match(captain.tool, captain.args, receipt(captain.step()))
            )
            for player, valid in [
                ("18", False),
                ("已选 Mina·Ray（队长）", True),
                ("Mina", False),
            ]:
                named = captain.variant({"player": player}, {"player": player})
                self.assertEqual(
                    steps_match(named.tool, named.args, receipt(named.step())), valid
                )
                self.assertFalse(
                    resolved_timeout(named.tool, named.args, receipt(named.step()))
                )
            for wrong in [
                {"operation": "move"},
                {"observedPlayerId": 19},
                {"observedPlayerName": "Jo"},
            ]:
                bad = captain.variant({}, wrong)
                self.assertFalse(
                    steps_match(captain.tool, captain.args, receipt(bad.step()))
                )
