import React, { useEffect, useRef, useState } from "react";
import { Maximize, MonitorPlay, Play, RefreshCw, Square } from "lucide-react";
import { watch } from "./stream";
import "./live.css";

export function LiveView({ game, disabled }) {
  const [session, setSession] = useState(null);
  const [info, setInfo] = useState({});
  const [options, setOptions] = useState({ quality: "auto", route: "auto" });
  const player = useRef(null),
    controller = useRef(null);
  const live = game?.live;
  useEffect(() => {
    if (!session) return;
    const current = watch(
      session.live,
      session.options,
      player.current,
      setInfo,
      (error) => {
        setSession(null);
        setInfo({ error });
      },
    );
    controller.current = current;
    return () => {
      current.stop();
      controller.current = null;
    };
  }, [session]);
  useEffect(() => {
    if (
      session &&
      (game?.pending ||
        !game?.running ||
        (live && session.live.instance !== live.instance))
    ) {
      setSession(null);
      setInfo({ error: "游戏状态已变化，观看已结束。" });
    }
  }, [game, live, session]);
  if (!live && !session && !info.error) return null;
  function toggle() {
    if (session) {
      controller.current?.stop();
      setSession(null);
      setInfo({});
    } else {
      setInfo({ text: "正在启动游戏画面…" });
      setSession({ live, options });
    }
  }
  function change(next) {
    const value = { ...options, ...next };
    setOptions(value);
    controller.current?.change(value);
  }
  async function expand() {
    const v = player.current;
    try {
      if (v.requestFullscreen) await v.requestFullscreen();
      else if (v.webkitEnterFullscreen) v.webkitEnterFullscreen();
      else throw Error();
    } catch {
      setInfo((i) => ({ ...i, error: "当前浏览器不支持全屏。" }));
    }
  }
  const settings = (
    <div className="liveOptions">
      <select
        aria-label="观看画质"
        value={options.quality}
        disabled={!session && (!live || disabled)}
        onChange={(e) => change({ quality: e.target.value })}
      >
        <option value="auto">自动画质</option>
        <option value="smooth">1080p 60帧</option>
        <option value="full">高清 1080p</option>
        <option value="hd">标准 800p</option>
        <option value="low">省流 600p</option>
      </select>
      <select
        aria-label="播放线路"
        value={options.route}
        disabled={!session && (!live || disabled)}
        onChange={(e) => change({ route: e.target.value })}
      >
        <option value="auto">自动线路</option>
        <option value="rtc">低延迟</option>
        <option value="hls">兼容播放</option>
      </select>
    </div>
  );
  const stats = info.stats;
  return (
    <div className="screenControl liveView">
      <div className="screenText" role="status">
        <div className="gameTitle">
          <MonitorPlay size={18} aria-hidden="true" />
          实时画面
          {session && (
            <span data-tone={info.playing ? "on" : "wait"}>
              {info.playing ? "观看中" : "连接中"}
            </span>
          )}
        </div>
        <div className="gameHint">
          {info.error ||
            info.text ||
            (options.quality === "smooth"
              ? "最高 60 帧/秒，实际帧率随游戏和网络变化。"
              : "只观看 FM27 窗口，本机可保持黑屏。")}
          {info.reduced && " · 已自动省流"}
        </div>
      </div>
      {session ? (
        <button type="button" onClick={expand} disabled={!info.playing}>
          <Maximize size={16} aria-hidden="true" />
          全屏
        </button>
      ) : (
        settings
      )}
      <button
        type="button"
        className={session ? "" : "primary"}
        onClick={toggle}
        disabled={!session && (!live || disabled)}
      >
        {session ? (
          <Square size={16} aria-hidden="true" />
        ) : (
          <Play size={16} aria-hidden="true" />
        )}
        {session ? "停止观看" : "开始观看"}
      </button>
      {session && (
        <>
          <div
            className="liveStage"
            data-wide={
              options.quality === "full" || options.quality === "smooth"
            }
          >
            <video
              ref={player}
              muted
              autoPlay
              playsInline
              disablePictureInPicture
              aria-label="FM27 实时画面"
            />
            {!info.playing && <div aria-hidden="true">{info.text}</div>}
          </div>
          <div className="liveTools">
            {settings}
            <button type="button" onClick={() => change({})}>
              <RefreshCw size={15} aria-hidden="true" />
              重连
            </button>
            {stats && (
              <div className="liveStats">
                {stats.mode} · {stats.fps} 帧/秒 · 丢帧 {stats.dropped}
              </div>
            )}
          </div>
        </>
      )}
    </div>
  );
}
