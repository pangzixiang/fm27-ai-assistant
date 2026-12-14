import { players, season } from "./model.js";

const scope = (r) => JSON.stringify([r.branch, r.club]);
const identity = (r) => JSON.stringify([r.branch, r.club, r.body.mid]);
const loan = (p) => p?.status?.split(",").includes("loan");
const days = (a, b) => (Date.parse(a) - Date.parse(b)) / 86400000;

function roster(r) {
  if (
    !r.body.fields ||
    !r.body.players?.length ||
    r.body.players.length !== r.body.total
  )
    return null;
  const list = players(r.body);
  if (
    !list.every((p) => p.id > 0 && p.name) ||
    new Set(list.map((p) => p.id)).size !== list.length
  )
    return null;
  return { day: r.day, at: r.at, list };
}

function resolvePlayer(squads, row, detail) {
  const { short, direction } = row.body;
  const incoming = direction === "buy" || direction === "loanIn";
  const before = squads.filter((s) => s.at < row.at && s.day <= row.day).at(-1);
  const after = squads.find(
    (s) => s.at > row.at && s.day >= (detail?.effective || row.day),
  );
  const nameMatch = (p) =>
    detail
      ? p.name === detail.name
      : p.name === short ||
        p.name.endsWith("·" + short) ||
        p.name.startsWith(short + "·");
  const names = new Map(
    squads.flatMap((s) => s.list.filter(nameMatch)).map((p) => [p.id, p]),
  );
  if (names.size !== 1) return;
  const player = [...names.values()][0];
  if (detail) return player;
  // A staff appointment has the same headline. Without the player detail
  // require a unique matching change between two complete team sheets.
  if (!before || !after || days(after.day, before.day) > 62) return;
  const prior = before.list.find((p) => p.id === player.id);
  const next = after.list.find((p) => p.id === player.id);
  if (direction.startsWith("loan")) return incoming ? next : prior;
  if (incoming ? !prior && next && !loan(next) : prior && !loan(prior) && !next)
    return player;
}

function price(deal, bid, story) {
  if (deal.direction.startsWith("loan")) return [];
  const fees = [];
  if (deal.initial) fees.push(["首付", deal.initial]);
  else if (deal.total) fees.push(["总费用", deal.total]);
  else if (bid) fees.push(["议定", bid.fee]);
  if (deal.ceiling) fees.push(["最高", deal.ceiling]);
  if (!fees.length && story) fees.push(["纪事", "免签"]);
  return fees;
}

export function transferSeasons(data) {
  const periods = new Map(),
    teams = new Map(),
    details = new Map(),
    seen = new Set();
  function period(club, day) {
    const year = season(day);
    const key = JSON.stringify([year, club]);
    if (!periods.has(key))
      periods.set(key, {
        key,
        year,
        club,
        buys: [],
        sales: [],
        loans: [],
        pending: [],
      });
    return periods.get(key);
  }
  const board = data.board;
  const valid = (club) =>
    club && club !== "Unemployed" && !club.startsWith("无业");
  if (valid(board?.club) && board.day) period(board.club, board.day);
  const evidence = data.transfers || [];
  for (const r of [...data.squads, ...data.windows, ...evidence]) {
    if (!valid(r.club)) continue;
    const key = scope(r);
    if (!teams.has(key))
      teams.set(key, { squads: [], bids: [], stories: [], last: "" });
    const team = teams.get(key);
    if (r.day > team.last) team.last = r.day;
    if (r.kind === "squad" || r.kind === "window") period(r.club, r.day);
    if (r.kind === "squad") {
      const sheet = roster(r);
      if (sheet) team.squads.push(sheet);
    }
    if (r.kind === "story") team.stories.push(r);
    if (r.body.type === "bid") team.bids.push(r);
  }
  // The API returns receipt order. A later reread must not invalidate a
  // signing, or supply a fee or identity that wasn't available at the time.
  for (const r of evidence) {
    if (["detail", "excluded"].includes(r.body.type)) {
      details.set(identity(r), r);
      continue;
    }
    const team = teams.get(scope(r));
    if (
      !team ||
      r.body.type !== "confirmed" ||
      !r.body.mid ||
      seen.has(identity(r))
    )
      continue;
    const { direction, short } = r.body;
    const mail = details.get(identity(r));
    if (
      mail &&
      (mail.body.type === "excluded" ||
        mail.at > r.at ||
        mail.body.short !== short ||
        mail.body.direction !== direction ||
        (r.body.other && mail.body.other !== r.body.other))
    )
      continue;
    const detail = mail?.body;
    const player = resolvePlayer(team.squads, r, detail);
    const isLoan = direction.startsWith("loan");
    if (!player && !detail && !isLoan) continue;
    const name = detail?.name || player?.name || short;
    const day = detail?.effective || r.day;
    const key = JSON.stringify([scope(r), direction, day, name, r.body.other]);
    if (seen.has(key)) continue;
    seen.add(identity(r));
    seen.add(key);
    const deal = detail || r.body;
    const recent = (x) =>
      x.at <= r.at && x.day <= r.day && days(r.day, x.day) <= 45;
    const bid =
      direction === "buy" &&
      team.bids
        .filter(
          (x) =>
            recent(x) &&
            x.body.name === name &&
            (!deal.other || x.body.other === deal.other),
        )
        .at(-1)?.body;
    // A career note may annotate an independently confirmed signing, never create one.
    const story =
      direction === "buy" &&
      !bid &&
      !deal.total &&
      !deal.ceiling &&
      !deal.initial &&
      team.stories.find(
        (x) =>
          recent(x) &&
          x.body.players?.length === 1 &&
          x.body.players[0] === name &&
          /^(自由身签下|免签)/.test(x.body.title) &&
          x.body.title.endsWith(short),
      )?.body;
    const other =
      deal.other ||
      bid?.other ||
      (story && story.summary?.match(/从([^\s，。]{1,35})自由身签下/)?.[1]);
    const latest =
      board && scope(board) === scope(r) && board.day > team.last
        ? board.day
        : team.last;
    const pending = day > latest;
    const card = {
      key,
      day,
      effective: !!detail?.effective,
      direction,
      name,
      other,
      id: player?.id,
      fees: price(deal, bid, story),
      pending,
    };
    const group = period(r.club, day);
    const list = pending
      ? group.pending
      : isLoan
        ? group.loans
        : direction === "buy"
          ? group.buys
          : group.sales;
    list.push(card);
  }
  for (const p of periods.values()) {
    for (const group of [p.buys, p.sales, p.loans, p.pending])
      group.sort((a, b) => b.day.localeCompare(a.day));
  }
  return [...periods.values()].sort(
    (a, b) =>
      b.year.localeCompare(a.year) ||
      Number(b.club === board?.club) - Number(a.club === board?.club),
  );
}
