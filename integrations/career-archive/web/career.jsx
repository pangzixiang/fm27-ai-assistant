import React, { useState } from "react";
import { ChevronRight, CalendarDays, Flag, ArrowUpRight } from "lucide-react";
import { ManagerProfile } from "./profiles";
import { CoachBrief } from "./coach.jsx";
import { Cups, Ranking, useGames } from "./competitions.jsx";
import { filterGames, kindOf, standings } from "./competitions.js";
import { score, history, season, summary, clean } from "./model";
import {
  Empty,
  Competition,
  Panel,
  Link,
  More,
  Table,
  Filter,
  Record,
  Fixtures,
  MatchLink,
  Pairs,
} from "./common";

function Ground() {
  return (
    <svg
      className="ground"
      viewBox="0 0 800 270"
      preserveAspectRatio="xMidYMax slice"
      aria-hidden="true"
    >
      <defs>
        <pattern id="stand" width="12" height="9" patternUnits="userSpaceOnUse">
          <path
            d="M1 2h6m0 5h3"
            stroke="#bbdbff"
            opacity=".32"
            strokeWidth="2"
          />
        </pattern>
        <pattern id="beam" width="36" height="28" patternUnits="userSpaceOnUse">
          <path
            d="M0 0l18 28L36 0z"
            fill="none"
            stroke="#99ceff"
            strokeWidth="1.8"
          />
        </pattern>
        <linearGradient id="veil">
          <stop stopColor="#102b68" />
          <stop offset="1" stopColor="#1b52ae" stopOpacity="0" />
        </linearGradient>
      </defs>
      <path fill="#2c62bf" d="M0 0H800V270H0Z" />
      <path d="M800 5Q610 100 360 71L0 21V270H800" fill="#214d9e" />
      <path d="M0 94Q570 180 800 47V203Q680 238 0 201Z" fill="url(#stand)" />
      <path
        d="M0 90Q570 180 800 47M0 148Q590 221 800 142M0 213Q700 242 800 206"
        fill="none"
        stroke="#7faef6"
        strokeWidth="4"
      />
      <g transform="rotate(-16 710 54)">
        <path d="M468 16H851V44H468Z" fill="url(#beam)" />
        <path d="M468 16H851M468 44H851" stroke="#d7eeff" strokeWidth="3" />
        <path
          stroke="#c7e2ff"
          strokeWidth="5"
          strokeDasharray="5 3"
          d="M477 53H844"
        />
      </g>
      <path d="M0 216H800V270H0" fill="#377cce" />
      <path
        d="M0 218H800M558 216L694 270M445 235q-17-16 120-15t127 15q4 15-119 14t-128-14Z"
        stroke="#b1d5ff"
        strokeWidth="1.5"
        fill="none"
      />
      <path d="M0 0H800V270H0Z" fill="url(#veil)" />
    </svg>
  );
}
function Hero({ m }) {
  const s = score(m);
  return (
    <MatchLink m={m} className="hero">
      <Ground />
      <div className="heroTop">
        <span>
          <Flag size={16} />
          最近正式赛果
        </span>
        <ArrowUpRight size={20} />
      </div>
      {s ? (
        <div className="score">
          <strong>{s.home}</strong>
          <b>
            {s.a}
            <em>:</em>
            {s.b}
          </b>
          <strong>{s.away}</strong>
        </div>
      ) : (
        <h2>{m.score}</h2>
      )}
      <div className="heroFoot">
        <time>{m.day}</time>
        <Competition m={m} />
      </div>
    </MatchLink>
  );
}
function Timeline({ items }) {
  return (
    <div className="timeline">
      {items.map((h) => (
        <Link
          className="tenure"
          to="season"
          key={h.season + h.club}
          params={{ club: h.club, season: h.season }}
        >
          <span>{h.season}</span>
          <div>
            <b>{h.club === "Unemployed" ? "待业" : h.club}</b>
            {h.summary && <p>{h.summary}</p>}
          </div>
          <ChevronRight size={16} />
        </Link>
      ))}
    </div>
  );
}
export function Home({ d, p }) {
  const [q, set] = useState("");
  const data = history(d),
    list = d.matches.filter((r) => r.official);
  const b = d.board || {},
    club = b.club || list[0]?.club;
  const period = season(d.connection?.day || b.day || list[0]?.day);
  const current = list.filter(
    (m) =>
      m.club === club &&
      (!b.branch || m.branch === b.branch) &&
      season(m.day) === period,
  );
  const record = useGames(current, p, "record");
  const results = useGames(d.matches, p);
  const filtered = filterGames(results.games, "", q);
  const visible = filtered.filter((m) => m.official);
  const waiting = filtered.filter((m) => !m.official);
  const game = b.next,
    latest = d.timeline
      .filter(
        (r) =>
          r.kind === "standing" &&
          (!b.branch || r.branch === b.branch) &&
          season(r.day) === period,
      )
      .at(-1);
  const upcoming =
    game?.opponent &&
    game.date >= (d.connection?.day || b.day || "") &&
    !list.some(
      (m) =>
        m.club === club && m.day === game.date && m.opponent === game.opponent,
    ) &&
    (!list[0] || game.date > list[0].day);
  return (
    <>
      <div className="grid overview">
        {list.length ? (
          <Hero m={list[0]} />
        ) : (
          <Panel>
            <Empty>正式赛果将在比赛结束并保存后显示。</Empty>
          </Panel>
        )}
        <Panel
          title={
            <More
              to="season"
              params={{
                season: period,
                club,
                ...(record.filter && { competition: record.filter }),
              }}
            >
              {period} 赛季
            </More>
          }
          aside={record.control}
        >
          <Record matches={record.games} />
          <Link className="rank" to="standings" params={record.cupParams}>
            <span>
              {record.filter === "cup" || record.cupParams.cup
                ? "查看" + record.label + "赛程与赛果"
                : latest?.body.standing
                    ?.replace(" · ", "　第 ")
                    ?.replace(/第 (\d+)$/, "第 $1 名") || "积分榜与杯赛"}
            </span>
            <ChevronRight size={15} />
          </Link>
        </Panel>
      </div>
      {(upcoming || d.save || d.coach) && (
        <section className="panel homeBrief">
          {(upcoming || d.save) && (
            <div className="next">
              {upcoming && (
                <>
                  <CalendarDays size={18} aria-hidden="true" />
                  <strong>下场</strong>
                  <time>{game.date}</time>
                  <b>{game.opponent}</b>
                  <span>
                    {game.competition}　
                    {{ home: "主场", away: "客场" }[game.venue] || game.venue}
                  </span>
                  <More to="tactics">备战</More>
                </>
              )}
              {d.save && (
                <div className="saveHome">
                  <More to="save" params={{ tab: "fixtures" }}>
                    赛程
                  </More>
                  <More to="save">阵容深度</More>
                  <small>
                    存档 {d.save.day}　{d.save.count} 人
                  </small>
                </div>
              )}
            </div>
          )}
          <CoachBrief d={d} />
        </section>
      )}
      <ManagerProfile d={d} />
      <div className="grid bodyGrid">
        <Panel title="比赛记录" aside={results.control}>
          <div className="matchSearch">
            <Filter value={q} set={set} placeholder="球队、赛事或日期" />
            <small aria-live="polite">{visible.length} 场已归档</small>
          </div>
          {visible.length ? (
            <Fixtures matches={visible} key={results.filter} />
          ) : (
            <Empty>没有符合条件的正式赛果。</Empty>
          )}
          {waiting.length > 0 && (
            <details>
              <summary>待核对正式存档　{waiting.length}</summary>
              <Fixtures matches={waiting} />
            </details>
          )}
        </Panel>
        <Panel
          title="执教履历"
          aside={
            <span className="muted">
              {new Set(data.map((h) => h.season)).size} 个赛季
            </span>
          }
        >
          <Timeline items={data} />
        </Panel>
      </div>
    </>
  );
}
function Progress({ rows }) {
  const points = [0];
  for (const r of [...rows].reverse()) {
    const s = score(r);
    if (s && kindOf(r) === "league")
      points.push(points.at(-1) + (s.gf > s.ga ? 3 : s.gf === s.ga ? 1 : 0));
  }
  if (points.length === 1) return null;
  const pairs = points.map((p, i) => [
    (i * 550) / (points.length - 1) + 10,
    125 - (p * 110) / (points.at(-1) || 1),
  ]);
  return (
    <Panel title="联赛累计积分" aside={<b>{points.at(-1)} 分</b>}>
      <svg
        viewBox="0 0 580 145"
        className="chart"
        role="img"
        aria-label={points.join("、")}
      >
        {[15, 70, 125].map((y) => (
          <path
            key={y}
            d={"M10 " + y + "h550"}
            stroke="#dbe4f2"
            strokeDasharray="4 5"
          />
        ))}
        <polyline
          points={pairs.join(" ")}
          fill="none"
          stroke="#2459c7"
          strokeWidth="3"
        />
        {pairs.map(([x, y], i) => (
          <circle key={i} cx={x} cy={y} r="4" fill="#2459c7">
            <title>
              第 {i} 场　{points[i]} 分
            </title>
          </circle>
        ))}
      </svg>
      <small>
        只统计已归档且赛事与联赛名称一致的 {points.length - 1} 场比赛。
      </small>
    </Panel>
  );
}
export function Season({ d, p }) {
  const params = { club: p.club, season: p.season };
  const matches = d.matches.filter(
    (m) => m.club === p.club && season(m.day) === p.season,
  );
  const results = useGames(matches, p);
  const h = history(d).find((h) => h.club === p.club && h.season === p.season);
  const ranks = d.timeline.filter(
    (r) => r.kind === "standing" && r.body.standing,
  );
  return (
    <>
      <Panel title={p.season + "　" + p.club}>
        <div className="actions">
          <More to="standings" params={{ ...params, ...results.cupParams }}>
            积分榜与杯赛
          </More>
          <More to="transfers" params={params}>
            赛季转会
          </More>
          <More to="confidence" params={params}>
            董事会与帅位
          </More>
        </div>
        {h?.summary && <p>{h.summary}</p>}
        {h?.source && (
          <details>
            <summary>摘要依据</summary>
            {clean(h.source)}
          </details>
        )}
      </Panel>
      <div className="grid">
        <div>
          <Panel title="正式赛果" aside={results.control}>
            <Fixtures matches={results.games} full />
          </Panel>
        </div>
        <div>
          <Panel title="赛季战绩" aside={<small>{results.label}</small>}>
            <Record matches={results.games} />
          </Panel>
          <Progress rows={matches} />
          <Panel title="排名变化">
            <Table
              cols={["日期", "联赛排名"]}
              rows={ranks
                .filter(
                  (r, i) => r.body.standing !== ranks[i - 1]?.body.standing,
                )
                .reverse()
                .map((r) => [r.day, r.body.standing])}
            />
          </Panel>
        </div>
      </div>
    </>
  );
}
export function Standings({ d, p }) {
  const scope = standings(d, p);
  return (
    <>
      <Cups scope={scope} p={p} />
      {scope.last ? (
        <League scope={scope} />
      ) : (
        <Panel title="联赛积分榜">
          <Empty>该赛季尚无联赛排名记录。</Empty>
        </Panel>
      )}
    </>
  );
}
function League({ scope }) {
  const { last, full, feedback, club, term, league } = scope;
  const { day } = last;
  const comp = last.body.standing.split("·")[0].trim();
  return (
    <Panel
      title={term + "　" + comp}
      aside={
        <div className="actions">
          <More
            to="season"
            params={{ club, season: term, competition: "league" }}
          >
            联赛赛果
          </More>
          <More to="confidence" params={{ club, season: term }}>
            董事会与帅位
          </More>
        </div>
      }
    >
      <p>
        {club}　{last.body.standing}　{day}
      </p>
      {feedback && (
        <p>
          董事会 {summary(feedback.body)[0]}　帅位{summary(feedback.body)[1]}　
          <small>{feedback.day}</small>
        </p>
      )}
      {full ? (
        <>
          {day !== full.day && <p>全联赛最近更新于 {full.day}</p>}
          <Ranking rows={full.body.leagueTable} club={club} />
        </>
      ) : (
        <>
          <Empty>当前快照仅有本队名次。下面统计已归档的联赛比赛。</Empty>
          <Record matches={league} />
        </>
      )}
    </Panel>
  );
}
export function Confidence({ d, p }) {
  const records = d.timeline.filter((r) => r.kind === "confidence");
  const last = records.at(-1),
    term = p.season || season(last?.day);
  const expectations = d.timeline
    .filter(
      (r) =>
        r.kind === "expectations" &&
        (!last || r.branch === last.branch) &&
        (!term || season(r.day) === term),
    )
    .at(-1);
  const b = last?.body || {},
    [grade, job, board, fans] = summary(b);
  const changes = records
    .filter((r) => r.branch === last.branch && season(r.day) === term)
    .map((r) => [r.day, ...summary(r.body)])
    .filter((r, i, a) => !i || r.slice(1).join() !== a[i - 1].slice(1).join())
    .reverse();
  return (
    <>
      {last ? (
        <Panel
          title={last.club + "　" + term}
          aside={<small>{last.day}</small>}
        >
          <Pairs
            items={[
              ["董事会满意度", grade + "　" + (board || "")],
              ["帅位稳定性", job],
              ["球迷满意度", fans],
            ]}
          />
        </Panel>
      ) : (
        <Panel>
          <Empty>该任期还没有评价记录。</Empty>
        </Panel>
      )}
      <div className="grid half">
        <Panel title="董事会目标与期望">
          {expectations ? (
            <>
              <small>
                {expectations.day}　{expectations.body.source}
              </small>
              <Pairs items={expectations.body.sections} />
            </>
          ) : (
            <Empty>该任期尚无已归档目标。</Empty>
          )}
        </Panel>
        <Panel title="分项评价">
          <Pairs
            items={[
              ["比赛表现", b.BoardMatchString],
              ["阵容管理", b.BoardSquadConfidenceString],
              ["战术", b.BoardTacticsString],
              ["转会", b.BoardTransferConfidenceOverallSummaryText],
              ["俱乐部愿景", b.BoardVisionString],
              ["俱乐部文化", b.BoardCultureProgressString],
            ]}
          />
        </Panel>
      </div>
      {changes.length > 1 && (
        <Panel title="本赛季评价变化">
          <Table
            cols={["日期", "评级", "帅位", "董事会", "球迷"]}
            rows={changes}
          />
        </Panel>
      )}
    </>
  );
}
export function Stories({ d }) {
  const [q, set] = useState("");
  const wins = d.matches
    .map((m) => [m, score(m)])
    .filter(([, s]) => s?.result === "胜");
  const best = Math.max(...wins.map(([, s]) => s.gf - s.ga));
  const stories = [...d.stories]
    .reverse()
    .filter((r) => [r.day, r.body.title, r.body.summary].join(" ").includes(q));
  return (
    <div className="grid">
      <Panel
        title="生涯故事"
        aside={<Filter value={q} set={set} placeholder="查找故事" />}
      >
        {stories.map((r) => (
          <article className="story" key={r.id}>
            <small>
              {r.day}　{r.club}
            </small>
            <h3>{r.body.title || "里程碑"}</h3>
            <p>{r.body.summary}</p>
            {d.matches
              .filter((m) => m.day === r.day && r.club === m.club)
              .map((m) => (
                <MatchLink key={m.attempt} m={m} />
              ))}
          </article>
        ))}
        {!stories.length && <Empty />}
      </Panel>
      <Panel title="已归档最大净胜球">
        <Fixtures
          matches={wins.filter(([, s]) => s.gf - s.ga === best).map(([m]) => m)}
        />
      </Panel>
    </div>
  );
}
