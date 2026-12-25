import React, { useEffect, useRef, useState } from "react";
import { Maximize, MonitorPlay, Play, Square } from "lucide-react";
import "./live.css";

async function request(session, action, offer = "") {
  const r = await fetch("./live", {
    method: "POST",
    body: new URLSearchParams({ ...session, action, offer }),
    keepalive: action === "stop",
    redirect: "error",
    signal: AbortSignal.timeout(18000),
  });
  if (!r.headers.get("content-type")?.includes("application/json"))
    throw Error("请刷新页面，重新登录。");
  const body = await r.json();
  if (!r.ok) throw Error(body.error || "画面连接已断开。");
  return body;
}

function loadHls(path) {
  if (window.Hls) return Promise.resolve(window.Hls);
  return new Promise((resolve, reject) => {
    const tag = document.createElement("script");
    tag.integrity = "sha256-maQwL8IULTbCIas0qIoIBO/h9GcLRCDajipxL0932Fo=";
    tag.src = path + "hls.min.js";
    tag.onload = () => {
      tag.remove();
      resolve(window.Hls);
    };
    tag.onerror = () => {
      tag.remove();
      reject(Error("无法加载兼容播放器。"));
    };
    document.head.append(tag);
  });
}

function watch(session, quality, video, report, close) {
  const path = "./live/" + session.viewer + "/";
  let stopped = false,
    peer,
    hls,
    lease,
    check,
    timer,
    mode,
    renewing = false;
  let latest = -1,
    seen = 0,
    frames = 0,
    playing = false;
  function stop(leaving = false) {
    if (stopped) return;
    stopped = true;
    clearInterval(lease);
    clearInterval(check);
    clearTimeout(timer);
    document.removeEventListener("visibilitychange", hidden);
    window.removeEventListener("pagehide", hidden);
    peer?.close();
    hls?.destroy();
    video.pause();
    video.srcObject = null;
    video.removeAttribute("src");
    video.load();
    const end = new URLSearchParams({ ...session, action: "stop" });
    if (leaving && navigator.sendBeacon?.("./live", end)) return;
    request(session, "stop").catch(() => {});
  }
  function finish(message, leaving = false) {
    if (!stopped) {
      stop(leaving);
      close(message);
    }
  }
  function hidden(event) {
    if (event.type === "pagehide" || document.hidden) finish("", true);
  }
  const fail = () => finish("画面已中断，请确认游戏机已唤醒并重新观看。");
  const play = () => video.play().catch(() => {});
  async function fallback() {
    if (stopped || mode === "HLS") return;
    mode = "HLS";
    peer?.close();
    video.srcObject = null;
    latest = -1;
    seen = 0;
    playing = false;
    report("正在切换到兼容播放…");
    clearTimeout(timer);
    timer = setTimeout(fail, 18000);
    try {
      const url = path + "index.m3u8";
      if (
        !window.MediaSource &&
        video.canPlayType("application/vnd.apple.mpegurl")
      ) {
        video.src = url;
      } else {
        const Hls = await loadHls(path);
        if (stopped) return;
        if (!Hls?.isSupported())
          return finish("此浏览器无法播放，请换用新版浏览器。");
        hls = new Hls({
          enableWorker: false,
          lowLatencyMode: false,
          backBufferLength: 4,
          liveSyncDurationCount: 2,
          liveMaxLatencyDurationCount: 5,
          maxLiveSyncPlaybackRate: 1.15,
        });
        hls.on(Hls.Events.ERROR, (_, info) => {
          if (info.fatal) fail();
        });
        hls.loadSource(url);
        hls.attachMedia(video);
      }
      play();
    } catch {
      fail();
    }
  }
  async function connect() {
    mode = "WebRTC";
    report("正在连接低延迟画面…");
    timer = setTimeout(fallback, 6500);
    try {
      peer = new RTCPeerConnection();
      peer.addTransceiver("video", { direction: "recvonly" });
      peer.ontrack = ({ track, receiver }) => {
        if (stopped || mode !== "WebRTC") return;
        if ("jitterBufferTarget" in receiver) receiver.jitterBufferTarget = 0;
        video.srcObject = new MediaStream([track]);
        play();
      };
      peer.onconnectionstatechange = () => {
        if (peer.connectionState === "failed") fallback();
      };
      await peer.setLocalDescription(await peer.createOffer());
      for (let n = 0; n < 80 && peer.iceGatheringState !== "complete"; ++n) {
        if (stopped || mode !== "WebRTC") return;
        await new Promise((r) => setTimeout(r, 20));
      }
      if (stopped || mode !== "WebRTC") return;
      const { answer } = await request(
        session,
        "offer",
        peer.localDescription.sdp,
      );
      if (!stopped && mode === "WebRTC")
        await peer.setRemoteDescription({ type: "answer", sdp: answer });
    } catch {
      fallback();
    }
  }
  async function start() {
    try {
      await request(session, quality);
      if (stopped) return;
      lease = setInterval(async () => {
        if (renewing || stopped) return;
        renewing = true;
        try {
          await request(session, "keep");
        } catch {
          fail();
        } finally {
          renewing = false;
        }
      }, 7000);
      check = setInterval(() => {
        const now = performance.now(),
          count = video.getVideoPlaybackQuality?.().totalVideoFrames;
        if (
          !video.paused &&
          video.currentTime > 0 &&
          video.readyState >= 2 &&
          video.videoWidth &&
          video.currentTime !== latest &&
          (!count || count !== frames)
        ) {
          clearTimeout(timer);
          playing = true;
          frames = count;
          latest = video.currentTime;
          seen = now;
          report(
            (mode === "HLS" ? "兼容播放" : "低延迟") +
              " · " +
              video.videoWidth +
              " × " +
              video.videoHeight,
            true,
          );
        } else if (playing && now - seen > 4500) {
          if (mode === "WebRTC") fallback();
          else fail();
        }
      }, 500);
      connect();
    } catch (e) {
      finish(
        e.name === "Error" ? e.message : "无法开始观看，请检查游戏机连接。",
      );
    }
  }
  document.addEventListener("visibilitychange", hidden);
  window.addEventListener("pagehide", hidden);
  start();
  return stop;
}

