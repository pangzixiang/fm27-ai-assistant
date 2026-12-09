# FM27 私人生涯档案

网页入口为个人 HTTPS 站点下的 `/fm-career/`。141 上的采集器使用本机 MCP 的只读工具。赛中保存事件与阵容，赛后读取上一场比赛，按月及一月、八月末的游戏日期保存可读的阵容、合同、转会和属性快照。网页与 SQLite 在 Orange Pi 独立运行。

## Windows 采集器

在游戏用户下执行 `Install-Collector.ps1 -ConfigPath <受保护的配置文件>`。它注册登录任务 `FM27CareerArchive`，队列和游标保存在 `%LOCALAPPDATA%\FM27AiAssistant\career-archive`。每个 JSON 包先写入队列，收到对应 ID 的持久化回执后再移除。配置为 UTF-8 JSON，包含以下字段。

| 字段 | 用途 |
| --- | --- |
| `endpoint` | HTTPS 上传地址，路径为 `/fm-career-ingest` |
| `token` | 与服务器一致的专用随机上传凭据 |
| `branchPrefix` | 本生涯使用的存档分支前缀，正式归属由 Hermes 工作区再次确认 |
| `connectTo` | 可选的 curl 本地连接路由。可将 HTTPS 主机连接到 Orange Pi 的 mDNS 名称，保留原域名的 TLS 校验 |

暂停采集可执行 `Stop-ScheduledTask FM27CareerArchive`，恢复用 `Start-ScheduledTask FM27CareerArchive`。排查时查看同目录的 `collector.log`、游标和 `outbox` 数量；游戏在处理或写入期间的 Busy 会在之后重试。

## Orange Pi

- 服务文件放在 `/opt/fm27-career-archive`，数据库位于 `/var/lib/fm27-career-archive/career.sqlite`，目录归 UID/GID 10000 所有，权限 0700。备份运行中的库请用 SQLite backup API。
- `/etc/fm27-career-archive.env` 权限为 0600，含 `ARCHIVE_OWNER`（本人通行密钥账户的电子邮箱）、`ARCHIVE_TOKEN`（141 写入凭据）、`ARCHIVE_GATEWAY_TOKEN`（独立的可信反向代理凭据）。两份凭据分别生成，至少 32 个随机字符。
- 在服务文件目录执行 `docker compose up --build -d`。端口映射为 `127.0.0.1:9157`。已有 HTTPS 虚拟主机引入 `nginx.conf`，沿用 Pocket ID 登录。由 root 创建 0600 的 `/etc/nginx/snippets/fm27-career-gateway.conf`，用 `proxy_set_header X-Archive-Gateway` 设置可信代理凭据。网页同时核对代理凭据及登录邮箱。上传路径只接受带独立凭据的 POST。更新配置后通过 `nginx -t` 再 reload。
- 将本目录的 service/timer 安装到 `/etc/systemd/system`，执行 `systemctl daemon-reload` 和 `systemctl enable --now fm27-career-import.timer`。任务在私有挂载命名空间读取 Hermes 生涯工作区与 FM27 profile，导入明确的游戏工具参数、回执、故事和新赛报。用 `systemctl show fm27-career-import.service -p Result` 查最近一次状态。
- 旧赛季摘要来自工作区履历，可在数据库目录添加只含核实摘要的 `season-summaries.json`。它是对象数组，每项含 `season`、`club`、`order`、`summary` 和 `source`。个人历史、访问凭据、存档和数据库均放在仓库外。

## 统计与验收

进入游戏时读到的上一场旧赛果仅作起点。之后的赛果先记录为待核对，保存正式分支获确认后计入赛季。已观测的重赛尝试保留各自的分钟、比分与阵容。缺少比赛过程时仅展示实际读到的赛后数据。积分图从采集启用时起累积，只使用赛事与联赛相符的正式结果。

Hermes 在重要且明确决定不行动时，用现有 `story_moment` 的 `career_no_action` 标签记录决定和理由。回执按提案或请求 ID 合并，主动不行动单列。游戏工具没有给出身份或结果时显示待核实。

运行 `python3 -m unittest discover -s integrations/career-archive -v` 检查重复上传、乱序、回档、同比分重赛、分支隔离和决策归类。网页支持按任期进赛季、按比赛进球员、查看源赛报，以及按球员、状态或关键词筛选。
