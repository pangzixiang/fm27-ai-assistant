# Forced command for a restricted OpenSSH key. The player name is fixed in
# authorized_keys. Ignore SSH_ORIGINAL_COMMAND and read only the bounded protocol.
param([Parameter(Mandatory=$true)][string]$Player)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$steam = 'C:\games\Steam\steam.exe'
$fmPath = 'C:\games\Steam\steamapps\common\Football Manager 27\fm.exe'
$account = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
if ($account -ne "$env:COMPUTERNAME\$Player") { exit 11 }
$line = [Console]::ReadLine()
if ($line -cnotmatch '\A(status|start|exit [1-9][0-9]{0,9}-[1-9][0-9]{0,18}) ([1-9][0-9]{9})\z') { exit 12 }
$request = $Matches[1]
$expires = [long]$Matches[2]
function Assert-FreshGameRequest {
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    if ($expires -lt $now -or $expires -gt ($now + 30)) { throw 'Stale request' }
}
Assert-FreshGameRequest
$desktop = @(Get-Process -Name explorer -IncludeUserName -ErrorAction SilentlyContinue |
    Where-Object { $_.UserName -eq $account -and $_.SessionId -gt 0 } |
    Select-Object -ExpandProperty SessionId -Unique)
if ($desktop.Count -ne 1) { Write-Output 'signedout'; exit 0 }
$session = [int]$desktop[0]
$games = @(Get-Process -Name fm -ErrorAction SilentlyContinue)
$instance = 'busy'
if ($games.Count -eq 0) {
    if ((Test-Path -LiteralPath $steam -PathType Leaf) -and (Test-Path -LiteralPath $fmPath -PathType Leaf)) {
        $instance = 'off'
    }
} elseif ($games.Count -eq 1 -and $games[0].SessionId -eq $session -and $games[0].Path -eq $fmPath) {
    $instance = "$($games[0].Id)-$($games[0].StartTime.ToUniversalTime().Ticks)"
}
if ($request -eq 'status') { Write-Output $instance; exit 0 }
if ($request -eq 'start') {
    if ($instance -ne 'off') { Write-Output 'changed'; exit 0 }
    $processId = 0
    $ticks = 0
} else {
    if ($request -cne "exit $instance") { Write-Output 'changed'; exit 0 }
    $processId = $games[0].Id
    $ticks = $games[0].StartTime.ToUniversalTime().Ticks
}

# Session 0 has no desktop. The short-lived task has no logon or time trigger.
# Only checked integers are substituted into the fixed local script.
$program = {
    param([int]$session, [int]$processId, [long]$ticks, [long]$expires)
    $ErrorActionPreference = 'Stop'
    if ((Get-Process -Id $PID).SessionId -ne $session -or
        [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() -gt $expires) { exit 20 }
    if ($processId -eq 0) {
        if (Get-Process -Name fm -ErrorAction SilentlyContinue) { exit 21 }
        Start-Process -FilePath 'C:\games\Steam\steam.exe' -ArgumentList '-applaunch 4530370' -WorkingDirectory 'C:\games\Steam' -WindowStyle Hidden
    } else {
        $game = Get-Process -Id $processId
        if ($game.Path -ne 'C:\games\Steam\steamapps\common\Football Manager 27\fm.exe' -or
            $game.SessionId -ne $session -or $game.StartTime.ToUniversalTime().Ticks -ne $ticks -or
            $game.MainWindowHandle -eq [IntPtr]::Zero -or !$game.Responding) { exit 22 }
        if (!$game.CloseMainWindow()) { exit 23 }
    }
    exit 0
}
$text = "& { $program } $session $processId $ticks $expires"
$encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($text))
$action = New-ScheduledTaskAction -Execute "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe" -Argument "-NoProfile -NonInteractive -WindowStyle Hidden -EncodedCommand $encoded"
$principal = New-ScheduledTaskPrincipal -UserId $account -LogonType Interactive -RunLevel Limited
$name = 'FM27-OnDemand-' + [guid]::NewGuid().ToString('N')
$settings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit (New-TimeSpan -Seconds 20) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
Register-ScheduledTask -TaskName $name -Principal $principal -Action $action -Settings $settings | Out-Null
try {
    Assert-FreshGameRequest
    Start-ScheduledTask -TaskName $name
    for ($i = 0; $i -lt 24; $i++) {
        Start-Sleep -Milliseconds 250
        $info = Get-ScheduledTaskInfo -TaskName $name
        if ($info.LastRunTime.Year -gt 2000 -and $info.LastTaskResult -ne 267009 -and
            (Get-ScheduledTask -TaskName $name).State -eq 'Ready') {
            if ($info.LastTaskResult -ne 0) { throw 'Desktop action refused' }
            Write-Output 'sent'
            return
        }
    }
    throw 'Desktop result unknown'
} finally {
    Unregister-ScheduledTask -TaskName $name -Confirm:$false
}
