#Requires -Version 7.0
# Build local plugins and run managed policy/PE-metadata checks. No installation, hash enforcement, or game launch.
[CmdletBinding()]
param([string]$Dotnet, [switch]$Serial)
$ErrorActionPreference = 'Stop'
$base = $PSScriptRoot
. (Join-Path $base 'tools/NrfwEnv.ps1')
. (Join-Path $base 'tools/NrfwVerify.ps1')
function RunSdk([string[]]$Arguments) {
    if (!$Serial) { Add-NrfwSdkStep $steps $Arguments; return }
    & $Dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Offline verification failed: $($Arguments -join ' ')" }
}
$saved = Save-NrfwEnvironment
try {
    $Dotnet = Set-NrfwBuildEnvironment -Root $base -Dotnet $Dotnet -IsolateDotnetHome
    Assert-NrfwBoardUnchanged $base
    $hasGit = [bool](Get-Command git -CommandType Application -ErrorAction SilentlyContinue)
    $scripts = if ($hasGit) {
        'NrfwQueue.Tests.ps1','NrfwTree.Tests.ps1','NrfwInstall.Tests.ps1','PlaytestTicketCheckTests/Run.ps1',
        'WorkflowGate.Tests.ps1','NrfwWorkflowTools.Tests.ps1','NrfwPlaytestScan.Tests.ps1','NrfwTicketSnapshot.Tests.ps1'
    } else { Write-Warning 'Eight regression suites require Git fixtures. Running the remaining checks.' }
    $scripts = @($scripts | Where-Object { $_ }) + @('NrfwReportDir.Tests.ps1','NrfwKnowledgeBase.Tests.ps1','NewTicket.Tests.ps1','TicketStatus.Tests.ps1')
    $scripts = @($scripts | ForEach-Object { Join-Path $base "tests/$_" })
    if ($Serial) {
        foreach ($file in $scripts) {
            if ($file -like '*WorkflowGate.Tests.ps1') { & $file -Dotnet $Dotnet } else { & $file }
        }
    } else {
        . "$base/tools/verification/Batch.ps1"
        $steps = [Collections.Generic.List[object]]::new()
    }
    RunSdk @('build',(Join-Path $base 'tools/MetaQuery/MetaQuery.csproj'),'-c','Release','-v','minimal')
    RunSdk @('build',(Join-Path $base 'src/CrucibleUnlock/CrucibleUnlock.csproj'),'-c','Release','-v','minimal')
    RunSdk @('build',(Join-Path $base 'src/BowgunRepair/BowgunRepair.csproj'),'-c','Release','-v','minimal')
    RunSdk @('build',(Join-Path $base 'src/Necromancy/Necromancy.csproj'),'-c','Release','-v','minimal')
    RunSdk @('build',(Join-Path $base 'src/Spectre/Spectre.csproj'),'-c','Release','-v','minimal')
    RunSdk @('build',(Join-Path $base 'src/Arsenal/Arsenal.csproj'),'-c','Release','-v','minimal')
    RunSdk @('build',(Join-Path $base 'src/TieShanKao/TieShanKao.csproj'),'-c','Release','-v','minimal')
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
    $echoProject = Join-Path $base 'src/EchoCombo/EchoCombo.csproj'
    RunSdk @('build',$echoProject,'-c','Release','-v','minimal')
    RunSdk @('run','--project',(Join-Path $base 'tests/EchoComboTests/EchoComboTests.csproj'),'-c','Release')
    $echo = Join-Path $base 'src/EchoCombo/bin/Release/NRFWEchoCombo.dll'
    $echoVersion = ([xml](Get-Content -LiteralPath $echoProject -Raw)).Project.PropertyGroup.Version
    $core = Join-Path $base 'src/CrucibleUnlock/bin/Release/CrucibleUnlock.dll'
    $audio = Join-Path $base 'src/BowgunRepair/bin/Release/NRFWBowgunAudioSync.dll'
    $necromancy = Join-Path $base 'src/Necromancy/bin/Release/NRFWNecromancy.dll'
    $spectre = Join-Path $base 'src/Spectre/bin/Release/NRFWSpectre.dll'
    $arsenalProject = Join-Path $base 'src/Arsenal/Arsenal.csproj'
    $arsenal = Join-Path $base 'src/Arsenal/bin/Release/NRFWArsenal.dll'
    $arsenalVersion = ([xml](Get-Content -LiteralPath $arsenalProject -Raw)).Project.PropertyGroup.Version
    $tieShanKao = Join-Path $base 'src/TieShanKao/bin/Release/TieShanKao.dll'
    $darakDualBoss = Join-Path $base 'src/DarakDualBoss/bin/Release/NRFWDarakDualBoss.dll'
    $darakDualBossVersion = ([xml](Get-Content -LiteralPath $darakDualBossProject -Raw)).Project.PropertyGroup.Version
    $peArgs = @($core,$necromancy,$audio,$spectre,$arsenal,$echo,$tieShanKao,$darakDualBoss)
    if (!$hasGit) { $peArgs = @('--no-git') + $peArgs }
    RunSdk (@('run','--project',(Join-Path $base 'tests/NrfwBuildInfoTests/NrfwBuildInfoTests.csproj'),'-c','Release','--') + $peArgs)

    RunSdk @('run','--project',(Join-Path $base 'tools/BowgunHookAudit/BowgunHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$core)
    RunSdk @('run','--project',(Join-Path $base 'tools/BowgunInputMetadataGate/BowgunInputMetadataGate.csproj'),'-c','Release','--',$core,$audio)
    RunSdk @('run','--project',(Join-Path $base 'tools/NecromancyHookAudit/NecromancyHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$necromancy)
    RunSdk @('run','--project',(Join-Path $base 'tools/EchoComboHookAudit/EchoComboHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$echo,$echoVersion)
    RunSdk @('run','--project',(Join-Path $base 'tools/SpectreHookAudit/SpectreHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$spectre)
    RunSdk @('run','--project',(Join-Path $base 'tools/ArsenalHookAudit/ArsenalHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$arsenal,$arsenalVersion)
    RunSdk @('run','--project',(Join-Path $base 'tools/TieShanKaoHookAudit/TieShanKaoHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$tieShanKao)
    RunSdk @('run','--project',(Join-Path $base 'tools/DarakDualBossHookAudit/DarakDualBossHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$darakDualBoss,$darakDualBossVersion)
    if (!$Serial) { Invoke-NrfwBatch $steps $Dotnet $scripts }
    if ($hasGit) { 'PASS: 8 plugin builds, 1 tool build, 16 managed test suites (including build metadata), 12 PowerShell regression suites, and 8 hook/IL metadata audits (no hash enforcement).' }
    else { Write-Warning 'Partial verification: builds, managed tests, PE audits and 4 PowerShell suites passed. Rerun with Git for the full gate.' }
} finally { Restore-NrfwEnvironment $saved }
