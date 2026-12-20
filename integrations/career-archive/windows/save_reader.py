"""Read a private copy of one FM27 save. Only the managed club leaves the PC."""

import datetime as dt
import hashlib
import json
import sys
import warnings
from pathlib import Path

WHEEL = "fmsave-0.21.0-py3-none-any.whl"
SHA256 = "6dde712eaaed32b2cfdc034beac23dffd46342e8e2c44fbb6e93afc4fdd8ca64"
STEAM_BUILDS = {"27154886": "27.2.0+2531741", "27314995": "27.2.1+2536568"}


class UnverifiedBuild(ValueError):
    """A new game patch needs a verified save layout before reading any tables."""


def terms(contract, day, owner):
    """Use the in-force terms, never the last or longest end date in the chain."""
    if not contract or contract.club_uid != owner:
        return {}
    result = {}
    if (
        contract.start
        and contract.start <= day
        and contract.end
        and day <= contract.end
        and contract.end_source == "contract"
    ):
        result.update(start=contract.start, end=contract.end)
    # Later spells can include offers. Only show dated terms at the same club,
    # separately from the current deal and outside expiry counts.
    future = {
        (v.start, v.end)
        for v in contract.chain
        if v.club_uid == owner
        and v.has_terms
        and v.start
        and v.end
        and day < v.start <= v.end
    }
    if len(future) == 1:
        result["nextStart"], result["nextEnd"] = future.pop()
    return result


# Tactic masks use a different order from the player's rating columns.
# Bits 5/6 were checked against first-team WBR/WBL slots on this build.
POSITIONS = (
    "GK",
    None,
    "DR",
    "DL",
    "DC",
    "WBR",
    "WBL",
    "DM",
    "MR",
    "ML",
    "MC",
    "AMR",
    "AML",
    "AMC",
    "ST",
)
SKILLS = (
    "pace",
    "acceleration",
    "stamina",
    "strength",
    "jumping_reach",
    "decisions",
    "positioning",
    "marking",
    "tackling",
    "passing",
    "vision",
    "first_touch",
    "dribbling",
    "crossing",
    "finishing",
    "heading",
    "handling",
    "reflexes",
    "one_on_ones",
)


def rating(value):
    return value if isinstance(value, int) and 1 <= value <= 20 else None


def position(bits):
    if len(bits) == 1 and 0 <= bits[0].raw < len(POSITIONS):
        return POSITIONS[bits[0].raw]
    return None


def formation(tactic):
    slots = {v.number: v for v in tactic.slots}
    if set(slots) != set(range(11)) or {
        v.out_of_possession_position_index for v in tactic.slots
    } != set(slots):
        return []
    result = []
    for n in range(11):
        player = slots[n]
        ip = position(player.in_possession_positions)
        oop = position(
            slots[player.out_of_possession_position_index].out_of_possession_positions
        )
        if not ip or not oop:
            return []
        result.append({"ip": ip, "oop": oop})
    return result


def lineup(save, club, players, roster):
    plans = []
    for tactic in save.tactics():
        if (
            tactic.club_uid == club
            and tactic.team_slot == 0
            and (slots := formation(tactic))
        ):
            plans.append(
                {
                    "name": tactic.name.replace("\u200b", ""),
                    "slots": slots,
                    "index": tactic.index,
                }
            )
    available = {v["id"] for v in roster if v["group"] != "loanOut"}
    starters, bench = [None] * 11, []
    for pick in sorted(save.selections(), key=lambda v: v.slot):
        player = players.get(pick.player_uid)
        if (
            pick.club_uid != club
            or pick.team_slot != 0
            or player is None
            or player.unique_id not in available
        ):
            continue
        if pick.substitute:
            bench.append(player.unique_id)
        elif 0 <= pick.slot < 11:
            starters[pick.slot] = player.unique_id
    return {"plans": plans, "starters": starters, "bench": bench}


