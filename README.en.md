# FM27 AI Assistant

[简体中文](README.md)

An MCP server for Football Manager 27 on Windows. Open the game from Steam and use your own agent session for game data and previews. After you confirm a change, the MCP submits it and reads back the result from FM27.

## Install and connect

Download the full package and checksum from the [v0.5.2 release](https://github.com/pangzixiang/fm27-ai-assistant/releases/tag/v0.5.2). Copy the [installation prompt](INSTALL.md) to your agent to verify and install the package on Windows.

1. Save and close FM27. Check `FM27AiAssistant-v0.5.2-win-x64-full.zip` against the accompanying `SHA256SUMS.txt`, then extract it.
2. Open PowerShell in the extracted folder and run `powershell -ExecutionPolicy Bypass -File .\install.ps1`. Pass `-FM27Dir` for a custom Steam game directory. The same installer upgrades a supported installation and backs up the files it replaces.
3. Start FM27 from Steam and load a career. The interface plugin starts the MCP once the game interface is ready. The MCP exits when FM27 closes.
4. Add a Streamable HTTP MCP in your chosen client at `http://127.0.0.1:5728/mcp`. Manage projects, models and conversations in the client.

Startup diagnostics are in `%LOCALAPPDATA%\FM27AiAssistant\bootstrap.log` and `mcp.log`. The compatibility gate targets Windows Steam FM27 `27.1.1.2511875` (Build `26797085`). A new build starts the game and records that it is awaiting validation. With FM27 closed, `disable-mod.ps1` pauses the loader and `enable-mod.ps1` restores it.

Both Skills are installed under `BepInEx\fm27-mcp\skills`. Import the folders into your chosen Agent project. Use `fm27-mcp-use` to connect, check the active save, preview actions and reconnect. [Usage Skill](skills/fm27-mcp-use/SKILL.md)

Use `fm27-mcp-maintenance` to enable LAN access, update or uninstall the interface. LAN access is off by default. Once enabled on the game computer, agents on the selected private IPv4 subnet can use the full set of MCP tools through its HTTP address. [Maintenance Skill](skills/fm27-mcp-maintenance/SKILL.md)

## Game tools

- Read the current save, squad, tactics, player profiles, live match, training, opponents, fixtures, scouting, registration, staff, budgets and inbox on demand. Player profiles include hidden fields when FM27 exposes them through the In-Game Editor.
- Preview lineup, role, tactic or set-piece initialization, substitution, tweak and training changes with `propose_*`. After reviewing the change with the player, call `confirm_proposal` with its proposal ID and preview version.
- `get_proposal_status` reads back pending or uncertain results. `cancel_proposal` cancels an action before submission. A repeated confirmation returns the existing result. Previews and receipts belong to the current FM27 process. Changes to the save or match can require a new preview.

## Build and validation

Build from WSL with the .NET 10 SDK and BepInEx 6.0.0-be.791 interop for the target game. Run `scripts/package-release.sh` for offline checks, the Windows x64 archive and its SHA-256 checksum. The simulated tests cover standard MCP calls, proposals, confirmation, readback, retries, shutdown and reconnection.

Live validation of v0.5.2 on Windows Steam Build `26797085` covered the local connection, proposal confirmation and readback, repeated confirmation, and quitting from the game menu in a separate save. See [HANDOFF.md](HANDOFF.md) for the results. This is a community project. [Third-party dependencies and licenses](THIRD_PARTY_NOTICES.md)
