# FM27 私人生涯档案

网页入口为个人 HTTPS 站点下的 `/fm-career/`。Orange Pi 上的采集容器通过局域网轮询游戏机已有的 MCP。赛中读取事件和阵容，赛后读取最近一场赛果，按月及一月、八月末的游戏日期记录阵容、合同、转会和球员属性。Hermes 的操作与决策从 Orange Pi 本地导入。

## 采集服务

在 Orange Pi 建立权限 0600 的 `/etc/fm27-career-pull.env`，设置 `FM27_MCP_URL=http://shawn:5728/mcp` 和正式生涯的 `FM27_BRANCH_PREFIX`。采集容器使用与 Hermes 相同的局域网 DNS 解析游戏机主机名。游戏机只需运行原有 FM27 助手。

每次成功采样将新记录和续读游标一起提交到 SQLite。游戏退出、网络中断或 MCP 忙时会重试。比赛日志只包含实际读到的信息，停机时间超过游戏事件缓存时可能缺少过程数据。运行 `docker compose logs collector` 查看连接状态，`docker compose run --rm --no-deps collector python collector.py --probe` 验证游戏状态回读。单独停止或恢复采集用 `docker compose stop collector` 和 `docker compose start collector`。

## Orange Pi

- 服务文件放在 `/opt/fm27-career-archive`，数据库位于 `/var/lib/fm27-career-archive/career.sqlite`，目录归 UID/GID 10000 所有，权限 0700。备份运行中的库请用 SQLite backup API。
- 容器根文件系统只读。镜像设置 `SQLITE_TMPDIR=/data`，大批记录排序时 SQLite 可在已有的私有挂载内创建临时文件。更换挂载点时同步更新该变量。若小页面可用、大页面返回 502 并报 `SQLITE_IOERR_GETTEMPPATH`，检查该目录的写权限和可用空间。
- `/etc/fm27-career-archive.env` 权限为 0600，含 `ARCHIVE_OWNER`（本人通行密钥账户的电子邮箱）、`ARCHIVE_GATEWAY_TOKEN`（独立的可信反向代理凭据）。代理凭据至少 32 个随机字符。
- 在服务文件目录执行 `docker compose up --build -d`。端口映射为 `127.0.0.1:9157`。已有 HTTPS 虚拟主机引入 `nginx.conf`，沿用 Pocket ID 登录。由 root 创建 0600 的 `/etc/nginx/snippets/fm27-career-gateway.conf`，用 `proxy_set_header X-Archive-Gateway` 设置可信代理凭据。网页同时核对代理凭据及登录邮箱。旧上传地址返回 410。更新配置后通过 `nginx -t` 再 reload。
- 将本目录的 service/timer 安装到 `/etc/systemd/system`，执行 `systemctl daemon-reload` 和 `systemctl enable --now fm27-career-import.timer`。任务在私有挂载命名空间读取 Hermes 生涯工作区与 FM27 profile，导入明确的游戏工具参数、回执、故事和新赛报。用 `systemctl show fm27-career-import.service -p Result` 查最近一次状态。
- 旧赛季摘要来自工作区履历，可在数据库目录添加只含核实摘要的 `season-summaries.json`。它是对象数组，每项含 `season`、`club`、`order`、`summary` 和 `source`。个人历史、访问凭据、存档和数据库均放在仓库外。

## 董事会与帅位

主导航「董事会与帅位」默认显示当前执教球队。赛季页可查看该队在对应赛季的记录。采集器在比赛外读取 `get_club_management(section="confidence")`，按游戏日期归档，并在同日定期复查；页面标出最新快照的游戏日期，以及已观测到的董事会、帅位和球迷评价变化。

## 玩家目标

主导航「目标」读取 Hermes 生涯工作区的 `GOALS.md`。本人登录后可编辑并保存。网页将带有原版本指纹的修改写入 SQLite，导入服务在下一轮（通常约 15 秒）核对文件版本并替换。Hermes 在下次生涯续接时按项目约定读取该文件。来源已变化时保留网页草稿并提示合并。部署时更新 `fm27-career-import.service`、网页和 Nginx 的专用 POST 路径。

## 联赛积分榜

从主导航「积分榜」查看当前任期，或从赛季页进入历史快照。采集器按 MCP 工具声明选择全榜读取；旧接口保留本队排名，并单列已归档联赛比赛所得积分。同一游戏日其他球队完赛后，榜单变化也会入库。

## 统计与验收

进入游戏时读到的上一场旧赛果仅作起点。之后的赛果先记录为待核对，保存正式分支获确认后计入赛季。已观测的重赛尝试保留各自的分钟、比分与阵容。缺少比赛过程时仅展示实际读到的赛后数据。积分图从采集启用时起累积，只使用赛事与联赛相符的正式结果。

Hermes 在重要且明确决定不行动时，用现有 `story_moment` 的 `career_no_action` 标签记录决定和理由。回执按提案或请求 ID 合并，主动不行动单列。游戏工具没有给出身份或结果时显示待核实。

运行 `python3 -m unittest discover -s integrations/career-archive -v` 检查重复记录、乱序、回档、同比分重赛、分支隔离和决策归类。网页支持按任期进赛季、按比赛进球员、查看源赛报，以及按球员、状态或关键词筛选。

## 战术板

「战术」从当前 Hermes 生涯快照显示已记录的战术槽、两阶段阵型和下场计划。球场圆点表示阵型各线人数；双前锋试阵是独立标注的示例。最近五场正式比赛按同一次比赛采样比较有效槽号，显示首次读到新槽的分钟，并可进入比赛详情查看战术与心态时间线。

「球员」按阵型展示十一席的两阶段职责、可行人选、共用替补及单人缺阵模拟；「转会」按同一缺口对照队内方案和外部目标。两页读取当前生涯的 `reports/recruitment/<分支>/<游戏日期>.json`。由 `fm27-squad-planning` 生成，导入服务选取本分支不晚于当前日期的有效报告；已结档且有上一任期身份时展示明确标注的历史评估。

董事会页同时显示该队该赛季的目标原文、游戏日期和来源。采集到的聘任函在游戏确认入职对应球队后归档，保留可行动目标、信息目标及五年计划。已读取的董事会愿景条目也可更新该页。换队时，导入器补查工作区登记新任期前已经收到的游戏回执，恢复正式保存凭据与操作记录。
