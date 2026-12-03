#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$sourceTools = Join-Path $PSScriptRoot '../tools'
$root = Join-Path (Split-Path -Parent $PSScriptRoot) ('.tmp/nrfw-playtest-test-' + [guid]::NewGuid())
$tools = Join-Path $root 'tools'
$scan = Join-Path $tools 'nrfw-playtest-scan.ps1'
$report = Join-Path $tools 'nrfw-playtest-report.ps1'
$oldLocalAppData = $env:LOCALAPPDATA
$oldLinesConfig = $env:NRFW_LINES_CONFIG
$oldProfile = $env:USERPROFILE
$script:passed = 0
function Assert($condition, [string]$message) {
    if (-not $condition) { throw "FAIL: $message" }
    $script:passed++
}
function Reject([scriptblock]$Command, [string]$Pattern) {
    $failure = try { & $Command | Out-Null; '' } catch { $_.Exception.Message }
    Assert ($failure -match $Pattern) "expected '$Pattern', got '$failure'"
}
function Put([string]$Path, [string]$Text) {
    [IO.Directory]::CreateDirectory((Split-Path -Parent $Path)) | Out-Null
    [IO.File]::WriteAllText($Path, $Text)
}
function Log([string]$Path, [string]$Text, [datetime]$Modified) {
    Put $Path $Text
    [IO.File]::SetLastWriteTime($Path, $Modified)
}
function FixtureGit([string[]]$GitArgs) {
    & git -C $root @GitArgs
    if ($LASTEXITCODE -ne 0) { throw "Fixture git failed: $GitArgs" }
}
# Replace the two OS queries; keep the actual scanner, XML decoder and checker.
function Get-WinEvent {
    [CmdletBinding()] param([hashtable]$FilterHashtable)
    $eventFixture.filters.Add($FilterHashtable)
    $eventFixture.events
}
function FixtureEvent($Game, $When, $Code, $Offset, $Module = 'GameAssembly.dll') {
    $event = [pscustomobject]@{ TimeCreated = $When; Xml = @"
<Event><EventData><Data Name="AppName">NoRestForTheWicked.exe</Data><Data Name="AppPath">$([Security.SecurityElement]::Escape((Join-Path $Game 'NoRestForTheWicked.exe')))</Data><Data Name="ModuleName">$Module</Data><Data Name="ExceptionCode">$Code</Data><Data Name="FaultingOffset">$Offset</Data></EventData></Event>
"@ }
    $event | Add-Member ScriptMethod ToXml { $this.Xml }
    $event
}
function Get-Process {
    [CmdletBinding()] param([string]$Name)
    $processFixture.checks++
    if ($processFixture.checks -in $processFixture.runningChecks -and $Name -eq 'NoRestForTheWicked') {
        [pscustomobject]@{ Path = "$public/NoRestForTheWicked.exe" }
    }
}
try {
    $env:LOCALAPPDATA = Join-Path $root 'appdata'
    $env:USERPROFILE = Join-Path $root 'profile'
    $env:NRFW_LINES_CONFIG = $null
    $state = Join-Path $env:LOCALAPPDATA 'NRFW/playtest'
    [IO.Directory]::CreateDirectory($tools) | Out-Null
    Copy-Item -Path "$sourceTools/Nrfw*.ps1", "$sourceTools/nrfw-playtest-*.ps1", "$sourceTools/playtest-ticket-check.ps1", "$sourceTools/sync-ticket-snapshot.ps1" -Destination $tools
    Put "$root/docs/tickets/BOARD.md" '# Main fixture board'
    FixtureGit @('init', '-q', '-b', 'main')
    FixtureGit @('config', 'user.name', 'Fixture')
    FixtureGit @('config', 'user.email', 'fixture')
    FixtureGit @('config', 'commit.gpgsign', 'false')
    FixtureGit @('add', 'docs/tickets/BOARD.md')
    FixtureGit @('commit', '-qm', 'Public board')
    FixtureGit @('update-ref', 'refs/remotes/origin/main', 'HEAD')
    FixtureGit @('checkout', '-qb', 'excavation')
    Put "$root/docs/tickets/BOARD.md" '| [T-1067](T-1067.md) | 待试玩验证 |'
    $ticketSnapshotDir = Join-Path $env:LOCALAPPDATA 'NRFW/ticket-snapshots'
    [IO.Directory]::CreateDirectory($ticketSnapshotDir) | Out-Null
    . (Join-Path $tools 'NrfwTicketSnapshot.ps1')
    foreach ($snapshot in (ConvertTo-NrfwTicketSnapshots -Issues @() -PullRequests @())) {
        Put (Join-Path $ticketSnapshotDir ($snapshot.line + '.json')) (ConvertTo-Json -InputObject $snapshot -Depth 8)
    }
    $ticketIssue = @{ number=105; title='T-1067 Fixture'; state='open'; pull_request=$null; labels=@(@{name='line:excavation'},@{name='待试玩验证'}) }
    foreach ($snapshot in (ConvertTo-NrfwTicketSnapshots -Issues @($ticketIssue) -PullRequests @())) {
        Put (Join-Path $ticketSnapshotDir ($snapshot.line + '.json')) (ConvertTo-Json -InputObject $snapshot -Depth 8)
    }
    FixtureGit @('commit', '-qam', 'Excavation board')
    FixtureGit @('checkout', '-q', 'main')

    $public = "$root/public library/steamapps/common/NoRestForTheWicked"
    $dig = "$root/dig library/steamapps/common/NoRestForTheWicked"
    $save = "$root/dig save data"
    $localLow = "$env:USERPROFILE/AppData/LocalLow"
    $cfg = @{
        public = @{ gameRoot = $public; backupRoot = "$root/backups/public" }
        excavation = @{ gameRoot = $dig; backupRoot = "$root/backups/excavation"; dataStoreRoot = $save }
    }
    $config = Join-Path $env:LOCALAPPDATA 'NRFW/nrfw-lines.json'
    Put $config ($cfg | ConvertTo-Json)
    $day = [datetime]::new(2026, 12, 2, 0, 0, 0, [DateTimeKind]::Local)
    foreach ($line in 'public', 'excavation') {
        $game = $cfg[$line].gameRoot
        Put "$(Split-Path -Parent (Split-Path -Parent $game))/appmanifest_1371980.acf" '"buildid" "101"'
        Put "$game/Mods/NRFW-INSTALLED.json" (@{ line = $line; current = @{
            ref = if ($line -eq 'public') { 'main' } else { $line }
            installedUtc = $day.AddHours(22).ToUniversalTime().ToString('o'); commit = '123456789'; session = "fixture-$line"
            tickets = @('T-071'); dlls = @(@{ name = 'DemoCore'; version = '1.2.3'; commit = 'abcdef123' })
        } } | ConvertTo-Json -Depth 5)
    }
    $pLogs = "$public/MelonLoader"
    $dLogs = "$dig/MelonLoader"
    $afterMidnight = $day.AddDays(1)
    $startup = @'
[23:58:01.123] Start Time: 2026-12-02 23:58:01.123
[23:58:01.123] MelonLoader v0.7.3 Open-Beta
[23:58:02.000] DemoCore v1.2.3
[23:58:02.001] by NRFW research
'@
    $archived = @"
$startup
[23:58:03.000] [DemoCore] [nrfw-build] plugin=DemoCore version=1.2.3 line=public branch=main commit=abcdef1 dirty=false built=2026-12-02T00:00:00Z
[23:58:04.000] [ERROR] Exception: first
[23:58:05.000] System.InvalidOperationException: second
[23:58:06.000] Unstable environment
[23:58:07.000] [ERROR] fourth
[23:58:08.000] [DemoCore] Error: fifth
[23:58:09.000] [ERROR] sixth
[00:00:03.456] Goodbye
"@
    Log "$pLogs/Logs/finished,public.log" $archived $afterMidnight.AddSeconds(20)
    Log "$pLogs/Logs/same-time.log" ($archived.Replace('Goodbye', 'goodbye')) $afterMidnight.AddSeconds(20)
    Log "$pLogs/Logs/26-12-2_21-59-59.log" '[21:59:59.999] MelonLoader v0.7.3 Open-Beta' $afterMidnight.AddMinutes(1)
    Log "$pLogs/Logs/26-12-2_22-0-0.log" '[22:00:00.000] MelonLoader v0.7.3 Open-Beta' $afterMidnight.AddMinutes(1)
    $activePrefix = (@('[00:15:01.042] MelonLoader v0.7.3 Open-Beta') + @(1..39 | ForEach-Object { "[00:15:01.043] Startup line $_" })) -join "`n"
    Log "$pLogs/Latest.log" $startup.Replace('2026-12-02 23:58:01.123', '2026-12-03 00:16:00.000') $afterMidnight.AddDays(5).AddMinutes(16)
    Log "$pLogs/Logs/26-12-3_0-15-0.log" "$activePrefix`n[00:15:05.000] Archive tail" $afterMidnight.AddDays(5).AddMinutes(15)
    Log "$dLogs/Latest.log" @"
$startup
[23:58:03.000] [Excavation_Mode] EXCAVATION MODE state=pending offline=unknown datastore=unknown gameRoot=$dig reason=startup
[23:58:04.000] [Excavation_Mode] EXCAVATION MODE state=ready offline=True datastore=$save gameRoot=$dig reason=initialized
[23:58:05.000] [NRFW_World_Events_Director] [world-events] new Quantum simulation detected; session baselines reset
untimed trailer
"@ $day.AddHours(23).AddMinutes(59)

    $player = "$localLow/Moon Studios/NoRestForTheWicked/Player.log"
    $prev = Join-Path (Split-Path -Parent $player) 'Player-prev.log'
    $clock = $day.AddHours(23).AddMinutes(58).AddSeconds(2).ToUniversalTime()
    function Stamp([int]$ms) { $clock.AddMilliseconds($ms).ToString('yyyy-MM-ddTHH:mm:ss.fff') }
    function Header($game, $ms) { "$(Stamp $ms)|?|42||[Subsystems] Discovering subsystems at path $($game.Replace('\','/'))/NoRestForTheWicked_Data/UnitySubsystems" }
    $storm = @(
        Header $dig 0
        foreach ($ms in 100,200,300,400,500,600,1100) { "$(Stamp $ms)|E|42||catching exception at UpdateActionLayerAction Quantum.LookupException: ID -$ms"; '   at stack only' }
        foreach ($suffix in '000D','0049','007B','002B','005D','0053','0017','0021') {
            "$(Stamp 2000)|E|42||Loading Quantum View for [F782DACE9D90$suffix] did not succeed. Status: Failed"
        }
        "$(Stamp 1200)|X|42||other error"
        "$(Stamp 4000)|E|42||Unstable environment, too many exceptions, terminating build."
    ) -join "`n"
    Put $prev $storm
    Put $player (Header $public 300000) # Same root as public sessions, but starts too late.
    $eventFixture = @{ filters = [Collections.Generic.List[hashtable]]::new(); events = @() }
    $processFixture = @{ checks = 0; runningChecks = @(2) }
    $summary = @(& $scan)
    Assert ($summary[0] -eq 'New queued sessions: 3') 'process started during enumeration: skip both newest public files, keep distinct same-time archives'
    Assert (@($summary -match ' excavation .* activity=True world=未确认 melonErrors=0 unityErrors=9 exit=看门狗异常风暴 ').Count -eq 1) 'summary includes activity, world evidence, both error counts and exit type'
    Assert ($processFixture.checks -eq 4) "process checked twice per line, got $($processFixture.checks)"
    $processFixture.runningChecks = @(1)
    $processFixture.checks = 0
    $env:NRFW_LINES_CONFIG = "$root/missing.json"
    $json = & $scan -Json -LinesConfig $config
    Assert ($processFixture.checks -eq 4) 'process still checked after enumeration when already running'
    Assert ($json.Trim().StartsWith('[')) '-Json emits a JSON array without summary text'
    $queue = $json | ConvertFrom-Json -NoEnumerate
    $pubRun = $queue | Where-Object logPath -like '*finished,public.log'
    $otherRun = $queue | Where-Object logPath -like '*same-time.log'
    $digRun = $queue | Where-Object line -eq 'excavation'
    Assert ($queue.Count -eq 3 -and $pubRun -and $otherRun -and $digRun) 'running Latest and newest archive, pre-install and equal-time sessions ignored'
    Assert ($pubRun.startUtc -eq $digRun.startUtc -and $pubRun.startUtc -eq $otherRun.startUtc -and @($queue.key | Sort-Object -CaseSensitive -Unique).Count -eq 3) 'same start does not merge independent sessions or lines'
    Assert ([datetime]$pubRun.startUtc -eq $day.AddHours(23).AddMinutes(58).AddSeconds(1.123).ToUniversalTime()) 'full startup timestamp wins over mtime'
    Assert ([datetime]$pubRun.endUtc -eq $afterMidnight.AddSeconds(3.456).ToUniversalTime()) 'end uses timestamp on the last line'
    Assert ([datetime]$digRun.endUtc -eq $day.AddHours(23).AddMinutes(59).ToUniversalTime()) 'untimed final line falls back to mtime'
    Assert (-not $pubRun.gameplay -and $digRun.gameplay) 'only actual gameplay evidence counts'
    Assert ($pubRun.playtestTicketCheck -match '=== Log: finished,public\.log' -and $pubRun.playtestTicketCheck -match '游戏活动：未见' -and $pubRun.playtestTicketCheck -match '世界进入证据：未确认') "public scan and actual checker agree; comma path stays literal`n$($pubRun.playtestTicketCheck)"
    Assert ($digRun.playtestTicketCheck -match '游戏活动：是' -and $digRun.playtestTicketCheck -match '世界进入证据：未确认' -and $digRun.playtestTicketCheck -match 'T-1067 \[UNKNOWN\]' -and $digRun.playtestTicketCheck -match '不能据此验证') "excavation scan and actual checker distinguish activity from world entry and use the excavation ref`n$($digRun.playtestTicketCheck)"
    Assert ($pubRun.errors.count -eq 6 -and $pubRun.errors.summaries.Count -eq 5 -and $pubRun.errors.summaries[-1] -like '*fifth') 'count error lines once and keep the first five'
    Assert ($pubRun.banners.DemoCore.version -eq '1.2.3' -and $pubRun.banners.DemoCore.commit -eq 'abcdef1' -and $pubRun.banners.DemoCore.line -eq 'public') 'persist banner identity'
    Assert ($pubRun.install.ref -eq 'main' -and $pubRun.install.session -eq 'fixture-public' -and $pubRun.install.dlls[0].name -eq 'DemoCore' -and $pubRun.install.dlls[0].version -eq '1.2.3') 'persist install snapshot'
    Assert ($null -eq $pubRun.excavationMode -and $digRun.excavationMode.state -eq 'ready' -and $digRun.excavationMode.offline -eq 'True' -and $digRun.excavationMode.datastore -eq $save) 'last excavation mode wins, including spaces in datastore'

    $u = $digRun.unity
    Assert ($u.archivePath -eq (Join-Path $state "unity-logs/$($digRun.id).log") -and [IO.File]::ReadAllText($u.archivePath) -ceq $storm) 'archive matching previous log byte-for-byte before rotation'
    Assert ($pubRun.unity.status -eq 'unity log unavailable (overwritten)' -and -not $pubRun.unity.archivePath) 'neither overlapping foreign root nor non-overlapping same root is archived'
    Assert ($u.stats.errorCount -eq 9 -and $u.stats.peakPerSecond -eq 6 -and $u.stats.longestRunSeconds -eq 2) 'count only E/X headers; gaps break consecutive seconds'
    Assert ($u.stats.knownSyntheticViewLoadFailures -eq 8) 'T-114: count the synthetic failures separately without extending the storm'
    $g = $u.stats.groups[0]
    Assert ($u.stats.groups.Count -eq 1 -and $g.method -ceq 'UpdateActionLayerAction' -and $g.exception -ceq 'Quantum.LookupException' -and $g.message -ceq 'ID -#' -and $g.count -eq 7) 'group by method, exception and number-normalized message'
    Assert (([datetime]$g.firstUtc).ToUniversalTime() -eq $clock.AddMilliseconds(100) -and ([datetime]$g.lastUtc).ToUniversalTime() -eq $clock.AddMilliseconds(1100)) 'retain first and last group timestamps'
    Assert ($u.stats.watchdogUtc -and $digRun.exit.type -ceq '看门狗异常风暴' -and $digRun.errors.count -eq 0) 'Unity terminal marker alone identifies watchdog despite clean MelonLoader log'
    $clean = "$(Header $public 1055000)`n$(Stamp 1056000)|?|42||Input System module state changed to: Shutdown."
    Put $player $clean
    Put $prev 'rotated away'
    $processFixture.runningChecks = @()
    Log "$pLogs/Latest.log" "$activePrefix`n[00:15:06.000] Latest tail" $afterMidnight.AddDays(5).AddMinutes(16)
    $lock = [IO.File]::Open("$state/scan.lock", 'OpenOrCreate', 'ReadWrite', 'None')
    try { Reject { & $scan -LinesConfig $config } 'scan.*lock|scan.*busy' } finally { $lock.Dispose() }
    Assert ((& $scan -LinesConfig $config | Select-Object -First 1) -eq 'New queued sessions: 1') 'Latest and archive match by exactly the first 40 lines; archive preferred'
    $queue = & $scan -Json -LinesConfig $config | ConvertFrom-Json -NoEnumerate
    $fallback = $queue | Where-Object logPath -like '*26-12-3_0-15-0.log'
    Assert ($queue.Count -eq 4 -and [datetime]$fallback.startUtc -eq $afterMidnight.AddMinutes(15).ToUniversalTime()) 'undated logs use the archive timestamp, not mtime or first log clock'
    Assert ($fallback.unity.stats.errorCount -eq 0 -and $fallback.unity.stats.groups.Count -eq 0 -and $fallback.unity.stats.shutdownUtc) 'clean current log has a shutdown marker and no storm'
    Assert ($pubRun.exit.type -eq '未知' -and -not $pubRun.exit.events.Count) 'no exit evidence stays unknown'
    Assert ($eventFixture.filters.Count -eq 4 -and @($eventFixture.filters | Where-Object { $_.LogName -ne 'Application' -or $_.Id -ne 1000 -or $_.StartTime -notmatch '\.\d{7}Z$' -or (([datetimeoffset]$_.EndTime) - ([datetimeoffset]$_.StartTime)).TotalSeconds -ne 30 }).Count -eq 0) 'query only new sessions in their post-end 30 second windows'
    Assert ($fallback.playtestTicketCheck -match '游戏活动：未见' -and $fallback.playtestTicketCheck -match '世界进入证据：未确认' -and -not $fallback.gameplay) 'checker still reports activity and world evidence when no plugin loaded'
    Assert (@(Get-ChildItem -LiteralPath $state -Recurse -Filter '*.tmp').Count -eq 0) 'atomic writes leave no temporary files'

    $out = Join-Path $root 'reports'
    $env:NRFW_LINES_CONFIG = $null
    foreach ($protected in $public, "$public/new-reports", $dig, "$dig/new-reports", $save, "$save/new-reports", $localLow, "$localLow/new-reports") {
        Reject { & $report -Id $pubRun.id -OutDir $protected } 'outside'
    }
    $cfg.excavation.dataStoreRoot = "$root/alternate save"
    $override = Join-Path $root 'override.json'
    Put $override ($cfg | ConvertTo-Json)
    Reject { & $report -Id $pubRun.id -OutDir "$root/alternate save/child" -LinesConfig $override } 'outside.*dataStoreRoot'
    Reject { & $report -Id $pubRun.id -OutDir ('\\?\' + $public.Replace('/', '\') + '\new-reports') } 'outside|ambiguous Windows path'
    Reject { & $report -Id $pubRun.id -OutDir "$public /new-reports" } 'outside|ambiguous Windows path'
    [IO.Directory]::CreateDirectory($out) | Out-Null
    $junction = Join-Path $root 'report-junction'
    New-Item -ItemType Junction -Path $junction -Target $out | Out-Null
    Reject { & $report -Id $pubRun.id -OutDir "$junction/nonexistent/child" } 'reparse point'
    Reject { & $report -Id $pubRun.id -OutDir $junction } 'reparse point'

    $path = & $report -Id $pubRun.id -OutDir $out
    $expectedName = "2026-12-02-public-235801-$($pubRun.id.Substring(0, 8)).md"
    Assert ($path -eq (Join-Path $out $expectedName) -and (Test-Path -LiteralPath $path -PathType Leaf)) 'report filename includes seconds and ID prefix'
    $text = Get-Content -LiteralPath $path -Raw
    foreach ($field in '# 试玩报告', 'public', $pubRun.gameRoot, 'fixture-public', '123456789', 'T-071', 'DemoCore 1.2.3 (commit abcdef1): OK', '游戏活动：未见', '世界进入证据：未确认', '错误/异常：6', 'System.InvalidOperationException', 'playtest-ticket-check', 'finished,public.log', '## 核对结论', '| 工单 | 判据 | 结论 | 证据 |') {
        Assert ($text.Contains($field)) "report contains $field"
    }
    Put $path 'reviewed text'
    Reject { & $report -Id $pubRun.id -OutDir $out } 'already exists'
    Assert ([IO.File]::ReadAllText($path) -eq 'reviewed text') 'default report does not overwrite reviewed text'
    Assert ((& $report -Id $pubRun.id -OutDir $out -Force) -eq $path -and [IO.File]::ReadAllText($path).Contains('## 核对结论')) 'Force replaces the requested report'
    $otherPath = & $report -Id $otherRun.id -OutDir $out
    Assert ($otherPath -ne $path) 'two sessions at the same second get different report names'
    $text = Get-Content -LiteralPath (& $report -Id $digRun.id -OutDir $out) -Raw
    Assert ($text.Contains('游戏活动：是') -and $text.Contains('世界进入证据：未确认') -and $text.Contains('DemoCore 1.2.3 (version only): OK') -and $text.Contains("datastore=$save") -and $text.Contains('| T-1067 |  |  |  |')) 'report covers legacy versions, excavation state and real checker ticket rows'

    foreach ($field in '## Unity 日志与退出原因', '退出类型：看门狗异常风暴', '错误/异常：9 行', 'MelonLoader：0', 'Unity E/X：9', '已知无害的合成资产视图加载失败：8', 'UpdateActionLayerAction', 'Quantum.LookupException', 'ID -#', $u.archivePath) {
        Assert ($text.Contains($field)) "rotated crash report contains $field"
    }
    . (Join-Path $tools 'NrfwPlaytest.Unity.ps1')
    $nearMisses = @(
        'Loading Quantum View for [F782DACE9D910021] did not succeed. Status: Failed'
        'Loading Quantum View for [F782DACE9D900021] did not succeed. Status: None'
        'Loading Quantum View for [F782DACE9D90021] did not succeed. Status: Failed'
        'Loading Quantum View for [F782DACE9D900021] did not succeed. Status: Failed (other error)'
    )
    Put $prev (($nearMisses | ForEach-Object { "$(Stamp 0)|E|42||$_" }) -join "`n")
    $nearStats = Read-NrfwUnityStats $prev
    Assert ($nearStats.errorCount -eq 4 -and $nearStats.knownSyntheticViewLoadFailures -eq 0) 'other GUIDs, statuses and message shapes remain errors'
    $ranked = @(foreach ($i in 1..7) {
        foreach ($j in 1..($i + 1)) { "$(Stamp $j)|X|19||catching exception at Method$i Demo.Exception: code $j" }
    }) -join "`n"
    Put $prev $ranked
    $rankStats = Read-NrfwUnityStats $prev
    Assert ($rankStats.groups.Count -eq 5 -and ($rankStats.groups.method -join ',') -ceq 'Method7,Method6,Method5,Method4,Method3') 'report only the five most frequent groups in descending order'
    $end = $day.AddHours(12).ToUniversalTime()
    $eventFixture.events = @(FixtureEvent $dig $end 'c0000409' '9aaa29')
    Assert ((Get-NrfwExitEvidence $dig $end $null $true).type -ceq 'abort（阶段未知）') 'undated quit boolean cannot establish crash phase'
    foreach ($case in @(
        @('[11:59:59.999] [Demo] [session] application quit', '退出时 abort'),
        @('[12:00:00.000] [Demo] deinitialized', 'abort（阶段未知）'),
        @('[12:00:00.001] [Demo] deinitialized', 'abort（阶段未知）'),
        @('[11:59:59.999] [Demo] [demo] 11:59:59.999 deinitialized', '退出时 abort'),
        @('[11:59:59.999] [Demo] SIM NOT READY', 'abort（阶段未知）')
    )) {
        $exit = Get-NrfwExitEvidence $dig $end $null $false -MelonLines @($case[0]) -SessionStart $day
        Assert ($exit.type -ceq $case[1]) "phase from timestamped line: $($case[0])"
    }
    $ml = @('[11:59:55.000] [Weapons] content init FAILED upstream', '[11:59:58.000] [Demo] [session] application quit')
    $exit = Get-NrfwExitEvidence $dig $end $null $true -MelonLines $ml -SessionStart $day
    Assert ($exit.type -ceq '退出时 abort（初始化失败后）' -and $exit.evidence.contentFailure.line -ceq $ml[0]) 'keep upstream line separate from abort signature'
    $later = @('[12:00:01.000] [Weapons] content init FAILED upstream')
    Assert ((Get-NrfwExitEvidence $dig $end $null $false -MelonLines $later -SessionStart $day).type -ceq 'abort（阶段未知）') 'later content failure is not upstream'
    Put $prev "$($end.AddSeconds(-1).ToString('yyyy-MM-ddTHH:mm:ss.fff'))|E|42||Destroying session due to content validation errors"
    $exit = Get-NrfwExitEvidence $dig $end (Read-NrfwUnityStats $prev) $false
    Assert ($exit.type -ceq 'abort（阶段未知）（初始化失败后）' -and -not $exit.evidence.applicationQuit) 'Player validation failure alone does not establish quit'
    $eventFixture.events = @()
    Assert ((Get-NrfwExitEvidence $dig $end $rankStats $false).type -eq '未知') 'high-frequency exceptions alone cannot establish a watchdog kill'
    Assert ((Get-NrfwExitEvidence $public $end $fallback.unity.stats $false).type -eq '正常退出') 'completed event window with explicit shutdown and no matching event is normal'
    foreach ($case in @(
        @('c0000409','000000000097a815','看门狗异常风暴'), @('0xc00000fd','0x995340','栈溢出'),
        @('C0000409','00000000009AAA29','退出时 abort'), @('c0000409','995340','未知')
    )) {
        $eventFixture.events = @(
            FixtureEvent $public $end $case[0] $case[1]
            FixtureEvent $dig $end.AddSeconds(-1) $case[0] $case[1]
            FixtureEvent $dig $end.AddSeconds(31) $case[0] $case[1]
            FixtureEvent $dig $end.AddSeconds(30) $case[0] $case[1]
        )
        $exit = Get-NrfwExitEvidence $dig $end $null $true -MelonLines @($ml[1]) -SessionStart $day
        Assert ($exit.type -eq $case[2] -and $exit.events.Count -eq 1) "filter by root/time and classify $($case[1]) ahead of quit marker"
    }
    $eventFixture.events = @(FixtureEvent $dig $end 'c0000409' '97a815' 'Other.dll')
    Assert ((Get-NrfwExitEvidence $dig $end $null $true).type -eq '未知') 'unrelated module at same offset is not a watchdog'
    Assert ((Get-NrfwExitEvidence $dig $end $null $true { throw 'access denied' }).type -eq '未知') 'failed event query is not evidence of a normal exit'
    & $scan -Ack $pubRun.id -Note 'reviewed' | Out-Null
    Assert (-not (Test-Path -LiteralPath "$state/queue/$($pubRun.id).json") -and (Get-Content -LiteralPath "$state/done/$($pubRun.id).json" -Raw | ConvertFrom-Json).note -eq 'reviewed') 'Ack moves the record and writes the note'
    Remove-Item -LiteralPath "$state/seen.json"
    Assert ((& $scan | Select-Object -First 1) -eq 'New queued sessions: 0') 'queue and done prevent re-enqueue even if the seen update was lost'
    foreach ($run in $queue | Where-Object id -ne $pubRun.id) { & $scan -Ack $run.id | Out-Null }
    Assert ((& $scan -Json).Trim() -eq '[]') 'acknowledged sessions are not requeued and empty queue is an array'
    Assert ((Get-ChildItem -LiteralPath "$state/done" -File).Count -eq 4) 'all acknowledged sessions kept in done'
    FixtureGit @('update-ref', 'refs/remotes/origin/excavation', 'excavation')
    FixtureGit @('branch', '-D', 'excavation') | Out-Null
    $remoteHeader = $startup.Replace('2026-12-02 23:58:01.123', '2026-12-03 01:00:00.123').Replace('[23:58:01.', '[01:00:00.').Replace('[23:58:02.', '[01:00:01.')
    Log "$dLogs/Logs/26-12-3_1-0-0.log" "$remoteHeader`n[01:00:05.000] [NRFW_World_Events_Director] [world-events] new Quantum simulation detected; session baselines reset" $afterMidnight.AddHours(1)
    $remoteLog = "$dLogs/Logs/26-12-3_1-0-0.log"
    Add-Content -LiteralPath $remoteLog -Value "`n[01:00:06.000] [Weapons] content init FAILED upstream`n[01:00:07.000] [Demo] [session] application quit; closing`n[01:00:08.000] [Demo] deinitialized"
    [IO.File]::SetLastWriteTime($remoteLog, $afterMidnight.AddHours(1).AddSeconds(8))
    $eventFixture.events = @(FixtureEvent $dig $afterMidnight.AddHours(1).AddSeconds(9) 'c0000409' '9aaa29')
    $remoteQueue = & $scan -Json -LinesConfig $config | ConvertFrom-Json -NoEnumerate
    $remoteRun = $remoteQueue | Where-Object logPath -like '*26-12-3_1-0-0.log'
    Assert ($remoteRun.playtestTicketCheck -match 'T-1067 \[UNKNOWN\]' -and $remoteRun.playtestTicketCheck -match 'history \(origin/excavation\)') "scanner runs checker with only origin/excavation available`n$($remoteRun.playtestTicketCheck)"
    Assert ($remoteRun.exit.type -ceq '退出时 abort（初始化失败后）') "scanner uses markers from selected session: $($remoteRun.exit | ConvertTo-Json -Depth 6) end=$($remoteRun.endUtc)"
    $text = Get-Content -LiteralPath (& $report -Id $remoteRun.id -OutDir $out) -Raw
    foreach ($field in '0xc0000409 @ GameAssembly.dll+0x9aaa29','[session] application quit; closing','deinitialized','content init FAILED upstream','watchdog: 未记录',$afterMidnight.AddHours(1).AddSeconds(7).ToUniversalTime().ToString('o')) {
        Assert ($text.Contains($field)) "abort report contains $field"
    }
    "PASS: $script:passed NRFW playtest assertions, 0 failed (temporary game directories)."
} finally {
    $env:LOCALAPPDATA = $oldLocalAppData
    $env:NRFW_LINES_CONFIG = $oldLinesConfig
    $env:USERPROFILE = $oldProfile
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
