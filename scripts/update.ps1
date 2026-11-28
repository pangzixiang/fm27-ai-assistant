param(
    [string]$FM27Dir = "",
    [string]$Repo = "pangzixiang/fm27-ai-assistant"
)

$ErrorActionPreference = "Stop"

function Find-FM27Directory {
    $candidates = New-Object System.Collections.Generic.List[string]
    $steamRoots = @(
        (Get-ItemProperty -Path "HKCU:\Software\Valve\Steam" -Name "SteamPath" -ErrorAction SilentlyContinue).SteamPath,
        "C:\Program Files (x86)\Steam",
        "C:\Apps\Steam",
        "D:\Steam",
        "D:\SteamLibrary",
        "E:\SteamLibrary",
        "F:\SteamLibrary"
    ) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Unique

    foreach ($root in $steamRoots) {
        $normRoot = $root -replace '/', '\'
        $candidates.Add((Join-Path $normRoot "steamapps\common\Football Manager 27"))
        $vdf = Join-Path $normRoot "steamapps\libraryfolders.vdf"
        if (Test-Path $vdf) {
            $content = Get-Content $vdf -Raw -ErrorAction SilentlyContinue
            foreach ($m in [regex]::Matches($content, '"path"\s+"([^"]+)"')) {
                $libPath = $m.Groups[1].Value -replace '\\\\', '\'
                $candidates.Add((Join-Path $libPath "steamapps\common\Football Manager 27"))
            }
        }
    }

    foreach ($dir in ($candidates | Select-Object -Unique)) {
        if (Test-Path (Join-Path $dir "fm.exe")) { return $dir }
    }
    return ""
}

if ([string]::IsNullOrWhiteSpace($FM27Dir)) {
    $FM27Dir = Find-FM27Directory
}

if ([string]::IsNullOrWhiteSpace($FM27Dir) -or -not (Test-Path (Join-Path $FM27Dir "fm.exe"))) {
    throw "Could not auto-detect Football Manager 27. Pass -FM27Dir `"D:\Path\To\Football Manager 27`"."
}

if (Get-Process -Name "fm" -ErrorAction SilentlyContinue) {
    throw "Football Manager 27 (fm.exe) is running. Please save and close FM27 first."
}

$pluginDir = Join-Path $FM27Dir "BepInEx\plugins\Fm27AiAssistant"
if (-not (Test-Path (Join-Path $FM27Dir "BepInEx\core\BepInEx.Core.dll"))) {
    throw "BepInEx 6 IL2CPP is not installed in $FM27Dir. Download the win-x64-full ZIP and run install.ps1 first."
}

Write-Host "Checking latest release from https://github.com/$Repo ..." -ForegroundColor Cyan
$headers = @{ "User-Agent" = "FM27AiAssistant-Updater"; "Accept" = "application/vnd.github+json" }
$tag = ""
$zipName = ""
$zipUrl = ""
$sumUrl = ""

try {
    $release = Invoke-RestMethod -Uri "https://api.github.com/repos/$Repo/releases/latest" -Headers $headers
    $tag = $release.tag_name
    $zipAsset = $release.assets | Where-Object { $_.name -like "*plugin-only.zip" } | Select-Object -First 1
    $sumAsset = $release.assets | Where-Object { $_.name -eq "SHA256SUMS.txt" } | Select-Object -First 1
    if ($zipAsset) {
        $zipName = $zipAsset.name
        $zipUrl = $zipAsset.browser_download_url
    }
    if ($sumAsset) {
        $sumUrl = $sumAsset.browser_download_url
    }
} catch {
    Write-Host "GitHub API unavailable or rate-limited; falling back to releases/latest redirect..." -ForegroundColor Yellow
    $webResp = Invoke-WebRequest -Uri "https://github.com/$Repo/releases/latest" -MaximumRedirection 5 -UseBasicParsing -Headers @{ "User-Agent" = "FM27AiAssistant-Updater" }
    $finalUri = $webResp.BaseResponse.ResponseUri.AbsoluteUri
    if ($finalUri -match '/releases/tag/([^/?#]+)') {
        $tag = $Matches[1]
        $verClean = $tag.TrimStart('v', 'V')
        $zipName = "FM27AiAssistant-v$verClean-plugin-only.zip"
        $zipUrl = "https://github.com/$Repo/releases/download/$tag/$zipName"
        $sumUrl = "https://github.com/$Repo/releases/download/$tag/SHA256SUMS.txt"
    }
}

if ([string]::IsNullOrWhiteSpace($zipUrl)) {
    throw "Could not resolve plugin-only.zip download URL for latest release."
}

$tmpRoot = Join-Path $env:TEMP ("fm27-ai-update-" + $tag)
if (Test-Path $tmpRoot) { Remove-Item -Recurse -Force $tmpRoot }
New-Item -ItemType Directory -Force -Path $tmpRoot | Out-Null

$zipPath = Join-Path $tmpRoot $zipName
Write-Host "Downloading $zipName ($tag)..." -ForegroundColor Yellow
Invoke-WebRequest -Uri $zipUrl -OutFile $zipPath -Headers @{ "User-Agent" = "FM27AiAssistant-Updater" }

if (-not [string]::IsNullOrWhiteSpace($sumUrl)) {
    try {
        $sumText = (Invoke-WebRequest -Uri $sumUrl -UseBasicParsing -Headers @{ "User-Agent" = "FM27AiAssistant-Updater" }).Content
        $actualHash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
        $matchedLine = ($sumText -split "`n") | Where-Object { $_ -match [regex]::Escape($zipName) } | Select-Object -First 1
        if ($matchedLine) {
            $expectedHash = ($matchedLine.Trim() -split '\s+')[0].ToLowerInvariant()
            if ($actualHash -ne $expectedHash) {
                throw "SHA-256 verification failed! Expected $expectedHash, got $actualHash."
            }
            Write-Host "SHA-256 verified: $actualHash" -ForegroundColor Green
        }
    } catch {
        if ($_.Exception.Message -like "*SHA-256 verification failed*") { throw }
        Write-Warning "Could not fetch SHA256SUMS.txt; continuing with downloaded archive."
    }
}

$extractDir = Join-Path $tmpRoot "extracted"
Expand-Archive -Path $zipPath -DestinationPath $extractDir -Force

New-Item -ItemType Directory -Force -Path $pluginDir | Out-Null
$backupDir = Join-Path $pluginDir ("backup-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
New-Item -ItemType Directory -Force -Path $backupDir | Out-Null

foreach ($dll in @("Fm27AiAssistant.Plugin.dll", "Fm27AiAssistant.Core.dll")) {
    $dst = Join-Path $pluginDir $dll
    if (Test-Path $dst) { Copy-Item -Force $dst (Join-Path $backupDir $dll) }
    Copy-Item -Force (Join-Path $extractDir "plugin\$dll") $dst
    Unblock-File $dst -ErrorAction SilentlyContinue
}

Remove-Item -Recurse -Force $tmpRoot
Write-Host ""
Write-Host "Successfully updated FM27 AI Assistant to $tag!" -ForegroundColor Green
Write-Host "Previous DLLs backed up to: $backupDir"
Write-Host "Your local settings (%LOCALAPPDATA%\FM27AiAssistant) and FM27 saves were preserved untouched."
