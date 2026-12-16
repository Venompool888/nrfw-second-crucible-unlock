function Copy-NrfwVerified([string]$From, [string]$To) {
    $file = Get-Item -LiteralPath $From
    $length = $file.Length
    [IO.Directory]::CreateDirectory((Split-Path -Parent $To)) | Out-Null
    Copy-Item -LiteralPath $From -Destination $To -Force
    if (-not [IO.File]::Exists($To) -or [IO.FileInfo]::new($To).Length -ne $length) { throw "Copy verification failed: $To" }
}

function New-NrfwOverridesCsv([string]$DataStoreRoot) {
    $savePath = $DataStoreRoot.Replace('\', '/')
    if ($savePath -match '[,"\r\n]') { $savePath = '"' + $savePath.Replace('"', '""') + '"' }
    "Path,Configuration,Override`n,DataStorePath,$savePath`n,ForceOfflineMode,true`n"
}

function Get-NrfwSaveFiles([string]$Root) {
    $files = [Collections.Generic.Dictionary[string,long]]::new([StringComparer]::Ordinal)
    $pending = [Collections.Generic.Stack[string]]::new()
    $pending.Push($Root)
    while ($pending.Count) {
        foreach ($entry in Get-ChildItem -LiteralPath ($pending.Pop()) -Force) {
            if ($entry.LinkTarget -or ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw "Save tree contains a reparse point: $($entry.FullName)" }
            if ($entry.PSIsContainer) { $pending.Push($entry.FullName) }
            else { $files.Add([IO.Path]::GetRelativePath($Root, $entry.FullName), $entry.Length) }
        }
    }
    return ,$files
}

function Copy-NrfwSaveTree([string]$From, [string]$To) {
    $expected = Get-NrfwSaveFiles $From
    foreach ($entry in Get-ChildItem -LiteralPath $From -Force) {
        Copy-Item -LiteralPath $entry.FullName -Destination $To -Recurse -Force
    }
    $actual = Get-NrfwSaveFiles $To
    if ($actual.Count -ne $expected.Count) { throw "Save copy verification failed: different file counts in $From and $To" }
    $bytes = [long]0
    foreach ($entry in $expected.GetEnumerator()) {
        if (-not $actual.ContainsKey($entry.Key) -or $actual[$entry.Key] -ne $entry.Value) {
            throw "Save copy verification failed: missing path or wrong size: $($entry.Key) ($From -> $To)"
        }
        $bytes += $entry.Value
    }
    @{ count = $actual.Count; bytes = $bytes }
}

function New-NrfwStagingDirectory([string]$Path) {
    Assert-NrfwNoPathLinks $Path 'Staging directory'
    if (Test-Path -LiteralPath $Path) { throw "Staging directory already exists: $Path" }
    [IO.Directory]::CreateDirectory($Path) | Out-Null
}

function Backup-NrfwSaveTree([string]$From, [string]$To) {
    $temp = "$To.tmp-$PID"
    New-NrfwStagingDirectory $temp
    try {
        $null = Copy-NrfwSaveTree $From $temp
        [IO.Directory]::Move($temp, $To)
    } finally {
        if ([IO.Directory]::Exists($temp)) { Remove-Item -LiteralPath $temp -Recurse -Force }
    }
}

function Assert-NrfwSeedGamesStopped($Lines) {
    $processes = @(Get-Process -Name 'NoRestForTheWicked' -ErrorAction Ignore)
    Assert-NrfwGameStopped $Lines.public.gameRoot $processes
    Assert-NrfwGameStopped $Lines.excavation.gameRoot $processes
}

function Get-NrfwSettings([string]$Root, [string[]]$Dlls) {
    $stems = @($Dlls | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) })
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $Root 'UserData') -File -Force -Recurse -ErrorAction Ignore) {
        if ($file.Name -eq 'MelonPreferences.cfg') { $file; continue }
        if ($file.Extension -ne '.json') { continue }
        $relative = [IO.Path]::GetRelativePath((Join-Path $Root 'UserData'), $file.FullName)
        if ("UserData/$relative" -eq $NrfwExcavationConfig) { continue }
        foreach ($stem in $stems) {
            if ($relative.StartsWith($stem, [StringComparison]::OrdinalIgnoreCase)) { $file; break }
        }
    }
}

function Get-NrfwLoaderLogs([string]$Root) {
    $latest = Join-Path $Root 'MelonLoader/Latest.log'
    if ([IO.File]::Exists($latest)) { Get-Item -LiteralPath $latest }
    Get-ChildItem -LiteralPath (Join-Path $Root 'MelonLoader/Logs') -Filter '*.log' -File -ErrorAction Ignore | Sort-Object LastWriteTimeUtc -Descending
}

