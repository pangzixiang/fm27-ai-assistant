param(
    [string]$FM27Dir = ""
)

$ErrorActionPreference = "Stop"

. (Join-Path $PSScriptRoot "fm27-directory.ps1")
$FM27Dir = Resolve-FM27Directory $FM27Dir

$fmRunning = Get-Process -Name "fm" -ErrorAction SilentlyContinue
if ($fmRunning) {
    throw "Close Football Manager 27 (fm.exe) before disabling the mod."
}

$winhttp = Join-Path $FM27Dir "winhttp.dll"
$winhttpDisabled = Join-Path $FM27Dir "winhttp.dll.disabled"
$doorstop = Join-Path $FM27Dir "doorstop_config.ini"
$doorstopDisabled = Join-Path $FM27Dir "doorstop_config.ini.disabled"

if (Test-Path -LiteralPath $winhttp) {
    Move-Item -Force -LiteralPath $winhttp -Destination $winhttpDisabled
    Write-Host "Disabled doorstop proxy: winhttp.dll -> winhttp.dll.disabled"
} else {
    Write-Host "winhttp.dll is already disabled or not present."
}

if (Test-Path -LiteralPath $doorstop) {
    Move-Item -Force -LiteralPath $doorstop -Destination $doorstopDisabled
    Write-Host "Disabled doorstop config: doorstop_config.ini -> doorstop_config.ini.disabled"
}

Write-Host "FM27 mod loader is now disabled. Your saves and local config remain untouched."
