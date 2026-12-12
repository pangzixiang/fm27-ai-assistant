import React, { useState } from "react";
import {
  Link,
  MatchLink,
  PlayerLink,
  Pager,
  Panel,
  Table,
  Pairs,
  Empty,
  More,
  Filter,
} from "./common";
import { topics, parts, plansFor } from "./review.js";
import { summarize } from "./coach.js";
import { ArrowUpRight, ClipboardCheck } from "lucide-react";

const signed = (v) => (v == null ? "—" : (v > 0 ? "+" : "") + v.toFixed(2));
const player = (p) => <PlayerLink id={p.id}>{p.name}</PlayerLink>;
const versus = (g) => (
  <MatchLink m={g}>
    {g.date} · {g.home ? "主" : "客"} {g.opponent} {g.gf}∶{g.ga}
  </MatchLink>
);
const gameMap = (a) => new Map(a.games.map((g) => [g.attempt, g]));
export function Select({ name, options, value, set }) {
  return (
    <label className="reviewSelect">
      {name}
      <select
        aria-label={name}
        value={value}
        onChange={(e) => set(e.target.value)}
      >
        {options.map((o) => {
          const [id, text] = Array.isArray(o) ? o : [o, o];
          return (
            <option key={id} value={id}>
              {text}
            </option>
          );
        })}
      </select>
    </label>
  );
}
export function ReviewLink({ topic, children }) {
  return (
    <Link className="reviewLink" to="coach" params={{ tab: "review", topic }}>
      {children || topics[topic]}
      <ArrowUpRight size={15} />
    </Link>
  );
}
export function Review({ a, p }) {
  const topic = Object.hasOwn(topics, p.topic) ? p.topic : "opponent";
  const r = a.review;
  const Page = {
    opponent: Opponent,
    plans: Plans,
    changes: Changes,
    training: Training,
    minutes: Minutes,
    growth: Growth,
    room: Room,
    market: Market,
    trend: Trend,
  }[topic];
  if (!r)
    return (
      <Panel>
        <Empty>等待同一存档的分析记录。</Empty>
      </Panel>
    );
  return (
    <>
      <nav className="reviewNav" aria-label="深度分析项目">
        {Object.entries(topics).map(([key, label]) => (
          <Link
            key={key}
            to="coach"
            params={{ tab: "review", topic: key }}
            aria-current={topic === key ? "page" : undefined}
          >
            {label}
          </Link>
        ))}
      </nav>
      {r.guidance[topic] && (
        <div className="reviewAdvice">
          <b>
            <ClipboardCheck size={17} />
            同步给 Agent 的建议
          </b>
          <span>{r.guidance[topic]}</span>
        </div>
      )}
      <div className="reviewPage" key={topic}>
        <Page r={r} a={a} />
      </div>
    </>
  );
}

function Opponent({ r, a }) {
  const o = r.opponent,
    row = o?.table;
  if (!o)
    return (
      <Panel>
        <Empty>尚未核实下一个对手。</Empty>
      </Panel>
    );
  const recent = o.recent || [],
    stats = summarize(recent);
  const us = gameMap(a);
  return (
    <div className="grid half">
      <Panel
        title={o.opponentName}
        aside={
          <small>
            {o.matchDate} ·{" "}
            {o.isHomeMatch == null
              ? "场地待核"
              : o.isHomeMatch
                ? "我方主场"
                : "我方客场"}
          </small>
        }
      >
        <Pairs
          items={[
            [
              "联赛记录",
              row
                ? "第 " +
                  row.position +
                  " 名 · " +
                  row.played +
                  " 场 " +
                  row.points +
                  " 分 · 进 " +
                  row.goalsFor +
                  " 失 " +
                  row.goalsAgainst
                : "待核对",
            ],
            ["有球阵型", o.inPossessionFormation || "未读到"],
            ["无球阵型", o.outOfPossessionFormation || "未读到"],
            ["比赛风格", o.tacticalStyle],
            ["压迫倾向", o.pressingTendency],
            ["头号射手", o.topScorer],
            ["助攻最多", o.topAssists],
          ]}
        />
        <h3>本季联赛交手</h3>
        {o.meetings.length ? (
          o.meetings.map((id) => <p key={id}>{versus(us.get(id))}</p>)
        ) : (
          <Empty>本季暂无已核实交手。</Empty>
        )}
        <More to="tactics">对照战术板</More>
      </Panel>
      <Panel title="对手近期赛果" aside={<More to="standings">积分榜</More>}>
        {recent.length ? (
          <>
            <p>
              {stats.wins} 胜 {stats.draws} 平 {stats.losses} 负 · 进{" "}
              {recent.reduce((s, g) => s + g.gf, 0)} 失{" "}
              {recent.reduce((s, g) => s + g.ga, 0)}
            </p>
            <Table
              cols={["日期", "场地", "对阵", "比分"]}
              rows={[...recent]
                .reverse()
                .map((g) => [
                  g.date,
                  g.home ? "主场" : "客场",
                  g.opponent,
                  g.gf + "∶" + g.ga,
                ])}
            />
          </>
        ) : (
          <Empty>等待对手情报与赛程匹配。</Empty>
        )}
        <p className="muted">
          近期结果含不同赛事，以{o.opponentName}
          在前。阵型来自赛前情报，需用开场站位复核。
        </p>
      </Panel>
    </div>
  );
}

