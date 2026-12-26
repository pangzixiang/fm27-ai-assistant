import { withSavedTerms } from "./depth.js";
import React, { useState } from "react";
import { ChevronRight, ClipboardCheck } from "lucide-react";
import {
  Panel,
  Link,
  More,
  Pairs,
  Empty,
  Filter,
  Pager,
  Table,
} from "./common";
import { LineChart, Select, attrNames } from "./review";
export const sections = {
  overview: "总览",
  prospects: "未来之星",
  plans: "培养计划",
  growth: "成长曲线",
  loans: "外租中心",
  mentors: "导师小组",
  intake: "青训新生",
  succession: "接班计划",
  contracts: "合同保护",
  resources: "教练与设施",
  board: "董事会要求",
  results: "培养成效",
};
const teams = {
  all: "一队",
  youth: "青年队",
  reserves: "预备队",
  loan: "其他外租",
};
const kinds = {
  signing: "年轻签约",
  mentor: "导师",
  intake: "新生",
  review: "复核",
  sale: "出售",
  minutes: "出场",
  loan: "租借",
  staff: "职员",
  facility: "设施",
  decision: "选择",
};
const routes = {
  promotion: "提拔",
  rotation: "轮换",
  loan: "外租",
  training: "训练",
  mentor: "导师",
  conversion: "转型",
  recovery: "恢复",
};
const attr = (k) =>
  attrNames[k] ||
  {
    "Off The Ball": "无球跑动",
    "First Touch": "停球",
    "Work Rate": "工作投入",
    "Long Throws": "界外球",
    "Penalty Taking": "点球",
    "Jumping Reach": "弹跳",
    "Free Kick Taking": "任意球",
    "Long Shots": "远射",
    "Natural Fitness": "体质",
    "One On Ones": "一对一",
    "Aerial Reach": "制空能力",
    "Command Of Area": "禁区控制",
    "Rushing Out": "出击",
    Punching: "击球倾向",
    Throwing: "手抛球",
    Kicking: "大脚开球",
    Communication: "沟通",
    Handling: "手控球",
    Reflexes: "反应",
    Eccentricity: "神经指数",
    Corners: "角球",
    Bravery: "勇敢",
    Aggression: "侵略性",
    Balance: "平衡",
    Strength: "力量",
    Technique: "技术",
    Dribbling: "盘带",
    Marking: "盯人",
    Crossing: "传中",
    Anticipation: "预判",
    Vision: "视野",
    Agility: "灵活",
    Composure: "镇定",
    Finishing: "射门",
    Tackling: "抢断",
    Decisions: "决断",
    Passing: "传球",
    Pace: "速度",
    Acceleration: "爆发力",
    Stamina: "耐力",
  }[k] ||
  k;
const who = (p, tab = "plans") => (
  <Link to="academy" params={{ tab, id: p.id }}>
    {p.name}
  </Link>
);
const tier = (p) => (
  <span className="ytier" data-tier={p.tier}>
    {p.tier}
  </span>
);
const score = (n) =>
  n != null && Number.isFinite(+n) && +n > 0 ? Number(n).toFixed(2) : "—";
const sign = (v) => (v > 0 ? "+" + v : v);
const measure = (p) => (p.usage ? p.usage.minutes + " 分钟" : "未覆盖");
const link = (tab, children) => (
  <More to="academy" params={{ tab }}>
    {children}
  </More>
);

