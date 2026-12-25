mod data;
mod dispatch;
mod game;
mod live;
mod operations;
mod report;
mod screen;

use axum::{
    Json, Router,
    body::{Body, Bytes},
    extract::{DefaultBodyLimit, State},
    http::{HeaderMap, Request, StatusCode, header},
    middleware::{self, Next},
    response::{IntoResponse, Response},
    routing::{get, post},
};
use deadpool_postgres::{Manager, Pool};
use hmac::{Hmac, Mac};
use serde::Deserialize;
use serde_json::{Value, json};
use sha2::{Digest, Sha256};
use std::{env, fs, sync::Arc, time::Duration};
use subtle::ConstantTimeEq;
use tokio_postgres::{Config, NoTls, Transaction};
use tower_http::compression::CompressionLayer;

struct App {
    owner: String,
    gateway: String,
    pool: Pool,
    index: Bytes,
    js: Bytes,
    css: Bytes,
    live: live::Viewing,
}

type Shared = Arc<App>;
#[derive(Debug)]
struct Error(StatusCode, &'static str);

impl IntoResponse for Error {
    fn into_response(self) -> Response {
        (self.0, Json(json!({"error":self.1}))).into_response()
    }
}

impl From<tokio_postgres::Error> for Error {
    fn from(e: tokio_postgres::Error) -> Self {
        eprintln!("PostgreSQL: {e}");
        Self(
            StatusCode::SERVICE_UNAVAILABLE,
            "档案暂时无法读取，请稍后重试。",
        )
    }
}
impl From<deadpool_postgres::PoolError> for Error {
    fn from(e: deadpool_postgres::PoolError) -> Self {
        eprintln!("Pool: {e}");
        Self(
            StatusCode::SERVICE_UNAVAILABLE,
            "档案暂时无法连接，请稍后重试。",
        )
    }
}

fn owner(headers: &HeaderMap, app: &App) -> bool {
    let gateway = headers
        .get("x-archive-gateway")
        .map(|v| v.as_bytes())
        .unwrap_or_default();
    bool::from(gateway.ct_eq(app.gateway.as_bytes()))
        && headers
            .get("x-authenticated-email")
            .and_then(|s| s.to_str().ok())
            .is_some_and(|s| s.trim().to_lowercase() == app.owner)
}

async fn guard(State(app): State<Shared>, req: Request<Body>, next: Next) -> Response {
    let mut r = if owner(req.headers(), &app) {
        next.run(req).await
    } else {
        StatusCode::FORBIDDEN.into_response()
    };
    let h = r.headers_mut();
    h.insert(header::CACHE_CONTROL, "private, no-store".parse().unwrap());
    h.insert(header::X_CONTENT_TYPE_OPTIONS, "nosniff".parse().unwrap());
    h.insert(header::CONTENT_SECURITY_POLICY,"default-src 'self'; media-src 'self' blob:; frame-ancestors 'none'; base-uri 'none'; form-action 'self'; object-src 'none'".parse().unwrap());
    r
}

fn revision(text: &str) -> String {
    hex::encode(Sha256::digest(text.as_bytes()))
}
fn goal_token(secret: &str, base: &str) -> String {
    let mut mac = Hmac::<Sha256>::new_from_slice(secret.as_bytes()).unwrap();
    mac.update(b"archive/goal-edit/");
    mac.update(base.as_bytes());
    hex::encode(mac.finalize().into_bytes())
}
async fn goals(db: &Transaction<'_>, secret: &str) -> Result<Value, Error> {
    let current = db
        .query_opt("SELECT value FROM meta WHERE name='career_goals'", &[])
        .await?
        .map(|r| r.get::<_, String>(0));
    let base = revision(current.as_deref().unwrap_or(""));
    let edit=db.query_opt("SELECT json_build_object('status',status,'content',content) FROM goal_edits ORDER BY id DESC LIMIT 1",&[]).await?.map(|r|r.get::<_,Value>(0));
    Ok(json!({"current":current,"edit":edit,"base":base,"csrf":goal_token(secret,&base)}))
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Edit {
    base: String,
    csrf: String,
    content: String,
}

async fn save(
    State(app): State<Shared>,
    axum::Form(input): axum::Form<Edit>,
) -> Result<Json<Value>, Error> {
    if input.base.len() != 64
        || !bool::from(
            input
                .csrf
                .as_bytes()
                .ct_eq(goal_token(&app.gateway, &input.base).as_bytes()),
        )
    {
        return Err(Error(StatusCode::FORBIDDEN, "请重新打开目标页。"));
    }
    let text = input.content.replace("\r\n", "\n").replace('\r', "\n");
    if text.trim().is_empty() || text.len() > 32768 || text.contains('\0') {
        return Err(Error(
            StatusCode::BAD_REQUEST,
            "目标不能为空，最多可保存 32 KiB 文本。",
        ));
    }
    let mut client = app.pool.get().await?;
    let tx = client.transaction().await?;
    tx.execute("SELECT pg_advisory_xact_lock(272701)", &[])
        .await?;
    let state = goals(&tx, &app.gateway).await?;
    if state["current"].is_null() || state["base"] != input.base {
        return Err(Error(
            StatusCode::CONFLICT,
            "目标已更新，请保留草稿并刷新核对。",
        ));
    }
    if state["edit"]["status"] == "pending" {
        if state["edit"]["content"] != text {
            return Err(Error(
                StatusCode::CONFLICT,
                "上一笔修改正在同步，请稍后再编辑。",
            ));
        }
    } else if state["current"] != text {
        tx.execute(
            "INSERT INTO goal_edits(base,content,status) VALUES($1,$2,'pending')",
            &[&input.base, &text],
        )
        .await?;
    }
    let answer = goals(&tx, &app.gateway).await?;
    tx.commit().await?;
    Ok(Json(answer))
}

#[tokio::main]
async fn main() {
    let var = |k: &str| env::var(k).unwrap_or_else(|_| panic!("Missing {k}"));
    let mut config = Config::new();
    let schema = env::var("ARCHIVE_SCHEMA").unwrap_or_else(|_| "public".into());
    assert!(matches!(schema.as_str(), "rehearsal" | "public"));
    config
        .host(var("PGHOST"))
        .user(var("PGUSER"))
        .password(var("PGPASSWORD"))
        .dbname(var("PGDATABASE"))
        .application_name("fm27-archive")
        .connect_timeout(Duration::from_secs(4))
        .options(format!(
            "-c search_path={schema} -c statement_timeout=10000"
        ));
    let pool = Pool::builder(Manager::new(config, NoTls))
        .max_size(6)
        .build()
        .unwrap();
    let app = Arc::new(App {
        pool,
        live: live::Viewing::new(),
        owner: var("ARCHIVE_OWNER").trim().to_lowercase(),
        gateway: var("ARCHIVE_GATEWAY_TOKEN"),
        index: fs::read("web/index.html").unwrap().into(),
        js: fs::read("web/build/main.js").unwrap().into(),
        css: fs::read("web/build/main.css").unwrap().into(),
    });
    assert!(!app.owner.is_empty() && app.gateway.len() >= 32);
    let routes = Router::new()
        .route(
            "/",
            get(|State(a): State<Shared>| async move {
                (
                    [(header::CONTENT_TYPE, "text/html; charset=utf-8")],
                    a.index.clone(),
                )
            }),
        )
        .route(
            "/main.js",
            get(|State(a): State<Shared>| async move {
                (
                    [(header::CONTENT_TYPE, "text/javascript; charset=utf-8")],
                    a.js.clone(),
                )
            }),
        )
        .route(
            "/main.css",
            get(|State(a): State<Shared>| async move {
                (
                    [(header::CONTENT_TYPE, "text/css; charset=utf-8")],
                    a.css.clone(),
                )
            }),
        )
        .route("/api", get(data::read))
        .route("/goals", post(save))
        .route("/dispatch", post(dispatch::change))
        .route("/game", post(game::change))
        .route("/live", post(live::command))
        .route("/live/{viewer}/{file}", get(live::media))
        .layer(DefaultBodyLimit::max(100 * 1024))
        .layer(CompressionLayer::new())
        .layer(middleware::from_fn_with_state(app.clone(), guard))
        .with_state(app);
    let listener = tokio::net::TcpListener::bind("0.0.0.0:8080").await.unwrap();
    axum::serve(listener, routes).await.unwrap();
}
