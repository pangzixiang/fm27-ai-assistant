# 让 Agent 安装 FM27 MCP

把下面整段复制给能访问本机 Windows 的 Agent。使用本地安装包时，把 ZIP 和同批的 SHA256SUMS.txt 一起提供给它。

~~~text
请在这台 Windows 电脑上安装 FM27 AI Assistant 的 MCP 和接口插件，并核对安装结果。

优先用我提供的 Windows x64 完整 ZIP 和同批 SHA256SUMS.txt。如果我没有提供文件，从 https://github.com/pangzixiang/fm27-ai-assistant/releases 选择 MCP 正式完整包 FM27AiAssistant-v*-win-x64-full.zip（v0.5.3 或更新）及同一发行版的 SHA256SUMS.txt。找不到这一对文件时，告诉我缺少哪些文件。

用 Windows PowerShell 的 Get-FileHash 核对 ZIP 的 SHA-256，匹配 ZIP 的完整文件名。校验成功后解压到临时目录，检查 install.ps1、version.txt、bootstrap/Fm27AiAssistant.Bootstrap.dll、mcp/Fm27AiAssistant.Mcp.exe，以及 skills 目录里的 fm27-mcp-use、fm27-mcp-maintenance、fm27-tactical-coaching 和 fm27-career-project。

使用我给的 Steam FM27 路径，或让包内 install.ps1 识别。如果有多个安装位置且无法确定，请先问我。游戏正在运行时，请等我保存并自行退出。然后在 Windows 运行 powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<解压目录>\install.ps1"。路径明确时追加 -FM27Dir "<FM27 游戏目录>"。

核对 BepInEx\plugins\Fm27AiAssistant\Fm27AiAssistant.Plugin.dll，并检查 BepInEx\fm27-mcp 里的 version.txt、Fm27AiAssistant.Mcp.exe 和 Skills 目录。报告安装目录、版本、SHA-256 校验结果和已安装的 Skill 路径。我的 Agent 项目若已有 Skills 目录，可按现有方式导入完整的 fm27-mcp-use 和 fm27-mcp-maintenance 文件夹，需要战术复盘和生涯项目初始化时也导入 fm27-tactical-coaching 和 fm27-career-project。其他情况请给我安装后的 Skill 路径，由我选择导入位置。

我会按平常的方式在 Steam 打开 FM27。本机 MCP 地址是 http://127.0.0.1:5728/mcp，传输类型为 Streamable HTTP。只有我要求配置当前 Agent 项目时，才按该客户端的方式填入这个地址。
~~~

## 第一次连上存档

从 Steam 打开游戏并载入存档后，把这段交给 Agent。

~~~text
我已启动 FM27 并载入存档。请用 fm27-mcp-use 在当前 Agent 项目里连接 FM27 MCP。用 get_status 核对俱乐部和游戏日期，再读我的阵容。只报告连接和读数结果。
~~~

之后可以说「给我看下一场比赛的阵容」，或「先预览把某位球员换上场」。[使用 Skill](skills/fm27-mcp-use/SKILL.md)

MCP 默认监听所有 IPv4 接口。其他电脑直接填入 `http://<游戏电脑 IPv4>:5728/mcp`。如果 Windows 防火墙拦截，安装脚本在管理员权限下会添加规则；也可以用维护 Skill 检查或重新添加。更新或卸载也用同一份维护 Skill。[维护 Skill](skills/fm27-mcp-maintenance/SKILL.md)