function Plans({ a }) {
  const [venue, V] = useState("全部"),
    [band, B] = useState("全部"),
    [state, S] = useState("开场");
  const plans = plansFor(a, venue, band, state);
  const max = Math.max(0.2, ...plans.map((p) => Math.abs(p.net || 0)));
  return (
    <Panel title="战术表现排行" aside={<More to="tactics">战术档案</More>}>
      <div className="tools">
        <Select
          name="场地"
          options={["全部", "主场", "客场"]}
          value={venue}
          set={V}
        />
        <Select
          name="对手档次"
          options={["全部", "上游", "中游", "下游", "未知"]}
          value={band}
          set={B}
        />
        <Select
          name="比赛状态"
          options={["开场", "领先", "平局", "落后"]}
          value={state}
          set={S}
        />
      </div>
      <p className="muted">
        {state === "开场"
          ? "按开场站位与心态归组，展示全场场均净 xG。排除红牌和人数未核实的场次，下半场可能使用其他战术。"
          : "按区间开始时的比分取样。仅统计同阵型、同心态、同战术槽且双方无红牌的连续读数，净 xG 折算至 90 分钟。"}
      </p>
      {!plans.length && <Empty>当前条件下没有可比较的记录。</Empty>}
      {plans.map((p, i) => (
        <details className="planResult" key={p.name}>
          <summary>
            <span>
              <strong>
                {i + 1}　{p.name}
              </strong>
              <small>
                {p.games.size} 场 ·{" "}
                {p.stats
                  ? p.stats.wins +
                    "胜 " +
                    p.stats.draws +
                    "平 " +
                    p.stats.losses +
                    "负 · xG " +
                    p.stats.xgCount +
                    " 场"
                  : p.minutes + " 分钟"}
                {p.small ? " · 样本少" : ""}
              </small>
            </span>
            <svg width="100%" height="28" aria-hidden="true">
              <rect
                height="14"
                rx="3"
                y="7"
                x={50 + (Math.min(0, p.net || 0) / max) * 49 + "%"}
                width={(Math.abs(p.net || 0) / max) * 49 + "%"}
                fill={p.net < 0 ? "#c75046" : "#147361"}
              />
              <line x1="50%" x2="50%" y1="0" y2="28" stroke="#68809a" />
            </svg>
            <b className={p.net < 0 ? "coachLoss" : ""}>{signed(p.net)}</b>
          </summary>
          {a.games
            .filter((g) => p.games.has(g.attempt))
            .map((g) => (
              <p key={g.attempt}>
                {versus(g)}{" "}
                <small>
                  {g.rank
                    ? "赛前第 " + g.rank + " 名 · " + g.rankDate
                    : "无赛前排名"}
                </small>
              </p>
            ))}
        </details>
      ))}
      <p className="muted">
        展开查看原场次。阵型按实际站位分线，翼卫与后腰并列，名称可能与战术槽不同。档次按赛前最近一张同季联赛表分三组。少于
        3 场或分段不足 90 分钟的排在末尾。
      </p>
    </Panel>
  );
}