function Records({ docs }) {
  return docs.length ? (
    <div className="ynotes">
      {docs
        .slice()
        .reverse()
        .map((r, i) => (
          <article key={i}>
            <small>
              {r.day} · {kinds[r.kind]} · {r.name} · {r.source}
            </small>
            <div>
              {r.action}
              {r.eur != null ? " · €" + r.eur.toLocaleString() : ""}
            </div>
          </article>
        ))}
    </div>
  ) : (
    <Empty>暂无带来源的登记。</Empty>
  );
}
function Overview({ x }) {
  const n = x.counts,
    y = x.coverage.youth;
  const u = x.players.filter((p) => p.group === "youth");
  const facts = [
    ["青年队名单", y ? y.count + " / " + y.total : "待采集", "prospects"],
    ["潜力有评价", y ? u.filter((p) => p.potential).length : "—", "growth"],
    ["外租跟进", n.loan, "loans"],
    [
      "180 天内到期",
      x.players.filter((p) => p.days != null && p.days >= 0 && p.days <= 180)
        .length,
      "contracts",
    ],
  ];
  return (
    <>
      <section className="yhero">
        <div className="yheader">
          <h2>
            {x.club} · {x.season}
          </h2>
          <span>
            下一批新生
            {x.intake === 0
              ? "今天核对入营"
              : x.intake
                ? "预计还有 " + x.intake + " 天"
                : "日期待核"}
          </span>
        </div>
        <div className="yfacts">
          {facts.map(([k, v, tab]) => (
            <Link key={k} to="academy" params={{ tab }}>
              <span>
                {k} <ChevronRight size={14} />
              </span>
              <b>{v}</b>
            </Link>
          ))}
        </div>
      </section>
      <div className="grid">
        <Panel title="本轮先看" aside={link("plans", "查看培养计划")}>
          <div className="ynotes">
            {x.suggestions.slice(0, 6).map((s, i) =>
              s.id ? (
                <Link key={i} to="academy" params={{ tab: "plans", id: s.id }}>
                  <span>{s.text}</span>
                  <ChevronRight size={16} />
                </Link>
              ) : (
                <p key={i}>{s.text}</p>
              ),
            )}
            {!x.suggestions.length && <Empty />}
          </div>
        </Panel>
        <div>
          <Panel title="培养优先级" aside={link("prospects", "球员名单")}>
            {["S", "A", "B", "C", "待评估"].map((k) => (
              <div key={k} className="ytally">
                {tier({ tier: k })}
                <progress
                  aria-label={k + " 级人数"}
                  value={n.tiers[k] || 0}
                  max={Math.max(...Object.values(n.tiers), 1)}
                />
                <b>{n.tiers[k] || 0}</b>
              </div>
            ))}
            <p className="muted">
              覆盖当前名单中 21 岁及以下的 {n.u21} 人，包含年轻引援。
            </p>
          </Panel>
          <Panel title="一队机会" aside={link("results", "复查效果")}>
            <Pairs
              items={[
                ["联赛出场人数", n.playersUsed],
                ["联赛首发人次", n.starts],
                [
                  "可确认分钟占比",
                  n.total
                    ? ((100 * n.minutes) / n.total).toFixed(1) + "%"
                    : "暂无样本",
                ],
              ]}
            />
          </Panel>
        </div>
      </div>
      <Panel title="董事会动态" aside={link("board", "查看要求")}>
        {x.board[0]?.status || "暂无评价"}
      </Panel>
    </>
  );
}

