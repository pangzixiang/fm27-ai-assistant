import test from "node:test";
import assert from "node:assert/strict";
import { transferSeasons } from "./transfers.js";

const club = "主队",
  branch = "one";
const day = "2032-06-16";
const row = (at, body, extra = {}) => ({
  kind: "transfer",
  branch,
  club,
  day,
  at,
  body,
  ...extra,
});
const buy = { short: "甲乙", direction: "buy", mid: "11", other: null };
const detail = {
  ...buy,
  type: "detail",
  name: "李·甲乙",
  other: "东城",
  effective: "2032-07-01",
  ceiling: "€400万",
};
const reply = { ...buy, type: "confirmed" };
const bid = { type: "bid", name: "李·甲乙", other: "东城", fee: "€250万" };
const sale = {
  type: "confirmed",
  short: "甲乙",
  direction: "sell",
  other: "西队",
  mid: "13",
};
const squad = (at, date, people, extra = {}) =>
  row(
    at,
    { fields: "id,name,status", players: people, total: people.length },
    { kind: "squad", day: date, ...extra },
  );
const before = squad(1, "2032-06-03", [
  [1, "李·甲乙"],
  [2, "王五"],
]);
const after = squad(5, "2032-07-03", [
  [2, "王五"],
  [3, "马冬"],
]);
const build = (transfers, squads = [], extra = {}) =>
  transferSeasons({
    board: { club, branch, day: "2032-07-05" },
    transfers,
    squads,
    windows: [],
    ...extra,
  });
const all = (...args) => build(...args).flatMap((g) => [...g.buys, ...g.sales]);

test("an accepted bid or roster changes alone are not transfers", () => {
  assert.deepEqual(all([row(1, bid), row(2, detail)], [before, after]), []);
  assert.deepEqual(all([row(1, bid), row(2, reply)]), []);
  assert.deepEqual(
    all([row(1, detail), row(2, reply, { branch: "other" })]),
    [],
  );
  assert.deepEqual(all([row(1, detail), row(2, reply, { club: "别队" })]), []);
});

test("signing date, transfer date, expiry, fee and deduplication are independent", () => {
  const rows = [
    row(1, bid),
    row(2, { ...bid, fee: "€1" }, { branch: "other" }),
    row(3, detail),
    row(4, reply),
    row(5, reply),
    row(6, detail),
  ];
  const pending = build(rows, [], { board: { club, branch, day } }).find(
    (g) => g.year === "2032/33",
  );
  assert.equal(pending.pending.length, 1);
  assert.equal(pending.buys.length, 0);
  const [group] = build(rows);
  assert.equal(group.year, "2032/33");
  assert.equal(group.buys.length, 1);
  const card = group.buys[0];
  assert.equal(card.day, "2032-07-01");
  assert.deepEqual(card.fees, [
    ["议定", "€250万"],
    ["最高", "€400万"],
  ]);
  assert.equal(card.id, undefined);
  for (const wrong of [
    row(1, bid, { day: "2032-01-01" }),
    row(1, { ...bid, other: "西城" }),
    row(1, bid, { branch: "other" }),
  ]) {
    const [move] = all([wrong, row(3, detail), row(4, reply)]);
    assert.deepEqual(move.fees, [["最高", "€400万"]]);
  }
});

test("a headline needs a unique, verifiable roster change or a matching player mail", () => {
  const rows = [row(3, sale)];
  const [card] = all(rows, [before, after]);
  assert.equal(card.name, "李·甲乙");
  assert.equal(card.id, 1);
  assert.equal(card.direction, "sell");
  assert.equal(card.day, day);
  assert.deepEqual(card.fees, []);
  for (const list of [
    [before],
    [before, { ...after, branch: "test" }],
    [before, { ...after, body: { ...after.body, total: 20 } }],
    [before, squad(5, "2032-07-03", [[1, "李·甲乙"]])],
    [
      squad(1, "2032-06-01", [
        [1, "李·甲乙"],
        [6, "马·甲乙"],
      ]),
      after,
    ],
    [squad(1, "2032-06-01", [[1, "李·甲乙", "loan,first_team"]]), after],
  ]) {
    assert.deepEqual(all(rows, list), []);
  }
  for (const blocked of [
    { type: "excluded", mid: sale.mid },
    { ...detail, mid: sale.mid },
  ]) {
    assert.deepEqual(all([row(2, blocked), ...rows], [before, after]), []);
  }
});

test("loans stay separate from sales, and two spells with the same team remain distinct", () => {
  const loan = { ...sale, direction: "loanOut" };
  const result = build(
    [
      row(3, loan),
      row(4, loan),
      row(5, { ...loan, mid: "16" }, { day: "2032-06-29" }),
    ],
    [before, after],
  );
  const group = result.find((g) => g.year === "2031/32");
  assert.equal(group.loans.length, 2);
  assert.equal(group.sales.length, 0);
});

test("a verified player can link to the archive, a career note alone cannot create a signing", () => {
  const story = row(
    1,
    {
      title: "自由身签下甲乙",
      summary: "从东城自由身签下甲乙",
      players: ["李·甲乙"],
    },
    { kind: "story" },
  );
  const moved = squad(5, "2032-07-03", [
    [1, "李·甲乙"],
    [3, "马冬"],
  ]);
  assert.deepEqual(all([story], [moved]), []);
  const [card] = all(
    [story, row(2, { ...detail, other: null, ceiling: null }), row(4, reply)],
    [moved],
  );
  assert.equal(card.id, 1);
  assert.equal(card.other, "东城");
  assert.deepEqual(card.fees, [["纪事", "免签"]]);
});

test("one season can include two clubs and operations pagination never changes the ledger", () => {
  const data = [
    row(3, detail),
    row(4, reply),
    row(
      5,
      { ...sale, type: "detail", name: "王·甲乙", initial: "€30万" },
      { branch: "two", club: "二队", day: "2032-09-02" },
    ),
    row(6, sale, { branch: "two", club: "二队", day: "2032-09-02" }),
  ];
  const groups = build(data, [], { operations: { page: 4, items: [] } });
  assert.deepEqual(
    groups.map((g) => [g.club, g.buys.length, g.sales.length]),
    [
      [club, 1, 0],
      ["二队", 0, 1],
    ],
  );
  assert.deepEqual(groups[1].sales[0].fees, [["首付", "€30万"]]);
});
