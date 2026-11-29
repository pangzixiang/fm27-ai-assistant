param(
    [string]$FM27Dir = ""
)

$ErrorActionPreference = "Stop"

. (Join-Path $PSScriptRoot "fm27-directory.ps1")
$FM27Dir = Resolve-FM27Directory $FM27Dir

$fmRunning = Get-Process -Name "fm" -ErrorAction SilentlyContinue
if ($fmRunning) {
    throw "Close Football Manager 27 (fm.exe) before re-enabling the mod."
}

$winhttp = Join-Path $FM27Dir "winhttp.dll"
$winhttpDisabled = Join-Path $FM27Dir "winhttp.dll.disabled"
$doorstop = Join-Path $FM27Dir "doorstop_config.ini"
$doorstopDisabled = Join-Path $FM27Dir "doorstop_config.ini.disabled"

if (Test-Path -LiteralPath $winhttpDisabled) {
    Move-Item -Force -LiteralPath $winhttpDisabled -Destination $winhttp
    Write-Host "Re-enabled doorstop proxy: winhttp.dll.disabled -> winhttp.dll"
}

if (Test-Path -LiteralPath $doorstopDisabled) {
    Move-Item -Force -LiteralPath $doorstopDisabled -Destination $doorstop
    Write-Host "Re-enabled doorstop config: doorstop_config.ini.disabled -> doorstop_config.ini"
}

Write-Host "FM27 AI Assistant mod loader is now enabled."
