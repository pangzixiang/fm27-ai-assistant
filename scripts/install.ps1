param([string]$FM27Dir = '')

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'fm27-directory.ps1')
$FM27Dir = Resolve-FM27Directory $FM27Dir

if (Get-Process -Name 'fm' -ErrorAction SilentlyContinue) {
    throw 'Close Football Manager 27 before installing the interface plugin.'
}

$loaderNames = @('winhttp.dll', 'BepInEx\core\BepInEx.Unity.IL2CPP.dll', 'dotnet\coreclr.dll')
$bundle = Join-Path $PSScriptRoot 'bepinex'
$files = [ordered]@{
    'BepInEx\plugins\Fm27AiAssistant\Fm27AiAssistant.Plugin.dll' = 'plugin\Fm27AiAssistant.Plugin.dll'
    'BepInEx\plugins\Fm27AiAssistant\Fm27AiAssistant.Core.dll' = 'plugin\Fm27AiAssistant.Core.dll'
    'BepInEx\core\Fm27AiAssistant.Bootstrap.dll' = 'bootstrap\Fm27AiAssistant.Bootstrap.dll'
    'BepInEx\fm27-mcp\Fm27AiAssistant.Mcp.exe' = 'mcp\Fm27AiAssistant.Mcp.exe'
}
$bundleFiles = @('doorstop_config.ini', '.doorstop_version') + $loaderNames
foreach ($relative in @($files.Values) + @($bundleFiles | ForEach-Object { Join-Path 'bepinex' $_ })) {
    if (-not (Test-Path -LiteralPath (Join-Path $PSScriptRoot $relative) -PathType Leaf)) {
        throw "Incomplete installation archive: $relative"
    }
}

$iniPath = Join-Path $FM27Dir 'doorstop_config.ini'
$inactiveIniPath = $iniPath + '.disabled'
$loader = Join-Path $FM27Dir 'winhttp.dll'
$inactiveLoader = $loader + '.disabled'
$hasLoader = Test-Path -LiteralPath (Join-Path $FM27Dir $loaderNames[1]) -PathType Leaf
if ($hasLoader) {
    $active = (Test-Path -LiteralPath $loader -PathType Leaf) -and (Test-Path -LiteralPath $iniPath -PathType Leaf)
    $inactive = (Test-Path -LiteralPath $inactiveLoader -PathType Leaf) -and (Test-Path -LiteralPath $inactiveIniPath -PathType Leaf)
    if ($active -eq $inactive -or ($active -and ((Test-Path -LiteralPath $inactiveLoader) -or (Test-Path -LiteralPath $inactiveIniPath))) -or
        ($inactive -and ((Test-Path -LiteralPath $loader) -or (Test-Path -LiteralPath $iniPath)))) {
        throw 'The existing BepInEx loader has inconsistent enabled and disabled files.'
    }
    if ($inactive) { $iniPath = $inactiveIniPath }

    foreach ($relative in $loaderNames) {
        $existing = Join-Path $FM27Dir $relative
        if ($relative -eq 'winhttp.dll' -and $inactive) { $existing = $inactiveLoader }
        $bundled = Join-Path $bundle $relative
        if (-not (Test-Path -LiteralPath $existing -PathType Leaf) -or
            (Get-FileHash -LiteralPath $existing).Hash -ne (Get-FileHash -LiteralPath $bundled).Hash) {
            throw "The installed $relative differs from the supported BepInEx bundle. Existing mod files were preserved."
        }
    }
    $config = Get-Content -LiteralPath $iniPath -Raw
} else {
    foreach ($relative in @('BepInEx', 'dotnet', '.doorstop_version', 'winhttp.dll', 'winhttp.dll.disabled', 'doorstop_config.ini', 'doorstop_config.ini.disabled')) {
        if (Test-Path -LiteralPath (Join-Path $FM27Dir $relative)) {
            throw "A partial or different loader is already present: $relative"
        }
    }
    $config = Get-Content -LiteralPath (Join-Path $bundle 'doorstop_config.ini') -Raw
}