def member(p, club, day):
    away = p.on_loan and p.loan_parent_club_uid == club
    if not away and p.club_uid != club:
        return None
    group = "first" if p.team_slot == 0 else "other"
    loan = {}
    if p.on_loan:
        group = "loanOut" if away else "loanIn"
        loan = {
            "other": p.club_short_name if away else p.loan_parent_club_name,
            "loanEnd": p.loan_end,
        }
    return dict(
        id=p.unique_id,
        name=p.name,
        group=group,
        age=p.age,
        birth=p.birth_date,
        height=p.height_cm,
        first=bool(not away and p.team_slot == 0),
        ratings={
            k: rating(getattr(p.positions, "stc" if k == "ST" else k.lower(), None))
            for k in POSITIONS
            if k
        },
        left=rating(p.left_foot),
        right=rating(p.right_foot),
        skills={k: rating(getattr(p.attributes, k, None)) for k in SKILLS},
        **loan,
        **terms(p.contract, day, p.loan_parent_club_uid if p.on_loan else club),
    )


def bids(save, club, players):
    for is_loan, offers in (
        (False, save.transfer_offers()),
        (True, save.loan_offers()),
    ):
        for bid in offers:
            seller, buyer = (
                (bid.lender_club_uid, bid.borrower_club_uid)
                if is_loan
                else (bid.seller_club_uid, bid.buyer_club_uid)
            )
            p = players.get(bid.player_uid)
            if club not in (seller, buyer) or not p or not p.name:
                continue
            incoming = buyer == club
            if is_loan:
                other = bid.lender_club_name if incoming else bid.borrower_club_name
                kind = "loanIn" if incoming else "loanOut"
            else:
                other = bid.seller_club_name if incoming else bid.buyer_club_name
                kind = "buy" if incoming else "sell"
            yield {
                "kind": kind,
                "id": p.unique_id,
                "name": p.name,
                "other": other,
                "stage": bid.status.label.name,
            }


def upcoming(save, club, day):
    for f in save.fixtures():
        if not f.date or f.date < day or f.played is not False:
            continue
        if f.home_club_uid == club and f.home_team_slot == 0:
            opponent = f.away_club_short_name or f.away_club_name
            venue = "home"
        elif f.away_club_uid == club and f.away_team_slot == 0:
            opponent = f.home_club_short_name or f.home_club_name
            venue = "away"
        else:
            continue
        if opponent:
            yield {
                "day": f.date,
                "opponent": opponent,
                "venue": "neutral" if f.is_neutral_venue else venue,
            }


def decode(path):
    import fmsave

    with warnings.catch_warnings():
        warnings.simplefilter("ignore", fmsave.UnknownBuildWarning)
        warnings.simplefilter("error", fmsave.ReaderCheckWarning)
        with fmsave.open(path, strict=True) as save:
            if save.info.game != "FM27":
                raise ValueError("Unexpected game")
            if save.info.build not in STEAM_BUILDS.values():
                raise UnverifiedBuild(save.info.build)
            day = save.info.game_date
            (manager,) = save.managed_clubs()
            uid = manager.club_uid
            club = next(c for c in save.clubs() if c.uid == uid)
            players = {p.uid: p for p in save.players()}
            roster = [row for p in players.values() if (row := member(p, uid, day))]
            if (
                not any(r["group"] == "first" for r in roster)
                or len({r["id"] for r in roster}) != len(roster)
                or any(not r["id"] or not r["name"] for r in roster)
            ):
                raise ValueError("Invalid managed roster")
            return {
                "day": day,
                "club": club.short_name,
                "clubId": club.unique_id,
                "build": save.info.build,
                "players": roster,
                **lineup(save, uid, players, roster),
                "offers": list(bids(save, uid, players)),
                "fixtures": sorted(upcoming(save, uid, day), key=lambda f: f["day"]),
            }


def response(path):
    """Keep private file names and parser exception text out of service diagnostics."""
    import fmsave

    try:
        return decode(path)
    except UnverifiedBuild as exc:
        return {"error": "unverified_build", "build": str(exc)}
    except (fmsave.ReaderCheckError, fmsave.ReaderCheckWarning):
        return {"error": "reader_check"}


if __name__ == "__main__":
    wheel = Path(__file__).with_name(WHEEL)
    if hashlib.sha256(wheel.read_bytes()).hexdigest() != SHA256:
        raise ValueError("Unexpected reader package")
    sys.path.insert(0, str(wheel))
    print(
        json.dumps(
            response(sys.argv[1]), default=dt.date.isoformat, separators=(",", ":")
        )
    )
