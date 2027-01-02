"""Correlate FM actions with observations without modifying the transcript."""

import re

from dispatch_settings import SETTINGS, existing_setting, independent_settings


def scoped_request(scope, args):
    """Expand only a valid local key or a full key already in this dispatch."""
    short = args.get("request_id")
    if not scope or not isinstance(short, str):
        return None
    if re.fullmatch(r"[a-f0-9]{32}\.[A-Za-z0-9_.-]{1,63}", short):
        return short if short.startswith(scope + ".") else None
    if re.fullmatch(r"[A-Za-z0-9_.-]{1,63}", short):
        return f"{scope}.{short}"


def is_direct_write(tool, args):
    """Mirror GameToolSession's game-side effects, including argument-sensitive reads."""
    operation = args.get("operation")
    if tool == "manage_save_game":
        return operation != "list"
    if tool == "manage_shortlist_and_scouting":
        return operation not in ("list_shortlist", "get_scout_report")
    if tool == "move_player_squad":
        return (
            operation not in ("available_youth", "available_reserves")
            or "availability_path" in args
        )
    if tool == "wait_for_match_event":
        # A zero budget reads history only. Auto-pause defaults on in full_auto.
        return args.get("timeout_seconds") != 0 and (
            args.get("resume_first") is True
            or args.get("auto_pause_on_event") is not False
        )
    return tool in (
        "advance_game",
        "control_match_flow",
        "respond_dialog",
        "respond_conversation",
        "respond_inbox_message",
        "handle_dugout_advice",
        "reset_match_tweaks",
    )


# Match McpToolConsolidation.Resolve and AgentToolProposals. Order matters:
# both batches and multi-player training flatten into individual native steps.
ROUTES = {
    "propose_tactic_change": (
        "operation",
        {
            "set_style": "SetTacticStyle",
            "set_mentality": "SetTacticMentality",
            "set_team_instruction": "ApplyPreMatchTeamInstruction",
            "set_player_instruction": "ApplyPlayerInstruction",
            "switch_slot": "SwitchTacticSlot",
            "copy_slot": "CopyTacticSlot",
            "clear_slot": "ClearTacticSlot",
            "delete_file": "DeleteSavedTactic",
            "set_starter": "ApplyPreMatchLineupSlot",
            "set_role": "ApplyPreMatchRole",
            "set_opposition": "ManageOppositionInstructions",
        },
    ),
    "propose_training_change": (
        "operation",
        {
            "week_style": "SetTrainingWeekStyle",
            "team_session": "ApplyTeamTrainingSession",
            "team_intensity": "ApplyTeamTrainingIntensity",
            "individual_set": "ApplyIndividualTraining",
            "individual_clear": "ClearIndividualTraining",
            "coach": "ManageCoachAssignments",
            "mentoring": "ManageMentoringGroups",
            "trait": "ManagePlayerTrait",
        },
    ),
    "propose_set_pieces_and_roles": (
        "section",
        {
            "routine": "ApplySetPieceRoutine",
            "takers": "ManageSetPieceTakers",
            "penalties": "ManagePenalties",
            "captains": "ManageCaptains",
        },
    ),
    "propose_transfer_action": (
        "section",
        {
            "bid": "SubmitTransferOrLoanBid",
            "respond_offer": "RespondTransferOffer",
            "player_status": "ManagePlayerTransferStatus",
        },
    ),
    "propose_registration_and_numbers": (
        "section",
        {
            "registration": "ManageSquadRegistration",
            "shirt_numbers": "ManageShirtNumbers",
        },
    ),
    "propose_club_management": (
        "section",
        {
            "responsibility": "ManageStaffResponsibility",
            "staff": "ManageStaffAction",
            "board": "SubmitBoardRequest",
            "interaction": "ManagePlayerInteraction",
            "career": "ApplyManagerCareerAction",
        },
    ),
    "propose_ige": (
        "mode",
        {"edit": "ApplyIgeEdit", "quick_action": "ApplyIgeQuickAction"},
    ),
    "propose_match_tweak": (
        "scope",
        {"team": "ToggleTeamTacticalTweak", "player": "TogglePlayerTacticalTweak"},
    ),
    "propose_setup_wizard": (
        "target",
        {"tactics": "InitializeTacticAndLineup", "set_pieces": "InitializeSetPieces"},
    ),
}
# Registry names are also legal inside a native batch.
SINGLE = {
    "propose_match_substitution": "MakeMatchSubstitution",
    "propose_contract_offer": "ManageContractOffer",
    "propose_board_request": "SubmitBoardRequest",
    "propose_captains_change": "ManageCaptains",
    "propose_coach_assignments_change": "ManageCoachAssignments",
    "propose_ige_edit": "ApplyIgeEdit",
    "propose_ige_quick_action": "ApplyIgeQuickAction",
    "propose_live_tweak": "ToggleTeamTacticalTweak",
    "propose_manager_career_action": "ApplyManagerCareerAction",
    "propose_mentoring_change": "ManageMentoringGroups",
    "propose_opposition_instructions_change": "ManageOppositionInstructions",
    "propose_penalties_change": "ManagePenalties",
    "propose_player_interaction": "ManagePlayerInteraction",
    "propose_player_trait_change": "ManagePlayerTrait",
    "propose_player_transfer_status": "ManagePlayerTransferStatus",
    "propose_player_tweak": "TogglePlayerTacticalTweak",
    "propose_set_piece_change": "ApplySetPieceRoutine",
    "propose_set_piece_takers_change": "ManageSetPieceTakers",
    "propose_shirt_numbers": "ManageShirtNumbers",
    "propose_squad_registration": "ManageSquadRegistration",
    "propose_staff_action": "ManageStaffAction",
    "propose_staff_responsibility": "ManageStaffResponsibility",
    "propose_training_week_style": "SetTrainingWeekStyle",
    "propose_transfer_offer_response": "RespondTransferOffer",
    "propose_transfer_or_loan_bid": "SubmitTransferOrLoanBid",
}
INDIVIDUAL = ("ApplyIndividualTraining", "ClearIndividualTraining")


