import React from "react";
import { managerWins } from "./manager-wins.js";
import { Medal, Trophy } from "lucide-react";
import { Panel, Table } from "./common";

// FM sometimes returns the full biography and the same paragraphs separately.
function distinctText(...values) {
  const texts = [
    ...new Set(
      values
        .filter(Boolean)
        .map((v) => v.trim())
        .filter(Boolean),
    ),
  ];
  const keys = texts.map((text) => text.replace(/\s+/g, ""));
  return texts.filter(
    (_, i) =>
      !keys.some(
        (other, j) =>
          i !== j && (other === keys[i] ? j < i : other.includes(keys[i])),
      ),
  );
}

function Biography({ text }) {
  const split = text.indexOf("\n\n");
  if (text.length <= 250 || split <= 0) return <p>{text}</p>;
  return (
    <details className="careerStory">
      <summary>{text.slice(0, split)}</summary>
      <p>{text.slice(split).trim()}</p>
    </details>
  );
}

function Introduction({ profile, savedAge, manager }) {
  if (!profile) return null;
  const facts = [
    profile.national,
    profile.age &&
      profile.age !== savedAge &&
      !profile.description?.includes(profile.age + "岁") &&
      profile.age + " 岁",
    profile.style && "执教风格 " + profile.style,
    !manager && profile.description,
    !manager && profile.biographyStats,
  ].filter((text) => text && text !== "没有可显示信息");
  const paragraphs = distinctText(
    profile.biography,
    manager && profile.description,
    manager && profile.biographyStats,
    profile.biographyMilestones,
  ).filter((text) => {
    // FM also fills the human coach's *player* statistics. The biography
    // milestone string is a separate tally, not the managerial career total.
    if (text === "没有可显示信息" || facts.includes(text)) return false;
    if (manager && /^\d+场\d+球$/.test(text)) return false;
    if (/^\d+项荣誉\d+个奖项$/.test(text))
      return (
        !manager && (profile.awardCount == null || profile.honoursCount == null)
      );
    return true;
  });
  return (
    <div className="careerBio">
      <small>游戏资料 · {profile.day}</small>
      {facts.length > 0 && <span>{facts.join("　")}</span>}
      {paragraphs.map((text) => (
        <Biography key={text} text={text} />
      ))}
    </div>
  );
}

function Honours({ profile, manager }) {
  // Keep every job row, including changes of club and multiple stints in
  // the same season. Never estimate missing rows from mail or milestones.
  const total = (field) =>
    profile?.jobs?.length &&
    !profile.jobsTruncated &&
    profile.jobs.every((row) => /^\d+$/.test(row[field]))
      ? profile.jobs.reduce((sum, row) => sum + Number(row[field]), 0)
      : null;
  const awards = manager ? total("awards") : profile?.awardCount;
  const trophies = manager ? total("trophies") : profile?.honoursCount;
  if (awards == null && trophies == null) return null;
  return (
    <div className="careerTotals">
      {manager && <small>历年执教合计</small>}
      {awards != null && (
        <span>
          <Medal size={17} aria-hidden="true" />
          {manager ? "奖项" : "个人奖项"} <b>{awards}</b>
        </span>
      )}
      {trophies != null && (
        <span>
          <Trophy size={17} aria-hidden="true" />
          {manager ? "奖杯" : "团队荣誉"} <b>{trophies}</b>
        </span>
      )}
    </div>
  );
}

function HistorySection({ name, title, rows, partial, source, children }) {
  if (!rows?.length && !partial) return null;
  return (
    <details className={"careerSection " + name}>
      <summary>
        {title}　
        <small>
          {source} · {rows?.length || 0} 条{partial && " · 记录不全"}
        </small>
      </summary>
      {children}
    </details>
  );
}

function Milestones({ profile, section = "all" }) {
  if (!profile) return null;
  const events = profile.milestones || [];
  const awards = section === "awards";
  const rows =
    section === "all"
      ? events
      : events.filter((r) => (r.category === "1") === awards);
  if (!rows.length) return null;
  return (
    <HistorySection
      name={awards ? "awardMilestones" : "careerMilestones"}
      title={
        awards
          ? "历年奖项与提名"
          : section === "other"
            ? "其他生涯里程碑"
            : "生涯里程碑"
      }
      rows={rows}
      partial={
        awards
          ? rows.length < profile.milestoneAwardCount
          : profile.milestonesTruncated
      }
      source="游戏资料"
    >
      <ol>
        {rows.map((r, i) => (
          <li key={i}>
            <small>
              {[
                r.date,
                r.club,
                r.otherClub,
                r.transfer && "转会",
                r.category && !/^\d+$/.test(r.category) && r.category,
              ]
                .filter(Boolean)
                .join(" · ")}
            </small>
            <div>{distinctText(r.text, r.detail).join("　")}</div>
          </li>
        ))}
      </ol>
    </HistorySection>
  );
}

function InboxRecords({ name, title, rows }) {
  return (
    <HistorySection name={name} title={title} rows={rows} source="游戏邮件">
      <ol>
        {rows?.map((item) => (
          <li key={item.club + "-" + item.mid}>
            <small>
              {item.club} · 邮件回读 {item.day}
            </small>
            <div>
              {item.year && !item.title.includes(item.year) && (
                <b>{item.year} 年　</b>
              )}
              {item.title}
            </div>
          </li>
        ))}
      </ol>
    </HistorySection>
  );
}

function ManagerCard({ card }) {
  if (!card) return null;
  const stats = [
    card.reputation && "声望 " + card.reputation,
    card.licence,
    card.clubs != null && "执教 " + card.clubs + " 家俱乐部",
    card.nations != null && card.nations + " 支国家或地区队",
    card.longest != null && "最长任期 " + card.longest + " 天",
    card.shortest != null && "最短任期 " + card.shortest + " 天",
  ].filter(Boolean);
  return (
    <div className="careerBio">
      <small>
        邮件资料卡 · {card.club} · {card.day}
      </small>
      <span>{stats.join("　")}</span>
    </div>
  );
}