function New-NrfwBackup([string]$Game, [string]$Line, [string]$BackupRoot, [string]$LinesConfig, $State, $Plan, $Settings, $Options) {
    $time = [datetime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ')
    $dir = Join-Path $BackupRoot "install-$time-$Line"
    $temp = "$dir.tmp-$PID"
    New-NrfwStagingDirectory $temp
    try {
        Write-NrfwBackup $temp $Game $Line $LinesConfig $State $Plan $Settings $Options
        [IO.Directory]::Move($temp, $dir)
    } finally {
        if ([IO.Directory]::Exists($temp)) { Remove-Item -LiteralPath $temp -Recurse -Force }
    }
    $dir
}

function Write-NrfwBackup([string]$Dir, [string]$Game, [string]$Line, [string]$LinesConfig, $State, $Plan, $Settings, $Options) {
    $isolationBefore = @{}
    $statePath = Join-Path $Game $NrfwStateFile
    if ([IO.File]::Exists($statePath)) { Copy-NrfwVerified $statePath (Join-Path $dir $NrfwStateFile) }
    foreach ($log in Get-NrfwLoaderLogs $Game | Select-Object -First 5) {
        Copy-NrfwVerified $log.FullName (Join-Path $dir ([IO.Path]::GetRelativePath($Game, $log.FullName)))
    }
    $metadata = @{}
    if (@($Plan.old).Count -ge 4) {
        $commonScript = "$PSScriptRoot/NrfwInstall.Common.ps1"
        $Plan.old | ForEach-Object -Parallel {
            $ErrorActionPreference = 'Stop'
            . $using:commonScript
            @{ Name = $_.Name; Dll = Read-NrfwDll $_ }
        } -ThrottleLimit 8 | ForEach-Object { $metadata.Add($_.Name, $_.Dll) }
        if ($metadata.Count -ne @($Plan.old).Count) { throw 'Incomplete backup metadata.' }
    }
    $restore = @(
        foreach ($file in @($Plan.old) + @($Settings)) {
            $relative = [IO.Path]::GetRelativePath($Game, $file.FullName)
            Copy-NrfwVerified $file.FullName (Join-Path $dir $relative)
            @{ path = $relative; size = $file.Length }
        }
        if ($Line -eq 'excavation') {
            foreach ($relative in $NrfwOverride, $NrfwExcavationConfig) {
                $live = Join-Path $Game $relative
                $size = if ([IO.File]::Exists($live)) {
                    Copy-NrfwVerified $live (Join-Path $dir $relative)
                    [IO.FileInfo]::new($live).Length
                }
                $isolationBefore[$relative] = $null -ne $size
                @{ path = $relative; size = $size }
            }
            $marker = Join-Path $Game $NrfwCopyMarker
            Copy-NrfwVerified $marker (Join-Path $dir $NrfwCopyMarker)
        }
    )
    $prior = @{}
    if ($State.current) { foreach ($key in $State.current.Keys) { $prior[$key] = $State.current[$key] } }
    $prior.dlls = @(foreach ($file in $Plan.old) {
        $previous = $State.current.dlls | Where-Object file -EQ $file.Name | Select-Object -First 1
        $actual = if ($metadata.Count) { $metadata[$file.Name] } else { Read-NrfwDll $file }
        if ($actual) {
            if ($previous -and $previous.modifiedUtc -and ([datetime]$previous.modifiedUtc).ToUniversalTime() -eq $file.LastWriteTimeUtc -and $previous.size -eq $actual.size) { $actual.sourcePath = $previous.sourcePath }
            $actual
        } else {
            @{ file = $file.Name; name = $file.BaseName; size = $file.Length; modifiedUtc = $file.LastWriteTimeUtc.ToString('o'); sourcePath = $file.FullName }
        }
    })
    $common = & git -C $NrfwRepo rev-parse --path-format=absolute --git-common-dir 2>$null
    $primary = if ($LASTEXITCODE -eq 0) { Get-NrfwFullPath (Join-Path (Split-Path -Parent $common) 'tools/nrfw-install.ps1') }
    $original = Get-NrfwFullPath (Join-Path $PSScriptRoot 'nrfw-install.ps1')
    @'
#Requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][ValidateNotNullOrEmpty()][ValidatePattern('\S')][string]$Session, [switch]$Force)
$ErrorActionPreference = 'Stop'
$record = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'installation.json') -Raw | ConvertFrom-Json
$installer = $record.primaryInstaller
if (($record.line -eq 'excavation' -and [IO.File]::Exists($record.originalInstaller)) -or
    -not [IO.File]::Exists($installer)) { $installer = $record.originalInstaller }
& $installer -Rollback $PSScriptRoot -Session $Session -Force:$Force -LinesConfig $record.linesConfig
'@ | Set-Content -LiteralPath (Join-Path $dir 'rollback.ps1') -Encoding UTF8
    Write-NrfwJson (Join-Path $dir 'installation.json') @{
        line = $Line; gameRoot = $Game; previous = $prior; restore = $restore
        primaryInstaller = $primary; originalInstaller = $original; linesConfig = $LinesConfig
        isolationBefore = $isolationBefore
        allowNoModePlugin = $Options.allowNoModePlugin; reseedNewRoot = $Options.reseedNewRoot
    }
}

