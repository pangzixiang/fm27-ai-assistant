import React, { useState } from "react";
import { ChartNoAxesCombined, ChevronRight, LockKeyhole } from "lucide-react";
import {
  Link,
  url,
  Panel,
  Pairs,
  More,
  Empty,
  MatchLink,
  PlayerLink,
  Filter,
  Table,
} from "./common";
import { Review, ReviewLink } from "./review.jsx";
import { periods, sample, summarize, matchesInPeriod } from "./coach.js";

const tabs = {
  games: "比赛表现",
  lineup: "选人与轮换",
  training: "训练反馈",
  review: "深度分析",
};
const scopes = { all: "本赛季", recent: "近五场", home: "主场", away: "客场" };
const signed = (v) => (v == null ? "—" : (v > 0 ? "+" : "") + v.toFixed(2));
const fmt = (v, digits = 2) => (v == null ? "—" : v.toFixed(digits));
const stale = (d) => d.connection?.day && d.connection.day !== d.coach.day;

export function CoachBrief({ d }) {
  const a = d.coach;
  if (!a) return null;
  const stats = summarize(a.games);
  const hints = {
    games: stats.xgCount
      ? [
          "近 " +
            a.games.length +
            " 场联赛 · 场均净 xG" +
            (stats.xgCount === a.games.length
              ? ""
              : "（" + stats.xgCount + " 场可用）"),
          signed(stats.net),
        ]
      : ["比赛表现", "待采样"],
    lineup: ["位置待复查", a.checked ? a.flagged + " 处" : "待采样"],
    training: ["近八周训练反馈", a.mailCount + " 封"],
  };
  return (
    <section className="coachBrief">
      <div className="briefHeading">
        <Link to="coach">
          <ChartNoAxesCombined size={20} />
          助教分析{stale(d) && <small>{a.day}</small>}
        </Link>
        <Link to="academy">
          青训中心
          <ChevronRight size={15} />
        </Link>
      </div>
      {Object.entries(hints).map(([tab, [title, value]]) => (
        <Link
          key={tab}
          to="coach"
          params={tab === "games" ? { tab, scope: "recent" } : { tab }}
        >
          <span>{title}</span>
          <strong>{value}</strong>
          <ChevronRight size={15} />
        </Link>
      ))}
    </section>
  );
}

export function Coach({ d, p }) {
  const a = d.coach;
  if (!a)
    return (
      <Panel title="等待执教快照">
        <Empty>
          还没有与当前存档、球队和游戏日一致的数据。待档案同步后刷新。
        </Empty>
      </Panel>
    );
  const tab = Object.hasOwn(tabs, p.tab) ? p.tab : "games";
  return (
    <>
      <div className="coachTop">
        <nav aria-label="助教分析">
          {Object.entries(tabs).map(([key, label]) => (
            <Link
              key={key}
              to="coach"
              params={{ tab: key }}
              aria-current={key === tab ? "page" : undefined}
            >
              {label}
            </Link>
          ))}
        </nav>
        <span>
          <b>{a.club}</b> · 档案 {a.day}
        </span>
      </div>
      {stale(d) && (
        <p className="coachNote" role="status">
          采集器游戏日为 {d.connection.day}，与档案日期不同。以下内容仅代表{" "}
          {a.day} 的记录。
        </p>
      )}
      {!!a.mandate?.checks.length && (
        <p className="coachNote">
          <Link to="academy" params={{ tab: "board" }}>
            董事会要求
          </Link>
          {" · "}
          {a.mandate.checks[0]}　<Link to="goals">核对玩家目标</Link>
        </p>
      )}
      {a.truncated && tab !== "games" && (
        <p className="coachNote">名单不完整，仅展示已核对的球员。</p>
      )}
      {tab !== "review" && a.review && (
        <div className="reviewShortcuts">
          {{
            games: ["opponent", "changes", "plans", "trend"],
            lineup: ["minutes", "growth", "market", "room"],
            training: ["training", "growth", "room"],
          }[tab].map((topic) => (
            <ReviewLink key={topic} topic={topic} />
          ))}
        </div>
      )}
      {tab === "review" ? (
        <Review a={a} p={p} />
      ) : tab === "games" ? (
        <Results a={a} p={p} />
      ) : tab === "lineup" ? (
        <Lineup a={a} />
      ) : (
        <Training a={a} />
      )}
    </>
  );
}

