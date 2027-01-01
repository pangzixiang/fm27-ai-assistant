/** Exercise real owner responses in Chromium without persisting private data. */
import { chromium } from "playwright-core";
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { managerWins } from "./manager-wins.js";
import { transferSeasons } from "./transfers.js";
import { season, totals } from "./model.js";
import { kindOf, standings } from "./competitions.js";
const pages = JSON.parse(readFileSync(0, "utf8"));
const shootout = pages.cupMatch?.match.attempts[0];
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
        if (shootout) {
          if (view === "match" && params.get("id") === shootout.attempt)
            return route.fulfill({ json: pages.cupMatch });
          if (
            params.get("club") === shootout.club &&
            params.get("season") === season(shootout.day) &&
            ["standings", "season"].includes(view)
          )
            return route.fulfill({
              json: view === "standings" ? pages.cupStandings : pages.cupSeason,
            });
        }
        if (view === "save" && params.has("empty"))
          return route.fulfill({ json: { ...pages.save, save: null } });
        if (view === "save" && params.has("noPlan"))
          return route.fulfill({
            json: {
              ...pages.save,
              connection: { day: "2099-01-01" },
              save: { ...pages.save.save, plans: [] },
            },
          });
        if (view === "squad" && params.has("empty"))
          return route.fulfill({ json: { ...pages.squad, save: null } });
        if (view === "coach" && params.has("empty"))
          return route.fulfill({ json: { ...pages.coach, coach: null } });
        if (view === "player" && params.has("single"))
          return route.fulfill({
            json: {
              squads: [],
              appearances: [],
              matches: [],
              related: [],
              profiles: [
                {
                  day: "2030-02-12",
                  body: { name: "测试球员", attributes: { 速度: 16 } },
                },
              ],
            },
          });
        if (view === "player" && !params.has("dailyOnly")) {
          const sample = pages.playerSamples?.[params.get("id")];
          if (sample) return route.fulfill({ json: sample });
        }
        if (view === "player" && pages.coach.coach) {
          const { roster, feedback } = pages.coach.coach;
          const row = roster.find((r) => String(r.id) === params.get("id"));
          const today = row
            ? { ...row, feedback: feedback.filter((m) => m.id === row.id) }
            : null;
          const snapshot = pages.save.save;
          const player = snapshot?.players.find(
            (p) => String(p.id) === params.get("id"),
          );
          const save =
            player && !params.has("dailyOnly")
              ? { day: snapshot.day, club: snapshot.club, player }
              : null;
          const result = { ...pages.player, today, save };
          if (params.has("dailyOnly"))
            Object.assign(result, { squads: [], profiles: [] });
          return route.fulfill({ json: result });
        }
        if (view === "game")
          return route.fulfill({
            json: {
              online: true,
              screen: {
                minutes: 3,
                revision: 0,
                status: "unknown",
                tokens: { "screen-0": "test" },
              },
              action: "exit",
              csrf: "test",
              revision: 1,
              running: true,
              paused: false,
            },
          });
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
          "main, section, .grid, .title, .tools, .teams, .fixture, .panel, .hero, .score, header, .results, .tenure, .receipt summary,nav,.coachTop,.coachBrief,.coachBrief a,.coachSwitch,.goalRow,.periodGames a,.coachMetrics > div,.coachOption,.coachWeek > div,.mailEntry,.coachTable .scroll,.reviewNav,.reviewPage,.reviewPage .scroll,.reviewSelect,.reviewEvent,.reviewLine,.reviewAdvice,.planResult summary,.yheader,.ystamp,.yfacts,.ynotes,.ycall,.cupSummary,.cupLatest,.cupRecord,.cupSchedule,.cupSchedule > div,.cupName,.cupDetails,.competition,.matchMeta,.matchSearch,.date,.transferHeading,.transferLine,.transferCard,.transferGrid,.transferPrice,.transferTotals,.transferLinks,.pageHeading,.saveStamp,.saveFormation,.saveLinks,.depthMinimum,.saveTools,.rosterBar,.saveFixtures .scroll,.saveOffers .scroll,.saveDepth,.savedRoster,.saveRatings,.depthGroup summary,.saveHome,.saveLayout,.pitchRow,.saveVerdict,.careerBio,.careerTotals,.careerSection,.careerSection summary,.careerSection li,.playerIntro,.managerRecords,.academyBadge",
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
    async function badges(selector, people, complete = false) {
      const links = await page.locator(selector).evaluateAll((nodes) =>
        nodes.map((a) => {
          const badge = a.parentElement.querySelector(".academyBadge");
          return [
            new URL(a.href).searchParams.get("id"),
            a.title || a.textContent,
            !!a.closest(".saveNames"),
            badge?.dataset.origin,
            badge?.title || badge?.textContent,
          ];
        }),
      );
      if (complete) {
        assert.equal(links.length, people.length);
        assert.equal(new Set(links.map(([id]) => id)).size, people.length);
      }
      for (const [id, name, short, origin, label] of links) {
        const p = people.find((r) => String(r.id) === id);
        assert.ok(p && (short ? p.name.endsWith(name) : p.name === name));
        assert.equal(origin ?? null, p.academyOrigin ?? null);
        if (origin)
          assert.equal(
            label,
            origin === "intake" ? "本队青训" : "本队青训 · 推定",
          );
      }
    }
    async function career(selector, profile, sections) {
      const root = page.locator(selector);
      if (profile?.found) {
        const manager = selector === ".managerProfile";
        const intro = root.locator(".careerBio").first();
        for (const story of await intro.locator(".careerStory summary").all())
          await story.click();
        const text = (await intro.textContent()).replace(/\s+/g, "");
        assert.ok(!text.includes("没有可显示信息"));
        if (manager) {
          const totals = [];
          if (profile.jobs?.length && !profile.jobsTruncated)
            for (const field of ["awards", "trophies"])
              if (profile.jobs.every((row) => /^\d+$/.test(row[field])))
                totals.push(
                  String(
                    profile.jobs.reduce(
                      (sum, row) => sum + Number(row[field]),
                      0,
                    ),
                  ),
                );
          assert.deepEqual(
            await root.locator(".careerTotals b").allTextContents(),
            totals,
          );
        }
        assert.ok(text.includes(profile.day));
        for (const para of [
          profile.biography,
          profile.description,
          profile.biographyStats,
          profile.biographyMilestones,
        ]) {
          if (!para || para === "没有可显示信息") continue;
          const part = para.replace(/\s+/g, "");
          if (
            (manager && /^\d+场\d+球$/.test(part)) ||
            ((manager ||
              (profile.awardCount != null && profile.honoursCount != null)) &&
              /^\d+项荣誉\d+个奖项$/.test(part))
          ) {
            assert.ok(!text.includes(part));
            continue;
          }
          assert.ok(text.includes(part));
        }
      }
      for (const [cls, rows] of Object.entries({
        ...sections,
        awardMilestones:
          selector === ".managerProfile"
            ? profile?.milestones?.filter((r) => r.category === "1")
            : [],
        careerMilestones:
          selector === ".managerProfile"
            ? profile?.milestones?.filter((r) => r.category !== "1")
            : profile?.milestones,
      })) {
        if (!rows?.length) continue;
        const section = root.locator("." + cls);
        await section.locator("summary").click();
        const items = section.locator("tbody tr, ol li");
        assert.equal(await items.count(), rows.length);
        assert.ok(await items.first().isVisible());
        const cells = await items.allTextContents();
        for (const [i, row] of rows.entries()) {
          const fields =
            cls === "awardMilestones" || cls === "careerMilestones"
              ? [row.date, row.text, row.club, row.detail]
              : cls === "wonAwards"
                ? [row.title, row.period, row.date, row.club, row.league]
                : cls === "managerTimeline"
                  ? [row.title, row.subtitle || row.year, row.club]
                  : [row.title || row.club || row.year || row.text];
          for (const value of fields)
            if (value)
              assert.ok(
                cells[i]
                  .replace(/\s+/g, "")
                  .includes(String(value).replace(/\s+/g, "")),
                cls + " row " + i,
              );
        }
      }
      await check(selector + "-expanded");
    }
    async function navigate(href) {
      if (width <= 980) {
        await page.locator(".bottom button").click();
        const menu = page.locator(".side.open nav");
        await menu.waitFor();
        const box = await menu.boundingBox();
        assert.ok(box.y + box.height < 600);
        assert.ok(
          await menu.evaluate((node) => node.scrollWidth <= node.clientWidth),
        );
      }
      await page.locator('.side [href="' + href + '"]').click();
      assert.equal(
        await page.locator(".side [aria-current]").getAttribute("href"),
        href,
      );
    }
    await page.goto(url);
    await check("home");
    const manager = pages.home.managerProfile,
      awards = pages.home.managerAwards;
    const mail =
      !manager?.found || awards?.name === manager.name ? awards : null;
    if (
      manager?.found ||
      mail?.profile ||
      mail?.awards?.length ||
      mail?.honours?.length ||
      mail?.highlights?.length
    ) {
      assert.ok(
        (await page.locator(".managerProfile h2").textContent()).includes(
          manager?.name || mail.name,
        ),
      );
      const wins = managerWins(manager);
      if (wins.rows.length) {
        const first = page.locator(".managerRecords .careerSection").first();
        assert.ok((await first.getAttribute("class")).includes("wonAwards"));
        assert.ok(
          (await first.locator("summary").textContent()).includes(
            wins.complete ? "历来获奖明细" : "记录不全",
          ),
        );
      }
      await career(".managerProfile", manager, {
        wonAwards: wins.rows,
        managerTraits: manager?.knownFor
          ?.split(" · ")
          .filter(Boolean)
          .map((text) => ({ text })),
        managerAwards: mail?.awards,
        managerHonours: mail?.honours,
        managerHighlights: mail?.highlights,
        managerJobs: manager?.jobs,
        managerTimeline: manager?.timeline,
      });
    }
    assert.equal(
      await page.locator('main a[href="?view=dispatch"]').count(),
      1,
    );
    assert.equal(
      await page.locator(".side nav a").count(),
      new Set(
        await page
          .locator(".side nav a")
          .evaluateAll((links) => links.map((a) => a.href)),
      ).size,
    );
    if (width <= 980) {
      await page.locator(".bottom button").click();
      await page.keyboard.press("Escape");
      assert.equal(await page.locator(".side.open").count(), 0);
      assert.equal(await page.locator("main[inert]").count(), 0);
    }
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
    const cupResults = pages.home.matches.filter(
      (m) => m.official && kindOf(m) === "cup",
    );
    const chooser = page.getByLabel("按赛事筛选比赛");
    if (cupResults.length) {
      await chooser.selectOption("cup");
      await check("filtered-cups");
      assert.equal(
        await page.locator(".bodyGrid .fixture:visible").count(),
        Math.min(8, cupResults.length),
      );
      assert.equal(
        await page
          .locator(".bodyGrid .fixture:visible [data-kind=cup]")
          .count(),
        Math.min(8, cupResults.length),
      );
      const name =
        shootout?.body.match.dataHubSummary.Competition ||
        cupResults[0].competition;
      await chooser.selectOption("name:" + name);
      const search = page.getByLabel("球队、赛事或日期");
      await search.fill("no-such-opponent");
      assert.equal(await page.locator(".bodyGrid .fixture:visible").count(), 0);
      await search.clear();
      if (shootout) {
        if (await page.locator(".bodyGrid .all:visible").count())
          await page.locator(".bodyGrid .all:visible").click();
        await page
          .locator('.bodyGrid .fixture[href*="' + shootout.attempt + '"]')
          .click();
        await check("shootout");
        assert.ok(
          (await page.locator(".matchMeta").first().innerText()).includes(
            "点球 " + shootout.annotation.penalties,
          ),
        );
        await page.getByText("查看杯赛", { exact: true }).first().click();
        await check("historical-cup");
        assert.ok(
          (await page.locator(".cupDetails").innerText()).includes(
            "点球 " + shootout.annotation.penalties,
          ),
        );
        await page.locator(".cups .more").click();
        await check("historical-season");
        assert.equal(await chooser.inputValue(), "cup");
        const cupGames = cupResults.filter(
          (m) =>
            m.club === shootout.club && season(m.day) === season(shootout.day),
        );
        assert.equal(await page.locator(".fixture").count(), cupGames.length);
        const result = totals(cupGames);
        assert.deepEqual(
          await page.locator(".results b").allTextContents(),
          [result.win, result.draw, result.loss].map(String),
        );
        const league = await page
          .locator(".chart")
          .first()
          .getAttribute("aria-label");
        await chooser.selectOption("league");
        assert.equal(
          await page.locator(".chart").first().getAttribute("aria-label"),
          league,
        );
        assert.equal(await page.locator(".fixture [data-kind=cup]").count(), 0);
        for (const section of ["historical-cup", "shootout", "filtered-home"]) {
          await page.goBack();
          await check("back-to-" + section);
        }
        assert.equal(await chooser.inputValue(), "name:" + name);
      }
      await chooser.selectOption("");
    }
    const currentCups = standings(pages.standings).cups.find(
      (c) => c.matches.length,
    );
    if (currentCups) {
      const current = page.getByLabel("本赛季战绩筛选");
      await current.selectOption("name:" + currentCups.name);
      const { win, draw, loss } = currentCups.stats;
      assert.deepEqual(
        await page.locator(".overview .results b").allTextContents(),
        [win, draw, loss].map(String),
      );
      await page.locator(".rank").click();
      await check("current-cup");
      if (currentCups.table) {
        assert.equal(
          await page.locator(".cupDetails tbody tr").count(),
          currentCups.table.rows.length,
        );
        await page
          .getByRole("button", { name: "赛程与赛果", exact: true })
          .click();
      }
      assert.equal(
        await page.locator(".cupDetails .fixture").count(),
        currentCups.matches.length,
      );
      await page.goBack();
      await check("back-from-current-cup");
      assert.equal(await current.inputValue(), "name:" + currentCups.name);
      await current.selectOption("");
    }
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
    await page.getByRole("link", { name: "赛季转会" }).click();
    await check("season-transfers");
    assert.ok(new URL(page.url()).searchParams.has("season"));
    assert.ok(await page.locator(".transferLedger").isVisible());
    await page.goBack();
    await check("back-from-transfers");
    for (const view of [
      "coach",
      "academy",
      "save",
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
      await navigate("?view=" + view);
      await check(view);
      if (view === "save" && pages.save.save?.plans.length) {
        const s = pages.save.save;
        assert.equal(
          await page.locator(".pitchRow a").count(),
          s.starters.filter(Boolean).length,
        );
        await page.locator(".depthGroup summary").first().click();
        await check("expand-position");
        await badges(".pitchRow a, .saveNames a, .depthNames a", s.players);
        const controls = page.locator(".saveDepth");
        for (const level of [15, 20, 18]) {
          await controls
            .getByRole("button", { name: String(level), exact: true })
            .click();
          await controls.getByLabel("含其他梯队").click();
          await check("depth-" + level);
        }
        assert.equal(await page.locator("h1").innerText(), "阵容深度");
        assert.equal(
          await page.locator(".saveStamp time").first().innerText(),
          s.day,
        );
        assert.equal(
          await page.locator('nav[aria-label="存档内容"]').count(),
          0,
        );
        if (width <= 820) {
          const result = await page.locator(".saveVerdict").boundingBox();
          const pitch = await page.locator(".savePitch").boundingBox();
          assert.ok(result.y + result.height < pitch.y);
          assert.ok(result.y + result.height < 600);
        }
        const changed = s.plans.findIndex((t) =>
          t.slots.some((slot) => slot.ip !== slot.oop),
        );
        if (changed >= 0) {
          if (s.plans.length > 1)
            await page
              .getByLabel("阵型", { exact: true })
              .selectOption(String(changed));
          const xi = page.locator(".saveXI");
          const attack = await xi.locator(".savePitch").innerText();
          await xi.getByRole("button", { name: "无球" }).click();
          await check("shape-without-ball");
          await xi.getByRole("button", { name: "有球" }).click();
          assert.equal(await xi.locator(".savePitch").innerText(), attack);
        }
        await navigate("?view=save&tab=fixtures");
        await check("save-fixtures");
        assert.equal(await page.locator("h1").innerText(), "赛程");
        assert.equal(
          await page.locator("main tbody tr").count(),
          s.fixtures.length,
        );
        await page.goBack();
        await check("back-to-save");
        assert.ok(await controls.isVisible());
        await page.goto(url + "?view=save&tab=offers");
        await check("save-offers");
        assert.equal(new URL(page.url()).search, "?view=transfers");
        assert.equal(new URL(page.url()).hash, "#offers");
        assert.equal(await page.locator("#offers").count(), 1);
        assert.equal(
          await page.locator("#offers tbody tr").count(),
          pages.transfers.save?.offers.length || 0,
        );
        await page.goto(url + "?view=save&noPlan=1");
        await check("save-no-plan");
        assert.equal(await page.locator(".savePitch").count(), 0);
        assert.ok(
          (await page.locator(".saveStamp").innerText()).includes("2099-01-01"),
        );
        await page.getByRole("link", { name: "查看球员与合同" }).click();
        await check("save-no-plan-roster");
        await page.goto(url + "?view=save&empty=1");
        await check("no-save");
        assert.equal(await page.locator(".savePitch").count(), 0);
      }
      if (view === "transfers") {
        if (pages.transfers.save) {
          await page.locator('.transferLinks a[href="#offers"]').click();
          await check("direct-offers");
          await page.locator("#offers").waitFor();
          assert.equal(
            await page.locator("#offers tbody tr").count(),
            pages.transfers.save.offers.length,
          );
        }
        await page.locator('.transferLinks a[href="#windows"]').click();
        await page.locator("#windows[open]").waitFor();
        await check("historical-offers");
        assert.equal(
          await page.locator("#windows > details").count(),
          pages.transfers.windows.length,
        );
        const periods = transferSeasons(pages.transfers);
        const selector = page.getByLabel("转会赛季与球队");
        assert.ok(await selector.isVisible());
        const earlier = page.locator(".transferEarlier");
        if (await earlier.count()) {
          await earlier.click();
          await check("earlier-transfers");
          assert.equal(
            await page.locator(".transferSeason").count(),
            periods.length,
          );
        }
        const group = periods.find((g) => g.buys.length && g.sales.length);
        if (group) {
          const choice = group.year + " " + group.club;
          await selector.selectOption(choice);
          assert.equal(await page.locator(".transferSeason").count(), 1);
          assert.equal(
            new URL(page.url()).searchParams.get("season"),
            group.year,
          );
          for (const [type, items] of [
            ["buy", group.buys],
            ["sell", group.sales],
          ]) {
            const button = page.locator(
              '.transferTotals [data-direction="' + type + '"]',
            );
            await button.click();
            await check("transfers-" + type);
            assert.equal(await button.getAttribute("aria-pressed"), "true");
            assert.deepEqual(
              await page
                .locator(".transferHeading + .transferGrid .transferCard h4")
                .allTextContents(),
              items.map((x) => x.name),
            );
            await button.click();
          }
          if (group.loans.length) {
            await page.locator(".transferLoans summary").click();
            await check("transfer-loans");
            assert.equal(
              await page.locator(".transferLoans article").count(),
              group.loans.length,
            );
          }
          const player = page.locator(".transferCard h4 a").first();
          if (await player.count()) {
            await player.click();
            await check("transfer-player");
            await page.goBack();
            await check("transfer-player-back");
            assert.equal(await selector.inputValue(), choice);
          }
          await selector.selectOption("");
          await check("transfers-recent");
        }
      }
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
        if (pages.squad.save) {
          const roster = page.locator(".savedRoster");
          const players = pages.squad.save.players;
          const rows = ".savedRoster tbody a";
          await badges(
            rows,
            players.filter((p) => p.first),
            true,
          );
          if (pages.squad.squads.length) {
            assert.equal(await page.locator("#rosters[open]").count(), 0);
            await page.locator("#rosters > summary").click();
            assert.ok(
              await page.locator("#rosters section").first().isVisible(),
            );
            await check("historical-rosters");
          }
          await roster.getByRole("button", { name: /^外租/ }).click();
          assert.equal(
            await rosterLinks.count(),
            pages.squad.save.players.filter((p) => p.group === "loanOut")
              .length,
          );
          await check("loans");
          await badges(
            rows,
            players.filter((p) => p.group === "loanOut"),
            true,
          );
          const academy = players.filter((p) => p.academyOrigin);
          const likely = academy.filter(
            (p) => p.academyOrigin === "likely",
          ).length;
          const button = roster.getByRole("button", { name: /^本队青训/ });
          await button.click();
          await check("academy-filter");
          await badges(rows, academy, true);
          assert.ok(
            (await button.innerText()).includes("本队青训 " + academy.length),
          );
          if (likely)
            assert.ok((await button.innerText()).includes("含推定 " + likely));
          for (const sample of Object.values(pages.playerSamples || {})) {
            const p = sample.save.player;
            await roster.getByRole("button", { name: /^全部/ }).click();
            await roster.locator('tbody a[href$="id=' + p.id + '"]').click();
            await check("player-detail");
            const title = page.locator(".savedPerson h2");
            assert.ok((await title.textContent()).includes(p.name));
            const tag = title.locator(".academyBadge");
            assert.equal(await tag.count(), p.academyOrigin ? 1 : 0);
            if (p.academyOrigin)
              assert.equal(
                await tag.getAttribute("data-origin"),
                p.academyOrigin,
              );
            await career(".playerProfile", sample.playerProfile, {
              savedSeasons: p.clubHistory,
              nativeSeasons: sample.playerProfile?.seasons,
            });
            await page.goBack();
            await check("roster-return");
          }
          await roster.getByRole("button", { name: /^全部/ }).click();
          await roster.getByLabel("按位置熟练度排序").selectOption("WBR");
          await check("by-position");
          assert.equal(
            await rosterLinks.count(),
            pages.squad.save.players.length,
          );
        }
        await rosterLinks.first().click();
        await check("player");
        if (pages.squad.save)
          assert.equal(
            await page
              .locator(".savedPerson .saveRatings")
              .first()
              .locator(".saveMark")
              .count(),
            14,
          );
      }
      if (view === "squad") {
        await page.goto(url + "?view=player&single=1");
        await check("single-profile");
        assert.equal(
          await page.locator("main table").last().locator("th").count(),
          2,
        );
        assert.equal(await page.locator("main .empty").count(), 0);
        await page.goto(url + "?view=squad&empty=1");
        await check("squad-without-save");
        assert.equal(await page.locator(".saveStamp").count(), 0);
        assert.ok(await page.getByPlaceholder("球员姓名或位置").isVisible());
      }
      if (view === "quality") {
        assert.equal(await page.getByLabel("最终状态").count(), 1);
        assert.equal(await page.locator("main .counts").count(), 0);
        for (const [key, n] of Object.entries(
          pages.quality.operations.counts,
        )) {
          assert.ok(
            (
              await page
                .getByLabel("最终状态")
                .locator("option")
                .evaluateAll(
                  (options, key) =>
                    options.find((o) => o.value === key)?.textContent,
                  key,
                )
            )?.includes("（" + n + "）"),
          );
        }
        assert.equal(await page.locator(".receipt").count(), 32);
        await page.locator(".receipt summary").first().click();
        await page.getByLabel("下一页").click();
        await check("page2");
        assert.ok(page.url().includes("page=2"));
        await page.getByLabel("上一页").click();
        await check("page1");
      }
      if (view === "standings") {
        assert.ok((await page.locator("tr.ours").count()) >= 1);
        const scope = standings(pages.standings);
        assert.equal(
          await page.locator(".cupSummary").count(),
          scope.cups.length,
        );
        for (const [i, cup] of scope.cups.entries()) {
          const button = page.locator(".cupSummary").nth(i);
          assert.ok((await button.innerText()).includes(cup.name));
          await button.click();
          await check("expanded-cup");
          if (cup.table) {
            const table = page.locator(".cupDetails table");
            assert.deepEqual(
              await table
                .locator("tbody tr")
                .evaluateAll((rows) =>
                  rows.map((r) => Array.from(r.cells, (c) => c.textContent)),
                ),
              cup.table.rows.map((t) =>
                [
                  t.position,
                  t.team,
                  t.played,
                  t.won,
                  t.drawn,
                  t.lost,
                  t.goalsFor,
                  t.goalsAgainst,
                  t.goalDifference,
                  t.points,
                ].map((v) => String(v ?? "—")),
              ),
            );
            assert.equal(await table.locator("tr.ours").count(), 1);
            assert.equal(
              await table.locator("tr.ours td:nth-child(2)").textContent(),
              scope.club,
            );
            assert.ok(
              (await button.innerText()).includes(
                "第 " + cup.table.ours.position + " 名",
              ),
            );
            assert.ok(
              (await page.locator(".cupTabs").innerText()).includes(
                cup.table.day,
              ),
            );
            if (width <= 390) {
              assert.equal(await table.locator("th:visible").count(), 5);
              assert.ok(
                await table.evaluate(
                  (t) => t.scrollWidth <= t.parentElement.clientWidth + 1,
                ),
              );
              await page.locator(".cupDetails .rankColumns").click();
              assert.equal(await table.locator("th:visible").count(), 10);
              await check("all-stats");
            }
            await page
              .getByRole("button", { name: "赛程与赛果", exact: true })
              .click();
          }
          assert.equal(
            await page.locator(".cupDetails .fixture").count(),
            cup.matches.length,
          );
          assert.equal(
            await page.locator(".cupSchedule > div").count(),
            cup.upcoming.length,
          );
          await button.click();
          assert.equal(await page.locator(".cupDetails").count(), 0);
        }
      }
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
      "navigation, season, player, match, filters, pagination and save links",
    );
  }
  console.log("issues", JSON.stringify(failures.slice(0, 10)));
  assert.equal(failures.length, 0);
} finally {
  await browser.close();
}
