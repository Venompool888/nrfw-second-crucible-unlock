. (Join-Path $PSScriptRoot 'NrfwGameplay.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Tree.ps1')

function Read-NrfwRun([IO.FileInfo]$File, [string[]]$Lines = @(Get-Content -LiteralPath $File.FullName -Encoding UTF8), [Nullable[datetime]]$StartUtc) {
    $plugins = @{}
    $banners = @{}
    $excavation = $null
    $clock = $null
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        if ($null -eq $StartUtc -and -not $clock -and $line -match '^\[(\d{2}:\d{2}:\d{2}(?:\.\d+)?)\]') { $clock = [timespan]::Parse($Matches[1], [Globalization.CultureInfo]::InvariantCulture) }
        if ($i + 1 -lt $lines.Count -and $lines[$i + 1] -match '^\[[\d:.]+\]\s+by NRFW research\s*$' -and
            $line -match '^\[[\d:.]+\]\s+(?<name>.+?)\s+v(?<version>\S+)\s*$') {
            $plugins[$Matches.name] = @{ version = $Matches.version }
        }
        if ($line -match '\[nrfw-build\]\s+plugin=(?<name>.+?)\s+version=(?<version>\S+)\s+line=(?<line>\S+)\s+branch=(?<branch>\S+)\s+commit=(?<commit>\S+)\s+dirty=(?<dirty>true|false)\s+built=(?<built>\S+)') {
            $banners[$Matches.name] = @{ version = $Matches.version; commit = $Matches.commit; line = $Matches.line; branch = $Matches.branch; dirty = $Matches.dirty; built = $Matches.built }
        }
        if ($line -match '\bEXCAVATION MODE state=') {
            $excavation = if ($line -match '\bEXCAVATION MODE state=(?<state>\S+) offline=(?<offline>\S+) datastore=(?<datastore>.+?) gameRoot=(?<gameRoot>.+?) reason=.*$') {
                @{ state = $Matches.state; offline = $Matches.offline; datastore = $Matches.datastore; gameRoot = $Matches.gameRoot }
            }
        }
    }
    foreach ($key in $banners.Keys) { $plugins[$key] = $banners[$key] }
    if ($null -eq $StartUtc) {
        $start = $File.LastWriteTime
        if ($null -ne $clock) {
            $start = $File.LastWriteTime.Date.Add($clock)
            if ($start -gt $File.LastWriteTime.AddSeconds(1)) { $start = $start.AddDays(-1) }
        }
        $StartUtc = $start.ToUniversalTime()
    }
    @{ path = $File.FullName; startUtc = $StartUtc; bytes = $File.Length; plugins = $plugins; gameplay = Test-NrfwGameplay $lines; worldEvidence = Get-NrfwWorldEvidence $lines; excavation = $excavation }
}

function Compare-NrfwRun($Run, $State) {
    $expected = @{}
    foreach ($dll in $State.current.dlls) { $expected[$dll.name] = $dll }
    foreach ($name in (@($expected.Keys) + @($Run.plugins.Keys) | Sort-Object -Unique)) {
        $want = $expected[$name]
        $got = $Run.plugins[$name]
        $expectedCommit = if ($want.commit -and $want.commit -ne 'unknown') { $want.commit } else { $State.current.commit }
        $compareCommit = $got.commit -and $got.commit -ne 'unknown' -and $expectedCommit -and $expectedCommit -ne 'unknown'
        $mode = if ($compareCommit) { "commit $($got.commit)" } elseif ($got.commit) { "commit $($got.commit), version only" } else { 'version only' }
        $commitMismatch = $compareCommit -and ($got.commit -notmatch '^[a-f0-9]{7,64}$' -or
            -not ($expectedCommit.StartsWith($got.commit, [StringComparison]::OrdinalIgnoreCase) -or $got.commit.StartsWith($expectedCommit, [StringComparison]::OrdinalIgnoreCase)))
        $verdict = if (-not $want) { 'UNEXPECTED' } elseif (-not $got) { 'NOT LOADED' } elseif ($want.version -ne $got.version -or $commitMismatch -or ($got.line -and $got.line -ne $State.line)) { 'MISMATCH' } else { 'OK' }
        $version = if ($got) { $got.version } else { $want.version }
        @{ ok = $verdict -eq 'OK'; text = "$name $version ($mode): $verdict" }
    }
}

