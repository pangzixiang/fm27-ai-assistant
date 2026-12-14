import React, { useState } from "react";
import {
  CalendarDays,
  ChevronDown,
  Database,
  Users,
  LayoutGrid,
  ArrowRightLeft,
} from "lucide-react";
import { Panel, Empty, Link, More, Filter, PlayerLink, Table } from "./common";
import { labels, positions, depth, scoreAt, expiring } from "./depth.js";

const groups = {
  first: "一线队",
  other: "其他梯队",
  loanIn: "租入",
  loanOut: "外租",
};
const skills = {
  pace: "速度",
  acceleration: "爆发力",
  stamina: "耐力",
  strength: "强壮",
  jumping_reach: "弹跳",
  decisions: "决断",
  positioning: "防守站位",
  marking: "盯人",
  tackling: "抢断",
  passing: "传球",
  vision: "视野",
  first_touch: "停球",
  dribbling: "盘带",
  crossing: "传中",
  finishing: "射门",
  heading: "头球",
  handling: "手控球",
  reflexes: "反应",
  one_on_ones: "一对一",
};
const nav = [
  ["depth", "阵容深度", LayoutGrid],
  ["players", "球员合同", Users],
  ["fixtures", "赛程", CalendarDays],
  ["offers", "报价", ArrowRightLeft],
];
function Mark({ n }) {
  return (
    <b
      className="saveMark"
      data-level={!n ? "none" : n >= 18 ? "high" : n >= 15 ? "mid" : "low"}
    >
      {n ?? "–"}
    </b>
  );
}
function personName(p) {
  return p.name.split("·").at(-1).split(" ").at(-1);
}
function best(p) {
  return positions
    .filter((k) => p.ratings[k])
    .sort((a, b) => p.ratings[b] - p.ratings[a]);
}

export function SaveHeader({ d, active }) {
  const s = d.save,
    live = d.connection?.day || d.board?.day;
  return (
    <Panel className="saveHeader">
      <div className="saveStamp">
        <h2>
          <Database size={19} />
          {s.club}　{s.day}
        </h2>
        <small>
          正式存档 ·{" "}
          {new Date(s.saved).toLocaleString("zh-CN", {
            timeZone: "Asia/Hong_Kong",
            month: "2-digit",
            day: "2-digit",
            hour: "2-digit",
            minute: "2-digit",
            hour12: false,
          })}{" "}
          保存
          {live && live !== s.day && " · 游戏上次回读 " + live}
        </small>
      </div>
      <nav aria-label="存档内容">
        {nav.map(([key, label, Icon]) => (
          <Link
            key={key}
            to={key === "players" ? "squad" : "save"}
            params={["depth", "players"].includes(key) ? {} : { tab: key }}
            aria-current={active === key ? "page" : undefined}
          >
            <Icon size={16} />
            {label}
            {key !== "depth" && <span>{s[key].length}</span>}
          </Link>
        ))}
      </nav>
    </Panel>
  );
}

function Contract({ p, day }) {
  return (
    <>
      <b className={expiring(p, day) ? "expires" : ""}>{p.end || "待核实"}</b>
      {p.nextStart && (
        <small>
          后续条款 {p.nextStart} 至 {p.nextEnd}
        </small>
      )}
      {p.group === "loanIn" && <small>原俱乐部合同</small>}
    </>
  );
}

export function SavedPlayer({ save: s }) {
  const p = s.player;
  return (
    <Panel
      className="savedPerson"
      title={p.name}
      aside={<More to="save">阵容深度</More>}
    >
      <div className="saveBio">
        <div>
          <small>
            {s.club} · {s.day} 存档
          </small>
          <b>
            {groups[p.group]} {p.other || ""}
          </b>
          {p.loanEnd && <small>租期至 {p.loanEnd}</small>}
        </div>
        <div>
          <small>{p.birth || "生日未记录"}</small>
          <b>
            {p.age != null ? p.age + " 岁" : "—"} ·{" "}
            {p.height ? p.height + " cm" : "—"}
          </b>
        </div>
        <div>
          <small>左右脚能力 / 20</small>
          <b>
            左 {p.left ?? "–"}　右 {p.right ?? "–"}
          </b>
        </div>
        <div>
          <small>{p.start ? p.start + " 起 · " : ""}合同到期</small>
          <Contract p={p} day={s.day} />
        </div>
      </div>
      <h3>
        位置熟练度 <small>满分 20</small>
      </h3>
      <div className="saveRatings">
        {[...positions]
          .sort((a, b) => p.ratings[b] - p.ratings[a])
          .map((k) => (
            <div key={k}>
              {labels[k]} <small>{k}</small>
              <Mark n={p.ratings[k]} />
            </div>
          ))}
      </div>
      <h3>
        关键属性 <small>满分 20</small>
      </h3>
      <div className="saveRatings">
        {Object.entries(skills).map(([k, name]) => (
          <div key={k}>
            {name}
            <Mark n={p.skills[k]} />
          </div>
        ))}
      </div>
    </Panel>
  );
}

