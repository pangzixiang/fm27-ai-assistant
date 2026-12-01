# FM27 局域网访问

在运行 Steam FM27 的 Windows 电脑操作。配置写入 `%LOCALAPPDATA%\FM27AiAssistant\mcp.json`，默认关闭。如有多个可用地址，以玩家选择的 Windows 私有网络网卡为准。分别确认游戏电脑和来访电脑的私有 IPv4 地址。

## 授权设备

等玩家保存并退出游戏，用启动 Steam 的同一 Windows 账号执行。写入 Windows 防火墙需要管理员权限，查看状态可直接运行。

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\lan.ps1" -Action Status -FM27Dir "<game>"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\lan.ps1" -Action Enable -FM27Dir "<game>" -ListenAddress "<host IPv4>" -ClientAddress "<client IPv4>"
~~~

默认授权读数、生成提案和查询提案。玩家给该设备确认和取消提案的权限时，追加 `-AllowConfirm`。要修改现有设备权限，使用同一地址重跑相应命令。游戏电脑更换 IP 时，为新地址重新授权并发放新证书。

把命令报告的 HTTPS URL、公开证书和证书文件 SHA-256 交给玩家。该设备令牌保存在命令报告的 `lan-client-*.txt`，请玩家通过可信渠道单独交给对应设备。聊天中只显示令牌路径。来访电脑用 `fm27-mcp-use` 配置 MCP，校验公开证书并先调用 `get_status`。

来访客户端若使用 Windows 当前用户的证书库，确认文件校验和后，在来访电脑上信任该公开证书。[Windows 证书导入](https://learn.microsoft.com/en-us/powershell/module/pki/import-certificate)

~~~powershell
Import-Certificate -FilePath "<已核对的公开证书.cer>" -CertStoreLocation 'Cert:\CurrentUser\Root'
~~~

## 撤销或关闭

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\lan.ps1" -Action Revoke -FM27Dir "<game>" -ClientAddress "<client IPv4>"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\lan.ps1" -Action Disable -FM27Dir "<game>"
~~~

`Revoke` 移除指定地址的授权。`Disable` 关闭局域网监听并撤下项目的防火墙规则，保留授权记录供以后重新开启。玩家下次照常从 Steam 启动 FM27 后，MCP 会使用新配置。
