import { useGames } from "./competitions.jsx";
import React, { useState } from "react";
import {
  players,
  latestBy,
  score,
  clean,
  groupBy,
  formation,
  phases,
  switches,
  statusNames,
} from "./model";
import {
  Panel,
  Empty,
  More,
  Filter,
  Table,
  PlayerLink,
  MatchLink,
  Fixtures,
  Pairs,
} from "./common";
import { SavedPlayer, SavedRoster, SaveOffers } from "./save";
import { TransferLedger } from "./transfer-ledger";
import { PlayerProfile } from "./profiles";
import { PlayerToday } from "./coach.jsx";
import { Operations, Receipts } from "./operations";

function Pitch({ shape }) {
  if (!shape) return <Empty>尚未记录该阶段的站位。</Empty>;
  const lines = [1, ...shape.split("-").map(Number)];
  return (
    <svg
      viewBox="0 0 500 310"
      className="pitch"
      role="img"
      aria-label={shape + "，从左向右进攻，含门将十一人"}
    >
      <rect width="500" height="310" rx="14" fill="#106554" />
      {[0, 1, 2, 3, 4].map((i) => (
        <rect
          key={i}
          x={10 + i * 96}
          y="10"
          width="48"
          height="290"
          fill="#167661"
        />
      ))}
      <g stroke="#85c6ae" strokeWidth="1.6" fill="none">
        <rect x="10" y="10" width="480" height="290" />
        <path d="M250 10v290M10 76H87V234H10M490 76H413V234H490M10 117H40V193H10M490 117H460V193H490" />
        <circle cx="250" cy="155" r="40" />
      </g>
      {lines.map((n, i) =>
        Array.from({ length: n }, (_, j) => (
          <circle
            key={i + "-" + j}
            cx={38 + (424 * i) / (lines.length - 1)}
            cy={10 + (290 * (j + 1)) / (n + 1)}
            r="11"
            stroke="#083c3d"
            strokeWidth="2.5"
            fill={i ? "#fff" : "#ffce6e"}
          />
        )),
      )}
    </svg>
  );
}
function Board({ board }) {
  const t = board?.tactic || {},
    next = board?.next || {};
  let slots = Object.entries(t)
    .filter(
      ([k, v]) =>
        /^slot_?[123](?:_home|_away)?$/.test(k) && typeof v === "string",
    )
    .map(([k, v]) => [k.match(/\d/)[0], v]);
  if (!slots.length && t.primary)
    slots = [[t.primary.match(/槽\s*([123])/)?.[1] || "基础", t.primary]];
  const [index, choose] = useState(
    Math.max(
      0,
      slots.findIndex(([key]) => key === String(t.active_slot)),
    ),
  );
  const [phase, setPhase] = useState(0);
  const options = [...slots, ["示例", "双前锋试阵示例，仅供比较。"]];
  const [key, desc] = options[index],
    example = key === "示例",
    specific = slots.length === 1 || key === String(t.active_slot);
  const shape = example
    ? "4-4-2"
    : (specific && formation(phase ? t.oop : t.ip)) || phases(desc)[phase];
  const base = !example && phases(desc).every((v) => !v) && formation(desc);
  return (
    <Panel
      title="阵型与变阵"
      aside={
        <small>
          {board?.club}　{board?.day}
        </small>
      }
    >
      <div className="grid half">
        <div>
          <div className="tools">
            <select
              aria-label="战术槽"
              value={index}
              onChange={(e) => choose(+e.target.value)}
            >
              {options.map(([k], i) => (
                <option key={i} value={i}>
                  {k === "示例"
                    ? "双前锋示例"
                    : "槽 " +
                      k +
                      (k === String(t.active_slot) ? " · 当前" : "")}
                </option>
              ))}
            </select>
            {["有球", "无球"].map((x, i) => (
              <button
                key={i}
                aria-pressed={phase === i}
                onClick={() => setPhase(i)}
              >
                {x}
              </button>
            ))}
          </div>
          <h3>
            {shape
              ? (phase ? "无球" : "有球") + "　" + shape
              : base
                ? "基础阵型　" + base + "（未标注该阶段）"
                : "该阶段待记录"}
          </h3>
          <Pitch shape={shape || base} />
          <p>{desc}</p>
        </div>
        <div>
          {next.opponent && (
            <>
              <h3>下场备战</h3>
              <b>
                {next.date}　{next.opponent}
              </b>
              <p>{next.note}</p>
            </>
          )}
          <Pairs
            items={[
              ["战术要求", t.rule],
              ["阵容备注", t.xi_note],
              ["临场观察", t.in_match],
            ]}
          />
          <div className="actions">
            <More to="save">阵容深度</More>
            <More to="transfers" hash="#targets">
              引援比较
            </More>
          </div>
        </div>
      </div>
    </Panel>
  );
}
export function Tactics({ d, p }) {
  const results = useGames(d.matches, p);
  const samples = groupBy(d.samples, (s) => s.attempt);
  const opening = new Map();
  for (const m of d.matches) {
    const first = samples.get(m.attempt)?.[0],
      s = score(m);
    if (!first || ![0, 1].includes(first.minute) || !s) continue;
    const name =
      first.slots?.find((x) => x.slot === first.slot)?.name ||
      "槽 " + (first.slot ?? "未知");
    if (!opening.has(name)) opening.set(name, { 胜: 0, 平: 0, 负: 0 });
    opening.get(name)[s.result]++;
  }
  return (
    <>
      <Board board={d.board} />
      <div className="grid half">
        <Panel title="最近比赛的变阵记录">
          <Table
            cols={["正式赛果", "首次读到新槽"]}
            rows={d.matches
              .slice(0, 5)
              .map((m) => [
                <MatchLink m={m} />,
                switches(samples.get(m.attempt) || []),
              ])}
          />
        </Panel>
        <Panel title="开场战术">
          <Table
            cols={["战术", "胜", "平", "负"]}
            rows={[...opening].map(([name, v]) => [name, v.胜, v.平, v.负])}
          />
        </Panel>
      </div>
      <details className="panel">
        <summary>临场调整统计</summary>
        <Table
          cols={["决策时比分", "最终状态", "调整次数"]}
          rows={d.operations.changes.map(([s, k, n]) => [
            s,
            statusNames[k] || k,
            n,
          ])}
        />
      </details>
      <Operations d={d} p={p} />
      <Panel title="逐场阵容与比赛事件" aside={results.control}>
        <Fixtures key={results.filter} matches={results.games} />
      </Panel>
    </>
  );
}
function Review({ r, targets = false, compact = false }) {
  const body = (
    <>
      {!r ? (
        <Empty>本任期尚无评估报告。</Empty>
      ) : (
        <>
          <small>
            {r.historical ? "历史评估　" : ""}
            {r.club}　{r.day}　{r.coverage}
          </small>
          {targets ? (
            <>
              {r.needs.map((n, i) => (
                <details key={i} open={i === 0}>
                  <summary>
                    {n.role}　{n.plans.join(" / ")}
                  </summary>
                  <p>{n.finding}</p>
                  {n.options.map((o, j) => (
                    <article key={j}>
                      <h3>
                        {o.name}　{o.route}
                      </h3>
                      <Pairs
                        items={[
                          ["职责适配", o.fit],
                          ["限制与待查", o.limits],
                          ["引进费用", o.fee],
                          ["工资", o.wage],
                          ["当前状态", o.status],
                          ["依据", o.source],
                        ]}
                      />
                    </article>
                  ))}
                  <p>取舍　{n.decision}</p>
                </details>
              ))}
              {!r.needs.length && <Empty>本次未列出需跟进的缺口。</Empty>}
              <More to="save">核对阵型深度</More>
            </>
          ) : (
            <>
              {r.plans.map((a, i) => (
                <details key={i} open={i === 0}>
                  <summary>
                    {a.name}　可排 {a.filled}/11 人
                  </summary>
                  <p>
                    有球 {a.ip} / 无球 {a.oop}　{a.source}
                  </p>
                  <p>共用替补同场只能顶一席。单人缺阵按整套十一人重新排阵。</p>
                  <Table
                    cols={[
                      "席位与两阶段职责",
                      "可行人选",
                      "替代与共用",
                      "缺阵复算",
                    ]}
                    rows={a.roles.map((x) => {
                      const person = (id) => (
                        <PlayerLink key={id} id={id}>
                          {r.people[id]?.name}{" "}
                        </PlayerLink>
                      );
                      return [
                        x.position + "　" + x.ip + " / " + x.oop,
                        x.assigned ? person(x.assigned) : "空缺",
                        <>
                          {x.free.map(person)}
                          {x.eligible
                            .filter(
                              (id) => id !== x.assigned && !x.free.includes(id),
                            )
                            .map((id) => (
                              <small key={id}>共用 {person(id)}</small>
                            ))}
                        </>,
                        x.coverage,
                      ];
                    })}
                  />
                </details>
              ))}
              <More to="transfers" hash="#targets">
                比较引援与队内方案
              </More>
            </>
          )}
        </>
      )}
    </>
  );
  if (compact)
    return (
      r && (
        <details className="panel" id="depth">
          <summary>
            阵型评估与缺阵推演　<small>{r.day}</small>
          </summary>
          {body}
        </details>
      )
    );
  return (
    <Panel
      id={targets ? "targets" : "depth"}
      title={targets ? "候选对比" : "按阵型看人员深度"}
    >
      {body}
    </Panel>
  );
}
export function Squad({ d }) {
  const [q, set] = useState("");
  const clubs = latestBy(d.squads, (r) => r.club).sort((a, b) =>
    b.at.localeCompare(a.at),
  );
  const history = clubs.map((r) => {
    const roster = players(r.body).filter((x) =>
      [x.name, x.position, x.id]
        .join(" ")
        .toLowerCase()
        .includes(q.trim().toLowerCase()),
    );
    return (
      <section key={r.id}>
        <h3>
          {r.club}　
          <small>
            {r.day}　{roster.length} / {r.body.total || r.body.players.length}{" "}
            人
          </small>
        </h3>
        <Table
          cols={["球员", "位置", "年龄", "合同到期", "工资"]}
          rows={roster.map((x) => [
            <PlayerLink id={x.id}>{x.name}</PlayerLink>,
            x.position,
            x.age,
            x.contract,
            x.wage,
          ])}
        />
      </section>
    );
  });
  return (
    <>
      {d.save ? (
        <>
          <SavedRoster d={d} q={q} set={set} />
          {clubs.length > 0 && (
            <details className="panel" id="rosters">
              <summary>
                历史阵容与工资　
                <small>游戏回读 · {clubs.length} 家俱乐部</small>
              </summary>
              {history}
            </details>
          )}
        </>
      ) : (
        <Panel
          title="游戏回读名单"
          aside={<Filter value={q} set={set} placeholder="球员姓名或位置" />}
        >
          {history}
          {!clubs.length && <Empty />}
        </Panel>
      )}
      <Review r={d.review} compact={!!d.save} />
    </>
  );
}
export function Player({ d, p }) {
  const snaps = d.squads.flatMap((r) =>
    players(r.body)
      .filter((x) => String(x.id) === p.id)
      .map((x) => ({ ...x, day: r.day, club: r.club })),
  );
  const first = d.profiles[0]?.body,
    last = d.profiles.at(-1)?.body;
  const apps = new Map(d.appearances.map((x) => [x.attempt, x.minute]));
  const matches = d.matches.filter((m) => apps.has(m.attempt));
  const attributes = Object.entries(last?.attributes || {});
  const profile =
    d.playerProfile?.found && String(d.playerProfile.id) === p.id
      ? d.playerProfile
      : null;
  const hasProfile = d.today || d.save || profile;
  if (!snaps.length && !last && !hasProfile && !matches.length)
    return (
      <Panel>
        <Empty>这名球员还没有档案。</Empty>
      </Panel>
    );
  return (
    <>
      {d.save ? (
        <SavedPlayer save={d.save}>
          <PlayerProfile profile={profile} save={d.save} />
        </SavedPlayer>
      ) : (
        profile && (
          <Panel title={profile.name}>
            <PlayerProfile profile={profile} />
          </Panel>
        )
      )}
      {d.today && (
        <PlayerToday
          row={d.today}
          board={d.board}
          showName={d.today.name !== (d.save?.player.name ?? profile?.name)}
        />
      )}
      {snaps.length > 0 && (
        <Panel title={hasProfile ? "历史阵容记录" : snaps.at(-1)?.name}>
          <Table
            cols={["日期", "俱乐部", "位置", "薪资", "阵容槽位"]}
            rows={[...snaps]
              .reverse()
              .map((x) => [x.day, x.club, x.position, x.wage, x.slot])}
          />
        </Panel>
      )}
      {(matches.length > 0 || last) && (
        <div className={matches.length && last ? "grid half" : undefined}>
          {!!matches.length && (
            <Panel title="有场上记录的正式比赛">
              <Table
                cols={["日期", "赛果", "使用情况"]}
                rows={matches.map((m) => [
                  m.day,
                  <MatchLink m={m} />,
                  [0, 1].includes(apps.get(m.attempt))
                    ? "首发"
                    : "场上读回 " + (apps.get(m.attempt) ?? "—") + "′",
                ])}
              />
            </Panel>
          )}
          {last && (
            <Panel
              title={
                !hasProfile && !snaps.length
                  ? last.name + " · 成长记录"
                  : "成长记录"
              }
            >
              <Table
                cols={["日期", "出场分钟", "平均评分", "最佳角色"]}
                rows={d.profiles.map(({ day, body: v }) => [
                  day,
                  v.minutesPlayed,
                  clean(v.averageRating),
                  v.bestRole,
                ])}
              />
              {attributes.length > 0 && (
                <>
                  <h3>属性快照</h3>
                  <Table
                    cols={[
                      "属性",
                      ...(d.profiles.length > 1 ? [d.profiles[0].day] : []),
                      d.profiles.at(-1).day,
                    ]}
                    rows={attributes.map(([k, v]) => [
                      k,
                      ...(d.profiles.length > 1
                        ? [clean(first.attributes?.[k])]
                        : []),
                      clean(v),
                    ])}
                  />
                </>
              )}
            </Panel>
          )}
        </div>
      )}
      {d.related.length > 0 && (
        <Panel title="关联操作">
          <Receipts items={d.related} />
        </Panel>
      )}
    </>
  );
}
export function Transfers({ d, p: initial }) {
  const [p, setParams] = useState(initial);
  function select(season, club) {
    const next = { ...p, season, club };
    const url = new URL(window.location.href);
    for (const key of ["season", "club"]) {
      if (next[key]) url.searchParams.set(key, next[key]);
      else url.searchParams.delete(key);
    }
    url.hash = "";
    history.replaceState(history.state, "", url);
    setParams(next);
  }
  const changes = [],
    previous = new Map();
  for (const r of d.squads) {
    const roster = new Map(players(r.body).map((x) => [x.id, x.name])),
      old = previous.get(r.branch);
    if (old)
      for (const [id, name] of new Map([...old, ...roster])) {
        if (roster.has(id) !== old.has(id))
          changes.push([
            r.day,
            r.club,
            <PlayerLink id={id}>{name}</PlayerLink>,
            roster.has(id) ? "新进入名单" : "离开本次名单",
          ]);
      }
    previous.set(r.branch, roster);
  }
  return (
    <>
      <TransferLedger d={d} p={p} select={select} />
      {d.save ? (
        <SaveOffers s={d.save} />
      ) : (
        location.hash === "#offers" && (
          <Panel id="offers" title="在谈报价">
            <Empty>当前生涯暂无匹配的存档快照。</Empty>
          </Panel>
        )
      )}
      <Review r={d.review} targets />
      <Operations d={d} p={p} />
      <details className="panel" id="windows">
        <summary>
          历史报价与预算　<small>{d.windows.length} 次窗口回读</small>
        </summary>
        {[...d.windows].reverse().map(({ id, body: b, club, day }) => (
          <details key={id}>
            <summary>
              {day}　{club}　{b.offers?.length || 0} 份报价
            </summary>
            <Pairs
              items={[
                ["转会预算", b.transferBudgetText],
                ["工资预算", b.wageBudgetText],
              ]}
            />
            <Table
              cols={["球员", "报价", "状态"]}
              rows={(b.offers || [])
                .filter(Boolean)
                .map((x) => [
                  <PlayerLink id={x.playerId}>
                    {x.playerName || x.player}
                  </PlayerLink>,
                  clean(x.feeText || x.fee || x.summary),
                  x.status || x.stage,
                ])}
            />
          </details>
        ))}
      </details>
      <details className="panel" id="changes">
        <summary>
          名单变化　<small>{changes.length} 条记录</small>
        </summary>
        <p className="muted">
          名单变化还可能来自梯队调整、合同到期或租借归队。
        </p>
        <Table
          cols={["日期", "球队", "球员", "变化"]}
          rows={changes.reverse()}
        />
      </details>
    </>
  );
}
