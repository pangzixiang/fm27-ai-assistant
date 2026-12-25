//! The private archive owns one short-lived, read-only viewer. No publishing or
//! desktop credentials are sent to a browser. Paths change with every view.
use crate::{Error, Shared, game};
use axum::{
    Form, Json,
    extract::{Path, State},
    http::{StatusCode, Uri, header},
    response::{IntoResponse, Response},
};
use reqwest::{Client, redirect::Policy};
use serde::Deserialize;
use serde_json::json;
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};
use subtle::ConstantTimeEq;
use tokio::{
    io::{AsyncReadExt, AsyncWriteExt},
    net::UnixStream,
    sync::Mutex,
    time::timeout,
};

const SOCKET: &str = "/run/fm27-live/control.sock";
const BAD: Error = Error(StatusCode::BAD_REQUEST, "观看请求无效。");
const STALE: Error = Error(StatusCode::CONFLICT, "画面已停止，请重新观看。");
const OFFLINE: Error = Error(StatusCode::BAD_GATEWAY, "无法连接画面服务。");
const BUSY: Error = Error(StatusCode::CONFLICT, "已有页面正在观看，请先关闭该画面。");

pub fn enabled() -> bool {
    std::env::var("FM27_LIVE").as_deref() == Ok("1")
}

pub struct Viewing {
    session: Mutex<Option<Session>>,
    http: Client,
}

struct Session {
    viewer: String,
    instance: String,
    until: Instant,
    relay: UnixStream,
}

impl Viewing {
    pub fn new() -> Self {
        Self {
            session: Mutex::new(None),
            http: Client::builder()
                .no_proxy()
                .redirect(Policy::none())
                .connect_timeout(Duration::from_secs(2))
                .timeout(Duration::from_secs(12))
                .build()
                .expect("media client"),
        }
    }

