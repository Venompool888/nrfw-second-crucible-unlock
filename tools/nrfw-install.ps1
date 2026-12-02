#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Install')][ValidateSet('public', 'excavation')][string]$Line,
    [Parameter(ParameterSetName = 'Install')][string]$Source,
    [Parameter(ParameterSetName = 'Install')][string]$ArtifactsDir,
    [Parameter(ParameterSetName = 'Install')][switch]$AllowDirty,
    [Parameter(ParameterSetName = 'Install')][switch]$AllowNoModePlugin,
    [Parameter(ParameterSetName = 'Install')][switch]$ReseedNewRoot,
    [Parameter(Mandatory, ParameterSetName = 'Rollback')][string]$Rollback,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][ValidatePattern('\S')][string]$Session,
    [switch]$Force,
    [string]$LinesConfig
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NrfwInstall.Common.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Transaction.ps1')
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
    if (-not $Rollback) { $manifest = Get-NrfwManifest $Line $Source $ArtifactsDir -AllowDirty:$AllowDirty }
    Assert-NrfwGameStopped $game
    Invoke-NrfwReplacement $game $Line $lines[$Line].backupRoot $LinesConfig $Session $state $manifest $overwrote $Rollback $restoreFiles $lines -AllowNoModePlugin:$AllowNoModePlugin -ReseedNewRoot:$ReseedNewRoot
} finally { $lock.Dispose() }
