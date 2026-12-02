function Test-NrfwUnityRoot([string]$Path, [string]$GameRoot) {
    $expected = (Join-Path $GameRoot 'NoRestForTheWicked_Data/UnitySubsystems').Replace('\', '/')
    foreach ($line in Get-Content -LiteralPath $Path -Encoding UTF8 -TotalCount 200) {
        if ($line -match '\|\|\[Subsystems\] Discovering subsystems at path (.+)$') {
            return $Matches[1].Trim().Replace('\', '/').Equals($expected, [StringComparison]::OrdinalIgnoreCase)
        }
    }
    $false
}

function Read-NrfwUnityStats([string]$Path) {
    $stats = @{ firstUtc = $null; lastUtc = $null; watchdogUtc = $null; shutdownUtc = $null
        knownSyntheticViewLoadFailures = 0; errorCount = 0; peakPerSecond = 0; longestRunSeconds = 0; groups = @() }
    $buckets = @{}
    $groups = [hashtable]::new([StringComparer]::Ordinal)
    foreach ($line in [IO.File]::ReadLines($Path)) {
        if ($line -notmatch '^(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3})\|([^|])\|\d+\|[^|]*\|(.*)$') { continue }
        $stamp = $Matches[1] + 'Z' # Player timestamps (unlike MelonLoader clocks) are UTC.
        $level = $Matches[2]; $message = $Matches[3]
        if (-not $stats.firstUtc -or $stamp -lt $stats.firstUtc) { $stats.firstUtc = $stamp }
        if ($stamp -gt $stats.lastUtc) { $stats.lastUtc = $stamp }
        if ($message -ceq 'Unstable environment, too many exceptions, terminating build.') { $stats.watchdogUtc = $stamp }
        if (-not $stats.contentFailure -and $message -match '\bDestroying session due to content validation errors\b') {
            $stats.contentFailure = @{ line = $line; timeUtc = $stamp }
        }
        if ($message -ceq 'Input System module state changed to: Shutdown.') { $stats.shutdownUtc = $stamp }
        if ($level -cnotin 'E', 'X') { continue }
        if ($message -cmatch '^Loading Quantum View for \[F782DACE9D90[0-9A-F]{4}\] did not succeed\. Status: Failed$') {
            $stats.knownSyntheticViewLoadFailures++
            continue
        }
        $stats.errorCount++
        $second = $stamp.Substring(0, 19)
        $buckets[$second]++
        $stats.peakPerSecond = [Math]::Max($stats.peakPerSecond, $buckets[$second])
        if ($message -notmatch '^catching exception at (\S+) (\S+?):\s*(.*)$') { continue }
        $method = $Matches[1]; $exception = $Matches[2]; $text = $Matches[3] -replace '0x[\da-f]+|\d+', '#'
        $key = "$method $exception $text"
        if (-not $groups.ContainsKey($key)) {
            $groups[$key] = @{ method = $method; exception = $exception; message = $text; count = 0; firstUtc = $stamp; lastUtc = $stamp }
        }
        $g = $groups[$key]; $g.count++
        if ($stamp -lt $g.firstUtc) { $g.firstUtc = $stamp }
        if ($stamp -gt $g.lastUtc) { $g.lastUtc = $stamp }
    }
    $previous = $null; $run = 0
    foreach ($second in $buckets.Keys | Sort-Object) {
        $utc = [datetimeoffset]::Parse($second + 'Z').UtcDateTime
        $run = if ($previous -and $utc -eq $previous.AddSeconds(1)) { $run + 1 } else { 1 }
        $stats.longestRunSeconds = [Math]::Max($stats.longestRunSeconds, $run)
        $previous = $utc
    }
    $stats.groups = @($groups.Values | Where-Object { $_.count -gt 1 } |
        Sort-Object @{ Expression = { $_.count }; Descending = $true }, { $_.method }, { $_.exception }, { $_.message } | Select-Object -First 5)
    $stats
}

function Save-NrfwUnityLog([string]$Id, [string]$GameRoot, [datetime]$StartUtc, [datetime]$EndUtc) {
    $dir = Get-NrfwLocalPath 'playtest/unity-logs'
    $archive = Join-Path $dir "$Id.log"
    Assert-NrfwNoPathLinks $archive 'Unity log archive'
    if ([IO.File]::Exists($archive)) { return @{ status = 'archived'; archivePath = $archive; stats = Read-NrfwUnityStats $archive } }
    $status = 'unity log unavailable (overwritten)'
    foreach ($name in 'Player.log', 'Player-prev.log') {
        $source = Join-Path (Get-NrfwPersistentDataPath) $name
        if (-not [IO.File]::Exists($source)) { continue }
        $temp = Join-Path $dir "$Id.$PID.tmp"
        try {
            if (-not (Test-NrfwUnityRoot $source $GameRoot)) { continue }
            [IO.Directory]::CreateDirectory($dir) | Out-Null
            [IO.File]::Copy($source, $temp)
            # Rotation can happen after the first header read. Validate the copy we actually publish.
            if (-not (Test-NrfwUnityRoot $temp $GameRoot)) { continue }
            $stats = Read-NrfwUnityStats $temp
            if (-not $stats.firstUtc -or ([datetimeoffset]$stats.firstUtc).UtcDateTime -gt $EndUtc -or
                ([datetimeoffset]$stats.lastUtc).UtcDateTime -lt $StartUtc) { continue }
            [IO.File]::Move($temp, $archive)
            return @{ status = 'archived'; archivePath = $archive; stats = $stats }
        } catch [IO.FileNotFoundException], [System.Management.Automation.ItemNotFoundException] { continue }
        catch [IO.IOException], [UnauthorizedAccessException] { $status = 'unity log unavailable (I/O error)' }
        finally { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } }
    }
    @{ status = $status; archivePath = $null; stats = $null }
}

function Read-NrfwMelonExitMarkers([string[]]$Lines, $SessionStart) {
    $found = @{ applicationQuit = $null; deinitialize = $null; contentFailure = $null }
    $day = if ($SessionStart) { ([datetime]$SessionStart).ToLocalTime().Date }
    $previous = $null
    foreach ($line in $Lines) {
        $utc = $null
        if ($day -and $line -match '^\[((?:[01]\d|2[0-3]):[0-5]\d:[0-5]\d(?:\.\d{1,7})?)\]') {
            $clock = [timespan]::Parse($Matches[1], [cultureinfo]::InvariantCulture)
            if ($previous -and ($previous - $clock).TotalHours -gt 12) { $day = $day.AddDays(1) }
            $previous = $clock
            $utc = $day.Add($clock).ToUniversalTime().ToString('o')
        }
        $key = if ($line -match '^(?:\[[^\]]+\]\s*)*application quit(?:[;.]|\s*$)') { 'applicationQuit' }
            elseif ($line -match '^(?:\[[^\]]+\]\s*)*(?:\d\d:\d\d:\d\d\.\d+\s+)?deinitialize(?:d)?(?:[;.]|\s*$)') { 'deinitialize' }
            elseif ($line -match '\bcontent init FAILED upstream\b') { 'contentFailure' }
            else { continue }
        if (-not $found[$key].timeUtc) { $found[$key] = @{ line = $line; timeUtc = $utc } }
    }
    $found
}

function Get-NrfwExitEvidence([string]$GameRoot, [datetime]$EndUtc, $Stats, [bool]$LoaderQuit,
    [scriptblock]$Query = { param($Filter) Get-WinEvent -FilterHashtable $Filter -ErrorAction Stop },
    # The scanner passes the selected Melon log and its dated session start; without them no quit
    # marker has a time, so an abort stays "阶段未知".
    [string[]]$MelonLines = @(), $SessionStart = $null) {
    $until = $EndUtc.AddSeconds(30)
    # Get-WinEvent re-parses DateTime parameters as local clocks and drops milliseconds.
    $filter = @{ LogName = 'Application'; ProviderName = 'Application Error'; Id = 1000; StartTime = $EndUtc.ToString('o'); EndTime = $until.ToString('o') }
    $evidence = Read-NrfwMelonExitMarkers $MelonLines $SessionStart
    if ($Stats.contentFailure -and (-not $evidence.contentFailure.timeUtc -or
        ([datetimeoffset]$Stats.contentFailure.timeUtc) -lt ([datetimeoffset]$evidence.contentFailure.timeUtc))) { $evidence.contentFailure = $Stats.contentFailure }
    $evidence.watchdog = if ($Stats.watchdogUtc) { @{ timeUtc = $Stats.watchdogUtc; line = 'Unstable environment, too many exceptions, terminating build.' } }
    $result = @{ evidence = $evidence; type = '未知'; eventQuery = 'ok'; loaderQuit = $LoaderQuit; events = @() }
    try {
        foreach ($event in (& $Query $filter)) {
            $time = $event.TimeCreated.ToUniversalTime()
            if ($time -lt $EndUtc -or $time -gt $until) { continue }
            $data = @{}
            foreach ($field in ([xml]$event.ToXml()).Event.EventData.Data) { $data[$field.Name] = $field.InnerText }
            if ($data.AppName -ne 'NoRestForTheWicked.exe' -or $data.AppPath.Replace('/', '\') -ne (Join-Path $GameRoot 'NoRestForTheWicked.exe').Replace('/', '\')) { continue }
            $code = $data.ExceptionCode -replace '^0x', ''; $offset = $data.FaultingOffset -replace '^(?:0x)?0*', ''
            $type = switch ("$($data.ModuleName):${code}:$offset") {
                'GameAssembly.dll:c0000409:97a815' { '看门狗异常风暴' }
                'GameAssembly.dll:c00000fd:995340' { '栈溢出' }
                'GameAssembly.dll:c0000409:9aaa29' {
                    $phase = 'abort（阶段未知）'
                    foreach ($marker in $evidence.applicationQuit, $evidence.deinitialize) {
                        if ($marker.timeUtc -and $time -gt ([datetimeoffset]$marker.timeUtc).UtcDateTime) { $phase = '退出时 abort'; break }
                    }
                    if ($evidence.contentFailure.timeUtc -and $time -gt ([datetimeoffset]$evidence.contentFailure.timeUtc).UtcDateTime) { $phase += '（初始化失败后）' }
                    $phase
                }
                default { '未知' }
            }
            $details = foreach ($key in 'applicationQuit','deinitialize','contentFailure','watchdog') {
                $entry = $evidence[$key]
                if ($entry) { "${key}: $($entry.line) @ $($entry.timeUtc ?? '时间未知')" } else { "${key}: 未记录" }
            }
            $result.events += @{ classification = $type; timeUtc = $time.ToString('o'); module = $data.ModuleName; code = "0x$code"; offset = "0x$offset"; type = "$type；$($details -join '；')" }
        }
    } catch {
        if ($_.FullyQualifiedErrorId -notlike 'NoMatchingEventsFound,*') { $result.eventQuery = 'unavailable' }
    }
    if ($result.eventQuery -eq 'ok' -and $until -gt [datetime]::UtcNow) { $result.eventQuery = 'incomplete' }
    if ($Stats.watchdogUtc) { $result.type = '看门狗异常风暴' }
    elseif ($result.events.Count) { $result.type = ($result.events | Sort-Object { $_.timeUtc } | Select-Object -First 1).classification }
    elseif (($LoaderQuit -or $Stats.shutdownUtc) -and $result.eventQuery -eq 'ok') { $result.type = '正常退出' }
    $result
}
