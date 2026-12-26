import React, { useState } from "react";
import { ArrowDownLeft, ArrowUpRight, ChevronDown } from "lucide-react";
import { Empty, More, PlayerLink } from "./common";
import { transferSeasons } from "./transfers.js";

const labels = {
  buy: ["买入", "来自"],
  sell: ["卖出", "转至"],
  loanIn: ["租入", "来自"],
  loanOut: ["租出", "租至"],
};

function PlayerCard({ move }) {
  const { direction, day, effective, name, fees, other, pending, id } = move;
  const incoming = direction === "buy" || direction === "loanIn";
  const Arrow = incoming ? ArrowDownLeft : ArrowUpRight;
  const [label, via] = labels[direction];
  return (
    <article className="transferCard" data-direction={direction}>
      <div className="transferLine">
        <b className="transferKind">
          <Arrow size={17} strokeWidth={2.5} aria-hidden="true" />
          {label}
        </b>
        <span>
          {pending ? "预计转会" : effective ? "转会日" : "确认日"}{" "}
          <time dateTime={day}>{day}</time>
        </span>
      </div>
      <h4>
        <PlayerLink id={id}>{name}</PlayerLink>
      </h4>
      <div className="transferClub">
        {other ? (
          <>
            <span>{via}</span> {other}
          </>
        ) : (
          "原俱乐部未记录"
        )}
      </div>
      {!direction.startsWith("loan") && (
        <div className="transferPrice">
          {fees.length
            ? fees.map(([kind, amount]) => (
                <span key={kind}>
                  {kind === "纪事" ? (
                    <>
                      <b>{amount}</b>（据生涯纪事）
                    </>
                  ) : (
                    <>
                      {kind} <b>{amount}</b>
                    </>
                  )}
                </span>
              ))
            : "费用未记录"}
        </div>
      )}
    </article>
  );
}

function Cards({ items }) {
  return (
    <div className="transferGrid">
      {items.map((m) => (
        <PlayerCard key={m.key} move={m} />
      ))}
    </div>
  );
}

function Period({ group }) {
  const { year, club, buys, sales, loans, pending } = group;
  const [show, setShow] = useState("");
  const items =
    show === "buy" ? buys : show === "sell" ? sales : [...buys, ...sales];
  return (
    <section className="transferSeason" aria-label={year + " " + club}>
      <div className="transferHeading">
        <h3>
          {year} <span>{club}</span>
        </h3>
        <div
          className="transferTotals"
          role="group"
          aria-label="按转会方向筛选"
        >
          {[
            ["buy", buys],
            ["sell", sales],
          ].map(([type, list]) => (
            <button
              key={type}
              data-direction={type}
              disabled={!list.length}
              aria-pressed={show === type}
              onClick={() => setShow(show === type ? "" : type)}
            >
              {labels[type][0]} <b>{list.length}</b>
            </button>
          ))}
        </div>
      </div>
      {items.length ? (
        <Cards items={items} />
      ) : (
        <Empty>本赛季暂无可核实的买卖记录。</Empty>
      )}
      {pending.length > 0 && (
        <>
          <h4>已签约，待生效</h4>
          <Cards items={pending} />
        </>
      )}
      {loans.length > 0 && (
        <details className="transferLoans">
          <summary>租借记录（{loans.length}）</summary>
          <Cards items={loans} />
        </details>
      )}
    </section>
  );
}

export function TransferLedger({ d, p, select }) {
  const groups = React.useMemo(() => transferSeasons(d), [d]);
  const years = [...new Set(groups.map((g) => g.year))];
  const [all, expand] = useState(false);
  const selected = groups.filter(
    (g) => (!p.season || g.year === p.season) && (!p.club || g.club === p.club),
  );
  const visible =
    all || p.season || p.club
      ? selected
      : selected.filter((g) => years.slice(0, 2).includes(g.year));
  const option = (year, club) => (year ? year + " " + (club || "") : "");
  const chosen = option(p.season, p.club);
  const options = years.flatMap((year) => {
    const clubs = groups.filter((g) => g.year === year);
    return [
      ...(clubs.length > 1 ? [[year, ""]] : []),
      ...clubs.map((g) => [year, g.club]),
    ];
  });
  if (chosen && !options.some(([y, c]) => option(y, c) === chosen))
    options.unshift([p.season, p.club || ""]);
  return (
    <section className="panel transferLedger" aria-label="赛季转会">
      <div className="title">
        <h2>球员买卖</h2>
        <select
          aria-label="转会赛季与球队"
          value={chosen}
          onChange={(e) => {
            const [year, club] = options[e.target.selectedIndex - 1] || [
              "",
              "",
            ];
            select(year, club);
            expand(false);
          }}
        >
          <option value="">最近两个赛季</option>
          {options.map(([y, c]) => (
            <option key={option(y, c)} value={option(y, c)}>
              {y}　{c || "全部球队"}
            </option>
          ))}
        </select>
      </div>
      <div className="transferLinks">
        {p.season && p.club && (
          <More to="season" params={{ club: p.club, season: p.season }}>
            赛季详情
          </More>
        )}
        {d.save && <a href="#offers">在谈报价 {d.save.offers.length}</a>}
        <a href="#targets">候选对比</a>
        <a href="#actions">转会操作</a>
        <a href="#windows">历史窗口</a>
        <a href="#changes">名单变化</a>
      </div>
      <p className="muted">
        按转会日分季，日期不详时取确认日。可按买入或卖出筛选。
      </p>
      {visible.length ? (
        visible.map((g) => <Period key={g.key} group={g} />)
      ) : (
        <Empty>还没有这个赛季的转会记录。</Empty>
      )}
      {!p.season && !p.club && years.length > 2 && (
        <button
          className="all transferEarlier"
          aria-expanded={all}
          onClick={() => expand(!all)}
        >
          {all
            ? "收起早期赛季"
            : "查看更早的 " + (years.length - 2) + " 个赛季"}{" "}
          <ChevronDown size={16} aria-hidden="true" />
        </button>
      )}
    </section>
  );
}