function Timeline({ profile }) {
  const seen = new Map();
  return (
    <HistorySection
      name="managerTimeline"
      title="执教时间线"
      rows={profile?.timeline}
      partial={profile?.timelineTruncated}
      source="游戏资料"
    >
      <ol>
        {profile?.timeline?.map((r, i) => {
          // The year field starts the season. Reports include their own date,
          // sometimes in a different calendar year.
          const key = JSON.stringify([
            r.year,
            r.club,
            r.title,
            r.subtitle,
            r.description,
          ]);
          const count = (seen.get(key) || 0) + 1;
          seen.set(key, count);
          return (
            <li key={i}>
              <small>
                {[r.subtitle || r.year, r.club].filter(Boolean).join(" · ")}
              </small>
              <div>
                {count === 1 ? (
                  distinctText(r.title, r.description).join("　")
                ) : (
                  <>
                    {r.title}　<small>本赛季本队相同原文，第 {count} 条</small>
                  </>
                )}
              </div>
            </li>
          );
        })}
      </ol>
    </HistorySection>
  );
}

export function ManagerProfile({ d }) {
  const profile = d.managerProfile?.found ? d.managerProfile : null;
  const wins = managerWins(profile);
  const traits = profile?.knownFor?.split(" · ").filter(Boolean);
  const mail =
    !profile || d.managerAwards?.name === profile.name ? d.managerAwards : null;
  if (
    !profile &&
    !mail?.profile &&
    !mail?.awards?.length &&
    !mail?.honours?.length &&
    !mail?.highlights?.length
  )
    return null;
  return (
    <Panel
      className="managerProfile"
      title={"主教练 · " + (profile?.name || mail.name)}
      aside={<Honours profile={profile} manager />}
    >
      <Introduction profile={profile} manager />
      <ManagerCard card={mail?.profile} />
      {mail?.complete === false && (
        <p className="muted">历史邮件仍在整理，当前仅显示已收录的记录。</p>
      )}
      <div className="managerRecords">
        <HistorySection
          name="wonAwards"
          title={wins.complete ? "历来获奖明细" : "联赛获奖明细"}
          rows={wins.rows}
          partial={
            !wins.complete &&
            (wins.rows.length > 0 || profile?.wonAwardsTruncated)
          }
          source={wins.complete ? "游戏联赛与里程碑" : "游戏联赛"}
        >
          <Table
            cols={["奖项", "获奖期间", "记录日", "球队", "联赛"]}
            rows={wins.rows.map((r) => [
              r.title,
              r.period,
              r.date,
              r.club,
              r.league,
            ])}
          />
        </HistorySection>
        <Milestones profile={profile} section="awards" />
        <HistorySection
          name="managerJobs"
          title="历年执教成绩与奖项"
          rows={profile?.jobs}
          partial={profile?.jobsTruncated}
          source="游戏资料"
        >
          <Table
            cols={["赛季", "球队", "联赛", "排名", "奖项", "奖杯"]}
            rows={(profile?.jobs || []).map((r) => [
              r.year,
              r.club,
              r.league,
              r.position,
              r.awards,
              r.trophies,
            ])}
          />
        </HistorySection>
        <Milestones profile={profile} section="other" />
        <HistorySection
          name="managerTraits"
          title="执教特点"
          rows={traits}
          source="游戏评语"
        >
          <ol>
            {traits?.map((text, i) => (
              <li key={i}>{text}</li>
            ))}
          </ol>
        </HistorySection>
        <Timeline profile={profile} />
        <InboxRecords
          name="managerAwards"
          title="获奖报道"
          rows={mail?.awards}
        />
        <InboxRecords
          name="managerHonours"
          title="夺冠报道"
          rows={mail?.honours}
        />
        <InboxRecords
          name="managerHighlights"
          title="执教报道"
          rows={mail?.highlights}
        />
      </div>
    </Panel>
  );
}

export function PlayerProfile({ profile, save }) {
  const rows = profile?.seasons || [];
  const saved = save?.player?.clubHistory || [];
  if (!profile && !saved.length) return null;
  return (
    <section className="playerProfile">
      {profile && (
        <>
          <div className="playerIntro">
            <h3>球员介绍</h3>
            <Honours profile={profile} />
          </div>
          <Introduction profile={profile} savedAge={save?.player?.age} />
        </>
      )}
      <HistorySection
        name="clubHistory nativeSeasons"
        title="俱乐部履历"
        rows={rows}
        partial={profile?.seasonsTruncated}
        source="游戏资料"
      >
        <Table
          cols={[
            "赛季",
            "俱乐部",
            "国家或地区",
            "联赛",
            "加盟方式",
            "出场",
            "进球",
          ]}
          rows={rows.map((r) => [
            r.year,
            r.club,
            r.nation,
            r.division,
            r.transfer,
            r.apps,
            r.goals,
          ])}
        />
      </HistorySection>
      <HistorySection
        name="clubHistory savedSeasons"
        title={rows.length ? "存档联赛记录" : "俱乐部履历"}
        rows={saved}
        source={"存档 " + save?.day}
      >
        <small>
          年份按存档记录。出场和进球只统计一线队联赛，数据不明确时显示横线。
        </small>
        <Table
          cols={["年份", "俱乐部", "出场", "进球"]}
          rows={saved.map((r) => [r.year, r.club, r.apps, r.goals])}
        />
      </HistorySection>
      <Milestones profile={profile} />
    </section>
  );
}