def requested_steps(tool, args, *, nested=False):
    """Return the ordered native kinds and target parameters of the original request."""
    if not isinstance(tool, str) or not isinstance(args, dict):
        return []
    tool = tool.strip()
    batch = tool == "propose_batch"
    if batch or (tool == "propose_tactic_change" and args.get("operation") == "batch"):
        items = args.get("items" if batch else "changes")
        if nested or not isinstance(items, list) or not 1 <= len(items) <= 30:
            return []
        flat = []
        for item in items:
            if not isinstance(item, dict):
                return []
            name, params = (
                (item.get("tool"), item.get("arguments")) if batch else (tool, item)
            )
            steps = requested_steps(name, params, nested=True)
            if not steps or len(flat) + len(steps) > 30:
                return []
            flat.extend(steps)
        return flat
    if tool in ROUTES:
        key, choices = ROUTES[tool]
        value = args.get(key, "team" if tool == "propose_match_tweak" else None)
        kind = choices.get(value) if isinstance(value, str) else None
    elif tool == "propose_squad_or_training_action":
        kind = next(
            (
                k
                for k in (
                    *INDIVIDUAL,
                    "ApplyTeamTrainingSession",
                    "ApplyTeamTrainingIntensity",
                    "ApplyPreMatchLineupSlot",
                    "ApplyPreMatchRole",
                    "ApplyPreMatchTacticSlot",
                    "ApplyPreMatchTeamInstruction",
                )
                if k.lower() == str(args.get("action_kind")).lower()
            ),
            None,
        )
    else:
        kind = SINGLE.get(tool)
    if not kind:
        return []
    if kind in INDIVIDUAL and "target_player_ids" in args:
        targets = args["target_player_ids"]
        if (
            "target_player_id" in args
            or not isinstance(targets, list)
            or not 1 <= len(targets) <= 30
            or not all(type(p) is int and p > 0 for p in targets)
            or len(set(targets)) != len(targets)
        ):
            return []
        return [(kind, dict(args, target_player_id=p)) for p in targets]
    return [(kind, args)]