export function SavedRoster({ d, q, set }) {
  const s = d.save,
    [filter, pick] = useState("first"),
    [pos, choose] = useState("");
  const scopes = {
    first: "一线队",
    other: "其他梯队",
    loanOut: "外租",
    expiring: "一年内到期",
    all: "全部",
  };
  const inScope = (p, key) =>
    ({
      all: true,
      first: p.first,
      other: !p.first && p.group !== "loanOut",
      loanOut: p.group === "loanOut",
      expiring: expiring(p, s.day),
    })[key];
  const rows = s.players
    .filter(
      (p) =>
        inScope(p, filter) &&
        [
          p.name,
          p.other,
          p.id,
          ...best(p)
            .filter((k) => p.ratings[k] >= 12)
            .map((k) => k + labels[k]),
        ]
          .join(" ")
          .toLowerCase()
          .includes(q.trim().toLowerCase()),
    )
    .sort((a, b) =>
      pos
        ? b.ratings[pos] - a.ratings[pos]
        : filter === "expiring"
          ? a.end.localeCompare(b.end)
          : positions.indexOf(best(a)[0]) - positions.indexOf(best(b)[0]) ||
            a.name.localeCompare(b.name, "zh"),
    );
  return (
    <>
      <SaveHeader d={d} active="players" />
      <Panel
        className="savedRoster"
        title="球员与合同"
        aside={
          <Filter value={q} set={set} placeholder="球员、位置或外租球队" />
        }
      >
        <div className="saveTools">
          {Object.entries(scopes).map(([k, label]) => (
            <button key={k} aria-pressed={filter === k} onClick={() => pick(k)}>
              {label} {s.players.filter((p) => inScope(p, k)).length}
            </button>
          ))}
          <select
            aria-label="按位置熟练度排序"
            value={pos}
            onChange={(e) => choose(e.target.value)}
          >
            <option value="">按擅长位置分组</option>
            {positions.map((k) => (
              <option key={k} value={k}>
                {labels[k]}熟练度 ↓
              </option>
            ))}
          </select>
        </div>
        <p className="muted">
          共 {rows.length} 人 ·
          选位置可按熟练度排序。点姓名查看全部位置、左右脚和关键属性。
        </p>
        <Table
          cols={[
            "球员",
            "位置熟练度 / 20",
            "年龄 · 身高",
            "左脚 / 右脚",
            "合同到期",
          ]}
          rows={rows.map((p) => [
            <>
              <PlayerLink id={p.id}>{p.name}</PlayerLink>
              <small>
                {groups[p.group]} {p.other || ""}
                {p.loanEnd && " · 租期至 " + p.loanEnd}
              </small>
            </>,
            <div className="posList">
              {(pos
                ? [pos]
                : best(p)
                    .filter((k) => p.ratings[k] >= 12)
                    .slice(0, 3)
              ).map((k) => (
                <span key={k}>
                  {labels[k]} <Mark n={p.ratings[k]} />
                </span>
              ))}
            </div>,
            <>
              {p.age != null ? p.age + " 岁" : "—"}
              <small>{p.height && p.height + " cm"}</small>
            </>,
            (p.left ?? "–") + " / " + (p.right ?? "–"),
            <Contract p={p} day={s.day} />,
          ])}
        />
      </Panel>
    </>
  );
}

