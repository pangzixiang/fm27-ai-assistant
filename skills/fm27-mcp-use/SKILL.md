---
name: fm27-mcp-use
description: Connect an Agent to Football Manager 27 MCP, verify the active save, read game data, and preview and confirm game actions. Use for first connection, errors after restarting FM27, or a request about the running save.
---

# 使用 FM27 MCP

## 首次连接

1. 请玩家在游戏电脑上从 Steam 打开 FM27 并载入职业存档。MCP 随游戏启动和退出。接口待安装时，使用完整包根目录 `INSTALL.md` 中的提示。
2. 在玩家选定的客户端项目里配置 Streamable HTTP MCP。同一台 Windows 电脑使用 `http://127.0.0.1:5728/mcp`，令牌在 `%LOCALAPPDATA%\FM27AiAssistant\mcp-token.txt`。另一台电脑使用游戏主机给出的 HTTPS URL、公开证书、校验和及该设备的令牌。核对收到的证书文件 SHA-256，再按客户端支持的方式信任该证书。
3. 传送 `Authorization: Bearer <令牌>`。把令牌保存在客户端支持的密钥设置，回报时只提路径或设置名。使用现有的 MCP 配置、项目、模型和会话管理方式。
4. 调用 `get_status`，核对 `isLoaded`、俱乐部和游戏日期。首次只读验证可以接着调用 `get_squad`。`canConfirmProposals` 表示当前凭据的权限，`canApplyWrites` 表示游戏当下是否可以执行写入。

## 查看和操作存档

- 根据问题按需取数。阵容与赛前战术用 `get_squad` 和 `get_tactics`，球员档案用 `get_player_detail`，比赛中用 `get_live_match_state`，训练用 `get_training_overview`。使用游戏返回的球员 ID、槽位和选项。
- 玩家要改游戏时，先调用相应的 `propose_*`，展示变更前后、目标和提醒。等玩家明确确认这份预览后，用返回的 `proposalId` 和 `previewVersion` 调用 `confirm_proposal`。
- 只有读数和提案权限时，把提案 ID 和预览版本交给有确认权限的客户端。由玩家在那边查看同一份提案并确认。
- `Applied` 表示已核对生效。`PendingInGame` 或 `Unverified` 用 `get_proposal_status` 回读。`Stale` 时重新取数、生成预览并等待新的确认。断线时先查询原提案的结果。

## 连不上时

- 端口未响应时，先确认 FM27 仍在运行，再查游戏电脑的 `%LOCALAPPDATA%\FM27AiAssistant\bootstrap.log` 和 `mcp.log`。重开游戏后重连，再用 `get_status` 核对存档。当次游戏的提案随游戏会话结束。
- HTTP 401 时核对客户端使用了对应设备的令牌。局域网地址变化时，请主机玩家重新授权该设备。
- HTTPS 校验失败时核对主机地址、证书文件和 SHA-256。证书换新时，请主机玩家提供新的公开证书。

授权局域网设备、更新和卸载使用 `fm27-mcp-maintenance`。