def training_choice(args):
    """Resolve one public or native training request to its canonical field and value."""
    invalid = (None, None)
    if not isinstance(args, dict):
        return invalid
    op = args.get("operation")
    native = "action_kind" in args
    if native:
        kind = str(args["action_kind"]).lower()
        raw = args.get("parameters", {})
        if "operation" in args or not isinstance(raw, dict):
            return invalid
        # Native batch parameters use an ordinal case-insensitive dictionary.
        fields = {str(k).lower(): v for k, v in raw.items()}
        if "bindingpath" in fields or len(fields) != len(raw):
            return invalid
        op = {
            "applyindividualtraining": "individual_set",
            "clearindividualtraining": "individual_clear",
        }.get(kind)
        default = "focus" if op == "individual_clear" else None
        part = fields.get("part", default)
        if isinstance(part, str):
            part = part.strip().lower()
        aliases = {
            "additionalfocus": "focus",
            "focus": "focus",
            "positionrolefocus": "role",
            "intensitylevel": "intensity",
            "value": part or "focus",
        }
    else:
        fields, part = args, args.get("part")
        aliases = {
            "additional_focus": "focus",
            "position_role_focus": "role",
            "intensity_level": "intensity",
        }
    if part == "position":
        part = "role"
    choices = [(aliases[key], fields[key]) for key in aliases if key in fields]
    if op == "individual_clear":
        if (
            choices
            or "phase" in fields
            or part not in ("focus", "role", "oop", "intensity")
        ):
            return invalid
        return part, "-1" if part == "intensity" else "None"
    if op != "individual_set" or len(choices) != 1:
        return invalid
    field, value = choices[0]
    if field == "position":
        field = "role"
    phase = fields.get("phase")
    if phase is not None and (
        phase not in ("ip", "oop") or field not in ("role", "oop")
    ):
        return invalid
    if field == "role" and phase == "oop":
        field = "oop"
    if field not in ("focus", "role", "oop", "intensity") or (
        part is not None and part != field
    ):
        return invalid
    if field == "intensity":
        if (
            native
            and isinstance(value, str)
            and re.fullmatch(r"[+-]?0{0,9}[0-2]", value.strip())
        ):
            value = int(value)
        return (
            (field, str(value)) if type(value) is int and -1 <= value <= 2 else invalid
        )
    return (
        (field, value.strip()) if isinstance(value, str) and value.strip() else invalid
    )


LINEUP = "ApplyPreMatchLineupSlot"


def lineup_target(args):
    """Both set_starter and native batch items resolve to the same zero-based slot."""
    if args.get("operation") == "set_starter":
        slot, player, name = (
            args.get(k) for k in ("slot_index", "player_id", "player_name")
        )
    else:
        fields = args.get("parameters")
        if not isinstance(fields, dict):
            return None
        # AgentToolProposals compares native parameter keys without regard to case.
        normalized = {k.lower(): v for k, v in fields.items()}
        if len(normalized) != len(fields):
            return None
        slot, player, name = (
            normalized.get("slotindex"),
            args.get("target_player_id"),
            normalized.get("playername"),
        )
        if isinstance(slot, str) and (
            number := re.fullmatch(r"[+]?0*([0-9]{1,2})", slot.strip())
        ):
            slot = int(number[1])
    if (
        type(slot) is int
        and 0 <= slot < 26
        and type(player) is int
        and 0 < player <= 2147483647
        and isinstance(name, str)
        and name.strip()
    ):
        return slot, player, name.strip()


def existing_lineup_pick(step, args):
    """Only an initial verified pick carries ExistingSlotEvidence. A recheck retains the submission."""
    target = lineup_target(args)
    evidence = step.get("evidence")
    after = step.get("readbackAfter")
    if not (
        target
        and isinstance(evidence, dict)
        and step.get("stepId")
        and step.get("initialEvidence") is None
        and step.get("status") == "Applied"
        and step.get("alreadyConfigured") is True
        and step.get("submittedToGame") is False
        and step.get("readbackUnsupported") is False
        and step.get("verification") in (None, "applied")
        and not step.get("flowStateNeedsRefresh")
        and not step.get("stopReason")
        and not step.get("nextAction")
        and isinstance(after, str)
    ):
        return False
    slot, player, name = target
    return all(
        type(evidence.get(k)) is int and evidence[k] == value
        for k, value in (
            ("slotIndex", slot),
            ("requestedPlayerId", player),
            ("observedPlayerId", player),
        )
    ) and bool(
        re.fullmatch(
            re.escape(f"{name} (#{player})") + r"(?: · \S.*)?",
            after.strip(),
            re.IGNORECASE,
        )
    )


def independent_lineup(expected):
    """Only a lineup without conflicting targets can continue past an existing pick."""
    slots, players = set(), set()
    for kind, args in expected:
        if kind != LINEUP or not (pick := lineup_target(args)):
            return False
        slot, player, _ = pick
        if slot in slots or player in players:
            return False
        slots.add(slot)
        players.add(player)
    return True


