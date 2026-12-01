---
name: fm27-mcp-maintenance
description: Manage the MCP firewall rule, update, or uninstall FM27 AI Assistant MCP on the Windows Steam game computer.
---

# FM27 MCP maintenance

Use Windows PowerShell and the scripts next to this file for the operation the player requests. Ask the player to save and close FM27 if it is running.

Pass `-FM27Dir` with the Windows Steam game folder containing `fm.exe`. When this Skill is opened under `BepInEx\fm27-mcp\skills`, the game directory is the parent of `BepInEx`. For a Skill imported into an Agent project, use the player's specified installation or locate Steam AppID `4530370` via its Steam libraries. Ask which installation to use if more than one matches.

Use the scripts installed at `BepInEx\fm27-mcp\skills\fm27-mcp-maintenance\scripts` when present, so maintenance matches the installed version.

## Network access

The MCP listens on all IPv4 interfaces (`0.0.0.0:5728`) while FM27 is running. Other computers on the network use `http://<game computer IPv4>:5728/mcp` directly; there is no LAN enable step or address selection. Use the [firewall procedure](references/lan.md) to check, add or remove the `FM27AiAssistant-MCP` rule when Windows blocks inbound connections.

## Update

Use the player's supplied full Windows x64 ZIP and its accompanying `SHA256SUMS.txt`. Otherwise look at the [project's releases](https://github.com/pangzixiang/fm27-ai-assistant/releases) for the newest stable MCP release with both assets. The installed release is listed in `BepInEx\fm27-mcp\version.txt`. If an eligible newer package is unavailable, report the installed version and the missing release or files.

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\update.ps1" -FM27Dir "<game>" -PackageZip "<full ZIP>" -ChecksumFile "<SHA256SUMS.txt>"
~~~

The script checks the archive hash and version and uses the verified archive's installer. Report the installed version and any backup path printed by the installer. When upgrading an enabled v0.5.1 LAN setup, run the Enable command once to refresh the old firewall rule for the whole subnet. On client PCs, use the new HTTP URL with empty authentication settings. FM27 starts the updated MCP on the player's next normal Steam launch.

## Uninstall

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\uninstall.ps1" -FM27Dir "<game>"
~~~

The script removes the `FM27AiAssistant-MCP` firewall rule when run elevated, removes the obsolete `mcp.json`, and then moves the installed files into `BepInEx\fm27-backups` and restores the shared BepInEx startup target. Report the backup directory and game path. Preserve saves, local data and Agent settings. If the player also asks to remove their MCP registration or imported Skill, use the current client's project settings.
