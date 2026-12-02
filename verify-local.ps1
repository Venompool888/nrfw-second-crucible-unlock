#Requires -Version 7.0
# Build local plugins and run managed policy/PE-metadata checks. No installation, hash enforcement, or game launch.
[CmdletBinding()]
param([string]$Dotnet = '')
$ErrorActionPreference = 'Stop'
$base = $PSScriptRoot
. (Join-Path $base 'tools/NrfwVerify.ps1')
$Dotnet = Resolve-NrfwVerifyTool $Dotnet "$base/.dotnet/dotnet.exe" dotnet
$env:DOTNET_CLI_HOME = Join-Path $base '.dotnet-home'
$env:NUGET_PACKAGES = Join-Path $base '.nuget'
$env:TEMP = Join-Path $base '.tmp'
$env:TMP = $env:TEMP
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
foreach ($directory in @($env:DOTNET_CLI_HOME,$env:NUGET_PACKAGES,$env:TEMP)) {
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
}
function RunSdk([string[]]$Arguments) {
    & $Dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Offline verification failed: $($Arguments -join ' ')" }
}
$originalPath = $env:PATH
try {
    Set-NrfwVerifyPath $Dotnet
    Assert-NrfwBoardUnchanged $base
    $hasGit = [bool](Get-Command git -CommandType Application -ErrorAction SilentlyContinue)
    if ($hasGit) {
        & (Join-Path $base 'tests/WorkflowGate.Tests.ps1') -Dotnet $Dotnet
        & (Join-Path $base 'tests/NrfwInstall.Tests.ps1')
        & (Join-Path $base 'tests/NrfwPlaytestScan.Tests.ps1')
        & (Join-Path $base 'tests/NrfwTree.Tests.ps1')
        & (Join-Path $base 'tests/NrfwTicketSnapshot.Tests.ps1')
    } else { Write-Warning 'Six regression suites require Git fixtures; running the remaining checks.' }
    & (Join-Path $base 'tests/NewTicket.Tests.ps1')
    & (Join-Path $base 'tests/TicketStatus.Tests.ps1')
    RunSdk @('build',(Join-Path $base 'src/CrucibleUnlock/CrucibleUnlock.csproj'),'-c','Release','-v','minimal')
    RunSdk @('build',(Join-Path $base 'src/BowgunRepair/BowgunRepair.csproj'),'-c','Release','-v','minimal')
    RunSdk @('build',(Join-Path $base 'src/Necromancy/Necromancy.csproj'),'-c','Release','-v','minimal')
    RunSdk @('run','--project',(Join-Path $base 'tests/RuntimePolicyTests/RuntimePolicyTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/BowgunRepairTests/BowgunRepairTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/PlayerConfigurationTests/PlayerConfigurationTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/NecromancyReactionTests/NecromancyReactionTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/NecromancyBossRuneTests/NecromancyBossRuneTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/NecromancyLookTests/NecromancyLookTests.csproj'),'-c','Release')
    RunSdk @('run','--project',(Join-Path $base 'tests/NecromancyProfileTests/NecromancyProfileTests.csproj'),'-c','Release')
    $core = Join-Path $base 'src/CrucibleUnlock/bin/Release/CrucibleUnlock.dll'
    $audio = Join-Path $base 'src/BowgunRepair/bin/Release/NRFWBowgunAudioSync.dll'
    $necromancy = Join-Path $base 'src/Necromancy/bin/Release/NRFWNecromancy.dll'
    $peArgs = @($core,$necromancy,$audio)
    if (!$hasGit) { $peArgs = @('--no-git') + $peArgs }
    RunSdk (@('run','--project',(Join-Path $base 'tests/NrfwBuildInfoTests/NrfwBuildInfoTests.csproj'),'-c','Release','--') + $peArgs)
    if ($hasGit) { & (Join-Path $base 'tests/PlaytestTicketCheckTests/Run.ps1') }
    RunSdk @('run','--project',(Join-Path $base 'tools/BowgunHookAudit/BowgunHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$core)
    RunSdk @('run','--project',(Join-Path $base 'tools/BowgunInputMetadataGate/BowgunInputMetadataGate.csproj'),'-c','Release','--',$core,$audio)
    RunSdk @('run','--project',(Join-Path $base 'tools/NecromancyHookAudit/NecromancyHookAudit.csproj'),'-c','Release','--',(Join-Path $base 'vendor/generated'),$necromancy)
    if ($hasGit) { 'PASS: 3 plugin builds, 8 managed test suites (including build metadata), 8 PowerShell regression suites, and 3 hook/IL metadata audits (no hash enforcement).' }
    else { Write-Warning 'Partial verification: builds, managed tests, PE audits and 2 PowerShell suites passed. Rerun with Git for the full gate.' }
} finally { $env:PATH = $originalPath }