def target_matches(kind, params, evidence):
    """Compare stable request fields. Observed values and UI stages may change."""
    if evidence is None:
        return True
    if not isinstance(evidence, dict):
        return False
    fields = {}
    if kind == "MakeMatchSubstitution":
        fields = {
            "slotIndex": "slot_index",
            "incomingPlayerId": "on_player_id",
            "outgoingPlayerId": "off_player_id",
        }
    elif kind in INDIVIDUAL:
        part, requested = training_choice(params)
        if part and (
            evidence.get("part", part) != part
            or evidence.get("requestedValue", requested) != requested
        ):
            return False
        fields = {"requestedPlayerId": "target_player_id", "operation": "operation"}
    elif kind in (
        "ManageContractOffer",
        "ManagePlayerTransferStatus",
        "ManageStaffAction",
    ):
        fields = {
            "requestedPlayerId": "player_id",
            "requestedStaffId": "staff_id",
            "operation": "operation",
        }
    elif kind == "ManageSquadRegistration":
        fields = {"operation": "operation"}
    return all(
        type(evidence[field]) is type(params[key]) and evidence[field] == params[key]
        for field, key in fields.items()
        if field in evidence and key in params
    )


def steps_match(tool, args, result):
    """Older MCPs omit kind across the entire result. A mixed result is not legacy."""
    steps = result.get("steps")
    if not distinct_steps(steps):
        return False
    if all("kind" not in s for s in steps):
        return all(
            s.get("evidence") is None and s.get("initialEvidence") is None
            for s in steps
        )
    expected = requested_steps(tool, args)
    if len(expected) != len(steps):
        return False
    continued_lineup = continued_training = continued_settings = False
    for i, (step, (kind, params)) in enumerate(zip(steps, expected, strict=True)):
        if step.get("kind") != kind or not all(
            target_matches(kind, params, step.get(field))
            for field in ("evidence", "initialEvidence")
        ):
            return False
        if (
            step.get("alreadyConfigured") is True
            and step.get("submittedToGame") is False
        ):
            if (
                i + 1 < len(steps)
                and kind != LINEUP
                and kind not in INDIVIDUAL
                and kind not in SETTINGS
            ):
                # Linked controls, confirmations and editor actions still stop at a no-op.
                return False
            detail = step.get("evidence")
            if isinstance(detail, dict) and len({k.lower() for k in detail}) != len(
                detail
            ):
                return False
        # Only verified independent controls may precede additional operations.
        # Older last-step receipts can lack evidence, but cannot settle a lost response.
        if (
            kind in SETTINGS
            and step.get("status") == "Applied"
            and step.get("submittedToGame") is False
            and (
                step.get("alreadyConfigured") is True
                or step.get("evidence") is not None
                or step.get("initialEvidence") is not None
                or i + 1 < len(steps)
            )
        ):
            if not existing_setting(step, params, terminal=i + 1 == len(steps)):
                return False
            continued_settings |= i + 1 < len(steps)
        if kind == LINEUP and (
            step.get("evidence") is not None
            or step.get("initialEvidence") is not None
            or step.get("alreadyConfigured") is True
        ):
            if not existing_lineup_pick(step, params):
                return False
            continued_lineup |= i + 1 < len(steps)
        if (
            kind in INDIVIDUAL
            and step.get("status") == "Applied"
            and step.get("submittedToGame") is False
        ):
            if (
                not existing_individual(step, params)
                or step.get("initialEvidence") is not None
                or step.get("stopReason")
            ):
                return False
            if i + 1 < len(steps):
                if step.get("readbackBefore") != step.get("readbackAfter"):
                    return False
                continued_training = True
        if step.get("status") in ("Applied", "PendingInGame"):
            if (
                type(step.get("submittedToGame")) is not bool
                or step.get("verification") == "notApplied"
                or (
                    step.get("alreadyConfigured") is True
                    and step.get("submittedToGame") is not False
                )
            ):
                return False
            detail = step.get("evidence") or {}
            if kind in INDIVIDUAL:
                ids = (
                    (
                        "target_player_id",
                        "requestedPlayerId",
                        "observedPlayerId",
                        "boundPlayerId",
                    ),
                )
            elif kind in ("ManageContractOffer", "ManageStaffAction"):
                ids = (
                    ("player_id", "requestedPlayerId", "observedPlayerId"),
                    ("staff_id", "requestedStaffId", "observedStaffId"),
                )
            else:
                ids = ()
            # A follow-up may have only a live negotiation target. In that
            # case the native requested and observed identities still have to agree.
            for key, *fields in ids:
                supplied = (params.get(key), *(detail.get(field) for field in fields))
                present = [i for i in supplied if i is not None]
                if any(
                    type(i) is not int or i <= 0 or i != present[0] for i in present
                ):
                    return False
    if (continued_settings or continued_training or continued_lineup) and (
        not all(s.get("stepId") for s in steps)
        or len({s["stepId"].lower() for s in steps}) != len(steps)
    ):
        return False
    if continued_settings and not independent_settings(expected):
        return False
    if continued_training:
        players = set()
        for kind, params in expected:
            player = params.get("target_player_id")
            if (
                kind not in INDIVIDUAL
                or type(player) is not int
                or not 0 < player <= 2147483647
                or player in players
                or not training_choice(params)[0]
            ):
                return False
            players.add(player)
    return not continued_lineup or independent_lineup(expected)