$pattern = '(?m)^[ \t]*target_assembly[ \t]*=[ \t]*([^\r\n]+)'
$targets = [regex]::Matches($config, $pattern)
$bepEntry = 'BepInEx\core\BepInEx.Unity.IL2CPP.dll'
$guardEntry = 'BepInEx\core\Fm27AiAssistant.Bootstrap.dll'
if ($targets.Count -ne 1 -or $targets[0].Groups[1].Value.Trim().Replace('/', '\') -notin @($bepEntry, $guardEntry)) {
    throw 'The existing startup configuration points to a different loader. Existing mod files were preserved.'
}
$newConfig = [regex]::Replace($config, $pattern, "target_assembly = $guardEntry")

$configName = Split-Path -Leaf $iniPath
$backup = Join-Path $FM27Dir ('BepInEx\fm27-backups\' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))
$stagePrefix = Join-Path $FM27Dir '.fm27-ai-install-'
$stage = $stagePrefix + [Guid]::NewGuid().ToString('N')
$placed = New-Object 'System.Collections.Generic.List[string]'
$installLock = [System.IO.FileStream]::new((Join-Path $FM27Dir '.fm27-ai-install.lock'),
    [System.IO.FileMode]::OpenOrCreate, [System.IO.FileAccess]::ReadWrite, [System.IO.FileShare]::None,
    4096, [System.IO.FileOptions]::DeleteOnClose)
try {
    New-Item -ItemType Directory -Path $stage | Out-Null
    if (-not $hasLoader) {
        foreach ($relative in @('BepInEx', 'dotnet', 'winhttp.dll', '.doorstop_version')) {
            Copy-Item -LiteralPath (Join-Path $bundle $relative) -Destination $stage -Recurse
        }
        Unblock-File -LiteralPath (Join-Path $stage 'winhttp.dll') -ErrorAction SilentlyContinue
    }
    foreach ($relative in $files.Keys) {
        $stagedFile = Join-Path $stage $relative
        New-Item -ItemType Directory -Force -Path (Split-Path -Parent $stagedFile) | Out-Null
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $files[$relative]) -Destination $stagedFile
        Unblock-File -LiteralPath $stagedFile -ErrorAction SilentlyContinue
    }
    [System.IO.File]::WriteAllText((Join-Path $stage $configName), $newConfig, (New-Object System.Text.UTF8Encoding($false)))

    # Keep the active loader untouched until all project files are in place.
    $items = if ($hasLoader) { @($files.Keys) + @($configName) }
             else { @('BepInEx', 'dotnet', '.doorstop_version', $configName, 'winhttp.dll') }
    foreach ($relative in $items) {
        $stagedFile = Join-Path $stage $relative
        $destination = Join-Path $FM27Dir $relative
        $saved = Join-Path $backup $relative
        if (Test-Path -LiteralPath $stagedFile -PathType Container) {
            [System.IO.Directory]::Move($stagedFile, $destination)
        } elseif ($hasLoader -and (Test-Path -LiteralPath $destination -PathType Leaf)) {
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $saved) | Out-Null
            [System.IO.File]::Replace($stagedFile, $destination, $saved)
        } else {
            New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
            [System.IO.File]::Move($stagedFile, $destination)
        }
        $placed.Add($relative)
    }
} catch {
    for ($index = $placed.Count - 1; $index -ge 0; $index--) {
        $relative = $placed[$index]
        $destination = Join-Path $FM27Dir $relative
        try {
            $saved = Join-Path $backup $relative
            if ($hasLoader -and (Test-Path -LiteralPath $saved -PathType Leaf)) {
                Copy-Item -LiteralPath $saved -Destination $destination -Force
            } elseif (Test-Path -LiteralPath $destination -PathType Container) {
                [System.IO.Directory]::Move($destination, (Join-Path $stage $relative))
            } else {
                [System.IO.File]::Delete($destination)
            }
        } catch {
            Write-Warning "Could not restore $destination. Check $backup before starting FM27."
        }
    }
    throw
} finally {
    $installLock.Dispose()
    if (Test-Path -LiteralPath $stage -PathType Container) {
        $resolved = (Resolve-Path -LiteralPath $stage).ProviderPath
        if ($resolved.StartsWith($stagePrefix, [StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -LiteralPath $resolved -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

Write-Host "FM27 interface installed in $FM27Dir."
if ($hasLoader -and (Test-Path -LiteralPath $backup -PathType Container)) { Write-Host "Backup: $backup" }
if ($hasLoader -and $inactive) { Write-Host 'The game loader is disabled. Use enable-mod.ps1 to enable it.' }
Write-Host 'Start FM27 normally from Steam. Once the interface starts, connect your client to http://127.0.0.1:5728/mcp.'
Write-Host 'The local bearer token is created in %LOCALAPPDATA%\FM27AiAssistant\mcp-token.txt.'
