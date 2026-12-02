#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'Install')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Install')][ValidateSet('public', 'excavation')][string]$Line,
    [Parameter(ParameterSetName = 'Install')][string]$Source,
    [Parameter(ParameterSetName = 'Install')][string]$ArtifactsDir,
    [Parameter(ParameterSetName = 'Install')][switch]$AllowDirty,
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
    if ($Line -eq 'public') { Assert-NrfwOriginal $game }
    Assert-NrfwGameStopped $game
    $state = Read-NrfwState $game
    Assert-NrfwLine $Line $state @()
    $overwrote = Assert-NrfwSlot $state $Session -Force:$Force
    if (-not $Rollback) { $manifest = Get-NrfwManifest $Line $Source $ArtifactsDir -AllowDirty:$AllowDirty }
    Assert-NrfwGameStopped $game
    Invoke-NrfwReplacement $game $Line $lines[$Line].backupRoot $LinesConfig $Session $state $manifest $overwrote $Rollback $restoreFiles
    if ($Line -eq 'excavation') {
        if ($manifest.dlls.file -contains 'NRFWExcavationMode.dll') { Write-Host 'Excavation-mode plugin is in the set; save isolation is not verified.' }
        else { Write-Warning '缺少挖掘模式插件：这份副本还在用公开线的存档。' }
    }
} finally { $lock.Dispose() }
