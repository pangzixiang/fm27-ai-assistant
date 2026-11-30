# 让 Agent 安装 FM27 MCP

把下面整段复制给能访问本机 Windows 的 Agent。使用本地安装包时，把 ZIP 和同批的 SHA256SUMS.txt 一起提供给它。

~~~text
请在这台 Windows 电脑上安装 FM27 AI Assistant 的 MCP 和接口插件，并核对安装结果。

优先用我提供的 Windows x64 完整 ZIP 和同批 SHA256SUMS.txt。如果我没有提供文件，从 https://github.com/pangzixiang/fm27-ai-assistant/releases 选择包含 MCP 的正式完整包 FM27AiAssistant-v*-win-x64-full.zip（v0.5.0 或更新）及同一发行版的 SHA256SUMS.txt。找不到这一对文件时，告诉我缺少哪些文件。

用 Windows PowerShell 的 Get-FileHash 核对 ZIP 的 SHA-256。对账时匹配 ZIP 的完整文件名。校验成功后解压到临时目录，确认有 install.ps1、version.txt、bootstrap/Fm27AiAssistant.Bootstrap.dll、mcp/Fm27AiAssistant.Mcp.exe 和 skills/fm27-mcp-maintenance/SKILL.md。

使用我给的 Steam FM27 路径，或让包内 install.ps1 识别。如果有多个安装位置且无法确定，请先问我。游戏正在运行时，请等我保存并自行退出。然后在 Windows 运行 powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<解压目录>\install.ps1"。路径明确时追加 -FM27Dir "<FM27 游戏目录>"。

核对 BepInEx\plugins\Fm27AiAssistant\Fm27AiAssistant.Plugin.dll，并检查 BepInEx\fm27-mcp 里的 version.txt、Fm27AiAssistant.Mcp.exe 和 skills\fm27-mcp-maintenance\SKILL.md。报告安装目录、版本、SHA-256 校验结果和维护 Skill 的完整路径。我的 Agent 项目若已有 Skills 目录，可按它现有的方式添加整份 fm27-mcp-maintenance 文件夹。其他情况请给我安装后的 Skill 路径，由我选择导入位置。

我会按平常的方式在 Steam 打开 FM27。MCP 地址是 http://127.0.0.1:5728/mcp，传输类型为 Streamable HTTP。只有我要求配置当前 Agent 项目时，才按该客户端的方式接入。游戏首次启动 MCP 后会生成 %LOCALAPPDATA%\FM27AiAssistant\mcp-token.txt，将其中的值用作 Authorization: Bearer 请求头。只报告令牌文件路径。
~~~

安装后，在支持 Skills 的客户端中使用 `fm27-mcp-maintenance`，然后说「更新 FM27 MCP」或「卸载 FM27 MCP」。也可以把已安装的 Skill 文件路径交给 Agent 读取。[维护 Skill](skills/fm27-mcp-maintenance/SKILL.md)
