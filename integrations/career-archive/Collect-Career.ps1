param(
    [string]$Config = (Join-Path $PSScriptRoot 'collector.json'),
    [switch]$Once
)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$cfg = Get-Content -Raw -Encoding UTF8 -LiteralPath $Config | ConvertFrom-Json
if ([string]::IsNullOrWhiteSpace($cfg.branchPrefix)) {throw 'Career branch prefix required'}
if (([uri]$cfg.endpoint).Scheme -ne 'https') { throw 'Archive endpoint must use HTTPS.' }
$folder = Join-Path $env:LOCALAPPDATA 'FM27AiAssistant\career-archive'
$queue = Join-Path $folder 'outbox'
$null = New-Item -ItemType Directory -Force -Path $queue
$statePath = Join-Path $folder 'cursor.json'
$utf8 = New-Object System.Text.UTF8Encoding($false)
$state = @{ branch=''; day=''; month=''; attempt=''; fixture=''; cursor=0; live=$false; lastReport=''; epoch=''; players=@(); club=''; profileMonth=''; firstMatch=''; anchored=$false }
if (Test-Path $statePath) {
    $saved = Get-Content -Raw -Encoding UTF8 $statePath | ConvertFrom-Json
    foreach ($p in $saved.PSObject.Properties) { $state[$p.Name]=$p.Value }
}
function Save-JsonFile($path,$value) {
    $stage=$path+'.tmp'
    [IO.File]::WriteAllText($stage,($value | ConvertTo-Json -Depth 80 -Compress),$utf8)
    if ([IO.File]::Exists($path)) { [IO.File]::Replace($stage,$path,($path+'.previous')) }
    else { [IO.File]::Move($stage,$path) }
}
function Record($kind,$body) {
    $id=[guid]::NewGuid().ToString('N')
    $at=[DateTime]::UtcNow.ToString('o')
    $packet=[ordered]@{id=$id;at=$at;kind=$kind;branch=$flow.saveBranchKey;club=$flow.clubName;day=$flow.currentDate;attempt=$state.attempt;body=$body}
    Save-JsonFile (Join-Path $queue (([DateTime]::UtcNow.Ticks).ToString('D19')+'-'+$id+'.json')) $packet
}
$headers=@{Accept='application/json, text/event-stream'}
function Rpc($method,$params) {
    $json=@{jsonrpc='2.0';id=1;method=$method;params=$params} | ConvertTo-Json -Depth 12 -Compress
    $reply=Invoke-WebRequest -UseBasicParsing -TimeoutSec 16 -Method Post -Uri 'http://127.0.0.1:5728/mcp' -Headers $headers -ContentType 'application/json' -Body $utf8.GetBytes($json)
    if ($reply.Headers['Mcp-Session-Id']) { $headers['Mcp-Session-Id']=[string]$reply.Headers['Mcp-Session-Id'] }
    $raw=$utf8.GetString($reply.RawContentStream.ToArray())
    if ($raw -match '(?m)^data: (.+)$') { $raw=$Matches[1] }
    $response=$raw | ConvertFrom-Json
    if ($response.error) {throw $response.error.message}
    return $response.result
}
function Read-Tool($name,$arguments) {
    $r=Rpc 'tools/call' @{name=$name;arguments=$arguments}
    $v=$r.structuredContent
    if (!$v) { $v=$r.content[0].text | ConvertFrom-Json }
    if ($v.ok -eq $false -or $v.status -eq 'Busy') {throw "Read incomplete: $name $($v.status) $($v.error)"}
    return $v
}
function Sample {
    if (!$headers['Mcp-Session-Id']) {
        $null=Rpc 'initialize' @{protocolVersion='2025-03-26';capabilities=@{};clientInfo=@{name='fm27-career-reader';version='1.0'}}
    }
    $ob=Read-Tool 'get_game_flow_state' @{}
    $flow=$ob.data
    if (!$flow.isLoaded -or $ob.transient -or $flow.isProcessing -or $flow.isSaving -or !$flow.currentDate -or !$flow.clubName) {return}
    if (!$flow.saveBranchKey.StartsWith([string]$cfg.branchPrefix,[StringComparison]::Ordinal)) {return}
    if ($state.branch -ne $flow.saveBranchKey) {
        $state.branch=$flow.saveBranchKey; $state.day=''; $state.month=''; $state.profileMonth=''; $state.players=@(); $state.attempt=''; $state.fixture=''; $state.live=$false; $state.lastReport=''; $state.anchored=$false
    }
    if ($flow.stage -eq 'MatchReplay') {return}
    if ($state.epoch -ne $ob.stateEpoch) {
        if ($state.live -and $flow.isDuringMatch) {$state.live=$false}
        $state.cursor=0; $state.epoch=$ob.stateEpoch
    }
    if ($flow.isDuringMatch) {
        if ([string]::IsNullOrWhiteSpace($flow.matchId)) {return}
        if (!$state.live -or $state.fixture -ne [string]$flow.matchId) {
            $state.attempt=[guid]::NewGuid().ToString('N'); $state.fixture=[string]$flow.matchId; $state.kickoffDay=$flow.currentDate; $state.live=$true
            $state.settling=''; $state.lastLive=''; Record 'kickoff' @{fixture=$state.fixture}
            Save-JsonFile $statePath $state
        }
        $events=Read-Tool 'wait_for_match_event' @{since_seq=[long]$state.cursor;timeout_seconds=0;limit=200}
        if ($events.events.Count) {
            $currentEvents=@($events.events | Where-Object {$_.matchId -eq $state.fixture})
            $gap=($state.cursor -gt 0 -and [long]$events.events[0].seq -gt ([long]$state.cursor+1))
            if ($currentEvents.Count) {Record 'events' @{fixture=$state.fixture;events=$currentEvents;epoch=$ob.stateEpoch;gap=$gap}}
            $state.cursor=$events.cursorSeq
        }
        $live=(Read-Tool 'get_live_match_state' @{}).data
        if ($live.isDuringMatch -and $live.matchId -eq $flow.matchId) {
            $marker="$($live.minute)|$($live.homeScore)|$($live.awayScore)|$($live.activeTacticSlot)|$($live.subsUsed)"
            if ($marker -ne $state.lastLive) {
                Record 'live' ($live | Select-Object matchId,minute,homeTeam,awayTeam,homeScore,awayScore,lineup,bench,stats,liveStats,activeTacticSlot,tacticSlots,mentality)
                $state.lastLive=$marker
            }
        }
    } else {
        $month=([string]$flow.currentDate).Substring(0,7)
        if ($flow.currentDate -ne $state.day -or $state.live -or (Get-Date) -gt $script:nextSchedule) {
            $s=(Read-Tool 'get_schedule_and_standings' @{future_count=4}).data
            $check=(Read-Tool 'get_game_flow_state' @{}).data
            if (!$check.isLoaded -or $check.saveBranchKey -ne $flow.saveBranchKey -or $check.currentDate -ne $flow.currentDate -or $check.isDuringMatch) {return}
            $last=$s.lastMatch
            if (!$state.anchored -and !$state.live) {
                $state.firstMatch=[string]$last.matchId; $state.anchored=$true
                Record 'baseline' @{previous=$state.firstMatch;standing=$s.leagueStandingSummary}
            }
            if (($state.day -and $flow.currentDate -lt $state.day) -or ($state.lastMatchDate -and $last.matchDate -and $last.matchDate -lt $state.lastMatchDate)) {
                Record 'rewind' @{previous=$state.day;lastMatch=$last.matchId;lastDate=$last.matchDate}
                $state.month=''; $state.lastReport=''; $state.attempt=''; $state.players=@()
            }
            $sig="$($last.matchId)|$($last.finalScore)"
            if ($last.matchId -and $last.finalScore -and ($last.matchId -ne $state.firstMatch -or $state.live) -and ($sig -ne $state.lastReport -or $state.live)) {
                # A stale prior report can remain visible while the final screen is settling.
                if ($state.live -and $state.fixture -and $last.matchId -ne $state.fixture -and $last.matchDate -ne $state.kickoffDay) {
                    if (!$state.settling -or ((Get-Date) - [datetime]$state.settling).TotalSeconds -lt 75) {
                        if (!$state.settling) {$state.settling=(Get-Date).ToString('o')}
                        return
                    }
                    # An unloaded/abandoned attempt keeps its original kickoff, lineup and events.
                    $state.live=$false; $state.attempt=''; $state.fixture=''; $state.settling=''
                    return
                }
                Record 'result' @{match=$last;standing=$s.leagueStandingSummary;fixture=$state.fixture}
                $state.lastReport=$sig; $state.attempt=''; $state.fixture=''; $state.anchored=$true
            }
            if ($state.live -and !$last.finalScore) {return}
            $state.lastMatchDate=$last.matchDate
            if ($flow.currentDate -ne $state.day) { Record 'standing' @{standing=$s.leagueStandingSummary;upcoming=$s.upcomingFixtures} }
            $state.live=$false; $state.settling=''; $state.day=$flow.currentDate
            $script:nextSchedule=(Get-Date).AddSeconds(35)
        }
        $snapshotPeriod=$month
        if ($flow.currentDate -match '-(01|08)-31$') {$snapshotPeriod=$flow.currentDate}
        if ($snapshotPeriod -ne $state.month) {
            $squad=(Read-Tool 'get_squad' @{limit=28}).data
            if ($squad.players.Count) {
                $check=(Read-Tool 'get_game_flow_state' @{}).data
                if ($check.saveBranchKey -ne $flow.saveBranchKey -or $check.currentDate -ne $flow.currentDate) {return}
                Record 'squad' $squad
                $state.month=$snapshotPeriod; $state.players=@($squad.players | ForEach-Object {$_[0]})
            }
        } elseif ($state.windowPeriod -ne $snapshotPeriod) {
            $offers=(Read-Tool 'get_transfers_and_contracts' @{section='offers'}).data
            $check=(Read-Tool 'get_game_flow_state' @{}).data
            if ($check.saveBranchKey -ne $flow.saveBranchKey -or $check.currentDate -ne $flow.currentDate) {return}
            if ($null -ne $offers) {Record 'window' $offers; $state.windowPeriod=$snapshotPeriod}
        } elseif ($state.players.Count) {
            $player=$state.players[0]
            try { $profile=(Read-Tool 'get_player_detail' @{query=[string]$player}).data }
            catch {
                $state.players=@($state.players | Select-Object -Skip 1)+@($player)
                Save-JsonFile $statePath $state
                throw
            }
            $check=(Read-Tool 'get_game_flow_state' @{}).data
            if ($check.saveBranchKey -ne $flow.saveBranchKey -or $check.currentDate -ne $flow.currentDate) {return}
            if ($profile.id -eq $player) { Record 'player' $profile }
            $state.players=@($state.players | Select-Object -Skip 1)
        }
    }
    Save-JsonFile $statePath $state
}
function Send-Outbox {
    foreach ($f in (Get-ChildItem -LiteralPath $queue -Filter '*.json' | Sort-Object Name | Select-Object -First 30)) {
        $argsList=@('--silent','--show-error','--fail','--max-time','8','--noproxy','*','--header','Content-Type: application/json','--data-binary',('@'+$f.FullName))
        if ($cfg.connectTo) {$argsList+=@('--connect-to',[string]$cfg.connectTo)}
        $raw=('header = "Authorization: Bearer '+$cfg.token+'"') | curl.exe --config - @argsList $cfg.endpoint
        if ($LASTEXITCODE -ne 0) {throw "Archive returned curl exit $LASTEXITCODE"}
        $reply=$raw | ConvertFrom-Json
        if ($reply.id -ne ($f.BaseName.Split('-')[-1])) {throw 'Missing receipt'}
        Remove-Item -LiteralPath $f.FullName
    }
}
function Log-Problem($where,$msg) {
    $line="$where $msg"
    if ($line -ne $script:lastProblem) {
        [IO.File]::AppendAllText((Join-Path $folder 'collector.log'),([DateTime]::UtcNow.ToString('o')+' '+$line+[Environment]::NewLine),$utf8)
        $script:lastProblem=$line
    }
}
$script:nextSchedule=Get-Date
do {
    try { if (Get-Process -Name fm -ErrorAction SilentlyContinue) {Sample} } catch { $headers.Remove('Mcp-Session-Id'); Log-Problem 'sample' $_.Exception.Message }
    try { Send-Outbox } catch { Log-Problem 'upload' $_.Exception.Message }
    if (!$Once) { if ($state.live) {Start-Sleep -Seconds 3} else {Start-Sleep -Seconds 9} }
} while (!$Once)
