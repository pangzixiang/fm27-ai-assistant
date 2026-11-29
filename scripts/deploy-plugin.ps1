param(
    [string]$FM27Dir = "",
    [string]$BuildDir = ""
)

$ErrorActionPreference = "Stop"

. (Join-Path $PSScriptRoot "fm27-directory.ps1")
$FM27Dir = Resolve-FM27Directory $FM27Dir

if ([string]::IsNullOrWhiteSpace($BuildDir)) {
    $BuildDir = Join-Path $PSScriptRoot "..\src\Fm27AiAssistant.Plugin\bin\Release\net6.0"
}

$pluginDll = Join-Path $BuildDir "Fm27AiAssistant.Plugin.dll"
$coreDll = Join-Path $BuildDir "Fm27AiAssistant.Core.dll"

if (-not (Test-Path -LiteralPath $pluginDll) -or -not (Test-Path -LiteralPath $coreDll)) {
    throw "Build outputs not found in $BuildDir. Run 'dotnet build Fm27AiAssistant.slnx -c Release' first."
}

$fmRunning = Get-Process -Name "fm" -ErrorAction SilentlyContinue
if ($fmRunning) {
    throw "Football Manager 27 (fm.exe) is currently running. Close FM27 before deploying plugin DLLs."
}

$dest = Join-Path $FM27Dir "BepInEx\plugins\Fm27AiAssistant"
New-Item -ItemType Directory -Force -Path $dest | Out-Null
Copy-Item -Force -LiteralPath $pluginDll -Destination (Join-Path $dest "Fm27AiAssistant.Plugin.dll")
Copy-Item -Force -LiteralPath $coreDll -Destination (Join-Path $dest "Fm27AiAssistant.Core.dll")

Write-Host "Deployed FM27 AI Assistant plugin to $dest"
Get-ChildItem $dest | Format-Table Name, Length, LastWriteTime
