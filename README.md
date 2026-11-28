# FM27 AI 助教 (FM27 AI Assistant)

**简体中文** | [English](README.en.md)

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![FM27](https://img.shields.io/badge/FM27-27.1.1%20%28Build%2026797085%29-blue.svg)](#兼容性与实测版本)
[![BepInEx](https://img.shields.io/badge/BepInEx-6.0.0--be.791%20IL2CPP-orange.svg)](#基于与致谢的开源项目)

**FM27 AI 助教**是一款运行在《Football Manager 27》游戏内的原生 AI 助理教练模组（BepInEx 6 IL2CPP 插件）。

无需切屏、无需命令行，也不需要玩家自己编译代码——直接在 FM27 界面内连接你自己的本地 DGX 或任意 OpenAI 兼容大模型，根据当前存档、球队、战术与比赛实况进行自然语言对话，在预览前后对比并经你确认后应用游戏设置并回读实际结果。

---

## 它能做什么

- **游戏内原生入口（不遮挡顶栏与「继续」按钮）**：窗口最右侧贴边竖向拉手（`28×96`，支持按住上下拖动并记忆位置，支持 `F8` 快捷键），自动使用 FM27 原生中文字体渲染，支持简体中文无方块。
- **自选模型与思考模式**：在游戏内「模型设置」页配置任意 OpenAI 兼容 API（如本机/局域网 DGX、vLLM、Ollama、OpenRouter 等），支持四档思考模式（`关闭` / `低` / `高` / `极高`），模型设置可存默认值，对话页也可按单轮随时切换。
- **按当前阶段动态推荐对话**：自动识别当前阶段（主菜单 / 存档日常管理 / 赛前备战 / 临场指挥 / 赛后复盘 / 双赛周训练），推荐数量可在设置中自由配置（`0–8` 条），点击推荐问题即刻开始对话。
- **确认后应用与状态回读**：所有修改先在「预览与确认」展示变更前后对比与依据；执行前校验存档分支、球员伤停/资格、双赛周比赛与恢复时段冲突、比赛比分/阵容/页面漂移（变更则判 `Stale` 要求刷新）；执行后回读游戏实际状态（明确区分 `待生效` / `已生效` / `无法确认`），多步失败即停余项并回读（`PartialStopped`），防止重复翻转开关。
- **覆盖完整执教链路**：
  - 赛前排阵（有球/无球阵型职责、首发/替补与临场变阵预案，标出对手情报缺失项）
  - 临场交流与原生微调（`Tactical Tweaks` 启用/取消与回读）
  - 轮换、团队周课表与个人训练（双赛周防冲突）
  - 球员有球/无球角色适配、引援筛选（保留球探遮蔽属性区间与待侦察项）
  - 职员岗位缺口与分工（保留文字/数字属性粒度）
  - 赛后时间线复盘（关联已应用调整与后续进球/机会/换人/红牌）
  - 青训、外租与到期合同跟踪
  - **分存档分支隔离记忆**：按俱乐部 + 存档文件 + 分支指纹独立保存偏好、方案、操作与跟踪事项；模型服务离线时自动降级保护，不影响正常游玩。

---

## 怎么安装（普通玩家：无需自己编译）

> **普通玩家直接下载 [GitHub Releases](https://github.com/pangzixiang/fm27-ai-assistant/releases) 中已构建好的安装包即可，不需要安装 .NET SDK。**

### 1. 下载 Release 安装包

前往本仓库的 [Releases 页面](https://github.com/pangzixiang/fm27-ai-assistant/releases/latest) 下载：

- **首次安装（推荐）**：`FM27AiAssistant-vX.Y.Z-win-x64-full.zip`（已内置 BepInEx `6.0.0-be.791` IL2CPP win-x64 + 插件 + 安装/禁用脚本，离线可用，无需额外下载 BepInEx）。
- **已装过 BepInEx 6 的升级用户**：`FM27AiAssistant-vX.Y.Z-plugin-only.zip`（仅含最新插件 DLL 与脚本）。

### 2. 一键安装（Windows PowerShell）

1. **先关闭《Football Manager 27》**，建议备份你的 `.fm` 存档（位于 `文档\Sports Interactive\Football Manager 27\games\`）。
2. 将下载的 ZIP 解压到任意文件夹（不要解压到受保护的系统目录）。
3. 在解压目录打开 PowerShell，执行：

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

脚本会自动扫描 Steam 库定位 `Football Manager 27`（若你的游戏在非标准路径，可手动指定）：

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -FM27Dir "D:\SteamLibrary\steamapps\common\Football Manager 27"
```

### 3. 启动 FM27 并配置模型

1. 从 Steam 正常启动 FM27。
   - **首次安装 BepInEx** 启动时会生成 IL2CPP 互操作程序集（`BepInEx\interop\`，约 180+ 个 DLL），耗时约 1–2 分钟，期间窗口可能短暂停顿，属正常现象；后续启动即恢复秒开。
2. 进入游戏后，点击屏幕最右侧的 **「AI 助教」** 竖向贴边拉手（或按 **`F8`**）展开面板。
3. 切到 **「模型设置」** 页签，填入：
   - **API 地址**：例如 `http://192.168.1.123:18002/v1` 或其他 OpenAI 兼容地址
   - **模型 ID**：例如 `DeepSeek-V4.1-Flash-1017`
   - **API Key**：你的接口密钥（已保存时以 `*` 密码遮罩显示，仅存在本机 `%LOCALAPPDATA%\FM27AiAssistant\config.json`，不写入游戏存档）
   - **默认思考模式**与**推荐对话数量 (0-8)**
4. 点击 **「保存配置」** → **「测试连接」**，确认返回可用模型与延迟后，即可切回 **「对话」** 页开始使用。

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