function Segment({ s, title }) {
  return (
    <div>
      <small>
        {title} {s && s.start + "–" + s.end + "′"}
      </small>
      {s ? (
        <>
          <b>xG {s.xg.map((n) => n.toFixed(2)).join("∶")}</b>
          <span>
            射门 {s.shots.join("∶")} · 进球 {s.score.join("∶")}
          </span>
        </>
      ) : (
        <span>观察不足</span>
      )}
    </div>
  );
}
function Changes({ a, r }) {
  const [filter, F] = useState("全部"),
    [kind, K] = useState("全部"),
    [page, P] = useState(1);
  const map = gameMap(a);
  const events = r.changes.filter(
    (e) =>
      (filter === "全部" ||
        (filter === "可比前后段" ? e.change != null : !e.flags.length)) &&
      (kind === "全部" || e.labels.some((v) => v.startsWith(kind))),
  );
  const clean = events.filter((e) => !e.flags.length && e.change != null);
  return (
    <Panel title="临场变化前后">
      <div className="tools">
        <Select
          name="变化"
          options={["全部", "换人", "心态", "有球", "无球", "战术槽"]}
          value={kind}
          set={(k) => {
            K(k);
            P(1);
          }}
        />
        <Select
          name="证据"
          options={["全部", "可比前后段", "无干扰标记"]}
          value={filter}
          set={(k) => {
            F(k);
            P(1);
          }}
        />
      </div>
      <p>
        共 {events.length} 次 · 无干扰标记 {clean.length} 次 · 其中净 xG 上升{" "}
        {clean.filter((e) => e.change > 0).length} 次
      </p>
      <p className="muted">
        按场上读数识别，变化时间为两次读取之间。按我方在前，对比最接近 10
        分钟的连续观察段（6–18 分钟）。净 xG 变化统一折算为每 10
        分钟。未确认的指令不作数，差值不能证明因果。
      </p>
      {events.slice((page - 1) * 6, page * 6).map((e, i) => (
        <article className="reviewEvent" key={i}>
          {versus(map.get(e.attempt))}
          <h3>
            {e.start === e.minute ? e.minute : e.start + "–" + e.minute}′　
            {e.score.join("∶")}　{e.labels.join(" · ")}
          </h3>
          <div>
            <Segment title="调整前" s={e.before} />
            <Segment title="调整后" s={e.after} />
            <div>
              <small>每 10 分钟净 xG 变化</small>
              <b className={e.change < 0 ? "coachLoss" : ""}>
                {signed(e.change)}
              </b>
              <span>{e.flags.join(" · ") || "无干扰标记"}</span>
            </div>
          </div>
        </article>
      ))}
      {!events.length && <Empty>没有匹配的变化。</Empty>}
      <Pager total={events.length} page={page} size={6} onChange={P} />
    </Panel>
  );
}

export function LineChart({ points, label, digits = 2 }) {
  const nums = points.filter((p) => p[1] != null).map((p) => p[1]);
  if (!nums.length) return <Empty>没有可比的{label}记录。</Empty>;
  const min = Math.min(...nums),
    max = Math.max(...nums);
  const x = (i) =>
    points.length === 1 ? 300 : 12 + (i * 576) / (points.length - 1);
  const y = (n) => (max === min ? 60 : 105 - ((n - min) / (max - min)) * 88);
  return (
    <figure className="reviewLine">
      <figcaption>
        {label}　{min.toFixed(digits)} 至 {max.toFixed(digits)}
      </figcaption>
      <svg
        role="img"
        aria-label={label + "，按时间排列，缺数断开"}
        viewBox="0 0 600 120"
      >
        {[17, 61, 105].map((v) => (
          <line key={v} x1="0" x2="600" y1={v} y2={v} stroke="#dce5ef" />
        ))}
        {points.map(
          ([day, n], i) =>
            n != null && (
              <g key={i}>
                {points[i - 1]?.[1] != null && (
                  <line
                    x1={x(i - 1)}
                    y1={y(points[i - 1][1])}
                    x2={x(i)}
                    y2={y(n)}
                    stroke="#245abd"
                    strokeWidth="3"
                  />
                )}
                <circle cx={x(i)} cy={y(n)} r="5" fill="#245abd">
                  <title>
                    {day}　{n}
                  </title>
                </circle>
              </g>
            ),
        )}
      </svg>
      <div>
        <small>{points[0][0]}</small>
        <small>{points.at(-1)[0]}</small>
      </div>
    </figure>
  );
}

