---
name: fm27-mcp-maintenance
description: Update or uninstall the FM27 AI Assistant MCP and interface plugin in a Windows Steam Football Manager 27 installation. Use when the player requests an FM27 MCP update or removal.
---

# FM27 MCP maintenance

Use Windows PowerShell and the scripts next to this file for the operation the player requests. Ask the player to save and close FM27 if it is running.

Pass `-FM27Dir` with the Windows Steam game folder containing `fm.exe`. When this Skill is opened under `BepInEx\fm27-mcp\skills`, the game directory is the parent of `BepInEx`. For a Skill imported into an Agent project, use the player's specified installation or locate Steam AppID `4530370` via its Steam libraries. Ask which installation to use if more than one matches.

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

The script moves this project's files into `BepInEx\fm27-backups` and restores the Doorstop target to the shared BepInEx loader if it was pointing to the project's bootstrap. Report the backup directory and the game path. Preserve saves, local data and Agent settings. If the player also asks to remove their MCP registration or imported Skill, use the current client's project settings.