function Switches({ options, value, set, label }) {
  return (
    <div role="group" className="coachSwitch" aria-label={label}>
      {Object.entries(options).map(([key, name]) => (
        <button key={key} aria-pressed={key === value} onClick={() => set(key)}>
          {name}
        </button>
      ))}
    </div>
  );
}

function Results({ a, p }) {
  const [{ scope, period }, setFilters] = useState({
    scope: Object.hasOwn(scopes, p.scope) ? p.scope : "all",
    period: /^(-1|[0-5])$/.test(p.period) ? Number(p.period) : undefined,
  });
  function change(nextScope, nextPeriod) {
    const params = { tab: "games", scope: nextScope };
    if (nextPeriod !== undefined) params.period = nextPeriod;
    // Keep the selected sample when returning from a match without refetching on each click.
    history.replaceState(history.state, "", url("coach", params));
    setFilters({ scope: nextScope, period: nextPeriod });
  }
  const games = sample(a.games, scope),
    stats = summarize(games);
  if (!a.games.length)
    return (
      <Panel title="联赛表现" aside={<More to="standings">积分榜</More>}>
        <Empty>暂无本赛季、同一存档分支下可核实的正式联赛赛果。</Empty>
      </Panel>
    );
  return (
    <>
      <div className="coachTop">
        <h2>
          {a.season}　{a.league}
        </h2>
        <Switches
          label="比赛范围"
          options={scopes}
          value={scope}
          set={change}
        />
      </div>
      {a.played != null && a.played !== a.games.length && (
        <p className="coachNote">
          积分榜记录 {a.played} 场，可核实赛果 {a.games.length}{" "}
          场。分析仅使用可核实的样本。
        </p>
      )}
      {games.length ? (
        <div className="grid coachResults">
          <GoalChart
            stats={stats}
            games={games}
            selected={period}
            select={(i) => change(scope, i)}
          />
          <div>
            <Panel title="场均表现" aside={<More to="standings">积分榜</More>}>
              <div className="coachRecord" aria-live="polite">
                <b>
                  {games.length} 场　{stats.wins} 胜 {stats.draws} 平{" "}
                  {stats.losses} 负
                </b>
                <div>
                  <span>
                    场均积分<strong>{fmt(stats.points)}</strong>
                  </span>
                  <span>
                    场均净 xG
                    <strong className={stats.net < 0 ? "coachLoss" : ""}>
                      {signed(stats.net)}
                    </strong>
                  </span>
                </div>
              </div>
              <div className="coachMetrics">
                <div>
                  <small>指标</small>
                  <small>我方</small>
                  <small>对手</small>
                </div>
                {stats.lines.map(({ label, means, n }, i) => (
                  <div key={label}>
                    <span>
                      {label}
                      {n !== games.length && <small> · {n} 场</small>}
                    </span>
                    {means.map((v, j) => (
                      <b key={j}>{fmt(v, i === 4 ? 3 : 2)}</b>
                    ))}
                  </div>
                ))}
              </div>
              <p className="muted">
                净 xG 为我方预期进球减去对手预期进球。缺失项按有记录的场次计算。
              </p>
            </Panel>
            {games.at(-1).intervals && <Segments game={games.at(-1)} />}
          </div>
        </div>
      ) : (
        <Panel>
          <Empty>这一范围内还没有已核实的比赛。</Empty>
        </Panel>
      )}
    </>
  );
}

