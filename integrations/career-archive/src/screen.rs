//! The display has no access to save, power or automation controls.
use crate::{Error, game::Command};
use axum::http::StatusCode;
use serde_json::{Value, json};
use subtle::ConstantTimeEq;
use tokio_postgres::Transaction;

const SETTINGS: [&str; 5] = ["screen-0", "screen-1", "screen-3", "screen-5", "screen-10"];

fn summarize(state: &str) -> &'static str {
    match state {
        "normal" => "normal",
        "black0" | "black1" | "black3" | "black5" | "black10" => "black",
        "other0" | "other1" | "other3" | "other5" | "other10" => "background",
        "waiting1" | "waiting3" | "waiting5" | "waiting10" => "waiting",
        _ => "unknown",
    }
}

pub async fn read(
    tx: &Transaction<'_>,
    secret: &str,
    game_revision: i64,
    instance: &str,
    available: bool,
) -> Result<Value, Error> {
    let row = tx
        .query_one(
            "SELECT minutes,revision,action,
          CASE WHEN instance=$1 AND seen_at>now()-interval '18 seconds' THEN state END,
          coalesce(instance=$1 AND seen_at>now()-interval '5 seconds',false),
          CASE WHEN requested_at>now()-interval '25 seconds' OR seen_at>now()-interval '18 seconds'
               THEN reason ELSE '' END
        FROM screen_control WHERE singleton",
            &[&instance],
        )
        .await?;
    let revision: i64 = row.get(1);
    let pending: Option<&str> = row.get(2);
    let state = if available {
        summarize(row.get::<_, Option<&str>>(3).unwrap_or(""))
    } else {
        "unknown"
    };
    if available && pending.is_none() && !row.get::<_, bool>(4) {
        tx.execute("SELECT pg_notify('fm27_screen','status')", &[])
            .await?;
    }
    let mut tokens = json!({});
    if pending.is_none() {
        for action in SETTINGS {
            tokens[action] = json!(super::game::token(secret, revision, 0, "settings", action));
        }
        let button = match state {
            "normal" | "waiting" => Some("screen-black"),
            "black" => Some("screen-wake"),
            _ => None,
        };
        if let Some(action) = button {
            tokens[action] = json!(super::game::token(
                secret,
                revision,
                game_revision,
                instance,
                action
            ));
        }
    }
    Ok(
        json!({"minutes":row.get::<_,i32>(0),"revision":revision,"pending":pending,
        "status":state,"tokens":tokens,"reason":row.get::<_,&str>(5)}),
    )
}

pub async fn change(tx: &Transaction<'_>, form: &Command, current: &Value) -> Result<(), Error> {
    let action = form.action.as_str();
    if !SETTINGS.contains(&action) && !matches!(action, "screen-black" | "screen-wake") {
        return Err(Error(StatusCode::BAD_REQUEST, "不支持此操作。"));
    }
    let Some(token) = current["tokens"][action]
        .as_str()
        .filter(|_| current["revision"] == form.revision)
    else {
        return Err(Error(StatusCode::CONFLICT, "屏幕状态已变化，请刷新核对。"));
    };
    if !bool::from(form.csrf.as_bytes().ct_eq(token.as_bytes())) {
        return Err(Error(StatusCode::FORBIDDEN, "操作已过期，请刷新后重试。"));
    }
    if SETTINGS.contains(&action) {
        let minutes = action[7..].parse::<i32>().unwrap();
        tx.execute(
            "UPDATE screen_control SET minutes=$1,revision=revision+1,renewed_at=NULL,
                    reason='' WHERE singleton",
            &[&minutes],
        )
        .await?;
    } else {
        tx.execute("UPDATE screen_control SET action=$1,target=(SELECT instance FROM game_control WHERE singleton),
                    revision=revision+1,requested_at=now(),reason='' WHERE singleton", &[&&action[7..]]).await?;
    }
    tx.execute("SELECT pg_notify('fm27_screen','command')", &[])
        .await?;
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn only_verified_receipts_produce_controls() {
        for state in ["", "changed", "unknown", "waiting0", "black11"] {
            assert_eq!(summarize(state), "unknown");
        }
        assert_eq!(summarize("black0"), "black");
        assert_eq!(summarize("waiting3"), "waiting");
        assert_eq!(summarize("other10"), "background");
    }
}
