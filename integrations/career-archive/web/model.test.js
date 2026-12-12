import { test } from "node:test";
import assert from "node:assert/strict";
import {
  score,
  totals,
  formation,
  phases,
  switches,
  season,
  summary,
} from "./model.js";

test("only identified official scores enter the record", () => {
  const match = { score: "主队 4–2 客队", club: "客队", official: 1 };
  assert.equal(score(match).result, "负");
  const rows = [
    match,
    { ...match, club: "主队" },
    { ...match, score: "客队 5:0 主队", official: 0 },
    { ...match, club: "另一队" },
  ];
  assert.deepEqual(totals(rows), {
    played: 2,
    win: 1,
    draw: 0,
    loss: 1,
    gf: 6,
    ga: 6,
  });
});
test("season boundary and raw FM grade mappings", () => {
  assert.equal(season("2032-06-30"), "2031/32");
  assert.equal(season("2032-07-01"), "2032/33");
  assert.deepEqual(
    summary({ JobSecurityStatus: "5", BoardConfidenceOverallGrade: "7" }).slice(
      0,
      2,
    ),
    ["B-", "稳固"],
  );
});
test("do not invent a phase or accept a shape without ten outfield players", () => {
  assert.equal(formation("槽 1 = 3-4-3 后腰收缩"), "3-4-3");
  assert.equal(formation("4-4-3"), undefined);
  assert.deepEqual(phases("3-4-3"), [undefined, undefined]);
  assert.deepEqual(phases("有球 4-2-3-1 / 无球 4-1-4-1"), [
    "4-2-3-1",
    "4-1-4-1",
  ]);
  assert.deepEqual(phases("有球/无球 4-4-2"), ["4-4-2", "4-4-2"]);
});
test("only valid slot changes count", () => {
  assert.equal(
    switches([
      { slot: 1, minute: 0 },
      { slot: 0, minute: 35 },
      { slot: 1, minute: 60 },
      { slot: 3, minute: 70 },
    ]),
    "70′　槽 1 → 3",
  );
});