function GoalChart({ stats, games, selected, select }) {
  const { covered, time } = stats;
  const peak = Math.max(...time.flat(), 1);
  const worst = Math.max(...time.map(([gf, ga]) => ga - gf));
  const period = covered
    ? (selected ??
      (worst > 0 ? time.findIndex(([gf, ga]) => ga - gf === worst) : -1))
    : -1;
  const list =
    period < 0
      ? games.map((game) => ({ game })).reverse()
      : matchesInPeriod(games, period);
  return (
    <Panel
      className="goalChart"
      title="进失球时段"
      aside={
        <small>
          比分核对通过 {covered} / {games.length} 场
        </small>
      }
    >
      {covered ? (
        <>
          <div className="goalLegend">
            <b>进球</b>
            <small>比赛分钟</small>
            <b>失球</b>
          </div>
          {time.map(([gf, ga], i) => (
            <button
              key={i}
              aria-pressed={period === i}
              className="goalRow"
              aria-label={
                periods[i] + " 分钟，进 " + gf + " 球，失 " + ga + " 球"
              }
              onClick={() => select(period === i ? -1 : i)}
            >
              <svg aria-hidden="true" width="100%" height="13">
                <rect
                  x={(1 - gf / peak) * 100 + "%"}
                  width={(gf / peak) * 100 + "%"}
                  height="13"
                  rx="3"
                />
              </svg>
              <b>{gf}</b>
              <span>{periods[i]}′</span>
              <b>{ga}</b>
              <svg aria-hidden="true" width="100%" height="13">
                <rect width={(ga / peak) * 100 + "%"} height="13" rx="3" />
              </svg>
            </button>
          ))}
          <p className="muted">
            点选时段查看进球和失球发生在哪些比赛。只统计事件能与终场比分核对的场次。
          </p>
        </>
      ) : (
        <Empty>没有能与终场比分核对的进球时间线。</Empty>
      )}
      <div className="coachListTitle">
        <h3 aria-live="polite">
          {period < 0 ? "全部比赛" : periods[period] + "′ 发生进失球"} ·{" "}
          {list.length} 场
        </h3>
        {period >= 0 && <button onClick={() => select(-1)}>全部比赛</button>}
      </div>
      {list.length ? (
        <div className="periodGames">
          {list.map(({ game: g, events }) => (
            <MatchLink m={g} key={g.attempt}>
              <span>
                <small>
                  {g.date} · {g.home ? "主" : "客"}
                </small>
                <b>{g.opponent}</b>
              </span>
              <span>
                {events?.map(([min, side], i) => (
                  <span key={i} className={side ? "coachLoss" : ""}>
                    {min}′{side ? "失" : "进"}
                  </span>
                ))}
              </span>
              <strong aria-label={"全场我方 " + g.gf + " 比 " + g.ga}>
                {g.gf}∶{g.ga}
              </strong>
              <ChevronRight size={16} />
            </MatchLink>
          ))}
        </div>
      ) : (
        <Empty>已核对的场次在此时段没有进失球。</Empty>
      )}
      <small>
        终场比分按我方在前显示。进入比赛复盘可对照换人、战术和事件。
      </small>
    </Panel>
  );
}

function Segments({ game }) {
  return (
    <Panel
      title="最近一场拆解"
      aside={<MatchLink m={game}>比赛复盘 ↗</MatchLink>}
    >
      <b>
        {game.date} · {game.opponent}
      </b>
      <div className="coachMetrics segments">
        <div>
          <small>区间</small>
          <small>新增射门</small>
          <small>新增 xG</small>
        </div>
        {game.intervals.map(({ start, end, shots, xg }, i) => (
          <div key={i}>
            <span>
              {start}–{end}′
            </span>
            <b>{shots.join("∶")}</b>
            <b>{xg.map((x) => fmt(x)).join("∶")}</b>
          </div>
        ))}
      </div>
      <p className="muted">
        我方在前。只对比间隔至少 15 分钟的实测读数，未覆盖部分不推算。
      </p>
    </Panel>
  );
}

