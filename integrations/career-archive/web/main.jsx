import React, { useEffect, useState } from "react";
import { createRoot } from "react-dom/client";
import {
  Database,
  House,
  Sprout,
  ChartNoAxesCombined,
  Trophy,
  Users,
  Goal,
  BookOpen,
  ArrowRightLeft,
  ClipboardList,
  MessagesSquare,
  PanelTop,
  Menu,
  X,
  RefreshCw,
  Repeat2,
  CalendarDays,
  ShieldHalf,
  ChevronLeft,
} from "lucide-react";
import { Panel, Link } from "./common";
import { Home, Stories, Standings, Confidence, Season } from "./career";
import { Match, Operations, Goals } from "./operations";
import { Player, Squad, Tactics, Transfers } from "./team";
import { Save } from "./save";
import { Coach } from "./coach.jsx";
import { GameControl } from "./game";
import { Dispatch } from "./dispatch.jsx";
import "./main.css";
import "./competitions.css";
import "./coach.css";
import "./review.css";
import "./transfers.css";
import { Academy } from "./academy";
import "./academy.css";
import "./save.css";

const nav = {
  home: ["生涯", House, Home],
  dispatch: ["自动续接", Repeat2, Dispatch],
  coach: ["助教分析", ChartNoAxesCombined, Coach],
  academy: ["青训中心", Sprout, Academy],
  standings: ["积分榜", Trophy, Standings],
  squad: ["球员", Users, Squad],
  tactics: ["战术", PanelTop, Tactics],
  transfers: ["转会", ArrowRightLeft, Transfers],
  save: ["存档快照", Database, Save],
  confidence: ["董事会与帅位", ShieldHalf, Confidence],
  goals: ["目标", Goal, Goals],
  decisions: ["决策", MessagesSquare, Operations],
  quality: ["操作", ClipboardList, Operations],
  stories: ["故事", BookOpen, Stories],
};
const extra = {
  match: ["比赛复盘", null, Match],
  player: ["球员档案", null, Player],
  season: ["赛季详情", null, Season],
};
const pages = { ...nav, ...extra };
function Nav({ view, open, toggle }) {
  const active =
    { player: "squad", season: "home", match: "home" }[view] || view;
  const links = Object.entries(nav).map(([id, [name, Icon]]) => (
    <Link key={id} aria-current={active === id ? "page" : undefined} to={id}>
      <Icon size={19} />
      {name}
    </Link>
  ));
  return (
    <>
      {open && (
        <button
          aria-label="关闭导航"
          className="veil"
          onClick={() => toggle(false)}
        />
      )}
      <aside className={open ? "side open" : "side"}>
        <div className="brand">
          <svg viewBox="0 0 40 44" width="34" aria-hidden="true">
            <path d="M2 6L20 1L38 6V23Q37 34 20 43Q3 35 2 23Z" fill="#2157bc" />
            <path d="M11 12h20l-3 5H17v3h9l-3 5h-6v7l-6-5Z" fill="white" />
          </svg>
          <div>
            <b>FM27</b>
            <span>执教档案</span>
          </div>
          {open && (
            <button onClick={() => toggle(false)} aria-label="收起菜单">
              <X size={18} />
            </button>
          )}
        </div>
        <nav aria-label="主导航">{links}</nav>
      </aside>
      <nav className="bottom" aria-label="快捷导航">
        {links
          .filter(
            (link) => !["coach", "academy", "dispatch"].includes(link.key),
          )
          .slice(0, 4)}
        <button onClick={() => toggle(!open)} aria-expanded={open}>
          <Menu size={19} />
          更多
        </button>
      </nav>
    </>
  );
}
class Boundary extends React.Component {
  state = { failed: false };
  static getDerivedStateFromError() {
    return { failed: true };
  }
  render() {
    return this.state.failed ? (
      <Panel>
        <p role="alert">此页数据格式异常，暂时无法显示。</p>
        <Link to="home">回到生涯</Link>
      </Panel>
    ) : (
      this.props.children
    );
  }
}
function Screen({ query, refresh }) {
  const p = Object.fromEntries(new URLSearchParams(query));
  const view = p.view || "home",
    [title, , Page] = pages[view] || [];
  const [gamePending, setGamePending] = useState(false);
  const [controlRevision, setControlRevision] = useState(0);
  const [d, set] = useState(null),
    [error, fail] = useState("");
  useEffect(() => {
    const controller = new AbortController();
    document.title = (title || "页面") + " · FM27 执教档案";
    if (!Page) {
      fail("页面不存在。");
      return;
    }
    fetch("./api" + query, { signal: controller.signal })
      .then(async (r) => {
        if (r.redirected || r.status === 403)
          throw Error("登录已过期，请刷新页面重新登录。");
        if (!r.headers.get("content-type")?.includes("application/json"))
          throw Error("服务暂时不可用，请重试。");
        const result = await r.json();
        if (!r.ok) throw Error(result.error);
        set(result);
      })
      .catch((e) => {
        if (e.name !== "AbortError") fail(e.message);
      });
    return () => controller.abort();
  }, [query]);
  useEffect(() => {
    if (!d) return;
    const anchor = document.getElementById(location.hash.slice(1));
    if (anchor) anchor.scrollIntoView();
    else window.scrollTo(0, 0);
  }, [d]);
  const home = view === "home",
    b = d?.board,
    gameDay = d?.connection?.day || b?.day;
  return (
    <main>
      <header>
        <div>
          {extra[view] && (
            <Link className="back" to={view === "player" ? "squad" : "home"}>
              <ChevronLeft size={15} />
              {view === "player" ? "球员" : "生涯"}
            </Link>
          )}
          <h1>
            {home && b?.club ? (
              <>
                <span className="club">
                  {b.club === "Unemployed" ? "待业" : b.club}
                </span>
                执教概览
              </>
            ) : (
              title
            )}
          </h1>
        </div>
        <div className="stamp">
          {home && (
            <Link to="dispatch" className="more">
              <Repeat2 size={16} />
              自动续接
            </Link>
          )}
          {home && gameDay && (
            <span>
              <CalendarDays size={16} />
              游戏日 {gameDay}
            </span>
          )}
          {view !== "goals" && (
            <button aria-label="刷新档案" title="刷新档案" onClick={refresh}>
              <RefreshCw size={16} />
            </button>
          )}
        </div>
      </header>
      {["home", "dispatch", "coach"].includes(view) && (
        <GameControl
          view={view}
          setPending={setGamePending}
          refresh={controlRevision}
        />
      )}
      {error ? (
        <Panel>
          <p role="alert">{error}</p>
          <button onClick={() => location.reload()}>刷新重试</button>
        </Panel>
      ) : d ? (
        <Boundary>
          <Page
            d={d}
            p={{ ...p, view }}
            gamePending={gamePending}
            onControlChange={setControlRevision}
          />
        </Boundary>
      ) : (
        <p role="status" className="loading">
          正在读取档案…
        </p>
      )}
    </main>
  );
}
function App() {
  const [screen, select] = useState(0),
    [open, toggle] = useState(false);
  const refresh = () => {
    toggle(false);
    select((n) => n + 1);
  };
  useEffect(() => {
    const key = (e) => {
      if (e.key === "Escape") toggle(false);
    };
    window.addEventListener("popstate", refresh);
    window.addEventListener("keydown", key);
    return () => {
      window.removeEventListener("popstate", refresh);
      window.removeEventListener("keydown", key);
    };
  }, []);
  const view = new URLSearchParams(location.search).get("view") || "home";
  return (
    <>
      <Nav view={view} open={open} toggle={toggle} />
      <Screen key={screen} query={location.search} refresh={refresh} />
    </>
  );
}
createRoot(document.getElementById("root")).render(<App />);
