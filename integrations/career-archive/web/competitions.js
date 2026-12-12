import { season, totals } from "./model.js";

export const kinds = {
  league: "联赛",
  cup: "杯赛",
  friendly: "热身赛",
  other: "其他赛事",
  unknown: "赛事未记录",
};
export const leagueName = (standing) => standing?.split("·")[0].trim() || "";
export const nameOf = (m) => m.competition?.trim() || "";

export function kindOf(m) {
  const name = nameOf(m);
  if (!name) return "unknown";
  if (name === leagueName(m.standing)) return "league";
  if (
    /友谊|热身|纪念赛|表演赛|季前赛|\b(friendly|friendlies|testimonial)\b/i.test(
      name,
    )
  )
    return "friendly";
  // European and Asian competitions can contain 联赛 even during the knockouts.
  if (
    /杯|盃|欧冠|欧联|欧协|欧罗巴|欧洲冠军|欧洲协会|亚冠|亚洲冠军|非洲冠军|北美冠军|美冠|大洋洲冠军|社区盾|慈善盾|\b(cup|copa|coppa|coupe|pokal|trophy|shield|champions league|europa league|conference league|libertadores|sudamericana)\b/i.test(
      name,
    )
  )
    return "cup";
  return "other";
}

export function filterGames(matches, choice, query = "") {
  const search = query.trim().toLowerCase();
  return matches.filter((m) => {
    const kind = kindOf(m);
    if (choice && choice !== kind && choice !== "name:" + nameOf(m))
      return false;
    return (
      !search ||
      [m.score, nameOf(m), kinds[kind], m.day, m.annotation?.round]
        .join(" ")
        .toLowerCase()
        .includes(search)
    );
  });
}

export function annotationText(m) {
  const a = m.annotation;
  if (!a) return "";
  return [
    (a.phase || "") + (a.round || ""),
    a.penalties && "点球 " + a.penalties,
    a.outcome,
  ]
    .filter(Boolean)
    .join(" · ");
}

// ReadUpcomingFixtures emits "home vs away (competition)" using the same team
// and competition names as the result. Ignore incomplete or unrelated fixtures.
function scheduledCup(slot, club, standing) {
  const parts = slot.sessionName?.match(/^(.+?) vs (.+?) \((.+)\)$/);
  if (!parts || slot.isMatchSlot === false) return;
  const [, home, away, competition] = parts;
  if (
    (home === club) === (away === club) ||
    kindOf({ competition, standing }) !== "cup"
  )
    return;
  return {
    competition: competition.trim(),
    day: slot.date,
    opponent: home === club ? away : home,
    venue: home === club ? "主场" : "客场",
  };
}

function stages(matches) {
  // A knockout game never contributes to a group/league phase, even in the same competition.
  return ["联赛阶段", "小组赛"].flatMap((phase) => {
    const games = matches.filter((m) => m.annotation?.phase === phase);
    const { played, win, draw } = totals(games);
    return played ? [{ phase, played, points: 3 * win + draw }] : [];
  });
}

export function standings(d, p = {}) {
  const board = d.board || {};
  const club =
    p.club || board.club || d.timeline.at(-1)?.club || d.matches[0]?.club;
  const current = club === board.club;
  const gameDay = current ? d.connection?.day || board.day : null;
  const term =
    p.season ||
    season(
      gameDay ||
        d.timeline.at(-1)?.day ||
        d.matches.find((m) => m.club === club)?.day,
    );
  const inSeason = (m) => m.club === club && season(m.day) === term;
  const snapshots = d.timeline.filter(
    (r) => inSeason(r) && r.kind === "standing",
  );
  const saved = d.matches.filter((m) => inSeason(m) && m.official === 1);
  const active = current && season(gameDay) === term;
  const branch =
    (active && board.branch) || snapshots.at(-1)?.branch || saved[0]?.branch;
  const ranks = snapshots.filter((r) => r.branch === branch);
  const matches = saved.filter((m) => m.branch === branch);
  const last = ranks.filter((r) => r.body.standing).at(-1);
  const division = leagueName(last?.body.standing);
  const full = ranks
    .filter(
      (r) =>
        r.body.leagueTable?.length && leagueName(r.body.standing) === division,
    )
    .at(-1);
  const feedback = d.timeline
    .filter(
      (r) =>
        inSeason(r) &&
        r.kind === "confidence" &&
        r.branch === branch &&
        r.day <= last?.day,
    )
    .at(-1);

  const groups = new Map();
  function cup(name) {
    if (!groups.has(name))
      groups.set(name, { name, matches: [], upcoming: [] });
    return groups.get(name);
  }
  for (const m of matches) {
    if (kindOf(m) === "cup" && nameOf(m) !== division)
      cup(nameOf(m)).matches.push(m);
  }
  const latest = ranks.at(-1);
  if (active) {
    // Only the newest schedule can supersede an earlier draw or a postponed fixture.
    for (const slot of latest?.body.upcoming || []) {
      if (
        !slot?.date ||
        slot.date < latest.day ||
        slot.date < gameDay ||
        season(slot.date) !== term
      )
        continue;
      const f = scheduledCup(slot, club, division);
      if (!f) continue;
      const same = (m) =>
        m.day === f.day &&
        m.opponent === f.opponent &&
        nameOf(m) === f.competition;
      if (matches.some(same)) continue;
      const { upcoming } = cup(f.competition);
      if (!upcoming.some(same)) upcoming.push(f);
    }
  }
  // A schedule and its tables are written together. The connection heartbeat
  // may still show yesterday until the next health check.
  const asOf = latest?.day || gameDay;
  for (const r of d.timeline) {
    if (
      r.kind !== "competition_table" ||
      !inSeason(r) ||
      r.branch !== branch ||
      (active && r.day > asOf)
    )
      continue;
    const { competition, rows } = r.body;
    const ours = rows?.find((t) => t.team === club);
    if (competition && competition !== division && ours && rows.length > 1)
      cup(competition).table = { day: r.day, rows, ours };
  }
  const cups = [...groups.values()].map(
    ({ name, matches, upcoming, table }) => ({
      table,
      name,
      matches,
      upcoming: upcoming.sort((a, b) => a.day.localeCompare(b.day)),
      stats: totals(matches),
      stages: stages(matches),
    }),
  );
  const league = matches.filter(
    (m) => division && nameOf(m) === division && m.day <= last.day,
  );
  return { club, term, last, full, feedback, cups, league };
}
