# Run elevated once. The server itself must stay in the player's limited, interactive session.
param([Parameter(Mandatory=$true)][string]$Player)
$ErrorActionPreference = 'Stop'
$dir = $PSScriptRoot
Set-Location -LiteralPath $dir
$user = [Security.Principal.WindowsIdentity]::GetCurrent().Name
if ($user -ne "$env:COMPUTERNAME\$Player") { throw 'Wrong player' }
$ips = @(& "$dir\venv\Scripts\python.exe" -I -c "import tomllib; print(*tomllib.load(open('server.toml','rb'))['security']['ip_allowlist'],sep='\n')")
if ($LASTEXITCODE -or !$ips.Count) { throw 'Missing allowlist' }
$name = 'Windows-MCP'
$action = New-ScheduledTaskAction -Execute "$dir\venv\Scripts\pythonw.exe" -Argument '-I -X utf8 serve.py' -WorkingDirectory $dir
$principal = New-ScheduledTaskPrincipal -UserId $user -LogonType Interactive -RunLevel Limited
$trigger = New-ScheduledTaskTrigger -AtLogOn -User $user
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 10 -RestartInterval (New-TimeSpan -Minutes 1) -MultipleInstances IgnoreNew
New-NetFirewallRule -Name 'Windows-MCP-Private' -DisplayName 'Windows-MCP HTTPS (trusted controllers)' -Action Allow -Direction Inbound -Profile Private -LocalPort 5729 -Protocol TCP -RemoteAddress $ips | Out-Null
Register-ScheduledTask -TaskName $name -Action $action -Principal $principal -Trigger $trigger -Settings $settings | Out-Null
Start-ScheduledTask -TaskName $name
