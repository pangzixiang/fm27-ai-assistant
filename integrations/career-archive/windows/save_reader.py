"""Read a private copy of one FM27 save. Only the managed club leaves the PC."""

import datetime as dt
import hashlib
import json
import sys
import warnings
from dataclasses import replace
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
    row = dict(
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
    # A home-grown relation can also be earned after a transfer. Even a sole
    # relation with no recorded arrival is only a clue, not proof of intake.
    if (
        group != "loanIn"
        and p.contract
        and p.contract.club_uid == club
        and p.home_grown_club_uids == (club,)
        and p.club_join_date is None
        and p.birth_date
    ):
        row["academyOrigin"] = "likely"
    return row


def season_rows(save, roster):
    """Use fmsave 0.21.0's player_season_history reader with scoped row decoding.

    Keep every player's selector in the ownership and archive checks. Extend the
    reader's existing exclusion set only for constructing the detailed records.
    Materializing every club instead would create over a million Python objects.
    """
    from fmsave import _save as fm

    context = save._context
    if fm.ARCHIVE_SECTION not in save._container_index.sections:
        raise fm.ReaderCheckError("Missing history archive")
    layout = fm.find_history_layout(save.info.build)
    index = fm.read_history_index(save._container_index, layout)
    players, clubs = save._season_players_and_clubs()
    selectors = context.cached_value(fm.HISTORY_SELECTORS_CACHE_KEY)
    omitted = context.cached_value(fm.OMITTED_HISTORY_SELECTORS_CACHE_KEY)
    if selectors is None or omitted is None:
        raise fm.ReaderCheckError("Missing history selectors")
    owners = {
        p.uid: fm.SeasonPlayer(
            p.uid, p.name, p.team_id, fm.GOALKEEPER_POSITION in p.natural_positions
        )
        for p in players
    }
    excluded = omitted.union(v for uid, v in selectors.items() if uid not in roster)
    stats = fm.find_season_stats_layout(save.info.build)
    # The FM27 archive omits both pressure fields, as in the full-table reader.
    stats = replace(
        stats,
        unsupported_fields=stats.unsupported_fields
        + ("pressures_attempted", "pressures_completed"),
    )
    with context.section(fm.ARCHIVE_SECTION) as archive:
        rows, checks = fm.build_history(
            index,
            archive,
            selectors,
            owners,
            clubs.team_to_club,
            clubs.club_by_uid,
            stats,
            save.info.file_name,
            layout,
            omitted_selectors=excluded,
        )
    save._enforce_checks((fm._checks.check_season_history(checks),))
    return rows


def club_history(rows, roster, day):
    """Group archived club statistics by their stored year, not transfer dates."""
    groups = {uid: {} for uid in roster}
    for row in rows:
        player = roster.get(row.player_uid)
        if player is None or row.kind not in {
            "league",
            "cup",
            "continental",
            "overall",
        }:
            continue
        year, club = row.season_year, row.club_short_name or row.club_name
        if (
            row.club_uid is None
            or not club
            or type(year) is not int
            or not 1000 <= year <= day.year
            or (player["birth"] and year < player["birth"].year)
        ):
            continue
        key = year, row.club_uid
        groups[row.player_uid].setdefault(key, []).append(row)

    history = {}
    for uid, seasons in groups.items():
        entries = []
        for (year, _), records in seasons.items():
            first = records[0]
            club = first.club_short_name or first.club_name
            league = [r for r in records if r.kind == "league" and r.team_slot == 0]
            apps = goals = None
            # Keep a unique first-team league line only. Never add cups,
            # international games, other squads or overlapping summaries.
            if len(league) == 1:
                line = league[0]
                counts = line.starts, line.substitute_appearances, line.goals
                if all(type(n) is int and n >= 0 for n in counts):
                    apps = line.starts + line.substitute_appearances
                    goals = line.goals
            entries.append({"year": year, "club": club, "apps": apps, "goals": goals})
        history[uid] = sorted(entries, key=lambda x: (-x["year"], x["club"]))
    return history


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
            managed = {
                p.uid: row for p in players.values() if (row := member(p, uid, day))
            }
            roster = list(managed.values())
            if (
                not any(r["group"] == "first" for r in roster)
                or len({r["id"] for r in roster}) != len(roster)
                or any(not r["id"] or not r["name"] for r in roster)
            ):
                raise ValueError("Invalid managed roster")
            data = {
                "day": day,
                "manager": {"name": manager.manager_name},
                "club": club.short_name,
                "clubId": club.unique_id,
                "build": save.info.build,
                "players": roster,
                **lineup(save, uid, players, roster),
                "offers": list(bids(save, uid, players)),
                "fixtures": sorted(upcoming(save, uid, day), key=lambda f: f["day"]),
            }

            try:
                history = club_history(season_rows(save, managed), managed, day)
            except (
                fmsave.ReaderCheckError,
                fmsave.ReaderCheckWarning,
                fmsave.UnsupportedGameError,
                ImportError,
                AttributeError,
            ):
                # Keep a verified roster usable if the optional archive is absent
                # or incompatible. A missing field is distinct from an empty list.
                return data
            for player_uid, entries in history.items():
                managed[player_uid]["clubHistory"] = entries
            return data


def response(path):
    """Keep private file names and parser exception text out of service diagnostics."""
    import fmsave

    try:
        return decode(path)
    except UnverifiedBuild as exc:
        return {"error": "unverified_build", "build": str(exc)}
    except (fmsave.ReaderCheckError, fmsave.ReaderCheckWarning):
        return {"error": "reader_check"}


def encode(data):
    # Windows-MCP caps the entire response (including file stamp) at 256,000.
    # Never truncate JSON or offer a partial season list as complete.
    payload = json.dumps(data, default=dt.date.isoformat, separators=(",", ":"))
    if len(payload) > 255000:
        for p in data.get("players", []):
            p.pop("clubHistory", None)
        payload = json.dumps(data, default=dt.date.isoformat, separators=(",", ":"))
    return payload


if __name__ == "__main__":
    wheel = Path(__file__).with_name(WHEEL)
    if hashlib.sha256(wheel.read_bytes()).hexdigest() != SHA256:
        raise ValueError("Unexpected reader package")
    sys.path.insert(0, str(wheel))
    print(encode(response(sys.argv[1])))