function Training({ r }) {
  const { weeks, edits } = r.training;
  return (
    <>
      <Panel
        title="近八周训练反馈"
        aside={
          <More to="coach" params={{ tab: "training" }}>
            个人训练与周历
          </More>
        }
      >
        <div className="grid half">
          <LineChart
            points={weeks.map((w) => [w.end, w.count])}
            label="已读投诉封数"
            digits={0}
          />
          <LineChart
            points={weeks.map((w) => [w.end, w.rating])}
            label="周报平均训练评分"
          />
        </div>
        <Table
          cols={["周截至", "投诉邮件", "涉及人数", "训练评分", "风险人数"]}
          rows={weeks
            .slice()
            .reverse()
            .map((w) => [w.end, w.count, w.players, w.rating, w.risks])}
        />
        <p className="muted">
          每段 7
          天，日期为读信日。涉及人数按可识别姓名去重，风险人数来自当段最后一份训练周报。空白表示未采集，零封也不能推断满意。
        </p>
      </Panel>
      <Panel title="本赛季个人调整复查">
        <Table
          cols={[
            "日期",
            "球员",
            "已确认调整",
            "此前同项反馈",
            "随后同项反馈",
            "随后其他反馈",
          ]}
          rows={edits.map((e) => [
            e.day,
            player(e),
            (e.clear ? "清除" : "设置") + parts[e.part],
            e.before,
            e.after.join("、") || "未读到",
            e.other.map((k) => parts[k] || k).join("、") || "未读到",
          ])}
        />
        <p className="muted">
          只关联有执行回执、项目明确且当前姓名唯一的球员。先后按读取时间区分，跨项目反馈单独展示，重复调整可能共享后续记录。
        </p>
      </Panel>
    </>
  );
}

function Minutes({ a, r }) {
  const [q, Q] = useState(""),
    [range, R] = useState("recent"),
    [only, F] = useState(false);
  const rows = r.people
    .filter(
      (p) =>
        p.name.toLowerCase().includes(q.trim().toLowerCase()) &&
        (!only || p.review),
    )
    .sort(
      (x, y) =>
        Number(y.review) - Number(x.review) ||
        x[range].minutes - y[range].minutes,
    );
  return (
    <Panel
      title="出场约定与轮换"
      aside={<Filter value={q} set={Q} placeholder="搜索出场记录" />}
    >
      <div className="tools">
        <Select
          name="联赛范围"
          value={range}
          set={R}
          options={[
            ["recent", "近六场"],
            ["usage", "本赛季"],
          ]}
        />
        <button onClick={() => F(!only)} aria-pressed={only}>
          仅看首发偏少
        </button>
        <ReviewLink topic="room">核对承诺</ReviewLink>
      </div>
      <Table
        cols={[
          "球员",
          "约定 / 读取日",
          "首发",
          "替补",
          "替补分钟",
          "覆盖分钟",
          "末次评分均值",
          "承诺或分歧",
        ]}
        rows={rows.map((p) => {
          const u = p[range];
          return [
            <>
              {player(p)}
              {p.review && <small className="coachLoss"> · 近六场待核</small>}
            </>,
            <>
              {p.role || "—"}
              <br />
              <small>{p.asOf}</small>
            </>,
            u.starts,
            u.subs,
            u.subMinutes,
            u.minutes,
            u.rating,
            <>
              {p.promise && (
                <span>
                  {p.promise.day} · {p.promise.status}{" "}
                </span>
              )}
              {p.issue && (
                <span>
                  {p.issue.day} · {p.issue.reason}
                </span>
              )}
              {!p.promise && !p.issue && "—"}
            </>,
          ];
        })}
      />
      <p className="muted">
        近 {Math.min(a.games.length, 6)}{" "}
        场联赛的观察中，常规先发及以上、当前无限制标记却最多首发一次者提示复核。开场
        0–1 分钟确认首发，换入按场上名单变化计。分钟仅累计相邻读数间隔不超过 15
        分钟且两端均在场的常规比赛时间。未计入的时段、伤停和未加入球队的场次都要另核。
      </p>
    </Panel>
  );
}

