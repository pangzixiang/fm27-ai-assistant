import React, { useState } from "react";
import { ChevronDown, Trophy } from "lucide-react";
import { Empty, Fixtures, More, Panel, Table } from "./common";
import {
  annotationText,
  filterGames,
  kindOf,
  kinds,
  nameOf,
} from "./competitions.js";

// Keep filters when opening a match and going back. Changing a filter needs no new API request.
function useQueryChoice(key, initial) {
  const [value, set] = useState(initial || "");
  return [
    value,
    (next) => {
      const url = new URL(window.location.href);
      if (next) url.searchParams.set(key, next);
      else url.searchParams.delete(key);
      window.history.replaceState(window.history.state, "", url);
      set(next);
    },
  ];
}

export function useGames(matches, p, key = "competition") {
  const [choice, choose] = useQueryChoice(key, p[key]);
  const options = Object.entries(kinds).filter(
    ([id]) => id === choice || matches.some((m) => kindOf(m) === id),
  );
  const names = [...new Set(matches.map(nameOf).filter(Boolean))];
  const valid =
    options.some(([id]) => id === choice) ||
    names.some((name) => "name:" + name === choice);
  const filter = valid ? choice : "";
  const control = matches.length > 0 && (
    <select
      className="competitionSelect"
      aria-label={key === "record" ? "本赛季战绩筛选" : "按赛事筛选比赛"}
      value={filter}
      onChange={(e) => choose(e.target.value)}
    >
      <option value="">全部赛事</option>
      {options.map(([id, label]) => (
        <option key={id} value={id}>
          {label}
        </option>
      ))}
      {!!names.length && (
        <optgroup label="具体赛事">
          {names.map((name) => (
            <option key={name} value={"name:" + name}>
              {name}
            </option>
          ))}
        </optgroup>
      )}
    </select>
  );
  const label = kinds[filter] || filter.slice(5) || "全部赛事";
  const games = filterGames(matches, filter);
  const cupParams =
    filter.startsWith("name:") && games.length && kindOf(games[0]) === "cup"
      ? { cup: label }
      : {};
  return { filter, control, label, games, cupParams };
}

export function Ranking({ rows, club }) {
  const [all, setAll] = useState(false);
  return (
    <div className={all ? "ranking expanded" : "ranking"}>
      <button
        className="rankColumns"
        aria-pressed={all}
        onClick={() => setAll(!all)}
      >
        {all ? "精简数据" : "全部数据"}
      </button>
      <Table
        cols={[
          "名次",
          "球队",
          "场",
          "胜",
          "平",
          "负",
          "进",
          "失",
          "净胜",
          "积分",
        ]}
        rows={[...rows]
          .sort((a, b) => a.position - b.position)
          .map((t) => [
            t.position,
            t.team,
            t.played,
            t.won,
            t.drawn,
            t.lost,
            t.goalsFor,
            t.goalsAgainst,
            t.goalDifference,
            <strong>{t.points}</strong>,
          ])}
        highlight={(r) => r[1] === club}
      />
    </div>
  );
}

function CupRow({ cup, open, toggle }) {
  const { name, matches, upcoming, stages, stats, table } = cup;
  const [results, setResults] = useState(false);
  const { win, draw, loss, gf, ga, played } = stats;
  const last = matches[0],
    next = upcoming[0];
  const note = last && annotationText(last);
  return (
    <div className="cupRow">
      <button
        className="cupSummary"
        aria-expanded={open}
        onClick={() => {
          setResults(false);
          toggle();
        }}
      >
        <span className="cupName">
          <Trophy size={18} aria-hidden="true" />
          <strong>{name}</strong>
          {table ? (
            <span className="phasePoints">
              第 {table.ours.position} 名 · {table.ours.played} 场{" "}
              {table.ours.points} 分
            </span>
          ) : (
            stages.map((s) => (
              <span key={s.phase} className="phasePoints">
                {s.phase} {s.played} 场 {s.points} 分
              </span>
            ))
          )}
        </span>
        <span className="cupRecord">
          {played ? (
            <>
              <strong>
                {win} 胜 {draw} 平 {loss} 负
              </strong>
              <small>
                进 {gf} 失 {ga}
              </small>
            </>
          ) : matches.length ? (
            "比分待核实"
          ) : (
            "待赛"
          )}
        </span>
        <span className="cupLatest">
          {last && (
            <span>
              <small>上场</small>
              {last.score}
            </span>
          )}
          {note && <span className="cupNote">赛报　{note}</span>}
          {next && (
            <span>
              <small>下场</small>
              {next.day}　{next.venue}对{next.opponent}
            </span>
          )}
        </span>
        <span className="cupToggle">
          {open ? "收起" : table ? "积分榜" : "详情"}
          <ChevronDown size={16} />
        </span>
      </button>
      {open && (
        <div className="cupDetails">
          {table && (
            <div className="cupTabs">
              <button aria-pressed={!results} onClick={() => setResults(false)}>
                积分榜
              </button>
              <button aria-pressed={results} onClick={() => setResults(true)}>
                赛程与赛果
              </button>
              {!results && (
                <small>
                  共 {table.rows.length} 队　更新于 {table.day}
                </small>
              )}
            </div>
          )}
          {table && !results ? (
            <Ranking rows={table.rows} club={table.ours.team} />
          ) : (
            <>
              {upcoming.length > 0 && (
                <div className="cupSchedule">
                  {upcoming.map((m) => (
                    <div key={m.day + m.opponent}>
                      <small>{m.day}</small>
                      <span>
                        {m.venue}对{m.opponent}
                      </span>
                      <small>待赛</small>
                    </div>
                  ))}
                </div>
              )}
              {matches.length > 0 && <Fixtures matches={matches} full />}
              {!table &&
                stages.map((s) => (
                  <small key={s.phase}>
                    {s.phase}按赛报可核对的 {s.played} 场计算，胜 3 分，平 1
                    分。
                  </small>
                ))}
              {matches.some((m) => m.annotation?.penalties) && (
                <small>胜平负按终场比分统计，点球大战单列。</small>
              )}
            </>
          )}
        </div>
      )}
    </div>
  );
}

export function Cups({ scope, p }) {
  const { club, term, cups } = scope;
  const [open, select] = useQueryChoice("cup", p.cup);
  return (
    <Panel
      title="杯赛"
      className="cups"
      aside={
        club &&
        term &&
        cups.some((c) => c.matches.length) && (
          <More to="season" params={{ club, season: term, competition: "cup" }}>
            {term}　{club}杯赛赛果
          </More>
        )
      }
    >
      {cups.length ? (
        cups.map((cup) => (
          <CupRow
            key={cup.name}
            cup={cup}
            open={open === cup.name}
            toggle={() => select(open === cup.name ? "" : cup.name)}
          />
        ))
      ) : (
        <Empty>本赛季还没有可查看的杯赛赛程或赛果。</Empty>
      )}
    </Panel>
  );
}