const lines = [
  ["ST"],
  ["AML", "AMC", "AMR"],
  ["ML", "MC", "MR"],
  ["WBL", "DM", "WBR"],
  ["DL", "DC", "DR"],
  ["GK"],
];
function Pitch({ s, plan }) {
  const [phase, pick] = useState("ip");
  const people = new Map(s.players.map((p) => [p.id, p]));
  const spots = plan.slots.map((v, i) => ({
    key: i,
    pos: v[phase],
    p: people.get(s.starters[i]),
  }));
  const changed = plan.slots.some((v) => v.ip !== v.oop);
  const bench = s.bench.map((id) => people.get(id)).filter(Boolean);
  return (
    <Panel
      className="saveXI"
      title="存档首发"
      aside={
        changed ? (
          <div className="saveTools">
            {["ip", "oop"].map((k) => (
              <button
                key={k}
                onClick={() => pick(k)}
                aria-pressed={phase === k}
              >
                {k === "ip" ? "有球" : "无球"}
              </button>
            ))}
          </div>
        ) : (
          <small>有球与无球站位相同</small>
        )
      }
    >
      <div className="savePitch" aria-label="存档首发站位">
        <svg
          aria-hidden="true"
          viewBox="0 0 340 420"
          preserveAspectRatio="none"
        >
          <rect x="9" y="9" width="322" height="402" rx="2" />
          <path d="M9 210H331 M75 9V68H265V9 M125 9V30H215V9 M75 411V352H265V411 M125 411V390H215V411" />
          <circle cx="170" cy="210" r="38" />
        </svg>
        {lines.map((line) => {
          const group = spots
            .filter((x) => line.includes(x.pos))
            .sort(
              (a, b) =>
                line.indexOf(a.pos) - line.indexOf(b.pos) || b.key - a.key,
            );
          return (
            group.length > 0 && (
              <div key={line[0]} className="pitchRow">
                {group.map(({ p, key, pos }) => (
                  <div key={key}>
                    <span>
                      {labels[pos]} <Mark n={p?.ratings[pos]} />
                    </span>
                    {p ? (
                      <Link to="player" params={{ id: p.id }} title={p.name}>
                        {personName(p)}
                      </Link>
                    ) : (
                      <b>空位</b>
                    )}
                  </div>
                ))}
              </div>
            )
          );
        })}
      </div>
      <h3>
        存档替补 <small>{bench.length} 人</small>
      </h3>
      <div className="saveNames">
        {bench.map((p) => (
          <PlayerLink key={p.id} id={p.id}>
            {personName(p)}
          </PlayerLink>
        ))}
      </div>
      <p className="muted">
        数字为该位置的熟练度。首发和替补取自保存时的战术名单，比赛报名以赛前为准。
      </p>
    </Panel>
  );
}

function Depth({ s }) {
  const [n, setPlan] = useState(0),
    [min, setMin] = useState(18),
    [youth, include] = useState(false);
  const plan = s.plans[n];
  if (!plan)
    return (
      <Panel>
        <Empty>本次没有可识别的一线队阵型。</Empty>
        <More to="squad">查看球员与合同</More>
      </Panel>
    );
  const report = depth(s, plan, min, youth);
  const { first, second, shared } = report;
  const rows = [...report.rows].sort(
    (a, b) => b.missing - a.missing || a.youth.length - b.youth.length,
  );
  const gaps = rows.filter((r) => r.missing);
  const promoted = !youth && gaps.length ? depth(s, plan, min, true) : null;
  const nameList = (list, r) =>
    list.map((p) => (
      <span key={p.id}>
        <PlayerLink id={p.id}>{p.name}</PlayerLink> <Mark n={scoreAt(p, r)} />
        {shared.has(p.id) && <small>兼任</small>}
        {!p.first && <small>梯队</small>}
        {expiring(p, s.day) && <small className="expires">一年内到期</small>}
      </span>
    ));
  return (
    <>
      <div className="saveFormation">
        {s.plans.length === 1 ? (
          <b>{plan.name || "一线队阵型"}</b>
        ) : (
          <label>
            按阵型试算{" "}
            <select
              aria-label="阵型"
              value={n}
              onChange={(e) => setPlan(Number(e.target.value))}
            >
              {s.plans.map((t, i) => (
                <option key={i} value={i}>
                  槽 {t.index + 1} · {t.name}
                </option>
              ))}
            </select>{" "}
            <small>存档未标明启用槽位</small>
          </label>
        )}
        <More to="transfers">查看转会与引援</More>
      </div>
      <div className="saveLayout">
        <Pitch s={s} plan={plan} />
        <Panel
          className="saveDepth"
          title="阵容深度"
          aside={
            <small>
              一线队 {s.players.filter((p) => p.first).length} 人 · 外租{" "}
              {s.players.filter((p) => p.group === "loanOut").length} 人
            </small>
          }
        >
          <div className="saveTools">
            <span>最低熟练度</span>
            {[12, 15, 18, 20].map((x) => (
              <button
                key={x}
                aria-pressed={x === min}
                onClick={() => setMin(x)}
              >
                {x}
              </button>
            ))}
            <label>
              <input
                type="checkbox"
                checked={youth}
                onChange={(e) => include(e.target.checked)}
              />
              含其他梯队
            </label>
          </div>
          <div
            className="saveVerdict"
            aria-live="polite"
            data-short={gaps.length > 0}
          >
            <div>
              <span>
                首套 <b>{first}</b> / 11
              </span>
              <span>
                轮换 <b>{second}</b> / 11
              </span>
            </div>
            <strong>
              {gaps.length
                ? "两套阵容还缺 " + (22 - first - second) + " 人"
                : "两套阵容均可配齐"}
            </strong>
            {gaps.length > 0 && (
              <div>
                {gaps.map((r) => (
                  <span key={r.label}>
                    {r.label}缺 {r.missing} 人
                  </span>
                ))}
              </div>
            )}
            {promoted && (
              <small>
                计入梯队后
                {promoted.first + promoted.second === 22
                  ? "可补齐两套阵容"
                  : "仍缺" +
                    promoted.rows
                      .filter((r) => r.missing)
                      .map((r) => r.label + " " + r.missing + " 人")
                      .join("、")}
              </small>
            )}
          </div>
          <div className="depthLine depthLabels">
            <span>位置 / 每套席位</span>
            <span>达标</span>
            <span>两套分配</span>
            <span />
          </div>
          {rows.map((r) => (
            <details key={r.label} className="depthGroup">
              <summary className="depthLine">
                <span>
                  {r.label} <small>× {r.need}</small>
                </span>
                <span>{r.choices.length} 人</span>
                <b data-short={r.missing > 0}>
                  {r.missing ? "缺 " + r.missing + " 人" : "已覆盖"}
                </b>
                <ChevronDown size={15} />
              </summary>
              {[
                ["首套", r.primary],
                ["轮换", r.cover],
                [
                  "其他达标",
                  r.choices.filter(
                    (p) => !r.primary.includes(p) && !r.cover.includes(p),
                  ),
                ],
                ["其他梯队", youth ? [] : r.youth],
                [
                  "一线队接近门槛",
                  r.missing
                    ? s.players
                        .filter(
                          (p) =>
                            p.first &&
                            scoreAt(p, r) >= min - 3 &&
                            scoreAt(p, r) < min,
                        )
                        .sort((a, b) => scoreAt(b, r) - scoreAt(a, r))
                        .slice(0, 3)
                    : [],
                ],
              ].map(
                ([label, list]) =>
                  list.length > 0 && (
                    <div className="depthNames" key={label}>
                      <b>{label}</b>
                      {nameList(list, r)}
                    </div>
                  ),
              )}
              {!r.choices.length && (
                <p className="muted">所选范围内无人达到门槛。</p>
              )}
              {r.direct < r.missing && (
                <p className="muted">
                  部分人选已分配到其他位置，可调整兼任安排。
                </p>
              )}
            </details>
          ))}
          <p className="muted">
            展开查看人选。两阶段站位不同取较低分，每人只占一个席位，外租不计。按位置试排，未计伤停、报名限制和球员实力差距。
          </p>
        </Panel>
      </div>
    </>
  );
}

