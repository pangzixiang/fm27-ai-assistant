# 自动执教的连接检查与工具清单

助教站通过 Hermes 的 `fm27` 配置核实游戏连接，并在续接时缩短模型请求。1.1.1 版使用 Hermes 1.0.3 的 `register_rpc`、MCP 客户端、`llm_request` 中间件、Chat Completions 消息格式及本地会话库。无需启用工具搜索或旧版轮换钩子。

## 安装与回退

1. 暂停助教站续接，确认网关空闲。备份 fm27 配置的 `config.yaml` 与已有同名插件目录。
2. 将 `plugin.yaml` 和 `__init__.py` 安装到该配置的 `plugins/fm27_dispatch_tools/`。在该配置的 `plugins.enabled` 列表追加 `fm27_dispatch_tools`，保留原有项目。网关使用的账户须能读取文件。
3. 确认游戏连接为 HTTP `protocol: handshake`，原会话空闲时用 `gateway.control_socket.reload_gateway_plugins` 指定 `profile_home` 为该配置目录，核对返回的插件名。先装插件再换助教站的 `relay.py`，运行 `dispatcher.py --probe`。收到 `ready` 后按玩家原开关恢复。回退时先还原 relay，再恢复旧插件并重载同一配置，保留队列和会话。

## 派发前的连接检查

Hermes 的工具清单可以在游戏重启后暂时保持在线。助教站在重置上下文前和提交前分别调用 `plugin.fm27_dispatch_tools.check_connection`。只对原聊天最近一次已完成的准入编号、当前配置和空闲的 FM27 客户端执行。探测复用同一个 HTTP 会话和 Hermes 自带的心跳，在客户端锁内发送 `ping` 或查工具列表，不执行游戏操作。会话更换、在途调用或有新准入时等待下一次核实。

Hermes 1.0.3 在最后一个查看端断线后可能把当前会话段标记为 `ws_orphan_reap`，启动时也可能标记为 `startup_orphan_reap`。`session.resume` 只挂载聊天，首个获准的回合才会重新打开会话段。预检从 `state_meta` 的 `gateway.local_policy.v1:<聊天编号>` 读取 `entry.session_id`，只检查原聊天当前绑定的会话段。正常打开或上述两种自动回收状态可以继续检查连接。已归档、挂起、主动结束、绑定缺失或错指其他聊天时仍须停下核实。不要手改结束时间或重发上一轮。

检测到传输过期且真实派发允许恢复时，仅通知该客户端重新握手。此时返回 `reconnecting`，原任务继续等待。只读探测、身份不符和普通应用错误不会触发恢复。调用已经发出后若写入结果未知，仍按工单停手并查原回执。该 RPC 不接收工具名、游戏参数或连接地址。

在包含部署用镜像的机器上，从本目录运行下列隔离检查。它模拟自动回收与重置后的会话记录，核实预检不会修改结束标记或采用已被替换的会话段。随后保留 Hermes 旧连接并重启临时服务，验证过期识别、被动检查、新握手和实际写入次数。容器不挂载个人数据，只使用回环网络。

夹具还通过 Hermes 已注册的工具模拟回合中连续断线。先让当前对话查询重连，再让重新授权后的状态回读重连。两次新会话都应从辅助模式开始，范围为空、版本为零。脚本在同一模拟游戏、分支和对话内按[派发规则](../../career-archive/README.md#自动续接)显式恢复两次，核对最终策略、流程、目标与调用次数。该步骤检验客户端传输行为，线上由徐杰读取状态并决定是否可以恢复。

```sh
tar cf - __init__.py plugin.yaml verify_transport.py | docker run --rm -i --network none \
  --entrypoint /bin/bash -w /opt/hermes -e HERMES_HOME=/opt/data local/server-hermes:current \
  -ec 'mkdir /tmp/check; tar xf - -C /tmp/check; PYTHONPATH=/opt/hermes exec /opt/hermes/.venv/bin/python -B /tmp/check/verify_transport.py'
```

## 模型请求

每笔模型请求从最近一条用户消息中找到本轮 `request_scope`，以只读方式核对原 LOCAL 聊天、会话段、执行中的助教站任务号和完整派发文本。仅在吻合时，从这笔请求的工具定义中去掉 25 项展示、定位、计划任务和跨任务协作等工具，完整名称见 `OMIT`。原生 FM27、gamepc、审批、通知、文件和技能工具保持原顺序。新名称默认保留。插件不改变调用权限、会话工具快照、玩家消息、模型参数或回执。

普通聊天、已结束任务、另一个聊天、指定调用某个工具、数据库不可用、无法识别的请求均使用完整清单。不要从工具注册表大小判断节省量。对照中间件输出的请求体，按服务端实际用量核算费用。若工具缺失，仍按原有派发检查与报障流程停手。

在仓库根目录运行 `python3 -m unittest discover -s integrations/hermes/fm27_dispatch_tools`。测试使用派发器的实际提示格式和临时 SQLite 数据库。