const flagNames = {
  injured: "伤病",
  loan: "租借",
  suspended: "停赛",
  ineligible: "资格受限",
};
function Person({ row }) {
  return <PlayerLink id={row.id}>{row.name}</PlayerLink>;
}

function Lineup({ a }) {
  const starters = a.roster.filter((r) => r.selection);
  const flags = starters
    .filter((r) => r.selection.review)
    .sort((x, y) => x.selection.level - y.selection.level);
  const n = starters.filter((r) => r.selection.level != null).length;
  const unavailable = a.roster.filter((r) => r.flags.length);
  const active = a.roster
    .filter((r) => !r.flags.length)
    .sort((x, y) => (y.fatigue ?? -Infinity) - (x.fatigue ?? -Infinity));
  const [group, setGroup] = useState("starters");
  const players = { starters, active, unavailable }[group];
  return (
    <>
      <div className="grid coachResults">
        <Panel title="位置待复查" aside={<More to="tactics">战术板</More>}>
          <p className="muted">
            按战术页当前选择，已取得 {n} / {starters.length}{" "}
            人的位置熟练度。低于 15/20 提醒复查。
          </p>
          {flags.length ? (
            flags.map((r) => {
              const s = r.selection;
              return (
                <div className="coachFlag" key={r.id}>
                  <div className="coachSlot">
                    <b>{s.position}</b>
                    <span>
                      <Person row={r} />
                      <small>
                        {s.family} 熟练度 · {s.asOf}
                      </small>
                    </span>
                    <strong>
                      {s.level}
                      <small> /20</small>
                    </strong>
                  </div>
                  {s.options.length ? (
                    s.options.map((opt) => (
                      <div key={opt.id} className="coachOption">
                        <span>
                          <Person row={opt} />
                          <small>档案 {opt.asOf}</small>
                        </span>
                        <span>
                          {opt.from
                            ? "从 " + opt.from + " 调位，需补原位"
                            : "未入当前十一人"}
                        </span>
                        <b>{opt.level} /20</b>
                      </div>
                    ))
                  ) : (
                    <Empty>没有资料充分且达到复查线的候选人。</Empty>
                  )}
                </div>
              );
            })
          ) : (
            <Empty>
              {n
                ? "已取得熟练度的球员中，暂无低于复查线者。"
                : "等待同日战术、名单与近期球员档案匹配。"}
            </Empty>
          )}
          <p className="muted">
            相邻中路位置按同一位置核对。候选人需另查体能、资格和医疗限制，同一人只能补一个位置。
          </p>
        </Panel>
        <Panel title="轮换观察" aside={<More to="squad">全队档案</More>}>
          <h3>队内疲劳较高</h3>
          <div className="coachMetrics">
            <div>
              <small>球员</small>
              <small>疲劳</small>
              <small>体况</small>
            </div>
            {active
              .filter((r) => r.fatigue > 0)
              .slice(0, 4)
              .map((r) => (
                <div key={r.id}>
                  <Person row={r} />
                  <b>{r.fatigue}</b>
                  <span>{r.condition ?? "—"}</span>
                </div>
              ))}
          </div>
          {!active.some((r) => r.fatigue > 0) && (
            <Empty>暂无可列出的疲劳记录。</Empty>
          )}
          <h3>伤停与资格</h3>
          {unavailable.length ? (
            unavailable.map((r) => (
              <div className="coachAside" key={r.id}>
                <Person row={r} />
                <span>{r.flags.map((f) => flagNames[f]).join(" · ")}</span>
              </div>
            ))
          ) : (
            <Empty>未读到限制标记。</Empty>
          )}
          <p className="muted">
            疲劳和风险为游戏原值，不能当成受伤概率。高体况也可能伴随高疲劳。
          </p>
        </Panel>
      </div>
      <Panel
        className="coachTable"
        title="阵容明细"
        aside={
          <Switches
            label="名单范围"
            options={{
              starters: "当前首选",
              active: "无标记",
              unavailable: "有限制",
            }}
            value={group}
            set={setGroup}
          />
        }
      >
        {starters.length > 0 && (
          <p>
            有球 {a.formation.ip || "—"}　 · 　无球 {a.formation.oop || "—"}
          </p>
        )}
        <Table
          cols={[
            "球员",
            "位置",
            "熟练度",
            "有球职责",
            "无球职责",
            "体况",
            "锐度",
            "疲劳",
            "伤病风险值",
          ]}
          rows={players.map((r) => [
            <Person row={r} />,
            r.selection?.position,
            r.selection?.level != null ? (
              <b className={r.selection.review ? "coachLoss" : ""}>
                {r.selection.level}/20
              </b>
            ) : null,
            r.selection?.ip,
            r.selection?.oop,
            r.condition,
            r.sharpness,
            r.fatigue,
            r.risk,
          ])}
        />
      </Panel>
    </>
  );
}