export const attrNames = {
  Acceleration: "爆发力",
  Agility: "灵活",
  Balance: "平衡",
  Pace: "速度",
  Stamina: "耐力",
  Strength: "强壮",
  JumpingReach: "弹跳",
  NaturalFitness: "体质",
  Finishing: "射门",
  Passing: "传球",
  Vision: "视野",
  Crossing: "传中",
  Dribbling: "盘带",
  Marking: "盯人",
  Tackling: "抢断",
  Technique: "技术",
  Anticipation: "预判",
  Composure: "镇定",
  Decisions: "决断",
  WorkRate: "工作投入",
  Positioning: "防守站位",
  OffTheBall: "无球跑动",
  Heading: "头球",
  FirstTouch: "停球",
  Flair: "想象力",
  Concentration: "集中",
  Determination: "意志力",
  Teamwork: "团队合作",
  Leadership: "领导力",
};
function Growth({ a, r }) {
  const players = r.people
    .slice()
    .sort(
      (x, y) => Object.keys(y.changes).length - Object.keys(x.changes).length,
    );
  const [id, choose] = useState(String(players[0]?.id)),
    [attr, A] = useState("");
  const p = players.find((p) => String(p.id) === id);
  if (!p)
    return (
      <Panel>
        <Empty>等待当日球员名单。</Empty>
      </Panel>
    );
  const attrs = [
    ...new Set([
      ...Object.keys(p.changes),
      ...p.samples.flatMap((s) => Object.keys(s.attributes)),
    ]),
  ];
  const field = attr || attrs[0];
  const names = Object.entries(p.changes).map(
    ([k, n]) => (attrNames[k] || k) + " " + (n > 0 ? "+" : "") + n,
  );
  const games = gameMap(a);
  return (
    <>
      <Panel title="球员成长曲线" aside={player(p)}>
        <div className="tools">
          <Select
            name="球员"
            options={players.map((x) => [x.id, x.name])}
            value={id}
            set={(v) => {
              choose(v);
              A("");
            }}
          />
          {field && (
            <Select
              name="跟踪属性"
              value={field}
              set={A}
              options={attrs.map((k) => [k, attrNames[k] || k])}
            />
          )}
        </div>
        <div className="grid half">
          <LineChart
            points={p.samples.map((s) => [s.day, s.attributes[field]])}
            digits={0}
            label={attrNames[field] || field || "属性"}
          />
          <LineChart
            points={p.samples.map((s) => [s.day, s.rating])}
            label="游戏平均评分"
          />
        </div>
        <Pairs
          items={[
            [
              "首末变化",
              names.join("、") ||
                (p.samples.length < 2
                  ? "至少需要两期档案"
                  : "未观察到可比整数属性变化"),
            ],
            [
              "训练反馈",
              p.notes.map(([d, n]) => d + " " + n).join(" · ") ||
                "未读到个人评价",
            ],
          ]}
        />
        <Table
          cols={[
            "日期",
            attrNames[field] || field || "属性",
            "位置",
            "训练项目",
            "强度",
            "本季覆盖分钟",
            "评分",
          ]}
          rows={p.samples
            .slice()
            .reverse()
            .map((s) => [
              s.day,
              s.attributes[field],
              s.position,
              s.training,
              s.intensity,
              s.minutes,
              s.rating,
            ])}
        />
        <p className="muted">
          最近 14 期可用球员档案。仅比较首末均明确的 1–20
          整数值。每个点代表一次采样，分钟只累计本季联赛读到的区间。
        </p>
      </Panel>
      <Panel title="本赛季上场记录">
        <Table
          cols={["比赛", "出场", "首次读到的位置", "覆盖分钟", "末次评分"]}
          rows={p.appearances
            .slice()
            .reverse()
            .map((x) => [
              versus(games.get(x.attempt)),
              x.start ? "首发" : x.sub ? "替补" : "在场",
              x.position,
              x.minutes,
              x.rating,
            ])}
        />
      </Panel>
    </>
  );
}

