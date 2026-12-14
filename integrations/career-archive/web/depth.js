export const labels = {
  GK: "门将",
  DL: "左后卫",
  DC: "中后卫",
  DR: "右后卫",
  WBL: "左翼卫",
  DM: "后腰",
  WBR: "右翼卫",
  ML: "左前卫",
  MC: "中前卫",
  MR: "右前卫",
  AML: "左边锋",
  AMC: "前腰",
  AMR: "右边锋",
  ST: "中锋",
};
export const positions = Object.keys(labels);

export function expiring(p, day) {
  if (!p.end || p.group === "loanIn") return false;
  const days = (Date.parse(p.end) - Date.parse(day)) / 86400000;
  return days >= 0 && days <= 365;
}

export function scoreAt(p, slot) {
  const a = p?.ratings[slot.ip],
    b = p?.ratings[slot.oop];
  return a && b ? Math.min(a, b) : null;
}

// Fill one XI before trying the second. An augmenting path can move a
// versatile player to another seat without losing an already filled seat.
export function depth(save, plan, min, includeYouth) {
  const rows = [];
  for (const slot of plan.slots) {
    let row = rows.find((r) => r.ip === slot.ip && r.oop === slot.oop);
    if (!row) {
      row = {
        ...slot,
        label:
          labels[slot.ip] +
          (slot.ip === slot.oop ? "" : " → " + labels[slot.oop]),
        need: 0,
        primary: [],
        cover: [],
      };
      const fit = save.players
        .filter((p) => p.group !== "loanOut" && scoreAt(p, slot) >= min)
        .sort(
          (a, b) =>
            scoreAt(b, slot) - scoreAt(a, slot) ||
            Number(b.first) - Number(a.first) ||
            a.id - b.id,
        );
      row.youth = fit.filter((p) => !p.first);
      row.choices = includeYouth ? fit : fit.filter((p) => p.first);
      rows.push(row);
    }
    row.need++;
  }
  const used = new Map();
  function place(seat, visited) {
    const open = seat.row.choices.find((p) => !used.has(p.id));
    if (open) {
      used.set(open.id, seat);
      return true;
    }
    for (const p of seat.row.choices) {
      if (visited.has(p.id)) continue;
      visited.add(p.id);
      const other = used.get(p.id);
      if (!other || place(other, visited)) {
        used.set(p.id, seat);
        return true;
      }
    }
    return false;
  }
  const order = [...rows].sort(
    (a, b) => a.choices.length / a.need - b.choices.length / b.need,
  );
  const seats = order.flatMap((row) => Array(row.need).fill(row));
  for (const side of ["primary", "cover"]) {
    for (const row of seats) place({ row, side }, new Set());
  }
  const shared = new Set();
  for (const row of rows) {
    for (const p of row.choices) {
      const assignment = used.get(p.id);
      if (assignment?.row === row) row[assignment.side].push(p);
      if (rows.some((r) => r !== row && r.choices.includes(p)))
        shared.add(p.id);
    }
    row.missing = row.need * 2 - row.primary.length - row.cover.length;
    row.direct = Math.max(0, row.need * 2 - row.choices.length);
  }
  const first = rows.reduce((n, r) => n + r.primary.length, 0);
  return { rows, first, second: used.size - first, shared };
}

// Only project the saved terms into the dashboard. Keep past advice and the
// underlying game receipts intact, including reads newer than this file.
export function withSavedTerms(academy, save) {
  if (!academy || !save) return academy;
  return {
    ...academy,
    players: academy.players.map((p) => {
      if (p.asOf > save.day || !Object.hasOwn(save.ends, p.id)) return p;
      const expires = save.ends[p.id];
      return {
        ...p,
        expires,
        savedDay: save.day,
        days: expires
          ? (Date.parse(expires) - Date.parse(save.day)) / 86400000
          : null,
      };
    }),
  };
}