function List({ x, tab }) {
  const [q, Q] = useState(""),
    [group, G] = useState("全部"),
    [rank, R] = useState("全部"),
    [page, P] = useState(1);
  const options = x.players.filter(
    (p) =>
      (group === "全部" || p.group === group) &&
      (rank === "全部" || p.tier === rank) &&
      [p.name, p.position, p.host, p.id, p.path, ...p.risks]
        .join(" ")
        .toLowerCase()
        .includes(q.trim().toLowerCase()),
  );
  const plan = tab === "plans",
    contract = tab === "contracts";
  if (plan) options.sort((a, b) => b.priority - a.priority);
  if (contract) options.sort((a, b) => (a.days ?? 1e7) - (b.days ?? 1e7));
  const set = (f) => (v) => {
    f(v);
    P(1);
  };
  return (
    <Panel
      title={sections[tab]}
      aside={<span className="muted">共 {options.length} 人</span>}
    >
      <div className="tools">
        <Filter value={q} set={set(Q)} placeholder="查姓名、位置或编号" />
        <Select
          name="队籍"
          options={["全部", ...Object.entries(teams)]}
          value={group}
          set={set(G)}
        />
        <Select
          name="优先级"
          options={["全部", "S", "A", "B", "C", "待评估"]}
          value={rank}
          set={set(R)}
        />
      </div>
      <Table
        cols={[
          "球员",
          "年龄",
          "队籍",
          "优先级",
          ...(contract
            ? ["到期", "余天", "当前约定", "复查"]
            : plan
              ? ["方向", "重点复查", "建议日期"]
              : ["潜力评价", "位置", "性格", "联赛时间", "趋势"]),
        ]}
        rows={options.slice((page - 1) * 12, page * 12).map((p) => [
          who(p),
          p.age,
          teams[p.group],
          tier(p),
          ...(contract
            ? [
                <>
                  {p.expires || "待核"}
                  <small>
                    {p.savedDay ? " · 存档 " + p.savedDay : " · 回读 " + p.asOf}
                  </small>
                </>,
                p.days,
                p.role,
                p.days == null
                  ? "查合同原文"
                  : p.days <= 180
                    ? "核续约及保护条款"
                    : p.days <= 365
                      ? "评估续签或出售"
                      : "按月复查",
              ]
            : plan
              ? [p.path, p.risks.join(" · ") || p.action, p.due]
              : [
                  p.potential,
                  p.position,
                  p.personality,
                  measure(p),
                  <Link to="academy" params={{ tab: "growth", id: p.id }}>
                    成长
                  </Link>,
                ]),
        ])}
      />
      <Pager total={options.length} size={12} page={page} onChange={P} />
      <p className="muted">
        {contract
          ? "含所有跟踪对象。未知到期日不计为即将到期，续签前核工资、身份和买断条款。"
          : plan
            ? "点球员查看发展目标和复查记录。方向与日期是建议，执行情况看游戏回执。"
            : "潜力为游戏评价，非隐藏 PA。评价加年龄、一队首发、位置需求、意志力和属性变化的信号，每项加 3，最多 9。170 / 150 / 130 为 S / A / B 的观察线，以下为 C。缺少潜力或年龄先补评价。"}
      </p>
    </Panel>
  );
}
function Personal({ x, id, tab }) {
  const [pid, set] = useState(String(id || x.players[0]?.id));
  const p = x.players.find((p) => String(p.id) === pid);
  const [key, K] = useState("");
  if (!p)
    return (
      <Panel>
        <Empty>当日名单未核到此球员。</Empty>
        {link("prospects", "回到名单")}
      </Panel>
    );
  const attrs = [
    ...new Set([
      ...Object.keys(p.changes),
      ...p.samples.flatMap((s) => Object.keys(s.attrs)),
    ]),
  ];
  const k = key || attrs[0];
  const T = p.training;
  return (
    <>
      <Panel title={p.name} aside={link("prospects", "全部球员")}>
        <div className="tools">
          <Select
            name="切换球员"
            value={pid}
            options={x.players.map((p) => [String(p.id), p.name])}
            set={(v) => {
              K("");
              set(v);
            }}
          />
          {tier(p)}
          <b>
            {p.age || "—"} 岁 · {teams[p.group]}
          </b>
          <span>{p.position}</span>
        </div>
        <p className="ycall">
          {p.path} · {p.action}。建议 {p.due} 前复查。
        </p>
        <Pairs
          items={[
            ["球员编号", p.id],
            ["最新名单", p.asOf],
            [
              "潜力评价",
              p.potential ? p.potential + " · " + p.potentialDay : "待评估",
            ],
            [
              "关注依据",
              [
                ...p.evidence,
                ...p.risks,
                ...(p.watch ? ["游戏推荐关注"] : []),
              ].join(" · "),
            ],
            ["原生最佳职责", [p.best, p.oop].filter(Boolean).join(" / ")],
            [
              "当前战术",
              p.selected.position &&
                [
                  p.selected.position,
                  p.selected.ip,
                  p.selected.oop,
                  p.selected.level && p.selected.level + "/20",
                ]
                  .filter(Boolean)
                  .join(" · "),
            ],
            ["练习方向", p.focus.map(attr).join("、") || "补属性档案"],
            [
              "训练",
              T
                ? [T.ip, T.oop, T.focus, T.intensity].join(" / ")
                : p.samples.at(-1)?.training || "待核训练计划",
            ],
            [
              "合同",
              (p.expires || "待核") +
                (p.savedDay ? " · 存档 " + p.savedDay : ""),
            ],
            ["联赛下限", measure(p)],
            [
              "近六轮",
              p.recent &&
                p.recent.starts + " 次首发 · " + p.recent.minutes + " 分钟",
            ],
            [
              "体况 / 锐度",
              [p.condition ?? "—", p.sharpness ?? "—"].join(" / "),
            ],
            ["训练评价", p.notes.map((n) => n.join(" ")).join(" · ")],
            [
              "反馈",
              p.complaints.map((c) => c.day + " " + c.reason).join(" · "),
            ],
            ["性格", p.personality],
            ["外租球队", p.host],
          ]}
        />
      </Panel>
      <Panel
        title="成长曲线"
        aside={
          attrs.length ? (
            <Select
              name="跟踪属性"
              options={attrs.map((a) => [a, attr(a)])}
              value={k}
              set={K}
            />
          ) : null
        }
      >
        {attrs.length ? (
          <>
            <div className="grid half">
              <LineChart
                points={p.samples.map((s) => [s.day, s.attrs[k]])}
                digits={0}
                label={attr(k)}
              />
              <LineChart
                points={p.samples.map((s) => [s.day, s.rating])}
                label="平均评分"
              />
            </div>
            <Pairs
              items={[
                [
                  "变化",
                  Object.entries(p.changes)
                    .map(([k, v]) => attr(k) + " " + sign(v))
                    .join(" · ") ||
                    (p.samples.length < 2 ? "不足两期" : "未见首末整数变化"),
                ],
                [
                  "同龄同位置中位数",
                  p.peers[k] != null
                    ? attr(k) + " " + p.peers[k]
                    : "可比人数少于两人",
                ],
              ]}
            />
            <Table
              cols={["日期", attr(k), "性格", "训练", "联赛累计分钟", "评分"]}
              rows={p.samples
                .slice()
                .reverse()
                .map((s) => [
                  s.day,
                  s.attrs[k],
                  s.personality,
                  s.training,
                  s.minutes,
                  score(s.rating),
                ])}
            />
          </>
        ) : (
          <Empty>还没有确认的整数属性，等待按编号采样。</Empty>
        )}
        <p className="muted">
          最多 14
          期。对照组取相差一岁以内且至少一个位置相同的其他球员。属性变化受多种因素影响。
        </p>
      </Panel>
      <Panel title="个人培养记录" aside={link("results", "复核计划")}>
        <Records docs={p.records} />
      </Panel>
    </>
  );
}
function Details({ x, tab }) {
  const rows = x.players;
  const rec = (...k) => x.records.filter((r) => k.includes(r.kind));
  const player = (id) => rows.find((p) => p.id === id);
  const field = (p, k) => p.records.filter((r) => r.kind === k).at(-1)?.action;
  if (tab === "loans")
    return (
      <>
        <Panel title="实际外租表现" aside={<small>{x.dates.loans}</small>}>
          <Table
            cols={[
              "球员",
              "球队",
              "位置",
              "到期",
              "出场",
              "进球",
              "助攻",
              "评分",
              "跟进",
            ]}
            rows={rows
              .filter((p) => p.loan)
              .map((p) => {
                const d = p.loanData;
                return [
                  who(p),
                  p.host,
                  d.position || p.position,
                  d.endDate,
                  d.appearances,
                  d.goals,
                  d.assists,
                  score(d.averageRating),
                  p.stalled
                    ? "四周未增，核赛程"
                    : d.reportComments?.join(" · ") || "等待报告",
                ];
              })}
          />
          <p className="muted">
            本页合并外租报告与名单标记。比较同一租借队的累计出场，场次不等于首发或分钟。出场承诺、召回和买断条款需逐笔核实。
          </p>
        </Panel>
        <Panel title="租借承诺与复查">
          <Records docs={rec("loan", "minutes")} />
        </Panel>
      </>
    );
  if (tab === "mentors")
    return (
      <>
        <Panel
          title="游戏中的导师小组"
          aside={<small>{x.dates.mentors}</small>}
        >
          {x.groups.length ? (
            <Table
              cols={["小组", "成员与性格"]}
              rows={x.groups.map((g) => [
                g.name || g.index,
                g.members
                  .map((m) =>
                    [m.name, m.personality].filter(Boolean).join(" · "),
                  )
                  .join("、"),
              ])}
            />
          ) : (
            <Empty>
              {x.dates.mentors ? "这次读到 0 个小组。" : "待游戏回传导师信息。"}
            </Empty>
          )}
        </Panel>
        <Panel title="导师候选与同位置学员">
          <Table
            cols={["候选", "年龄", "性格", "位置", "学员候选"]}
            rows={x.mentors.map((m) => [
              m.name,
              m.age,
              m.personality,
              m.position,
              <span className="ylinks">
                {(m.options || []).map(
                  (i) =>
                    player(i) && (
                      <React.Fragment key={i}>{who(player(i))}</React.Fragment>
                    ),
                )}
              </span>,
            ])}
          />
          <p className="muted">
            先筛年满 26
            岁、性格有记录的在队一队球员。实际组队前核实影响力、意志力、习惯和双方意愿。
          </p>
        </Panel>
        <Panel title="导师反馈">
          <Records docs={rec("mentor")} />
        </Panel>
      </>
    );
  if (tab === "intake")
    return (
      <>
        <Panel title="青训新生" aside={<small>{x.dates.loans}</small>}>
          <h3>
            {x.intake
              ? "预计还有 " + x.intake + " 天迎来青训新生"
              : "等待招募日期"}
          </h3>
          <p className="muted">
            第一份完整名单只作基线。调队、回归和新签约也会让名单增加，按原生新生报告确认届次。
          </p>
          <Table
            cols={["球员", "首次观测", "年龄", "位置", "评价", "身份", "建议"]}
            rows={rows
              .filter((p) => p.new || field(p, "intake"))
              .map((p) => [
                who(p),
                p.seen,
                p.age,
                p.position,
                p.potential,
                field(p, "intake") || "新增待核",
                p.tier === "待评估"
                  ? "补教练报告"
                  : p.tier === "S" || p.tier === "A"
                    ? "优先核签约及保护条款"
                    : "对照位置需求和培养成本",
              ])}
          />
        </Panel>
        <Panel title="历届确认与签约评估">
          <Records docs={rec("intake")} />
        </Panel>
      </>
    );
  if (tab === "succession")
    return (
      <Panel title="未来三个赛季的接班人">
        <p className="muted">
          现有一队中年满 29
          岁或两年内到期者优先复查。按位置列出候选，年龄和队籍仅用于安排复查时点，需核实职责、报名和实际水平。
        </p>
        <Table
          cols={["位置", "一队人数", "需复查的球员", "候选与时点"]}
          rows={x.successors.map((s) => [
            s.tag,
            s.team.length,
            s.review.map((p) => p.name + " " + p.age + "岁").join("、") || "—",
            s.options.length ? (
              <span className="ylinks">
                {s.options.map((o) => (
                  <Link
                    key={o.id}
                    to="academy"
                    params={{ tab: "plans", id: o.id }}
                  >
                    {player(o.id)?.name} · {o.when}
                  </Link>
                ))}
              </span>
            ) : (
              "内部候选待补，核球探报告"
            ),
          ])}
        />
      </Panel>
    );
  if (tab === "resources")
    return (
      <>
        <Panel title="职员编制" aside={<small>{x.dates.staff}</small>}>
          <Table
            cols={["岗位", "在岗 / 编制", "复核重点"]}
            rows={Object.entries(x.resources.categoryCoverage || {}).map(
              ([k, v]) => {
                const [a, b] = String(v).split("/").map(Number);
                return [
                  k.split("/").at(-1),
                  v,
                  a < b ? "有空位，核工作量、预算与候选" : "核职责及青训能力",
                ];
              },
            )}
          />
          <p className="muted">
            编制按俱乐部口径。青训、体能、医疗的实际分配需看分工页。
          </p>
        </Panel>
        <Panel title="职员名单">
          <Table
            cols={["姓名", "岗位", "部门"]}
            rows={x.resources.staff || []}
          />
        </Panel>
        <Panel title="设施、招募与预算">
          <Pairs
            items={[
              ["转会预算", x.resources.transferBudgetText],
              ["工资余量", x.resources.wageBudgetRemainingText],
              [
                "相关申请选项",
                (x.vision.availableRequestCategories || [])
                  .filter((s) =>
                    /青|设施|训练|培养|球探|招募|青年|Youth|Training|Recruit/i.test(
                      s,
                    ),
                  )
                  .join("、") || "需核对董事会页面",
              ],
            ]}
          />
          <p className="muted">
            申请选项不表示设施等级或申请已获批。优先查影响训练的缺口，按财政能力决定是否申请。
          </p>
          <Records docs={rec("facility", "staff")} />
        </Panel>
      </>
    );
  if (tab === "board")
    return (
      <>
        <Panel title="执教前核对" aside={<Link to="goals">玩家目标</Link>}>
          <p className="ycall">
            {x.mandate?.checks?.join("。") || "按当前赛季的董事会要求复查进度"}
          </p>
          <Table
            cols={["日期", "来源", "项目", "要求原文"]}
            rows={(x.mandate?.objectives || []).flatMap((o) =>
              o.sections.map(([label, text]) => [o.day, o.source, label, text]),
            )}
          />
          <p className="muted">
            聘任函保留签约时的要求。赛季、期限或优先级有变动时以最新董事会目标和邮件为准。董事会评价与球迷评价分开记录。
          </p>
        </Panel>
        <Panel
          title="董事会分项评价"
          aside={<Link to="confidence">查看历史</Link>}
        >
          {x.mandate?.standing && (
            <p>
              {x.mandate.standingDay}　{x.mandate.standing}
            </p>
          )}
          <Table
            cols={["项目", "反馈", "下一步"]}
            rows={(x.mandate?.feedback || []).map((r) => [
              r.area,
              r.text,
              r.concern ? "重点 · " + r.check : r.check,
            ])}
          />
        </Panel>
        <Panel
          title="俱乐部文化与愿景"
          aside={<small>最近核实 {x.boardDay}</small>}
        >
          <Table
            cols={["首次观测到变化", "董事会反馈"]}
            rows={x.board.map((b) => [b.day, b.status])}
          />
          <p>{(x.vision.visionObjectives || []).join(" · ")}</p>
        </Panel>
        <Panel title="分别核对签约、提拔与出场">
          <Pairs
            items={[
              [
                "本季已登记年轻签约",
                rec("signing").filter((r) => r.season === x.season).length ||
                  "待核实",
              ],
              [
                "本季确认调入一队",
                x.counts.promotions.length + " 人（含回调）",
              ],
              ["现有年轻球员联赛出场", x.counts.playersUsed + " 人"],
            ]}
          />
          <Records docs={rec("signing")} />
        </Panel>
      </>
    );
  const sales = rec("sale");
  return (
    <>
      <Panel title="培养选择与效果" aside={<small>30 天复查</small>}>
        {x.tracking.length ? (
          <Table
            cols={["球员", "选择", "指标", "原值", "后续", "到期", "结论"]}
            rows={x.tracking.map((t) => [
              who(t),
              t.action,
              [t.metric, attr(t.field)].join(" "),
              t.before,
              t.after,
              t.due,
              t.status + " · " + (t.verdict || t.hint || "等待后续记录"),
            ])}
          />
        ) : (
          <Empty>
            尚未登记培养选择。实际采用方案后，Hermes 会按同一球员和指标复核。
          </Empty>
        )}
        <p className="muted">
          出场与反馈比较前后各 30
          个游戏日，属性和外租看前后档案。缺少可比样本时保留未知。训练、伤病和赛程均可能影响结果。
        </p>
      </Panel>
      <Panel title="各培养路径的可比结果">
        <Table
          cols={["路径", "指标", "可比次数", "向好", "向好占比", "下次检查"]}
          rows={(x.lessons || []).map((r) => [
            routes[r.route],
            r.metric,
            r.n,
            r.better,
            Math.round((100 * r.better) / r.n) + "%",
            r.tip,
          ])}
        />
        <p className="muted">
          只计到期、两侧数据充分的选择。样本少时逐人复查，避免据此推断因果。
        </p>
      </Panel>
      <Panel title="本季提拔与青训收入">
        <Pairs
          items={[
            [
              "一队调入回执",
              x.counts.promotions
                .map((o) => player(o.id)?.name + " " + o.day)
                .join(" · ") || "无记录",
            ],
            [
              "已登记出售收入",
              sales.length
                ? "€" +
                  sales.reduce((a, r) => a + r.eur, 0).toLocaleString() +
                  "（历季）"
                : "未核到成交金额",
            ],
            [
              "一队年轻球员",
              x.counts.minutes + " / " + x.counts.total + " 可确认分钟",
            ],
          ]}
        />
        <Records docs={rec("sale", "review", "decision")} />
      </Panel>
    </>
  );
}
export function Academy({ d, p }) {
  const x = withSavedTerms(d.academy, d.save);
  if (!x)
    return (
      <Panel title="等待青训档案">
        <Empty>还没有和当前分支、球队及日期一致的青训分析。</Empty>
      </Panel>
    );
  const tab = Object.hasOwn(sections, p.tab) ? p.tab : "overview";
  return (
    <div className="academy reviewPage" key={tab + (p.id || "")}>
      <nav className="reviewNav" aria-label="青训栏目">
        {Object.entries(sections).map(([k, v]) => (
          <Link
            key={k}
            to="academy"
            params={{ tab: k }}
            aria-current={tab === k ? "page" : undefined}
          >
            {v}
          </Link>
        ))}
      </nav>
      <div className="ystamp">
        <ClipboardCheck size={17} />
        <span>
          档案 {x.day}　
          {Object.entries(x.coverage)
            .filter(
              ([k, c]) =>
                tab !== "overview" || k !== "youth" || c.day !== x.day,
            )
            .map(
              ([k, c]) =>
                teams[k] +
                " " +
                c.count +
                "/" +
                c.total +
                (c.day !== x.day ? "（" + c.day + "）" : ""),
            )
            .join(" · ")}
          {d.connection?.day && d.connection.day !== x.day
            ? "　游戏已到 " + d.connection.day + "，待同步"
            : ""}
        </span>
      </div>
      {tab === "overview" ? (
        <Overview x={x} />
      ) : tab === "growth" || (tab === "plans" && p.id) ? (
        <Personal x={x} id={p.id} tab={tab} />
      ) : ["plans", "contracts", "prospects"].includes(tab) ? (
        <List x={x} tab={tab} />
      ) : (
        <Details x={x} tab={tab} />
      )}
    </div>
  );
}
