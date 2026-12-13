import React, { useEffect, useRef, useState } from "react";
import { LoaderCircle, Monitor, Play, Power } from "lucide-react";
import { Link } from "./common";
import "./game.css";

export function GameControl({ view, setPending, refresh }) {
  const [game, setGame] = useState(null),
    [error, setError] = useState(""),
    [sending, setSending] = useState(false);
  const active = useRef(null),
    dialog = useRef(null),
    consent = useRef(null);

  async function read(cmd) {
    if (active.current && (!cmd || active.current.sending)) return;
    active.current?.abort();
    const req = new AbortController();
    req.sending = !!cmd;
    active.current = req;
    const timeout = setTimeout(() => req.abort(), 10000);
    if (cmd) {
      setSending(true);
      setPending(true);
    }
    try {
      const r = await fetch(cmd ? "./game" : "./api?view=game", {
        signal: req.signal,
        ...(cmd && {
          method: "POST",
          body: new URLSearchParams({
            action: cmd.action,
            revision: cmd.revision,
            csrf: cmd.csrf,
          }),
        }),
      });
      if (
        r.redirected ||
        !r.headers.get("content-type")?.includes("application/json")
      )
        throw Error("登录已过期，请刷新页面。");
      const next = await r.json();
      if (!r.ok || !next.action)
        throw Error(next.error || "暂时无法读取游戏状态。");
      if (active.current !== req) return;
      if (dialog.current?.open && next.csrf !== consent.current?.csrf)
        dialog.current.close();
      setGame(next);
      setPending(!!next.pending);
      setError("");
    } catch (e) {
      if (active.current !== req) return;
      dialog.current?.close();
      setError(
        (cmd ? "操作结果待核对。" : "") +
          (e.name === "Error" ? e.message : "正在重新连接游戏机…"),
      );
    } finally {
      clearTimeout(timeout);
      if (active.current === req) {
        active.current = null;
        setSending(false);
      }
    }
  }
  useEffect(() => {
    read();
    return () => {
      const req = active.current;
      active.current = null;
      req?.abort();
    };
  }, [refresh]);
  useEffect(() => {
    const poll = () => {
      if (!document.hidden) read();
    };
    const timer = setInterval(
      poll,
      game?.checking ? 1200 : game?.pending ? 2000 : 6000,
    );
    document.addEventListener("visibilitychange", poll);
    return () => {
      clearInterval(timer);
      document.removeEventListener("visibilitychange", poll);
    };
  }, [game?.pending, game?.checking]);

  const running = game?.running,
    pending = game?.pending || sending,
    ready = game?.csrf && !error && !pending;
  const label =
    !game || game.checking
      ? "正在连接"
      : !game.online
        ? "游戏机离线"
        : pending
          ? (running && game.pending !== "start") || game.pending === "exit"
            ? "正在退出"
            : "正在启动"
          : running
            ? "运行中"
            : "未启动";
  const hint =
    error ||
    (game?.pending && game.online && game.reason) ||
    game?.block ||
    game?.reason ||
    (game &&
      (running ? "退出前会核对正式存档。" : "载入正式档，Hermes 保持暂停。"));
  return (
    <section className="gameControl" aria-label="游戏控制">
      <div className="gameText" role="status">
        <div className="gameTitle">
          <Monitor size={18} aria-hidden="true" /> FM27
          <span
            data-tone={
              !game?.online || error
                ? "mute"
                : pending
                  ? "wait"
                  : running
                    ? "on"
                    : "mute"
            }
          >
            {label}
          </span>
        </div>
        <div className="gameHint">
          {hint}
          {game?.paused === false && view !== "dispatch" && (
            <Link to="dispatch">前往续接</Link>
          )}
        </div>
      </div>
      <button
        type="button"
        className={running ? "gameExit" : "primary"}
        disabled={!ready}
        onClick={() => {
          if (!running) read(game);
          else {
            consent.current = game;
            dialog.current.showModal();
          }
        }}
      >
        {pending ? (
          <LoaderCircle size={16} />
        ) : running ? (
          <Power size={16} />
        ) : (
          <Play size={16} />
        )}
        {pending ? "处理中…" : running ? "退出游戏" : "启动游戏"}
      </button>
      <dialog
        className="exitConfirm"
        ref={dialog}
        aria-labelledby="confirmGame"
        aria-describedby="confirmHint"
      >
        <h2 id="confirmGame">退出 FM27？</h2>
        <p id="confirmHint">
          退出时不会再次存档。请确认已保存手动修改，自动续接将保持暂停。
        </p>
        <div>
          <button
            type="button"
            autoFocus
            onClick={() => dialog.current.close()}
          >
            取消
          </button>
          <button
            type="button"
            className="gameExit"
            onClick={() => {
              dialog.current.close();
              read(consent.current);
            }}
          >
            确认退出
          </button>
        </div>
      </dialog>
    </section>
  );
}
