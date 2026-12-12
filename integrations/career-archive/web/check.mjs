/** Exercise real owner responses in Chromium without persisting private data. */
import { chromium } from "playwright-core";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
const pages = JSON.parse(readFileSync(0, "utf8"));
const chromiumPath = process.env.CHROME_BIN;
const browser = await chromium.launch({ executablePath: chromiumPath });
const failures = [];
try {
  for (const width of [1440, 1161, 1024, 820, 390, 320]) {
    const page = await browser.newPage({ viewport: { width, height: 890 } });
    page.setDefaultTimeout(4000);
    page.on("pageerror", (e) => failures.push([width, "page", e.message]));
    page.on("console", (msg) => {
      if (msg.type() === "error")
        failures.push([width, "console", msg.text().slice(0, 100)]);
    });
    await page.route("**/*", async (route) => {
      const u = new URL(route.request().url());
      const file = u.pathname.split("/").at(-1);
      if (file === "api") {
        const params = u.searchParams,
          view = params.get("view") || "home";
        const key = view + (params.get("page") === "2" ? "2" : "");
        if (!pages[key]) failures.push([width, view, "missing test data"]);
        return route.fulfill({ json: pages[key] || {} });
      }
      if (["", "main.js", "main.css"].includes(file))
        return route.fulfill({
          path: file ? "web/build/" + file : "web/index.html",
          headers: {
            "Content-Security-Policy":
              "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'; object-src 'none'",
          },
        });
      await route.abort();
    });
    const url = "https://fm.test/fm-career/";
    async function check(view) {
      await page.locator("main .panel").first().waitFor();
      const info = await page.evaluate(() => {
        const problems = [];
        for (const node of document.querySelectorAll(
          "main, section, .grid, .title, .tools, .teams, .fixture, .panel, .hero, .score, header, .results, .tenure, .receipt summary,nav",
        )) {
          if (
            !node.clientWidth ||
            node.closest("details:not([open]) > :not(summary)")
          )
            continue;
          if (node.scrollWidth > node.clientWidth + 2)
            problems.push([
              node.tagName,
              node.className,
              node.scrollWidth,
              node.clientWidth,
            ]);
        }
        return [
          document.documentElement.scrollWidth,
          problems,
          document.querySelectorAll('[role="alert"]').length,
        ];
      });
      if (info[0] > width || info[1].length || info[2])
        failures.push([width, view, info[0], info[1].slice(0, 3), info[2]]);
    }
    await page.goto(url);
    await check("home");
    assert.ok(await page.locator(".hero").isVisible());
    const rect = await page.locator(".hero").boundingBox();
    console.log(
      "home",
      width,
      "scoreboard",
      Math.round(rect.width),
      Math.round(rect.height),
      "matches",
      await page.locator(".fixture").count(),
    );
    await page.locator(".hero").click();
    await check("match");
    await page.goBack();
    await check("home-back");
    await page.locator(".tenure").first().click();
    await check("season");
    for (const view of [
      "squad",
      "tactics",
      "standings",
      "confidence",
      "decisions",
      "quality",
      "stories",
      "transfers",
      "goals",
    ]) {
      if (width <= 980) await page.locator(".bottom button").click();
      await page.locator('.side [href="?view=' + view + '"]').click();
      await check(view);
      if (view === "squad") {
        const filter = page.locator("input[type=search]");
        await filter.fill("no-such-player");
        assert.equal(await page.locator("table tbody a").count(), 0);
        await filter.clear();
        await page.locator("table tbody a").first().click();
        await check("player");
      }
      if (view === "quality") {
        assert.equal(await page.locator(".receipt").count(), 32);
        await page.locator(".receipt summary").first().click();
        await page.getByLabel("下一页").click();
        await check("page2");
        assert.ok(page.url().includes("page=2"));
        await page.getByLabel("上一页").click();
        await check("page1");
      }
      if (view === "standings")
        assert.ok((await page.locator("tr.ours").count()) >= 1);
      if (view === "goals")
        assert.ok(await page.locator("textarea").isVisible());
      if (view === "tactics") {
        await page
          .locator("select[aria-label=战术槽]")
          .selectOption({ label: "双前锋示例" });
        for (const label of ["无球", "有球"]) {
          await page.getByRole("button", { name: label, exact: true }).click();
          assert.equal(await page.locator(".pitch circle[fill]").count(), 11);
        }
      }
    }
    await page.close();
    console.log(
      "verified",
      width,
      "10 navigation destinations + season, player and match, filters and pagination",
    );
  }
  console.log("issues", JSON.stringify(failures.slice(0, 10)));
  assert.equal(failures.length, 0);
} finally {
  await browser.close();
}
