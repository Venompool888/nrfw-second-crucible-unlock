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
    if ($Line -eq 'excavation') { $parameters.Ref = 'excavation' }
    Push-Location
    try { (& (Join-Path $PSScriptRoot 'playtest-ticket-check.ps1') @parameters) -join [Environment]::NewLine }
    catch { $_ | Out-String }
    finally { Pop-Location }
}

$queueDir = Get-NrfwLocalPath 'playtest/queue'
if ($Ack) {
    $path = Join-Path $queueDir "$Ack.json"
    if (-not [IO.File]::Exists($path)) { throw "Queued session not found: $Ack" }
    $record = Read-NrfwJson $path
    $record.note = $Note
    $doneDir = Get-NrfwLocalPath 'playtest/done'
    [IO.Directory]::CreateDirectory($doneDir) | Out-Null
    Write-NrfwJson $path $record
    [IO.File]::Move($path, (Join-Path $doneDir "$Ack.json"))
    "Acknowledged session: $Ack"
    return
}

$lines = Read-NrfwLines (Get-NrfwConfigPath $LinesConfig)
$seenPath = Get-NrfwLocalPath 'playtest/seen.json'
$seen = if ([IO.File]::Exists($seenPath)) { Read-NrfwJson $seenPath } else { @{} }
[IO.Directory]::CreateDirectory($queueDir) | Out-Null
$new = @(foreach ($line in 'public', 'excavation') {
    $gameRoot = $lines[$line].gameRoot
    $current = (Read-NrfwState $gameRoot).current
    if (-not $current.installedUtc) { continue }
    $installedUtc = ([datetime]$current.installedUtc).ToUniversalTime()
    $running = Test-NrfwGameRunning $gameRoot
    $runs = @(Get-NrfwLoaderLogs $gameRoot | ForEach-Object { Read-NrfwRun $_ } | Sort-Object `
        @{ Expression = { $_.startUtc }; Descending = $true }, { [IO.Path]::GetFileName($_.path) -eq 'Latest.log' })
    # Prefer the stable archive over Latest.log; skip all copies of an active session.
    foreach ($run in $runs) {
        if ($run.startUtc -le $installedUtc -or ($running -and $run.startUtc -eq $runs[0].startUtc)) { continue }
        $startUtc = $run.startUtc.ToString('o')
        $key = "$($gameRoot.ToUpperInvariant())|$startUtc"
        if ($seen.Contains($key)) { continue }
        $file = Get-Item -LiteralPath $run.path
        $details = Get-NrfwPlaytestDetails @(Get-Content -LiteralPath $run.path -Encoding UTF8) $file
        $banners = @{}
        foreach ($name in $run.plugins.Keys) {
            $plugin = $run.plugins[$name]
            if ($plugin.commit) { $banners[$name] = @{ version = $plugin.version; commit = $plugin.commit; line = $plugin.line } }
        }
        $id = [guid]::NewGuid().ToString('N')
        $record = @{
            id = $id; line = $line; gameRoot = $gameRoot; logPath = $run.path
            startUtc = $startUtc; endUtc = $details.endUtc
            install = @{
                ref = $current.ref; commit = $current.commit; session = $current.session
                installedUtc = $installedUtc.ToString('o'); tickets = @($current.tickets | Where-Object { $_ })
                dlls = @(foreach ($dll in $current.dlls) { @{ name = $dll.name; version = $dll.version; commit = $dll.commit } })
            }
            plugins = $run.plugins; banners = $banners; gameplay = $run.gameplay
            errors = $details.errors; excavationMode = $details.excavationMode
            playtestTicketCheck = Invoke-NrfwPlaytestTicketCheck $run.path $line
        }
        Write-NrfwJson (Join-Path $queueDir "$id.json") $record
        $seen[$key] = $id
        Write-NrfwJson $seenPath $seen
        $record
    }
})
if ($Json) {
    $pending = @(Get-ChildItem -LiteralPath $queueDir -File -Filter '*.json' | ForEach-Object { Read-NrfwJson $_.FullName })
    ConvertTo-Json -InputObject $pending -Depth 16
} else {
    "New queued sessions: $($new.Count)"
    foreach ($record in $new) {
        "$($record.id) $($record.line) $($record.startUtc) gameplay=$($record.gameplay) errors=$($record.errors.count) ($([IO.Path]::GetFileName($record.logPath)))"
    }
}
