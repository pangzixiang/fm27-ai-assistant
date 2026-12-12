export const periods = ["1–15", "16–30", "31–45", "46–60", "61–75", "76–90"];

export function sample(games, scope) {
  if (scope === "recent") return games.slice(-5);
  if (scope === "home" || scope === "away")
    return games.filter((g) => g.home === (scope === "home"));
  return games;
}

export function summarize(games) {
  const time = periods.map(() => [0, 0]);
  let covered = 0,
    wins = 0,
    draws = 0;
  for (const g of games) {
    wins += Number(g.gf > g.ga);
    draws += Number(g.gf === g.ga);
    if (!g.goals) continue;
    covered++;
    for (const [minute, side] of g.goals)
      time[Math.floor((minute - 1) / 15)][side]++;
  }
  const lines = [
    ["进球", (g) => [g.gf, g.ga]],
    ["射门", (g) => g.shots],
    ["射正", (g) => g.target],
    ["预期进球", (g) => g.xg],
  ].map(([label, get]) => {
    const rows = games.map(get).filter(Boolean);
    const means = [0, 1].map((i) =>
      rows.length
        ? rows.reduce((s, pair) => s + pair[i], 0) / rows.length
        : null,
    );
    return { label, means, n: rows.length };
  });
  const xg = lines.at(-1);
  const joint = games.filter((g) => g.xg && g.shots);
  const perShot = [0, 1].map((i) => {
    const shots = joint.reduce((s, g) => s + g.shots[i], 0);
    return shots ? joint.reduce((s, g) => s + g.xg[i], 0) / shots : null;
  });
  lines.push({ label: "每射门 xG", means: perShot, n: joint.length });
  return {
    time,
    covered,
    wins,
    draws,
    losses: games.length - wins - draws,
    lines,
    points: games.length ? (3 * wins + draws) / games.length : null,
    net: xg.n ? xg.means[0] - xg.means[1] : null,
    xgCount: xg.n,
  };
}

export function matchesInPeriod(games, index) {
  return games
    .flatMap((game) => {
      const events = game.goals?.filter(
        ([minute]) => Math.floor((minute - 1) / 15) === index,
      );
      return events?.length ? [{ game, events }] : [];
    })
    .reverse();
}
