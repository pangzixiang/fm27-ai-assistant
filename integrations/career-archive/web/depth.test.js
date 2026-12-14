import test from "node:test";
import assert from "node:assert/strict";
import { depth, scoreAt, expiring, withSavedTerms } from "./depth.js";

const person = (id, ratings, first = true, group = "first") => ({
  id,
  ratings,
  first,
  group,
});
const plan = (...keys) => ({ slots: keys.map((ip) => ({ ip, oop: ip })) });
const assigned = (result) =>
  result.rows.flatMap((r) => [...r.primary, ...r.cover].map((p) => p.id));

test("a shared replacement can cover exactly one vacancy", () => {
  const players = [
    person(1, { DL: 20 }),
    person(2, { DR: 20 }),
    person(3, { DL: 15, DR: 16 }),
  ];
  const result = depth({ players }, plan("DL", "DR"), 15, false);
  assert.equal(result.first, 2);
  assert.equal(result.second, 1);
  assert.deepEqual(result.shared, new Set([3]));
  assert.equal(new Set(assigned(result)).size, 3);
  assert.deepEqual(
    result.rows.map((r) => r.direct),
    [0, 0],
  );
  assert.equal(
    result.rows.reduce((n, r) => n + r.missing, 0),
    1,
  );
});

test("reallocate versatile players to cover two full teams with repeated slots", () => {
  const players = [
    person(1, { DC: 20, DM: 19 }),
    person(2, { DC: 19, DM: 20 }),
    person(3, { DC: 18 }),
    person(4, { DC: 18 }),
    person(5, { DC: 18 }),
    person(6, { DM: 18 }),
  ];
  const result = depth({ players }, plan("DC", "DC", "DM"), 18, false);
  assert.equal(result.first, 3);
  assert.equal(result.second, 3);
  assert.equal(new Set(assigned(result)).size, 6);
  assert.equal(result.rows[0].need, 2);
  assert.equal(result.rows[0].primary.length, 2);
});

test("the weaker phase limits eligibility, and loaned-out players stay out of both pools", () => {
  const slot = { ip: "MR", oop: "WBR" },
    shape = { slots: [slot] };
  const save = {
    players: [
      person(1, { MR: 20, WBR: 16 }),
      person(2, { MR: 20, WBR: 20 }, false, "other"),
      person(3, { MR: 20, WBR: 20 }, false, "loanOut"),
      person(4, { MR: 20 }),
    ],
  };
  assert.equal(scoreAt(save.players[0], slot), 16);
  assert.equal(scoreAt(save.players[3], slot), null);
  assert.equal(depth(save, shape, 18, false).first, 0);
  assert.deepEqual(assigned(depth(save, shape, 18, true)), [2]);
  assert.deepEqual(assigned(depth(save, shape, 15, true)).sort(), [1, 2]);
});

test("expiry uses the current parent contract and the date in the file", () => {
  const day = "2033-07-05";
  assert.ok(expiring({ end: "2034-06-30", nextEnd: "2037-06-30" }, day));
  for (const p of [
    {},
    { end: "2033-06-30" },
    { end: "2035-06-30", loanEnd: "2033-08-01" },
    { end: "2034-06-30", group: "loanIn" },
  ])
    assert.ok(!expiring(p, day));
});
test("dated academy rows use saved terms by ID and preserve later receipts", () => {
  const base = { asOf: "2033-07-05", expires: "2035-06-30", days: 725 };
  const academy = {
    players: [
      { ...base, id: 1 },
      { ...base, id: 2, asOf: "2033-07-09" },
      { ...base, id: 3 },
      { ...base, id: 4 },
    ],
  };
  const result = withSavedTerms(academy, {
    day: base.asOf,
    ends: { 1: "2038-06-30", 2: "2033-09-01", 3: null },
  });
  assert.equal(result.players[0].expires, "2038-06-30");
  assert.equal(result.players[0].days, 1821);
  assert.equal(result.players[1].expires, base.expires);
  assert.equal(result.players[2].days, null);
  assert.equal(result.players[3], academy.players[3]);
  assert.equal(academy.players[0].expires, base.expires);
});
