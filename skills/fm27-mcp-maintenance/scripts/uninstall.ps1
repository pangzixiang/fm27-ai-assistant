param([Parameter(Mandatory = $true)][string]$FM27Dir)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'fm27-maintenance.ps1')
$FM27Dir = Resolve-FM27MaintenanceDirectory $FM27Dir
Assert-FM27Closed

$lanConfig = Join-Path (Get-FM27McpDirectory) 'mcp.json'
function Test-LanEnabled {
    if (Test-Path -LiteralPath $lanConfig -PathType Leaf) {
        try { return (Get-Content -LiteralPath $lanConfig -Raw | ConvertFrom-Json).lanEnabled -eq $true }
        catch { Write-Warning 'The MCP network settings could not be read. Check the FM27 MCP LAN firewall rule if it was enabled.' }
    }
    return $false
}
if (Test-LanEnabled) {
    & (Join-Path $PSScriptRoot 'lan.ps1') -Action Disable -FM27Dir $FM27Dir
}

$lock = Open-FM27MaintenanceLock $FM27Dir
try {
    if (Test-LanEnabled) { throw 'LAN access was re-enabled during uninstall. Run the uninstall again.' }
    $configs = @(foreach ($name in @('doorstop_config.ini', 'doorstop_config.ini.disabled')) {
        $path = Join-Path $FM27Dir $name
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { continue }
        $contents = [System.IO.File]::ReadAllText($path)
        $targets = [regex]::Matches($contents, $fm27TargetPattern)
        $projectTarget = @($targets | Where-Object { $_.Groups[1].Value.Trim().Replace('/', '\') -eq $fm27GuardEntry })
        if ($projectTarget.Count -eq 0) { continue }
        if ($targets.Count -ne 1) { throw "Ambiguous Doorstop target in $path." }
        [pscustomobject]@{ Name = $name; Path = $path; Contents = $contents }
    })
    if ($configs.Count -gt 1) { throw 'The FM27 interface appears in both active and disabled Doorstop configurations.' }

    $project = Get-FM27ProjectFiles
    if ($configs.Count -eq 0 -and $null -eq (Get-FM27InstalledVersion $FM27Dir) -and
        -not (Test-Path -LiteralPath (Join-Path $FM27Dir $fm27GuardEntry) -PathType Leaf)) {
        Write-Host 'FM27 MCP is already absent.'
        return
    }
    $stamp = [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
    $backup = Join-Path $FM27Dir "BepInEx\fm27-backups\uninstall-$stamp"
    $moved = New-Object 'System.Collections.Generic.List[string]'
    try {
        foreach ($relative in $project.Keys) {
            $source = Join-Path $FM27Dir $relative
            if (-not (Test-Path -LiteralPath $source -PathType Leaf)) { continue }
            $saved = Join-Path $backup $relative
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $saved) | Out-Null
            [System.IO.File]::Move($source, $saved)
            $moved.Add($relative)
        }

        if ($configs.Count -eq 1) {
            $config = $configs[0]
            New-Item -ItemType Directory -Force -Path $backup | Out-Null
            $staged = Join-Path $backup 'new-doorstop-config.ini'
            $newConfig = [regex]::Replace($config.Contents, $fm27TargetPattern, "target_assembly = $fm27BepInExEntry")
            [System.IO.File]::WriteAllText($staged, $newConfig, [System.Text.UTF8Encoding]::new($false))
            [System.IO.File]::Replace($staged, $config.Path, (Join-Path $backup $config.Name))
        }
    } catch {
        for ($index = $moved.Count - 1; $index -ge 0; $index--) {
            $relative = $moved[$index]
            try { [System.IO.File]::Move((Join-Path $backup $relative), (Join-Path $FM27Dir $relative)) }
            catch { Write-Warning "Could not restore $relative. Check $backup before starting FM27." }
        }
        throw
    }

    Write-Host "Removed the FM27 interface from $FM27Dir."
    if (Test-Path -LiteralPath $backup -PathType Container) { Write-Host "Backup: $backup" }
    if ($configs.Count -eq 1) { Write-Host 'Doorstop now targets the shared BepInEx loader.' }
} finally { $lock.Dispose() }