function Get-NrfwRecentRuns([string]$Game, $Current) {
    if (-not $Current) { return }
    $installed = ([datetime]$Current.installedUtc).ToUniversalTime()
    $seen = @{}
    foreach ($file in Get-NrfwLoaderLogs $Game) {
        if ($file.LastWriteTimeUtc -lt $installed) { continue }
        $run = Read-NrfwRun $file
        $key = "$($run.startUtc.Ticks):$($run.bytes)"
        if ($run.startUtc -ge $installed -and -not $seen[$key]) {
            $seen[$key] = $true
            $run
        }
    }
}

function Set-NrfwPlaytested([string]$Game, [string]$Line, [string]$Log) {
    Assert-NrfwGameRoot $Game
    $lock = Enter-NrfwGameLock $Game
    try {
        $state = Read-NrfwState $Game
        Assert-NrfwLine $Line $state @()
        if (-not $state.current.dlls.Count) { throw 'No installed set to mark playtested.' }
        $run = Read-NrfwRun (Get-Item -LiteralPath $Log)
        if ($run.startUtc -lt ([datetime]$state.current.installedUtc).ToUniversalTime()) { throw 'Log started before this installation.' }
        if (-not $run.gameplay) { throw 'Log has no NRFW gameplay evidence.' }
        if ($run.worldEvidence -eq 'failed') { throw 'World loading failed in this session.' }
        if (@(Compare-NrfwRun $run $state | Where-Object { -not $_.ok }).Count) { throw 'Log does not match the installed plugin set.' }
        $state.current.playtested = @{ utc = [datetime]::UtcNow.ToString('o'); log = $run.path; launchUtc = $run.startUtc.ToString('o') }
        Write-NrfwState $Game $state
    } finally { $lock.Dispose() }
}

function Test-NrfwReportedPath($Actual, [string]$Expected, [switch]$AllowChild) {
    if ($Actual -isnot [string] -or -not [IO.Path]::IsPathFullyQualified($Actual)) { return $false }
    try {
        $path = Get-NrfwFullPath $Actual
        $path -eq $Expected -or ($AllowChild -and (Test-NrfwUnderPath $path $Expected))
    } catch { $false }
}

function Test-NrfwIsolationCsv([string]$Path, [string]$SaveRoot) {
    if (-not [IO.File]::Exists($Path)) { return $false }
    try {
        $csv = [Microsoft.VisualBasic.FileIO.TextFieldParser]::new($Path, [Text.Encoding]::UTF8)
        $csv.SetDelimiters(',')
        $csv.TrimWhiteSpace = $false
        if ($csv.ReadLine() -cne 'Path,Configuration,Override') { return $false }
        $overrides = @{}
        while (-not $csv.EndOfData) {
            $fields = $csv.ReadFields()
            if ($fields.Count -ne 3) { return $false }
            if ($fields[1] -cin 'DataStorePath', 'ForceOfflineMode') {
                if ($fields[0] -ne '' -or $overrides.ContainsKey($fields[1])) { return $false }
                $overrides[$fields[1]] = $fields[2]
            }
        }
        $overrides.ForceOfflineMode -eq 'true' -and (Test-NrfwReportedPath $overrides.DataStorePath $SaveRoot)
    } catch { $false }
    finally { if ($csv) { $csv.Dispose() } }
}

function Test-NrfwIsolationConfig([string]$Path, $Lines) {
    if (-not [IO.File]::Exists($Path)) { return $false }
    try {
        $plugin = Read-NrfwJson $Path
        $plugin.configVersion -eq 1 -and (Test-NrfwReportedPath $plugin.dataStoreRoot $Lines.excavation.dataStoreRoot) -and
            (Test-NrfwReportedPath $plugin.expectedGameRoot $Lines.excavation.gameRoot) -and
            (Test-NrfwReportedPath $plugin.originalGameRoot $Lines.public.gameRoot)
    } catch { $false }
}

