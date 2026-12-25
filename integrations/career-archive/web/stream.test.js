import test from "node:test";
import assert from "node:assert/strict";
import { watch } from "./stream.js";

// Timing and transport are local to each test. No gateway or media server.
function setup(t, status = () => 200, reason) {
  const calls = [],
    info = [],
    closed = [];
  const device = { onLine: true };
  const win = new EventTarget();
  const doc = new EventTarget();
  const video = Object.assign(new EventTarget(), {
    paused: true,
    currentTime: 0,
    readyState: 0,
    videoWidth: 0,
    pause() {
      this.paused = true;
    },
    play() {
      return Promise.resolve();
    },
    canPlayType() {
      return "probably";
    },
    removeAttribute() {},
    load() {},
  });
  let now = 0;
  const mocks = {
    navigator: device,
    document: doc,
    window: win,
    performance: { now: () => now },
    fetch: async (_, { body }) => {
      const cmd = Object.fromEntries(body);
      calls.push(cmd);
      const code = status(cmd);
      return {
        status: code,
        ok: code === 200,
        headers: { get: () => "application/json" },
        json: async () => ({ error: "rejected", code: reason }),
      };
    },
  };
  for (const [name, value] of Object.entries(mocks)) {
    const old = Object.getOwnPropertyDescriptor(globalThis, name);
    Object.defineProperty(globalThis, name, { configurable: true, value });
    t.after(() =>
      old
        ? Object.defineProperty(globalThis, name, old)
        : delete globalThis[name],
    );
  }
  t.mock.timers.enable({ apis: ["setTimeout", "setInterval"] });
  const options = { quality: "auto", route: "hls" };
  const viewer = watch(
    { instance: "22-11", revision: 7, csrf: "test" },
    options,
    video,
    (v) => info.push(v),
    (e) => closed.push(e),
  );
  const step = async (ms = 0) => {
    now += ms;
    t.mock.timers.tick(ms);
    await new Promise((resolve) => setImmediate(resolve));
  };
  const starts = () =>
    calls.filter((c) => ["hd", "low", "full", "smooth"].includes(c.action));
  return { calls, info, closed, win, doc, video, viewer, step, device, starts };
}