# ConversationOptionRules.EvaluateResponse only defers a nested cash editor.
CASH_PANEL_NOTE = (
    "Review the amount. Only confirm with explicit authority and this conversation key. "
    "Do not repeat the underlying reply."
)


def conversation_matches(args, reply, native):
    """Keep the native click and verification intact through the MCP envelope."""
    status = reply.get("status")
    ok = status in ("Applied", "PendingInGame")
    for layer in (reply, native):
        if layer.get("ok", ok) is not ok or layer.get("submittedToGame"):
            return False
    for key in ("message", "readbackBefore", "readbackAfter"):
        if key in reply and key in native and reply[key] != native[key]:
            return False
    if not ok and status != "Unverified":
        return status in ("Rejected", "Failed", "Cancelled", "Busy") and all(
            layer.get("submitted", False) is False for layer in (reply, native)
        )
    if reply.get("submitted", native.get("submitted")) is not True:
        return False
    if not ok:
        # The caller still requires a separate proof of a press follow-up.
        return True
    if (
        reply.get("readbackUnsupported", native.get("readbackUnsupported", False))
        is not False
    ):
        return False
    chat = reply.get("conversation", {})
    if not isinstance(chat, dict):
        return False
    message = reply.get("message", native.get("message"))
    if status == "PendingInGame":
        return (
            message == CASH_PANEL_NOTE
            and chat.get("note", CASH_PANEL_NOTE) == CASH_PANEL_NOTE
            and chat.get("conversationType", "PlayerChat") == "PlayerChat"
        )
    if message == CASH_PANEL_NOTE:
        return False
    key = args.get("expected_conversation_key")
    if key and chat.get("conversationKey") == key:
        # A modal can cover the original question without advancing it.
        after = native.get("readbackAfter", reply.get("readbackAfter"))
        return (
            isinstance(after, str)
            and after.startswith("Dialog:")
            and bool(after[7:].strip())
        )
    return True


def direct_matches(tool, args, reply, branch, *, final_branch=None):
    """Outer annotations may omit native fields. Reject contradictory duplicates."""
    nested = reply.get("result")
    if nested is None:
        nested = {}
    if not isinstance(nested, dict):
        return False
    for key in (
        "status",
        "submitted",
        "teamSubmitted",
        "verification",
        "alreadyConfigured",
        "readbackUnsupported",
        "targetReached",
        "daysElapsed",
        "stopReason",
        "flowStateNeedsRefresh",
        "changedSlot",
        "evidence",
        "requestId",
    ):
        if (
            key in nested
            and key in reply
            and (type(nested[key]) is not type(reply[key]) or reply[key] != nested[key])
        ):
            return False
    for data in (reply, nested):
        if data.get("requestTool", tool) != tool:
            return False
        if data.get("verification") == "notApplied" and reply.get("status") in (
            "Applied",
            "PendingInGame",
        ):
            return False
        flow = data.get("flowState")
        if flow is not None and not isinstance(flow, dict):
            return False
        if branch and (
            data.get("requestSaveBranchKey", branch) != branch
            or data.get("saveBranchKey", branch) != branch
            or (flow or {}).get("saveBranchKey", branch)
            not in (branch, final_branch or branch)
        ):
            return False
        if (
            tool == "respond_inbox_message"
            and "messageId" in data
            and str(data["messageId"]) != str(args.get("message_id"))
        ):
            return False
    if tool == "respond_conversation":
        return conversation_matches(args, reply, nested)
    if tool == "manage_save_game" and args.get("operation") == "save":
        return (
            not reply.get("journalReplay")
            and reply.get("receiptSource") in (None, "execution")
            and not reply.get("flowStateNeedsRefresh")
        )
    if (
        tool in ("manage_shortlist_and_scouting", "move_player_squad")
        and isinstance(reply.get("details"), dict)
        and "player_id" in args
    ):
        details = reply["details"]
        key = "playerId" if tool == "move_player_squad" else "id"
        if key in details and (
            type(details[key]) is not int or details[key] != args["player_id"]
        ):
            return False
    return True