function Get-NrfwStatusColumn([string]$Line, $Lines) {
    $game = $Lines[$Line].gameRoot
    $state = Read-NrfwState $game
    $current = $state.current
    $runs = @()
    $Line
    if ($state -and $state.line -ne $Line) { "WARNING: state belongs to $($state.line)" }
    if ($current) {
        $commit = if ($current.commit) { $current.commit.Substring(0, [Math]::Min(12, $current.commit.Length)) } else { '-' }
        $dirty = if ($null -eq $current.dirty) { 'unknown' } else { "$($current.dirty)".ToLowerInvariant() }
        "$($current.action): $($current.ref ?? '(untracked baseline)') @ $commit; dirty: $dirty"
        "Kind: $(Get-NrfwBuildKind $Line $current.ref $current.action)"
        "Session: $($current.session) at $(Format-NrfwLocalTime $current.installedUtc)"
        "Tickets: $(if ($current.tickets.Count) { $current.tickets -join ', ' } else { '-' })"
        $runs = @(Get-NrfwRecentRuns $game $current | Sort-Object { $_.startUtc } -Descending)
        $gameplay = if ($runs.gameplay -contains $true) { 'yes' } else { 'not seen' }
        "$($runs.Count) launch(es); activity: $gameplay"
        "最近一次世界进入证据：$(Format-NrfwWorldEvidence $runs[0].worldEvidence)"
        "试玩槽已标记：$(if ($current.playtested) { '是' } else { '否' })"
        try {
            . (Join-Path $PSScriptRoot 'NrfwTicketSnapshot.ps1')
            $ticketSnapshot = Get-NrfwTicketSnapshot -Line $Line
            if (-not $ticketSnapshot) { throw '无可用工单快照' }
            $source = if ($ticketSnapshot.source -eq 'seed') { '仓库种子' } else { '本机缓存' }
            "工单快照：$source · $(([datetimeoffset]$ticketSnapshot.updatedUtc).UtcDateTime.ToString('u'))"
            if ($current.tickets.Count) {
                foreach ($id in $current.tickets) {
                    $ticket = $ticketSnapshot.tickets | Where-Object id -eq $id | Select-Object -First 1
                    $stage = Get-NrfwTicketStage $ticket
                    "工单验收 $id：$(if ($stage -in '已验证','待核对') { $stage } else { '未确认' })"
                }
            } else { '工单验收：安装清单未列单号，按本线工单核对' }
        } catch { "工单验收：离线清单不可用（$($_.Exception.Message)）" }
    } else {
        'No recorded installation'
        'Session: -'
        'Tickets: -'
        'Launches since install: -'
    }
    $installed = @(Get-NrfwInstalledDlls $game $state | Sort-Object Name)
    $strays = @($installed | Where-Object Name -NotIn @($current.dlls.file))
    "NRFW DLLs ($($installed.Count)): $(if ($installed.Count) { $installed.Name -join ', ' } else { '-' })"
    "Extra NRFW DLLs: $(if ($strays.Count) { $strays.Name -join ', ' } else { '-' })"
    if ($Line -eq 'excavation') {
        $gameBuild = if (-not [IO.File]::Exists((Join-Path $game $NrfwExe))) { 'copy not created' }
        elseif (-not [IO.File]::Exists((Join-Path $Lines.public.gameRoot $NrfwExe))) { 'original unavailable' }
        else {
            $source = Get-NrfwGameBuild $Lines.public.gameRoot public
            $copy = Get-NrfwGameBuild $game excavation
            if ($source -ne $copy) { "$copy vs public $source; out of sync; run -Refresh" }
            else { "$copy (up to date)" }
        }
        $saveRoot = $Lines.excavation.dataStoreRoot
        $markerPath = Join-Path $saveRoot $NrfwSeedMarker
        $seedDate = if ([IO.File]::Exists($markerPath)) {
            try {
                $seed = Read-NrfwJson $markerPath
                if ($seed.seededUtc) { ([datetime]$seed.seededUtc).ToUniversalTime().ToString('yyyy-MM-dd HH:mm:ssZ') }
            } catch { }
        }
        $mode = $runs[0].excavation
        $isolation = if (-not $seedDate -or -not (Test-NrfwIsolationCsv (Join-Path $game $NrfwOverride) $saveRoot)) { '未隔离' }
        elseif ((Test-NrfwIsolationConfig (Join-Path $game $NrfwExcavationConfig) $Lines) -and
            $mode.state -eq 'ready' -and $mode.offline -eq 'True' -and (Test-NrfwReportedPath $mode.gameRoot $game) -and
            (Test-NrfwReportedPath $mode.datastore $saveRoot -AllowChild)) { '已隔离（csv+插件就绪）' }
        else { '仅 csv（插件未就绪或缺失）' }
        "存档: $isolation"
        "DataStore: $saveRoot"
        "种子日期: $($seedDate ?? '-')"
        "Game build: $gameBuild"
    } elseif ([IO.File]::Exists((Join-Path $game $NrfwOverride))) {
        '存档: WARNING: 公开线目录有 config_overrides.csv'
    } else { '存档: Steam 默认' }
    if (-not $runs.Count) {
        foreach ($dll in $current.dlls) { "$($dll.name) $($dll.version): no post-install log" }
    } else {
        foreach ($run in $runs) {
            "Log: $([IO.Path]::GetFileName($run.path)) $($run.startUtc.ToString('MM-dd HH:mm:ssZ'))"
            (Compare-NrfwRun $run $state).text
        }
    }
}

