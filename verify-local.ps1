#Requires -Version 7.0
# Build local plugins and run managed policy/PE-metadata checks. No installation, hash enforcement, or game launch.
[CmdletBinding()]
param([string]$Dotnet)
$ErrorActionPreference = 'Stop'
$base = $PSScriptRoot
. (Join-Path $base 'tools/NrfwEnv.ps1')
. (Join-Path $base 'tools/NrfwVerify.ps1')
function RunSdk([string[]]$Arguments) {
    & $Dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Offline verification failed: $($Arguments -join ' ')" }
}
$saved = Save-NrfwEnvironment
try {
    $Dotnet = Set-NrfwBuildEnvironment -Root $base -Dotnet $Dotnet -IsolateDotnetHome
    Assert-NrfwBoardUnchanged $base
    & (Join-Path $base 'tests/NrfwReportDir.Tests.ps1')
    $hasGit = [bool](Get-Command git -CommandType Application -ErrorAction SilentlyContinue)
    if ($hasGit) {
        & (Join-Path $base 'tests/WorkflowGate.Tests.ps1') -Dotnet $Dotnet
        & (Join-Path $base 'tests/NrfwInstall.Tests.ps1')
        & (Join-Path $base 'tests/NrfwQueue.Tests.ps1')
        & (Join-Path $base 'tests/NrfwPlaytestScan.Tests.ps1')
        & (Join-Path $base 'tests/NrfwTree.Tests.ps1')
        & (Join-Path $base 'tests/NrfwTicketSnapshot.Tests.ps1')
        & (Join-Path $base 'tests/NrfwWorkflowTools.Tests.ps1')
    } else { Write-Warning 'Eight regression suites require Git fixtures; running the remaining checks.' }
    & (Join-Path $base 'tests/NewTicket.Tests.ps1')
    & (Join-Path $base 'tests/TicketStatus.Tests.ps1')
    RunSdk @('build',(Join-Path $base 'tools/MetaQuery/MetaQuery.csproj'),'-c','Release','-v','minimal')
    $coreProject = Join-Path $base 'src/CrucibleUnlock/CrucibleUnlock.csproj'
    RunSdk @('build',$coreProject,'-c','Release','-v','minimal')
    $darakDualBossProject = Join-Path $base 'src/DarakDualBoss/DarakDualBoss.csproj'
    RunSdk @('build',$darakDualBossProject,'-c','Release','-v','minimal')
    RunSdk @('run','--project',(Join-Path $base 'tests/RuntimePolicyTests/RuntimePolicyTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/FourthKeepersCombatTests/FourthKeepersCombatTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/BowgunRepairTests/BowgunRepairTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/PlayerConfigurationTests/PlayerConfigurationTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/NecromancyReactionTests/NecromancyReactionTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/NecromancyBossRuneTests/NecromancyBossRuneTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/NecromancyLookTests/NecromancyLookTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/NecromancyProfileTests/NecromancyProfileTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/SpectreTests/SpectreTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/ArsenalRuntimeHarnessTests/ArsenalRuntimeHarnessTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/ArsenalTests/ArsenalTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/TieShanKaoTests/TieShanKaoTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/TieShanKaoRigTests/TieShanKaoRigTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/DarakDualBossTests/DarakDualBossTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/EchoComboTests/EchoComboTests.csproj'),'-c','Release')
    $core = Join-Path $base 'src/CrucibleUnlock/bin/Release/CrucibleUnlock.dll'
    $coreVersion = @(([xml](Get-Content -LiteralPath $coreProject -Raw)).Project.PropertyGroup.Version | Where-Object { $_ })[0]
    $darakDualBoss = Join-Path $base 'src/DarakDualBoss/bin/Release/NRFWDarakDualBoss.dll'
    $darakDualBossVersion = ([xml](Get-Content -LiteralPath $darakDualBossProject -Raw)).Project.PropertyGroup.Version
    $peArgs = @($core,$darakDualBoss)
    if (!$hasGit) { $peArgs = @('--no-git') + $peArgs }
    RunSdk (@('run','--project',(Join-Path $base 'tests/NrfwBuildInfoTests/NrfwBuildInfoTests.csproj'),'-c','Release','--') + $peArgs)
    if ($hasGit) { & (Join-Path $base 'tests/PlaytestTicketCheckTests/Run.ps1') }
    RunSdk @('run','--project',(Join-Path $base 'tools/BowgunHookAudit/BowgunHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$core)
    RunSdk @('run','--project',(Join-Path $base 'tools/BowgunInputMetadataGate/BowgunInputMetadataGate.csproj'),'-c','Release','--',$core,$core)
    RunSdk @('run','--project',(Join-Path $base 'tools/NecromancyHookAudit/NecromancyHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$core)
    RunSdk @('run','--project',(Join-Path $base 'tools/EchoComboHookAudit/EchoComboHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$core,$coreVersion)
    RunSdk @('run','--project',(Join-Path $base 'tools/SpectreHookAudit/SpectreHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$core)
    RunSdk @('run','--project',(Join-Path $base 'tools/ArsenalHookAudit/ArsenalHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$core,$coreVersion)
    RunSdk @('run','--project',(Join-Path $base 'tools/TieShanKaoHookAudit/TieShanKaoHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$core)
    RunSdk @('run','--project',(Join-Path $base 'tools/DarakDualBossHookAudit/DarakDualBossHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$darakDualBoss,$darakDualBossVersion)
    if ($hasGit) { 'PASS: 2 plugin builds, 1 tool build, 16 managed test suites (including build metadata), 10 PowerShell regression suites, and 8 hook/IL metadata audits (no hash enforcement).' }
    else { Write-Warning 'Partial verification: builds, managed tests, PE audits and 2 PowerShell suites passed. Rerun with Git for the full gate.' }
} finally { Restore-NrfwEnvironment $saved }