export function LiveView({ game, disabled }) {
  const [quality, setQuality] = useState("hd"),
    [session, setSession] = useState(null);
  const [info, setInfo] = useState({}),
    player = useRef(null);
  const live = game?.live;
  useEffect(() => {
    if (!session) return;
    return watch(
      session,
      quality,
      player.current,
      (text, playing = false) => setInfo({ text, playing }),
      (error) => {
        setSession(null);
        setInfo({ error });
      },
    );
  }, [session, quality]);
  useEffect(() => {
    if (
      session &&
      (game?.pending ||
        !game?.running ||
        (live && session.instance !== live.instance))
    ) {
      setSession(null);
      setInfo({ error: "游戏状态已变化，观看已结束。" });
    }
  }, [game, live, session]);
  if (!live && !session && !info.error) return null;
  function toggle() {
    if (session) {
      setSession(null);
      setInfo({});
      return;
    }
    const viewer = Array.from(crypto.getRandomValues(new Uint8Array(16)), (x) =>
      x.toString(16).padStart(2, "0"),
    ).join("");
    setInfo({ text: "正在启动游戏画面…" });
    setSession({ ...live, viewer });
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
  return (
    <div className="screenControl liveView">
      <div className="screenText" role="status">
        <div className="gameTitle">
          <MonitorPlay size={18} aria-hidden="true" />
          实时画面
          {info.playing && <span data-tone="on">观看中</span>}
        </div>
        <div className="gameHint">
          {info.error || info.text || "只观看 FM27 窗口，本机可保持黑屏。"}
        </div>
      </div>
      {session ? (
        <button type="button" onClick={expand} disabled={!info.playing}>
          <Maximize size={16} aria-hidden="true" />
          全屏
        </button>
      ) : (
        <select
          aria-label="观看画质"
          value={quality}
          disabled={!live || disabled}
          onChange={(e) => setQuality(e.target.value)}
        >
          <option value="hd">标准 800p</option>
          <option value="low">省流 600p</option>
        </select>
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
        <div className="liveStage">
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
      )}
    </div>
  );
}
