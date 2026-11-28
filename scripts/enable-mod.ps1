param(
    [string]$FM27Dir = "D:\SteamLibrary\steamapps\common\Football Manager 27"
)

$ErrorActionPreference = "Stop"

$fmRunning = Get-Process -Name "fm" -ErrorAction SilentlyContinue
if ($fmRunning) {
    throw "Close Football Manager 27 (fm.exe) before re-enabling the mod."
}

$winhttp = Join-Path $FM27Dir "winhttp.dll"
$winhttpDisabled = Join-Path $FM27Dir "winhttp.dll.disabled"
$doorstop = Join-Path $FM27Dir "doorstop_config.ini"
$doorstopDisabled = Join-Path $FM27Dir "doorstop_config.ini.disabled"

if (Test-Path $winhttpDisabled) {
    Move-Item -Force $winhttpDisabled $winhttp
    Write-Host "Re-enabled doorstop proxy: winhttp.dll.disabled -> winhttp.dll"
}

if (Test-Path $doorstopDisabled) {
    Move-Item -Force $doorstopDisabled $doorstop
    Write-Host "Re-enabled doorstop config: doorstop_config.ini.disabled -> doorstop_config.ini"
}

Write-Host "FM27 AI Assistant mod loader is now enabled."