function Get-NrfwDisplayWidth([string]$Text) {
    $width = 0
    foreach ($rune in $Text.EnumerateRunes()) {
        $c = $rune.Value
        if ([Text.Rune]::GetUnicodeCategory($rune) -in 'NonSpacingMark', 'EnclosingMark', 'Format', 'Control') { continue }
        $width++
        if (($c -ge 0x1100 -and $c -le 0x115f) -or ($c -ge 0x2e80 -and $c -le 0xa4cf -and $c -ne 0x303f) -or
            ($c -ge 0xac00 -and $c -le 0xd7a3) -or ($c -ge 0xf900 -and $c -le 0xfaff) -or
            ($c -ge 0xfe10 -and $c -le 0xfe19) -or ($c -ge 0xfe30 -and $c -le 0xfe6f) -or
            ($c -ge 0xff01 -and $c -le 0xff60) -or ($c -ge 0xffe0 -and $c -le 0xffe6) -or
            ($c -ge 0x20000 -and $c -le 0x3fffd)) { $width++ }
    }
    $width
}

function Split-NrfwDisplayLine([string]$Text, [int]$Max = 60) {
    if ((Get-NrfwDisplayWidth $Text) -le $Max) { return $Text }
    $out = [Collections.Generic.List[string]]::new()
    $current = ''
    foreach ($token in [regex]::Split($Text, '(?<=, )|(?<=: )')) {
        if ($current -and (Get-NrfwDisplayWidth ($current + $token)) -gt $Max) { $out.Add($current.TrimEnd()); $current = '    ' }
        $current += $token
    }
    if ($current.Trim()) { $out.Add($current.TrimEnd()) }
    $out
}

function Format-NrfwStatus($Lines) {
    $left = @(Get-NrfwStatusColumn public $Lines | ForEach-Object { Split-NrfwDisplayLine $_ })
    $right = @(Get-NrfwStatusColumn excavation $Lines | ForEach-Object { Split-NrfwDisplayLine $_ })
    $widths = @($left | ForEach-Object { Get-NrfwDisplayWidth $_ })
    $width = ($widths | Measure-Object -Maximum).Maximum
    for ($i = 0; $i -lt [Math]::Max($left.Count, $right.Count); $i++) {
        "$($left[$i])$(' ' * ($width - $widths[$i])) | $($right[$i])"
    }
}
