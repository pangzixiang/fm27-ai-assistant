"""Check native proofs of settings that already matched before the first click."""

import re
from datetime import date

ROLE = "ApplyPreMatchRole"
SESSION = "ApplyTeamTrainingSession"
INTENSITY = "ApplyTeamTrainingIntensity"
DUTY = "ManageStaffResponsibility"
LISTING = "ManagePlayerTransferStatus"
TAKERS = "ManageSetPieceTakers"
PENALTIES = "ManagePenalties"
COACH = "ManageCoachAssignments"
CAPTAINS = "ManageCaptains"
SETTINGS = (CAPTAINS, ROLE, SESSION, INTENSITY, DUTY, LISTING, TAKERS, PENALTIES, COACH)
AREAS = (
    "att_tact",
    "att_tech",
    "def_tact",
    "def_tech",
    "poss_tact",
    "poss_tech",
    "gk",
    "fitness",
    "set_pieces",
)


def text(value):
    return value.strip().lower() if isinstance(value, str) else ""


def number(value, low, high):
    return type(value) is int and low <= value <= high


def native_arguments(args):
    """The consolidated tools use public argument names, older batches can carry native names."""
    if "action_kind" not in args:
        return args
    raw = args.get("parameters")
    if not isinstance(raw, dict):
        return {}
    p = {key.lower(): val for key, val in raw.items()}
    if len(p) != len(raw) or "bindingpath" in p:
        return {}

    def integer(key):
        v = p.get(key)
        return (
            int(v)
            if isinstance(v, str) and re.fullmatch(r"\+?[0-9]{1,10}", v.strip())
            else v
        )

    return {
        "slot_index": integer("slotindex"),
        "phase": p.get("phase", "ip"),
        "player_id": args.get("target_player_id"),
        "role": p.get("role", p.get("value")),
        "date": p.get("date"),
        "session_name": p.get("sessionname"),
        "condition_band": integer("conditionband"),
        "level": integer("level"),
    }


def coach_operation(args):
    operation = args.get("operation")
    if operation == "coach":
        return args.get("sub_operation")
    return operation if "sub_operation" not in args else None


def control(kind, args):
    """A change may affect a whole list even when it names only one player."""
    a = native_arguments(args)
    op = a.get("operation")
    player = a.get("player_id")
    slot = a.get("slot_index")
    if kind == ROLE:
        phase = a.get("phase", "ip")
        if (
            number(slot, 0, 10)
            and number(player, 1, 2147483647)
            and phase in ("ip", "oop")
            and text(a.get("role"))
        ):
            return slot, phase
    if kind == SESSION and number(slot, 0, 2) and text(a.get("session_name")):
        day = a.get("date")
        try:
            if date.fromisoformat(day).isoformat() == day:
                return day, slot
        except (TypeError, ValueError):
            return None
    if (
        kind == INTENSITY
        and number(a.get("condition_band"), 0, 4)
        and number(a.get("level"), 0, 3)
    ):
        return a["condition_band"]
    if kind == DUTY and text(a.get("assignee")) in ("human", "delegate"):
        return text(a.get("duty")) or None
    if (
        kind == LISTING
        and number(player, 1, 2147483647)
        and op in ("transfer_list", "loan_list")
        and "asking_price" not in a
    ):
        return player
    if (
        kind == PENALTIES
        and op == "set_rule"
        and type(a.get("enabled")) is bool
        and a.get("rule")
        in (
            "allow_two_goals",
            "change_already_taken",
            "change_if_missed",
        )
    ):
        return a["rule"]
    if kind == TAKERS and op == "move" and number(a.get("to_order"), 1, 20):
        family, side = a.get("kind"), a.get("side")
        source = a.get("from_order")
        if (
            family in ("corner", "freekick", "wide", "deep", "throw")
            and side in ("left", "right")
            and (source is None or number(source, 1, 20))
            and (source is not None or text(a.get("player")))
        ):
            return family, side
    if kind == COACH and coach_operation(a) in ("assign", "unassign"):
        coach, area = text(a.get("coach")), text(a.get("area"))
        if coach and area in AREAS:
            return area, coach
    return None


def independent_settings(expected):
    kind = expected[0][0]
    seen = set()
    for other, args in expected:
        key = control(other, args)
        if other != kind or key is None or key in seen:
            return False
        if kind == COACH:
            area, coach = key
            if any(area == a and (coach in c or c in coach) for a, c in seen):
                return False
        seen.add(key)
    return True


