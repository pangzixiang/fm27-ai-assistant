# FM27 局域网访问

在运行 Steam FM27 的 Windows 电脑操作。配置写入 `%LOCALAPPDATA%\FM27AiAssistant\mcp.json`，默认关闭。选择游戏电脑在 Windows 私有网络上的 IPv4 地址。开启后，该网段内的电脑可以用同一个 HTTP 地址访问整套 MCP 工具。

## 开启局域网

等玩家保存并退出游戏，用启动 Steam 的同一 Windows 账号执行。写入 Windows 防火墙需要管理员权限，查看状态可直接运行。

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\lan.ps1" -Action Status -FM27Dir "<game>"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\lan.ps1" -Action Enable -FM27Dir "<game>" -ListenAddress "<host IPv4>"
~~~

把命令报告的 HTTP 地址交给玩家。来访电脑用 `fm27-mcp-use` 在 Agent 客户端填入地址，再调用 `get_status`。从启用了局域网的 v0.5.1 升级时，重跑开启命令刷新防火墙规则，并把来访客户端的地址换成 HTTP。游戏电脑更换 IP 时，用新地址重跑开启命令。

## 关闭局域网

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\lan.ps1" -Action Disable -FM27Dir "<game>"
~~~

`Disable` 关闭局域网监听并撤下项目的防火墙规则。玩家下次照常从 Steam 启动 FM27 后，MCP 会使用新配置。
