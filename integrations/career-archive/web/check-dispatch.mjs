/** Run against synthetic tasks. No route can reach a live gateway. */
import { chromium } from "playwright-core";
import assert from "node:assert/strict";
const browser = await chromium.launch({
  executablePath: process.env.CHROME_BIN,
});
const errors = [];
try {
  for (const width of [1440, 1161, 1024, 820, 390, 320]) {
    const p = await browser.newPage({ viewport: { width, height: 870 } });
    p.setDefaultTimeout(3000);
    p.on("pageerror", (e) => errors.push(e.message));
    const at = "2026-12-12T01:23:45Z";
    const job = {
      id: 1,
      day: "2032-07-04",
      club: "Unemployed",
      phase: "queued",
      updated: at,
      reason: "已核实正式存档和本轮保存回执，等待恢复。",
    };
    let data = {
      revision: 0,
      enabled: false,
      online: true,
      csrf: "test",
      action: "resume",
      job,
      heartbeat: at,
      events: [
        { kind: "queued", at, job: 1, day: job.day, reason: job.reason },
      ],
    };
    const home = {
      connection: { day: "2032-07-12" },
      board: { day: "2032-07-05", club: "测试队" },
      history: [],
      matches: [],
      timeline: [],
    };
    let calls = 0;
    let controls = 0;
    let screenCalls = 0;
    const views = [];
    let releaseStart;
    function screen(status, minutes = 3) {
      return {
        minutes,
        revision: 22 + screenCalls,
        status,
        tokens: {
          "screen-0": "off",
          "screen-1": "one",
          "screen-3": "three",
          "screen-5": "five",
          "screen-10": "ten",
          ...(status === "black"
            ? { "screen-wake": "wake" }
            : status === "waiting"
              ? { "screen-black": "black" }
              : {}),
        },
      };
    }
    let game = {
      revision: 1,
      screen: screen("unknown"),
      action: "start",
      online: true,
      paused: true,
      csrf: "start-1",
      running: false,
    };
    const assertWidth = async () =>
      assert.equal(
        await p.evaluate(() => document.documentElement.scrollWidth),
        width,
      );
    const button = (name) => p.getByRole("button", { name, exact: true });
    await p.route("**/*", async (route) => {
      const req = route.request(),
        file = new URL(req.url()).pathname.split("/").at(-1);
      if (file === "api") {
        const view = new URL(req.url()).searchParams.get("view");
        if (view === "game") return route.fulfill({ json: game });
        if (view === "home") return route.fulfill({ json: home });
        assert.equal(view, "dispatch");
        return route.fulfill({ json: data });
      }
      if (file === "live") {
        assert.equal(req.method(), "POST");
        const post = Object.fromEntries(new URLSearchParams(req.postData()));
        assert.equal(post.csrf, "watch-only");
        assert.equal(post.instance, "42-73");
        assert.match(post.viewer, /^[0-9a-f]{32}$/);
        views.push(post);
        // Hold startup open so a stop or game exit can race its response.
        if (post.action === "stop") releaseStart();
        else {
          assert.ok(["hd", "low", "full", "smooth"].includes(post.action));
          await new Promise((resolve) => (releaseStart = resolve));
        }
        return route.fulfill({ json: { ok: true } });
      }
      if (file === "game") {
        assert.equal(req.method(), "POST");
        const post = Object.fromEntries(new URLSearchParams(req.postData()));
        if (post.action.startsWith("screen-")) {
          assert.deepEqual(post, {
            action: post.action,
            revision: String(game.screen.revision),
            csrf: game.screen.tokens[post.action],
          });
          assert.ok(post.csrf);
          screenCalls++;
          const op = post.action.slice(7);
          const status =
            op === "wake"
              ? "waiting"
              : op === "black"
                ? "black"
                : game.screen.status;
          game.screen = screen(
            status,
            /^\d+$/.test(op) ? Number(op) : game.screen.minutes,
          );
          return route.fulfill({ json: game });
        }
        assert.deepEqual(
          Object.fromEntries(new URLSearchParams(req.postData())),
          {
            action: game.action,
            revision: String(game.revision),
            csrf: game.csrf,
          },
        );
        controls++;
        game = {
          ...game,
          pending: game.action,
          reason: "正在核实存档状态",
          revision: game.revision + 1,
          csrf: null,
        };
        return route.fulfill({ json: game });
      }
      if (file === "dispatch") {
        const post = Object.fromEntries(new URLSearchParams(req.postData()));
        assert.equal(req.method(), "POST");
        assert.deepEqual(post, {
          revision: String(data.revision),
          csrf: "test",
          action: data.action,
        });
        calls++;
        if (post.action === "recheck") {
          data = {
            ...data,
            enabled: true,
            action: "pause",
            revision: data.revision + 1,
          };
          return route.fulfill({ json: data });
        }
        data = {
          ...data,
          enabled: !data.enabled,
          revision: data.revision + 1,
          action: data.enabled ? "resume" : "pause",
          job: {
            ...job,
            phase: "running",
            generation: 373,
            reason: "正在执行本轮，结束后将核对存档。",
          },
        };
        return route.fulfill({ json: data });
      }
      if (["", "main.js", "main.css"].includes(file))
        return route.fulfill({
          path: file ? "web/build/" + file : "web/index.html",
        });
      return route.abort();
    });
    const check = async (text) => {
      await p.locator(".dispatchControl h2", { hasText: text }).waitFor();
      assert.equal(
        await p.evaluate(() => document.documentElement.scrollWidth),
        width,
      );
      assert.equal(await p.locator(".dispatchLog li").count(), 1);
    };
    await p.goto("https://test.invalid/fm-career/?view=home");
    await p.getByText("采集游戏日 2032-07-12").waitFor();
    await p.getByText("载入正式档后，自动续接保持暂停。").waitFor();
    await assertWidth();
    home.connection = null;
    await p.reload();
    await p.getByText("档案游戏日 2032-07-05").waitFor();
    await assertWidth();
    await p.locator('main a[href="?view=dispatch"]').click();
    await check("自动续接已暂停");
    const current = p.locator(".dispatchCurrent");
    const scope = current.locator(".dispatchScope");
    await scope.getByText("起始游戏日 2032-07-04").waitFor();
    await scope.getByText("任务 1", { exact: true }).waitFor();
    assert.equal(await scope.getByText(/Hermes/).count(), 0);
    await p
      .locator(".dispatchLog small", { hasText: "任务 1 · 起始日 2032-07-04" })
      .waitFor();
    const delay = p.getByRole("combobox", { name: "自动屏保等待时间" });
    await delay.waitFor();
    assert.equal(await button("开始观看").count(), 0);
    assert.equal(await delay.inputValue(), "3");
    assert.ok(await button("立即黑屏").isDisabled());
    for (const value of ["0", "1", "5", "10", "3"]) {
      await delay.selectOption(value);
      await p.waitForFunction(
        (v) =>
          document.querySelector(".screenControl select")?.value === v &&
          !document.querySelector(".screenControl select").disabled,
        value,
      );
    }
    await button("启动游戏").click();
    await button("处理中…").waitFor();
    assert.ok(await button("恢复续接").isDisabled());
    await assertWidth();
    game = {
      ...game,
      action: "exit",
      pending: null,
      csrf: "exit-2",
      running: true,
      reason: "已载入正式存档，保持暂停。",
    };
    await p.reload();
    await button("退出游戏").click();
    await button("取消").click();
    assert.equal(controls, 1);
    await button("退出游戏").click();
    await button("确认退出").click();
    await button("处理中…").waitFor();
    assert.equal(controls, 2);
    game = {
      ...game,
      pending: null,
      online: false,
      block: "游戏机未连接，请检查电脑是否开机并登录 Windows。",
    };
    await p.reload();
    await p.getByText("游戏机离线").waitFor();
    assert.ok(await button("退出游戏").isDisabled());
    await assertWidth();
    game = {
      ...game,
      online: true,
      action: "start",
      running: false,
      block: "",
      csrf: "start-3",
    };
    await p.reload();
    await check("自动续接已暂停");
    await p.getByRole("button", { name: "恢复续接" }).click();
    await check("执行中");
    await scope.getByText("Hermes 第 373 轮").waitFor();
    assert.equal(await current.getByText("上次任务记录").count(), 0);
    game = {
      ...game,
      action: "exit",
      running: true,
      paused: false,
      csrf: null,
      block: "请先暂停自动续接。",
      live: { revision: 3, instance: "42-73", csrf: "watch-only" },
      screen: screen("waiting"),
    };
    await p.reload();
    await p.getByText("等待保护", { exact: true }).waitFor();
    await button("立即黑屏").click();
    await p.getByText("保护中", { exact: true }).waitFor();
    await assertWidth();
    assert.ok(await button("退出游戏").isDisabled());
    await button("开始观看").waitFor();
    assert.deepEqual(views, []);
    const black = game;
    for (const action of ["hd", "full", "smooth", "low"]) {
      if (action !== "hd") await p.getByLabel("观看画质").selectOption(action);
      const sent = (op) =>
        p.waitForRequest(
          (r) =>
            r.url().endsWith("/live") &&
            new URLSearchParams(r.postData()).get("action") === op,
        );
      await Promise.all([sent(action), button("开始观看").click()]);
      await button("停止观看").waitFor();
      const stage = await p.locator(".liveStage video").evaluate((v) => {
        const style = getComputedStyle(v);
        return [style.aspectRatio, style.objectFit, style.objectPosition];
      });
      const wide = action === "full" || action === "smooth";
      assert.deepEqual(stage, [
        wide ? "16 / 9" : "16 / 10",
        "contain",
        "50% 50%",
      ]);
      await assertWidth();
      const stopped = sent("stop");
      if (action !== "low") await button("停止观看").click();
      else {
        game = { ...game, running: false, live: null, action: "start" };
        await p.evaluate(() =>
          document.dispatchEvent(new Event("visibilitychange")),
        );
      }
      await stopped;
      await p.locator(".liveStage").waitFor({ state: "detached" });
      assert.equal(screenCalls, 6);
    }
    assert.deepEqual(
      views.map((v) => v.action),
      ["hd", "stop", "full", "stop", "smooth", "stop", "low", "stop"],
    );
    for (let i = 0; i < views.length; i += 2) {
      assert.equal(views[i].viewer, views[i + 1].viewer);
    }
    assert.equal(new Set(views.map((v) => v.viewer)).size, 4);
    game = black;
    await p.reload();
    await p.getByText("保护中", { exact: true }).waitFor();
    if (process.env.CHECK_SCREEN)
      await p
        .locator(".gameControl")
        .screenshot({ path: process.env.CHECK_SCREEN + "/" + width + ".png" });
    await button("恢复显示").click();
    await p.getByText("等待保护", { exact: true }).waitFor();
    assert.equal(screenCalls, 7);
    assert.equal(controls, 2);
    game.screen = screen("background");
    await p.reload();
    await p.getByText("未在前台", { exact: true }).waitFor();
    assert.ok(await button("立即黑屏").isDisabled());
    await p.getByRole("button", { name: "暂停续接" }).click();
    await check("本轮结束后暂停");
    data = {
      ...data,
      online: false,
      action: "recheck",
      job: {
        ...job,
        phase: "blocked",
        generation: 373,
        updated: "2026-12-11T15:27:00Z",
        reason: "正在核对存档，回执缺失。".repeat(8),
      },
    };
    await p.reload();
    await check("自动续接已暂停");
    await current.getByText(/上次核对未通过.*23:27:00/).waitFor();
    await current.getByText(/手动进度以 Hermes 原会话为准/).waitFor();
    await p.getByText(/服务心跳.*09:23:45/).waitFor();
    await p.getByRole("button", { name: "核实后恢复" }).waitFor();
    await p.getByText(/超过 90 秒/).waitFor();
    assert.equal(calls, 2);
    data.online = true;
    const poll = () =>
      p.evaluate(() => document.dispatchEvent(new Event("visibilitychange")));
    await button("核实后恢复").click();
    await check("正在重新核对");
    await p.getByText(/已提交复核/).waitFor();
    assert.equal(await current.getByText(/上次核对未通过|回执缺失/).count(), 0);
    const notice = p.locator(".dispatchNotice");
    assert.equal(await notice.textContent(), "");
    // The same rejection can disable dispatch without incrementing the revision.
    data = { ...data, enabled: false, action: "recheck" };
    await poll();
    await check("自动续接已暂停");
    await current.getByText(data.job.reason, { exact: true }).waitFor();
    await current.getByText(/上次核对未通过/).waitFor();
    assert.equal(await notice.textContent(), "");
    await button("核实后恢复").click();
    await check("正在重新核对");
    data = {
      ...data,
      revision: data.revision + 1,
      job: { ...job, id: 2, phase: "queued", reason: "已核实最新正式存档。" },
    };
    await poll();
    await check("已排队");
    await p.getByText("已核实最新正式存档。").waitFor();
    assert.equal(await notice.textContent(), "");
    assert.equal(calls, 4);
    await p.close();
    console.log(width, "OK");
  }
  assert.deepEqual(errors, []);
} finally {
  await browser.close();
}