const reasonNames = {
  oop: "无球个人训练效果低",
  role: "有球个人训练效果低",
  focus: "附加训练效果低",
};
export function PlayerToday({ board, row, showName = true }) {
  const s = row.selection,
    plan = row.plan;
  return (
    <Panel
      className="coachPlayer"
      title={showName ? row.name : "当日状态"}
      aside={
        <More to="coach" params={{ tab: "lineup" }}>
          选人与轮换
        </More>
      }
    >
      <p className="muted">
        {board.club} · {board.day} 当日采样
      </p>
      <Pairs
        items={[
          [
            "身体状态",
            "体况 " +
              (row.condition ?? "—") +
              "　锐度 " +
              (row.sharpness ?? "—") +
              "　疲劳 " +
              (row.fatigue ?? "—"),
          ],
          ["限制标记", row.flags.map((f) => flagNames[f]).join(" · ")],
          [
            "战术选择",
            s &&
              s.position +
                " · 有球 " +
                (s.ip || "—") +
                " / 无球 " +
                (s.oop || "—"),
          ],
          [
            "位置熟练度",
            s?.level && s.family + " · " + s.level + "/20　档案 " + s.asOf,
          ],
          [
            "个人训练",
            plan ? (
              <span>
                有球 {plan.ip || "—"} / 无球 {plan.oop || "—"}
                <br />
                附加 {plan.focus || "—"} · {plan.intensity || "—"}
              </span>
            ) : null,
          ],
          ...row.feedback.map((r) => [
            "近八周反馈",
            <span>
              {reasonNames[r.reason] ?? r.reason} ×{r.dates.length}{" "}
              {r.status === "empty" ? "· 该项已空，待新反馈" : ""}
              <br />
              <small>读取日 {r.dates.join(" · ")}</small>
            </span>,
          ]),
        ]}
      />
      <div className="actions">
        <More to="coach" params={{ tab: "training" }}>
          训练反馈与周历
        </More>
      </div>
    </Panel>
  );
}