    async fn permits(&self, viewer: &str) -> bool {
        self.session
            .lock()
            .await
            .as_ref()
            .is_some_and(|s| s.viewer == viewer && s.until > Instant::now())
    }
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Command {
    action: String,
    viewer: String,
    instance: String,
    revision: i64,
    csrf: String,
    #[serde(default)]
    offer: String,
    #[serde(default)]
    cause: String,
}

fn valid_id(v: &str) -> bool {
    v.len() == 32
        && v.bytes()
            .all(|b| b.is_ascii_digit() || (b'a'..=b'f').contains(&b))
}

fn is_profile(action: &str) -> bool {
    matches!(action, "hd" | "low" | "full" | "smooth")
}

fn validate(cmd: &Command, key: &str) -> Result<(), Error> {
    if !valid_id(&cmd.viewer)
        || !cmd.instance.split_once('-').is_some_and(|(pid, start)| {
            [pid, start].iter().all(|n| {
                n.len() <= 19
                    && !n.starts_with('0')
                    && n.parse::<u64>().is_ok()
                    && n.bytes().all(|b| b.is_ascii_digit())
            }) && pid.len() <= 10
        })
        || !(is_profile(&cmd.action) || matches!(cmd.action.as_str(), "keep" | "stop" | "offer"))
        || (cmd.action == "offer") == cmd.offer.is_empty()
        || (!cmd.cause.is_empty()
            && (cmd.action != "stop"
                || !matches!(
                    cmd.cause.as_str(),
                    "rtc-wait"
                        | "rtc-stall"
                        | "rtc-failed"
                        | "hls-wait"
                        | "hls-stall"
                        | "hls-manifest"
                        | "hls-error"
                        | "lease"
                        | "network"
                        | "slow"
                        | "media-error"
                        | "source"
                )))
        || cmd.offer.len() > 32768
    {
        return Err(BAD);
    }
    let expected = game::token(key, cmd.revision, 0, &cmd.instance, "live");
    if !bool::from(cmd.csrf.as_bytes().ct_eq(expected.as_bytes())) {
        return Err(Error(StatusCode::FORBIDDEN, "游戏已切换，请刷新后重试。"));
    }
    Ok(())
}

async fn relay() -> Result<UnixStream, Error> {
    let mut socket = UnixStream::connect("/run/fm27-live/media.sock")
        .await
        .map_err(|_| OFFLINE)?;
    if socket.read_u8().await.map_err(|_| OFFLINE)? != b'1' {
        return Err(OFFLINE);
    }
    Ok(socket)
}

async fn control(cmd: &Command, action: &str) -> Result<String, Error> {
    // Only the process-bound, typed request reaches the socket. A renewal
    // cannot start capture; the helper also expires independently on Windows.
    let expires = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map_err(|_| OFFLINE)?
        .as_secs()
        + 20;
    let line = format!("{} {} {} {expires}\n", action, cmd.instance, cmd.viewer);
    let mut reply = String::new();
    let mut stream = UnixStream::connect(SOCKET).await.map_err(|_| OFFLINE)?;
    stream
        .write_all(line.as_bytes())
        .await
        .map_err(|_| OFFLINE)?;
    stream
        .take(48)
        .read_to_string(&mut reply)
        .await
        .map_err(|_| OFFLINE)?;
    Ok(reply.trim().to_owned())
}

fn require_window(state: &str) -> Result<(), Error> {
    let message = match state {
        "ok" => return Ok(()),
        "locked" => {
            "Windows 已锁定。请在游戏机上解锁，切回 FM27 后再点「开始观看」。OLED 黑屏保护可以保留。"
        }
        "desktop" => "暂时无法访问游戏机桌面。请检查登录状态或系统提示，回到 FM27 后再试。",
        "minimized" => "FM27 已最小化。请在游戏机上还原游戏窗口后再试。",
        "background" => "FM27 在后台。请在游戏机上切回游戏窗口，黑屏保护可以保留。",
        "unavailable" => "暂时找不到 FM27 窗口，请等游戏加载完成后再试。",
        "gone" => return Err(STALE),
        _ => return Err(OFFLINE),
    };
    eprintln!("live preflight: {state}");
    Err(Error(StatusCode::CONFLICT, message))
}

pub async fn command(
    State(app): State<Shared>,
    Form(cmd): Form<Command>,
) -> Result<Response, Error> {
    if !enabled() {
        return Err(OFFLINE);
    }
    validate(&cmd, &app.gateway)?;
    let live = &app.live;
    let action = cmd.action.as_str();
    if action == "offer" {
        if !live.permits(&cmd.viewer).await {
            return Err(STALE);
        }
        let url = format!("http://live:8889/fm_{}/whep", cmd.viewer);
        let res = live
            .http
            .post(url)
            .header(header::CONTENT_TYPE, "application/sdp")
            .body(cmd.offer)
            .send()
            .await
            .map_err(|_| OFFLINE)?;
        if res.status() != StatusCode::CREATED {
            return Err(OFFLINE);
        }
        let answer = res.text().await.map_err(|_| OFFLINE)?;
        return Ok(Json(json!({"answer":answer})).into_response());
    }
    // Dropping the socket stops the specific relay container, including on
    // web shutdown. Both machines have their own heartbeat timeout.
    let mut active = live.session.lock().await;
    let start = is_profile(action);
    let until = || Instant::now() + Duration::from_secs(20);
    let mut session = if start {
        if active.as_ref().is_some_and(|s| s.until > Instant::now()) {
            return Err(BUSY);
        }
        *active = None;
        let ok = app.pool.get().await?.query_opt(
            "SELECT singleton FROM game_control WHERE singleton AND phase='idle'
             AND revision=$1 AND instance=$2 AND action IS NULL AND seen_at>now()-interval '60 seconds'",
            &[&cmd.revision,&cmd.instance],
        ).await?;
        if ok.is_none() {
            return Err(STALE);
        }
        // Never bring up the relay solely on a cached game status.
        let state = timeout(Duration::from_secs(6), control(&cmd, "check"))
            .await
            .map_err(|_| OFFLINE)??;
        require_window(&state)?;
        Session {
            viewer: cmd.viewer.clone(),
            instance: cmd.instance.clone(),
            until: until(),
            relay: timeout(Duration::from_secs(7), relay())
                .await
                .map_err(|_| OFFLINE)??,
        }
    } else {
        if !active
            .as_ref()
            .is_some_and(|s| s.viewer == cmd.viewer && s.instance == cmd.instance)
        {
            return Err(STALE);
        }
        // Only a validated viewer can report one of the fixed reason codes.
        // No session token, request body, SDP, account or game data goes to logs.
        if !cmd.cause.is_empty() {
            eprintln!("live playback: {}", cmd.cause);
        }
        active.take().ok_or(STALE)?
    };
    let reply = timeout(Duration::from_secs(16), control(&cmd, action))
        .await
        .map_err(|_| OFFLINE)??;
    match reply.as_str() {
        "ok" if action != "stop" => {
            session.relay.write_all(b"+").await.map_err(|_| OFFLINE)?;
            session.until = until();
            *active = Some(session);
        }
        "no-frames" if start => {
            // No lease was issued. A fresh attempt must pass the same window,
            // process and session checks even when the game resumes rendering.
            eprintln!("live playback: no initial frames");
            return Ok((
                StatusCode::GATEWAY_TIMEOUT,
                Json(json!({"code":"no-frames","error":"等待游戏画面超时。"})),
            )
                .into_response());
        }
        "busy" => return Err(BUSY),
        "gone" if action != "stop" => {
            eprintln!("live playback: capture ended");
            return Err(STALE);
        }
        "gone" | "ok" => (),
        "unavailable" => {
            return Err(Error(
                StatusCode::CONFLICT,
                "请确认 Windows 已唤醒、FM27 在前台。黑屏保护可以保持开启。",
            ));
        }
        _ => return Err(OFFLINE),
    }
    Ok(Json(json!({"ok":true})).into_response())
}

// Only the fixed playback path is reachable, with no caller-selected host,
// upstream credentials, cookies, redirects, arbitrary JS or publisher endpoint.
fn media_type(file: &str) -> Option<&'static str> {
    if file == "hls.min.js" {
        return Some("text/javascript");
    }
    let (stem, suffix) = file.rsplit_once('.')?;
    if stem.is_empty()
        || stem.len() > 96
        || !stem
            .bytes()
            .all(|b| b.is_ascii_alphanumeric() || b == b'_' || b == b'-')
    {
        return None;
    }
    match suffix {
        "m3u8" => Some("application/vnd.apple.mpegurl"),
        "mp4" => Some("video/mp4"),
        _ => None,
    }
}

