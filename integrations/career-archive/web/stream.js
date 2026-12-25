async function request(session, action, offer = "", cause = "") {
  const r = await fetch("./live", {
    method: "POST",
    body: new URLSearchParams({
      ...session,
      action,
      offer,
      ...(cause && { cause }),
    }),
    keepalive: action === "stop",
    redirect: "error",
    signal: AbortSignal.timeout(18000),
  });
  if (!r.headers.get("content-type")?.includes("application/json"))
    throw Object.assign(Error("请刷新页面，重新登录。"), { status: r.status });
  const body = await r.json();
  if (!r.ok)
    throw Object.assign(Error(body.error || "画面连接已断开。"), {
      status: r.status,
      noFrames: r.status === 504 && body.code === "no-frames",
    });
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

// Each attempt has an independent id. A late keep or stop can never target a
// replacement publisher. Transport fallback reuses the existing encoder.
function attempt(session, quality, route, video, update, fail) {
  const path = "./live/" + session.viewer + "/";
  let stopped = false,
    noLease = false,
    draining,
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
    playing = false,
    fallbackReason = "";
  let previous,
    weak = 0;

  function stop(leaving = false, cause = "") {
    if (stopped) return draining;
    stopped = true;
    clearInterval(lease);
    clearInterval(check);
    clearTimeout(timer);
    video.removeEventListener("error", mediaError);
    peer?.close();
    hls?.destroy();
    video.pause();
    video.srcObject = null;
    video.removeAttribute("src");
    video.load();
    // A rejected start or expired lease needs no stop. An in-flight
    // request with an unknown outcome still needs cleanup.
    if (noLease) return;
    cause ||= fallbackReason;
    if (leaving) {
      const end = new URLSearchParams({
        ...session,
        action: "stop",
        ...(cause && { cause }),
      });
      if (navigator.sendBeacon?.("./live", end)) return;
    }
    draining = request(session, "stop", "", cause).catch(() => {});
    return draining;
  }

  function problem(cause, message, retry = true) {
    if (!stopped) fail(cause, message, retry);
  }
  function mediaError() {
    if (stopped) return;
    if (mode === "WebRTC") fallback("rtc-failed");
    else if (mode === "HLS") problem("media-error", "浏览器解码失败。");
  }
  function play() {
    video.play().catch((e) => {
      if (!stopped && e.name === "NotAllowedError")
        problem(
          "media-error",
          "浏览器阻止了自动播放，请允许本站播放视频。",
          false,
        );
    });
  }
  async function fallback(reason = "") {
    if (stopped || mode === "HLS") return;
    if (route === "rtc") {
      problem(reason, "低延迟连接中断。");
      return;
    }
    mode = "HLS";
    fallbackReason = reason;
    peer?.close();
    video.srcObject = null;
    previous = undefined;
    latest = -1;
    seen = weak = frames = 0;
    playing = false;
    update({ text: reason ? "正在切换到兼容线路…" : "正在连接兼容线路…" });
    clearTimeout(timer);
    timer = setTimeout(() => problem("hls-wait", "等待兼容画面超时。"), 19000);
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
        if (!Hls?.isSupported()) {
          problem(
            "hls-error",
            "此浏览器不支持兼容播放，请使用低延迟线路。",
            false,
          );
          return;
        }
        hls = new Hls({
          enableWorker: false,
          lowLatencyMode: false,
          backBufferLength: 4,
          liveSyncDurationCount: 2,
          liveMaxLatencyDurationCount: 5,
          maxLiveSyncPlaybackRate: 1.15,
        });
        hls.on(Hls.Events.ERROR, (_, info) => {
          if (!info.fatal || stopped) return;
          if (/manifest/i.test(info.details))
            problem("hls-manifest", "暂时没有可用的视频分段。");
          else problem("hls-error", "兼容播放中断。");
        });
        hls.loadSource(url);
        hls.attachMedia(video);
      }
      play();
    } catch {
      problem("hls-error", "无法加载兼容播放器。");
    }
  }
  async function connect() {
    if (route === "hls") return fallback();
    mode = "WebRTC";
    update({ text: "正在连接低延迟画面…" });
    timer = setTimeout(() => fallback("rtc-wait"), 7500);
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
        if (peer.connectionState === "failed") fallback("rtc-failed");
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
      fallback("rtc-failed");
    }
  }
  // Measure decoded movement rather than a nominal encoding rate. A nearly
  // static menu is normal; only persistent frame drops trigger adaptation.
  function progress() {
    const now = performance.now(),
      q = video.getVideoPlaybackQuality?.();
    const count = q?.totalVideoFrames || 0;
    if (
      !video.paused &&
      video.currentTime > 0 &&
      video.readyState >= 2 &&
      video.videoWidth &&
      video.currentTime !== latest &&
      (!count || count !== frames)
    ) {
      clearTimeout(timer);
      frames = count;
      latest = video.currentTime;
      seen = now;
      const text =
        (mode === "WebRTC" ? "低延迟" : "兼容播放") +
        " · " +
        video.videoWidth +
        " × " +
        video.videoHeight;
      if (!playing) {
        playing = true;
        update({ text, playing: true });
      }
      if (!q || !count) return;
      const dropped = q.droppedVideoFrames;
      if (!previous) previous = { now, count, dropped };
      if (now - previous.now < 2000) return;
      const total = count - previous.count,
        lost = Math.max(0, dropped - previous.dropped);
      const fps = Math.max(
        0,
        Math.round(((total - lost) * 1000) / (now - previous.now)),
      );
      previous = { now, count, dropped };
      weak = total >= 12 && lost / total > 0.12 ? weak + 1 : 0;
      update({
        text,
        playing: true,
        stats: { mode, fps, dropped, weak: weak >= 3 },
      });
    } else if (playing && now - seen > 6500) {
      if (mode === "WebRTC") fallback("rtc-stall");
      else problem("hls-stall", "兼容线路没有新画面。");
    }
  }
  async function renew() {
    if (renewing || stopped) return;
    renewing = true;
    try {
      await request(session, "keep");
    } catch (e) {
      if (e.status === 409) noLease = true;
      if (e.status === 403 || e.status === 401)
        problem("lease", "请重新登录助教站。", false);
      else problem("lease", "画面连接已断开。");
    } finally {
      renewing = false;
    }
  }
  async function start() {
    try {
      await request(session, quality);
      if (stopped) return;
      video.addEventListener("error", mediaError);
      lease = setInterval(renew, 7000);
      check = setInterval(progress, 500);
      connect();
    } catch (e) {
      const rejected = e.status >= 400 && e.status < 500;
      noLease = rejected || e.noFrames;
      problem(
        "source",
        e.status ? e.message : "暂时无法连接游戏画面。",
        !rejected,
      );
    }
  }
  start();
  return stop;
}