def lookup_key_matches(query, scope, pid, rid):
    if "timeout_seconds" in query:
        timeout = query["timeout_seconds"]
        if type(timeout) is not int or not 0 <= timeout <= 40:
            return False
    keys = query.keys() - {"timeout_seconds"}
    return bool(
        (keys == {"proposal_id"} and pid and query["proposal_id"] == pid)
        or (keys == {"request_id"} and rid and scoped_request(scope, query) == rid)
    )


def lookup_matches(query, reply, scope, branch, tool, pid, rid):
    """A terminal proposal lookup must identify the same proposal in both directions."""
    timing = reply.get("timing")
    return bool(
        branch
        and scope
        and isinstance(pid, str)
        and re.fullmatch(r"[a-f0-9]{10}", pid)
        and isinstance(rid, str)
        and rid.startswith(scope + ".")
        and lookup_key_matches(query, scope, pid, rid)
        and reply.get("requestId") == rid
        and reply.get("saveBranchKey") == branch
        and reply.get("requestSaveBranchKey", branch) == branch
        and reply.get("requestTool", tool) == tool
        and isinstance(timing, dict)
        and timing.get("name") == tool
        and reply.get("proposalId") == timing.get("proposalId") == pid
        and not reply.get("staleReason")
        and not reply.get("requiresRefreshAndRegenerate")
    )


def distinct_steps(steps):
    """Legacy results can omit all ids. Never accept duplicates or partial identities."""
    if (
        not isinstance(steps, list)
        or not steps
        or not all(isinstance(s, dict) for s in steps)
    ):
        return False
    if all("stepId" not in s for s in steps):
        return True
    ids = [s.get("stepId") for s in steps]
    return all(isinstance(k, str) and k.strip() for k in ids) and len(set(ids)) == len(
        ids
    )


def confirmed_steps(result):
    """Pending and applied proposals must account for every step of the batch."""
    steps = result.get("steps")
    return (
        distinct_steps(steps)
        and type(result.get("totalSteps")) is int
        and type(result.get("completedSteps")) is int
        and result.get("totalSteps") == result.get("completedSteps") == len(steps)
        and result.get("firstFailedStep") is None
        and all(
            isinstance(step, dict)
            and (
                step.get("status") == "Applied"
                or (
                    step.get("status") == "PendingInGame"
                    and step.get("submittedToGame") is True
                )
            )
            for step in steps
        )
        and (result.get("status") == "PendingInGame")
        == any(step["status"] == "PendingInGame" for step in steps)
    )


def wholly_applied(value):
    """Only verified submissions resolve a prior uncertain write."""
    return (
        value.get("ok") is True
        and value.get("status") == "Applied"
        and confirmed_steps(value)
        and all(s.get("submittedToGame") is True for s in value["steps"])
    )


def configured_training_value(part, wanted, actual, evidence=None):
    """Automatic intensity and a manual level can have the same underlying numeric code."""
    if not isinstance(actual, str) or not actual.strip() or not isinstance(wanted, str):
        return False
    if part == "intensity":
        if not isinstance(evidence, dict) or "intensityCode" not in evidence:
            return False
        level = evidence["intensityCode"]
        auto = evidence.get("isIntensityAutomatic")
        if wanted == "-1":
            return (
                auto is True
                and actual == "Automatic"
                and (level is None or type(level) is int and -1 <= level <= 2)
            )
        return (
            auto is False
            and type(level) is int
            and 0 <= level <= 2
            and wanted == str(level)
            and actual != "Automatic"
        )
    if wanted == "None" and (evidence or {}).get("operation") != "individual_set":
        return (
            actual.strip() in ("无", "无 (None selected)")
            or actual.strip().lower() == "none"
        )
    return actual.strip().lower() == wanted.lower()


def existing_individual(step, args):
    """Only a live no-op can establish an already configured training target."""
    kind = step.get("kind")
    data = step.get("evidence")
    if kind not in INDIVIDUAL or not isinstance(data, dict):
        return False
    operation = (
        "individual_set" if kind == "ApplyIndividualTraining" else "individual_clear"
    )
    player = args.get("target_player_id")
    part, wanted = training_choice(args)
    actual = data.get("actualValue")
    bound = data.get("boundPlayerId")
    return (
        step.get("status") == "Applied"
        and step.get("alreadyConfigured") is True
        and step.get("submittedToGame") is False
        and step.get("readbackUnsupported") is False
        and step.get("verification") in (None, "applied")
        and not step.get("nextAction")
        and not step.get("flowStateNeedsRefresh")
        and not step.get("journalReplay")
        and type(player) is int
        and player > 0
        and all(
            type(data.get(k)) is int and data[k] == player
            for k in ("requestedPlayerId", "observedPlayerId")
        )
        and "boundPlayerId" in data
        and (bound is None or type(bound) is int and bound == player)
        and str(args.get("action_kind", kind)).lower() == kind.lower()
        and args.get("operation", operation) == data.get("operation") == operation
        and part is not None
        and data.get("part") == part
        and data.get("requestedValue") == wanted
        and configured_training_value(part, wanted, actual, data)
        and step.get("readbackBefore", actual) == step.get("readbackAfter") == actual
    )