export function SaveOffers({ s }) {
  const names = { buy: "买入", sell: "卖出", loanIn: "租入", loanOut: "租出" };
  return (
    <Panel
      title="存档中的报价"
      aside={
        <small>
          {s.day} · {s.offers.length} 份
        </small>
      }
    >
      {!s.offers.length ? (
        <Empty>本次存档未读到涉及本队的在谈报价。</Empty>
      ) : (
        <>
          <p className="muted">在谈报价单列，未计入赛季成交。</p>
          <Table
            cols={["意向", "球员", "对方俱乐部", "阶段"]}
            rows={s.offers.map((o) => [
              names[o.kind],
              o.name,
              o.other,
              { SUBMITTED: "已提交", CONTRACT: "合同阶段" }[o.stage] ||
                "待核实",
            ])}
          />
        </>
      )}
    </Panel>
  );
}

export function Save({ d, p }) {
  const s = d.save,
    tab = ["fixtures", "offers"].includes(p.tab) ? p.tab : "depth";
  if (!s)
    return (
      <Panel>
        <Empty>
          当前生涯尚无可用的存档快照。正式存档写入并完成读取后会自动显示。
        </Empty>
      </Panel>
    );
  return (
    <>
      <SaveHeader d={d} active={tab} />
      {tab === "depth" ? (
        <Depth s={s} />
      ) : tab === "offers" ? (
        <SaveOffers s={s} />
      ) : (
        <Panel
          title="一线队赛程"
          aside={<small>已排定 {s.fixtures.length} 场</small>}
        >
          <Table
            cols={["比赛日", "场地", "对手"]}
            rows={s.fixtures.map((f) => [
              f.day,
              { home: "主场", away: "客场", neutral: "中立场" }[f.venue],
              f.opponent,
            ])}
          />
        </Panel>
      )}
      <p className="muted">
        数据来自 FM27 {s.build}{" "}
        存档，球员中文名沿用同一生涯的回读记录。游戏未保存的变动会在下次存档后更新。
      </p>
    </>
  );
}