// One deliberate "start watching" owns the whole lifecycle, including delays.
// Each attempt fully drains before another starts. Offline pages get a short
// window to reconnect but never keep a publisher alive in the background.
export function watch(live, options, video, report, close) {
  const retryDelays = [2000, 4000, 8000];
  let ended = false,
    generation = 0,
    retry = 0,
    timer,
    release,
    drained,
    activeSession,
    stableSince;
  let reduced = false,
    offline = false;
  const quality = () =>
    options.quality === "auto" ? (reduced ? "low" : "hd") : options.quality;
  function clear(leaving = false, cause = "") {
    ++generation;
    clearTimeout(timer);
    stableSince = undefined;
    if (release) {
      drained = release(leaving, cause);
      release = undefined;
    }
  }
  function stop(leaving = false) {
    if (ended) return;
    ended = true;
    document.removeEventListener("visibilitychange", hidden);
    window.removeEventListener("pagehide", hidden);
    window.removeEventListener("offline", disconnect);
    window.removeEventListener("online", resume);
    clear(leaving);
  }
  function finish(message, leaving = false) {
    if (ended) return;
    stop(leaving);
    close(message);
  }
  function hidden(e) {
    if (e.type === "pagehide" || document.hidden) finish("", true);
  }
  function disconnect() {
    if (ended || offline) return;
    offline = true;
    clear(false, "network");
    report({ text: "网络已断开，等待恢复…" });
    timer = setTimeout(() => finish("网络长时间未恢复，已停止观看。"), 40000);
  }
  function resume() {
    if (!offline || ended) return;
    offline = false;
    // The first stop can be lost while offline. Release only our old viewer
    // before requesting another slot, even if its 20 s lease is still valid.
    if (activeSession) {
      drained = request(activeSession, "stop", "", "network").catch(() => {});
    }
    schedule("网络已恢复，正在重新连接…", 1700);
  }
  async function schedule(text, delay, cause = "") {
    if (ended) return;
    if (!navigator.onLine) return disconnect();
    clear(false, cause);
    const current = generation;
    report({ text });
    await drained;
    if (ended || current !== generation) return;
    timer = setTimeout(begin, delay);
  }
  function recover(cause, message, canRetry) {
    if (ended) return;
    if (!canRetry || retry >= retryDelays.length) {
      // Report the last failure even when no more attempts are allowed.
      clear(false, cause);
      return finish(message + (canRetry ? " 请稍后重新观看。" : ""));
    }
    if (retry >= 1 && options.quality === "auto") reduced = true;
    const delay = retryDelays[retry++];
    schedule(
      message + " 正在重连 " + retry + "/" + retryDelays.length + "…",
      delay,
      cause,
    );
  }
  function update(info) {
    if (ended) return;
    if (info.playing) {
      stableSince ??= performance.now();
      if (performance.now() - stableSince >= 60000) retry = 0;
      if (info.stats?.weak && options.quality === "auto" && !reduced) {
        reduced = true;
        schedule("连续丢帧，正在切换到省流画质…", 1600, "slow");
        return;
      }
    } else stableSince = undefined;
    report({ ...info, reduced });
  }
  function begin() {
    if (ended) return;
    if (document.hidden) return finish("", true);
    if (!navigator.onLine) return disconnect();
    const viewer = Array.from(crypto.getRandomValues(new Uint8Array(16)), (x) =>
      x.toString(16).padStart(2, "0"),
    ).join("");
    report({ text: "正在启动游戏画面…" });
    activeSession = { ...live, viewer };
    release = attempt(
      activeSession,
      quality(),
      options.route,
      video,
      update,
      recover,
    );
  }
  document.addEventListener("visibilitychange", hidden);
  window.addEventListener("pagehide", hidden);
  window.addEventListener("offline", disconnect);
  window.addEventListener("online", resume);
  begin();
  return {
    stop,
    change(next) {
      options = next;
      retry = 0;
      reduced = false;
      if (!offline) schedule("正在重新连接…", 1600);
    },
  };
}
