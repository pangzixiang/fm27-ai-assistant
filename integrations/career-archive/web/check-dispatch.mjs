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
    let calls = 0;
    await p.route("**/*", async (route) => {
      const req = route.request(),
        file = new URL(req.url()).pathname.split("/").at(-1);
      if (file === "api") return route.fulfill({ json: data });
      if (file === "dispatch") {
        const post = Object.fromEntries(new URLSearchParams(req.postData()));
        assert.equal(req.method(), "POST");
        assert.deepEqual(post, {
          revision: String(data.revision),
          csrf: "test",
          action: data.action,
        });
        calls++;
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
    await p.goto("https://test.invalid/fm-career/?view=dispatch");
    await check("已暂停");
    await p.getByRole("button", { name: "恢复续接" }).click();
    await check("执行中");
    await p.getByRole("button", { name: "暂停续接" }).click();
    await check("本轮结束后暂停");
    data = {
      ...data,
      online: false,
      action: "recheck",
      job: {
        ...job,
        phase: "blocked",
        reason: "正在核对存档，回执缺失。".repeat(8),
      },
    };
    await p.reload();
    await check("需要处理");
    await p.getByRole("button", { name: "核实后恢复" }).waitFor();
    await p.getByText(/超过 90 秒/).waitFor();
    assert.equal(calls, 2);
    await p.close();
    console.log(width, "OK");
  }
  assert.deepEqual(errors, []);
} finally {
  await browser.close();
}
