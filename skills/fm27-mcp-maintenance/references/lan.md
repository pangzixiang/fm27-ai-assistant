# FM27 MCP 网络访问

MCP 在 FM27 运行时默认监听所有 IPv4 接口：`0.0.0.0:5728`。本机用 `http://127.0.0.1:5728/mcp`，同网段的其他电脑直接填 `http://<游戏电脑的 IPv4>:5728/mcp`。不再需要 `mcp.json`、选择网卡或私有地址，也没有地址、子网、Host 或 Origin 校验。

## Windows 防火墙

Windows 防火墙仍可能拦截入站连接。安装脚本在管理员权限下会自动添加或更新规则 `FM27AiAssistant-MCP`，允许 TCP `5728`，配置文件为 `Any`，来源地址为 `Any`。

查看、重新添加或移除规则：

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\lan.ps1" -Action Status -FM27Dir "<game>"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\lan.ps1" -Action Enable -FM27Dir "<game>"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\lan.ps1" -Action Disable -FM27Dir "<game>"
~~~

`Enable` 和 `Disable` 需要管理员权限。旧的 `FM27AiAssistant-MCP-LAN` 规则会在启用时移除。游戏运行时也可以修改防火墙规则；MCP 地址在下次启动时仍然有效。
