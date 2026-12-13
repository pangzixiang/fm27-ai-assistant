use crate::{Error, Shared};
use axum::{Form, Json, extract::State, http::StatusCode};
use hmac::{Hmac, Mac};
use serde::Deserialize;
use serde_json::{Value, json};
use sha2::Sha256;
use subtle::ConstantTimeEq;
use tokio_postgres::Transaction;

fn token(secret: &str, revision: i64, action: &str) -> String {
    let mut mac = Hmac::<Sha256>::new_from_slice(secret.as_bytes()).unwrap();
    mac.update(format!("archive/dispatch/{revision}/{action}").as_bytes());
    hex::encode(mac.finalize().into_bytes())
}

pub async fn read(tx: &Transaction<'_>, secret: &str) -> Result<Value, Error> {
    let row = tx.query_one(
        "SELECT enabled, revision, to_json(heartbeat), coalesce(heartbeat > now()-interval '90 seconds',false) FROM dispatch_control WHERE singleton", &[]
    ).await?;
    let enabled: bool = row.get(0);
    let revision: i64 = row.get(1);
    let job = tx
        .query_opt(
            "SELECT json_build_object('id',id,'day',day,'club',club,'phase',phase,
        'reason',reason,'generation',generation,'updated',updated_at)
        FROM dispatch_jobs ORDER BY id DESC LIMIT 1",
            &[],
        )
        .await?
        .map(|r| r.get::<_, Value>(0));
    let action = if enabled {
        "pause"
    } else if job.as_ref().is_some_and(|j| j["phase"] == "blocked") {
        "recheck"
    } else {
        "resume"
    };
    let events = tx
        .query(
            "SELECT json_build_object('at',e.at,'kind',e.kind,'reason',e.reason,
        'job',e.job,'day',j.day,'generation',j.generation) FROM dispatch_events e
        LEFT JOIN dispatch_jobs j ON e.job=j.id ORDER BY e.id DESC LIMIT 24",
            &[],
        )
        .await?
        .iter()
        .map(|r| r.get::<_, Value>(0))
        .collect::<Vec<_>>();
    Ok(
        json!({"enabled":enabled,"revision":revision,"action":action,
        "csrf":token(secret,revision,action),"online":row.get::<_,bool>(3),
        "heartbeat":row.get::<_,Option<Value>>(2),"job":job,"events":events}),
    )
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Control {
    revision: i64,
    action: String,
    csrf: String,
}

pub async fn change(
    State(app): State<Shared>,
    Form(input): Form<Control>,
) -> Result<Json<Value>, Error> {
    let enable = match input.action.as_str() {
        "pause" => false,
        "resume" | "recheck" => true,
        _ => return Err(Error(StatusCode::BAD_REQUEST, "不支持此操作。")),
    };
    if !bool::from(
        input
            .csrf
            .as_bytes()
            .ct_eq(token(&app.gateway, input.revision, &input.action).as_bytes()),
    ) {
        return Err(Error(StatusCode::FORBIDDEN, "请刷新续接页面后重试。"));
    }
    let mut c = app.pool.get().await?;
    let tx = c.transaction().await?;
    let row = tx
        .query_one(
            "SELECT enabled, revision FROM dispatch_control WHERE singleton FOR UPDATE",
            &[],
        )
        .await?;
    if row.get::<_, i64>(1) != input.revision || row.get::<_, bool>(0) == enable {
        return Err(Error(StatusCode::CONFLICT, "续接状态已变化，请刷新核对。"));
    }
    if enable
        && tx
            .query_one("SELECT phase FROM game_control WHERE singleton", &[])
            .await?
            .get::<_, &str>(0)
            != "idle"
    {
        return Err(Error(
            StatusCode::CONFLICT,
            "游戏正在启动或退出，请等操作完成。",
        ));
    }
    let job = tx
        .query_opt(
            "SELECT id,phase FROM dispatch_jobs ORDER BY id DESC LIMIT 1",
            &[],
        )
        .await?
        .ok_or(Error(StatusCode::CONFLICT, "还没有可接续的存档。"))?;
    let phase = job.get::<_, &str>(1);
    if enable
        && (matches!(phase, "done" | "finished")
            || (phase == "blocked") != (input.action == "recheck"))
    {
        return Err(Error(
            StatusCode::CONFLICT,
            "该轮需先核实结果，不能重复分发。",
        ));
    }
    tx.execute(
        "UPDATE dispatch_control SET enabled=$1,revision=revision+1 WHERE singleton",
        &[&enable],
    )
    .await?;
    let reason = if input.action == "recheck" {
        "重新核对原任务，核实后才允许续接。"
    } else if enable {
        "已允许后台核对存档并续接。"
    } else {
        "已暂停发放新回合，正在执行的回合会正常收尾。"
    };
    tx.execute(
        "INSERT INTO dispatch_events(job,kind,reason) VALUES($1,$2,$3)",
        &[&job.get::<_, i64>(0), &input.action, &reason],
    )
    .await?;
    let answer = read(&tx, &app.gateway).await?;
    tx.commit().await?;
    Ok(Json(answer))
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn authorization_is_scoped_to_action_revision_and_service() {
        let key = token("secret", 1, "pause");
        assert_ne!(key, token("secret", 1, "resume"));
        assert_ne!(key, token("secret", 2, "pause"));
        assert_ne!(key, crate::goal_token("secret", "1/pause"));
    }
}
