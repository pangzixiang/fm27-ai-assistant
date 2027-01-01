use crate::{Error, Shared, goals, operations};
use axum::{
    Json,
    extract::{Query, State},
    http::StatusCode,
};
use serde::Deserialize;
use serde_json::{Value, json};
use tokio_postgres::{IsolationLevel, Transaction, types::ToSql};

#[derive(Default, Deserialize)]
#[serde(default)]
pub struct Params {
    pub view: String,
    pub id: String,
    pub club: String,
    pub season: String,
    pub q: String,
    pub status: String,
    pub page: usize,
}

type Args<'a> = &'a [&'a (dyn ToSql + Sync)];
async fn rows(tx: &Transaction<'_>, sql: &str, args: Args<'_>) -> Result<Vec<Value>, Error> {
    Ok(tx
        .query(sql, args)
        .await?
        .into_iter()
        .map(|r| r.get(0))
        .collect())
}

async fn meta(tx: &Transaction<'_>, key: &str) -> Result<Value, Error> {
    Ok(tx
        .query_opt("SELECT value::json FROM meta WHERE name=$1", &[&key])
        .await?
        .map(|r| r.get(0))
        .unwrap_or_default())
}

async fn records(tx: &Transaction<'_>, kinds: &[&str], club: &str) -> Result<Vec<Value>, Error> {
    rows(tx,"SELECT row_to_json(r) FROM records r WHERE kind=ANY($1) AND ($2='' OR club=$2) ORDER BY at,id",&[&kinds,&club]).await
}

// A report has a branch and a game day but no attempt ID. Do not reuse a report
// across replays or a second match on the same day, even with an identical score.
async fn annotate_results(tx: &Transaction<'_>, matches: &mut [Value]) -> Result<(), Error> {
    let ids: Vec<_> = matches
        .iter()
        .filter(|m| m["official"] == 1)
        .filter_map(|m| m["attempt"].as_str())
        .collect();
    if ids.is_empty() {
        return Ok(());
    }
    let hints = tx.query(
        r"SELECT DISTINCT ON (m.attempt) m.attempt, m.day, m.body#>>'{match,dataHubSummary,Competition}',
              m.body#>>'{match,finalScore}', left(split_part(r.body->>'text',chr(10),1),240)
           FROM results m JOIN records r USING(branch,club,day)
           WHERE m.official=1 AND m.attempt=ANY($1) AND r.kind='report' AND r.at>=m.at
             AND NOT EXISTS (SELECT FROM matches a WHERE a.branch=m.branch AND a.club=m.club
                              AND a.day=m.day AND a.attempt<>m.attempt)
           ORDER BY m.attempt,r.at DESC,r.id DESC", &[&ids]).await?;
    let notes: std::collections::HashMap<_, _> = hints
        .iter()
        .map(|r| {
            let field = |i: usize| r.get::<_, Option<&str>>(i).unwrap_or_default();
            (
                field(0),
                crate::report::annotation(field(4), field(1), field(2), field(3)),
            )
        })
        .filter(|(_, v)| !v.is_null())
        .collect();
    for m in matches {
        if let Some(note) = m["attempt"].as_str().and_then(|id| notes.get(id)) {
            m["annotation"] = note.clone();
        }
    }
    Ok(())
}

async fn match_page(tx: &Transaction<'_>, id: &str) -> Result<Value, Error> {
    let mut attempts=rows(tx,"SELECT row_to_json(r) FROM results r WHERE fixture=(SELECT fixture FROM matches WHERE attempt=$1)
                  ORDER BY (attempt=$1) DESC, at DESC",&[&id]).await?;
    annotate_results(tx, &mut attempts).await?;
    let Some(first) = attempts.first() else {
        return Err(Error(StatusCode::NOT_FOUND, "没有找到这场比赛。"));
    };
    let club = first["club"].as_str().unwrap_or("").to_owned();
    let day = first["day"].as_str().unwrap_or("").to_owned();
    let selected_branch = first["branch"].as_str().unwrap_or("").to_owned();
    let fixture = first["body"]["match"]["matchId"]
        .as_str()
        .unwrap_or("")
        .to_owned();
    for r in &mut attempts {
        let attempt = r["attempt"].as_str().unwrap_or("");
        let branch = r["branch"].as_str().unwrap_or("");
        let packets = rows(
            tx,
            "SELECT row_to_json(r) FROM records r WHERE attempt=$1 AND branch=$2 AND club=$3
                 AND kind IN ('kickoff','live','events') ORDER BY at,id",
            &[&attempt, &branch, &club],
        )
        .await?;
        if let Some(kick) = packets.iter().find(|p| p["kind"] == "kickoff") {
            let start = kick["at"].as_str().unwrap_or("");
            let end = r["at"].as_str().unwrap_or("");
            let ops=rows(tx,"SELECT row_to_json(r) FROM records r WHERE club=$1 AND branch=$2 AND day=$3 AND at BETWEEN $4 AND $5
                AND kind IN ('operation','decision') ORDER BY at,id",&[&club,&branch,&day,&start,&end]).await?;
            r["operations"] = json!(operations::groups(ops));
        }
        r["packets"] = Value::Array(packets);
    }
    let interrupted=rows(tx,"SELECT row_to_json(r) FROM records r WHERE r.club=$1 AND r.kind='live' AND EXISTS
        (SELECT FROM records k WHERE k.club=$1 AND k.day=$2 AND k.kind='kickoff' AND k.body->>'fixture'=$3
          AND k.attempt=r.attempt AND k.branch=r.branch AND NOT EXISTS(SELECT FROM matches WHERE attempt=k.attempt))
        ORDER BY r.at,r.id",&[&club,&day,&fixture]).await?;
    let report=tx.query_opt("SELECT body->>'text' FROM records WHERE kind='report' AND club=$1 AND day=$2 AND branch=$3 ORDER BY at DESC,id DESC LIMIT 1",&[&club,&day,&selected_branch]).await?.and_then(|r|r.get::<_,Option<String>>(0));
    Ok(json!({"attempts":attempts,"interrupted":interrupted,"report":report}))
}

fn coach_snapshot(board: &Value, club: &str, mut snapshot: Value, home: bool) -> Value {
    if board["club"] != club
        || ["club", "day", "branch"].iter().any(|&key| {
            board[key].as_str().is_none_or(str::is_empty) || board[key] != snapshot[key]
        })
    {
        return Value::Null;
    }
    if !home {
        return snapshot;
    }
    let starters = snapshot["roster"]
        .as_array()
        .into_iter()
        .flatten()
        .filter(|row| row["selection"]["level"].is_number());
    let checked = starters.clone().count();
    let flagged = starters
        .filter(|row| row["selection"]["review"] == true)
        .count();
    if let Some(games) = snapshot["games"].as_array_mut() {
        games.drain(..games.len().saturating_sub(5));
    }
    json!({"day": snapshot["day"], "games": snapshot["games"],
        "checked":checked,"flagged":flagged,"mailCount":snapshot["mailCount"]})
}

fn player_today(snapshot: &Value, id: &str) -> Option<Value> {
    let pid = id.parse::<u64>().ok()?;
    let mut row = snapshot["roster"]
        .as_array()?
        .iter()
        .find(|r| r["id"] == pid)?
        .clone();
    let feedback: Vec<_> = snapshot["feedback"]
        .as_array()?
        .iter()
        .filter(|item| item["id"] == pid)
        .collect();
    row["feedback"] = json!(feedback);
    Some(row)
}

// A save may be older or newer than the live collector. Keep its own date
// and do not reuse it on another branch, even if both manage the same club.
fn saved_for(board: &Value, club: &str, mut save: Value, p: &Params) -> Value {
    if club.is_empty()
        || board["club"] != club
        || save["club"] != club
        || board["branch"].as_str().is_none_or(str::is_empty)
        || save["branch"] != board["branch"]
        || save["day"].as_str().is_none_or(str::is_empty)
        || !save["players"].is_array()
    {
        return Value::Null;
    }
    match p.view.as_str() {
        "save" | "squad" => save,
        "player" => {
            let Some(person) = save["players"]
                .as_array_mut()
                .and_then(|rows| {
                    rows.iter_mut()
                        .find(|v| v["id"].as_u64().is_some_and(|id| id.to_string() == p.id))
                })
                .map(Value::take)
            else {
                return Value::Null;
            };
            json!({"day":save["day"],"club":club,"player":person})
        }
        "academy" => {
            let mut ends = serde_json::Map::new();
            for player in save["players"].as_array().into_iter().flatten() {
                if let Some(id) = player["id"].as_u64() {
                    ends.insert(id.to_string(), player["end"].clone());
                }
            }
            json!({"day":save["day"],"ends":ends})
        }
        "transfers" => json!({"day":save["day"],"offers":save["offers"].take()}),
        _ => json!({"day":save["day"],"count":save["players"].as_array().map(Vec::len)}),
    }
}

fn awards_for(save: &Value, awards: Value) -> Value {
    if save["manager"]["name"]
        .as_str()
        .is_some_and(|name| !name.trim().is_empty())
        && awards["name"] == save["manager"]["name"]
        && ["branch", "club", "day"]
            .iter()
            .all(|&key| save[key].is_string() && save[key] == awards[key])
    {
        awards
    } else {
        Value::Null
    }
}

async fn career_profile(
    tx: &Transaction<'_>,
    board: &Value,
    club: &str,
    player_id: Option<&str>,
) -> Result<Value, Error> {
    let branch = board["branch"].as_str().unwrap_or_default();
    let day = board["day"].as_str().unwrap_or_default();
    if branch.is_empty() || club.is_empty() || board["club"] != club || day.is_empty() {
        return Ok(Value::Null);
    }
    let kind = if player_id.is_some() {
        "player_profile"
    } else {
        "manager_profile"
    };
    // A subsequent rewind invalidates samples from the abandoned timeline, including its last day.
    Ok(tx
        .query_opt(
            r"SELECT body FROM records r
          WHERE branch=$1 AND club=$2 AND kind=$3 AND day<=$4 AND body->>'branch'=branch
            AND body->>'day'=day AND body->>'found'='true'
            AND ($5::text IS NULL OR body->>'id'=$5)
            AND NOT EXISTS (SELECT FROM packets w WHERE w.branch=r.branch AND w.club=r.club
                            AND w.kind='rewind' AND w.at>r.at AND w.day<=r.day)
          ORDER BY day DESC,at DESC,id DESC LIMIT 1",
            &[&branch, &club, &kind, &day, &player_id],
        )
        .await?
        .map(|r| r.get(0))
        .unwrap_or_default())
}

async fn page(tx: &Transaction<'_>, p: &Params) -> Result<Value, Error> {
    let board = meta(tx, "coaching_board").await?;
    let club = if p.club.is_empty() {
        board["club"].as_str().unwrap_or("")
    } else {
        &p.club
    };
    let mut data = json!({"board":board,"connection":meta(tx,"collector:connection").await?});
    let view = p.view.as_str();
    if matches!(
        view,
        "home" | "save" | "squad" | "player" | "transfers" | "academy"
    ) {
        let save = meta(tx, "save_snapshot").await?;
        if view == "home"
            && save["branch"] == board["branch"]
            && save["club"] == club
            && board["club"] == club
        {
            data["managerAwards"] = awards_for(&save, meta(tx, "manager_awards").await?);
        }
        data["save"] = saved_for(&board, club, save, p);
        if view == "home" {
            data["managerProfile"] = career_profile(tx, &board, club, None).await?;
        } else if view == "player" {
            data["playerProfile"] = career_profile(tx, &board, club, Some(&p.id)).await?;
        }
    }
    if matches!(view, "home" | "coach" | "player") {
        let snapshot = meta(tx, "coaching_analysis").await?;
        let coach = coach_snapshot(&board, club, snapshot, view == "home");
        if view == "player" {
            data["today"] = player_today(&coach, &p.id).unwrap_or_default();
        } else {
            data["coach"] = coach;
        }
    }
    if matches!(
        view,
        "home" | "season" | "stories" | "tactics" | "standings" | "player"
    ) {
        let mut games=rows(tx,"SELECT json_build_object('day',day,'club',club,'branch',branch,
            'attempt',attempt,'official',official,'score',body#>>'{match,finalScore}','opponent',body#>>'{match,opponentName}',
            'competition',body#>>'{match,dataHubSummary,Competition}','standing',body->>'standing')
            FROM results m WHERE official=1 OR ($1 AND NOT EXISTS
                (SELECT FROM matches f WHERE f.fixture=m.fixture AND f.official=1))
            ORDER BY day DESC,at DESC",&[&(view=="home")]).await?;
        annotate_results(tx, &mut games).await?;
        data["matches"] = Value::Array(games);
    }
    if matches!(view, "home" | "season") {
        data["history"]=Value::Array(rows(tx,"SELECT json_build_object('club',club,'season',season,'summary',summary,'source',s.value::json)
           FROM history h LEFT JOIN meta s ON s.name='source:'||season||':'||club
           LEFT JOIN meta o ON o.name='order:'||season||':'||club
           ORDER BY season DESC,(club=$1) DESC,coalesce(o.value::int,0) DESC,club",&[&club]).await?);
    }
    if matches!(view, "home" | "standings" | "confidence" | "season") {
        // A rewind invalidates only later observations in its own save branch.
        let timeline=rows(tx,"WITH valid AS (
            SELECT r.* FROM records r WHERE r.club=$1 AND (r.kind IN ('standing','confidence','expectations')
                OR ($3='standings' AND r.kind='competition_table'))
              AND NOT EXISTS (SELECT FROM records w WHERE w.kind='rewind' AND w.branch=r.branch AND w.club=r.club
                 AND (w.at,w.id)>(r.at,r.id) AND w.day<=r.day)
              AND ($2='' OR (left(r.day,4)::int - (substring(r.day,6,2)<'07')::int)::text=left($2,4))
            ), ranked AS (
              SELECT *,row_number() OVER (PARTITION BY kind,branch,
                CASE WHEN kind='competition_table' THEN body->>'competition' END,
                coalesce(nullif(body->'leagueTable','null'::jsonb),'[]'::jsonb)<>'[]'::jsonb ORDER BY at DESC,id DESC) AS n
              FROM valid)
            SELECT json_build_object('day',day,'club',club,'branch',branch,'kind',kind,'body',
              CASE WHEN kind='standing' AND (n>1 OR $3<>'standings') THEN jsonb_build_object('standing',body->'standing')
              ELSE body END)
            FROM ranked WHERE (kind='standing' AND ($3='season' OR n=1))
                OR (kind='competition_table' AND n=1)
                OR (kind='confidence' AND ($3='confidence' OR n=1)) OR (kind='expectations' AND $3='confidence')
            ORDER BY at,id",&[&club,&p.season,&view]).await?;
        data["timeline"] = Value::Array(timeline);
    }
    if matches!(view, "transfers" | "quality" | "decisions" | "tactics") {
        let ops = records(tx, &["operation", "decision"], "").await?;
        data["operations"] = operations::page(ops, p);
    }
    if matches!(view, "squad" | "player") {
        data["squads"] = Value::Array(records(tx, &["squad"], "").await?);
        if view != "player" {
            data["review"] = meta(tx, "squad_review").await?;
        }
    }
    match view {
        "home" | "coach" | "season" | "squad" | "confidence" | "standings" | "decisions"
        | "quality" | "save" => {}
        "academy" => {
            let youth = meta(tx, "academy_analysis").await?;
            data["academy"] = coach_snapshot(&board, club, youth, false);
        }
        "transfers" => {
            // The ledger needs the entire valid history, independent of the
            // search term, status and page of the operation log below it.
            let history = rows(
                tx,
                "SELECT row_to_json(r) FROM records r
                WHERE (kind IN ('squad','window','transfer')
                    OR (kind='story' AND body->>'category'='transfer'))
                AND NOT EXISTS (SELECT FROM records w WHERE w.kind='rewind'
                    AND w.branch=r.branch AND w.club=r.club AND w.day<=r.day
                    AND (w.at,w.id)>(r.at,r.id))
                ORDER BY r.at,r.id",
                &[],
            )
            .await?;
            let (mut squads, mut windows, mut transfers) = (vec![], vec![], vec![]);
            for row in history {
                match row["kind"].as_str() {
                    Some("squad") => squads.push(row),
                    Some("window") => windows.push(row),
                    _ => transfers.push(row),
                }
            }
            data["squads"] = Value::Array(squads);
            data["windows"] = Value::Array(windows);
            data["transfers"] = Value::Array(transfers);
            data["review"] = meta(tx, "squad_review").await?;
        }
        "stories" => data["stories"] = Value::Array(records(tx, &["story"], "").await?),
        "match" => data["match"] = match_page(tx, &p.id).await?,
        "tactics" => {
            data["samples"] = Value::Array(
                rows(
                    tx,
                    "WITH samples AS MATERIALIZED (
                         SELECT r.attempt,r.at,r.id,r.body,
                             row_number() OVER (PARTITION BY r.attempt ORDER BY r.at,r.id) AS n
                         FROM records r JOIN matches m USING(attempt,branch,club)
                         WHERE r.kind='live' AND m.official=1)
                     SELECT json_build_object('attempt',attempt,'minute',body->'minute',
                         'slot',body->'activeTacticSlot',
                         'slots',CASE WHEN n=1 THEN body->'tacticSlots' END)
                     FROM samples ORDER BY at,id",
                    &[],
                )
                .await?,
            )
        }
        "player" => {
            data["profiles"]=Value::Array(rows(tx,"SELECT row_to_json(r) FROM records r WHERE kind='player' AND body->>'id'=$1 ORDER BY at,id",&[&p.id]).await?);
            data["appearances"]=Value::Array(rows(tx,"SELECT DISTINCT ON (m.attempt) json_build_object('attempt',m.attempt,'minute',r.body->'minute')
                FROM records r JOIN matches m USING(attempt,branch,club) WHERE m.official=1 AND r.kind='live' AND EXISTS
                (SELECT FROM jsonb_array_elements(nullif(r.body->'lineup','null'::jsonb)) x WHERE x->>0=$1)
                ORDER BY m.attempt,r.at,r.id",&[&p.id]).await?);
            let related=rows(tx,"SELECT row_to_json(r) FROM records r WHERE kind='operation' AND $1 IN
                (body#>>'{arguments,player_id}',body#>>'{arguments,on_player_id}',body#>>'{arguments,off_player_id}')
                ORDER BY at,id",&[&p.id]).await?;
            data["related"] = json!(operations::groups(related));
        }
        _ => return Err(Error(StatusCode::NOT_FOUND, "页面不存在。")),
    }
    Ok(data)
}

pub async fn read(
    State(app): State<Shared>,
    Query(mut p): Query<Params>,
) -> Result<Json<Value>, Error> {
    if p.view.is_empty() {
        p.view = "home".into()
    }
    if p.q.len() > 512 || p.id.len() > 512 || p.club.len() > 800 || p.season.len() > 12 {
        return Err(Error(StatusCode::BAD_REQUEST, "查询内容过长。"));
    }
    let mut conn = app.pool.get().await?;
    let tx = conn
        .build_transaction()
        .isolation_level(IsolationLevel::RepeatableRead)
        .read_only(true)
        .start()
        .await?;
    let value = if p.view == "dispatch" {
        crate::dispatch::read(&tx, &app.gateway).await?
    } else if p.view == "game" {
        crate::game::read(&tx, &app.gateway).await?
    } else if p.view == "goals" {
        goals(&tx, &app.gateway).await?
    } else {
        page(&tx, &p).await?
    };
    tx.commit().await?;
    Ok(Json(value))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn saved_contracts_follow_the_file_and_its_branch() {
        let board = json!({"branch":"a","club":"A","day":"2032-07-13"});
        let save = json!({"branch":"a","club":"A","day":"2032-07-12","players":[{"id":7,"end":"2038-06-30"},{"id":8}]});
        let mut p = Params {
            view: "save".into(),
            ..Params::default()
        };
        let read = |p: &Params| saved_for(&board, "A", save.clone(), p);
        assert_eq!(read(&p), save);
        assert!(saved_for(&board, "B", save.clone(), &p).is_null());
        assert!(saved_for(&board, "A", Value::Null, &p).is_null());
        let mut other = save.clone();
        other["branch"] = json!("b");
        assert!(saved_for(&board, "A", other, &p).is_null());
        p.view = "academy".into();
        assert_eq!(read(&p)["ends"]["7"], "2038-06-30");
        p.view = "player".into();
        p.id = "7".into();
        let v = read(&p);
        assert_eq!(v["player"]["end"], "2038-06-30");
        assert_eq!(v["day"], save["day"]);
        assert!(v["players"].is_null());
        p.id = "99".into();
        assert!(read(&p).is_null());
    }

    #[test]
    fn archive_awards_follow_the_saved_manager_and_date() {
        let save = json!({"branch":"a","club":"A","day":"2036-01-01","manager":{"name":"Y"}});
        let awards = json!({"branch":"a","club":"A","day":"2036-01-01","name":"Y","awards":[]});
        assert_eq!(awards_for(&save, awards.clone()), awards);
        for key in ["name", "club", "branch", "day"] {
            let mut other = awards.clone();
            other[key] = json!("other");
            assert!(awards_for(&save, other).is_null());
        }
        assert!(awards_for(&Value::Null, awards).is_null());
    }

    #[test]
    fn daily_player_only_links_matching_ids() {
        let data = json!({
            "roster":[{"id":45,"name":"X"},{"id":56,"name":"X"}],
            "feedback":[{"id":null},{"id":56},{"id":45,"status":"empty"}]
        });
        let player = player_today(&data, "45").unwrap();
        assert_eq!(player["feedback"], json!([{"id":45,"status":"empty"}]));
        assert!(player_today(&data, "X").is_none());
        assert!(player_today(&data, "88").is_none());
        assert!(player_today(&Value::Null, "45").is_none());
    }

    #[test]
    fn coach_requires_same_scope_and_limits_home() {
        let board = json!({"club":"A","branch":"b","day":"2032-03-01"});
        let mut sample = board.clone();
        sample["games"] = json!([1, 2, 3, 4, 5, 6]);
        sample["roster"] = json!([{"selection":{"level":12,"review":true}},{"selection":null}]);
        sample["feedback"] = json!([{"name":"X"}]);
        let home = coach_snapshot(&board, "A", sample.clone(), true);
        assert_eq!(home["games"], json!([2, 3, 4, 5, 6]));
        assert_eq!(home["checked"], 1);
        assert_eq!(home["flagged"], 1);
        assert!(home.get("feedback").is_none() && home.get("roster").is_none());
        assert_eq!(coach_snapshot(&board, "A", sample.clone(), false), sample);
        assert!(coach_snapshot(&board, "B", sample.clone(), false).is_null());
        assert!(coach_snapshot(&board, "A", Value::Null, false).is_null());
        for key in ["club", "day", "branch"] {
            let mut other = board.clone();
            other[key] = json!("other");
            assert!(coach_snapshot(&other, "A", sample.clone(), false).is_null());
        }
    }
}
