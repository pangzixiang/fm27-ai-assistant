import test from "node:test";
import assert from "node:assert/strict";
import { managerWins } from "./manager-wins.js";

const team = { club: "海港", league: "海岸联赛" };
const title = "海岸联赛月度最佳主教练";
const annual = "海岸联赛年度最佳教练";
const job = (year, awards) => ({ ...team, year, awards: String(awards) });
const event = (date, text) => ({ club: team.club, category: "1", date, text });
function sample() {
  return {
    jobs: [
      job("2003/04", 2),
      job("2002/03", 1),
      job("2001/02", 0),
      job("2001/02", 1),
    ],
    wonAwards: [
      { ...team, title, period: "12月" },
      { ...team, title: annual, period: "2003-2004" },
      { ...team, title: annual, period: "2001-2002" },
    ],
    milestones: [
      event("2004-05-01", "2003/04年" + annual),
      event("2004-01-01", "12月份的" + title),
      event("2003-01-01", "12月份的" + title),
      event("2003-01-01", "12月份的" + title),
      event("2002-05-01", "2001/02年" + annual + "候选名单"),
      event("2003-04-01", "2002/03年" + annual + "提名"),
      event("2004-02-01", "进入主帅名人堂"),
      { ...event("2004-04-01", "3月份的" + title), category: "2" },
    ],
    wonAwardsTruncated: true,
    milestonesTruncated: true,
  };
}

test("League winners and milestones count each season once and retain original periods and dates", () => {
  const input = sample(),
    copy = structuredClone(input);
  const { rows, complete } = managerWins(input);
  assert.ok(complete);
  assert.deepEqual(
    rows.map((r) => [r.title, r.period, r.date]),
    [
      [annual, "2003-2004", "2004-05-01"],
      [title, "12月", "2004-01-01"],
      [title, "12月", "2003-01-01"],
      [annual, "2001-2002", undefined],
    ],
  );
  assert.ok(
    rows.every((r) => r.league === team.league && r.club === team.club),
  );
  assert.deepEqual(input, copy);
});

test("An identical total cannot compensate for an unsupported season, team or award", () => {
  for (const change of [
    (p) => {
      p.jobs[1].awards = "0";
      p.jobs[0].awards = "3";
    },
    (p) => {
      p.jobs[1].club = "另一队";
    },
    (p) => {
      p.wonAwards[1].title = "同届其他最佳教练";
    },
    (p) => {
      p.wonAwards[0].period = "11月";
    },
    (p) => {
      p.jobsTruncated = true;
    },
    (p) => {
      p.jobs[1].awards = null;
    },
    (p) => {
      p.milestones = p.milestones.filter((r) => r.date !== "2003-01-01");
    },
    (p) => {
      p.wonAwards[1].league = "另一联赛";
    },
  ]) {
    const input = sample();
    change(input);
    assert.deepEqual(managerWins(input), {
      complete: false,
      rows: input.wonAwards,
    });
  }
});

test("No month awards are invented from incomplete dates or nominations", () => {
  for (const patch of [
    { date: "12月" },
    { date: "2003-02-31" },
    { date: "2004-05-21" },
    { detail: "入围名单" },
    { text: "12月份的" + title + "候选名单" },
    { category: "3" },
    { text: "12月份的名人堂月度最佳教练" },
  ]) {
    const input = sample();
    Object.assign(input.milestones[1], patch);
    assert.equal(managerWins(input).complete, false);
  }
});
