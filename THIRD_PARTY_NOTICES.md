# Third-Party Notices and Acknowledgements

This project builds on and learns from the following open-source projects. Each retains its own license and copyright.

## 1. BepInEx 6 (Unity IL2CPP)

- **Repository**: https://github.com/BepInEx/BepInEx
- **Version bundled in `win-x64-full` release**: `6.0.0-be.791` (commit `b782da4`)
- **License**: GNU Lesser General Public License v2.1 (LGPL-2.1)
- **Role**: Runtime Unity IL2CPP mod loader and interop assembly generator used to host `Fm27AiAssistant.Plugin.dll` inside Football Manager 27.

## 2. fm-cli

- **Repository**: https://github.com/farukkavlak/fm-cli
- **Copyright**: Copyright (c) 2026 Ömer Faruk Kavlak
- **License**: MIT License
- **Role**: Reference for FM27 `SI.Bindable` FNV-1a/fmix64 `PathKey` derivation, `FM.UI.ToggleTacticalTweakEvent` in-match tweak dispatch, `TacticActiveTweaks`/`TacticPendingTweakOps` readback, `27.1` match period binding, and `TacticTeamSelectionDropdown` selection mechanics. The v1.0.0 tactic lifecycle (slot switch/copy/clear and saved-file deletion), team and player instruction bindings, set-piece routine controls, and native confirmation-dialog handling are ported from fm-cli's MIT-licensed plugin and CLI logic and adapted to this project's `BindingAccess` runtime.

## 3. FootballManagerMCP (MCPFM)

- **Repository**: https://github.com/FootballManagerMCP/FootballManagerMCP
- **Copyright**: Copyright (c) 2026 Leo Paradowski
- **License**: MIT License
- **Role**: Reference for FM27 BepInEx 6 IL2CPP plugin project structure (`net6.0` on BepInEx 6.0.0-be.791), Unity main-thread dispatcher pattern, `UIDocument` inspection, and `SI.Bindable` data/property access patterns.

## 4. Model Context Protocol C# SDK

- **Repository**: https://github.com/modelcontextprotocol/csharp-sdk
- **Package**: `ModelContextProtocol.AspNetCore` 2.4.0
- **License**: MIT License
- **Role**: Streamable HTTP transport and tool registration for the local MCP companion.

## Disclaimer

FM27 AI Assistant is an independent community mod and is not affiliated with, endorsed by, or supported by Sports Interactive or SEGA.
