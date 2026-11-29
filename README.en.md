# FM27 AI Assistant

[简体中文](README.md) | **English**

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![FM27](https://img.shields.io/badge/FM27-27.1.1%20%28Build%2026797085%29-blue.svg)](#compatibility--verified-environment)
[![BepInEx](https://img.shields.io/badge/BepInEx-6.0.0--be.791%20IL2CPP-orange.svg)](#built-on--open-source-credits)

**FM27 AI Assistant** is a native in-game AI Assistant Manager mod (BepInEx 6 IL2CPP plugin) for **Football Manager 27**.

No alt-tabbing, no terminal required, and no local build needed for players — connect your own LAN DGX server or any OpenAI-compatible LLM directly inside FM27, converse naturally with live save/squad/tactics/match context, preview before/after changes, confirm before anything is written, and read back the verified in-game state.

---

## Features

- **Dual-Layer Coaching Preferences (Global `AGENTS.md` + Save-Scoped Override) & Card-Based Memory Tab**:
  - Stores cross-save coaching rules in `%LOCALAPPDATA%\FM27AiAssistant\AGENTS.md` (editable via natural-language chat even from the Main Menu, in-game rule cards / raw Markdown editor, or any external text editor with immediate effect).
  - Keeps per-save preferences and notes strictly isolated by `SaveBranchKey`, with **save preferences overriding global rules** on any conflict.
  - Features a 5-card **Memory** tab (**Global `AGENTS.md`**, **Current Save & Preferences**, **Applied Actions & Readbacks**, **Youth / Loan / Contract Watchlist**, and **Proposals & Summary**) with scope switching and per-rule edit/delete controls.
- **All-Stage Proactive Advice, Dedicated Suggestions Tab & One-Click Confirm (Enabled by Default)**:
  - Defaults to `ProactiveAdviceMode = "all"`, covering live match score/red-card/half-time/dugout-hint/fatigue/yellow-card triggers, plus global no-page events (unread inbox, injuries, bans, contract expiry, loan watch) and on-screen light advice (player card, recruitment list, staff database, training calendar); switchable in Settings to `Match Only` or `Off`.
  - Proactive cards appear in **Suggestions**. The handle and tab show the unread count. **Discuss in chat** fills an editable draft.
  - When the drawer is collapsed, a translucent `340px` toast card still appears (hover-pausing, `12s` auto-hide); proactive thinking depth is independently configurable (default `Off`), with deterministic offline fallback and full `Stale` protection.
- **Native In-Game ReAct Agent (17 Tools + 6 Bilingual Skills + Custom Markdown Skills)**:
  - Injects only a lightweight world header per turn (`< 10ms` cold / `~0.35ms` warm). The model calls tools as needed to query tactics, squad, omniscient player profiles, opponent intel, schedule and standings, live match state, training calendar, inbox and alerts, staff and finances, scouting and registration, and save memory.
  - `get_inbox_and_alerts` reads unread counts, injuries, bans, loans, and recruitment targets without switching pages. On match day, you can preview and confirm applying or removing an individual tweak for an on-pitch player, then check the result in the assistant.
  - Ships with 6 built-in bilingual coaching skills (`new-save-onboarding`, `prematch-prep`, `live-match-director`, `training-load-manager`, `squad-and-contracts`, `postmatch-review`), and supports user-defined Markdown skills in `%LOCALAPPDATA%\FM27AiAssistant\skills\*.md` with no recompilation required.
  - Defaults to `Auto` agent mode with automatic fallback to the grounded legacy prompt flow for OpenAI-compatible models that do not support `tools` (also switchable manually in Settings).
- **Streamlined 4-Tab Native UI + Streaming Tool Trace + In-Chat Confirmation Cards**:
  - Slim right-edge vertical handle (`28×96`, vertically draggable with saved position, plus `F8` hotkey) with zero overlap on FM27's top bar and Continue button.
  - Drawer with **4 tabs**: **Chat**, **Suggestions**, **Memory**, and **Settings**, featuring wide/standard toggle, Enter-to-send, live SSE streaming for thinking (`reasoning_content`) and replies, real-time tool-call capsules with durations, collapsible traces, and native Markdown rendering.
  - Adds a no-page omniscient player profile: **47 explicit** technical/mental/physical/Goalkeeping attributes, **14 positional abilities**, personality, fatigue, injury risk, perceived potential, best IP/OOP roles and value/star ranges.
  - Adds **Settings → IGE data: On/Off**. When the FM27 In-Game Editor is active, the profile also returns **all 13 hidden attributes** and **exact CA/PA**; when disabled or unavailable, those fields are omitted and the profile degrades gracefully instead of showing false `0/20` ratings.
  - Every proposed game change renders directly inside the chat reply bubble or Suggestions card as an interactive **Confirm & Apply / Recheck / Cancel** card with live readback results.
- **4-Layer Context Management**: Includes in-chat **New Chat** reset (preserving save preferences & watchlists), live token meter, history compaction, and automatic background rolling conversation summarization.
- **Full Bilingual UI, Bring Your Own Model & 4-Level Thinking Mode**: Defaults to `Auto` language (follows FM27) or switches live between **English** and **简体中文**; supports any OpenAI-compatible endpoint (DGX, vLLM, Ollama, OpenRouter, etc.), password-masked API Key storage, 4-level thinking depth (`Off` / `Low` / `High` / `Max`), and stage-aware one-click suggestion cards (`0–8`) directly inside the chat view.
- **Strict Read/Write Safety & Verified FM27 `27.1.1` Readback**:
  - Read-only tools execute seamlessly inside the ReAct loop; all FM27 writes go through `propose_*` staging with before/after diffs and require explicit player confirmation.
  - Pre-apply guards verify save branch identity, player health/eligibility, double-gameweek match & recovery/rest slot protection, and live match staleness (`Stale` on score/lineup/screen drift).
  - Live readback distinguishes `PendingInGame`, `Applied`, and `Unverified`, halts on partial failure (`PartialStopped`), and protects toggles from double-submission.
- **End-to-End Coaching Workflow (Live-Verified on FM27 `27.1.1`)**:
  - Pre-match lineup, tactics & set-pieces setup wizards, In/Out-of-Possession roles, 11 starters + 9 bench, and missing opponent intel markers
  - Live match coaching & native `Tactical Tweaks` enable, pending/active readback, stale-score guard, and cancel/disable
  - Rotation, double-gameweek team calendar writes, and individual training focus writes with native readback
  - Player role fit, scout-masked attribute range preservation, staff coverage gaps, post-match unified timeline (goals, subs, xG), and youth/loan/contract tracking in **strictly isolated per-save-file memory**.

---

On the verified FM27 build, off-screen changes to team training use the native calendar and require confirmation. Match, travel, recovery, and rest slots are protected.

## Quick Install (No Build Required)

> **Players do NOT need .NET SDK or to compile anything.** Download the ready-to-install ZIP from [GitHub Releases](https://github.com/pangzixiang/fm27-ai-assistant/releases/latest).

### 1. Download a Release Archive

From the [Releases page](https://github.com/pangzixiang/fm27-ai-assistant/releases/latest):

- **First-Time Install (Recommended)**: `FM27AiAssistant-vX.Y.Z-win-x64-full.zip` (includes BepInEx `6.0.0-be.791` IL2CPP win-x64 + compiled plugin DLLs + one-click install/disable scripts).
- **Upgrade (BepInEx 6 Already Installed)**: `FM27AiAssistant-vX.Y.Z-plugin-only.zip`.

### 2. Run the One-Click Installer (Windows PowerShell)

1. **Close Football Manager 27** and back up your `.fm` saves (`Documents\Sports Interactive\Football Manager 27\games`).
2. Extract the downloaded ZIP to any folder.
3. Open PowerShell in the extracted folder and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1
```

The installer automatically locates Steam's `Football Manager 27` folder via `libraryfolders.vdf`. For a custom directory:

```powershell
powershell -ExecutionPolicy Bypass -File .\install.ps1 -FM27Dir "C:\Games\Football Manager 27"
```

### 3. Launch FM27 & Configure Your Model

1. Launch Football Manager 27 through Steam.
   - **First launch with BepInEx** takes ~1–2 minutes while BepInEx generates IL2CPP interop assemblies (`BepInEx\interop`). Subsequent launches start normally.
2. Click the slim **AI** handle on the right edge of the window (or press **`F8`**) to open the drawer.
3. Open the **Settings** tab and configure:
   - **API Base URL (OpenAI)**: e.g., `http://192.168.1.123:18002/v1` or any OpenAI-compatible `/v1` endpoint
   - **Model ID**: e.g., `DeepSeek-V4.1-Flash-1017`
   - **API Key**: stored locally in `%LOCALAPPDATA%\FM27AiAssistant\config.json` (masked with `*`, never written into game saves)
   - **Language**: `Auto` (follows FM27), `中文`, or `English`
   - **Default Thinking** (`Off` / `Low` / `High` / `Max`) and **Suggested Prompts (`0–8`)**
4. Click **Save Settings** → **Test Connection**, then switch to **Chat**.

### Controller and diagnostics

Press both stick buttons to open the assistant. The shoulder buttons switch tabs, the D-pad and left stick select controls, the right stick scrolls, A confirms, and B closes the drawer and returns focus to FM27.

You can scroll back during a streamed answer. Returning to the bottom resumes following. For an external player ID that FM27 has yet to load, also provide the exact name displayed in FM27. The assistant checks both the name and ID in the game's search results.

Choose **Paste key** to enter a long API key. **Test Connection** validates the values on screen. **Save Settings** keeps them for the next session. Choose **Open diagnostic logs** in Settings or open `%LOCALAPPDATA%\FM27AiAssistant\logs`. The current and two rotated files record build identifiers, operation results and exception types. The log lists the FM27, Unity and BepInEx crash file locations.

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
