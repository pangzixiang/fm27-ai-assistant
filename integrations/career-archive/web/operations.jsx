import React, { useState } from "react";
import { statusNames, clean, groupBy, tacticName, season } from "./model";
import { kindOf } from "./competitions.js";
import {
  Empty,
  Panel,
  Competition,
  More,
  Table,
  Filter,
  Pager,
  PlayerLink,
  Pairs,
  go,
  url,
} from "./common";

const names = {
  advance_game: "推进游戏",
  propose_match_substitution: "临场换人",
  propose_tactic_change: "调整战术",
  propose_match_tweak: "临场微调",
  confirm_proposal: "确认提案",
  respond_inbox_message: "回应收件箱",
  respond_conversation: "回应谈话",
  respond_dialog: "回应弹窗",
  control_match_flow: "比赛进程",
  check_proposal: "检查回执",
  propose_squad_or_training_action: "阵容与训练",
  move_player_squad: "调整梯队",
  handle_dugout_advice: "场边建议",
};
export function Receipts({ items }) {
  if (!items?.length) return <Empty>没有符合条件的记录。</Empty>;
  return items.map((group) => {
    const r = group[0],
      b = r.body,
      args = b.arguments || {},
      status = group.at(-1).body.status || "Unverified";
    const name =
      b.decision ||
      args.title ||
      names[b.tool] ||
      args.operation ||
      args.action ||
      b.tool;
    return (
      <details className="receipt" key={r.id}>
        <summary>
          <span>
            {r.day}　{r.club}
            {b.minute != null
              ? "　" + b.minute + "′ " + (b.situation || "")
              : ""}
          </span>
          <strong>{clean(name)}</strong>
          <span className="status" data-status={status}>
            {b.decision ? "主动取舍" : statusNames[status] || status}
          </span>
        </summary>
        <p>{b.reason || args.rationale || "未记录当时理由"}</p>
        <div className="actions">
          {[
            ["player_id", "球员"],
            ["on_player_id", "换上"],
            ["off_player_id", "换下"],
          ].map(([k, label]) =>
            args[k] ? (
              <PlayerLink key={k} id={args[k]}>
                {label}　{args.player_name || args[k]}
              </PlayerLink>
            ) : null,
          )}
          {args.fee != null && <>报价 {clean(args.fee)}</>}
        </div>
        {group.map(({ id, body: v }) => (
          <div className="steps" key={id}>
            <small>
              {v.tool}　{statusNames[v.status] || v.status}
            </small>
            {v.summary && <p>{clean(v.summary)}</p>}
            {v.steps?.map((s, i) => (
              <p key={i}>
                {[
                  s.title || s.kind,
                  s.readbackBefore || s.diff?.before,
                  s.readbackAfter || s.diff?.after,
                  s.message,
                ]
                  .filter(Boolean)
                  .map(clean)
                  .join("　")}
              </p>
            ))}
          </div>
        ))}
      </details>
    );
  });
}
export function Operations({ d, p }) {
  const o = d.operations,
    [term, setTerm] = useState(p.q || "");
  const quality = p.view === "quality";
  const count = Object.values(o.counts).reduce((a, b) => a + b, 0);
  const update = (fields) =>
    go(url(p.view, { ...p, page: 1, q: term.trim(), ...fields }) + "#actions");
  return (
    <>
      {quality && (
        <Panel title="操作质量" aside={<small>按提案合并回执</small>}>
          <p>
            已发起 {count} 项操作，回读生效 {o.counts.Applied || 0} 项
            {count
              ? "（" +
                Math.round((100 * (o.counts.Applied || 0)) / count) +
                "%）"
              : ""}
            。
          </p>
          <div className="counts">
            {Object.entries(o.counts).map(([k, n]) => (
              <button
                key={k}
                aria-pressed={p.status === k}
                onClick={() => update({ status: p.status === k ? "" : k })}
              >
                {statusNames[k] || k}　<b>{n}</b>
              </button>
            ))}
          </div>
        </Panel>
      )}
      <Panel
        title={
          quality
            ? "操作记录"
            : p.view === "decisions"
              ? "AI 决策"
              : p.view === "transfers"
                ? "转会操作"
                : "战术与用人"
        }
        id="actions"
      >
        <form
          className="tools"
          onSubmit={(e) => {
            e.preventDefault();
            update({});
          }}
        >
          <Filter
            value={term}
            set={setTerm}
            placeholder="日期、球队或关键词"
            maxLength={120}
          />
          <select
            aria-label="最终状态"
            value={p.status || ""}
            onChange={(e) => update({ status: e.target.value })}
          >
            <option value="">全部状态</option>
            {Object.keys({ ...o.counts, ...statusNames }).map((k) => (
              <option key={k} value={k}>
                {statusNames[k] || k}
              </option>
            ))}
          </select>
          <button className="primary">搜索</button>
          {(p.q || p.status) && (
            <button type="button" onClick={() => update({ status: "", q: "" })}>
              重置
            </button>
          )}
        </form>
        <Receipts items={o.items} />
        <Pager
          total={o.total}
          page={Number(p.page) || 1}
          size={o.size}
          onChange={(page) => update({ page, q: p.q || "" })}
        />
      </Panel>
    </>
  );
}

