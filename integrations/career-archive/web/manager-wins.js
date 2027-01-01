// League winner lists may show only a month, whereas FM dates each milestone.
// Keep that date separate from the award period, even around New Year.
function seasonStart(value) {
  const m = /^(\d{4})[/-](\d{2}|\d{4})$/.exec(value);
  if (m && String(+m[1] + 1).endsWith(m[2])) return +m[1];
}

function milestone(row) {
  if (
    row.category !== "1" ||
    !row.club ||
    !/^\d{4}-\d\d-\d\d$/.test(row.date) ||
    /候选|提名|入围|名人堂|排行榜/.test(row.text + (row.detail || ""))
  )
    return;
  const { club, date, text } = row;
  const month = /^(1[0-2]|[1-9])月份的(.+月度最佳(?:主)?教练)$/.exec(text);
  if (month) {
    const recorded = new Date(date);
    const n = +month[1];
    if (
      !Number.isFinite(+recorded) ||
      recorded.toISOString().slice(0, 10) !== date ||
      ![n, (n % 12) + 1].includes(recorded.getUTCMonth() + 1)
    )
      return;
    const year =
      recorded.getUTCFullYear() -
      Number(n === 12 && recorded.getUTCMonth() === 0);
    return {
      club,
      date,
      title: month[2],
      period: n + "月",
      start: year - Number(n < 7),
    };
  }
  const annual = /^(\d{4}\/\d{2})年(.+最佳(?:主)?教练)$/.exec(text);
  if (annual)
    return {
      club,
      date,
      title: annual[2],
      period: annual[1],
      start: seasonStart(annual[1]),
    };
}

export function managerWins(profile) {
  const winners = profile?.wonAwards || [];
  const fallback = { rows: winners, complete: false };
  if (!profile?.jobs?.length || profile.jobsTruncated) return fallback;
  const jobs = new Map();
  const key = (club, start) => JSON.stringify([club, start]);
  for (const job of profile.jobs) {
    const start = seasonStart(job.year);
    if (!start || !job.club || !/^\d+$/.test(job.awards)) return fallback;
    const id = key(job.club, start);
    const prior = jobs.get(id);
    if (prior && prior.league !== job.league) return fallback;
    jobs.set(id, {
      league: job.league,
      remaining: (prior?.remaining || 0) + Number(job.awards),
    });
  }
  const rows = [];
  const seen = new Set();
  for (const item of profile.milestones || []) {
    const row = milestone(item);
    if (!row) continue;
    const id = JSON.stringify([row.club, row.start, row.period, row.title]);
    if (seen.has(id)) continue;
    seen.add(id);
    rows.push(row);
  }
  // A yearless winner must not collapse two dated wins in the same month
  // of different seasons. Preserve the league's own spelling of each period.
  for (const winner of winners) {
    const start = seasonStart(winner.period);
    const match = rows.find(
      (r) =>
        r.club === winner.club &&
        r.title === winner.title &&
        (start ? start === r.start : r.period === winner.period),
    );
    if (match) Object.assign(match, winner);
    else if (start) rows.push({ ...winner, start });
    else return fallback;
  }
  for (const row of rows) {
    const job = jobs.get(key(row.club, row.start));
    if (
      !job ||
      !job.remaining ||
      (row.league && job.league && row.league !== job.league)
    )
      return fallback;
    job.remaining--;
    row.league ||= job.league;
  }
  if ([...jobs.values()].some((job) => job.remaining)) return fallback;
  rows.sort(
    (a, b) => b.start - a.start || (b.date || "").localeCompare(a.date || ""),
  );
  return { rows, complete: true };
}
