#Requires -Version 7.0
$ErrorActionPreference = 'Stop'
$sourceTools = Join-Path $PSScriptRoot '../tools'
$root = Join-Path ([IO.Path]::GetTempPath()) ('nrfw-playtest-test-' + [guid]::NewGuid())
$tools = Join-Path $root 'tools'
$scan = Join-Path $tools 'nrfw-playtest-scan.ps1'
$report = Join-Path $tools 'nrfw-playtest-report.ps1'
$oldLocalAppData = $env:LOCALAPPDATA
$oldLinesConfig = $env:NRFW_LINES_CONFIG
$script:passed = 0
function Assert($condition, [string]$message) {
    if (-not $condition) { throw "FAIL: $message" }
    $script:passed++
}
function Put([string]$Path, [string]$Text) {
    [IO.Directory]::CreateDirectory((Split-Path -Parent $Path)) | Out-Null
    [IO.File]::WriteAllText($Path, $Text)
}
function Log([string]$Path, [string]$Text, [datetime]$Modified) {
    Put $Path $Text
    [IO.File]::SetLastWriteTime($Path, $Modified)
}
# Exercise the real path-based process check without starting any process named like the game.
function Get-Process {
    [CmdletBinding()] param([string]$Name)
    if ($running -and $Name -eq 'NoRestForTheWicked') { [pscustomobject]@{ Path = "$public/NoRestForTheWicked.exe" } }
}
try {
    $env:LOCALAPPDATA = Join-Path $root 'appdata'
    $env:NRFW_LINES_CONFIG = $null
    $state = Join-Path $env:LOCALAPPDATA 'NRFW/playtest'
    [IO.Directory]::CreateDirectory($tools) | Out-Null
    Copy-Item -LiteralPath $sourceTools/NrfwInstall.Common.ps1, $sourceTools/NrfwInstall.Transaction.ps1, $sourceTools/NrfwInstall.Status.ps1, "$sourceTools/nrfw-playtest-scan.ps1", "$sourceTools/nrfw-playtest-report.ps1" -Destination $tools
    Put "$tools/playtest-ticket-check.ps1" @'
param([string]$Log, [switch]$Offline, [string]$Ref = 'origin/main')
if (-not $Offline) { throw 'Expected -Offline' }
if ($Log -like '*failed-check.log') { throw 'Synthetic ticket check failure' }
''
"  fixture: $([IO.Path]::GetFileName($Log)) $Ref  "
'  T-067 [INCLUDED] docs/tickets/T-067.md'
'@
    $public = "$root/public library/steamapps/common/NoRestForTheWicked"
    $dig = "$root/dig library/steamapps/common/NoRestForTheWicked"
    $cfg = @{
        public = @{ gameRoot = $public; backupRoot = "$root/backups/public" }
        excavation = @{ gameRoot = $dig; backupRoot = "$root/backups/excavation" }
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
    $header = '[23:58:01.123] MelonLoader v0.7.0'
    $startup = @"
$header
[23:58:02.000] DemoCore v1.2.3
[23:58:02.001] by NRFW research
"@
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
    Log "$pLogs/Logs/finished.log" $archived $afterMidnight.AddSeconds(20)
    Log "$pLogs/Logs/old.log" "[21:59:59.999] MelonLoader v0.7.0`n[22:30:00.000] Goodbye" $day.AddHours(23)
    Log "$pLogs/Logs/equal.log" "[22:00:00.000] MelonLoader v0.7.0`n[22:30:00.000] Goodbye" $day.AddHours(23)
    Log "$pLogs/Latest.log" '[00:15:00.000] MelonLoader v0.7.0' $afterMidnight.AddMinutes(16)
    Log "$pLogs/Logs/failed-check.log" '[00:15:00.000] MelonLoader v0.7.0' $afterMidnight.AddMinutes(15)
    Log "$dLogs/Latest.log" @"
$startup
[23:58:03.000] [Excavation_Mode] EXCAVATION MODE state=pending offline=unknown datastore=unknown gameRoot=$dig reason=startup
[23:58:04.000] [Excavation_Mode] EXCAVATION MODE state=ready offline=True datastore=$root/dig save data gameRoot=$dig reason=initialized
[23:58:05.000] [NRFW_World_Events_Director] [world-events] new Quantum simulation detected; session baselines reset
untimed trailer
"@ $day.AddHours(23).AddMinutes(59)
    $running = $true
    Assert ((& $scan | Select-Object -First 1) -eq 'New queued sessions: 2') 'new sessions on both lines; skip only the latest session on the running line'
    $env:NRFW_LINES_CONFIG = "$root/missing.json"
    $json = & $scan -Json -LinesConfig $config
    Assert ($json.Trim().StartsWith('[')) '-Json emits a JSON array without summary text'
    $queue = $json | ConvertFrom-Json -NoEnumerate
    $pubRun = $queue | Where-Object line -eq 'public'
    $digRun = $queue | Where-Object line -eq 'excavation'
    Assert ($queue.Count -eq 2 -and $pubRun.logPath -like '*finished.log') 'running Latest and its archive plus pre-install and equal-time sessions are ignored'
    Assert ($pubRun.id -ne $digRun.id -and $pubRun.startUtc -eq $digRun.startUtc) 'identical times on different game roots are distinct'
    Assert ([datetime]$pubRun.startUtc -eq $day.AddHours(23).AddMinutes(58).AddSeconds(1.123).ToUniversalTime()) 'start time interpreted across midnight'
    Assert ([datetime]$pubRun.endUtc -eq $afterMidnight.AddSeconds(3.456).ToUniversalTime()) 'end uses timestamp on the last line'
    Assert ([datetime]$digRun.endUtc -eq $day.AddHours(23).AddMinutes(59).ToUniversalTime()) 'untimed final line falls back to mtime'
    Assert ($pubRun.gameplay -eq $false -and $digRun.gameplay -eq $true) 'only actual gameplay evidence counts'
    Assert ($pubRun.errors.count -eq 6 -and $pubRun.errors.summaries.Count -eq 5 -and $pubRun.errors.summaries[-1] -like '*fifth') 'count error lines once and keep the first five'
    Assert ($pubRun.banners.DemoCore.version -eq '1.2.3' -and $pubRun.banners.DemoCore.commit -eq 'abcdef1' -and $pubRun.banners.DemoCore.line -eq 'public') 'persist banner identity'
    Assert ($pubRun.install.ref -eq 'main' -and $pubRun.install.session -eq 'fixture-public' -and $pubRun.install.dlls[0].name -eq 'DemoCore' -and $pubRun.install.dlls[0].version -eq '1.2.3') 'persist install snapshot'
    Assert ($null -eq $pubRun.excavationMode -and $digRun.excavationMode.state -eq 'ready' -and $digRun.excavationMode.offline -eq 'True' -and $digRun.excavationMode.datastore -eq "$root/dig save data") 'last excavation mode wins, including spaces in datastore'
    Assert ($pubRun.playtestTicketCheck -ceq (@('', '  fixture: finished.log origin/main  ', '  T-067 [INCLUDED] docs/tickets/T-067.md') -join [Environment]::NewLine)) 'ticket check output kept as-is'
    Assert ($digRun.playtestTicketCheck -match 'fixture: Latest.log excavation') 'excavation uses excavation ref'
    Assert ((& $scan -LinesConfig $config | Select-Object -First 1) -eq 'New queued sessions: 0') 'repeat scan adds nothing'

    $running = $false
    Assert ((& $scan -LinesConfig $config | Select-Object -First 1) -eq 'New queued sessions: 1') 'Latest and archive deduplicate after the game stops'
    $queue = & $scan -Json -LinesConfig $config | ConvertFrom-Json -NoEnumerate
    Assert ($queue.Count -eq 3) 'all pending sessions still returned'
    Assert (($queue | Where-Object logPath -like '*failed-check.log').playtestTicketCheck -match 'Synthetic ticket check failure') 'checker failure is recorded, not fatal'

    $out = Join-Path $root 'reports'
    $path = & $report -Id $pubRun.id -OutDir $out
    Assert ($path -eq (Join-Path $out '2026-12-02-public-2358.md') -and (Test-Path -LiteralPath $path -PathType Leaf)) 'report path and filename'
    $text = Get-Content -LiteralPath $path -Raw
    foreach ($field in '# 试玩报告', 'public', $pubRun.gameRoot, 'fixture-public', '123456789', 'T-071', 'DemoCore 1.2.3 (commit abcdef1): OK', '是否进入游戏：否', '错误/异常：6', 'System.InvalidOperationException', 'playtest-ticket-check', 'fixture: finished.log origin/main', '## 核对结论', '| 工单 | 判据 | 结论 | 证据 |', '| T-067 |  |  |  |') {
        Assert ($text.Contains($field)) "report contains $field"
    }
    $path = & $report -Id $digRun.id -OutDir $out
    $text = Get-Content -LiteralPath $path -Raw
    Assert ($text.Contains('是否进入游戏：是') -and $text.Contains('DemoCore 1.2.3 (version only): OK') -and $text.Contains("datastore=$root/dig save data")) 'report covers legacy versions and excavation state'
    foreach ($run in $queue) { & $scan -Ack $run.id -Note 'reviewed' | Out-Null }
    Assert (-not (Test-Path -LiteralPath "$state/queue/$($pubRun.id).json") -and (Get-Content -LiteralPath "$state/done/$($pubRun.id).json" -Raw | ConvertFrom-Json).note -eq 'reviewed') 'Ack moves the record and writes the note'
    Assert ((& $scan -Json -LinesConfig $config).Trim() -eq '[]') 'acknowledged sessions are not requeued and empty queue is an array'
    Assert ((Get-ChildItem -LiteralPath "$state/done" -File).Count -eq 3) 'all acknowledged sessions kept in done'
    "PASS: $script:passed NRFW playtest assertions, 0 failed (temporary game directories)."
} finally {
    $env:LOCALAPPDATA = $oldLocalAppData
    $env:NRFW_LINES_CONFIG = $oldLinesConfig
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