function Events({ events }) {
  return events?.length ? (
    <ol className="events">
      {events.map((e, i) => (
        <li key={i}>
          <b>{e.minute ?? "—"}′</b>
          <span>
            {clean(
              e.summary || e.description || e.message || e.kind || e.eventType,
            )}
          </span>
        </li>
      ))}
    </ol>
  ) : (
    <Empty>未记录比赛事件。</Empty>
  );
}
function Lineup({ rows }) {
  return (
    <div className="actions">
      {rows?.map((v, i) =>
        Array.isArray(v) ? (
          <PlayerLink key={i} id={v[0]}>
            {v[1]}
          </PlayerLink>
        ) : (
          <span key={i}>{v.name || v.playerName}</span>
        ),
      )}
    </div>
  );
}
function Stat({ value }) {
  const m = String(value).match(
    /^\s*(\d+(?:\.\d+)?)%?\s*[-–]\s*(\d+(?:\.\d+)?)%?\s*$/,
  );
  return (
    <>
      {clean(value)}
      {m && +m[1] + +m[2] > 0 && (
        <meter
          min="0"
          max={+m[1] + +m[2]}
          value={+m[1]}
          aria-label="主队占比"
        />
      )}
    </>
  );
}
function Attempt({ r }) {
  const m = r.body.match,
    stats = m.dataHubSummary || {},
    live = r.packets.filter((p) => p.kind === "live").map((p) => p.body);
  const game = {
    competition: stats.Competition,
    standing: r.body.standing,
    annotation: r.annotation,
  };
  const first = live.find((b) => b.lineup?.length);
  const states = live
    .map((b) => [b.minute + "′", tacticName(b), b.mentality])
    .filter((s, i, a) => !i || s[1] !== a[i - 1][1] || s[2] !== a[i - 1][2]);
  const packets = r.packets.filter((p) => p.kind === "events");
  const unique = new Map();
  for (const p of packets)
    for (const e of p.body.events || [])
      if (e.matchId === m.matchId)
        unique.set(JSON.stringify([p.body.epoch, e.seq, e.minute]), e);
  return (
    <>
      <div className="grid">
        <div>
          <Panel
            title={m.finalScore}
            aside={
              kindOf(game) === "cup" &&
              !!r.official && (
                <More
                  to="standings"
                  params={{
                    club: r.club,
                    season: season(r.day),
                    cup: game.competition,
                  }}
                >
                  查看杯赛
                </More>
              )
            }
          >
            <div className="matchMeta">
              <small>
                {r.day}　{r.official ? "正式赛果" : "未计入正式赛果"}
              </small>
              <Competition m={game} />
            </div>
            <Pairs
              items={[
                ["Shots", "射门"],
                ["ShotsOnTarget", "射正"],
                ["Possession", "控球"],
                ["xG", "预期进球"],
                ["PlayerOfTheMatch", "全场最佳"],
              ]
                .filter(([k]) => stats[k] != null)
                .map(([k, v]) => [v, <Stat value={stats[k]} />])}
            />
            {!r.packets.some((p) => p.kind === "kickoff") && (
              <p>本场只有赛后回读，未核实对应的比赛过程。</p>
            )}
          </Panel>
          {first && (
            <Panel title="首次读回的场上阵容">
              <Lineup rows={first.lineup} />
              {first.bench?.length > 0 && (
                <details>
                  <summary>替补席</summary>
                  <Lineup rows={first.bench} />
                </details>
              )}
            </Panel>
          )}
          {states.length > 0 && (
            <Panel title="战术变化">
              <Table cols={["分钟", "战术", "心态"]} rows={states} />
            </Panel>
          )}
        </div>
        <Panel title="比赛时间线">
          <Events events={m.timeline} />
          {packets.some((p) => p.body.gap) && (
            <p>赛中采集曾中断，事件可能有遗漏。</p>
          )}
          {unique.size > 0 && (
            <details>
              <summary>赛中事件记录（{unique.size}）</summary>
              <Events events={[...unique.values()]} />
            </details>
          )}
        </Panel>
      </div>
      {r.operations?.length > 0 && (
        <Panel title="本场 AI 决策">
          <Receipts items={r.operations} />
        </Panel>
      )}
    </>
  );
}
export function Match({ d }) {
  const { attempts, report, interrupted } = d.match;
  return (
    <>
      <Attempt r={attempts[0]} />
      {attempts.slice(1).map((r) => (
        <details className="panel" key={r.attempt}>
          <summary>
            {r.official ? "正式结果" : "此前尝试"}　{r.body.match.finalScore}
          </summary>
          <Attempt r={r} />
        </details>
      ))}
      {[...groupBy(interrupted, (r) => r.attempt)].map(([id, rows]) => {
        const b = rows.at(-1).body;
        return (
          <details className="panel" key={id}>
            <summary>
              未取得终场赛果的尝试　{b.minute}′　{b.homeScore} : {b.awayScore}
            </summary>
            <Lineup rows={rows[0].body.lineup} />
          </details>
        );
      })}
      {report && (
        <Panel title="当日 Hermes 赛报">
          <small>按游戏日期关联</small>
          <pre>{report}</pre>
        </Panel>
      )}
    </>
  );
}