pub async fn media(
    State(app): State<Shared>,
    Path((viewer, file)): Path<(String, String)>,
    uri: Uri,
) -> Result<Response, Error> {
    let mime = media_type(&file).ok_or(BAD)?;
    if !valid_id(&viewer) || !app.live.permits(&viewer).await {
        return Err(STALE);
    }
    // MediaMTX uses query sessions when cookies are unavailable. Never forward
    // the site's own session to the media service.
    let query = if file == "index.m3u8" {
        "cookieCheck=1"
    } else {
        uri.query().unwrap_or("")
    };
    if query.len() > 512
        || !query
            .bytes()
            .all(|c| c.is_ascii_alphanumeric() || b"=&_-.".contains(&c))
    {
        return Err(BAD);
    }
    let url = format!("http://live:8888/fm_{viewer}/{file}?{query}");
    let res = app.live.http.get(url).send().await.map_err(|_| OFFLINE)?;
    if !res.status().is_success() {
        return Ok(res.status().into_response());
    }
    let body = res.bytes().await.map_err(|_| OFFLINE)?;
    if !app.live.permits(&viewer).await {
        return Err(STALE);
    }
    Ok(([(header::CONTENT_TYPE, mime)], body).into_response())
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn viewing_is_bound_to_process_and_purpose() {
        let mut c = Command {
            action: "hd".into(),
            viewer: "ca".repeat(16),
            instance: "312-47".into(),
            revision: 9,
            csrf: game::token("key", 9, 0, "312-47", "live"),
            offer: String::new(),
            cause: String::new(),
        };
        assert!(validate(&c, "key").is_ok());
        for profile in ["low", "hd", "full", "smooth"] {
            c.action = profile.into();
            assert!(is_profile(profile));
            assert!(validate(&c, "key").is_ok());
        }
        for other in ["check", "stop", "keep", "offer", "smooth 120"] {
            assert!(!is_profile(other));
        }
        c.cause = "hls-manifest".into();
        assert!(validate(&c, "key").is_err());
        c.action = "stop".into();
        assert!(validate(&c, "key").is_ok());
        c.cause = "not-a-code\n".into();
        assert!(validate(&c, "key").is_err());
        c.cause.clear();
        c.action = "exit".into();
        assert!(validate(&c, "key").is_err());
        c.action = "keep".into();
        c.csrf = game::token("key", 9, 0, "312-47", "exit");
        assert!(validate(&c, "key").is_err());
        c.csrf = game::token("key", 9, 0, "312-48", "live");
        assert!(validate(&c, "key").is_err());
        c.instance = "312-48".into();
        c.viewer = "a".repeat(31) + "\n";
        assert!(validate(&c, "key").is_err());
    }
    #[test]
    fn only_confirmed_locks_request_an_unlock() {
        assert!(require_window("ok").is_ok());
        for reason in [
            "locked",
            "desktop",
            "minimized",
            "background",
            "unavailable",
            "gone",
            "error",
        ] {
            let err = require_window(reason).unwrap_err();
            assert_eq!(err.1.contains("已锁定"), reason == "locked");
            assert_eq!(err.0.is_server_error(), reason == "error");
        }
    }

    #[test]
    fn fixed_playback_paths() {
        for f in [
            "index.m3u8",
            "video1_stream.m3u8",
            "d8fbc9e81aa0_video1_part30.mp4",
            "hls.min.js",
        ] {
            assert!(media_type(f).is_some());
        }
        for f in [
            "../index.m3u8",
            "admin/abc.mp4",
            "x.js",
            "whip",
            "whep",
            ".mp4",
            "file.mp4?x",
            "//host/a.mp4",
        ] {
            assert!(media_type(f).is_none());
        }
    }
}