function Market({ r }) {
  const [only, F] = useState(false);
  const list = r.market.filter((x) => !only || x.current);
  return (
    <Panel
      title="报价与到队后表现"
      aside={<More to="transfers">转会档案</More>}
    >
      <div className="tools">
        <button aria-pressed={only} onClick={() => F(!only)}>
          仅看当前名单
        </button>
      </div>
      <p className="muted">
        按球员显示可识别的报价。名单或场上出现只能证明已在队，成交费用需有游戏确认。贡献按报价后、本季正式联赛可核对样本计算。
      </p>
      <Table
        cols={[
          "目标",
          "报价日",
          "报价原值",
          "确认费用",
          "我方首见",
          "周薪",
          "首发 / 替补",
          "覆盖分钟",
          "末次评分均值",
        ]}
        rows={list.map((x) => [
          x.first ? player(x) : x.name,
          x.day,
          Number(x.offer).toLocaleString("zh-CN"),
          x.fee,
          x.seenBefore ? "报价前已见" : x.first || "未核实",
          x.wage,
          x.first ? x.starts + " / " + x.subs : null,
          x.first ? x.minutes : null,
          x.rating,
        ])}
      />
      <h3>位置补强复核</h3>
      {list
        .filter((x) => x.first)
        .map((x) => (
          <div className="coachAside" key={x.id}>
            {player(x)} <span>{x.position || "位置待核"}</span>
            <span>
              {x.depth?.length ? (
                <>
                  {x.depth
                    .map(
                      (d) => d.tag + " " + d.before + " → " + d.after + " 人",
                    )
                    .join(" · ")}
                  <br />
                  <small>
                    {x.depth[0].day} 至 {x.depth[0].end}
                  </small>
                </>
              ) : (
                "完整名单不足"
              )}
            </span>
            <span>
              {Object.entries(x.positions)
                .map(([pos, n]) => pos + " " + n + " 场")
                .join(" · ") || "本季未观察到联赛出场"}
            </span>
          </div>
        ))}
      <p className="muted">
        对照报价前与最近完整名单。按一线队登记位置分别计数，剔除租借标记，多面手可覆盖多个位置。场次按每场首次读到的位置统计。人数变化还受其他转会影响。
      </p>
      <ReviewLink topic="minutes">核对轮换与上场约定</ReviewLink>
    </Panel>
  );
}

function Room({ r }) {
  const { notes, board } = r.room;
  const promises = notes.flatMap((n) =>
    (n.promises || []).map((p) => ({ ...p, day: n.day })),
  );
  const issues = notes.filter((n) => n.issue);
  return (
    <>
      <Panel title="球员承诺与进度">
        <Table
          cols={["读取日", "球员", "承诺或目标", "当时剩余", "进度"]}
          rows={promises.map((p) => [
            p.day,
            p.name,
            p.kind,
            p.remaining != null ? p.remaining + " 天" : null,
            <b
              className={
                ["差", "很差", "失败"].includes(p.status) ? "coachLoss" : ""
              }
            >
              {p.status}
            </b>,
          ])}
        />
        <p className="muted">
          按已读更新倒序列出能明确归属的条目。天数为当时读数，未在新报告出现不能判定完成。
        </p>
      </Panel>
      <Panel title="士气与队内分歧" aside={<ReviewLink topic="minutes" />}>
        <Table
          cols={[
            "读取日",
            "当事人",
            "原因",
            "当时士气",
            "队内层级",
            "分歧人数",
          ]}
          rows={issues.map(({ day, issue: m }) => [
            day,
            m.name,
            m.reason,
            m.mood,
            m.role,
            m.split,
          ])}
        />
        {r.room.groups?.map((m, i) => (
          <details key={i}>
            <summary>
              {m.day} · {m.name} 的待遇讨论
            </summary>
            <Pairs
              items={[
                [
                  "存在分歧",
                  m.splitCount + " 人 · " + (m.split.join("、") || "姓名待核"),
                ],
                [
                  "已达成一致",
                  m.agreedCount +
                    " 人 · " +
                    (m.agreed.join("、") || "姓名待核"),
                ],
                ["当时不满人数", m.total ? m.unhappy + " / " + m.total : null],
              ]}
            />
            <p className="muted">
              仅列出报告分组内明确可辨的姓名，不代表持久的人际关系。
            </p>
          </details>
        ))}
        <h3>更衣室氛围与凝聚力</h3>
        {notes.some((m) => m.atmosphere || m.cohesion) ? (
          notes
            .filter((n) => n.atmosphere || n.cohesion)
            .map((n, i) => (
              <p key={i}>
                {n.day}　氛围 {n.atmosphere || "待核"} · 凝聚力{" "}
                {n.cohesion || "未读到"} {n.ask && " · 建议关注 " + n.ask}
              </p>
            ))
        ) : (
          <Empty>没有核实的团队氛围读数。</Empty>
        )}
        <h3>董事会对球员支持度的评价变化</h3>
        {board.length ? (
          board.map((b, i) => (
            <p key={i}>
              {b.day}　{b.status}
            </p>
          ))
        ) : (
          <Empty />
        )}
        <p className="muted">
          仅展示明确报告的关系和情绪信号。董事会评价与全队士气分别记录。
        </p>
      </Panel>
    </>
  );
}