def existing_setting(step, args, *, terminal=False):
    kind = step.get("kind")
    a = native_arguments(args)
    key = control(kind, args)
    e = step.get("evidence")
    before = step.get("readbackBefore")
    after = step.get("readbackAfter")
    # Captaincy and penalty order are terminal results only. Neither can
    # authorize another step or resolve an uncertain earlier delivery.
    captain = (
        terminal
        and kind == CAPTAINS
        and a.get("operation") in ("set_captain", "set_vice_captain")
    )
    penalty_order = terminal and kind == PENALTIES and a.get("operation") == "move"
    if not (
        (key is not None or penalty_order or captain)
        and isinstance(e, dict)
        and step.get("stepId")
        and step.get("status") == "Applied"
        and step.get("submittedToGame") is False
        and step.get("alreadyConfigured") is True
        and step.get("readbackUnsupported") is False
        and step.get("verification") in (None, "applied")
        and not step.get("flowStateNeedsRefresh")
        and not step.get("nextAction")
        and not step.get("stopReason")
        and not step.get("journalReplay")
        and step.get("initialEvidence") is None
        and text(after)
        and (kind == ROLE or before == after)
    ):
        return False

    def equal(**fields):
        return all(type(e.get(k)) is type(v) and e[k] == v for k, v in fields.items())

    if kind == ROLE:
        mask = e.get("requestedMask")
        if not isinstance(mask, str) or not text(before):
            return False
        # The game can localize the same role between the two native reads.
        if "beforeRoleName" in e or "beforeMask" in e:
            if not equal(beforeRoleName=before, beforeMask=mask):
                return False
        elif before != after:
            return False
        return (
            re.fullmatch("[1-9][0-9]{0,19}", mask) is not None
            and int(mask) < 2**64
            and text(e.get("role")) == text(a["role"])
            and equal(
                slotIndex=key[0],
                phase=key[1],
                observedPlayerId=a["player_id"],
                roleName=after,
                observedMask=mask,
            )
        )
    if kind == SESSION:
        return equal(date=key[0], slotIndex=key[1], sessionName=after) and text(
            after
        ) == text(a["session_name"])
    if kind == INTENSITY:
        return equal(conditionBand=key, level=a["level"], displayName=after)
    if kind == DUTY:
        human = text(a["assignee"]) == "human"
        duty = e.get("duty")
        return (
            text(duty) == key
            and equal(human=human, clean=True)
            and (
                after == f"{duty}: human"
                if human
                else after.startswith(f"{duty}: delegate ")
            )
        )
    if kind == LISTING:
        name = text(e.get("observedPlayerName"))
        return bool(
            name
            and name
            == text(a.get("player_name", name))
            == text(a.get("expected_current", name))
            and equal(observedPlayerId=key, operation=a["operation"], listed=True)
            and after == a["operation"]
        )
    if kind == PENALTIES and not penalty_order:
        enabled = a["enabled"]
        return after == f"{key}={'on' if enabled else 'off'}" and equal(
            operation="set_rule", rule=key, enabled=enabled, observedEnabled=enabled
        )
    if kind == COACH:
        op = coach_operation(a)
        observed = e.get("observedCoach")
        assigned = op == "assign"
        return (
            equal(
                operation=op,
                coach=a["coach"],
                area=key[0],
                observedArea=key[0],
                observedAssigned=assigned,
            )
            and text(observed) == key[1]
            and after
            == f"{observed} / {key[0]}: {'assigned' if assigned else 'unassigned'}"
        )
    if captain:
        selector = a.get("player")
        actual = e.get("observedPlayerId")
        if not (
            text(selector)
            and number(actual, 1, 2147483647)
            and equal(
                operation=a["operation"], player=selector, observedPlayerName=after
            )
        ):
            return False
        numeric = re.fullmatch(r"\+?0*([0-9]{1,10})", selector.strip())
        if numeric:
            return int(numeric[1]) == actual
        # Match CaptainChoiceRules.Name and PlayerNameMatching.MatchesExact.
        name = re.sub(
            r"(?:\s*[（(][^()（）]*[）)])+\s*$",
            "",
            selector.strip().removeprefix("已选"),
        ).strip()

        def normalize(value):
            return re.sub(r"[\s·•・‧∙⋅.-]", "", text(value))

        return bool(normalize(name)) and normalize(after) == normalize(name)
    if kind == TAKERS or penalty_order:
        order = a.get("to_order")
        source = a.get("from_order")
        actual = e.get("observedPlayerId")
        name = e.get("observedPlayerName")
        if not (
            number(order, 1, 20)
            and number(actual, 1, 2147483647)
            and text(name)
            and (source is None or number(source, 1, 20) and source == order)
            and "fromOrder" in e
            and equal(
                operation="move", toOrder=order, observedOrder=order, fromOrder=source
            )
            and f", {order}. {name}, " in f", {after}, "
        ):
            return False
        if kind == TAKERS and not equal(kind=key[0], side=key[1]):
            return False
        # Only a set-piece source row is resolved to a name before execution.
        # A penalty order always requires the original player selector.
        selector = a.get("player")
        from_row = kind == TAKERS and source is not None
        if not text(selector):
            return from_row and selector is None and equal(player=name)
        if not equal(player=name if from_row else selector):
            return False
        numeric = re.fullmatch(r"\+?0*([0-9]{1,10})", selector.strip())
        return int(numeric[1]) == actual if numeric else text(selector) == text(name)
    return False
