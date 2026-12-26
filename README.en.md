# FM27 AI Assistant

[简体中文](README.md)

An MCP server for Football Manager 27 on Windows. Open the game from Steam and use your own agent session for game data and previews. After you confirm a change, the MCP submits it and reads back the result from FM27.

## v2.3.30

[Scout reports](docs/MCP-2.3.0.md#2330-的球探报告) now use both the permanent player ID and the exact name. Restore the original recruitment filters and page after a day change, navigation or restart. If no grade is available, check existing assignments and inbox updates before requesting more scouting.

## v2.3.29

[Reply to transfer offers one at a time](docs/MCP-2.3.0.md#2329-的报价回复). FM27 can reorder the whole list after a reply. Batches with multiple replies are rejected before any step runs. Refresh offers after each reply.

## v2.3.28

[Transfer actions](docs/MCP-2.3.0.md#2328-的转会操作) now check the section before creating a proposal. Use `player_status` to list your players or offer them to clubs. A listing sent to the purchase section returns a correction before the bid form opens.

## v2.3.27

For [forced injury substitutions](docs/MCP-2.3.0.md#2327-的强制伤退补位), the assistant checks abbreviated names against the player ID in the injury event. It also protects the teammate who moved into the vacated row on the match strip.

## v2.3.26

For [substitutions during a pause](docs/MCP-2.3.0.md#2326-的暂停换人), the assistant now checks the complete match strip against the lineup at submission if a row temporarily disappears. Check each step of a stopped batch before taking further action.

## v2.3.25

When FM27 temporarily reorders the match strip between [successive substitutions](docs/MCP-2.3.0.md#2325-的连续换人), the assistant checks player IDs against the original slots. Staged changes remain pending until the incoming players appear on the pitch.

## v2.3.24

[Player contract talks](docs/MCP-2.3.0.md#2324-的球员合同年限) show the lengths available for the current player. If the requested duration is unavailable, the assistant leaves the draft untouched and reports the available options.

## v2.3.23

[Individual match tweaks](docs/MCP-2.3.0.md#2323-的替补席空位与个人微调) now use the match roster to identify substitutes. Empty bench seats no longer shift pending or active instructions to the wrong player in the readback.

## v2.3.22

[Transfer offers](docs/MCP-2.3.0.md#2322-的球员姓名与工作证进度) separate player names, work permit status and fees. Indexed responses verify the full player name and the selected card before clicking.

## v2.3.21

[Transfer actions](docs/MCP-2.3.0.md#2321-的转会回读) report a disabled option on the verified player's menu as rejected without submission. Offer rows use the club column and their own response buttons to identify the bidder and actionable offers.

## v2.3.20

The tactic wizard now preserves the existing XI and bench by default. If anyone is selected, an explicit `quick_pick=true` is rejected before opening the wizard. The assistant checks the new tactic slot, starting XI and substitutes separately.

## v2.3.19

When the panel shows Suggest Terms, `submit_offer` checks the wage and duration on the current draft and leaves matching values untouched. After switching players, check the original proposal receipt and inbox before reopening talks.

## v2.3.18

Contract talks now retain the correct `playerId` when FM27 reuses the panel for another player. Check the player's ID and full name before confirming promises.

## v2.3.17

Pick an unused substitute from the live `bench`. A substitute who comes off stays off the list through extra time. Check `usedSubstituteIds` for players who have already come on.

## v2.3.16

Player tweaks now follow the player's ID after a substitution. Submit the live slot and player ID. Match `targetPlayerId` against the live lineup when checking an active or pending tweak. The original team sheet index `targetPlayerIndex` may exceed 10.

## v2.3.15

Use a tactical preset for `style` and set mentality separately. Choose in-possession and out-of-possession formations from their respective lists. If a choice is unavailable, the wizard reports `Rejected` only after verifying cancellation and checking the original tactic slots and formations.

## v2.3.14

On FM27 `27.2.1.2536568` (Steam build `27314995`), the plugin loaded a single-player test career, saved it under a new name and verified the result in game and on disk. The career dashboard now identifies the Denuvo activation prompt.

## v2.3.13

For a staff hidden profile, supply the staff ID and exact full name. The plugin looks up the person again after screen changes and checks the editor identity, tab and field values. If the result has `ok=false`, keep the error and use visible staff information for the assessment.

## v2.3.12

Inbox navigation waits for the message pane. Check the current message ID, subject and available actions before responding. If the result is `Stale` with `submitted=false`, refresh the list and verify the outcome before another action.

## v2.3.11

After a transfer bid is accepted, open talks from the original inbox message. Keep the panel open and check the player ID and full name. Playing time must match the complete option. Review the terms separately after confirming promises.

## v2.3.10

Staff searches and squad pages list names without a verified ID in `unresolvedNames`. Look up the full name and verify the person before acting. The tools reject zero and negative person IDs.

For renewals, use the full squad name or the verified player ID. When supplied together, both must match. Check the negotiation report and terms before signing. A budget adviser may also speak in the conversation.

## v2.3.9

Any confirmed proposal can return `Processing`. Check its original proposal or request ID for the result to avoid duplicate submissions. Individual training shows more choices and identifies unavailable options for the selected player.

## v2.3.8

MCP text results keep Chinese characters readable and preserve structured data and receipts. The career dispatcher can use a smaller tool list for automatic turns. See the [deployment guide](integrations/career-archive/README.md#自动续接).

## v2.3.7

Transfer and loan bids check the native offer button independently of player promises. Failed bids include visible form details. Hermes tracks league transfer windows and cup registration deadlines separately and follows up on recruitment targets.

## v2.3.6

Kickoff, inbox and cash confirmations now expose the state needed to avoid duplicate input. The career dispatcher uses per-turn request scopes and pauses on fault reports. Player searches support grouped positions and pagination. See the [MCP guide](docs/MCP-2.3.0.md).

## v2.3.5

`set_starter` now requires `player_name` and `player_id` from the same `get_squad` row, including in batches. Check the original proposal ID for slow set-piece edits. Team meetings can open from inbox invitations. Hermes checks ticket IDs for reported tool failures.

## v2.3.4

Staff `hire` and `renew` open talks. Read `get_transfers_and_contracts(section="contract_negotiation")` for the staff member, role, terms, feedback and next action. After confirming the offer, check the inbox and staff list for the actual appointment.

## v2.3.3

The career archive shows native standings for competitions such as the Champions League. Use `get_schedule_and_standings` with `include_competition_tables=true` for additional competitions and `include_league_table=true` for the domestic league.

## v2.3.2

The official editor checks the selected person or club, active tabs and control types. Staff reputation has separate current, home and world values under Hidden Attributes. Each verified career task starts with a fresh context in the same chat.

## v2.3.1

Job Centre checks vacancies across pages. Date-limited advancement requests a stop during processing and reports the observed date. The [private career site](integrations/career-archive/README.md#自动续接) can queue, pause, and resume career turns.

## Connecting to v2.3.0

All 50 tool names remain available. Each new MCP session starts in `assisted` mode. Check the active save after reconnecting and use `set_autonomy_policy` in the same session with the player's consent. Direct actions such as advancing, loading and saving require `supervised` or `full_auto`. The latter also confirms proposals automatically. Background clients should pass `allow_navigation=false` where supported. After a disconnect, check the original request with `check_proposal` and verify the game state before retrying.

## Install and connect

Download the full package and checksum from the [v2.1.7 release](https://github.com/pangzixiang/fm27-ai-assistant/releases/tag/v2.1.7). Copy the [installation prompt](INSTALL.md) to your agent to verify and install the package on Windows.

1. Save and close FM27. Check `FM27AiAssistant-v2.1.7-win-x64-full.zip` against the accompanying `SHA256SUMS.txt`, then extract it.
2. Open PowerShell in the extracted folder and run `powershell -ExecutionPolicy Bypass -File .\install.ps1`. Pass `-FM27Dir` for a custom Steam game directory. The same installer upgrades a supported installation and backs up the files it replaces.
3. Start FM27 from Steam and load a career. The interface plugin starts the MCP once the game interface is ready. The MCP exits when FM27 closes.
4. Add a Streamable HTTP MCP in your chosen client at `http://127.0.0.1:5728/mcp`. Manage projects, models and conversations in the client.

Startup diagnostics are in `%LOCALAPPDATA%\FM27AiAssistant\bootstrap.log` and `mcp.log`. The loader checks game file fingerprints for FM27 `27.1.1.2511875` (Steam Build `26797085`), `27.2.0.2531741` (Steam Build `27154886`), and `27.2.1.2536568` (Steam Build `27314995`). A new build starts the game and records that it is awaiting validation. With FM27 closed, `disable-mod.ps1` pauses the loader and `enable-mod.ps1` restores it.

Both Skills are installed under `BepInEx\fm27-mcp\skills`. Import the folders into your chosen Agent project. Use `fm27-mcp-use` to connect, check the active save, preview actions and reconnect. [Usage Skill](skills/fm27-mcp-use/SKILL.md)

The MCP listens on all IPv4 interfaces (`0.0.0.0:5728`). Agents on the network use `http://<game computer IPv4>:5728/mcp` directly. Use `fm27-mcp-maintenance` for the Windows firewall rule, updates or uninstall. [Maintenance Skill](skills/fm27-mcp-maintenance/SKILL.md)

The optional `FM27AiAssistant-v2.1.7-hermes.zip` enables career session rotation and progress updates for the `fm27` profile. See the [Hermes integration guide](integrations/hermes/fm27-career-rotation/README.md).

## Game tools

- Read the current save, squad, tactics, player profiles, live match, training, opponents, fixtures, scouting, registration, staff, budgets and inbox on demand. Player profiles include hidden fields when FM27 exposes them through the In-Game Editor.
- Preview lineup, role, tactic or set-piece initialization, substitution, tweak and training changes with `propose_*`. After reviewing the change with the player, call `confirm_proposal` with its proposal ID and preview version.
- Read and change the existing tactic (style, mentality, team/player instructions, slots, `.fmf` files), set-piece routines, set-piece & penalty takers/rules, captains & stand-ins, full-week training schedule styles, 9-area coach assignments, mentoring groups, player trait training, and pre-match opposition instructions. Use `navigate_to_screen` to explicitly switch FM27 pages when needed (read-only `get_*` tools never switch pages silently).
- `install.ps1` sets `[Logging.Console] Enabled = false` in `BepInEx\config\BepInEx.cfg` so starting FM27 from Steam does not open an extra console window.
- `get_proposal_status` reads back pending or uncertain results. `cancel_proposal` cancels an action before submission. A repeated confirmation returns the existing result. Previews and receipts belong to the current FM27 process. Changes to the save or match can require a new preview.

## Build and validation

Build from WSL with the .NET 10 SDK and BepInEx 6.0.0-be.791 interop for the target game. Run `scripts/package-release.sh` for offline checks, the Windows x64 archive and its SHA-256 checksum. The simulated tests cover standard MCP calls, proposals, confirmation, readback, retries, shutdown and reconnection.

Windows Steam Build `26797085` validation covers local and LAN connections, proposal confirmation and readback, repeated confirmation, and quitting from the game menu in a separate save. See [HANDOFF.md](HANDOFF.md) for the results. This is a community project. [Third-party dependencies and licenses](THIRD_PARTY_NOTICES.md)
