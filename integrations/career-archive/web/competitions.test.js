import test from "node:test";
import assert from "node:assert/strict";
import {
  annotationText,
  filterGames,
  kindOf,
  standings,
} from "./competitions.js";

const club = "主队",
  branch = "a",
  day = "2032-11-01";
const board = { club, branch, day };
const standing = "甲级联赛 · 3";
const game = (competition, extra) => ({
  ...board,
  standing,
  competition,
  opponent: "访客",
  score: "主队 2-0 访客",
  official: 1,
  ...extra,
});
const slot = (sessionName, date = "2032-11-10") => ({
  date,
  sessionName,
  isMatchSlot: true,
});
const rank = (upcoming, extra) => ({
  ...board,
  kind: "standing",
  body: { standing, upcoming },
  ...extra,
});

test("actual division, continental league, domestic cups and non-competitive games stay distinct", () => {
  const matches = [
    "甲级联赛",
    "欧冠联赛",
    "足总杯",
    "友谊赛",
    "纪念赛",
    "邀请联赛",
    null,
  ].map((name) => game(name));
  assert.deepEqual(matches.map(kindOf), [
    "league",
    "cup",
    "cup",
    "friendly",
    "friendly",
    "other",
    "unknown",
  ]);
  assert.equal(kindOf(game("UEFA Champions League")), "cup");
  assert.equal(kindOf(game("亚洲冠军联赛", { standing: null })), "cup");
  assert.equal(kindOf(game("超级杯", { standing: "超级杯 · 1" })), "league");
  assert.deepEqual(filterGames(matches, "league"), matches.slice(0, 1));
  assert.deepEqual(filterGames(matches, "cup"), matches.slice(1, 3));
  assert.deepEqual(filterGames(matches, "name:足总杯", "访客"), [matches[2]]);
  assert.deepEqual(
    filterGames(matches, "friendly", "2032-11"),
    matches.slice(3, 5),
  );
  assert.deepEqual(filterGames(matches, "cup", "友谊"), []);
  assert.deepEqual(filterGames(matches, "unknown"), [matches[6]]);
});

test("only saved matches in this club, branch and season count, points require phase evidence", () => {
  const competition = "欧冠联赛",
    annotation = { phase: "联赛阶段", round: "第1轮" };
  const matches = [
    game(competition, { annotation }),
    game(competition, { annotation, score: "访客 1-1 主队" }),
    game(competition, {
      annotation: { round: "半决赛" },
      score: "主队 0-1 访客",
    }),
    game(competition),
    game("意大利杯", { score: "访客 2-1 主队" }),
    game("甲级联赛"),
    game("友谊赛"),
    ...[
      { official: 0 },
      { club: "B" },
      { branch: "b" },
      { day: "2032-06-30" },
    ].map((extra) => game(competition, { annotation, ...extra })),
  ];
  const s = standings({
    board,
    timeline: [rank([]), rank([], { branch: "b" })],
    matches,
  });
  assert.equal(s.last.branch, branch);
  assert.deepEqual(s.league, [matches[5]]);
  assert.equal(s.cups.length, 2);
  assert.deepEqual(s.cups[0].stats, {
    played: 4,
    win: 2,
    draw: 1,
    loss: 1,
    gf: 5,
    ga: 2,
  });
  assert.deepEqual(s.cups[0].stages, [
    { phase: "联赛阶段", played: 2, points: 4 },
  ]);
  assert.equal(s.cups[1].stats.loss, 1);
  assert.deepEqual(s.cups[1].stages, []);
});

test("only latest scheduled ties, including a newly drawn competition, deduplicated against results", () => {
  const cup = slot("主队 vs 访客 (足总杯)");
  const latest = rank([
    cup,
    cup,
    slot("访客 vs 主队 (超级杯)", "2032-11-15"),
    slot("主队 vs 访客 (超级杯)", day),
    slot("客队 vs 其他 (锦标杯)"),
    slot("主队 vs 访客 (友谊赛)"),
    slot("主队 vs 访客 (甲级联赛)"),
    slot("主队 vs 访客"),
    slot("主队 vs 访客 (往届杯)", "2032-10-28"),
    slot("主队 vs 访客 (跨季杯)", "2033-07-01"),
  ]);
  const timeline = [rank([slot("主队 vs 旧对手 (已改期杯)")]), latest];
  const { cups } = standings({ board, timeline, matches: [game("超级杯")] });
  assert.deepEqual(
    cups.map((c) => c.name),
    ["超级杯", "足总杯"],
  );
  assert.equal(cups[0].upcoming.length, 1);
  assert.equal(cups[0].upcoming[0].venue, "客场");
  assert.equal(cups[1].upcoming.length, 1);
  assert.equal(cups[1].upcoming[0].opponent, "访客");
  assert.equal(cups[1].stats.played, 0);
});

test("historical cups are available without any league snapshot and retain the shootout separately", () => {
  const past = game("西班牙国王杯", {
    day: "2031-12-02",
    branch: "past",
    score: "主队 2-2 访客",
    annotation: { round: "第4轮", penalties: "3-4", outcome: "出局" },
  });
  const { cups, last } = standings(
    {
      board,
      timeline: [rank([slot("主队 vs 访客 (足总杯)")])],
      matches: [game("欧冠联赛"), past],
    },
    { club, season: "2031/32" },
  );
  assert.equal(last, undefined);
  assert.equal(cups.length, 1);
  assert.deepEqual(cups[0].matches, [past]);
  assert.equal(cups[0].stats.draw, 1);
  assert.equal(annotationText(past), "第4轮 · 点球 3-4 · 出局");
});

test("native cup tables stay within the active club, season and branch and survive the knockout draw", () => {
  const ours = { team: club, position: 2, points: 10, played: 4 };
  const table = {
    ...board,
    day: "2032-10-29",
    kind: "competition_table",
    body: {
      competition: "欧冠联赛",
      rows: [{ team: "客队", position: 1 }, ours],
    },
  };
  const timeline = [
    table,
    rank([]),
    ...[
      { day: "2032-11-02" },
      { day: "2031-10-29" },
      { club: "B" },
      { branch: "b" },
    ].map((extra) => ({
      ...table,
      ...extra,
      body: { ...table.body, competition: "其他杯" },
    })),
  ];
  const { cups } = standings({
    board,
    timeline,
    matches: [game("欧冠联赛"), game("意大利杯")],
  });
  assert.equal(cups.length, 2);
  assert.equal(cups[0].table.ours, ours);
  assert.equal(cups[0].table.day, table.day);
  assert.equal(cups[1].table, undefined);
  assert.equal(
    standings({ board, timeline, matches: [] }).cups[0].table.rows.length,
    2,
  );
});

test("the latest schedule confirms the date before the connection heartbeat catches up", () => {
  const today = "2032-11-02";
  const timeline = [
    rank([], { day: today }),
    {
      ...board,
      day: today,
      kind: "competition_table",
      body: {
        competition: "欧冠联赛",
        rows: [{ team: club }, { team: "客队" }],
      },
    },
  ];
  const { cups } = standings({
    board,
    connection: { day },
    timeline,
    matches: [],
  });
  assert.equal(cups[0].table.day, today);
});
