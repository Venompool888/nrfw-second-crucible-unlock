#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Install')][ValidateSet('public', 'excavation')][string]$Line,
    [Parameter(ParameterSetName = 'Install')][string]$Source,
    [Parameter(ParameterSetName = 'Install')][ValidatePattern('^(?:[a-fA-F0-9]{40}|[a-fA-F0-9]{64})$')][string]$ExpectedCommit,
    [Parameter(ParameterSetName = 'Install')][string]$ArtifactsDir,
    [Parameter(ParameterSetName = 'Install')][switch]$Maintenance,
    [Parameter(ParameterSetName = 'Install')][switch]$AllowDirty,
    [Parameter(ParameterSetName = 'Install')][switch]$Rebuild,
    [Parameter(ParameterSetName = 'Install')][switch]$AllowNoModePlugin,
    [Parameter(ParameterSetName = 'Install')][switch]$ReseedNewRoot,
    [Parameter(ParameterSetName = 'Install')][switch]$AllowMissingDependencies,
    [Parameter(Mandatory, ParameterSetName = 'Rollback')][string]$Rollback,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][ValidatePattern('\S')][string]$Session,
    [switch]$Force,
    [string]$LinesConfig
)
$ErrorActionPreference = 'Stop'
# Resolve the native Git for Windows executable once in this script scope.
# Avoid launching cmd/git.exe for every read. Leave other installations alone.
$launcher = (Get-Command git -ErrorAction SilentlyContinue).Source
if ($launcher -match '\\cmd\\git\.exe$') {
    foreach ($prefix in 'ucrt64','mingw64') {
        $native = Join-Path (Split-Path $launcher -Parent) "../$prefix/bin/git.exe"
        if ([IO.File]::Exists($native)) {
            Set-Alias -Name git -Value ([IO.Path]::GetFullPath($native)) -Scope Local
            break
        }
    }
}
. (Join-Path $PSScriptRoot 'NrfwInstall.Common.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Transaction.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Tree.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Report.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Approval.ps1')
$LinesConfig = Get-NrfwConfigPath $LinesConfig
$lines = Read-NrfwLines $LinesConfig
$restoreFiles = @()
if ($Rollback) {
    $Rollback = Get-NrfwFullPath $Rollback
    $record = Get-NrfwRollback $Rollback $lines
    $Line = $record.line
    $manifest = $record.previous
    $restoreFiles = $record.restore
} else { $Line = $Line.ToLowerInvariant() }
$game = $lines[$Line].gameRoot
# Direct invocations use the original manual pipeline. Keep the receipt and
# frozen batch checks for jobs actually launched by the optional web worker.
$approval = if ($MyInvocation.ScriptName -eq (Join-Path $PSScriptRoot 'queue/worker.ps1')) {
    Confirm-NrfwInstall $MyInvocation.ScriptName
}
Assert-NrfwGameRoot $game
$lock = Enter-NrfwGameLock $game
try {
    Assert-NrfwOriginal $lines.public.gameRoot
    if ($Line -eq 'public') {
        foreach ($file in $NrfwOverride, $NrfwExcavationConfig) {
            if (Test-Path -LiteralPath (Join-Path $game $file)) { throw "Refusing public installation: unexpected $file in $game (wrong directory)." }
        }
        $shared = Get-NrfwSharedOverride
        if (Test-Path -LiteralPath $shared) { throw "Refusing installation: shared config_overrides.csv affects the public line: $shared" }
    } else {
        $null = Assert-NrfwCopyMarker $lines.public.gameRoot $game
    }
    Assert-NrfwGameStopped $game
    $state = Read-NrfwState $game
    Assert-NrfwLine $Line $state @()
    $overwrote = Assert-NrfwSlot $state $Session -Force:$Force
    if (-not $Rollback) {
        # T-075: dependencies need only git, so check them before spending a build on a refusal.
        $assertDependencies = {
            param([string]$Ref, [string]$Commit)
            $checks = @(Get-NrfwBuildDependencies $NrfwRepo $Line $Ref $Commit)
            $missing = @($checks | Where-Object { -not $_.satisfied })
            if ($missing.Count -and -not $AllowMissingDependencies) {
                $list = ($missing | ForEach-Object { "$($_.ticket) needs $($_.dependency) ($($_.how))" }) -join '; '
                throw "Unmet ticket dependencies ($list): merge the dependency into the trunk and sync this branch, or build a combo package that includes it (only -AllowMissingDependencies overrides; record why in the ticket)."
            }
            @{ checks = $checks; overridden = [bool]$missing.Count }
        }
        $preSource = $Source -creplace '^refs/heads/', ''
        if ($ExpectedCommit) {
            if (!$preSource -or $ArtifactsDir -or $AllowDirty) {
                throw '-ExpectedCommit requires a clean -Source branch.'
            }
        }
        $preCommit = if ($preSource -and $preSource -cne (Get-NrfwTrunkName $Line)) { & git -C $NrfwRepo rev-parse --verify --quiet --end-of-options "$preSource^{commit}" }
        if ($preCommit) { $null = & $assertDependencies $preSource $preCommit }
        $manifest = Get-NrfwManifest $Line $Source $ArtifactsDir -AllowDirty:$AllowDirty -Rebuild:$Rebuild -ExpectedCommit $ExpectedCommit
        if ($ExpectedCommit -and $manifest.sourceCommit -ne $ExpectedCommit) {
            throw 'Prepared commit changed during build. Installation stopped.'
        }
        $dependencyResult = & $assertDependencies $manifest.ref $manifest.sourceCommit
        $manifest.dependencies = @($dependencyResult.checks)
        $manifest.allowMissingDependencies = $dependencyResult.overridden
        if ($Maintenance) { Confirm-NrfwMaintenance $manifest $state }
    }
    Assert-NrfwGameStopped $game
    $batchLock = if ($approval) { Lock-NrfwApprovedBatch $approval $manifest $state }
    try {
        Assert-NrfwGameStopped $game
        if ($approval) { Write-Host 'QUEUE: 备份并安装所选版本' }
        Invoke-NrfwReplacement $game $Line $lines[$Line].backupRoot $LinesConfig $Session $state $manifest $overwrote $Rollback $restoreFiles $lines -AllowNoModePlugin:$AllowNoModePlugin -ReseedNewRoot:$ReseedNewRoot
        if ($approval) {
            try { Complete-NrfwBatch $approval }
            catch { Write-Warning "已安装，队列未清理，请核对后撤回对应申请。$($_.Exception.Message)" }
        }
    } finally { if ($batchLock) { $batchLock.Dispose() } }
    # T-075: build the report from one state read while the install lock is still held.
    $installed = Read-NrfwState $game
    $installReport = try { @(Format-NrfwInstallReport $installed $Line -Dependencies @($installed.current.dependencies)) }
    catch { @("The install finished, but the install report could not be built: $($_.Exception.Message). Run ./tools/nrfw-status.ps1 -Report.") }
} finally { $lock.Dispose() }
# T-075: fixed install report on the host (the pipeline still returns only the backup directory).
$installReport | ForEach-Object { Write-Host $_ }