def resolved_timeout(tool, params, value):
    """A fresh lookup can prove a timed-out call was already configured.

    Require native proof of the exact target, including identity and observed setting.
    This does not turn an uncertain, previously submitted step into a success.
    """
    if (
        value.get("journalReplay")
        or value.get("receiptSource") == "journal"
        or not steps_match(tool, params, value)
        or value.get("status") != "Applied"
        or value.get("ok") is not True
        or not confirmed_steps(value)
    ):
        return False
    if all(s.get("submittedToGame") is True for s in value["steps"]):
        return True
    expected = requested_steps(tool, params)
    if len(expected) != len(value["steps"]):
        return False
    for (kind, args), step in zip(expected, value["steps"], strict=True):
        if step.get("submittedToGame") is True:
            continue
        # steps_match already bound the native target and unsubmitted action.
        # A legacy step without that proof cannot resolve a lost response.
        if (
            (kind == LINEUP or kind in SETTINGS and existing_setting(step, args))
            and step.get("kind") == kind
            and step.get("alreadyConfigured") is True
            and value.get("receiptSource") in ("execution", "cached", "recheck")
            and value.get("canRecheck", False) is False
        ):
            continue
        if (
            kind in INDIVIDUAL
            and step.get("kind") == kind
            and existing_individual(step, args)
        ):
            continue
        return False
    return True


def wait_hint(receipt, scope, pid, rid):
    """Newer clients may annotate a wait with its original lookup, never a new write."""
    recovery = receipt.get("recovery")
    return (
        receipt.get("nextAction") in (None, "check_proposal")
        and receipt.get("receiptSource") in (None, "execution", "cached", "recheck")
        and not receipt.get("journalReplay")
        and not receipt.get("requiresRefreshAndRegenerate")
        and (
            recovery is None
            or (
                isinstance(recovery, dict)
                and recovery.get("code") == "wait_for_receipt"
                and recovery.get("tool") == "check_proposal"
                and recovery.get("resubmit") is False
                and isinstance(recovery.get("arguments"), dict)
                and lookup_key_matches(recovery["arguments"], scope, pid, rid)
            )
        )
    )


def same_payload(first, reply, wire):
    return {k: v for k, v in first.items() if k not in wire} == {
        k: v for k, v in reply.items() if k not in wire
    }


def same_wait(start, query, waiting, scope, branch):
    """Additional serial observations of the exact original wait add no new step."""
    tool, args, first, _ = start
    pid = first.get("proposalId")
    rid = scoped_request(scope, args)
    return bool(
        tool.startswith("propose_")
        and branch
        and rid
        and first.get("ok") is True
        and first.get("status") in ("Processing", "Queued")
        and first.get("saveBranchKey") == branch
        and first.get("requestId") == rid
        and isinstance(pid, str)
        and re.fullmatch(r"[a-f0-9]{10}", pid)
        and not first.get("steps")
        and not first.get("completedSteps")
        and not first.get("submitted")
        and not first.get("submittedToGame")
        and not first.get("firstFailedStep")
        and not first.get("staleReason")
        and lookup_key_matches(query, scope, pid, rid)
        and wait_hint(first, scope, pid, rid)
        and wait_hint(waiting, scope, pid, rid)
        and same_payload(first, waiting, {"receiptSource", "recovery", "nextAction"})
    )