export function Goals({ d }) {
  const [state, update] = useState(d),
    [value, set] = useState(
      d.edit?.status === "pending" ? d.edit.content : d.current || "",
    );
  const [busy, lock] = useState(false),
    [err, fail] = useState("");
  const pending = state.edit?.status === "pending";
  async function submit(e) {
    e.preventDefault();
    lock(true);
    fail("");
    try {
      const r = await fetch("./goals", {
        method: "POST",
        body: new URLSearchParams({
          base: state.base,
          csrf: state.csrf,
          content: value,
        }),
      });
      if (r.redirected) throw Error("登录已过期，请保留草稿并重新登录。");
      const data = await r.json();
      if (!r.ok) throw Error(data.error);
      update(data);
    } catch (error) {
      fail(error.message || "未确认提交结果，请刷新核对。");
    } finally {
      lock(false);
    }
  }
  return (
    <Panel title="生涯目标">
      {state.current == null ? (
        <Empty>等待 Hermes 同步目标。</Empty>
      ) : (
        <>
          <p>Hermes 会在下次续接生涯时读取这些目标。</p>
          {state.edit?.status === "conflict" && (
            <details>
              <summary>原文件已更新，请查看上次提交的草稿</summary>
              <pre>{state.edit.content}</pre>
            </details>
          )}
          <form onSubmit={submit}>
            <textarea
              rows={20}
              aria-label="目标与执教要求"
              value={value}
              onChange={(e) => set(e.target.value)}
              readOnly={pending || busy}
              required
            />
            {err && <p role="alert">{err}</p>}
            <div className="actions">
              {pending ? (
                <>
                  <span>修改已提交，正在同步到 Hermes。</span>
                  <button type="button" onClick={() => location.reload()}>
                    刷新状态
                  </button>
                </>
              ) : (
                <>
                  <button
                    className="primary"
                    disabled={busy || value === state.current}
                  >
                    {busy ? "保存中…" : "保存目标"}
                  </button>
                  {state.current === state.edit?.content && (
                    <small>已写入 Hermes</small>
                  )}
                </>
              )}
            </div>
          </form>
        </>
      )}
    </Panel>
  );
}
