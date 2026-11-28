param(
    [string]$FM27Dir = "D:\SteamLibrary\steamapps\common\Football Manager 27"
)

$ErrorActionPreference = "Stop"

$fmRunning = Get-Process -Name "fm" -ErrorAction SilentlyContinue
if ($fmRunning) {
    throw "Close Football Manager 27 (fm.exe) before disabling the mod."
}

$winhttp = Join-Path $FM27Dir "winhttp.dll"
$winhttpDisabled = Join-Path $FM27Dir "winhttp.dll.disabled"
$doorstop = Join-Path $FM27Dir "doorstop_config.ini"
$doorstopDisabled = Join-Path $FM27Dir "doorstop_config.ini.disabled"

if (Test-Path $winhttp) {
    Move-Item -Force $winhttp $winhttpDisabled
    Write-Host "Disabled doorstop proxy: winhttp.dll -> winhttp.dll.disabled"
} else {
    Write-Host "winhttp.dll is already disabled or not present."
}

if (Test-Path $doorstop) {
    Move-Item -Force $doorstop $doorstopDisabled
    Write-Host "Disabled doorstop config: doorstop_config.ini -> doorstop_config.ini.disabled"
}

Write-Host "FM27 mod loader is now disabled. Your saves and local config remain untouched."