function Feedback({ a }) {
  return (
    <Panel
      title="近八周训练不满"
      aside={<b className="coachMails">{a.mailCount} 封已读反馈</b>}
    >
      {a.feedback.length ? (
        <>
          <div className="mailColumns" aria-hidden="true">
            <span>球员与反馈次数</span>
            <span>投诉项目与读取日期</span>
            <span>当日计划与复查建议</span>
          </div>
          {a.feedback.map((r, i) => (
            <div className="mailEntry" key={i}>
              <div>
                <Person row={r} /> <b>×{r.dates.length}</b>
              </div>
              <div>
                <strong>{reasonNames[r.reason] ?? r.reason}</strong>
                <small>{r.dates.join(" · ")}</small>
              </div>
              <div>
                {r.status === "empty" ? (
                  <>
                    <strong>该项已空</strong>
                    <small>无需重复清除，等待新反馈。</small>
                  </>
                ) : r.status === "check" ? (
                  <>
                    <strong>当前为{r.current}</strong>
                    <small>核实是否仍为被投诉的项目。</small>
                  </>
                ) : r.status === "unknown" ? (
                  "具体项目待核实"
                ) : (
                  "身份或当日计划待核实"
                )}
              </div>
            </div>
          ))}
          <p className="muted">
            按已读邮件编号去重，群体反馈可能涉及多人。日期为读取时的游戏日，未收到新反馈不能证明球员已经满意。
          </p>
        </>
      ) : (
        <Empty>近八周没有匹配到已读训练投诉，满意度未知。</Empty>
      )}
    </Panel>
  );
}

function Calendar({ a }) {
  const days = [...new Set(a.calendar.map((r) => r.date))].sort();
  const weekday = (date) =>
    "日一二三四五六"[new Date(date + "T00:00:00Z").getUTCDay()];
  return (
    <Panel
      title="训练周历"
      aside={
        <small>
          {a.delegated == null
            ? "委派状态未知"
            : a.delegated
              ? "已委派给职员"
              : "未委派"}
          　<LockKeyhole size={13} /> 已锁定
        </small>
      }
    >
      {days.length ? (
        <div className="coachWeek">
          {days.map((day) => (
            <div key={day}>
              <b>
                {day.slice(5)}
                <small>周{weekday(day)}</small>
              </b>
              {a.calendar
                .filter((r) => r.date === day)
                .sort((x, y) => x.slot - y.slot)
                .map((slot) => (
                  <span
                    key={slot.slot}
                    className={
                      slot.match ? "gameSlot" : slot.recovery ? "restSlot" : ""
                    }
                  >
                    {slot.name || "—"}
                    {slot.locked && (
                      <LockKeyhole aria-label="已锁定" size={12} />
                    )}
                  </span>
                ))}
            </div>
          ))}
        </div>
      ) : (
        <Empty>还没有当日及之后的训练日程。</Empty>
      )}
    </Panel>
  );
}

function Training({ a }) {
  const [q, set] = useState("");
  const [group, choose] = useState("all");
  const list = a.roster.filter(
    (r) =>
      r.plan &&
      (group === "all" ||
        (group === "diff"
          ? r.different
          : a.feedback.some((m) => m.id === r.id))) &&
      r.name.toLowerCase().includes(q.trim().toLowerCase()),
  );
  return (
    <>
      <Feedback a={a} />
      <Calendar a={a} />
      <Panel
        className="coachTable"
        title="个人训练对照"
        aside={<Filter value={q} set={set} placeholder="搜索球员姓名" />}
      >
        <div className="coachTop">
          <Switches
            label="训练计划筛选"
            options={{ all: "全部计划", diff: "职责有差异", mail: "有反馈" }}
            value={group}
            set={choose}
          />
          <small aria-live="polite">匹配 {list.length} 人</small>
        </div>
        <p className="muted">
          对照当前十一人的场上职责与训练项目。名称差异可能来自长期培养目标，伤病和租借球员不参与差异筛选。
        </p>
        {list.length ? (
          <Table
            cols={[
              "球员",
              "有球训练",
              "无球训练",
              "有球职责",
              "无球职责",
              "附加项目",
              "训练强度",
            ]}
            rows={list.map((r) => [
              <Person row={r} />,
              r.plan.ip || "—",
              r.plan.oop || "—",
              r.selection?.ip,
              r.selection?.oop,
              r.plan.focus,
              r.plan.intensity,
            ])}
          />
        ) : (
          <Empty>
            {a.roster.some((r) => r.plan)
              ? "没有匹配的训练计划。"
              : "等待同日个人计划与名单匹配。"}
          </Empty>
        )}
      </Panel>
    </>
  );
}