class Actions:
    """Keep the first owner of each proposal, separate from its blocking and cached IDs."""

    def __init__(self, scope, branch):
        self.scope, self.branch = scope, branch
        self.proposals = {}
        self.disputed = set()
        self.direct = {}
        self.observations = {}
        self.step_ids = {}

    def _track_steps(self, pid, reply):
        # A Processing response has no steps. Bind the first pending observation
        # separately from the latest cache entry so later reads cannot replace it.
        if reply.get("status") not in ("PendingInGame", "Unverified"):
            return
        steps = reply.get("steps")
        tool, args, _ = self.proposals[pid]
        if not steps_match(tool, args, reply):
            self.disputed.add(pid)
            return
        ids = tuple(step.get("stepId") for step in steps)
        if self.step_ids.setdefault(pid, ids) != ids:
            self.disputed.add(pid)

    def remember(self, tool, args, reply):
        if reply.get("status") == "Busy" or reply.get("reason") == "RequestIdConflict":
            return
        pid = reply.get("proposalId")
        if tool.startswith("propose_") and isinstance(pid, str) and pid:
            owner = self.proposals.setdefault(pid, (tool, args, reply))
            if owner[:2] != (tool, args):
                self.disputed.add(pid)
            else:
                self._track_steps(pid, reply)
        elif not pid and (is_direct_write(tool, args) or tool == "move_player_squad"):
            rid = scoped_request(self.scope, args)
            if (
                rid
                and self.branch
                and reply.get("requestId") == rid
                and reply.get("requestSaveBranchKey") == self.branch
                and reply.get("requestTool", tool) == tool
            ):
                self.direct.setdefault(rid, (tool, args, reply))

    def cached_direct(self, query, reply):
        """Direct receipt queries return the journal, never a new game operation."""
        rid = scoped_request(self.scope, query)
        if rid not in self.direct or not lookup_key_matches(
            query, self.scope, None, rid
        ):
            return False
        tool, _, first = self.direct[rid]
        if reply.get("requestTool", tool) != tool:
            return False
        # The wire annotates replay provenance and next actions at read time.
        wire = {
            "journalReplay",
            "receiptSource",
            "recovery",
            "requestTool",
            "nextAction",
            "canRecheck",
        }
        return not reply.get("canRecheck") and same_payload(first, reply, wire)

    def repeated_lookup(self, query, reply):
        """A cached copy of an observed result adds no new evidence, even after recovery."""
        pid = reply.get("proposalId")
        if (
            not isinstance(pid, str)
            or pid not in self.proposals
            or pid in self.disputed
        ):
            return False
        tool, args, start = self.proposals[pid]
        rid = scoped_request(self.scope, args)
        if not (
            rid
            and start.get("requestId") == rid
            and start.get("saveBranchKey") == self.branch
            and lookup_matches(query, reply, self.scope, self.branch, tool, pid, rid)
        ):
            return False
        self._track_steps(pid, reply)
        previous = self.observations.get(pid, start)
        self.observations[pid] = reply
        wire = {
            "journalReplay",
            "receiptSource",
            "recovery",
            "nextAction",
            "canRecheck",
        }
        return reply.get("receiptSource") in ("cached", "journal") and same_payload(
            previous, reply, wire
        )

    def can_settle(self, query, reply, uses):
        pid = reply.get("proposalId")
        if pid not in self.proposals or pid in self.disputed:
            return False
        tool, args, start = self.proposals[pid]
        rid = scoped_request(self.scope, args)
        return bool(
            rid
            and uses[rid] == 1
            and start.get("status")
            in ("Processing", "Queued", "Unverified", "PendingInGame", "PartialStopped")
            and start.get("totalSteps") == reply.get("totalSteps")
            and start.get("requestId") == rid
            and start.get("saveBranchKey") == self.branch
            and start.get("requestSaveBranchKey", self.branch) == self.branch
            and start.get("requestTool", tool) == tool
            and not reply.get("journalReplay")
            and reply.get("receiptSource") not in ("cached", "journal")
            and lookup_matches(query, reply, self.scope, self.branch, tool, pid, rid)
            and wholly_applied(reply)
            and steps_match(tool, args, reply)
            and (
                pid not in self.step_ids
                or self.step_ids[pid] == tuple(s.get("stepId") for s in reply["steps"])
            )
        )


def full_batch_recheck(previous, reply):
    """A partial stop can resolve only when no skipped or unsubmitted step was invented."""
    initial = previous.get("steps")
    if not (
        previous.get("status") == "PartialStopped"
        and previous.get("ok") is False
        and isinstance(initial, list)
        and initial
        and previous.get("totalSteps") == len(initial) == reply.get("totalSteps")
        and previous.get("requestId") == reply.get("requestId")
        and previous.get("saveBranchKey") == reply.get("saveBranchKey")
        and previous.get("proposalId") == reply.get("proposalId")
        and reply.get("receiptSource") == "recheck"
        and wholly_applied(reply)
        and all(
            isinstance(step, dict)
            and step.get("submittedToGame") is True
            and step.get("status") in ("Applied", "PendingInGame", "Unverified")
            and isinstance(step.get("stepId"), str)
            and step["stepId"]
            for step in initial
        )
    ):
        return False
    ids = [step["stepId"] for step in initial]
    return len(set(ids)) == len(initial) and ids == [
        step.get("stepId") for step in reply["steps"]
    ]
