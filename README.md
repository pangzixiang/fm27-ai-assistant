# FM27 AI 助教 (FM27 AI Assistant)

**简体中文** | [English](README.en.md)

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![FM27](https://img.shields.io/badge/FM27-27.1.1%20%28Build%2026797085%29-blue.svg)](#兼容性与实测版本)
[![BepInEx](https://img.shields.io/badge/BepInEx-6.0.0--be.791%20IL2CPP-orange.svg)](#基于与致谢的开源项目)

**FM27 AI 助教**是一款运行在《Football Manager 27》游戏内的原生 AI 助理教练模组（BepInEx 6 IL2CPP 插件）。

无需切屏、无需命令行，也不需要玩家自己编译代码——直接在 FM27 界面内连接你自己的本地 DGX 或任意 OpenAI 兼容大模型，根据当前存档、球队、战术与比赛实况进行自然语言对话，在预览前后对比并经你确认后应用游戏设置并回读实际结果。

---

## 它能做什么

- **双层执教偏好（全局 `AGENTS.md` + 本档优先覆盖）与卡片化记忆管理**：
  - 全局执教原则固定落盘于 `%LOCALAPPDATA%\FM27AiAssistant\AGENTS.md`（支持在主菜单或任意存档通过自然语言写入、游戏内卡片增删与原文编辑，或使用外部文本编辑器修改并即时生效）。
  - 当前存档偏好与自由备注严格按 `SaveBranchKey` 隔离，同主题冲突时**本档偏好优先于全局 `AGENTS.md`**。
  - 「存档记忆」页签采用深色 5 卡片布局（全局 `AGENTS.md`、当前存档与本档偏好、已应用操作与回读、青训/外租/续约跟踪、提案与滚动摘要），支持作用域切换、逐条编辑/删除与原文编辑。
- **全阶段主动建议推送、独立「建议」页签与一键确认应用（默认开启）**：
  - 默认 `ProactiveAdviceMode = "all"`，覆盖比赛日比分变化/红牌/半场/教练席提示/下半场体能下降/黄牌逼抢风险，以及免切页全局事件（收件箱未读、伤病、停赛、合同到期、外租观察）与进页轻建议（球员档案、招募列表、职员库、训练日历）；可在设置页切为「仅比赛中」或「关闭」。
  - 主动建议集中在 **「建议」页签**，可忽略或原地确认应用。「到对话继续」会预填追问草稿，发送前可以编辑。未读数显示在建议页签及收起的入口上，进入建议页后清零。
  - 抽屉收起时仍会弹出 340px 半透明浮条（12 秒自动收起、悬停暂停）；主动推送的思考深度可独立配置（默认「关闭」以保证秒级响应），离线时自动退化为本地确定性规则提案，且始终经玩家确认与 `Stale` 护栏保护。
- **游戏内原生 ReAct Agent（17 个工具 + 6 个双语内置 Skills + 本地 Markdown 扩展）**：
  - 每轮仅注入轻量世界头（冷读 `< 10 ms` / 预热 `~0.35 ms`），模型按需调用工具查询战术、阵容、全知球员档案、对手情报、赛程积分、实时赛况、训练日历、收件箱与预警、职员与预算、球探报名和存档记忆。
  - `get_inbox_and_alerts` 免切页读取未读消息计数、伤病、停赛、外租和招募目标。比赛日可在助教内预览、确认启用或停用一名场上球员的个人微调，并核对游戏内状态。
  - 内置 6 个双语执教 Skill（开荒体检、赛前备战、临场指挥、双赛周训练负荷、阵容与合同、赛后复盘），支持玩家在 `%LOCALAPPDATA%\FM27AiAssistant\skills\*.md` 中自定义扩展，无需重新编译插件。
  - 默认 `auto` 模式自动探测模型工具调用能力；遇到不支持 `tools` 的兼容接口时自动无缝降级到传统上下文模式（也可在设置中手动切为「兼容模式」）。
- **精简 4 页签原生界面 + 流式思考 + 对话内联确认卡**：
  - 窗口最右侧贴边竖向拉手（`28×96`，支持上下拖动并记忆位置，支持 `F8` 快捷键），自动使用 FM27 原生中文字体渲染；抽屉顶栏为 **「对话」/「建议」/「存档记忆」/「模型设置」** 四页签，支持宽屏/标准切换与 Enter 发送。
  - 新增免切页全知球员档案：47 项显性技术/精神/身体/门将属性、14 项位置能力、性格、疲劳、伤病风险、感知潜力、最佳有球/无球角色与身价区间。
  - 设置页新增 **「IGE 隐藏数据：开/关」**：开启且 FM27 In-Game Editor 可用时，额外读取全部 13 项隐藏属性与精确 CA/PA；关闭或未安装 IGE 时自动降级，隐藏属性按“未知”处理，不显示虚假的 `0/20`。
  - 实时 SSE 流式展示思考过程、工具调用胶囊（执行中/已完成与耗时）及原生 Markdown 排版；所有游戏修改提案直接以 **「✓ 确认并应用 / 回读核对 / 取消」** 交互卡片渲染在对话回复底部，无需切页即可原地确认并查看实机回读。
- **四层上下文管理与滚动压缩**：支持对话内「新对话」清空上下文（保留偏好与跟踪）、实时 Token 预算指示，以及长对话自动后台滚动摘要压缩。
- **自选模型、双语与思考模式**：支持任意 OpenAI 兼容 API（如本机/局域网 DGX、vLLM、Ollama、OpenRouter 等），内置中英双语（`Auto` 自动跟随 FM27 显示语言，设置页切换即时生效）与四档思考模式（`关闭` / `低` / `高` / `极高`）；按当前阶段在对话框内展示可配置数量（`0–8` 条）的一键推荐对话卡片。
- **严格读写安全边界与实机回读**：
  - 只读工具自动取数；任何修改 FM27 的操作一律先经 `propose_*` 暂存提案并展示前后对比，绝不静默写入游戏。
  - 执行前校验存档分支、球员伤停/资格、双赛周比赛与恢复/休息保护槽冲突、比赛比分/阵容/页面漂移（变更则判 `Stale` 拦截）；执行后回读游戏实际状态（明确区分 `待生效` / `已生效` / `无法确认`），多步失败即停余项并回读（`PartialStopped`）。
- **覆盖完整执教链路（均已在 FM27 `27.1.1` 实机验收通过）**：
  - 赛前排阵与向导自动化（战术/定位球初始化向导、有球/无球阵型职责与 11 首发/9 替补读回、对手缺项标注）
  - 临场交流与原生微调（`Tactical Tweaks` 启用/待生效/生效/取消停用与比分漂移防护）
  - 轮换、团队周课表与个人训练。团队周课表支持免切页读取和确认后修改，回读原生日历，保护比赛、旅途、恢复和休息时段。
  - 球员有球/无球角色适配、引援筛选（保留球探遮蔽属性区间与待侦察项）与职员编制缺口分析
  - 赛后时间线复盘（关联已应用调整与进球、换人、xG 等原生数据）
  - 青训、外租与到期合同跟踪 + **按实际加载存档文件严格隔离的多分支记忆**（模型离线时自动降级，不影响游戏）。

---

## 怎么安装（普通玩家：无需自己编译）

> **普通玩家直接下载 [GitHub Releases](https://github.com/pangzixiang/fm27-ai-assistant/releases) 中已构建好的安装包即可，不需要安装 .NET SDK。**

### 1. 下载 Release 安装包

前往本仓库的 [Releases 页面](https://github.com/pangzixiang/fm27-ai-assistant/releases/latest) 下载：

- **首次安装（推荐）**：`FM27AiAssistant-vX.Y.Z-win-x64-full.zip`（已内置 BepInEx `6.0.0-be.791` IL2CPP win-x64 + 插件 + 安装/禁用脚本，离线可用，无需额外下载 BepInEx）。
- **已装过 BepInEx 6 的升级用户**：`FM27AiAssistant-vX.Y.Z-plugin-only.zip`（仅含最新插件 DLL 与脚本）。

### 2. 一键安装（Windows PowerShell）

1. **先关闭《Football Manager 27》**，建议备份你的 `.fm` 存档（位于 `文档\Sports Interactive\Football Manager 27\games`）。
2. 将下载的 ZIP 解压到任意文件夹（不要解压到受保护的系统目录）。
3. 在解压目录打开 PowerShell，执行：

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

脚本会自动扫描 Steam 库定位 `Football Manager 27`（若你的游戏在非标准路径，可手动指定）：

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -FM27Dir "C:\Games\Football Manager 27"
```

### 3. 启动 FM27 并配置模型

1. 从 Steam 正常启动 FM27。
   - **首次安装 BepInEx** 启动时会生成 IL2CPP 互操作程序集（`BepInEx\interop`，约 180+ 个 DLL），耗时约 1–2 分钟，期间窗口可能短暂停顿，属正常现象；后续启动即恢复秒开。
2. 进入游戏后，点击屏幕最右侧的 **「AI 助教」** 竖向贴边拉手（或按 **`F8`**）展开面板。
3. 切到 **「模型设置」** 页签，填入：
   - **API 地址**：例如 `http://192.168.1.123:18002/v1` 或其他 OpenAI 兼容地址
   - **模型 ID**：例如 `DeepSeek-V4.1-Flash-1017`
   - **API Key**：你的接口密钥（已保存时以 `*` 密码遮罩显示，仅存在本机 `%LOCALAPPDATA%\FM27AiAssistant\config.json`，不写入游戏存档）
   - **默认思考模式**与**推荐对话数量 (0-8)**
4. 点「测试连接」验证当前输入，点「保存配置」保留设置，然后切到「对话」。

### 手柄与诊断

- **FM 原生手柄光标**。按一下左摇杆（L3）切到光标模式，用左摇杆移动光标，按 A 点击右侧「AI 助教」、页签或「关闭」。光标停在助教内容区时，右摇杆滚动该区域。
- **助教焦点导航**。面板打开时，再按一下 L3 切到焦点模式。方向键或左摇杆选按钮，肩键切页，右摇杆滚动，A 确认，B 收起并把控制交回 FM。再按一下 L3 可回到光标模式。
- 在 FM 的手柄焦点模式下，当前页面的 R3 没有被 FM 占用时，可长按右摇杆（R3）约 0.65 秒直接开关助教。战术、表格等页面如果已把 R3 分给原生操作，可用 FM 光标点击入口，也可按 F8。

流式答复期间可以向上翻阅，滚回底部后继续跟随。外部球员只有数字 ID 且当前未被游戏加载时，可以同时提供 FM27 中显示的准确姓名。助教会核对原生搜索结果的姓名和 ID。

在设置页点「打开诊断日志」，或打开 `%LOCALAPPDATA%\FM27AiAssistant\logs`。当前日志为 `assistant.log`，轮换文件为 `assistant.log.1` 和 `assistant.log.2`。日志包含构建标识、关键操作、结果和异常类型。发生硬崩时可查看该会话的最后一行及日志内列出的 FM27、Unity 与 BepInEx 崩溃文件位置。

### 4. 如何更新（已安装用户）

- **方式 A：游戏内一键检查与更新（推荐）**
  1. 在 FM27 中打开助教面板 → **「模型设置」** → 点击 **「检查更新」**。
  2. 检测到新版本后点击 **「一键更新」**：插件会自动下载轻量升级包并校验 `SHA-256`，然后静默待命（**绝不强杀游戏丢存档**）；当你正常保存存档并关闭 FM27 后，后台脚本会自动备份旧版 DLL 并完成替换，下次启动即生效。
- **方式 B：游戏外一键脚本更新**
  关闭 FM27 后，在解压目录运行：
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\update.ps1
  ```
- **方式 C：手动升级**：下载新版 `FM27AiAssistant-vX.Y.Z-plugin-only.zip`，关闭 FM27 后运行 `powershell -ExecutionPolicy Bypass -File .\install.ps1 -SkipBepInEx`。
- 以上所有更新方式均保留你原有的模型配置（`%LOCALAPPDATA%\FM27AiAssistant`）、分存档记忆和 FM27 存档文件。

### 5. 临时禁用模组 / 彻底恢复纯净游戏

关闭 FM27 后，在安装脚本目录执行：

```powershell
# 临时禁用模组（仅重命名 winhttp.dll 与 doorstop_config.ini，不触碰任何存档与配置）
powershell -ExecutionPolicy Bypass -File .\disable-mod.ps1

# 需要时重新启用
powershell -ExecutionPolicy Bypass -File .\enable-mod.ps1
```

---

## 兼容性与实测版本

| 项目 | 实测环境 / 支持范围 |
| --- | --- |
| 操作系统 | Windows 10 / 11 (x64) |
| 游戏平台与版本 | Steam 版《Football Manager 27》，AppID `4530370`，Steam Build `26797085`，版本 `27.1.1+2511875` |
| 游戏引擎 | Unity `6000.3.18f1-custom` (IL2CPP x64) |
| 模组加载器 | BepInEx `6.0.0-be.791` (Unity IL2CPP win-x64) |
| 实测界面语言 | 简体中文（`schinese` / `chinese`），兼容其他语言 |
| 模型接口 | 任意 OpenAI 兼容 `/v1/models` + `/v1/chat/completions` 接口（已实测局域网 DGX `DeepSeek-V4.1-Flash-1017`） |

> **版本兼容说明**：本模组依赖 BepInEx 6 IL2CPP 及 FM27 的内部 `SI.Bindable` / `FM.UI` 绑定结构。若 FM27 推送大版本更新导致绑定字段或 UI 节点变化，请先禁用模组保证正常游戏，再升级到适配新版本的 Release。

---

## 基于与致谢的开源项目

本项目为独立社区开源项目（MIT 许可证），在设计与实现中基于或参考了以下开源项目（完整许可声明见 [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)）：

- **[BepInEx 6 (Unity IL2CPP)](https://github.com/BepInEx/BepInEx)**（`LGPL-2.1`）— 提供 Unity 6 IL2CPP 插件加载器与运行时互操作层，`win-x64-full` 完整发行包内含 `6.0.0-be.791`。
- **[farukkavlak/fm-cli](https://github.com/farukkavlak/fm-cli)**（`MIT`）— 参考了 FM27 `SI.Bindable` 的 FNV-1a/fmix64 路径哈希算法、`FM.UI.ToggleTacticalTweakEvent` 赛中微调派发、`TacticActiveTweaks`/`TacticPendingTweakOps` 回读、`27.1` 比赛阶段字段及选人下拉列表触发方式。
- **[FootballManagerMCP/FootballManagerMCP](https://github.com/FootballManagerMCP/FootballManagerMCP)**（`MIT`）— 参考了 FM27 BepInEx 6 IL2CPP 插件工程配置（`net6.0` + `BepInEx 6.0.0-be.791`）、Unity 主线程调度器及 `UIDocument` / `SI.Bindable` 读写模式。

---

## 开发者指南：从源码构建与版本发布

如果你要二次开发或自行打包 Release：

### 环境要求
- `.NET 10 SDK`（`Fm27AiAssistant.Core` 与 `Fm27AiAssistant.Plugin` 均面向 `net6.0` 以匹配 BepInEx 6 运行时；测试项目面向 `net10.0`）。
- 已安装 BepInEx `6.0.0-be.791` 且至少启动过一次（已生成 `BepInEx\interop\*.dll`）的本地 FM27 目录。

### 编译与测试

```bash
# 编译整个解决方案（自动探测 D:\SteamLibrary 或传 -p:FM27Dir="..."）
dotnet build Fm27AiAssistant.slnx -c Release

# 运行全部单元测试（若本地存在 DGX 密钥会自动附带实连测试）
dotnet test tests/Fm27AiAssistant.Core.Tests/Fm27AiAssistant.Core.Tests.csproj -c Release
```

### 版本管理与打包 Release

- 版本号统一维护在 [Directory.Build.props](Directory.Build.props)（`<Version>`）、[Plugin.cs](src/Fm27AiAssistant.Plugin/Plugin.cs)（`Plugin.Version`）和 [CHANGELOG.md](CHANGELOG.md)，采用语义化版本（`vMAJOR.MINOR.PATCH`）。
- 本地生成发行压缩包与校验和（输出至 `dist/`，含 `win-x64-full.zip`、`plugin-only.zip` 与 `SHA256SUMS.txt`）：

```bash
./scripts/package-release.sh
```

- 仓库内置 GitHub Actions（[.github/workflows/ci.yml](.github/workflows/ci.yml)），每次推送 `main`、PR 或发布 `v*` Tag 时自动执行 `Fm27AiAssistant.Core` 编译与单元测试。

---

## 更多文档与免责声明

- [完整首版方案与验收条件](PLAN.md)
- [FM27 集成调研与先例证据](RESEARCH.md)
- [支持动作、参数与回读契约](docs/ACTIONS_AND_DATA.md)
- [验收清单与实机记录](docs/ACCEPTANCE_CHECKLIST.md)
- [开发交接记录](HANDOFF.md)

本项目为非官方社区模组，与 Sports Interactive 或 SEGA 无任何关联，请在使用前备份存档。
