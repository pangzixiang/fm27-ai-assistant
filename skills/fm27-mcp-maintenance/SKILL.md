---
name: fm27-mcp-maintenance
description: Manage LAN access, updates, and uninstall for FM27 AI Assistant MCP on the Windows Steam game computer. Use to authorize a remote device, disable LAN access, update the package, or remove the interface.
---

# FM27 MCP maintenance

Use Windows PowerShell and the scripts next to this file for the operation the player requests. Ask the player to save and close FM27 if it is running.

Pass `-FM27Dir` with the Windows Steam game folder containing `fm.exe`. When this Skill is opened under `BepInEx\fm27-mcp\skills`, the game directory is the parent of `BepInEx`. For a Skill imported into an Agent project, use the player's specified installation or locate Steam AppID `4530370` via its Steam libraries. Ask which installation to use if more than one matches.

Use the scripts installed at `BepInEx\fm27-mcp\skills\fm27-mcp-maintenance\scripts` when present, so maintenance matches the installed version.

## LAN access

For status, enabling LAN, changing a device's confirmation permission, revoking a device or turning LAN off, use the [LAN procedure](references/lan.md). Agents use the same MCP tools through an authorized LAN HTTPS connection. Settings take effect on the next Steam launch.

## Update

Use the player's supplied full Windows x64 ZIP and its accompanying `SHA256SUMS.txt`. Otherwise look at the [project's releases](https://github.com/pangzixiang/fm27-ai-assistant/releases) for the newest stable MCP release with both assets. The installed release is listed in `BepInEx\fm27-mcp\version.txt`. If an eligible newer package is unavailable, report the installed version and the missing release or files.

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\update.ps1" -FM27Dir "<game>" -PackageZip "<full ZIP>" -ChecksumFile "<SHA256SUMS.txt>"
~~~

The script checks the archive hash and version and uses the verified archive's installer. Report the installed version and any backup path printed by the installer. FM27 starts the updated MCP on the player's next normal Steam launch.

## Uninstall

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "<skill>\scripts\uninstall.ps1" -FM27Dir "<game>"
~~~

The script disables enabled LAN access before removing the interface. If LAN was enabled, run under the same Windows account with elevation to remove the project firewall rule. The script moves the installed files into `BepInEx\fm27-backups` and restores the shared BepInEx startup target. Report the backup directory and game path. Preserve saves, local data and Agent settings. If the player also asks to remove their MCP registration or imported Skill, use the current client's project settings.
