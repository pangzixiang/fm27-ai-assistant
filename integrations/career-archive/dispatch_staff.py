"""Native staff negotiation receipts after an interrupted turn."""

import re

from dispatch_receipts import steps_match

_EXIT = "propose_contract_offer"
_DECLINED = (
    "Staff declined. Use propose_contract_offer(walk_away) "
    "with staff_id and staff_name to exit."
)
_NOT_SUBMITTED = (
    "Staff 'walk_away' not submitted. Check contract_negotiation "
    "for the exact staff ID, name, role, terms, stage and enabled action."
)


# StaffNegotiationRules.Stage also uses ContractNegotiationRules.IsBreakdownComment.
_DECLINE_MARKERS = re.compile(
    "没有兴趣|没什么兴趣|no interest|谈判破裂|终止谈判|结束谈判|不再谈判|失去耐心|"
    "没有诚意|无法接受|不能接受|不感兴趣|拒绝|不想继续|不会接受|谈崩|broken down|"
    "walked away|ended talks|lost patience|no longer interested|not interested|"
    "unacceptable|refuse|unwilling",
    re.IGNORECASE,
)


def _staff(args):
    number, name = args.get("staff_id"), args.get("staff_name")
    return (
        type(number) is int
        and number > 0
        and isinstance(name, str)
        and bool(name.strip())
        and args.keys().isdisjoint(
            ("player_id", "player_name", "playing_time", "wage", "length_years")
        )
    )


def _count(value, expected):
    # In Python a JSON boolean compares equal to the corresponding integer.
    return type(value) is int and value == expected


def _staff_evidence(tool, args, reply, step):
    # Historical steps only carried text. Current contract steps always have
    # ActionReceiptEvidence.Contract, even when the exit button was not clicked.
    if step.keys().isdisjoint(("kind", "evidence", "readbackUnsupported")) and (
        "receiptSource" not in reply and "canRecheck" not in reply
    ):
        return True
    observed = tool != _EXIT
    evidence = step.get("evidence")
    return (
        "stepId" in step
        and step.get("readbackUnsupported") is False
        and isinstance(evidence, dict)
        and evidence.get("operation") == args.get("operation")
        and _count(evidence.get("requestedStaffId"), args["staff_id"])
        and (
            _count(evidence.get("observedStaffId"), args["staff_id"])
            if observed
            else evidence.get("observedStaffId") is None
        )
        and evidence.get("stage") == ("BrokenDown" if observed else None)
        and evidence.get("offerSubmitted") is (False if observed else None)
        and all(
            evidence.get(k) is None
            for k in (
                "requestedPlayerId",
                "observedPlayerId",
                "reason",
                "dialogKey",
                "termsMatch",
            )
        )
    )


def _step(tool, args, reply, *, applied, submitted):
    """Only a single final step from the actual tool can settle this proposal."""
    timing, steps, title = reply.get("timing"), reply.get("steps"), args.get("title")
    status = "Applied" if applied else "Rejected"
    if not (
        _staff(args)
        and isinstance(title, str)
        and title.strip()
        and reply.get("ok") is applied
        and reply.get("status") == status
        and isinstance(reply.get("proposalId"), str)
        and reply["proposalId"].strip()
        and reply.get("requestTool", tool) == tool
        and reply.get("receiptSource", "cached") == "cached"
        and reply.get("canRecheck", False) is False
        and not reply.get("journalReplay")
        and not reply.get("error")
        and not reply.get("reason")
        and not reply.get("recovery")
        and isinstance(timing, dict)
        and timing.get("name") == tool
        and timing.get("proposalId") == reply["proposalId"]
        and _count(timing.get("submitMs"), 0)
        and not reply.get("staleReason")
        and reply.get("nextAction") is None
        and reply.get("requiresRefreshAndRegenerate") is False
        and _count(reply.get("totalSteps"), 1)
        and _count(reply.get("completedSteps"), int(applied))
        and (
            reply.get("firstFailedStep") is None
            if applied
            else _count(reply.get("firstFailedStep"), 1)
        )
        and steps_match(tool, args, reply)
        and len(steps) == 1
    ):
        return None
    step = steps[0]
    if (
        step.get("title") == title
        and step.get("status") == status
        and step.get("submittedToGame") is submitted
        and step.get("readbackBefore") is None
        and step.get("alreadyConfigured") is None
        and all(
            step.get(k) is None
            for k in (
                "verification",
                "nextAction",
                "initialEvidence",
                "initialReadbackAfter",
                "initialMessage",
            )
        )
        and _staff_evidence(tool, args, reply, step)
        and all(
            item.get(key, submitted) is submitted
            for item in (reply, step)
            for key in ("submitted", "submittedToGame")
        )
    ):
        return step


def staff_rejection(tool, args, reply):
    """Distinguish a refusal in an open panel from a rejected, unsubmitted exit."""
    if tool == _EXIT and args.get("operation") == "walk_away":
        step = _step(tool, args, reply, applied=False, submitted=False)
        if (
            step
            and step.get("message") == _NOT_SUBMITTED
            and step.get("readbackAfter") is None
            and (
                reply.get("summary") == f"「{args['title']}」已拒绝。{_NOT_SUBMITTED}"
                or (
                    # Early builds used the generic failure summary for this rejection.
                    "kind" not in step
                    and "stepId" in step
                    and reply.get("summary")
                    == f"应用「{args['title']}」失败：{_NOT_SUBMITTED}"
                )
            )
        ):
            return "unsubmitted"
        return None
    if (
        tool != "propose_club_management"
        or args.get("section") != "staff"
        or args.get("operation") != "renew"
    ):
        return None
    step = _step(tool, args, reply, applied=False, submitted=True)
    if not step or not isinstance(step.get("readbackAfter"), str):
        return None
    # The game opened the panel. Verify the same person and feedback before
    # requiring a separate successful exit, never infer that an offer was sent.
    number, name = args["staff_id"], args["staff_name"]
    panel = re.fullmatch(
        rf"staffId={number}, name={re.escape(name)}, role=[^,]*, stage=BrokenDown, "
        r"wage=[^,]*(?:,[0-9]{3}[^,]*)*, length=[^,]*, "
        r"actions=\[退出会谈(?:, 调整预算)?\], feedback=(.+)",
        step["readbackAfter"],
    )
    if panel and _DECLINE_MARKERS.search(panel[1]):
        message = f"Staff member {name} (#{number}) declined. {panel[1]} {_DECLINED}"
        if (
            step.get("message") == message
            and reply.get("summary") == f"应用「{args['title']}」失败：{message}"
        ):
            return "declined"


def staff_exit(declined_args, exit_args, reply):
    """Only a verified close for this staff member settles a submitted refusal."""
    step = _step(_EXIT, exit_args, reply, applied=True, submitted=True)
    return bool(
        step
        and exit_args.get("operation") == "walk_away"
        and _staff(declined_args)
        and declined_args.get("section") == "staff"
        and declined_args.get("operation") == "renew"
        and all(declined_args[k] == exit_args[k] for k in ("staff_id", "staff_name"))
        and step.get("readbackAfter") == "Panel closed"
        and step.get("message")
        == reply.get("summary")
        == f"Closed the staff negotiation with {exit_args['staff_name']} (#{exit_args['staff_id']})."
    )
