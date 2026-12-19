# Windows-MCP runs in the interactive player session. No elevated desktop task.
param(
    [Parameter(Mandatory=$true)][ValidateSet('status','start','startup','exit','power-check','shutdown')][string]$Action,
    [Parameter(Mandatory=$true)][long]$Expires,
    [string]$Target = ''
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$steam = 'C:\games\Steam\steam.exe'
$fmPath = 'C:\games\Steam\steamapps\common\Football Manager 27\fm.exe'
function Assert-FreshGameRequest {
    $now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    if ($Expires -lt $now -or $Expires -gt ($now + 30)) { throw 'Stale request' }
}

Assert-FreshGameRequest
if ($Action -in 'exit','startup') {
    if ($Target -cnotmatch '\A[1-9][0-9]{0,9}-[1-9][0-9]{0,18}\z') { throw 'Invalid target' }
} elseif ($Target) { throw 'Unexpected target' }
$session = (Get-Process -Id $PID).SessionId
if ($session -eq 0 -or !(Get-Process -Name explorer -ErrorAction SilentlyContinue | Where-Object SessionId -EQ $session)) {
    Write-Output 'signedout'
    return
}
$games = @(Get-Process -Name fm -ErrorAction SilentlyContinue)
$instance = 'busy'
if ($games.Count -eq 0) {
    if ((Test-Path -LiteralPath $steam -PathType Leaf) -and (Test-Path -LiteralPath $fmPath -PathType Leaf)) {
        $instance = 'off'
    }
} elseif ($games.Count -eq 1 -and $games[0].SessionId -eq $session -and $games[0].Path -eq $fmPath) {
    $instance = "$($games[0].Id)-$($games[0].StartTime.ToUniversalTime().Ticks)"
}
if ($Action -eq 'status') { Write-Output $instance; return }
if ($Action -eq 'startup') {
    # An earlier launch may have left a rejection in this single-line log.
    if ($Target -cne $instance) { Write-Output 'changed'; return }
    $log = Get-Item -LiteralPath "$env:LOCALAPPDATA\FM27AiAssistant\bootstrap.log" -ErrorAction SilentlyContinue
    $started = $games[0].StartTime.ToUniversalTime()
    if ($log -and $log.Length -le 1024 -and $log.LastWriteTimeUtc -ge $started) {
        $line = [IO.File]::ReadAllText($log.FullName).TrimEnd()
        if ($line -cmatch '\A(\S+) FM27 Steam build ([1-9][0-9]{0,9}) is awaiting compatibility verification\.\z') {
            $at = [DateTimeOffset]::MinValue
            if ([DateTimeOffset]::TryParseExact($Matches[1], 'O', [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::None, [ref]$at) -and
                $at.UtcDateTime -ge $started -and $at -le [DateTimeOffset]::UtcNow -and !$games[0].HasExited) {
                Write-Output "unsupported-$($Matches[2])"
                return
            }
        }
    }
    # Identify the activation prompt by its window class. Never read or send codes.
    if ($games[0].MainWindowHandle -ne [IntPtr]::Zero) {
        Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
        $window = [Windows.Automation.AutomationElement]::FromHandle($games[0].MainWindowHandle)
        if ($window.Current.ProcessId -eq $games[0].Id -and $window.Current.ClassName -ceq 'DenuvoWindowClass') {
            Write-Output 'activation'
            return
        }
    }
    Write-Output 'unknown'
    return
}
if ($Action -eq 'exit') {
    if ($Target -cne $instance) { Write-Output 'changed'; return }
    $game = $games[0]
    if ($game.MainWindowHandle -eq [IntPtr]::Zero -or !$game.Responding) { throw 'Window not ready' }
    Assert-FreshGameRequest
    if (!$game.CloseMainWindow()) { throw 'Window refused close' }
} else {
    if ($instance -ne 'off' -or (Get-Process -Name fm,Fm27AiAssistant.Mcp -ErrorAction SilentlyContinue)) {
        Write-Output 'changed'
        return
    }
    Assert-FreshGameRequest
    if ($Action -eq 'start') {
        Start-Process -FilePath $steam -ArgumentList '-applaunch 4530370' -WorkingDirectory (Split-Path -Parent $steam) -WindowStyle Hidden
    } else {
        $activeApp = (Get-ItemProperty -Path 'HKCU:\Software\Valve\Steam' -Name RunningAppID -ErrorAction SilentlyContinue).RunningAppID
        if ($activeApp) { throw 'Steam game still running' }
        $shutdown = Join-Path $env:SystemRoot 'System32\shutdown.exe'
        if (!(Test-Path -LiteralPath $shutdown -PathType Leaf) -or
            !(& "$env:SystemRoot\System32\whoami.exe" /priv | Select-String -SimpleMatch 'SeShutdownPrivilege')) {
            throw 'Shutdown unavailable'
        }
        if ($Action -eq 'power-check') { Write-Output 'ready'; return }
        if ($Action -ne 'shutdown') { throw 'Unsupported action' }
        Assert-FreshGameRequest
        # No /f. A positive timeout would implicitly force applications to close.
        & $shutdown /s /t 0
        if ($LASTEXITCODE) { throw 'Shutdown refused' }
    }
}
Write-Output 'sent'