function Trend({ r, a }) {
  const { months, seasons } = r.timeline;
  const [club, C] = useState("全部");
  const row = (m) => [
    m.n,
    m.w + " / " + m.d + " / " + m.l,
    m.points,
    m.gf + "∶" + m.ga,
    signed(m.net),
    m.covered,
  ];
  const cols = [
    "场次",
    "胜 / 平 / 负",
    "场均积分",
    "进失球",
    "场均净 xG",
    "xG 场数",
  ];
  return (
    <>
      <Panel title="Agent 决策复查">
        {r.trials?.length ? (
          <Table
            cols={[
              "登记日",
              "主题",
              "执教选择",
              "复查指标",
              "基线",
              "后续",
              "进度",
            ]}
            rows={r.trials.map((t) => [
              t.day,
              topics[t.topic],
              t.action,
              (t.player || "") + t.metric,
              t.before != null
                ? t.before +
                  (t.baseline != null ? "（" + t.baseline + " 场）" : "")
                : null,
              t.after,
              t.progress + "/" + t.target + t.unit,
            ])}
          />
        ) : (
          <Empty>
            还没有 Agent
            登记的执教选择。登记后按后续三场联赛或十四个游戏日自动复查。
          </Empty>
        )}
        <p className="muted">
          选择仅代表 Agent
          的记录，实际执行需核对操作回执。样本不足、对手变化和伤停都会影响结果。
        </p>
      </Panel>
      <Panel
        title="联赛月度走势"
        aside={
          <small>
            {a.club} · {a.league}
          </small>
        }
      >
        <div className="grid half">
          <LineChart
            points={months.map((m) => [m.month, m.points])}
            label="场均积分"
          />
          <LineChart
            points={months.map((m) => [m.month, m.net])}
            label="场均净 xG"
          />
        </div>
        <Table
          cols={["月份", ...cols]}
          rows={months
            .slice()
            .reverse()
            .map((m) => [m.month, ...row(m)])}
        />
      </Panel>
      <Panel
        title="跨赛季与俱乐部"
        aside={
          <Select
            name="球队"
            value={club}
            set={C}
            options={["全部", ...new Set(seasons.map((x) => x.club))]}
          />
        }
      >
        <Table
          cols={["赛季", "球队", "赛事", ...cols]}
          rows={seasons
            .filter((x) => club === "全部" || club === x.club)
            .map((m) => [m.season, m.club, m.competition, ...row(m)])}
        />
        <p className="muted">
          月度按现分支同名联赛的比赛月份排列。历史按存档分支、球队、赛季与赛事分别列出，以已保存赛果为准。场均积分统一按胜三平一折算。不同球队、对手强度与赛制无法直接等同。
        </p>
      </Panel>
    </>
  );
}
