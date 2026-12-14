# FM27 私人生涯档案

网页入口为个人 HTTPS 站点下的 `/fm-career/`。Orange Pi 上的采集容器通过局域网轮询游戏机已有的 MCP。赛中读取事件和阵容，赛后读取最近一场赛果，按月及一月、八月末的游戏日期记录阵容、合同、转会和球员属性。Hermes 的操作与决策从 Orange Pi 本地导入。

v2.3.0 的采集器根据 `tools/list` 选择被动查询和增量事件分页。可能打开页面的查询使用 `allow_navigation=false`，旧版接口缺少该参数时跳过有风险的读取。前台没有打开董事会或报价页面时，相关快照可能暂缺，采集器稍后重试。遇到 `squadTruncated` 或分页成员变化时，保留前一次完整名单。

## 采集服务

在 Orange Pi 建立权限 0600 的 `/etc/fm27-career-pull.env`，设置 `FM27_MCP_URL=http://shawn:5728/mcp` 和正式生涯的 `FM27_BRANCH_PREFIX`。采集容器使用与 Hermes 相同的局域网 DNS 解析游戏机主机名。采集只依赖 FM27 助手。游戏外控制另见[部署游戏控制](#部署游戏控制)。

每次成功采样将新记录和续读游标一起提交到 PostgreSQL。游戏退出、网络中断或 MCP 忙时会重试。比赛日志只包含实际读到的信息，停机时间超过游戏事件缓存时可能缺少过程数据。运行 `docker compose logs collector` 查看连接状态，`docker compose run --rm --no-deps collector python collector.py --probe` 验证游戏状态回读。单独停止或恢复采集用 `docker compose stop collector` 和 `docker compose start collector`。

## 青训中心与董事会

登录后进入 `?view=academy`。总览、未来之星、培养计划、成长曲线、外租中心、导师小组、青训新生、接班计划、合同保护、教练与设施、董事会要求及培养成效共用 `academy_analysis`。分支、球队和游戏日必须与当前项目匹配。网页、项目的 `ACADEMY.json`、简报 `ACADEMY.md` 和生涯技能 `scripts/academy.py` 共用同一份分析。明细显示采样日，不能把上一轮数据当作现场。未经授权的请求不返回数据。

配套插件自 2.2.29 提供 `offset`、`nextOffset`、`hasMore` 和 `rosterKey`。一队、青年队和预备队分别读到末页，拒绝换页时名单变动、编号重复或总数不符。安全的日常阶段分次采青年、预备队、外租提醒、董事会愿景，按月查导师和职员，穿插球员详情。详情按编号核对，重试仍失败保留缺项。场上阵容出现短暂的零时钟时，仅在前后时间连贯，且零时钟与前一帧球员编号、比分、射门、xG 和红牌记录一致时跳过异常点。

跟踪范围包括梯队、外租和一队 21 岁及以下球员。年龄与青训身份分开，名单新增需核实是否新生。观察等级按游戏潜力评价，加年龄、首发、位置需要、意志力和成长信号各 3 分，最多加 9 分。170、150、130 是观察线，缺少评价待核。联赛分钟是本季一队可确认的采样下限，不能推断梯队出场。合同余 180 天内优先核实。设施申请不表示等级，报价不计收入。

用生涯技能的 [董事会与青训执教](../../skills/fm27-career-project/references/academy.md) 查证。采用选择后按编号登记，30 个游戏日复查同一指标，属性、位置、外租允许额外 14 日补测。同队外租计数回退、缺少本人反馈或观测不足不计为有效改善。聚合同路径同指标，按不同球员数提示样本不足。每项结果提供证据给 Hermes 决定下一步。登记不改变游戏。只读同分支、球队、截止日期及最近回档后的记录，保留已完成比较，原始记录在项目 `state/academy-*.json`。

`board_expectations.py` 从聘任函、愿景、最新董事会分项和积分榜形成两份简报与页面共用的检查项。保留来源和原文，区分文化目标、当前进度、历史条款和总体满意度。空愿景需核实，不推断完成。玩家目标及授权仍由 GOALS 和玩家指令管理。切换正式版时先同步导入服务模块，更新两个容器及生涯技能，检查导入服务和网页、项目两份快照一致。

## 执教简报

导入完成后 `coaching.py` 为已绑定的生涯工作区生成 `COACHING.md`。只在项目状态没变时原子更新带生成标记的文件。保留同名手写文件。简报按 STATE 的分支、球队与日期选择正式联赛赛果，沿用档案 7 月换季的口径。用原生比赛名与比分核对主客方向，展示本季、主客场与最近五场。统计包括不同强度对手、不同阵容和可能的少打多场次。分段数据只取同次比赛实际采样点，舍去未满观察区间的尾段。归因仍需复核事件和人员。

日常空闲时按游戏日分四轮只读采集训练、名单、当前战术和对手情报，每轮只加一次读取，遇日期、阶段或分支变化舍弃。比赛结果变化后重新采样。与同分支近八周球员档案及阵容审阅中的位置熟练度交叉比较。位置低于 15/20 只作复查提示，列出未选入十一人与需要调位的候选。档案可能早于当天，选人和任何改动前须用 MCP 重查。

导入器只解析 Hermes 已读的特定中文训练反馈模板。首次最多回看当前游标前 15000 条消息编号，之后增量处理。使用同会话已核实的球队、日期和分支，保存邮件编号、原因分类和姓名，不存投诉正文。近八周按邮件编号去重并区分不同训练项。混合正文、同名和当前计划缺失时标记待查。无记录不能推断满意。简报不控制游戏，也不发送聊天消息。停用时恢复之前的采集及导入代码，在工作区保留旧简报供查证并标记停用。

## 网页助教分析

首页的「助教分析」显示近五场联赛的场均净 xG、位置待复查数和近八周训练反馈封数。可分别进入以下视图，手机也可从「更多」打开助教分析。

- `?view=coach` 展示当前分支本季正式联赛。支持按近五场、主场或客场筛选。点进失球时段能列出相应比赛，比分按我方在前。默认选中净失球最多的区间，没有净失球区间则显示全部。返回时保留范围和时段。场均数按各指标实际样本计算，每射门 xG 只用两项都有的场次。最新联赛有实况分段且在所选范围内时展示新增射门与 xG。
- `?view=coach&tab=lineup` 对照当前战术选择、位置档案日期、未进入十一人的候选与须补原位的调位候选。疲劳和伤病风险保留游戏原值。复查线不衡量球员综合实力，也不保证球员可出赛。
- `?view=coach&tab=training` 逐人展示反馈原因、读取日期、现有项目与复查建议。群体反馈按信件计数，按人展示。下方有已采集的周历与个人训练对照，可筛选职责名称差异和有反馈的球员。仅在全名唯一且当日计划和名单的球员编号匹配时关联投诉。

球员档案将当日战术、体能、个人训练和匹配到本人的反馈放在历史阵容记录之前。新加入名单的球员即使尚无月度档案也能查看。

导入器将同次生成简报的结构化数据保存到 PostgreSQL 已有的 `meta.coaching_analysis` 键，内容变化时才更新。仅通过已认证的档案接口提供。球队、存档分支或档案日期与执教概览不一致时不显示快照。采集器游戏日不同会显示日期提示。点击刷新重新读档案，网页不会直接请求游戏或执行更改。没有采到的数据保留为空，邮件正文、工作区路径及聊天记录不进入快照。

### 深度分析与 Agent 复查

从 `?view=coach&tab=review&topic=opponent` 进入。九项分析共用 `coaching_analysis` 快照。默认只比较当前分支的本季正式联赛，历史页按存档、球队、赛季与赛事分组。

| topic | 依据和边界 |
| --- | --- |
| opponent | 采集器在日常空闲周期调用 get_opponent_intel，不开报告页、不读邮件、不请求对手全队。按对手名和比赛日期核对，分开列出同季交手和对手近期各项赛事。 |
| changes | 以连续读数中的人员、心态、战术槽和两阶段阵型变化为准。在变化前后各选 6–18 分钟内最接近 10 分钟的连续观测段，不跨下一次已知变化。展示射门、xG 与每十分钟净 xG 差，列出比分、红牌、采样和并发干扰。未在场上辨识的微调不作效果结论。 |
| plans | 开场组按 0–1 分钟站位和心态归类。排除红牌和缺末段核验的比赛。按赛前同季联赛排名分三组。比分筛选使用无红牌且阵型心态与战术槽一致的相邻区间，按起始比分分类，按时长折算每 90 分钟净 xG。少于三场或分段不足 90 分钟的记录列后。 |
| training | 近八周的去重反馈、训练周报和风险人数。本季个训用原调用参数和 Applied 回执，按球员和项目分别比较后续已读反馈。没有反馈不表示满意。 |
| minutes | 对照球员档案约定、上场时间承诺、近六场和本季的首发与换入。只累加相邻读数不超过 15 分钟且球员两端都在场的常规时间。不能替代官方出场分钟或直接判定违约。 |
| growth | 最多十四次同一编号及姓名的球员档案。展示可比整数属性、训练、评分、位置与有记录的比赛时间。报告评价仅限可核对姓名。 |
| market | 展示有目标编号的报价，另列确认费用、首次队内证据和本季贡献。逐位置比较报价前及之后最近的完整一线队名单，排除外租标记，多面手可覆盖多项。此项不等于即时可出场人数。 |
| room | 明确的球员承诺、期限、士气、待遇分歧分组和职员报告。氛围、凝聚力、董事会评价分别列出。分歧分组只保留能识别的姓名，不外推队内关系。 |
| trend | 同名联赛月度表现与历史赛季对照。另展示 Agent 主动登记的指标、基线、后续样本和进度。 |

`evidence.py` 和 `import_hermes.py` 为报告与调整使用单独的增量游标，首次最多回看已开始采集范围内最近 60000 个消息编号。仅提取已确认作用域中读到的特定中文模板、个人训练调整参数和执行状态。反馈日期为读取日。数据缺失时保留空白，正式赛果与时间线归属按已保存比赛尝试核对。分析失败不阻断一般档案的导入。

Agent 每轮核实现场后读取自动生成的 `COACHING.md`。按需用生涯技能 `scripts/review.py` 读取 `COACHING.json` 明细，脚本校验项目、现场与快照的球队、分支、日期。两个生成文件各自原子替换，保留手写同名文件。参见 [证据与决策复查](../../skills/fm27-career-project/references/evidence-review.md)。采纳选择时才登记，保留项目的 `state/coach-*.json`。三场联赛指标以当时最后一场正式赛果为锚点，十四天反馈指标从次日开始。切换分支、赛季或锚点失效时不套用。Agent 决策记录表明选择，游戏执行仍需另核。脚本不操作游戏。

## 赛季转会

「转会」顶部的「球员买卖」默认列出最近两个赛季。可切换赛季和执教球队，点买入或卖出只看该方向，再点一次恢复。赛季详情也有直达链接。每笔卡片列出球员、来源或去向、日期和已知费用。租借和待生效签约单列。球员编号能在本分支的完整名单中唯一对应时，姓名链接到球员档案。下方候选对比、转会操作、报价快照和名单变化仍可单独查阅。

- 按游戏明确的转会日分季，7 月 1 日进入新赛季。缺少转会日时标为确认日。按已归档的签约确认统计，无法覆盖没有经过归档的自动成交或更早历史。买入含免签，未核实的费用留空提示。首付、议定报价、总费用和含条款的最高金额分列，不用工资、预算变化或球员身价推算。
- 只接纳已登记分支、球队和日期一致的 FM27 回执。同意最终签约的回复须为已提交且 `Applied`。优先按原邮件编号和签约对象核对球员正文。仅有买卖标题时，须有邻近两份完整名单支持唯一球员的同向变化。排除职员入职，单有报价、合同谈判或名单增减不会生成买卖。近期同队同名的获批报价和指明该球员的免签纪事只用于补充已确认的签约。
- `import_hermes.py` 通过独立游标 `transfer_cursor` 从本生涯的采集起点补读已有 FM 工具记录，每次最多跨 5000 个消息编号，追平后增量导入。只保留结构化信息，不保存邮件正文或聊天内容。记录沿用 `packets` 表，类型为 `transfer`。网页读取时排除同分支被回档撤销的观察，转会操作的翻页、搜索和状态筛选不改变卡片。
- 现有站点更新 `archive.py`、`transfers.py` 后再安装 `import_hermes.py`，由原定时服务加载。同步更新网页二进制和前端构建，单独替换 `archive` 服务。无需改表或切换游戏插件。

## 只读存档与阵容深度

`?view=save` 显示正式存档中的一线队站位、替补、按位置试排的两套阵容、已知对手的后续赛程及在谈报价。`?view=squad` 可切换一线队、其他梯队、外租和一年内到期，按 14 个位置的熟练度降序比较。球员档案列出左右脚及 19 项关键属性。球员姓名优先使用同一分支和球队、截至存档日的回读译名。用球员 unique_id 关联档案，库内 uid 仅用于同一文件内的关联。页面读取 PostgreSQL 缓存，浏览器不接触 Windows 管理令牌、存档文件或原始路径。

- 正式文件以 `FM27_SAVE_NAME` 指定。按保存时的游戏日选择生效合同，后续同俱乐部条款分开列，缺日期保留待核。合同保护页按球员编号套用同日或较新存档，显示来源。保留实际回读的历史记录、分析及原始凭据。在谈报价不计成交，租期不替代合同。文件金额未换算，不展示为欧元。
- 试排默认门槛 18/20，有球与无球位置不同取两项较低值。先填首套，再通过增广路调整兼任分配，最多填满 22 个不同人。可切换门槛、纳入其他梯队。排除外租，未核伤停、注册、场上职责与整体实力。存档首发与替补仅代表保存时选择。多个一队阵型时按槽位试算，无法确定的站位不生成深度。
- 验证范围为 FM27 27.2.0+2531741。固定 [fmsave 0.18.5](https://pypi.org/project/fmsave/0.18.5/) 及 wheel 哈希。该版本只通过部分结构和实档抽查，见[字段与构建说明](https://rhiever.github.io/fmsave/guides/trust.html)。换构建先用受保护副本核对球员编号、首发槽位、位置、合同、租借及赛程，再更新 `windows/save_reader.py`。不直接信任库中未验证的字段。

### 在 Hermes 里复核深度

导入服务用同分支、同球队的存档和执教回读生成项目 `COACHING.md` 的「位置深度与选人」及 `COACHING.json` 的 `snapshot.depth`。在册与剔除已知伤停、资格受限及未核名单后的深度分列。存档落后交班日 1 至 7 天时只参考一线队名单交集，不沿用旧首发、替补或梯队。此时如同次采集的交班日阵容和战术完整、首发槽位及位置一致，会按存档站位试算交班名单，跨日后用当场名单重算。回档后、文件不符、日期超限时用游戏回读。报名、赛前身体状态和实际战术以当轮回读为准。

用 [位置深度与选人](../../skills/fm27-career-project/references/position-depth.md) 的 `review.py --topic depth` 查缺口。`--shape` 比较实际有球和无球站位，`--xi` 和 `--bench` 复核拟定名单，`--position` 和 `--player` 查兼任、训练和人选，`--out` 试算伤停、外租或出售。18 和 15 是两档比较线。引援前先核替代与提拔，调整训练和战术后按期复查。

部署时把 [position_depth.py](../../skills/fm27-career-project/scripts/position_depth.py) 同一版本放在归档机 `import_hermes.py` 旁与 Hermes 生涯技能的 `scripts/` 下。保留现有技能里的实战笔记，合并生涯、阵容规划和战术执教技能及引用文件。已有项目同步 `init_project.py` 中关于位置深度的 `AGENTS.md` 指引。在两轮之间更新导入脚本、`coaching.py` 与 `relay.py`。核对下一次导入的简报、只读查询和下一次续接指令，原有审批、接单和比赛监控流程不变。

### 部署存档读取

1. 沿用[游戏控制的 Windows-MCP 凭据](#部署游戏控制)和游戏机已有的 Python 3.14。WSL 在本目录用虚拟环境执行 `python -m pip download --only-binary=:all: --no-deps -d wheels fmsave==0.18.5` 和 `python save_snapshot.py --install wheels/fmsave-0.18.5-py3-none-any.whl`。该命令只在游戏机的用户本地目录 FM27-SaveReader 下写入校验过的脚本和 wheel，不改 Python 环境。改读取脚本后需重新部署对应摘要目录。
2. Orange Pi 的归档目录放入 `save_snapshot.py`、`windows/save_reader.py`、`windows/winpc.py`。安装 psycopg、dnspython，核对 LAN_DNS、dispatch.env 和 database.env。将 `fm27-career-save.service` 与 `fm27-career-save.timer` 安装到 /etc/systemd/system，执行 `systemctl daemon-reload`，先用 `systemctl start fm27-career-save.service` 单次验证，再 `systemctl enable --now fm27-career-save.timer`。独立更新网页镜像，无需修改游戏插件或派发、采集容器。
3. 每次完成约一分钟后检查文件，减少连续交班时漏读中间存档的情况。默认 games 目录正式档至少稳定 45 秒，创建时间、最后写入时间、大小有变化时才复制和解码。Windows 共享只读打开，不阻止游戏替换文件。低优先级读取私有临时副本，结束后清理。导入前后核对文件戳，按游戏插件的默认目录规则重算生涯分支。仅当球队及分支匹配时在同一事务更新 `save_snapshot` 和 `save_file`。游戏机离线、正在保存、换档、版本不支持或读取失败时保留上次有效日期，分支不匹配时网页隐藏快照。
4. 检查 `journalctl -u fm27-career-save.service`、`python3 verify.py` 和浏览器回归。停用执行 `systemctl disable --now fm27-career-save.timer`，等单次读取结束。网页可独立回退，历史游戏记录与原始存档不受影响。

## Orange Pi 部署

网页使用 Rust、Axum 和 PostgreSQL，React 通过同源的 `./api?view=…` 取数。入口保留 `/fm-career/` 与原查询参数。应用在 `127.0.0.1:9157` 提供服务。Nginx 继续使用 `nginx.conf` 中的 Pocket ID 认证和专用目标提交路径。仅受信网关和本人邮箱同时匹配时才返回网页、静态文件或档案。部署目录为 `/opt/fm27-career-archive`。

- Rust 在同一个只读事务内拼装单页数据，按分支和操作编号合并回执，每页 32 组。使用 POST `./goals` 保存目标，核对内容版本和 CSRF 令牌。
- 采集容器与 systemd 定时导入器仍使用 Python。两者通过 psycopg 直接写入 PostgreSQL。采集游标和对应记录在同一事务内写入。导入器对 Hermes 自有的 `state.db` 只读，目标文件继续通过工作区同步。旧 SQLite 归档只用于迁移或离线测试。`reference/` 是旧版渲染回归的基准，不打入镜像。
- 在 server-config 的 `roles/postgresql/defaults/main.yml` 声明 `fm27_career` 专用库和登录。使用本机 `/run/server-maintain-postgresql` 套接字，无需发布数据库端口。应用目录 `/etc/server-maintain/fm27-career` 权限 0700。以 root 从该目录的 `database-password` 生成同目录 `database.env`，设置 PGHOST 为上述路径，PGUSER、PGDATABASE 均为 fm27_career，PGPASSWORD 使用对应密码。两文件均为 root 0600。
- 保留原有的 `/etc/fm27-career-archive.env`，内容为 ARCHIVE_OWNER 和 ARCHIVE_GATEWAY_TOKEN。网关凭据至少 32 个随机字符，Nginx 在专用受保护的 snippet 中使用相同值。不得将密码、用户邮箱、令牌、会话或真实生涯数据放入仓库。
- 旧赛季摘要可放在 `/var/lib/fm27-career-archive/season-summaries.json`，每项含 season、club、order、summary 和 source。保留数据目录归 UID/GID 10000 所有，权限 0700。

### 构建和验证

在本目录为 Orange Pi ARM64 构建，需 Node.js、Rust、ARM64 GNU 交叉工具链与 Python。主机导入工作使用系统的 python3-psycopg。容器的 Python 依赖使用锁定散列的离线包。

```bash
npm ci
npm test
npm run build
cargo test --locked
cargo clippy --locked --all-targets -- -D warnings
rustup target add aarch64-unknown-linux-gnu
CARGO_TARGET_AARCH64_UNKNOWN_LINUX_GNU_LINKER=aarch64-linux-gnu-gcc cargo build --locked --release --target aarch64-unknown-linux-gnu
python3 -m unittest discover -s .
python3 -m pip download --only-binary=:all: --platform manylinux2014_aarch64 --python-version 3.12 --require-hashes -r requirements-collector.txt -d wheels
```

在 Orange Pi 保留目录结构传入 Dockerfile、Dockerfile.collector、compose.yaml、两个 systemd 单元、采集与导入模块（含 `coaching.py`、`insights.py`、`evidence.py`、`transfers.py`、`touchline.py`、`board_expectations.py` 和 `academy.py`）、迁移与验证脚本、schema.sql、requirements-collector.txt、wheels、target/aarch64-unknown-linux-gnu/release/fm-career、web/index.html 和 web/build。运行 `docker compose build`。导入单元使用主机上的 Python，不需要在主机安装 Node.js 或 Rust。

### 首次迁移和验收

1. 在受保护的 root shell 导出 database.env。运行 `python3 migrate.py /var/lib/fm27-career-archive/career.sqlite --preview`，脚本备份 SQLite 快照，在独立的 rehearsal 模式中导入，重新计算正式赛果并逐行核对六张表。在隔离端口用 `ARCHIVE_SCHEMA=rehearsal` 验证网页。采集器和导入器演练使用 `PGOPTIONS='-c search_path=rehearsal'` 并隔离工作区写入。
2. 正式切换前停止旧版采集、网页和导入定时器并等当前导入完成。去掉 --preview 再运行一次迁移，保留 0600 快照。目标表必须尚不存在，脚本不覆盖旧表。空白新部署可在专用库执行一次 schema.sql。
3. 在同一库执行 `dispatch.sql` 初始化暂停的续接页。更新服务目录和 systemd 单元，执行 `systemctl daemon-reload`、`docker compose up -d archive collector`、`systemctl enable --now fm27-career-import.timer`。确认采集连接时间、Hermes 游标、最近正式赛果及导入单元状态。之后按 PostgreSQL 的方式备份 fm27_career 库。
4. 验证阶段仅在主机的受保护 shell 导出网页环境，执行 `python3 verify.py`。可加 `--port` 指定演练端口。`--fixtures` 的标准输出含私人数据，直接通过 SSH 管道送入已构建项目中的 `node web/check.mjs`，不要存入日志。浏览器检查针对已有生涯使用六种视口，可通过 CHROME_BIN 指定 Chromium。
5. 未接受新写入时可恢复迁移前部署目录、镜像、systemd 单元和 SQLite 原库。接收新数据后先备份 PostgreSQL，核对新增记录、游标和目标编辑，避免直接回切丢失切换后的写入。

## 网页启动和退出 FM27

在生涯首页、自动续接和助教分析页顶部查看游戏机状态。需要游戏机已开机、玩家已登录 Windows，且 Steam 可正常运行。启动或退出前先暂停自动续接并等当前回合收尾。游戏机离线或分发服务心跳超时时按钮不可用，过期请求不会在下次开机时补发。

- **启动游戏** 通过 Steam 启动 FM27。进入主菜单后，核对绑定的文件名、修改时间和大小，只载入与队列回执一致的正式档。若已经打开其他存档，不切换。成功后回读分支、球队、日期和文件。需要继续执教时再点「恢复续接」。
- **退出游戏** 需要二次确认。只处理主菜单或与队列相符的正式档。比赛中、处理中、正在保存、有谈话、弹窗或在途操作时停下。仅确认已匹配的游戏原生退出提示并等待进程结束，不强杀，不退出 Steam。退出不会重新保存。游戏接口无法证明同一天是否有未保存的手动修改，有手动操作时请先在游戏内保存。存档已与队列不一致时在游戏机上处理。
- 页面会持续更新进度。若提示操作结果待核对，先看游戏机和页面最新状态。已发出的命令、载入和弹窗确认均不会自动重发。

### 自动屏保

首页、自动续接、助教分析页的「游戏控制」都能调节自动屏保。默认在网站派发的回合开始执行后计时，闲置 **3 分钟**显示纯黑画面。可选 1、3、5、10 分钟或关闭，选择会自动保存。单独启动游戏、手动聊天、查看网站都不会开启自动计时。

- 「立即黑屏」和「恢复显示」只对本次运行的 FM27 生效。游戏在前台时可以单独使用，无需恢复执教。恢复后重新计时。黑屏时可轻触屏幕、移动鼠标、按键或操作 XInput 手柄。键盘和手柄按键仍可能传给游戏，建议用移动鼠标的方式查看。黑屏不会锁定电脑。
- 网页显示游戏机上次确认的状态，切换后等状态刷新。平时由游戏机本地计时，AI 通过游戏内事件操作，网页查询不模拟输入。切到其他应用或最小化游戏会撤掉黑屏，返回后重新计时。Steam 将焦点留在任务栏时还会核对屏幕中央的窗口。只覆盖游戏所在屏幕。
- 正常暂停自动续接或关闭自动屏保会解除自动保护。故障停手时保留本次保护，仍能通过本机输入或网页恢复显示。游戏进程结束后屏保一同退出。控制端断联超过 150 秒时停止自动计时，已经变黑的屏幕仍能在本机唤醒。恢复连接后复核同一游戏进程。
- 屏保不更改全局亮度、电源策略或登录任务。Windows 更新、系统睡眠、锁屏、系统通知等仍可能打断显示或游戏。纯黑画面适用于 OLED，LCD 的背光仍可能点亮。

### 部署游戏控制

游戏机 `Shawn` 在玩家登录后运行 [Windows-MCP](https://github.com/CursorTouch/Windows-MCP)，使用 `https://shawn:5729/mcp`。Windows-MCP 随桌面会话运行，负责输入、程序和电源。游戏内操作继续使用 `http://shawn:5728/mcp`，仅在 FM27 运行期间可用。关机、未登录、网络变化或睡眠时可能无法连接。关闭游戏机 SSH 服务后不要回退到旧的 SSH 控制镜像。

| 入口 | 使用方法 |
| --- | --- |
| 本机 WSL | `winpc tools` 列出工具，`winpc status` 查询 FM27，`winpc start` 只请求 Steam 启动，`winpc ps 'hostname.exe'` 核实电脑名，`winpc call DisplayInventory` 查看显示器 |
| 本机关机 | `winpc power-check` 只预检。明确要求立即关机时使用 `winpc shutdown --confirm`。先保存、正常退出并检查其他应用。FM27、伴随程序或已识别的其他 Steam 游戏仍在运行时拒绝关机。不给关机命令加 `/f` 或正延时 |
| 助教站 | 暂停续接后可启动并核对、载入绑定的正式档。退出前确认保存情况，按已核实的进程、游戏状态和原生提示确认退出。可独立控制屏保，网站没有关机权限 |
| Hermes 的 `fm27` 配置 | `game_pc_status` 查看状态，`start_fm27` 只启动游戏。`shutdown_game_pc` 默认预检，只有玩家明确要求时才传 `confirm=true`。不要在自动续接回合使用电源工具 |

`status` 返回 `off` 表示电脑已连接且游戏已退出。进程号和启动时间同时匹配才能确认同一轮进程。`sent` 仅确认请求已发出。确认启动要再读 FM27 的 `get_status` 和 `get_game_flow_state`。登录或云存档冲突等提示需要处理时先停下，禁止自动跳过。网页超时不会补发命令。网络恢复后先查进程和游戏状态。退出后等待桌面状态为 `off`。关机回执可能因断电丢失，先核对机器状态，不自动重试。

#### Windows 端

1. 核对游戏机的 Windows 主机名、`fm27-game.ps1` 的 Steam 目录、游戏路径及 App ID。为玩家建立 `%LOCALAPPDATA%\Windows-MCP`，限制为该玩家、SYSTEM 与管理员可访问。复制 `windows/setup.py`、`windows/serve.py`、`windows/register.ps1` 和 `fm27-game.ps1` 到该目录。不要在源码目录生成凭据。
2. 在该目录用独立 Python 3.14 环境 `venv` 安装 `windows-mcp==0.9.1` 和 `cryptography`。本机验证版本为 Python 3.14.11、FastMCP 4.2.9。保留本地 `packages.lock`。首次运行 `.\venv\Scripts\python.exe -I setup.py`，后面依次给出可信控制端有线、无线出口 IPv4。它生成服务器密钥、带主机名和 `.local` 的两年证书、随机令牌和无状态 HTTPS 配置。客户端固定校验证书与主机名，无需全局信任证书。只向受保护的客户端传输 `server.pem` 和 `token`。留在本机的 `server.key` 和 `server.toml` 不外传。
3. 以该玩家的管理员权限在此目录执行 `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\register.ps1 -Player $env:USERNAME`。一次性注册普通权限交互登录任务 `Windows-MCP`，仅允许指定来源通过专用网络入站 TCP 5729。`serve.py` 关闭匿名遥测，日志留在本地。保留 Windows-MCP 原生桌面接管提示，使用完输入工具后调用 `ControlStatus(release=true)`。不恢复旧的 FM27 桌面后台。
4. WSL 在 `~/.config/winpc/` 保存凭据，目录 0700、文件 0600。把 `windows/winpc.py` 链接为 `~/.local/bin/winpc`。WSL 调 Windows 的名称解析，Orange Pi 向局域网路由器查询 `shawn` 的 A 记录。两端每次新连接都重新解析，直连且不经过出站代理。游戏机更换 DHCP 地址无需更新配置。控制端换地址需同步维护游戏机防火墙与 `server.toml` 来源白名单，重启任务后复测。
5. 验证无令牌请求被拒、客户端能识别主机、桌面和游戏进程，登录任务重启后仍可连接。停用游戏机的 `sshd` 启动项、服务与对应入站放行规则。保留本地登录方式。续证或网络异常时从游戏机的本地桌面修复，不关闭 TLS 校验。

#### 安装屏保组件

在 Windows-MCP 的受保护目录中放置由 [FmScreen.cs](windows/FmScreen.cs) 构建的 `FmScreen.exe`。使用 Windows x64 的 .NET Framework 4.8，在源码目录运行以下 PowerShell 命令即可编译。关闭游戏后再替换文件。程序核对的 Steam 路径应与 `fm27-game.ps1` 一致。

```powershell
& "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /out:"$env:LOCALAPPDATA\Windows-MCP\FmScreen.exe" .\windows\FmScreen.cs
```

对现有站点重新执行幂等的 `dispatch.sql`，新增 `screen_control`。更新宿主的 `windows/winpc.py`、派发器和网站镜像。沿用本人认证的 `POST ./game` 和独立动作令牌。仅网站套接字有屏保指令，Hermes 无屏保权限。另一个数据库连接监听 `fm27_screen`，独立核对回合、进程和屏保回执。手动指令只取一次，等待超过 18 秒则丢弃。查询状态不会启动屏保程序。无需给游戏机增加网络监听、计划任务或管理员权限。

#### Orange Pi 端

1. 在派发已暂停、没有在途操作时备份配置与镜像，初装时执行 `dispatch.sql`。用主机的 `python3-dnspython`，将 `windows/winpc.py` 放入 `/opt/fm27-career-archive/windows/`。在 `/etc/server-maintain/fm27-career/windows-mcp` 存放 `server.pem`、`token`，限 root，目录 0700、文件 0600。检查 `windows/fm27-windows@.service` 中的 `LAN_DNS`。安装该单元和 `fm27-windows.socket`，执行 `systemctl daemon-reload` 和 `systemctl enable --now fm27-windows.socket`。
2. 按需启动的短时客户端用 systemd 凭据访问 Windows-MCP。派发器只通过 `/run/fm27-career-relay/windows.sock` 发送状态、启动或带进程标识的退出和屏保指令。Hermes 通过独立 Unix 套接字发送状态、启动、关机预检和关机。每次只接受一条短时有效的固定格式请求。两个容器都拿不到 Windows 管理令牌。部署网页和派发器文件后重建 `archive` 和 `dispatcher`，移除旧 SSH 挂载。
3. 将 `windows/hermes_pc.py` 装到 Hermes 容器的持久化 `/opt/data/profiles/fm27/gamepc.py`。在原配置 `mcp_servers` 下增加以下条目，保留 `fm27` 游戏接口。在空闲会话重载并核实控制工具。游戏退出后 Hermes 可能暂停该连接。重新启动后，自动续接会在提交前检查原会话的游戏工具，见[自动续接](#自动续接)。

~~~yaml
  gamepc:
    command: /opt/hermes/.venv/bin/python
    args: [-I, /opt/data/profiles/fm27/gamepc.py]
    tools:
      include: [game_pc_status, start_fm27, shutdown_game_pc]
    lazy: false
    connect_timeout: 15
    timeout: 25
~~~

4. 保持网页 `POST ./game` 本人认证、动作令牌、续接互斥锁和持久化发送标记。状态缓存一分钟，过期请求按需刷新。超过 24 秒未发出的操作失效。实机复核主菜单、正式档、不同进程标识、错误提示、重复提交和丢失回执。关机仅以无副作用预检验收，实际关机等待玩家指令。

## 自动续接

从首页或导航进入 `?view=dispatch`。网页关闭后，后台仍会工作。页面每五秒更新当前任务、游戏日、球队、分发服务心跳和最近 24 条记录。暂停会停止派发后续任务，已提交的一轮按原授权收尾。恢复只处理绑定生涯。修改目标后等同步完成。需要处理时可点「核实后恢复」重新检查原任务，无法确认的结果仍会停住。

网页端 `POST ./dispatch` 只接受当前动作、版本号与专用 CSRF 令牌，需通过原有本人认证。服务器不接受任意提示词、会话或存档路径。`dispatch_control` 保存开关和心跳。`dispatch_jobs` 限制只有一个开放任务，每个来源回合只允许一个后继。`dispatch_events` 保留操作和状态变化。分发服务持有 PostgreSQL 会话锁，先提交任务号，再经本机 Unix 套接字提交给原会话。网关超时先查同一请求号。重启后对账，已接收的回合不会重新提交。

后台读取本轮 Hermes 工具回执、项目 STATE.json 和实机。需有游戏日或比赛进展、原档保存成功和相符的文件时间与大小。任职变化时允许同一文件内球队和分支一起改变。载入、另存、结果未知或缺少可靠回执时停止。游戏或网络短暂离线时自动重查。工程仅对现有正式生涯启用，切换会话或档案前必须暂停、确认无在途任务并独立核对数据。同轮插话由原会话处理，普通消息不改变开关。两轮之间聊天时后台等原会话空闲，核实没有额外游戏写入，再沿用任务编号和存档。网页暂停或明确停止指令优先。

保存回执通过本轮 `tool_call_id` 与调用配对。指定 `request_id` 时需核对返回的编号和分支。直接保存没有请求日志字段，需核对 `submitted=true`、`Applied` 和已结束保存的 `flowState`。两种方式都要对照本轮保存后列出的当前文件与实机的分支、游戏日、文件时间和大小。较晚的保存失败会使先前的保存证据失效。点“重新核对”只复核原任务，已接收的任务不会再次发送。

在 Hermes 1.0.3 的 `fm27` 配置中，给 `mcp_servers.fm27` 的 HTTP 地址配上 `protocol: handshake`，保留原有其他字段。自动协商可能选择无状态发现。工具全部可见也可能无法沿用刚设置的策略。原聊天空闲时执行 `reload.mcp`，再按[会话验证步骤](../../docs/MCP-2.3.0.md)比对策略版本和本轮请求范围。派发提示要求收到策略回执后独立查询，发现授权丢失立即上报停手。只读探测不验证写入授权。

游戏重开后，网页可以直接读到存档，Hermes 原聊天里的游戏连接仍可能挂起。分发器在重置前和重置后的空会话分别检查 `session.resume` 的 `info.mcp_servers` 和 `info.tools`。必须有已连接的 `fm27`，且原聊天能使用状态、流程、自治、推进、存档、报障和诊断工具。只有 `gamepc` 无法满足这些条件。缺工具时保持原任务编号，显示“等待 Hermes 恢复 FM27 游戏工具”，并在会话空闲时发起 `reload.mcp`。下一次循环重新核对玩家开关、原任务回执、实机存档和工具，重载成功也不会直接提交。只读 `--probe` 不唤醒、不重置、不提交，返回 `tools` 表示工具未就绪。

Orange Pi 的 [Hermes 镜像](https://github.com/pangzixiang/server-config/blob/main/hermes/README.md#fm27-ai-assistant) 在明确重载时唤醒临时挂起的游戏连接。游戏已在线但长期等待时核实该补丁、原聊天的工具选择和网关日志。已被接收的旧任务只对账，不能换号重放。若旧回合在读游戏前已收尾，先由维护者核实所有调用、存档和实机，处理对应活跃工单并保留旧任务记录。确认没有游戏写入后才可从同一已核实的存档继续。

每次实际派发前，relay 在同一 LOCAL 聊天下执行原生 `session.mutate(reset)`。使用快照的版本和执行代数作为条件，网关在事务中检查空闲状态。通过 `session.resume(omit_messages=true)` 检查当前会话段的消息数为零后，才准许提交本轮。已接收任务、空段、探测和待处理消息都不会重复重置。超时后先重读准入和实际消息数。上一轮工具返回值不再加入新提示。新要求要写入 GOALS，已办与待办在 STATE 和 BRAIN 留简短记录。输入用量以新回合的 provider_usage 为准，模型最大上下文容量不变。

建议先安装或更新 [fm27_dispatch_tools 1.1.1](../hermes/fm27_dispatch_tools/README.md)，再部署 relay。原配置的插件目录存在时，派发前必须通过同一 Hermes MCP 客户端的实时心跳。游戏重启后旧工具清单仍可见时，预检会通知过期的客户端重新握手。当前任务保持等待，下一轮检查才可用原任务号提交。插件版本不符或未加载时也会等待，核对插件与 relay 配套版本。没有安装该插件的环境仍保留工具清单检查。所有续接均要求先单独调用只读 `get_status`，再设置本轮授权并另行核对。已发出的写入不自动重试。

Hermes 在最后一个查看端断开后可能自动回收会话段，即使原聊天的游戏工具都显示在线。1.1.1 按原聊天的当前绑定检查会话段，允许 `ws_orphan_reap` 与 `startup_orphan_reap` 继续做连接检查。仍须核实最新准入已完成、没有在途任务、没有挂起或归档。重置后重新读取绑定，历史段不能作为当前段的凭据。预检不会改写会话记录。

该插件也会对已核对原聊天和准入的派发请求精简模型工具清单，保留手动聊天、网关注册表和原生 FM27 工具。无需启用旧轮换钩子。

### 工单回执

v2.3.9 起，所有确认执行的提案都可能先返回 `Processing`。等待用原号调用 `check_proposal(timeout_seconds=25)`。Hermes 的 FM27 HTTP 调用超时建议至少 150 秒，覆盖存档和推进的 120 秒游戏通信时限以及部分排队时间。采集器单独给赛程与积分榜留出 75 秒，其余调用仍为 18 秒。

同一轮出现提案超时时，只有后续 `check_proposal` 的分支、唯一的本轮请求、工具名、提案号都吻合，且全部步骤已提交并回读为 `Applied`，才免于补报这次超时。已报工单、明确的故障提醒、未确认结果仍保留。同类故障涉及不同提案或球员时分别留证，已有报告需能唯一对应请求或球员。

Hermes 遇到独立工具故障立即调用 `report_issue`，按编号同步项目 `BUGS.md`。助教站在回合结束、重置上下文前检查同一轮配对的 FM27 工具调用与回执。对失败、超时、未核实提案、已识别的数据矛盾和带有「【工具故障】工具名 具体异常」的助教提醒，缺少成功回执时按本轮请求和症状生成固定键，在原分支补报。不会重发任何游戏写入，也不会把普通游戏拒绝、处理中或正常等待当作故障。

`start_renewal` 有一种已核实的游戏限制会返回 `Failed`。仅当唯一的失败步骤来自目标球员已核实的菜单、明确显示已有约定转会且未提交、完成步骤为零时，派发器不补报这条拒绝。仅有摘要、名字相近、提交状态不明或另有明确故障时仍按正常报障流程处理。球员目的地和费用须另行核实。

离开比赛后先读流程。必回列表暂时为空时，从提醒中找邮件编号，再读详情核实，避免直接尝试推进。若单步推进明确未提交，且唯一阻塞是必回邮件，派发器只在提示找不到唯一邮件或指明该邀请已有可用回复时核对后续回执。须在同轮、同分支、同一天、同一球队核实必回发布会邀请和可用的出席动作，由原助教出席，逐题按当前对话编号答完，最后独立回读日常状态且无阻塞。核实后仅免补报该次推进，原始失败回执保留。未提交状态不明、主动报障、剩余必回或只有存档成功时仍按原规则处理。

报名确认可能先返回 `Unverified`，再由 FM27 弹出“提交这个阵容名单吗?”。派发器只核对同轮、同分支、唯一请求和提案的连续回执。确认必须使用同一个弹窗编号，主按钮已执行，弹窗关闭，当日球队未变且无必回。报名页仍打开时，须同一赛事、选中的球员编号与提交草稿完全一致，且没有待提交改动。若游戏已关闭页面，另须紧邻的上一次草稿操作已生效并回读同一赛事和全部编号、确认前直接查到该弹窗、必回数从 1 变 0、禁止导航的被动查询确认页面已关。仅有空页面或同名弹窗都不够。

满足这些条件只免除本条报名确认的自动补报，保留原回执、明确故障和其他未核实操作。没有自动点击、重新报名或解除分支暂停。确认回执不证明所有规则满足或球员具备上场资格。游戏语言和提示内容变化时需重新核对。

招募结果行可能在切换筛选后失效。先恢复原始条件、页码偏移和球员行，按原名与永久 ID 核对详情及 `get_scout_report`，避免并发切页。“需要球探考察”只提示报告未完成。参见[引援工作流](../../skills/fm27-squad-planning/SKILL.md)。切页前后的实机差异由 Hermes 的调用顺序处理，游戏插件仍为 v2.3.6。 同一轮 `get_scout_report` 用简称查询失败后，只有同一永久 ID 的全名查询实际成功并回读匹配、两次皆为未提交的只读请求，才视为已纠正。派球探失败、提交结果未知和玩家明确要求停手仍保留。跨轮 `check_proposal` 查到已约定转会的旧续约拒绝时，必须有工具来源及上述单步回执。

分发器在回合中核对同一条调用的上报回执，立即把故障编号和暂停原因写到站点，关闭继续派发。收尾再次核实并补报，受限中继只向固定的 `BUGS.md` 补充缺少的编号或待补报提示。回合缺少可靠存档时保留阻断。即使快照写了继续，故障也会优先暂停。重新发放前从本分支活跃诊断过滤历史编号。自由聊天中的其他语义错误仍需助教识别。

当前回合内拦截游戏写入需要在游戏机配置 [分支暂停与工单状态](../../docs/MCP-2.3.0.md)。`request_scope` 使用派发请求的 32 位十六进制后缀，回合内保存只接受原编号或该范围下的完整回执。修改本节涉及的文件后同时部署 `relay.py` 并重建 dispatcher，安全停点前不要切换游戏版本。

### 接入原会话

1. 备份数据库和旧部署，在现有档案库执行 `dispatch.sql`。安装 `Dockerfile.dispatch`、`dispatcher.py`、`dispatch_proof.py`、`dispatch_issues.py`、`relay.sh` 和 `relay.py` 至应用目录，文件归 root 所有。更新 Compose、网页构建和 Nginx 的受保护 POST 路由。网页与分发容器都不挂载 Docker 套接字。
2. 在 `/etc/server-maintain/fm27-career/dispatch.env` 以 root 0600 设置 FM27_CHAT 为原聊天稳定标识，FM27_SAVE_NAME 为正式文件名，沿用采集器的前缀和地址。核对 Compose 只读挂载与实际工作区、profile 一致。将 `fm27-career-relay.socket` 与 `fm27-career-relay@.service` 装入 `/etc/systemd/system`，执行 `systemctl daemon-reload` 和 `systemctl enable --now fm27-career-relay.socket`。只有本机固定脚本可调用 Hermes。套接字由 systemd 启动，若运行时重建挂载目录须重建分发容器。
3. 在网关空闲时备份并移出旧 `fm27-career-rotation` 钩子和旧交接文件。用 [新的会话指引](../hermes/fm27-career-context/SOUL.md) 替换 SOUL 中旧轮换段。如果安装过按 42 万 token 轮换的 hooks/fm27-career-context，也请移出该目录。新部署只使用网关原生接口，旧会话记录保留在对应的历史段。平稳重载网关并刷新原聊天提示。
4. 执行 `docker compose build archive dispatcher`。用 `docker compose run --rm --no-deps dispatcher python -B dispatcher.py --help` 确认运行账户能加载全部模块。核对最近一次已完成且已存档的回合。首次接入使用 `docker compose run --rm --no-deps dispatcher python dispatcher.py --seed SEQ DAY BRANCH CLUB`，四项为该回合准入序号及回合开始时的游戏日、分支与俱乐部。导入会验证当轮首尾回执和当前实机，只能在空队列执行。暂停时通过 `docker compose run --rm --no-deps dispatcher python dispatcher.py --probe` 验证连接，不提交任务。
5. 执行 `docker compose up -d --no-deps archive dispatcher`，确认页面显示暂停、服务在线、日期正确且旧分发机制已停用。经授权点恢复后核对唯一准入、保存、后继入队。停用时先在网页暂停，等本轮结算，再停止 dispatcher 和 socket。保留表与事件，回退前核对新增回合，切勿重放旧交接。

在已安装 psycopg 的测试环境中，配置测试库 PG 变量后运行 `FM27_TEST_DISPATCH=1 python3 -m unittest test_dispatch test_dispatch_context`。测试在独立 schema 内回滚事务，模拟游戏、原会话和网关。构建网页后用 `node web/check-dispatch.mjs` 检查六种宽度和交互。

## 董事会与帅位

主导航「董事会与帅位」默认显示当前执教球队。赛季页可查看该队在对应赛季的记录。采集器在比赛外读取 `get_club_management(section="confidence")`，按游戏日期归档，并在同日定期复查；页面标出最新快照的游戏日期，以及已观测到的董事会、帅位和球迷评价变化。

## 玩家目标

主导航「目标」读取 Hermes 生涯工作区的 `GOALS.md`。本人登录后可编辑并保存。网页将带有原版本指纹的修改写入 PostgreSQL，导入服务在下一轮（通常约 15 秒）核对文件版本并替换。Hermes 在下次生涯续接时按项目约定读取该文件。来源已变化时保留网页草稿并提示合并。部署时更新 `fm27-career-import.service`、网页和 Nginx 的专用 POST 路径。

## 积分榜与杯赛

从主导航「积分榜」查看当前球队，或从赛季详情进入对应球队和赛季。杯赛区按赛事分列本队战绩、进失球、最近赛果和下场对手。点赛事展开已排赛程和已保存的比赛，再点比分进入复盘。无国内联赛排名时也能看杯赛。历史赛季不把当时的未赛日程当成未来比赛。

- 在「杯赛」中点「欧冠联赛」展开积分榜，点「赛程与赛果」看逐场记录。手机默认显示名次、球队、场次、净胜球和积分，点「全部数据」可横向查看胜平负及进失球。高亮本队，名次沿用游戏的同分排序。
- 2.3.3 起，采集器发现 `get_schedule_and_standings` 支持 `include_competition_tables` 时同时查询其他赛事。插件从本队近期和未来赛程绑定赛事当前阶段，赛中不读榜。按存档分支、球队、赛季和赛事保存 `competition_table`，只在积分榜页取最近的有效快照。同日排名变化也更新，读档回退会排除被撤销的快照。淘汰赛阶段可以回看标注日期的最近一次全榜。
- 未采集过完整榜单的阶段只展示本队赛报可核实的积分，胜 3 分、平 1 分。纯淘汰赛不折算积分。联赛累计积分只统计赛事名称与所属联赛相符的正式赛果。
- 比分来自游戏回读。备注的轮次、点球和晋级结果取自同分支、球队和日期的赛后报告标题，须与赛事名及双方完整比分相符。同日多场、重赛或标题冲突时不补注。胜平负和进失球按终场比分，点球大战单列。
- 采集器在原有赛程查询中保留最多 20 场。联赛表、排名或赛程变化时，当天也重新记录。仅使用最近一次快照中的本季赛程，不重复展示已经归档的对阵。
- 首页的赛季战绩和生涯比赛记录可分别筛选。赛季详情的正式赛果与赛季战绩共享筛选，战术页的逐场记录也可筛选。按联赛、杯赛、热身赛或具体赛事查看，无法分类的保留原名，赛事名称缺失的单列。URL 的 `competition=cup` 选择杯赛，`competition=name:赛事名` 选择具体赛事，积分榜的 `cup=赛事名` 展开相应杯赛。

## 统计与验收

进入游戏时读到的上一场旧赛果仅作起点。之后的赛果先记录为待核对，保存正式分支获确认后计入赛季。已观测的重赛尝试保留各自的分钟、比分与阵容。缺少比赛过程时仅展示实际读到的赛后数据。积分图从采集启用时起累积，只使用赛事与联赛相符的正式结果。

赛前或赛中查询赛程时，“上场比赛”可能还是上一场。导入器保留该查询的实际时间，按保存回执编号记录到 `schedule_read`，保留原始保存回执。只有同一分支、同一天、同一次开球及终场都匹配，查询早于终场且赛后已在场外保存，才将这次旧查询从本场核对中排除。缺少查询时间或赛后出现冲突时沿用原有核对规则。部署含新记录类型的版本时，采集镜像与导入服务必须使用同一版 `archive.py`，避免后台重算出不同结果。

Hermes 在重要且明确决定不行动时，用现有 `story_moment` 的 `career_no_action` 标签记录决定和理由。回执按提案或请求 ID 合并，主动不行动单列。游戏工具没有给出身份或结果时显示待核实。

运行 `python3 -m unittest discover -s integrations/career-archive -v` 检查重复记录、乱序、回档、同比分重赛、分支隔离和决策归类。网页支持按任期进赛季、按比赛进球员、查看源赛报，以及按球员、状态或关键词筛选。

## 战术板

「战术」从当前 Hermes 生涯快照显示已记录的战术槽、两阶段阵型和下场计划。球场圆点表示阵型各线人数。仅有基础阵型时明确标注，双前锋试阵是独立示例。最近五场正式比赛按同一次比赛采样比较有效槽号，显示首次读到新槽的分钟，并可进入比赛详情查看战术与心态时间线。

「球员」按阵型展示十一席的两阶段职责、可行人选、共用替补及单人缺阵模拟；「转会」按同一缺口对照队内方案和外部目标。两页读取当前生涯的 `reports/recruitment/<分支>/<游戏日期>.json`。由 `fm27-squad-planning` 生成，导入服务选取本分支不晚于当前日期的有效报告；已结档且有上一任期身份时展示明确标注的历史评估。

董事会页同时显示该队该赛季的目标原文、游戏日期和来源。采集到的聘任函在游戏确认入职对应球队后归档，保留可行动目标、信息目标及五年计划。已读取的董事会愿景条目也可更新该页。换队时，导入器补查工作区登记新任期前已经收到的游戏回执，恢复正式保存凭据与操作记录。