function Get-NrfwRollback([string]$Dir, $Lines) {
    $Dir = Get-NrfwFullPath $Dir
    Assert-NrfwNoPathLinks (Join-Path $Dir 'installation.json') 'Rollback record'
    $record = Read-NrfwJson (Join-Path $Dir 'installation.json')
    if ($record.line -notin 'public', 'excavation' -or $record.gameRoot -ne $Lines[$record.line].gameRoot -or
        -not (Test-NrfwUnderPath $Dir $Lines[$record.line].backupRoot)) { throw 'Rollback record does not match the configured line, game or backup root.' }
    if ($record.line -eq 'excavation') {
        $isolation = @($NrfwOverride, $NrfwExcavationConfig)
        $paths = @($record.restore.path -replace '\\', '/')
        if ($record.isolationBefore) {
            foreach ($relative in $isolation) {
                $entries = @($record.restore | Where-Object { $_.path.Replace('\', '/') -eq $relative })
                $existed = $record.isolationBefore[$relative]
                if ($existed -isnot [bool] -or $entries.Count -ne 1 -or $existed -ne ($null -ne $entries[0].size)) {
                    throw "Rollback record has inconsistent isolation snapshot: $relative"
                }
            }
        } elseif ($NrfwOverride -notin $paths -or $NrfwExcavationConfig -notin $paths) {
            # Earlier T-068 records used a pair of restore entries (null size meant absent).
            $record.restore = @($record.restore | Where-Object { $_.path.Replace('\', '/') -notin $isolation })
        }
    }
    foreach ($entry in $record.restore) {
        $filePath = Get-NrfwFullPath (Join-Path $Dir $entry.path)
        if (-not (Test-NrfwUnderPath $filePath $Dir)) { throw "Rollback backup file is outside its record directory: $($entry.path)" }
        if ($null -eq $entry.size) { continue }
        Assert-NrfwNoPathLinks $filePath 'Rollback backup file'
        $file = Get-Item -LiteralPath $filePath -ErrorAction Ignore
        if (-not $file -or $file.Length -ne $entry.size) { throw "Rollback backup missing or wrong size: $($entry.path)" }
    }
    $record
}

function Set-NrfwIsolationFile([string]$Live, [string]$Saved) {
    Assert-NrfwNoPathLinks $Live 'Excavation isolation file'
    if ($Saved) {
        if (-not [IO.File]::Exists($Saved)) { throw "Missing isolation file backup: $Saved" }
        [IO.Directory]::CreateDirectory((Split-Path -Parent $Live)) | Out-Null
        Write-NrfwAtomicFile $Live ([IO.File]::ReadAllBytes($Saved))
    } else { [IO.File]::Delete($Live) }
}

function Invoke-NrfwReplacement([string]$Game, [string]$Line, [string]$BackupRoot, [string]$LinesConfig, [string]$Session, $State, $Manifest, $Overwrote, [string]$Rollback, $RestoreFiles, $Lines, [switch]$AllowNoModePlugin, [switch]$ReseedNewRoot) {
    $isolationFiles = @($NrfwExcavationConfig, $NrfwOverride)
    $options = @{ allowNoModePlugin = [bool]$AllowNoModePlugin; reseedNewRoot = [bool]$ReseedNewRoot }
    if ($Line -eq 'excavation') {
        $copyMarker = Assert-NrfwCopyMarker $Lines.public.gameRoot $Game
        foreach ($relative in $isolationFiles) { Assert-NrfwNoPathLinks (Join-Path $Game $relative) $relative }
        if ($Rollback) {
            $unknown = @($isolationFiles | Where-Object { $_ -notin ($RestoreFiles.path -replace '\\', '/') -and [IO.File]::Exists((Join-Path $Game $_)) })
            if ($unknown.Count) { Write-Warning "Rollback record predates isolation tracking for these files; preserving csv/json: $($unknown -join ', ')" }
        } else {
            $saveRoot = $Lines.excavation.dataStoreRoot
            $source = Get-NrfwFullPath (Get-NrfwPublicDataStore)
            $missingPlugin = $Manifest.dlls.file -notcontains 'NRFWExcavationMode.dll'
            if ($missingPlugin -and -not $AllowNoModePlugin) { throw 'Excavation manifest must include NRFWExcavationMode.dll; use -AllowNoModePlugin to explicitly install without it.' }
            $bound = $copyMarker.seededDataStoreRoot
            if ($bound -and $bound -ne $saveRoot -and -not $ReseedNewRoot) {
                throw "NRFW-COPY.json seededDataStoreRoot is '$bound', not '$saveRoot'; changing it requires -ReseedNewRoot."
            }
            $seedPath = Join-Path $saveRoot $NrfwSeedMarker
            Assert-NrfwNoPathLinks $seedPath 'excavation.dataStoreRoot'
            $seeded = [IO.File]::Exists($seedPath)
            if ($bound -eq $saveRoot -and -not $seeded) { throw "Bound DataStore is missing $NrfwSeedMarker; restore it or choose a new root with -ReseedNewRoot: $saveRoot" }
            $saveWasPresent = [IO.Directory]::Exists($saveRoot)
            if (-not $seeded -and (Test-Path -LiteralPath $saveRoot) -and
                (-not $saveWasPresent -or (Get-ChildItem -LiteralPath $saveRoot -Force | Select-Object -First 1))) {
                throw "Excavation DataStore is non-empty without $NrfwSeedMarker; refusing to seed: $saveRoot"
            }
            if (-not $seeded) { Assert-NrfwNoPathLinks $source 'Public DataStore' }
        }
    }
    $mods = Join-Path $Game 'Mods'
    Assert-NrfwNoPathLinks $mods 'Mods'
    $plan = Get-NrfwReplacePlan $Game $State $Manifest.dlls
    $settings = @(Get-NrfwSettings $Game (@($plan.old.Name) + @($Manifest.dlls.file)))
    $backup = New-NrfwBackup $Game $Line $BackupRoot $LinesConfig $State $plan $settings $options
    $stage = Join-Path $mods ('.nrfw-stage-' + $PID)
    $seedTemp = $null
    $publishedSeed = $false
    $removedEmptyRoot = $false
    New-NrfwStagingDirectory $stage
    $changed = [Collections.Generic.List[string]]::new()
    $history = @(@($State.current) + @($State.history) | Where-Object { $_ } | Select-Object -First 10)
    $next = @{
        line = $Line; gameRoot = $Game; history = $history
        knownDlls = @(Get-NrfwKnownDlls $State | Where-Object { $_ } | Sort-Object -Unique)
        current = @{
            ref = $Manifest.ref; commit = $Manifest.commit; dirty = $Manifest.dirty
            tickets = @($Manifest.tickets | Where-Object { $_ }); dlls = @($Manifest.dlls | Where-Object { $_ })
            queueNotes = @($Manifest.queueNotes | Where-Object { $_ })
            action = if ($Rollback) { 'rollback' } else { 'install' }; rollbackOf = $Rollback
            session = $Session; overwrote = $Overwrote; backup = $backup; playtested = $null
        }
    }
    # T-075: keep "no dependency record" (older installs, rollbacks to them) distinct from "no dependencies".
    $hasDependencies = if ($Manifest -is [Collections.IDictionary]) { $Manifest.Contains('dependencies') } else { $null -ne $Manifest.PSObject.Properties['dependencies'] }
    if ($hasDependencies) {
        $next.current.dependencies = @($Manifest.dependencies | Where-Object { $_ })
        $next.current.allowMissingDependencies = [bool]$Manifest.allowMissingDependencies
    }
    if ($Line -eq 'excavation') {
        $next.current.allowNoModePlugin = if ($Rollback) { $Manifest.allowNoModePlugin } else { $options.allowNoModePlugin }
        $next.current.reseedNewRoot = if ($Rollback) { $Manifest.reseedNewRoot } else { $options.reseedNewRoot }
    }
    try {
        foreach ($dll in $plan.install) {
            $from = if ($Rollback) { Join-Path $Rollback "Mods/$($dll.file)" } else { $dll.sourcePath }
            $staged = Join-Path $stage $dll.file
            Copy-NrfwVerified $from $staged
            $file = Get-Item -LiteralPath $staged
            if ($file.Length -ne $dll.size -or $file.LastWriteTimeUtc -ne ([datetime]$dll.modifiedUtc).ToUniversalTime()) { throw "Source DLL changed: $($dll.file)" }
        }
        if ($saveRoot -and -not $seeded) {
            Assert-NrfwSeedGamesStopped $Lines
            $temp = "$saveRoot.tmp-$PID"
            New-NrfwStagingDirectory $temp
            $seedTemp = $temp
            $totals = Copy-NrfwSaveTree $source $seedTemp
            Write-NrfwJson (Join-Path $seedTemp $NrfwSeedMarker) @{
                seededUtc = [datetime]::UtcNow.ToString('o'); source = $source; files = $totals.count; bytes = $totals.bytes
            }
            Assert-NrfwSeedGamesStopped $Lines
            Assert-NrfwNoPathLinks $saveRoot 'excavation.dataStoreRoot'
            if ($saveWasPresent) { [IO.Directory]::Delete($saveRoot); $removedEmptyRoot = $true }
            [IO.Directory]::Move($seedTemp, $saveRoot)
            $publishedSeed = $true
        } else {
            if ($seeded) {
                Assert-NrfwGameStopped $Game
                $time = [datetime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ')
                Backup-NrfwSaveTree $saveRoot (Join-Path $BackupRoot "excavation-save-$time")
            }
            Assert-NrfwGameStopped $Game
        }
        foreach ($old in $plan.old) {
            [IO.File]::Delete($old.FullName)
            $changed.Add("Mods/$($old.Name)")
        }
        foreach ($dll in $plan.install) {
            [IO.File]::Move((Join-Path $stage $dll.file), (Join-Path $mods $dll.file))
            $changed.Add("Mods/$($dll.file)")
        }
        foreach ($entry in $RestoreFiles) {
            $relative = $entry.path.Replace('\', '/')
            $live = Join-Path $Game $relative
            $saved = Join-Path $Rollback $relative
            if ($relative -in $isolationFiles) {
                if ($Line -ne 'excavation') { continue }
                $changed.Add($relative)
                Set-NrfwIsolationFile $live $(if ($null -ne $entry.size) { $saved })
            } elseif ($relative -like 'UserData/*') {
                Assert-NrfwNoPathLinks $live 'UserData rollback file'
                $changed.Add($relative)
                Copy-NrfwVerified $saved $live
            }
        }
        if ($saveRoot) {
            $config = Join-Path $Game $NrfwExcavationConfig
            $overrides = Join-Path $Game $NrfwOverride
            foreach ($path in $config, $overrides) {
                Assert-NrfwNoPathLinks $path 'Excavation isolation file'
                [IO.Directory]::CreateDirectory((Split-Path -Parent $path)) | Out-Null
            }
            $changed.Add($NrfwExcavationConfig)
            Write-NrfwJson $config @{
                configVersion = 1; dataStoreRoot = $saveRoot; expectedGameRoot = $Game; originalGameRoot = $Lines.public.gameRoot
            }
            $changed.Add($NrfwOverride)
            Write-NrfwAtomicFile $overrides ([Text.Encoding]::UTF8.GetBytes((New-NrfwOverridesCsv $saveRoot)))
            if ($bound -ne $saveRoot) {
                $copyMarker.seededDataStoreRoot = $saveRoot
                $changed.Add($NrfwCopyMarker)
                Write-NrfwJson (Join-Path $Game $NrfwCopyMarker) $copyMarker
            }
        }
        $next.current.installedUtc = [datetime]::UtcNow.ToString('o')
        Write-NrfwState $Game $next
    } catch {
        $failure = $_
        try {
            foreach ($relative in ($changed | Sort-Object -Unique)) {
                $saved = Join-Path $backup $relative
                $live = Join-Path $Game $relative
                if ($relative -in ($isolationFiles + $NrfwCopyMarker)) { Set-NrfwIsolationFile $live $(if ([IO.File]::Exists($saved)) { $saved }) }
                elseif ([IO.File]::Exists($saved)) { Copy-NrfwVerified $saved $live }
                else { [IO.File]::Delete($live) }
            }
        } finally {
            if ($publishedSeed) { Remove-Item -LiteralPath $saveRoot -Recurse -Force }
            if ($removedEmptyRoot) { [IO.Directory]::CreateDirectory($saveRoot) | Out-Null }
        }
        throw "Replacement failed: $($failure.Exception.Message) (backup: $backup)"
    } finally {
        foreach ($temp in $stage, $seedTemp) {
            if ([IO.Directory]::Exists($temp)) { Remove-Item -LiteralPath $temp -Recurse -Force }
        }
    }
    $backup
    if ($missingPlugin) { Write-Warning '挖掘模式插件不在清单：仅靠 csv 隔离，无兜底与自检' }
}
