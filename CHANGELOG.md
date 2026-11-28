# Changelog

All notable changes to **FM27 AI Assistant** are documented in this file.
Versioning follows [Semantic Versioning](https://semver.org/): `MAJOR.MINOR.PATCH` (Git tags `vX.Y.Z`, synchronized with `<Version>` in `Directory.Build.props` and `Plugin.Version`).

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
