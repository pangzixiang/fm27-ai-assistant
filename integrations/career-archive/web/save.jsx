import React, { useState } from "react";
import { ChevronDown, Check, AlertCircle, Database } from "lucide-react";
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
function academyLabel(p) {
  if (p?.academyOrigin === "intake") return "本队青训";
  if (p?.academyOrigin === "likely") return "本队青训 · 推定";
  return null;
}
function AcademyBadge({ p, compact = false }) {
  const label = academyLabel(p);
  if (!label) return null;
  const Tag = compact ? "abbr" : "span";
  return (
    <Tag
      className="academyBadge"
      data-origin={p.academyOrigin}
      title={compact ? label : undefined}
    >
      {compact ? (p.academyOrigin === "likely" ? "青训?" : "青训") : label}
    </Tag>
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

export function SaveStamp({ d }) {
  const s = d.save,
    live = d.connection?.day || d.board?.day;
  return (
    <div className="saveStamp">
      <span>
        <Database size={15} aria-hidden="true" />
        {s.club}　存档日 <time>{s.day}</time>
      </span>
      <time dateTime={s.saved}>
        {new Date(s.saved).toLocaleString("zh-CN", {
          timeZone: "Asia/Hong_Kong",
          month: "2-digit",
          day: "2-digit",
          hour: "2-digit",
          minute: "2-digit",
          hour12: false,
        })}{" "}
        保存
      </time>
      {live && live !== s.day && <strong>游戏上次回读 {live}</strong>}
    </div>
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

export function SavedPlayer({ save: s, children }) {
  const p = s.player;
  return (
    <Panel
      className="savedPerson"
      title={
        <>
          {p.name} <AcademyBadge p={p} />
        </>
      }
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
          {p.academyOrigin === "intake" && (
            <small>{p.academySeen} 招新期间首次出现在青年队名单</small>
          )}
          {p.academyOrigin === "likely" && (
            <small>
              存档只列本队为培养俱乐部，未记录加盟日，缺少同期招新记录。
            </small>
          )}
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
      {children}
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
  const likely = s.players.filter((p) => p.academyOrigin === "likely").length;
  const scopes = {
    first: "一线队",
    other: "其他梯队",
    loanOut: "外租",
    academy: "本队青训",
    expiring: "一年内到期",
    all: "全部",
  };
  const inScope = (p, key) =>
    ({
      all: true,
      first: p.first,
      other: !p.first && p.group !== "loanOut",
      loanOut: p.group === "loanOut",
      academy: !!academyLabel(p),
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
    <Panel className="savedRoster">
      <div className="rosterBar">
        <Filter value={q} set={set} placeholder="球员、位置或外租球队" />
        <More to="save">阵容深度</More>
      </div>
      <div className="saveTools">
        {Object.entries(scopes).map(([k, label]) => (
          <button key={k} aria-pressed={filter === k} onClick={() => pick(k)}>
            {label} {s.players.filter((p) => inScope(p, k)).length}
            {k === "academy" && likely > 0 && `（含推定 ${likely}）`}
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
      {q.trim() && <small role="status">匹配 {rows.length} 人</small>}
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
            <PlayerLink id={p.id}>{p.name}</PlayerLink> <AcademyBadge p={p} />
            {(p.group !== filter || p.other || p.loanEnd) && (
              <small>
                {[
                  p.group !== filter && groups[p.group],
                  p.other,
                  p.loanEnd && "租期至 " + p.loanEnd,
                ]
                  .filter(Boolean)
                  .join("　")}
              </small>
            )}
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
  const marked =
    spots.some(({ p }) => academyLabel(p)) || bench.some(academyLabel);
  return (
    <section className="saveXI">
      <div className="title">
        <h2>首发站位</h2>
        {changed ? (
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
        )}
      </div>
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
                    <AcademyBadge p={p} compact />
                  </div>
                ))}
              </div>
            )
          );
        })}
      </div>
      <h3>
        替补 <small>{bench.length} 人</small>
      </h3>
      <div className="saveNames">
        {bench.map((p) => (
          <span key={p.id}>
            <PlayerLink id={p.id}>{personName(p)}</PlayerLink>
            <AcademyBadge p={p} compact />
          </span>
        ))}
      </div>
      <p className="muted">
        {marked && "「青训」指本队青训，加问号表示出身待核实。"}
        数字为位置熟练度，首发和替补以赛前报名为准。
      </p>
    </section>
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
  const gain = promoted ? promoted.first + promoted.second - first - second : 0;
  const nameList = (list, r) =>
    list.map((p) => (
      <span key={p.id}>
        <PlayerLink id={p.id}>{p.name}</PlayerLink>
        <AcademyBadge p={p} />
        <Mark n={scoreAt(p, r)} />
        {shared.has(p.id) && <small>兼任</small>}
        {!p.first && <small>梯队</small>}
        {expiring(p, s.day) && <small className="expires">一年内到期</small>}
      </span>
    ));
  return (
    <Panel className="saveReport">
      <div className="saveFormation">
        {s.plans.length === 1 ? (
          <b>{plan.name || "一线队阵型"}</b>
        ) : (
          <>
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
            </select>
            <small>存档未标明启用槽位</small>
          </>
        )}
        <div className="saveLinks">
          <More to="squad">球员与合同</More>
          <More to="transfers">转会</More>
        </div>
      </div>
      <div className="saveLayout">
        <section className="saveDepth">
          <div className="title">
            <h2>两套阵容试算</h2>
            <small>
              一线队 {s.players.filter((p) => p.first).length} 人　外租{" "}
              {s.players.filter((p) => p.group === "loanOut").length} 人
            </small>
          </div>
          <div className="saveTools">
            <div className="depthMinimum" role="group" aria-label="最低熟练度">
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
            </div>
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
            <strong>
              {gaps.length ? <AlertCircle size={18} /> : <Check size={18} />}
              {gaps.length
                ? "还缺 " + (22 - first - second) + " 人"
                : "两套均可配齐"}
            </strong>
            <div>
              <span>
                首套 <b>{first}</b>/11
              </span>
              <span>
                轮换 <b>{second}</b>/11
              </span>
            </div>
            {gain > 0 && (
              <small>
                计入其他梯队后
                {first + second + gain === 22
                  ? "可补齐两套阵容"
                  : "可多补 " + gain + " 人"}
              </small>
            )}
          </div>
          <div className="depthLine depthLabels">
            <span>位置 / 每套人数</span>
            <span>达标</span>
            <span>分配</span>
            <span />
          </div>
          {rows.map((r) => (
            <details key={r.label} className="depthGroup">
              <summary className="depthLine">
                <span>
                  {r.label} {r.need > 1 && <small>× {r.need}</small>}
                </span>
                <span>{r.choices.length} 人</span>
                <b data-short={r.missing > 0}>
                  {r.missing
                    ? "缺 " + r.missing + " 人"
                    : r.primary.length + r.cover.length + " / " + 2 * r.need}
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
            有球和无球取较低分，每人只占一席。不含外租，未计伤停、报名和实力差距。
          </p>
        </section>
        <Pitch s={s} plan={plan} />
      </div>
    </Panel>
  );
}

export function SaveOffers({ s }) {
  const names = { buy: "买入", sell: "卖出", loanIn: "租入", loanOut: "租出" };
  return (
    <Panel
      id="offers"
      className="saveOffers reviewPage"
      title="在谈报价"
      aside={
        <small>
          存档日 {s.day}　{s.offers.length} 份
        </small>
      }
    >
      {!s.offers.length ? (
        <Empty>本次存档未读到涉及本队的在谈报价。</Empty>
      ) : (
        <>
          <p className="muted">以下报价尚未计入赛季成交。</p>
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
  const s = d.save;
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
      {p.tab !== "fixtures" ? (
        <Depth s={s} />
      ) : (
        <Panel
          className="saveFixtures"
          title="一线队后续比赛"
          aside={<small>已排定 {s.fixtures.length} 场</small>}
        >
          {s.fixtures.length ? (
            <Table
              cols={["比赛日", "场地", "对手"]}
              rows={s.fixtures.map((f) => [
                f.day,
                { home: "主场", away: "客场", neutral: "中立场" }[f.venue],
                f.opponent,
              ])}
            />
          ) : (
            <Empty>这次存档中暂无已知对手的后续比赛。</Empty>
          )}
        </Panel>
      )}
      <p className="muted saveSource">
        FM27 {s.build} 正式存档。
        {p.tab !== "fixtures" && "中文名来自本生涯的游戏回读。"}
        未保存的变动将在下次存档后更新。
      </p>
    </>
  );
}
