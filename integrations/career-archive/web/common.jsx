import React, { useState } from "react";
import { ChevronRight, Search, ChevronLeft, ArrowUpRight } from "lucide-react";
import { score, totals, clean } from "./model";
import { annotationText, kinds, kindOf, nameOf } from "./competitions.js";

export const url = (view, params = {}) =>
  "?" + new URLSearchParams({ view, ...params });
export function go(href) {
  history.pushState(null, "", href);
  dispatchEvent(new PopStateEvent("popstate"));
}
export function Link({ to, params, children, hash = "", ...rest }) {
  const href = url(to, params) + hash;
  return (
    <a
      {...rest}
      href={href}
      onClick={(e) => {
        if (e.button || e.altKey || e.ctrlKey || e.metaKey || e.shiftKey)
          return;
        e.preventDefault();
        go(href);
      }}
    >
      {children}
    </a>
  );
}
export const Empty = ({ children }) => (
  <p className="empty">{children || "暂无归档记录。"}</p>
);
export const Title = ({ children, aside }) => (
  <div className="title">
    <h2>{children}</h2>
    {aside}
  </div>
);
export const Panel = ({ title, aside, children, className = "", id }) => (
  <section className={"panel " + className} id={id}>
    {title && <Title aside={aside}>{title}</Title>}
    {children}
  </section>
);
export const PlayerLink = ({ id, children }) =>
  id ? (
    <Link to="player" params={{ id }}>
      {children || id}
    </Link>
  ) : (
    children
  );
export function Competition({ m }) {
  const kind = kindOf(m);
  const note = annotationText(m);
  return (
    <span className="competition">
      <span className="typeLabel" data-kind={kind}>
        {kinds[kind]}
      </span>
      {nameOf(m) && nameOf(m) !== kinds[kind] && <span>{nameOf(m)}</span>}
      {note && <small>赛报　{note}</small>}
    </span>
  );
}
export const MatchLink = ({ m, children, ...rest }) => (
  <Link to="match" params={{ id: m.attempt }} {...rest}>
    {children || (
      <>
        {m.score}
        <Competition m={m} />
      </>
    )}
  </Link>
);
export const More = ({ to, params, children, hash }) => (
  <Link className="more" to={to} params={params} hash={hash}>
    {children}
    <ArrowUpRight size={15} />
  </Link>
);

export function Table({ cols, rows, highlight = () => false }) {
  return rows.length ? (
    <div className="scroll" tabIndex={0}>
      <table>
        <thead>
          <tr>
            {cols.map((c, i) => (
              <th key={i}>{c}</th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row, i) => (
            <tr key={i} className={highlight(row) ? "ours" : ""}>
              {row.map((v, j) => (
                <td
                  key={j}
                  data-label={typeof cols[j] === "string" ? cols[j] : undefined}
                >
                  {v ?? "—"}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  ) : (
    <Empty />
  );
}
export function Filter({ value, set, placeholder = "搜索", ...rest }) {
  return (
    <label className="filter">
      <Search size={16} />
      <input
        aria-label={placeholder}
        type="search"
        placeholder={placeholder}
        value={value}
        onChange={(e) => set(e.target.value)}
        {...rest}
      />
    </label>
  );
}
export function Pager({ total, page, size, onChange }) {
  const last = Math.ceil(total / size);
  return (
    <div className="pager">
      <span>共 {total} 条</span>
      {last > 1 && (
        <>
          <button
            disabled={page <= 1}
            onClick={() => onChange(page - 1)}
            aria-label="上一页"
          >
            <ChevronLeft size={17} />
          </button>
          {page} / {last}
          <button
            disabled={page >= last}
            onClick={() => onChange(page + 1)}
            aria-label="下一页"
          >
            <ChevronRight size={17} />
          </button>
        </>
      )}
    </div>
  );
}
export function Fixtures({ matches, full = false }) {
  const [open, set] = useState(false);
  if (!matches.length) return <Empty>尚无已归档的比赛。</Empty>;
  return (
    <div>
      {(full || open ? matches : matches.slice(0, 8)).map((m) => {
        const s = score(m);
        return (
          <MatchLink key={m.attempt} m={m} className="fixture">
            <span className="date">
              <time>{m.day}</time>
              <Competition m={m} />
            </span>
            {s ? (
              <>
                <span className="teams">
                  <span>{s.home}</span>
                  <b>
                    {s.a} : {s.b}
                  </b>
                  <span>{s.away}</span>
                </span>
                <span
                  className="result"
                  data-result={m.official ? s.result : ""}
                >
                  {m.official ? s.result : "待"}
                </span>
              </>
            ) : (
              <span className="raw">{m.score}</span>
            )}
            <ChevronRight size={16} />
          </MatchLink>
        );
      })}
      {!full && matches.length > 8 && (
        <button className="all" onClick={() => set(!open)}>
          {open ? "收起" : "查看全部 " + matches.length + " 场"}
        </button>
      )}
    </div>
  );
}
export function Record({ matches }) {
  const { played, win, draw, loss, gf, ga } = totals(matches);
  if (!played) return <Empty>该赛季还没有可统计的正式赛果。</Empty>;
  return (
    <div className="record">
      <div className="results">
        {[
          [win, "胜"],
          [draw, "平"],
          [loss, "负"],
        ].map(([value, label]) => (
          <div key={label}>
            <i data-result={label} />
            <b>{value}</b>
            {label}
          </div>
        ))}
      </div>
      <svg
        viewBox={"0 0 " + played + " 1"}
        preserveAspectRatio="none"
        role="img"
        aria-label="胜平负比例"
      >
        <rect width={win} height="1" data-result="胜" />
        <rect x={win} width={draw} height="1" data-result="平" />
        <rect x={win + draw} width={loss} height="1" data-result="负" />
      </svg>
      <div className="balance">
        <span>已归档 {played} 场</span>
        <span>
          进 {gf} 球　失 {ga} 球
        </span>
      </div>
      {matches.some((m) => m.annotation?.penalties) && (
        <small>胜平负按终场比分统计，点球大战单列。</small>
      )}
    </div>
  );
}
export const Pairs = ({ items }) => (
  <dl>
    {items
      .filter(([, v]) => v != null && v !== "")
      .map(([k, v], i) => (
        <div key={i}>
          <dt>{k}</dt>
          <dd>{React.isValidElement(v) ? v : clean(v)}</dd>
        </div>
      ))}
  </dl>
);
