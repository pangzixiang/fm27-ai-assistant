export const statusNames = {
  Applied: "已生效",
  Rejected: "被拒绝",
  Cancelled: "已取消",
  Canceled: "已取消",
  Stale: "已失效",
  Unverified: "待核实",
  Failed: "失败",
  Processing: "处理中",
  PendingInGame: "等待游戏执行",
  PendingConfirmation: "待确认",
  UnknownOutcome: "结果未知",
};
export const season = (day) => {
  if (!day) return "";
  const year = Number(day.slice(0, 4)) - (day.slice(5, 7) < "07");
  return year + "/" + String(year + 1).slice(2);
};
export function score(m) {
  const parts = m.score?.match(/^(.*?)\s*(\d+)\s*[-–:]\s*(\d+)\s*(.*?)$/);
  if (!parts) return null;
  const [, home, a, b, away] = parts;
  if (home !== m.club && away !== m.club) return null;
  const [gf, ga] = home === m.club ? [+a, +b] : [+b, +a];
  return {
    home,
    away,
    a,
    b,
    gf,
    ga,
    result: gf === ga ? "平" : gf > ga ? "胜" : "负",
    venue: home === m.club ? "主" : "客",
  };
}
export function totals(rows) {
  const scores = rows
    .filter((m) => m.official === 1)
    .map(score)
    .filter(Boolean);
  const count = (label) => scores.filter((s) => s.result === label).length;
  return {
    played: scores.length,
    win: count("胜"),
    draw: count("平"),
    loss: count("负"),
    gf: scores.reduce((sum, v) => sum + v.gf, 0),
    ga: scores.reduce((sum, v) => sum + v.ga, 0),
  };
}
export function history(data) {
  const list = [...data.history];
  for (const m of data.matches.filter((m) => m.official === 1)) {
    if (!list.some((h) => h.club === m.club && h.season === season(m.day)))
      list.push({ club: m.club, season: season(m.day) });
  }
  return list.sort((a, b) => b.season.localeCompare(a.season));
}
export function summary(v) {
  const grade = [
    "—",
    "F",
    "E",
    "D",
    "C-",
    "C",
    "C+",
    "B-",
    "B",
    "B+",
    "A-",
    "A",
    "A+",
  ];
  const jobs = [
    "考察中",
    "岌岌可危",
    "非常不稳",
    "不稳",
    "稳定",
    "稳固",
    "非常稳固",
    "不可动摇",
  ];
  const word = (list, n) => list[n] ?? n ?? "未读到";
  return [
    word(grade, v.BoardConfidenceOverallGrade),
    word(jobs, v.JobSecurityStatus),
    v.BoardConfidenceOverallString,
    v.SupporterConfidenceOverallString,
  ];
}
export const players = (b) =>
  (b.players || []).map((row) =>
    Object.fromEntries(b.fields.split(",").map((k, i) => [k, row[i]])),
  );
export const latestBy = (items, key) => [
  ...new Map(items.map((r) => [key(r), r])).values(),
];
export const groupBy = (items, key) =>
  items.reduce((map, r) => {
    const k = key(r);
    if (!map.has(k)) map.set(k, []);
    map.get(k).push(r);
    return map;
  }, new Map());
export const clean = (x) =>
  typeof x === "object" && x != null
    ? JSON.stringify(x)
    : String(x ?? "—").replace(/\d+\.\d{3,}/g, (s) => Number(s).toFixed(2));
export function formation(s) {
  return String(s || "")
    .match(/(?<![\d-])[1-9](?:-[1-9]){1,5}(?![\d-])/g)
    ?.find(
      (shape) => shape.split("-").reduce((n, x) => n + Number(x), 0) === 10,
    );
}
export function phases(value) {
  const s = String(value || "").toUpperCase();
  const common = s.match(
    /(?:IP\s*\/\s*OOP|有球\s*\/\s*无球)\s*[:：=]?\s*([\d-]+)/,
  );
  if (common) return [formation(common[1]), formation(common[1])];
  return ["IP|有球", "OOP|无球"].map((label) => {
    const prefix = s.match(
      new RegExp("(?<![A-Z])(?:" + label + ")\\s*[:：=]?\\s*([\\d-]+)"),
    );
    const suffix = s.match(
      new RegExp("([\\d-]+)[^()/，,；;\\d]{0,20}[(（](?:" + label + ")[)）]"),
    );
    return formation(suffix?.[1] || prefix?.[1]);
  });
}
export const tacticName = (b) =>
  b.tacticSlots?.find((s) => s.slot === b.activeTacticSlot)?.name ??
  (b.activeTacticSlot != null ? "槽 " + b.activeTacticSlot : "未记录");
export function switches(samples) {
  let previous;
  const result = [];
  for (const s of samples) {
    if (![1, 2, 3].includes(s.slot) || s.minute == null) continue;
    if (previous && previous !== s.slot)
      result.push(s.minute + "′　槽 " + previous + " → " + s.slot);
    previous = s.slot;
  }
  return result.join("、") || (previous ? "未观察到切换" : "无战术采样");
}
