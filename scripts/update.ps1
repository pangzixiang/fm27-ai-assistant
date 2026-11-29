param(
    [string]$FM27Dir = "",
    [string]$Repo = "pangzixiang/fm27-ai-assistant"
)

$ErrorActionPreference = "Stop"

. (Join-Path $PSScriptRoot "fm27-directory.ps1")
$FM27Dir = Resolve-FM27Directory $FM27Dir

if (Get-Process -Name "fm" -ErrorAction SilentlyContinue) {
    throw "Football Manager 27 (fm.exe) is running. Please save and close FM27 first."
}

$pluginDir = Join-Path $FM27Dir "BepInEx\plugins\Fm27AiAssistant"
if (-not (Test-Path -LiteralPath (Join-Path $FM27Dir "BepInEx\core\BepInEx.Core.dll"))) {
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

if ([string]::IsNullOrWhiteSpace($zipUrl) -or $zipName -notmatch '^FM27AiAssistant-v[0-9]+\.[0-9]+\.[0-9]+-plugin-only\.zip$') {
    throw "Could not resolve plugin-only.zip download URL for latest release."
}
if ([string]::IsNullOrWhiteSpace($sumUrl)) {
    throw "SHA256SUMS.txt is missing from $tag."
}

$tmpRoot = Join-Path $env:TEMP ("fm27-ai-update-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $tmpRoot | Out-Null
try {
    $zipPath = Join-Path $tmpRoot $zipName
    Write-Host "Downloading $zipName ($tag)..." -ForegroundColor Yellow
    Invoke-WebRequest -Uri $zipUrl -OutFile $zipPath -Headers $headers

    $sumText = (Invoke-WebRequest -Uri $sumUrl -UseBasicParsing -Headers $headers).Content
    $pattern = '(?m)^([a-fA-F0-9]{64})[ \t]+\*?' + [regex]::Escape($zipName) + '[ \t]*\r?$'
    $sum = [regex]::Match($sumText, $pattern)
    $actualHash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    if (-not $sum.Success -or $actualHash -ne $sum.Groups[1].Value) {
        throw "SHA-256 verification failed for $zipName."
    }
    Write-Host "SHA-256 verified: $actualHash" -ForegroundColor Green

    $extractDir = Join-Path $tmpRoot "extracted"
    Expand-Archive -LiteralPath $zipPath -DestinationPath $extractDir
    $dlls = @("Fm27AiAssistant.Plugin.dll", "Fm27AiAssistant.Core.dll")
    foreach ($dll in $dlls) {
        if (-not (Test-Path -LiteralPath (Join-Path $extractDir "plugin\$dll") -PathType Leaf)) {
            throw "Update archive is missing plugin\$dll."
        }
    }

    New-Item -ItemType Directory -Force -Path $pluginDir | Out-Null
    $backupDir = Join-Path $FM27Dir ("BepInEx\FM27AiAssistant-backups\" + (Get-Date -Format "yyyyMMdd-HHmmss-fff"))
    New-Item -ItemType Directory -Path $backupDir | Out-Null
    foreach ($dll in $dlls) {
        $dst = Join-Path $pluginDir $dll
        if (Test-Path -LiteralPath $dst) { Copy-Item -LiteralPath $dst -Destination $backupDir }
    }

    $installed = @()
    try {
        foreach ($dll in $dlls) {
            $dst = Join-Path $pluginDir $dll
            $installed += $dll
            Copy-Item -Force -LiteralPath (Join-Path $extractDir "plugin\$dll") -Destination $dst
            Unblock-File -LiteralPath $dst -ErrorAction SilentlyContinue
        }
    } catch {
        foreach ($dll in $installed) {
            $backup = Join-Path $backupDir $dll
            $dst = Join-Path $pluginDir $dll
            if (Test-Path -LiteralPath $backup) {
                Copy-Item -Force -LiteralPath $backup -Destination $dst
            } elseif (Test-Path -LiteralPath $dst) {
                Remove-Item -LiteralPath $dst -Force
            }
        }
        throw
    }
} finally {
    Remove-Item -LiteralPath $tmpRoot -Recurse -Force -ErrorAction SilentlyContinue
}

Write-Host ""
Write-Host "Successfully updated FM27 AI Assistant to $tag!" -ForegroundColor Green
Write-Host "Previous DLLs backed up to: $backupDir"
Write-Host "Your local settings (%LOCALAPPDATA%\FM27AiAssistant) and FM27 saves were preserved untouched."
