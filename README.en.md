# FM27 AI Assistant

[简体中文](README.md) | **English**

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![FM27](https://img.shields.io/badge/FM27-27.1.1%20%28Build%2026797085%29-blue.svg)](#compatibility--verified-environment)
[![BepInEx](https://img.shields.io/badge/BepInEx-6.0.0--be.791%20IL2CPP-orange.svg)](#built-on--open-source-credits)

**FM27 AI Assistant** is a native in-game AI Assistant Manager mod (BepInEx 6 IL2CPP plugin) for **Football Manager 27**.

No alt-tabbing, no terminal required, and no local build needed for players — connect your own LAN DGX server or any OpenAI-compatible LLM directly inside FM27, converse naturally with live save/squad/tactics/match context, preview before/after changes, confirm before anything is written, and read back the verified in-game state.

---

## Features

- **Native In-Game Entry (Zero Overlap)**: Slim right-edge vertical handle (`28×96`, vertically draggable with saved position, plus `F8` hotkey) that stays completely clear of FM27's top bar and Continue button.
- **Full English & Simplified Chinese Support**: Defaults to `Auto` (automatically follows FM27's display language) or switch live between **English** and **简体中文** inside the **Settings** tab with zero restart required.
- **Bring Your Own Model + 4-Level Thinking Mode**: Configure any OpenAI-compatible endpoint (DGX, vLLM, Ollama, OpenRouter, etc.) inside FM27 with password-masked API Key storage, `Test Connection`, and 4-level thinking depth (`Off` / `Low` / `High` / `Max`) configurable both as a default in Settings and per-turn in Chat.
- **Stage-Aware Suggested Conversations (Inside the Chat View)**: Automatically detects your current phase (Main Menu, Club Management, Pre-Match, Live Match, Post-Match Review, or Double-Gameweek Training), renders configurable (`0–8`) one-click suggestion cards directly inside the chat dialogue, and starts the conversation immediately on click.
- **Preview, Confirm & Readback Safety**:
  - Every proposed pre-match, live-match, or training edit shows a clear before/after diff and rationale first.
  - Pre-apply guards verify save branch identity, player health/eligibility, double-gameweek match & recovery slot conflicts, and live match staleness (if score, lineup, or screen changes, old proposals become `Stale` and prompt a refresh).
  - Live readback distinguishes `PendingInGame`, `Applied`, and `Unverified`, halts remaining steps on partial failure (`PartialStopped`), and protects toggle actions from blind double-submission.
- **Full Management Workflow**:
  - Pre-match lineup & tactical planning (separate In Possession / Out of Possession roles, bench order, live contingency, and missing opponent intel flags)
  - Live match coaching & native `Tactical Tweaks` enable/cancel with readback
  - Rotation, double-gameweek team schedules, and individual training plans
  - Player role fit & recruitment shortlists preserving scout-masked attribute ranges and missing scouting items
  - Staff coverage gaps & workload recommendations preserving textual/numeric attribute granularity
  - Post-match unified timeline correlating applied tweaks with subsequent goals, chances, subs, and red cards
  - Youth, loan, and expiring-contract tracking persisted in **per-save-branch isolated memory** (offline LLM fallback keeps FM27 responsive even when your model server is unreachable).

---

## Quick Install (No Build Required)

> **Players do NOT need .NET SDK or to compile anything.** Download the ready-to-install ZIP from [GitHub Releases](https://github.com/pangzixiang/fm27-ai-assistant/releases/latest).

### 1. Download a Release Archive

From the [Releases page](https://github.com/pangzixiang/fm27-ai-assistant/releases/latest):

- **First-Time Install (Recommended)**: `FM27AiAssistant-vX.Y.Z-win-x64-full.zip` (includes BepInEx `6.0.0-be.791` IL2CPP win-x64 + compiled plugin DLLs + one-click install/disable scripts).
- **Upgrade (BepInEx 6 Already Installed)**: `FM27AiAssistant-vX.Y.Z-plugin-only.zip`.

### 2. Run the One-Click Installer (Windows PowerShell)

1. **Close Football Manager 27** and back up your `.fm` saves (`Documents\Sports Interactive\Football Manager 27\games\`).
2. Extract the downloaded ZIP to any folder.
3. Open PowerShell in the extracted folder and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

The installer automatically locates Steam's `Football Manager 27` folder via `libraryfolders.vdf`. For a custom directory:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -FM27Dir "D:\SteamLibrary\steamapps\common\Football Manager 27"
```

### 3. Launch FM27 & Configure Your Model

1. Launch Football Manager 27 through Steam.
   - **First launch with BepInEx** takes ~1–2 minutes while BepInEx generates IL2CPP interop assemblies (`BepInEx\interop\`). Subsequent launches start normally.
2. Click the slim **AI** handle on the right edge of the window (or press **`F8`**) to open the drawer.
3. Open the **Settings** tab and configure:
   - **API Base URL (OpenAI)**: e.g., `http://192.168.1.123:18002/v1` or any OpenAI-compatible `/v1` endpoint
   - **Model ID**: e.g., `DeepSeek-V4.1-Flash-1017`
   - **API Key**: stored locally in `%LOCALAPPDATA%\FM27AiAssistant\config.json` (masked with `*`, never written into game saves)
   - **Language**: `Auto` (follows FM27), `中文`, or `English`
   - **Default Thinking** (`Off` / `Low` / `High` / `Max`) and **Suggested Prompts (`0–8`)**
4. Click **Save Settings** → **Test Connection**, then switch to **Chat**.

### 4. How to Update (Existing Users)

- **Option A — In-Game Check & One-Click Update (Recommended)**:
  1. Open the assistant inside FM27 → **Settings** → click **Check Updates**.
  2. When a newer release is available, click **Update to vX.Y.Z**. The plugin downloads `plugin-only.zip`, verifies its SHA-256 checksum against `SHA256SUMS.txt`, and arms a background swap helper (never force-killing FM27). Save and exit FM27 normally — the new DLLs are backed up & swapped automatically for your next launch.
- **Option B — Standalone One-Click Updater (`update.ps1`)**:
  With FM27 closed, run:
  ```powershell
  powershell -ExecutionPolicy Bypass -File .\update.ps1
  ```
- **Option C — Manual Upgrade**: Download the latest `FM27AiAssistant-vX.Y.Z-plugin-only.zip`, close FM27, and run `powershell -ExecutionPolicy Bypass -File .\install.ps1 -SkipBepInEx`.
- All update paths preserve your local config (`%LOCALAPPDATA%\FM27AiAssistant`), per-save memory, and FM27 saves untouched.

### 5. Disable or Restore Clean FM27

Close FM27 and run:

```powershell
# Disable mod loader cleanly (renames winhttp.dll & doorstop_config.ini; never touches saves)
powershell -ExecutionPolicy Bypass -File .\disable-mod.ps1

# Re-enable later
powershell -ExecutionPolicy Bypass -File .\enable-mod.ps1
```

---

## Compatibility & Verified Environment

| Component | Verified Target |
| --- | --- |
| OS | Windows 10 / 11 (x64) |
| Game | Steam **Football Manager 27**, AppID `4530370`, Steam Build `26797085`, Version `27.1.1+2511875` |
| Engine | Unity `6000.3.18f1-custom` (IL2CPP x64) |
| Mod Loader | BepInEx `6.0.0-be.791` (Unity IL2CPP win-x64) |
| Languages | English & Simplified Chinese (`Auto` follows FM27's in-game language) |
| Model APIs | Any OpenAI-compatible `/v1/models` + `/v1/chat/completions` API (verified with LAN DGX `DeepSeek-V4.1-Flash-1017`) |

> **Version Note**: Because this mod binds to FM27's internal `SI.Bindable` and `FM.UI` layers via BepInEx 6 IL2CPP, major FM27 updates may require an updated plugin release. If a game update breaks loading, run `disable-mod.ps1` to return to vanilla FM27 immediately.

---

## Built On & Open-Source Credits

This project is released under the **MIT License** and builds upon / references the following open-source projects (see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) for full notices):

- **[BepInEx 6 (Unity IL2CPP)](https://github.com/BepInEx/BepInEx)** (`LGPL-2.1`) — Unity 6 IL2CPP mod loader and runtime interop layer (`6.0.0-be.791` bundled in `win-x64-full`).
- **[farukkavlak/fm-cli](https://github.com/farukkavlak/fm-cli)** (`MIT`) — Reference for FM27 `SI.Bindable` FNV-1a/fmix64 `PathKey` derivation, `FM.UI.ToggleTacticalTweakEvent` live tweak dispatch, `TacticActiveTweaks`/`TacticPendingTweakOps` readback, `27.1` match period binding, and lineup selection dropdown events.
- **[FootballManagerMCP/FootballManagerMCP](https://github.com/FootballManagerMCP/FootballManagerMCP)** (`MIT`) — Reference for FM27 BepInEx 6 IL2CPP plugin setup (`net6.0` on `6.0.0-be.791`), Unity main-thread dispatcher, and `UIDocument` / `SI.Bindable` inspection patterns.

---

## Developer Guide: Building From Source & Releases

### Prerequisites
- `.NET 10 SDK` (`Fm27AiAssistant.Core` and `Fm27AiAssistant.Plugin` target `net6.0` for BepInEx 6 runtime compatibility; tests target `net10.0`).
- Local FM27 installation with BepInEx `6.0.0-be.791` launched once so `BepInEx\interop\*.dll` exists.

### Build & Test

```bash
dotnet build Fm27AiAssistant.slnx -c Release
dotnet test tests/Fm27AiAssistant.Core.Tests/Fm27AiAssistant.Core.Tests.csproj -c Release
```

### Versioning & Release Packaging

- Version is maintained in [Directory.Build.props](Directory.Build.props), [Plugin.cs](src/Fm27AiAssistant.Plugin/Plugin.cs), and [CHANGELOG.md](CHANGELOG.md) using Semantic Versioning (`vMAJOR.MINOR.PATCH`).
- GitHub Actions ([.github/workflows/ci.yml](.github/workflows/ci.yml)) automatically builds `Fm27AiAssistant.Core` and runs all unit tests on every push, PR, and `v*` tag.
- Package local Release archives (`dist/FM27AiAssistant-vX.Y.Z-win-x64-full.zip`, `plugin-only.zip`, and `SHA256SUMS.txt`):

```bash
./scripts/package-release.sh
```

---

## Documentation & Disclaimer

- [Chinese README (简体中文)](README.md)
- [Product Plan & Acceptance Criteria (zh)](PLAN.md)
- [FM27 Integration Research (zh)](RESEARCH.md)
- [Supported Actions & Readback Contract (zh)](docs/ACTIONS_AND_DATA.md)
- [Acceptance Checklist (zh)](docs/ACCEPTANCE_CHECKLIST.md)
- [Development Handoff Log (zh)](HANDOFF.md)

FM27 AI Assistant is an independent community mod and is not affiliated with or endorsed by Sports Interactive or SEGA. Always back up your saves before testing mods.
