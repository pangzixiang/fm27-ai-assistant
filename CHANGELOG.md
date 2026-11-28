# Changelog

All notable changes to **FM27 AI Assistant** are documented in this file.
Versioning follows [Semantic Versioning](https://semver.org/): `MAJOR.MINOR.PATCH` (Git tags `vX.Y.Z`, synchronized with `<Version>` in `Directory.Build.props` and `Plugin.Version`).

## [0.2.0] - 2026-11-29

### Added
- **In-Game ReAct Agent (OpenAI Streaming Parallel Tool Calling)**:
  - Added streaming & non-streaming OpenAI `tool_calls` orchestration in `OpenAiCompatibleLlmClient` and `AssistantSession` (up to 6 rounds normally, 4 during live matches), with automatic fallback to legacy grounded prompt mode (`AgentMode = "auto" | "tools" | "legacy"`) for models that do not support tool calling.
  - Added **15 Agent Tools** (`get_tactics`, `get_squad`, `get_player_detail`, `get_opponent_intel`, `get_schedule_and_standings`, `get_live_match_state`, `get_training_overview`, `get_staff_and_finances`, `get_scouting_and_registration`, `get_save_memory`, `load_skill`, `propose_live_tweak`, `propose_setup_wizard`, `propose_squad_or_training_action`, `update_save_memory`) with per-turn snapshot caching, result size budgeting, and strict read/write boundaries (write tools only stage proposals; never mutate FM27 silently).
  - Added **6 Built-In Bilingual Coaching Skills** (`new-save-onboarding`, `prematch-prep`, `live-match-director`, `training-load-manager`, `squad-and-contracts`, `postmatch-review`) plus user-extensible Markdown skills in `%LOCALAPPDATA%\FM27AiAssistant\skills\*.md`.
- **Streamlined 3-Tab Native UI & In-Chat Confirmation Cards**:
  - Removed the redundant **Preview & Confirm** tab; the drawer now has **3 clean tabs**: **Chat**, **Memory**, and **Settings**.
  - Added real-time SSE streaming for thinking (`reasoning_content`) and replies, live tool-call progress capsules, collapsible tool traces, native Markdown rendering, wide/standard drawer toggle, Enter-to-send, and interactive in-chat **Confirm & Apply / Recheck / Cancel** proposal cards.
- **4-Layer Context Management & Fast Light Header**:
  - Added lightweight FM27 world header (`< 10ms` cold / `~0.35ms` warm), history compaction, in-chat **New Chat** reset with live token meter, and automatic background rolling conversation summarization.
- **Verified FM27 `27.1.1` Global Bindings & Write Executors**:
  - Added global cross-screen bindings for squad, tactics (11 starters with decoded positions & localized In/Out-of-Possession roles + 9 bench), next opponent intel, upcoming schedule/standings, last match report, club finances, and staff department gaps.
  - Added confirmed in-game executors with readback verification for **Tactics & Set Pieces Setup Wizards**, **Team Weekly Training Calendar**, **Individual Training Focus**, and **Live Match Tactical Tweaks** (enable, pending/active detection, stale-score guard, and cancel/disable).
  - Identified saves directly by FM27's actual loaded save file for strict same-club multi-branch isolation.
- **Diagnostic Endpoints & Tests**:
  - Added `GET /agent/tools`, `GET /agent/skills`, `GET /context/stats`, and `POST /chat/reset`.
  - Expanded automated test suite to **22/22 passing tests** (including 7 Agent tests and live DGX tool-calling smoke verification).

### Fixed
- Fixed `FM.UI.TacticalTweak` `byte` enum resolution in `GameStateReader.NormalizeTweakId` (preventing `ArgumentException` when reading active/pending live tweaks) and generic `Enum.GetName` for role codes.
- Fixed `TacticPendingTweakOps` operation kind lookup to read FM27's native `TacticTweakPendingOpKind` field (`0=None / 1=Apply / 2=Remove`).
- Fixed `TrickleDown` keyboard interception preventing typing in input fields and cleaned CJK zero-width spaces (`\u200b`).

## [0.1.1] - 2026-11-28

### Added
- **Full English & Simplified Chinese Support (`Auto` / `中文` / `English`)**:
  - Added `AssistantLanguage` resolver (`auto` follows FM27's live display language; manual override available in-game in **Settings** with immediate live UI update and no restart required).
  - Full English and Chinese localization for system prompts, stage-aware recommended prompts, LLM client status/error messages, offline fallback messages, and all 4 in-game UI tabs.
  - Added complete English documentation ([README.en.md](README.en.md)) linked with [README.md](README.md).
- **In-Dialogue Recommended Conversation Cards**:
  - Moved stage-aware recommended prompts directly inside the chat dialogue scroll view as full-width clickable cards that immediately send and start the conversation.
- **In-Game Check for Updates & Safe One-Click Update**:
  - Added `ReleaseUpdater` (`GET /update/check`, `POST /update/apply`) plus **Check Updates** & **One-Click Update** buttons in **Settings**.
  - Downloads `plugin-only.zip`, verifies `SHA256SUMS.txt`, backs up previous DLLs, and arms a non-destructive Windows deferred swap helper that applies cleanly when FM27 exits (never force-killing the game).
  - Added standalone `scripts/update.ps1` bundled inside every Release archive.

## [0.1.0] - 2026-11-28

### Added
- **Core Domain Library (`Fm27AiAssistant.Core`)**:
  - Configurable OpenAI-compatible / LAN DGX client (`BaseUrl`, `Model`, `ApiKey`, timeout, 4-level thinking mode `off`/`low`/`high`/`max`, round-trip latency tracking, offline graceful fallback).
  - Save-branch-isolated memory store (`SaveBranchKey` per club + save file + branch fingerprint) persisting preferences, confirmed plans, applied actions, pending proposals, and youth/loan/contract watchlists.
  - Domain analyzers for all first-version pillars: pre-match planning (IP/OOP roles, opponent missing-intel markers, fitness/eligibility guards), live match tweaks & cancel proposals, double-gameweek training conflict checks (preserving match & recovery slots), player role fit & scout-masked attribute range preservation, staff gap analysis with textual/numeric granularity, post-match unified timeline with concurrent confounding event markers, and youth/loan/contract tracking.
  - Stage-aware dynamic conversation recommender (`StagePromptRecommender`) with configurable count (`0..8`) and one-click chat start.
  - State-guarded `ActionExecutionEngine` enforcing player confirmation, save-branch checks, live match staleness detection (`Stale`), partial-apply halting (`PartialStopped`), and unverified toggle readback protection (`Unverified`).
- **FM27 BepInEx 6 IL2CPP Plugin (`Fm27AiAssistant.Plugin`)**:
  - Native in-game Unity UI Toolkit overlay with FM27 CJK SDF font support (`NotoSansSC-Regular SDF` + Windows Microsoft YaHei fallback).
  - Slim vertically draggable right-edge handle (`28×96`, persisted position, `F8` toggle) that stays clear of FM27's top bar and Continue button.
  - Four in-game tabs: Chat (with per-turn thinking mode switcher & stage-based one-click recommendations), Preview & Confirm, Save Memory, and Model Settings (password-masked API Key, configurable recommendation count, generic Test Connection button).
  - Live FM27 `27.1.1+2511875` state reading, entity-link metadata stripping, `ToggleTacticalTweakEvent` execution + readback, and localhost-only diagnostic HTTP bridge (`127.0.0.1:5727`).
- **Packaging, Scripts & Tests**:
  - 9 xUnit automated tests (covering all 7 acceptance criteria + stage recommendations + optional live DGX test).
  - End-user Windows `install.ps1`, `disable-mod.ps1`, `enable-mod.ps1`, `deploy-plugin.ps1`, and `scripts/package-release.sh`.
