import { summarize } from "./coach.js";

export function plansFor(a, venue, band, state) {
  const games = a.games.filter(
    (g) =>
      (venue === "全部" || g.home === (venue === "主场")) &&
      (band === "全部" || band === (g.band || "未知")),
  );
  const groups = new Map();
  const attempts = new Set(games.map((g) => g.attempt));
  const full = state === "开场";
  const samples = full
    ? games.filter((g) => g.shape && g.red === false)
    : a.review.spells.filter(
        (s) => attempts.has(s.attempt) && s.state === state,
      );
  for (const row of samples) {
    const label = [
      row.shape,
      row.defence === row.shape ? null : "无球 " + row.defence,
      row.mentality,
    ]
      .filter(Boolean)
      .join(" · ");
    if (!groups.has(label)) groups.set(label, []);
    groups.get(label).push(row);
  }
  return [...groups.entries()]
    .map(([name, rows]) => {
      const games = new Set(rows.map((r) => r.attempt));
      if (full) {
        const stats = summarize(rows);
        return { name, games, net: stats.net, stats, small: stats.xgCount < 3 };
      }
      const minutes = rows.reduce((v, r) => v + r.end - r.start, 0);
      const net =
        (rows.reduce((v, r) => v + r.xg[0] - r.xg[1], 0) * 90) / minutes;
      return {
        name,
        games,
        net,
        minutes,
        small: minutes < 90 || games.size < 3,
      };
    })
    .sort(
      (a, b) =>
        Number(a.small) - Number(b.small) ||
        (b.net ?? -Infinity) - (a.net ?? -Infinity),
    );
}

export const topics = {
  opponent: "对手备战",
  changes: "临场指挥",
  plans: "战术排行",
  training: "训练趋势",
  minutes: "出场公平",
  growth: "球员成长",
  market: "引援复盘",
  room: "更衣室",
  trend: "执教趋势",
};
export const parts = {
  oop: "无球项目",
  role: "有球项目",
  focus: "附加专项",
  intensity: "强度",
};
