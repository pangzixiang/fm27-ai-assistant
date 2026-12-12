import test from "node:test";
import assert from "node:assert/strict";
import { sample, summarize, matchesInPeriod } from "./coach.js";

const games = [
  { home: true, gf: 0, ga: 0, goals: [], xg: [0, 0], shots: [0, 0] },
  {
    home: false,
    gf: 1,
    ga: 2,
    goals: [
      [15, 0],
      [16, 1],
      [90, 1],
    ],
    xg: [1, 2],
    shots: [10, 15],
  },
  { home: true, gf: 2, ga: 1, goals: null, xg: null, shots: [5, 5] },
];
test("verified scoreless games count, missing timelines and missing xG are separate gaps", () => {
  const s = summarize(games);
  assert.equal(s.covered, 2);
  assert.deepEqual(s.time, [
    [1, 0],
    [0, 1],
    [0, 0],
    [0, 0],
    [0, 0],
    [0, 1],
  ]);
  assert.equal(s.net, -0.5);
  assert.equal(s.points, 4 / 3);
  assert.deepEqual(s.lines.at(-1).means, [0.1, 2 / 15]);
  assert.deepEqual(summarize([games[0]]).lines.at(-1).means, [null, null]);
  assert.equal(summarize([games[2]]).net, null);
  assert.deepEqual(matchesInPeriod(games, 5), [
    { game: games[1], events: [[90, 1]] },
  ]);
});
test("venue and recent filters preserve chronological order without altering archive", () => {
  const full = [...games, ...games];
  assert.deepEqual(sample(full, "recent"), full.slice(1));
  assert.equal(sample(full, "home").length, 4);
  assert.deepEqual(sample(games, "away"), [games[1]]);
  assert.equal(summarize([]).points, null);
  assert.equal(full.length, 6);
});
