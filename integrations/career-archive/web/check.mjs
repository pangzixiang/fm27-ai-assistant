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
        if (view === "coach" && params.has("empty"))
          return route.fulfill({ json: { ...pages.coach, coach: null } });
        if (view === "player" && pages.coach.coach) {
          const { roster, feedback } = pages.coach.coach;
          const row = roster.find((r) => String(r.id) === params.get("id"));
          const today = row
            ? { ...row, feedback: feedback.filter((m) => m.id === row.id) }
            : null;
          const result = { ...pages.player, today };
          if (params.has("dailyOnly"))
            Object.assign(result, { squads: [], profiles: [] });
          return route.fulfill({ json: result });
        }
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
          "main, section, .grid, .title, .tools, .teams, .fixture, .panel, .hero, .score, header, .results, .tenure, .receipt summary,nav,.coachTop,.coachBrief,.coachBrief a,.coachSwitch,.goalRow,.periodGames a,.coachMetrics > div,.coachOption,.coachWeek > div,.mailEntry,.coachTable .scroll,.reviewNav,.reviewPage,.reviewPage .scroll,.reviewSelect,.reviewEvent,.reviewLine,.reviewAdvice,.planResult summary,.yheader,.ystamp,.yfacts,.ynotes,.ycall",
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
    const coach = pages.coach.coach;
    if (coach) {
      await page.locator('.coachBrief [href$="scope=recent"]').click();
      await check("home-recent");
      if (coach.games.length)
        assert.equal(
          await page
            .getByRole("button", { name: "近五场" })
            .getAttribute("aria-pressed"),
          "true",
        );
      await page.goBack();
      await check("home-recent-back");
      const tab = (key) =>
        page.locator('.coachTop nav [href$="tab=' + key + '"]');
      await page.locator('.coachBrief [href$="tab=training"]').click();
      await check("training");
      assert.equal(
        await page.locator(".mailEntry").count(),
        coach.feedback.length,
      );
      assert.equal(
        await page.locator(".coachWeek > div > span").count(),
        coach.calendar.length,
      );
      await page.getByRole("button", { name: "职责有差异" }).click();
      assert.equal(
        await page.locator("tbody tr").count(),
        coach.roster.filter((r) => r.different).length,
      );
      await page.getByRole("button", { name: "有反馈" }).click();
      assert.equal(
        await page.locator("tbody tr").count(),
        coach.roster.filter(
          (r) => r.plan && coach.feedback.some((m) => m.id === r.id),
        ).length,
      );
      await page.getByRole("button", { name: "全部计划" }).click();
      const search = page.getByLabel("搜索球员姓名");
      await search.fill("no-such-player");
      assert.equal(await page.locator("tbody tr").count(), 0);
      await search.clear();
      if (coach.review) {
        await tab("review").click();
        await check("deep");
        assert.equal(await page.locator(".reviewNav a").count(), 9);
        for (const topic of [
          "opponent",
          "plans",
          "changes",
          "training",
          "minutes",
          "growth",
          "market",
          "room",
          "trend",
        ]) {
          await page
            .locator('.reviewNav [href$="topic=' + topic + '"]')
            .click();
          await check(topic);
          assert.equal(
            await page.locator(".reviewNav [aria-current]").count(),
            1,
          );
          if (topic === "plans") {
            const details = page.locator(".planResult summary");
            if (await details.count()) await details.first().click();
            await page.getByLabel("比赛状态").selectOption({ label: "落后" });
            await page
              .getByLabel("场地", { exact: true })
              .selectOption({ label: "客场" });
            await page.getByLabel("对手档次").selectOption({ label: "上游" });
            await check("plan-slice");
          }
          if (topic === "changes") {
            await page.getByLabel("证据").selectOption({ label: "无干扰标记" });
            assert.equal(
              await page.locator(".reviewEvent").count(),
              Math.min(
                6,
                coach.review.changes.filter((x) => !x.flags.length).length,
              ),
            );
          }
          if (topic === "growth" && coach.review.people.length > 1) {
            await page
              .locator(".reviewSelect select")
              .first()
              .selectOption({ index: 1 });
            await check("growth-player");
          }
          if (topic === "minutes") {
            await page.getByRole("button", { name: "仅看首发偏少" }).click();
            assert.equal(
              await page.locator("tbody tr").count(),
              coach.review.people.filter((p) => p.review).length,
            );
          }
          if (topic === "market") {
            await page.getByRole("button", { name: "仅看当前名单" }).click();
            assert.equal(
              await page.locator("tbody tr").count(),
              coach.review.market.filter((p) => p.current).length,
            );
          }
        }
      }
      await tab("lineup").click();
      await check("lineup");
      assert.equal(
        await page.locator(".coachFlag").count(),
        coach.roster.filter((r) => r.selection?.review).length,
      );
      await page.getByRole("button", { name: "有限制" }).click();
      assert.equal(
        await page.locator("tbody tr").count(),
        coach.roster.filter((r) => r.flags.length).length,
      );
      if (await page.locator(".coachOption a").count()) {
        await page.locator(".coachOption a").first().click();
        await check("lineup-player");
        await page.goBack();
        await check("lineup-back");
      }
      await tab("games").click();
      await check("games");
      if (coach.games.length) {
        for (const [label, count] of [
          ["近五场", Math.min(coach.games.length, 5)],
          ["主场", coach.games.filter((g) => g.home).length],
          ["客场", coach.games.filter((g) => !g.home).length],
          ["本赛季", coach.games.length],
        ]) {
          await page.getByRole("button", { name: label, exact: true }).click();
          if (count)
            assert.ok(
              (await page.locator(".coachRecord b").innerText()).startsWith(
                count + " 场",
              ),
            );
        }
        if (coach.games.some((g) => g.goals)) {
          const rows = page.locator(".goalRow");
          assert.equal(await rows.count(), 6);
          for (let i = 0; i < 6; i++) {
            if ((await rows.nth(i).getAttribute("aria-pressed")) !== "true")
              await rows.nth(i).click();
            const games = coach.games.filter((g) =>
              g.goals?.some(([m]) => Math.floor((m - 1) / 15) === i),
            );
            assert.equal(
              await page.locator(".periodGames a").count(),
              games.length,
            );
          }
          await page
            .getByRole("button", { name: "全部比赛", exact: true })
            .click();
          assert.equal(
            await page.locator(".periodGames a").count(),
            coach.games.length,
          );
          await check("all-matches");
          await page.locator(".periodGames a").first().click();
          await check("games-match");
          await page.goBack();
          await check("games-back");
          assert.equal(
            await page.locator(".periodGames a").count(),
            coach.games.length,
          );
          const hit = coach.games.flatMap((g) => g.goals || [])[0];
          if (hit) {
            const period = Math.floor((hit[0] - 1) / 15);
            await rows.nth(period).click();
            await page.locator(".periodGames a").first().click();
            await check("period-match");
            await page.goBack();
            await check("period-back");
            assert.equal(
              await rows.nth(period).getAttribute("aria-pressed"),
              "true",
            );
          }
        }
      }
      if (coach.roster.length) {
        const id = coach.feedback.find((m) => m.id)?.id || coach.roster[0].id;
        await page.goto(url + "?view=player&dailyOnly=1&id=" + id);
        await check("daily-player");
        assert.ok(await page.locator(".coachPlayer").isVisible());
      }
      await page.goto(url + "?view=coach&empty=1");
      await check("coach-empty");
      assert.ok(await page.getByText("等待执教快照").isVisible());
      await page.goto(url);
      await check("home-after-coach");
    }
    await page.locator(".hero").click();
    await check("match");
    await page.goBack();
    await check("home-back");
    await page.locator(".tenure").first().click();
    await check("season");
    for (const view of [
      "coach",
      "academy",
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
      if (view === "academy" && pages.academy.academy) {
        const x = pages.academy.academy;
        const nav = page.getByRole("navigation", { name: "青训栏目" });
        assert.equal(await nav.locator("a").count(), 12);
        for (const tab of [
          "prospects",
          "plans",
          "growth",
          "loans",
          "mentors",
          "intake",
          "succession",
          "contracts",
          "resources",
          "board",
          "results",
          "overview",
        ]) {
          await nav.locator('[href$="tab=' + tab + '"]').click();
          await check("academy-" + tab);
          if (tab === "board" && x.mandate?.objectives?.length) {
            assert.ok(
              (await page.locator(".academy").innerText()).includes(
                x.mandate.objectives[0].sections[0][1],
              ),
            );
          }
          if (tab === "prospects" && x.players.length) {
            await page
              .getByLabel("队籍", { exact: true })
              .selectOption("youth");
            const people = x.players.filter((p) => p.group === "youth");
            assert.equal(
              await page.locator(".academy tbody tr").count(),
              Math.min(people.length, 12),
            );
            if (people.length > 12)
              await page.getByRole("button", { name: "下一页" }).click();
            if (people.length) {
              await page
                .locator('.academy tbody a[href*="tab=growth"]')
                .first()
                .click();
              await check("academy-detail");
              assert.ok(
                page
                  .url()
                  .includes("id=" + people[people.length > 12 ? 12 : 0].id),
              );
            }
          }
        }
      }
      if (view === "squad") {
        const filter = page.locator("input[type=search]");
        // The separate depth review has its own player links outside roster search.
        const rosterLinks = page
          .locator(".panel")
          .filter({ has: filter })
          .locator("tbody a");
        assert.ok(await rosterLinks.count());
        await filter.fill("no-such-player");
        assert.equal(await rosterLinks.count(), 0);
        await filter.clear();
        await rosterLinks.first().click();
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
      "12 navigation destinations + season, player and match, filters and pagination",
    );
  }
  console.log("issues", JSON.stringify(failures.slice(0, 10)));
  assert.equal(failures.length, 0);
} finally {
  await browser.close();
}