test("stop and page hide cancel queued reconnects", async (t) => {
  const s = setup(t, () => 502);
  await s.step();
  assert.match(s.info.at(-1).text, /正在重连/);
  s.win.dispatchEvent(new Event("pagehide"));
  await s.step(35000);
  assert.equal(s.starts().length, 1);
  assert.deepEqual(s.closed, [""]);
  assert.equal(s.calls.filter((c) => c.action === "stop").length, 1);
});
test("bounded retries lower automatic quality and rotate viewer ids", async (t) => {
  const s = setup(t, () => 502);
  for (const delay of [0, 2000, 4000, 8000, 60000]) await s.step(delay);
  assert.deepEqual(
    s.starts().map((c) => c.action),
    ["hd", "hd", "low", "low"],
  );
  assert.equal(new Set(s.starts().map((c) => c.viewer)).size, 4);
  assert.equal(s.closed.length, 1);
});
test("authorization and game checks cannot be retried into a different process", async (t) => {
  const s = setup(t, () => 409);
  await s.step();
  await s.step(60000);
  assert.deepEqual(s.closed, ["rejected"]);
  assert.deepEqual(
    s.calls.map((c) => c.action),
    ["hd"],
  );
  assert.equal(s.starts().length, 1);
});
test("first-frame timeouts retry with a fresh viewer and no redundant stop", async (t) => {
  const s = setup(t, () => 504, "no-frames");
  for (const delay of [0, 2000, 4000, 8000, 60000]) await s.step(delay);
  assert.deepEqual(
    s.calls.map((c) => c.action),
    ["hd", "hd", "low", "low"],
  );
  assert.equal(new Set(s.calls.map((c) => c.viewer)).size, 4);
  assert.equal(s.closed.length, 1);
});
test("unknown 504 still cleans up a potentially active publisher", async (t) => {
  const s = setup(t, () => 504);
  await s.step();
  assert.deepEqual(
    s.calls.map((c) => c.action),
    ["hd", "stop"],
  );
  s.viewer.stop();
});
test("an expired heartbeat reconnects without stopping a stale viewer", async (t) => {
  const s = setup(t, ({ action }) => (action === "keep" ? 409 : 200));
  await s.step();
  await s.step(7000);
  await s.step(2000);
  assert.deepEqual(
    s.calls.map((c) => c.action),
    ["hd", "keep", "hd"],
  );
  s.viewer.stop();
});
test("recovering from offline releases the old lease before a new one", async (t) => {
  const s = setup(t);
  await s.step();
  s.device.onLine = false;
  s.win.dispatchEvent(new Event("offline"));
  await s.step(5500);
  s.device.onLine = true;
  s.win.dispatchEvent(new Event("online"));
  await s.step();
  await s.step(1700);
  assert.deepEqual(
    s.calls.map((c) => c.action),
    ["hd", "stop", "stop", "hd"],
  );
  assert.equal(s.calls[0].viewer, s.calls[2].viewer);
  assert.notEqual(s.calls[0].viewer, s.calls[3].viewer);
  s.viewer.stop();
});
test("a hidden page cannot resume after network recovery", async (t) => {
  const s = setup(t);
  await s.step();
  s.win.dispatchEvent(new Event("offline"));
  s.doc.hidden = true;
  s.doc.dispatchEvent(new Event("visibilitychange"));
  s.win.dispatchEvent(new Event("online"));
  await s.step(60000);
  assert.equal(s.starts().length, 1);
  assert.deepEqual(s.closed, [""]);
});
test("changing resolution drains one attempt and stop cancels later changes", async (t) => {
  const s = setup(t);
  await s.step();
  s.viewer.change({ quality: "full", route: "hls" });
  await s.step();
  await s.step(1600);
  assert.deepEqual(
    s.calls.map((c) => c.action),
    ["hd", "stop", "full"],
  );
  s.viewer.change({ quality: "hd", route: "auto" });
  s.viewer.stop();
  await s.step();
  await s.step(20000);
  assert.equal(s.starts().length, 2);
});
test("manual 60 fps survives retry and reports displayed frames, not the cap", async (t) => {
  const s = setup(t, ({ action }) => (action === "hd" ? 502 : 200));
  await s.step();
  s.viewer.change({ quality: "smooth", route: "hls" });
  await s.step();
  await s.step(1600);
  s.win.dispatchEvent(new Event("offline"));
  s.win.dispatchEvent(new Event("online"));
  await s.step();
  await s.step(1700);
  assert.deepEqual(
    s.starts().map((c) => c.action),
    ["hd", "smooth", "smooth"],
  );
  let count = 0;
  Object.assign(s.video, {
    paused: false,
    readyState: 4,
    videoWidth: 1728,
    videoHeight: 1080,
    getVideoPlaybackQuality: () => ({
      totalVideoFrames: count,
      droppedVideoFrames: count / 4,
    }),
  });
  for (let i = 0; i < 9; i++) {
    count += 48;
    s.video.currentTime++;
    await s.step(1000);
  }
  assert.equal(s.info.findLast((v) => v.stats)?.stats.fps, 36);
  assert.equal(s.starts().length, 3);
  s.viewer.stop();
});

test("a static menu does not trigger downshift, persistent drops do", async (t) => {
  const s = setup(t);
  await s.step();
  let count = 0,
    drops = 0;
  Object.assign(s.video, {
    paused: false,
    readyState: 4,
    videoWidth: 1280,
    getVideoPlaybackQuality: () => ({
      totalVideoFrames: count,
      droppedVideoFrames: drops,
    }),
  });
  for (let i = 0; i < 8; i++) {
    count++;
    s.video.currentTime++;
    await s.step(1000);
  }
  assert.equal(s.starts().length, 1);
  for (let i = 0; i < 8; i++) {
    count += 20;
    drops += 6;
    s.video.currentTime++;
    await s.step(1000);
  }
  await s.step(1600);
  assert.deepEqual(
    s.starts().map((c) => c.action),
    ["hd", "low"],
  );
  assert.equal(s.calls.find((c) => c.action === "stop").cause, "slow");
  s.viewer.stop();
});
