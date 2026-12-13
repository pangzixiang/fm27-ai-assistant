//! Only the owner may request a transition. The desktop can only claim an existing offer.
use crate::{Error, Shared};
use axum::{
    Form, Json,
    extract::State,
    http::{HeaderMap, StatusCode},
};
use hmac::{Hmac, Mac};
use serde::Deserialize;
use serde_json::{Value, json};
use sha2::Sha256;
use subtle::ConstantTimeEq;
use tokio_postgres::Transaction;

fn token(secret: &str, revision: i64, dispatch: i64, instance: &str, action: &str) -> String {
    let mut mac = Hmac::<Sha256>::new_from_slice(secret.as_bytes()).unwrap();
    mac.update(format!("archive/game/{revision}/{dispatch}/{instance}/{action}").as_bytes());
    hex::encode(mac.finalize().into_bytes())
}

pub async fn read(tx: &Transaction<'_>, secret: &str) -> Result<Value, Error> {
    let row = tx
        .query_one(
            "SELECT g.revision, g.instance, g.action,
                CASE WHEN g.phase<>'idle' OR g.changed_at>now()-interval '2 minutes'
                     THEN g.reason ELSE '' END,
                d.revision, d.enabled,
                coalesce(g.seen_at > now()-interval '18 seconds',false),
                coalesce(d.heartbeat > now()-interval '90 seconds',false),
                (SELECT phase FROM dispatch_jobs ORDER BY id DESC LIMIT 1)
         FROM game_control g CROSS JOIN dispatch_control d WHERE g.singleton AND d.singleton",
            &[],
        )
        .await?;
    let revision = row.get::<_, i64>(0);
    let instance: &str = row.get(1);
    let pending: Option<&str> = row.get(2);
    let enabled: bool = row.get(5);
    let online: bool = row.get(6);
    let phase: Option<&str> = row.get(8);
    let running = instance != "off";
    let action = if running { "exit" } else { "start" };
    let block = if !online {
        "游戏机未连接，请检查电脑是否开机并登录 Windows。"
    } else if instance == "busy" {
        "未找到唯一的 FM27 窗口，请在游戏机上检查。"
    } else if !row.get::<_, bool>(7) {
        "后台服务暂时离线。"
    } else if enabled {
        "请先暂停自动续接。"
    } else if matches!(phase, Some("sending" | "running")) {
        "请等当前回合结束并存档。"
    } else if phase.is_none() {
        "还没有绑定正式存档。"
    } else {
        ""
    };
    let csrf = (block.is_empty() && pending.is_none())
        .then(|| token(secret, revision, row.get(4), instance, action));
    Ok(
        json!({"revision":revision,"online":online,"running":running,"pending":pending,
        "reason":row.get::<_,&str>(3),"block":block,"paused":!enabled,"action":action,"csrf":csrf}),
    )
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Command {
    revision: i64,
    action: String,
    csrf: String,
}

pub async fn change(
    State(app): State<Shared>,
    Form(form): Form<Command>,
) -> Result<Json<Value>, Error> {
    let reason = match form.action.as_str() {
        "start" => "正在核对启动条件…",
        "exit" => "正在核对当前存档和游戏状态…",
        _ => return Err(Error(StatusCode::BAD_REQUEST, "不支持此操作。")),
    };
    let mut conn = app.pool.get().await?;
    let tx = conn.transaction().await?;
    // Same lock order as the dispatcher and resume button.
    tx.query_one(
        "SELECT singleton FROM dispatch_control WHERE singleton FOR UPDATE",
        &[],
    )
    .await?;
    tx.query_one(
        "SELECT singleton FROM game_control WHERE singleton FOR UPDATE",
        &[],
    )
    .await?;
    let current = read(&tx, &app.gateway).await?;
    if current["revision"] != form.revision
        || current["action"] != form.action
        || current["csrf"].is_null()
    {
        return Err(Error(
            StatusCode::CONFLICT,
            "游戏或续接状态已变化，请刷新核对。",
        ));
    }
    if !bool::from(
        form.csrf
            .as_bytes()
            .ct_eq(current["csrf"].as_str().unwrap().as_bytes()),
    ) {
        return Err(Error(StatusCode::FORBIDDEN, "操作已过期，请刷新后重试。"));
    }
    tx.execute(
        "UPDATE game_control SET revision=revision+1,target=instance,action=$1,phase='queued',
                changed_at=now(),reason=$2 WHERE singleton",
        &[&form.action, &reason],
    )
    .await?;
    let answer = read(&tx, &app.gateway).await?;
    tx.commit().await?;
    Ok(Json(answer))
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Pulse {
    instance: String,
}

fn valid_instance(s: &str) -> bool {
    matches!(s, "off" | "busy")
        || (s.len() <= 32
            && s.split_once('-').is_some_and(|(pid, ticks)| {
                pid.parse::<u32>().is_ok_and(|n| n > 0) && ticks.parse::<u64>().is_ok_and(|n| n > 0)
            }))
}

pub async fn pulse(
    State(app): State<Shared>,
    headers: HeaderMap,
    Json(pulse): Json<Pulse>,
) -> Result<Json<Value>, Error> {
    let auth = headers
        .get("authorization")
        .map(|v| v.as_bytes())
        .unwrap_or_default();
    if app.desktop.len() < 32
        || !bool::from(auth.ct_eq(format!("Bearer {}", app.desktop).as_bytes()))
    {
        return Err(Error(StatusCode::FORBIDDEN, "拒绝访问。"));
    }
    let instance = &pulse.instance;
    if !valid_instance(instance) {
        return Err(Error(StatusCode::BAD_REQUEST, "游戏状态无效。"));
    }
    let mut conn = app.pool.get().await?;
    let tx = conn.transaction().await?;
    // A new PID or a changed Windows session invalidates stale buttons.
    tx.execute(
        "UPDATE game_control SET seen_at=now(),instance=$1,
        revision=revision+CASE WHEN instance<>$1 AND phase='idle' THEN 1 ELSE 0 END,
        reason=CASE WHEN instance<>$1 AND phase='idle' THEN '' ELSE reason END
        WHERE singleton",
        &[instance],
    )
    .await?;
    let offer = tx.query_opt(
        "UPDATE game_control SET phase='sent',changed_at=now()
         WHERE singleton AND phase='offered' AND target=$1 AND changed_at>now()-interval '12 seconds'
         AND NOT EXISTS(SELECT 1 FROM dispatch_control WHERE enabled) RETURNING action",
        &[instance]).await?;
    tx.commit().await?;
    Ok(Json(
        json!({"action":offer.map(|r|r.get::<_,String>(0)), "target":instance}),
    ))
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn binds_both_revisions_process_and_intent() {
        let original = token("s", 2, 4, "1-2", "exit");
        for t in [
            token("s", 2, 4, "1-2", "start"),
            token("s", 2, 4, "1-3", "exit"),
            token("s", 3, 4, "1-2", "exit"),
            token("s", 2, 5, "1-2", "exit"),
        ] {
            assert_ne!(original, t);
        }
        assert!(valid_instance("123-639327627414381096"));
        assert!(!valid_instance("1-2-3"));
        assert!(!valid_instance("fm.exe"));
    }
}
