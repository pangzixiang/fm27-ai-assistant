$fm27TargetPattern = '(?m)^[ \t]*target_assembly[ \t]*=[ \t]*([^\r\n]+)'
$fm27BepInExEntry = 'BepInEx\core\BepInEx.Unity.IL2CPP.dll'
$fm27GuardEntry = 'BepInEx\core\Fm27AiAssistant.Bootstrap.dll'
$fm27VersionFile = 'BepInEx\fm27-mcp\version.txt'
$fm27SkillFolder = 'skills\fm27-mcp-maintenance'

function Get-FM27ProjectFiles {
    $files = [ordered]@{
        'BepInEx\plugins\Fm27AiAssistant\Fm27AiAssistant.Plugin.dll' = 'plugin\Fm27AiAssistant.Plugin.dll'
        'BepInEx\plugins\Fm27AiAssistant\Fm27AiAssistant.Core.dll' = 'plugin\Fm27AiAssistant.Core.dll'
        $fm27GuardEntry = 'bootstrap\Fm27AiAssistant.Bootstrap.dll'
        'BepInEx\fm27-mcp\Fm27AiAssistant.Mcp.exe' = 'mcp\Fm27AiAssistant.Mcp.exe'
        $fm27VersionFile = 'version.txt'
    }
    foreach ($name in @('SKILL.md', 'scripts\fm27-maintenance.ps1', 'scripts\update.ps1', 'scripts\uninstall.ps1',
        'scripts\lan.ps1', 'references\lan.md')) {
        $relative = Join-Path $fm27SkillFolder $name
        $files[(Join-Path 'BepInEx\fm27-mcp' $relative)] = $relative
    }
    $playerSkills = @(
        'skills\fm27-mcp-use\SKILL.md'
        'skills\fm27-career-project\SKILL.md'
        'skills\fm27-career-project\references\academy.md'
        'skills\fm27-career-project\references\evidence-review.md'
        'skills\fm27-career-project\references\management.md'
        'skills\fm27-career-project\references\project-layout.md'
        'skills\fm27-career-project\scripts\academy.py'
        'skills\fm27-career-project\scripts\init_project.py'
        'skills\fm27-career-project\scripts\review.py'
        'skills\fm27-squad-planning\SKILL.md'
        'skills\fm27-squad-planning\references\report.md'
        'skills\fm27-squad-planning\scripts\assess.py'
        'skills\fm27-tactical-coaching\SKILL.md'
        'skills\fm27-tactical-coaching\references\play-notes-rules.md'
        'skills\fm27-tactical-coaching\references\post-match-review.md'
        'skills\fm27-tactical-coaching\references\training.md'
    )
    foreach ($relative in $playerSkills) {
        $files[(Join-Path 'BepInEx\fm27-mcp' $relative)] = $relative
    }
    return $files
}

function Get-FM27McpDirectory {
    if ($env:FM27_MCP_DATA_DIRECTORY) { return $env:FM27_MCP_DATA_DIRECTORY }
    return (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'FM27AiAssistant')
}

function Resolve-FM27MaintenanceDirectory([string]$Directory) {
    $resolved = Resolve-Path -LiteralPath $Directory
    if ($resolved.Provider.Name -ne 'FileSystem' -or
        -not (Test-Path -LiteralPath (Join-Path $resolved.ProviderPath 'fm.exe') -PathType Leaf)) {
        throw 'Pass -FM27Dir with the Windows Steam game directory containing fm.exe.'
    }
    return $resolved.ProviderPath
}

function Assert-FM27Closed {
    if (Get-Process -Name 'fm' -ErrorAction SilentlyContinue) {
        throw 'Save and close Football Manager 27 before changing the FM27 interface.'
    }
}

function Open-FM27MaintenanceLock([string]$Directory) {
    $path = Join-Path $Directory '.fm27-ai-install.lock'
    return [System.IO.FileStream]::new($path, [System.IO.FileMode]::OpenOrCreate,
        [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None, 4096, [System.IO.FileOptions]::DeleteOnClose)
}

function Get-FM27InstalledVersion([string]$Directory) {
    $path = Join-Path $Directory $fm27VersionFile
    if (Test-Path -LiteralPath $path -PathType Leaf) {
        return [version]([System.IO.File]::ReadAllText($path).Trim())
    }
    # Older candidate archives shipped the executable without version.txt.
    $exe = Join-Path $Directory 'BepInEx\fm27-mcp\Fm27AiAssistant.Mcp.exe'
    if (Test-Path -LiteralPath $exe -PathType Leaf) {
        $info = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($exe)
        return [version]::new($info.FileMajorPart, $info.FileMinorPart, $info.FileBuildPart)
    }
}
