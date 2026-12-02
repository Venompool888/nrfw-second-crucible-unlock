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
# Only mock process enumeration; the real path-based check and real checker run below.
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
    Put "$root/docs/tickets/BOARD.md" '| [T-067](T-067.md) | 待试玩验证 |'
    $ticketSnapshotDir = Join-Path $env:LOCALAPPDATA 'NRFW/ticket-snapshots'
    [IO.Directory]::CreateDirectory($ticketSnapshotDir) | Out-Null
    . (Join-Path $tools 'NrfwTicketSnapshot.ps1')
    foreach ($snapshot in (ConvertTo-NrfwTicketSnapshots -Issues @() -PullRequests @())) {
        Put (Join-Path $ticketSnapshotDir ($snapshot.line + '.json')) (ConvertTo-Json -InputObject $snapshot -Depth 8)
    }
    $ticketIssue = @{ number=105; title='T-067 Fixture'; state='open'; pull_request=$null; labels=@(@{name='line:excavation'},@{name='待试玩验证'}) }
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

    $processFixture = @{ checks = 0; runningChecks = @(2) }
    Assert ((& $scan | Select-Object -First 1) -eq 'New queued sessions: 3') 'process started during enumeration: skip both newest public files, keep distinct same-time archives'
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
    Assert ($digRun.playtestTicketCheck -match '游戏活动：是' -and $digRun.playtestTicketCheck -match '世界进入证据：未确认' -and $digRun.playtestTicketCheck -match 'T-067 \[UNKNOWN\]' -and $digRun.playtestTicketCheck -match '不能据此验证') "excavation scan and actual checker distinguish activity from world entry and use the excavation ref`n$($digRun.playtestTicketCheck)"
    Assert ($pubRun.errors.count -eq 6 -and $pubRun.errors.summaries.Count -eq 5 -and $pubRun.errors.summaries[-1] -like '*fifth') 'count error lines once and keep the first five'
    Assert ($pubRun.banners.DemoCore.version -eq '1.2.3' -and $pubRun.banners.DemoCore.commit -eq 'abcdef1' -and $pubRun.banners.DemoCore.line -eq 'public') 'persist banner identity'
    Assert ($pubRun.install.ref -eq 'main' -and $pubRun.install.session -eq 'fixture-public' -and $pubRun.install.dlls[0].name -eq 'DemoCore' -and $pubRun.install.dlls[0].version -eq '1.2.3') 'persist install snapshot'
    Assert ($null -eq $pubRun.excavationMode -and $digRun.excavationMode.state -eq 'ready' -and $digRun.excavationMode.offline -eq 'True' -and $digRun.excavationMode.datastore -eq $save) 'last excavation mode wins, including spaces in datastore'

    $processFixture.runningChecks = @()
    Log "$pLogs/Latest.log" "$activePrefix`n[00:15:06.000] Latest tail" $afterMidnight.AddDays(5).AddMinutes(16)
    $lock = [IO.File]::Open("$state/scan.lock", 'OpenOrCreate', 'ReadWrite', 'None')
    try { Reject { & $scan -LinesConfig $config } 'scan.*lock|scan.*busy' } finally { $lock.Dispose() }
    Assert ((& $scan -LinesConfig $config | Select-Object -First 1) -eq 'New queued sessions: 1') 'Latest and archive match by exactly the first 40 lines; archive preferred'
    $queue = & $scan -Json -LinesConfig $config | ConvertFrom-Json -NoEnumerate
    $fallback = $queue | Where-Object logPath -like '*26-12-3_0-15-0.log'
    Assert ($queue.Count -eq 4 -and [datetime]$fallback.startUtc -eq $afterMidnight.AddMinutes(15).ToUniversalTime()) 'undated logs use the archive timestamp, not mtime or first log clock'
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
    Assert ($text.Contains('游戏活动：是') -and $text.Contains('世界进入证据：未确认') -and $text.Contains('DemoCore 1.2.3 (version only): OK') -and $text.Contains("datastore=$save") -and $text.Contains('| T-067 |  |  |  |')) 'report covers legacy versions, excavation state and real checker ticket rows'

    & $scan -Ack $pubRun.id -Note 'reviewed' | Out-Null
    Assert (-not (Test-Path -LiteralPath "$state/queue/$($pubRun.id).json") -and (Get-Content -LiteralPath "$state/done/$($pubRun.id).json" -Raw | ConvertFrom-Json).note -eq 'reviewed') 'Ack moves the record and writes the note'
    Remove-Item -LiteralPath "$state/seen.json"
    Assert ((& $scan | Select-Object -First 1) -eq 'New queued sessions: 0') 'queue and done prevent re-enqueue even if the seen update was lost'
    foreach ($run in $queue | Where-Object id -ne $pubRun.id) { & $scan -Ack $run.id | Out-Null }
    Assert ((& $scan -Json).Trim() -eq '[]') 'acknowledged sessions are not requeued and empty queue is an array'
    Assert ((Get-ChildItem -LiteralPath "$state/done" -File).Count -eq 4) 'all acknowledged sessions kept in done'
    "PASS: $script:passed NRFW playtest assertions, 0 failed (temporary game directories)."
} finally {
    $env:LOCALAPPDATA = $oldLocalAppData
    $env:NRFW_LINES_CONFIG = $oldLinesConfig
    $env:USERPROFILE = $oldProfile
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
