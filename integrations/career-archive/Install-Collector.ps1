[CmdletBinding()]
param([Parameter(Mandatory)][string]$ConfigPath)
$ErrorActionPreference = 'Stop'
$cfg = Get-Content -Raw -Encoding UTF8 -LiteralPath $ConfigPath | ConvertFrom-Json
if (([uri]$cfg.endpoint).Scheme -ne 'https' -or $cfg.token.Length -lt 32 -or !$cfg.branchPrefix) {
    throw 'A private HTTPS collector endpoint, token, and career branch prefix are required.'
}
$dir = Join-Path $env:LOCALAPPDATA 'FM27AiAssistant\career-archive'
$null = New-Item -ItemType Directory -Force -Path $dir
$script = Join-Path $dir 'Collect-Career.ps1'
$config = Join-Path $dir 'collector.json'
if (Get-ScheduledTask -TaskName 'FM27CareerArchive' -ErrorAction SilentlyContinue) {
    Stop-ScheduledTask -TaskName 'FM27CareerArchive'
}
if ((Resolve-Path $ConfigPath).Path -ne $config) {
    Copy-Item -LiteralPath $ConfigPath -Destination $config -Force
}
$source = Join-Path $PSScriptRoot 'Collect-Career.ps1'
if ($source -ne $script) { Copy-Item -LiteralPath $source -Destination $script -Force }
$account = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
$action = New-ScheduledTaskAction -Execute 'powershell.exe' -Argument ('-NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy RemoteSigned -File "'+$script+'"')
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $account
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([timespan]::Zero) -RestartCount 20 -RestartInterval (New-TimeSpan -Minutes 1) -MultipleInstances IgnoreNew -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
Register-ScheduledTask -TaskName 'FM27CareerArchive' -Action $action -Trigger $trigger -Settings $settings -User $account -Force | Out-Null
Start-ScheduledTask -TaskName 'FM27CareerArchive'
