#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'Scan')]
param(
    [Parameter(ParameterSetName = 'Scan')][switch]$Json,
    [Parameter(Mandatory, ParameterSetName = 'Ack')][ValidatePattern('^[0-9a-f]{32}$')][string]$Ack,
    [Parameter(ParameterSetName = 'Ack')][string]$Note,
    [Parameter(ParameterSetName = 'Scan')][string]$LinesConfig
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NrfwInstall.Common.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Transaction.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Status.ps1')
. (Join-Path $PSScriptRoot 'NrfwPlaytest.Unity.ps1')

function Get-NrfwPlaytestStart([IO.FileInfo]$File, [string[]]$Header) {
    $culture = [Globalization.CultureInfo]::InvariantCulture
    $datePattern = '(?:\d{4}[-/]\d{1,2}[-/]\d{1,2}|\d{1,2}/\d{1,2}/\d{4})'
    $timePattern = '\d{1,2}:\d{2}:\d{2}(?:\.\d{1,7})?'
    $startupPattern = '^\s*(?:\[(?<clock>' + $timePattern + ')\]\s*)?(?:\[MelonLoader(?:\.[^\]]+)?\]\s*)?' +
        '(?:(?:MelonLoader\s+)?(?:Start(?:up)?(?: Time)?|Launch(?: Time)?|(?:Log )?started(?: at)?|Date(?:/Time)?)\s*:?\s*)?' +
        '\[?(?<date>' + $datePattern + ')(?:[ T](?<time>' + $timePattern + '(?:\s?(?:Z|[+-]\d{2}:?\d{2}))?))?\]?(?=\s|$)'
    foreach ($line in ($Header | Select-Object -First 12)) {
        if ($line -notmatch $startupPattern) { continue }
        $time = $Matches.time ?? $Matches.clock
        $parsed = [datetimeoffset]::MinValue
        if ($time -and [datetimeoffset]::TryParse("$($Matches.date) $time", $culture, 'AssumeLocal', [ref]$parsed)) {
            return $parsed.UtcDateTime
        }
    }
    # MelonLoader 0.7.3 does not print the date in its startup banner. Its archive name does.
    $fallback = [datetime]::MinValue
    if ($File.BaseName -match '^\d{2}-\d{1,2}-\d{1,2}_\d{1,2}-\d{1,2}-\d{1,2}$' -and
        [datetime]::TryParseExact("20$($File.BaseName)", 'yyyy-M-d_H-m-s', $culture, 'AssumeLocal', [ref]$fallback)) {
        return $fallback.ToUniversalTime()
    }
}

function Get-NrfwCompletedPlaytest([string]$GameRoot) {
    $before = Test-NrfwGameRunning $GameRoot
    $files = @(Get-NrfwLoaderLogs $GameRoot)
    $after = Test-NrfwGameRunning $GameRoot
    $latestPath = Join-Path $GameRoot 'MelonLoader/Latest.log'
    $latest = $files | Where-Object FullName -eq $latestPath
    $archives = @($files | Where-Object FullName -ne $latestPath)
    if ($before -or $after) {
        # Get-NrfwLoaderLogs lists archives newest first. Do not read either active log.
        $latest = $null
        $archives = @($archives | Select-Object -Skip 1)
    }
    $archivedHeaders = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    foreach ($file in ($archives + $latest)) {
        if (-not $file) { continue }
        $headLines = @(Get-Content -LiteralPath $file.FullName -Encoding UTF8 -TotalCount 40)
        if (-not $headLines.Count) { continue }
        $head = $headLines -join "`n"
        if ($file.FullName -eq $latestPath) {
            if ($archivedHeaders.Contains($head)) { continue }
        } else { $null = $archivedHeaders.Add($head) }
        $start = Get-NrfwPlaytestStart $file $headLines
        # An unmatched Latest without a date cannot be reliably placed after the install.
        if ($start) { @{ file = $file; startUtc = $start; header = $head } }
    }
}

function Get-NrfwFirstPluginLine([string[]]$Lines) {
    for ($i = 0; $i -lt $Lines.Count; $i++) {
        if ($Lines[$i] -match '\[nrfw-build\]\s+plugin=' -or
            ($i + 1 -lt $Lines.Count -and $Lines[$i] -match '^\[[\d:.]+\]\s+.+?\s+v\S+\s*$' -and
                $Lines[$i + 1] -match '^\[[\d:.]+\]\s+by\s+\S')) { return $Lines[$i] }
    }
    return ''
}

function Get-NrfwPlaytestDetails([string[]]$LogLines, [IO.FileInfo]$File) {
    $endUtc = $File.LastWriteTimeUtc
    if ($LogLines.Count -and $LogLines[-1] -match '^\[(\d{2}:\d{2}:\d{2}(?:\.\d+)?)\]') {
        $end = $File.LastWriteTime.Date.Add([timespan]::Parse($Matches[1], [Globalization.CultureInfo]::InvariantCulture))
        if ($end -gt $File.LastWriteTime.AddSeconds(1)) { $end = $end.AddDays(-1) }
        $endUtc = $end.ToUniversalTime()
    }
    $errors = @($LogLines -match '\bError\b|Exception|Unstable environment')
    $mode = $LogLines -match '\bEXCAVATION MODE\b' | Select-Object -Last 1
    @{
        endUtc = $endUtc.ToString('o')
        errors = @{ count = $errors.Count; summaries = @($errors | Select-Object -First 5) }
        excavationMode = if ($mode) {
            @{
                state = if ($mode -match '\bstate=(\S+)') { $Matches[1] }
                offline = if ($mode -match '\boffline=(\S+)') { $Matches[1] }
                datastore = if ($mode -match '\bdatastore=(.*?)(?=\s+(?:gameRoot|reason)=|$)') { $Matches[1].Trim() }
            }
        }
    }
}

function Invoke-NrfwPlaytestTicketCheck([string]$Log, [string]$Line) {
    $parameters = @{ Log = $Log; Offline = $true }
    if ($Line -eq 'excavation') {
        $repo = Split-Path -Parent $PSScriptRoot
        $local = Invoke-NrfwGitLines $repo @('rev-parse', '--verify', '--quiet', 'refs/heads/excavation^{commit}') -Optional
        $parameters.Ref = if ($local) { 'excavation' } else { 'origin/excavation' }
    }
    try { (& (Join-Path $PSScriptRoot 'playtest-ticket-check.ps1') @parameters) -join [Environment]::NewLine }
    catch { $_ | Out-String }
}

function Add-NrfwPlaytestSessions($Lines, $Seen, [string]$SeenPath, $Recorded, [string]$QueueDir) {
    foreach ($line in 'public', 'excavation') {
        $gameRoot = $Lines[$line].gameRoot
        $current = (Read-NrfwState $gameRoot).current
        if (-not $current.installedUtc) { continue }
        $installedUtc = ([datetime]$current.installedUtc).ToUniversalTime()
        foreach ($candidate in Get-NrfwCompletedPlaytest $gameRoot) {
            if ($candidate.startUtc -le $installedUtc) { continue }
            $file = $candidate.file
            $logLines = @(Get-Content -LiteralPath $file.FullName -Encoding UTF8)
            $startUtc = $candidate.startUtc.ToString('o')
            $head = $candidate.header
            # Keep the exact prefix as a tie-breaker if start, length and first plugin all match.
            $key = "$($gameRoot.ToUpperInvariant())|$startUtc|$($head.Length)|$(Get-NrfwFirstPluginLine $logLines)|$head"
            if ($Seen.ContainsKey($key) -or $Recorded.Contains($key)) { continue }
            $run = Read-NrfwRun $file -Lines $logLines -StartUtc $candidate.startUtc
            $details = Get-NrfwPlaytestDetails $logLines $file
            $banners = @{}
            foreach ($name in $run.plugins.Keys) {
                $plugin = $run.plugins[$name]
                if ($plugin.commit) { $banners[$name] = @{ version = $plugin.version; commit = $plugin.commit; line = $plugin.line } }
            }
            $id = [guid]::NewGuid().ToString('N')
            $endUtc = ([datetimeoffset]$details.endUtc).UtcDateTime
            $unity = Save-NrfwUnityLog $id $gameRoot $candidate.startUtc $endUtc
            if ($unity.stats -and ([datetimeoffset]$unity.stats.lastUtc).UtcDateTime -gt $endUtc) {
                $endUtc = ([datetimeoffset]$unity.stats.lastUtc).UtcDateTime
            }
            $exit = Get-NrfwExitEvidence $gameRoot $endUtc $unity.stats ([bool]($logLines -match '\[session\] application quit\b')) `
                -MelonLines $logLines -SessionStart $candidate.startUtc
            $record = @{
                id = $id; key = $key; line = $line; gameRoot = $gameRoot; logPath = $run.path
                startUtc = $startUtc; endUtc = $endUtc.ToString('o'); unity = $unity; exit = $exit
                install = @{
                    ref = $current.ref; commit = $current.commit; session = $current.session
                    installedUtc = $installedUtc.ToString('o'); tickets = @($current.tickets | Where-Object { $_ })
                    dlls = @(foreach ($dll in $current.dlls) { @{ name = $dll.name; version = $dll.version; commit = $dll.commit } })
                }
                plugins = $run.plugins; banners = $banners; gameplay = $run.gameplay; worldEvidence = $run.worldEvidence
                errors = $details.errors; excavationMode = $details.excavationMode
                playtestTicketCheck = Invoke-NrfwPlaytestTicketCheck $run.path $line
            }
            # The record is authoritative even if the process exits before seen.json is updated.
            Write-NrfwJson (Join-Path $QueueDir "$id.json") $record
            $null = $Recorded.Add($key)
            $Seen[$key] = $id
            Write-NrfwJson $SeenPath $Seen
            $record
        }
    }
}

$stateDir = Get-NrfwLocalPath 'playtest'
$queueDir = Join-Path $stateDir 'queue'
$doneDir = Join-Path $stateDir 'done'
[IO.Directory]::CreateDirectory($stateDir) | Out-Null
try { $lock = [IO.File]::Open((Join-Path $stateDir 'scan.lock'), 'OpenOrCreate', 'ReadWrite', 'None') }
catch { throw "NRFW playtest scan lock is busy or unavailable: $($_.Exception.Message)" }
try {
    if ($Ack) {
        $path = Join-Path $queueDir "$Ack.json"
        if (-not [IO.File]::Exists($path)) { throw "Queued session not found: $Ack" }
        $record = Read-NrfwJson $path
        $record.note = $Note
        [IO.Directory]::CreateDirectory($doneDir) | Out-Null
        Write-NrfwJson $path $record
        [IO.File]::Move($path, (Join-Path $doneDir "$Ack.json"))
        "Acknowledged session: $Ack"
        return
    }
    $lines = Read-NrfwLines (Get-NrfwConfigPath $LinesConfig) -Create
    $seenPath = Join-Path $stateDir 'seen.json'
    $seen = if ([IO.File]::Exists($seenPath)) { Read-NrfwJson $seenPath } else { [hashtable]::new([StringComparer]::Ordinal) }
    [IO.Directory]::CreateDirectory($queueDir) | Out-Null
    $recorded = [Collections.Generic.SortedSet[string]]::new([StringComparer]::Ordinal)
    foreach ($dir in $queueDir, $doneDir) {
        if (-not [IO.Directory]::Exists($dir)) { continue }
        foreach ($file in Get-ChildItem -LiteralPath $dir -File -Filter '*.json') {
            $record = Read-NrfwJson $file.FullName
            if ($record.key) { $null = $recorded.Add($record.key) }
        }
    }
    $new = @(Add-NrfwPlaytestSessions $lines $seen $seenPath $recorded $queueDir)
    if ($Json) {
        $pending = @(Get-ChildItem -LiteralPath $queueDir -File -Filter '*.json' | ForEach-Object { Read-NrfwJson $_.FullName })
        ConvertTo-Json -InputObject $pending -Depth 16
    } else {
        "New queued sessions: $($new.Count)"
        foreach ($record in $new) {
            "$($record.id) $($record.line) $($record.startUtc) activity=$($record.gameplay) world=$(Format-NrfwWorldEvidence $record.worldEvidence) melonErrors=$($record.errors.count) unityErrors=$($record.unity.stats.errorCount ?? 'n/a') exit=$($record.exit.type) ($([IO.Path]::GetFileName($record.logPath)))"
        }
    }
} finally { $lock.Dispose() }
