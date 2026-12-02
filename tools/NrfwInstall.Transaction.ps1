function Copy-NrfwVerified([string]$From, [string]$To) {
    $file = Get-Item -LiteralPath $From
    $length = $file.Length
    [IO.Directory]::CreateDirectory((Split-Path -Parent $To)) | Out-Null
    Copy-Item -LiteralPath $From -Destination $To -Force
    if (-not [IO.File]::Exists($To) -or [IO.FileInfo]::new($To).Length -ne $length) { throw "Copy verification failed: $To" }
}

function Get-NrfwSettings([string]$Root, [string[]]$Dlls) {
    $stems = @($Dlls | ForEach-Object { [IO.Path]::GetFileNameWithoutExtension($_) })
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $Root 'UserData') -File -Force -Recurse -ErrorAction Ignore) {
        if ($file.Name -eq 'MelonPreferences.cfg') { $file; continue }
        if ($file.Extension -ne '.json') { continue }
        $relative = [IO.Path]::GetRelativePath((Join-Path $Root 'UserData'), $file.FullName)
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

function New-NrfwBackup([string]$Game, [string]$Line, [string]$BackupRoot, [string]$LinesConfig, $State, $Plan, $Settings) {
    $time = [datetime]::UtcNow.ToString('yyyyMMddTHHmmssfffffffZ')
    $dir = Join-Path $BackupRoot "install-$time-$Line"
    [IO.Directory]::CreateDirectory($dir) | Out-Null
    $statePath = Join-Path $Game $NrfwStateFile
    if ([IO.File]::Exists($statePath)) { Copy-NrfwVerified $statePath (Join-Path $dir $NrfwStateFile) }
    foreach ($log in Get-NrfwLoaderLogs $Game | Select-Object -First 5) {
        Copy-NrfwVerified $log.FullName (Join-Path $dir ([IO.Path]::GetRelativePath($Game, $log.FullName)))
    }
    $restore = @(foreach ($file in @($Plan.old) + @($Settings)) {
        $relative = [IO.Path]::GetRelativePath($Game, $file.FullName)
        Copy-NrfwVerified $file.FullName (Join-Path $dir $relative)
        @{ path = $relative; size = $file.Length }
    })
    $prior = @{}
    if ($State.current) { foreach ($key in $State.current.Keys) { $prior[$key] = $State.current[$key] } }
    $prior.dlls = @(foreach ($file in $Plan.old) {
        $previous = $State.current.dlls | Where-Object file -EQ $file.Name | Select-Object -First 1
        $actual = Read-NrfwDll $file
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
if (-not $installer -or -not [IO.File]::Exists($installer)) { $installer = $record.originalInstaller }
& $installer -Rollback $PSScriptRoot -Session $Session -Force:$Force -LinesConfig $record.linesConfig
'@ | Set-Content -LiteralPath (Join-Path $dir 'rollback.ps1') -Encoding UTF8
    Write-NrfwJson (Join-Path $dir 'installation.json') @{
        line = $Line; gameRoot = $Game; previous = $prior; restore = $restore
        primaryInstaller = $primary; originalInstaller = $original; linesConfig = $LinesConfig
    }
    $dir
}

function Get-NrfwRollback([string]$Dir, $Lines) {
    $Dir = Get-NrfwFullPath $Dir
    $record = Read-NrfwJson (Join-Path $Dir 'installation.json')
    if ($record.line -notin 'public', 'excavation' -or $record.gameRoot -ne $Lines[$record.line].gameRoot -or
        -not (Test-NrfwUnderPath $Dir $Lines[$record.line].backupRoot)) { throw 'Rollback record does not match the configured line, game or backup root.' }
    foreach ($entry in $record.restore) {
        $file = Get-Item -LiteralPath (Join-Path $Dir $entry.path) -ErrorAction Ignore
        if (-not $file -or $file.Length -ne $entry.size) { throw "Rollback backup missing or wrong size: $($entry.path)" }
    }
    $record
}

function Invoke-NrfwReplacement([string]$Game, [string]$Line, [string]$BackupRoot, [string]$LinesConfig, [string]$Session, $State, $Manifest, $Overwrote, [string]$Rollback, $RestoreFiles) {
    $plan = Get-NrfwReplacePlan $Game $State $Manifest.dlls
    $settings = @(Get-NrfwSettings $Game (@($plan.old.Name) + @($Manifest.dlls.file)))
    $backup = New-NrfwBackup $Game $Line $BackupRoot $LinesConfig $State $plan $settings
    $mods = Join-Path $Game 'Mods'
    [IO.Directory]::CreateDirectory($mods) | Out-Null
    $stage = Join-Path $mods ('.nrfw-stage-' + $PID)
    $changed = [Collections.Generic.List[string]]::new()
    $history = @(@($State.current) + @($State.history) | Where-Object { $_ } | Select-Object -First 10)
    $next = @{
        line = $Line; gameRoot = $Game; history = $history
        knownDlls = @(Get-NrfwKnownDlls $State | Where-Object { $_ } | Sort-Object -Unique)
        current = @{
            ref = $Manifest.ref; commit = $Manifest.commit; dirty = $Manifest.dirty
            tickets = @($Manifest.tickets | Where-Object { $_ }); dlls = @($Manifest.dlls | Where-Object { $_ })
            action = if ($Rollback) { 'rollback' } else { 'install' }; rollbackOf = $Rollback
            session = $Session; overwrote = $Overwrote; backup = $backup; playtested = $null
        }
    }
    try {
        foreach ($dll in $plan.install) {
            $from = if ($Rollback) { Join-Path $Rollback "Mods/$($dll.file)" } else { $dll.sourcePath }
            $staged = Join-Path $stage $dll.file
            Copy-NrfwVerified $from $staged
            $file = Get-Item -LiteralPath $staged
            if ($file.Length -ne $dll.size -or $file.LastWriteTimeUtc -ne ([datetime]$dll.modifiedUtc).ToUniversalTime()) { throw "Source DLL changed: $($dll.file)" }
        }
        Assert-NrfwGameStopped $Game
        foreach ($old in $plan.old) {
            $relative = "Mods/$($old.Name)"
            [IO.File]::Move($old.FullName, (Join-Path $backup $relative), $true)
            $changed.Add($relative)
        }
        foreach ($dll in $plan.install) {
            [IO.File]::Move((Join-Path $stage $dll.file), (Join-Path $mods $dll.file))
            $changed.Add("Mods/$($dll.file)")
        }
        foreach ($entry in $RestoreFiles | Where-Object { $_.path -match '^UserData[/\\]' }) {
            $changed.Add($entry.path)
            Copy-NrfwVerified (Join-Path $Rollback $entry.path) (Join-Path $Game $entry.path)
        }
        $next.current.installedUtc = [datetime]::UtcNow.ToString('o')
        Write-NrfwState $Game $next
    } catch {
        $failure = $_
        foreach ($relative in ($changed | Sort-Object -Unique)) {
            $saved = Join-Path $backup $relative
            $live = Join-Path $Game $relative
            if ([IO.File]::Exists($saved)) { Copy-NrfwVerified $saved $live }
            else { [IO.File]::Delete($live) }
        }
        throw "Replacement failed: $($failure.Exception.Message) (backup: $backup)"
    } finally {
        if ([IO.Directory]::Exists($stage)) { Remove-Item -LiteralPath $stage -Recurse -Force }
    }
    $backup
}
