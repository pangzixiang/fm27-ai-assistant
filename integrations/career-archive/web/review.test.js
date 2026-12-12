import assert from "node:assert/strict";
import { test } from "node:test";
import { plansFor } from "./review.js";

test("opening groups keep red cards out, score slices use time-weighted net xG", () => {
  const g = {
    attempt: "x",
    home: false,
    band: "中游",
    shape: "4-3-3",
    defence: "4-3-3",
    mentality: "均衡",
    gf: 2,
    ga: 1,
    xg: [2, 1],
    red: false,
  };
  const s = { ...g, start: 0, end: 10, xg: [0.3, 0.2], state: "领先" };
  const a = {
    games: [g, { ...g, attempt: "y", red: true }],
    review: { spells: [s, { ...s, start: 10, end: 30, xg: [0.1, 0.5] }] },
  };
  assert.equal(plansFor(a, "客场", "中游", "开场")[0].games.size, 1);
  assert.equal(plansFor(a, "主场", "全部", "开场").length, 0);
  assert.equal(plansFor(a, "客场", "中游", "落后").length, 0);
  const [row] = plansFor(a, "全部", "全部", "领先");
  assert.equal(row.minutes, 30);
  assert.equal(row.net.toFixed(1), "-0.9");
  assert.ok(row.small);
});
