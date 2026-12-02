# Build all 21 plugins (3 core + mode + 16 overlays + Hub), run the pure-managed suites and the mode DLL PE check,
# 18 PE metadata Hook Audits, and ExcavationIcfAudit (ICF RVA uniqueness + IL2CPP safety gate).
# No installation, no hash enforcement, no game launch.
[CmdletBinding()]
param([string]$Dotnet = '')
$ErrorActionPreference = 'Stop'
$base = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($Dotnet)) {
    $localDotnet = Join-Path $base '.dotnet/dotnet.exe'
    $Dotnet = if (Test-Path -LiteralPath $localDotnet -PathType Leaf) { $localDotnet } else { 'dotnet' }
}
$env:DOTNET_CLI_HOME = Join-Path $base '.dotnet-home'
$env:NUGET_PACKAGES = Join-Path $base '.nuget'
$env:TEMP = Join-Path $base '.tmp'
$env:TMP = $env:TEMP
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
foreach ($directory in @($env:DOTNET_CLI_HOME, $env:NUGET_PACKAGES, $env:TEMP)) {
    New-Item -ItemType Directory -Path $directory -Force | Out-Null
}

function RunSdk([string[]]$Arguments) {
    & $Dotnet @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Excavation verification failed: $($Arguments -join ' ')" }
}

$plugins = @(
    # 3 core plugins
    'src/CrucibleUnlock/CrucibleUnlock.csproj',
    'src/BowgunRepair/BowgunRepair.csproj',
    'src/Necromancy/Necromancy.csproj',
    'src/ExcavationMode/ExcavationMode.csproj',
    # 16 independent excavation overlays
    'src/ThirdPerson/ThirdPerson.csproj',
    'src/WorldExtras/WorldExtras.csproj',
    'src/Stealth/Stealth.csproj',
    'src/Arsenal/Arsenal.csproj',
    'src/Weapons/Weapons.csproj',
    'src/Survival/Survival.csproj',
    'src/Farming/Farming.csproj',
    'src/PvpArena/PvpArena.csproj',
    'src/Allies/Allies.csproj',
    'src/BossRematch/BossRematch.csproj',
    'src/SandboxTools/SandboxTools.csproj',
    'src/TownEconomy/TownEconomy.csproj',
    'src/Classes/Classes.csproj',
    'src/Exotics/Exotics.csproj',
    'src/WorldEvents/WorldEvents.csproj',
    'src/BountiesWillem/BountiesWillem.csproj',
    # Unified Hub & Archaeology Codex
    'src/ExcavationHub/ExcavationHub.csproj'
)

$modeTests = 'tests/ExcavationModeTests/ExcavationModeTests.csproj'
$tests = @(
    'tests/ShopDeliveryRuntimeTests/ShopDeliveryRuntimeTests.csproj',
    $modeTests,
    'tests/NecromancyBossRuneTests/NecromancyBossRuneTests.csproj',
    'tests/EnemyRestorationRuntimeTests/EnemyRestorationRuntimeTests.csproj',
    'tests/ThirdTrialEntryTests/ThirdTrialEntryTests.csproj',
    'tests/ThirdTrialSpawningTests/ThirdTrialSpawningTests.csproj',
    'tests/ThirdTrialRuntimeTests/ThirdTrialRuntimeTests.csproj',
    'tests/CrucibleRuntimeRegressionTests/CrucibleRuntimeRegressionTests.csproj',
    'tests/NecromancyTests/NecromancyTests.csproj',
    'tests/NecromancyRuntimeTests/NecromancyRuntimeTests.csproj',
    'tests/ProcessLifetimeTests/ProcessLifetimeTests.csproj',
    'tests/EnemyRestorationVoiceRepairTests/EnemyRestorationVoiceRepairTests.csproj',
    'tests/ThirdTrialHudRepairTests/ThirdTrialHudRepairTests.csproj',
    'tests/ThirdPersonTests/ThirdPersonTests.csproj',
    'tests/ThirdPersonRuntimeTests/ThirdPersonRuntimeTests.csproj',
    'tests/WorldExtrasTests/WorldExtrasTests.csproj',
    'tests/WorldExtrasRuntimeTests/WorldExtrasRuntimeTests.csproj',
    'tests/StealthTests/StealthTests.csproj',
    'tests/StealthRuntimeTests/StealthRuntimeTests.csproj',
    'tests/ArsenalTests/ArsenalTests.csproj',
    'tests/ArsenalRuntimeHarnessTests/ArsenalRuntimeHarnessTests.csproj',
    'tests/WeaponsTests/WeaponsTests.csproj',
    'tests/CrucibleExpansionTests/CrucibleExpansionTests.csproj',
    'tests/SurvivalTests/SurvivalTests.csproj',
    'tests/SurvivalRuntimeTests/SurvivalRuntimeTests.csproj',
    'tests/FarmingTests/FarmingTests.csproj',
    'tests/FarmingRuntimeTests/FarmingRuntimeTests.csproj',
    'tests/PvpArenaTests/PvpArenaTests.csproj',
    'tests/PvpArenaRuntimeTests/PvpArenaRuntimeTests.csproj',
    'tests/AlliesTests/AlliesTests.csproj',
    'tests/AlliesRuntimeTests/AlliesRuntimeTests.csproj',
    'tests/BossRematchTests/BossRematchTests.csproj',
    'tests/T094RuntimeTests/T094RuntimeTests.csproj',
    'tests/SandboxToolsTests/SandboxToolsTests.csproj',
    'tests/TownEconomyTests/TownEconomyTests.csproj',
    'tests/ClassesTests/ClassesTests.csproj',
    'tests/ClassesRuntimeTests/ClassesRuntimeTests.csproj',
    'tests/ExoticsTests/ExoticsTests.csproj',
    'tests/WorldEventsTests/WorldEventsTests.csproj',
    'tests/WorldEventsRuntimeTests/WorldEventsRuntimeTests.csproj',
    'tests/BountiesWillemTests/BountiesWillemTests.csproj',
    'tests/BountiesWillemRuntimeTests/BountiesWillemRuntimeTests.csproj',
    'tests/ExcavationHubRuntimeTests/ExcavationHubRuntimeTests.csproj',
    'tests/ExcavationHubTests/ExcavationHubTests.csproj'
)

$audits = @(
    @{ Tool = 'tools/ThirdPersonHookAudit/ThirdPersonHookAudit.csproj';             Dll = 'src/ThirdPerson/bin/Release/NRFWThirdPerson.dll' },
    @{ Tool = 'tools/WorldExtrasHookAudit/WorldExtrasHookAudit.csproj';             Dll = 'src/WorldExtras/bin/Release/NRFWWorldExtras.dll' },
    @{ Tool = 'tools/StealthHookAudit/StealthHookAudit.csproj';                     Dll = 'src/Stealth/bin/Release/NRFWStealth.dll' },
    @{ Tool = 'tools/ArsenalHookAudit/ArsenalHookAudit.csproj';                     Dll = 'src/Arsenal/bin/Release/NRFWArsenal.dll' },
    @{ Tool = 'tools/WeaponsHookAudit/WeaponsHookAudit.csproj';                     Dll = 'src/Weapons/bin/Release/NRFWWeapons.dll' },
    @{ Tool = 'tools/CrucibleExpansionHookAudit/CrucibleExpansionHookAudit.csproj'; Dll = 'src/CrucibleUnlock/bin/Release/CrucibleUnlock.dll' },
    @{ Tool = 'tools/SurvivalHookAudit/SurvivalHookAudit.csproj';                   Dll = 'src/Survival/bin/Release/NRFWSurvival.dll' },
    @{ Tool = 'tools/FarmingHookAudit/FarmingHookAudit.csproj';                     Dll = 'src/Farming/bin/Release/NRFWFarming.dll' },
    @{ Tool = 'tools/PvpArenaHookAudit/PvpArenaHookAudit.csproj';                   Dll = 'src/PvpArena/bin/Release/NRFWPvpArena.dll' },
    @{ Tool = 'tools/AlliesHookAudit/AlliesHookAudit.csproj';                       Dll = 'src/Allies/bin/Release/NRFWAllies.dll' },
    @{ Tool = 'tools/BossRematchHookAudit/BossRematchHookAudit.csproj';             Dll = 'src/BossRematch/bin/Release/NRFWBossRematch.dll' },
    @{ Tool = 'tools/SandboxToolsHookAudit/SandboxToolsHookAudit.csproj';           Dll = 'src/SandboxTools/bin/Release/NRFWSandboxTools.dll' },
    @{ Tool = 'tools/TownEconomyHookAudit/TownEconomyHookAudit.csproj';             Dll = 'src/TownEconomy/bin/Release/NRFWTownEconomy.dll' },
    @{ Tool = 'tools/ClassesHookAudit/ClassesHookAudit.csproj';                     Dll = 'src/Classes/bin/Release/NRFWClasses.dll' },
    @{ Tool = 'tools/ExoticsHookAudit/ExoticsHookAudit.csproj';                     Dll = 'src/Exotics/bin/Release/NRFWExotics.dll' },
    @{ Tool = 'tools/WorldEventsHookAudit/WorldEventsHookAudit.csproj';             Dll = 'src/WorldEvents/bin/Release/NRFWWorldEvents.dll' },
    @{ Tool = 'tools/BountiesWillemHookAudit/BountiesWillemHookAudit.csproj';       Dll = 'src/BountiesWillem/bin/Release/NRFWBountiesWillem.dll' },
    @{ Tool = 'tools/ExcavationHubHookAudit/ExcavationHubHookAudit.csproj';         Dll = 'src/ExcavationHub/bin/Release/NRFWExcavationHub.dll' }
)

$allPluginDlls = @(
    'src/CrucibleUnlock/bin/Release/CrucibleUnlock.dll',
    'src/BowgunRepair/bin/Release/NRFWBowgunAudioSync.dll',
    'src/Necromancy/bin/Release/NRFWNecromancy.dll',
    'src/ExcavationMode/bin/Release/NRFWExcavationMode.dll',
    'src/ThirdPerson/bin/Release/NRFWThirdPerson.dll',
    'src/WorldExtras/bin/Release/NRFWWorldExtras.dll',
    'src/Stealth/bin/Release/NRFWStealth.dll',
    'src/Arsenal/bin/Release/NRFWArsenal.dll',
    'src/Weapons/bin/Release/NRFWWeapons.dll',
    'src/Survival/bin/Release/NRFWSurvival.dll',
    'src/Farming/bin/Release/NRFWFarming.dll',
    'src/PvpArena/bin/Release/NRFWPvpArena.dll',
    'src/Allies/bin/Release/NRFWAllies.dll',
    'src/BossRematch/bin/Release/NRFWBossRematch.dll',
    'src/SandboxTools/bin/Release/NRFWSandboxTools.dll',
    'src/TownEconomy/bin/Release/NRFWTownEconomy.dll',
    'src/Classes/bin/Release/NRFWClasses.dll',
    'src/Exotics/bin/Release/NRFWExotics.dll',
    'src/WorldEvents/bin/Release/NRFWWorldEvents.dll',
    'src/BountiesWillem/bin/Release/NRFWBountiesWillem.dll',
    'src/ExcavationHub/bin/Release/NRFWExcavationHub.dll'
)

Write-Host "=== [1/4] Building all $($plugins.Count) plugins (Release) ==="
foreach ($proj in $plugins) {
    RunSdk @('build', (Join-Path $base $proj), '-c', 'Release', '-v', 'minimal')
}

Write-Host "=== [2/4] Running all $($tests.Count) excavation pure-managed test suites ==="
foreach ($testProj in $tests) {
    Write-Host "--- $testProj ---"
    $testArgs = @('run', '--project', (Join-Path $base $testProj), '-c', 'Release')
    if ($testProj -eq $modeTests) {
        $testArgs += @('--', (Join-Path $base 'src/ExcavationMode/bin/Release/NRFWExcavationMode.dll'))
    }
    RunSdk $testArgs
}

$generatedDir = Join-Path $base 'vendor/generated'
Write-Host "=== [3/4] Running all $($audits.Count) excavation PE metadata Hook Audits ==="
foreach ($entry in $audits) {
    Write-Host "--- $($entry.Tool) ---"
    RunSdk @('run', '--project', (Join-Path $base $entry.Tool), '-c', 'Release', '--', $generatedDir, (Join-Path $base $entry.Dll))
}

Write-Host "=== [4/4] Running ExcavationIcfAudit (ICF RVA uniqueness + IL2CPP safety gate) across all $($allPluginDlls.Count) plugins ==="
# Pass an explicit offline DB path so the standalone tool never probes a Steam install.
$methodDb = if ([string]::IsNullOrWhiteSpace($env:NRFW_METHOD_DB)) { Join-Path $generatedDir 'MethodAddressToToken.db' } else { $env:NRFW_METHOD_DB }
$icfArgs = @('run', '--project', (Join-Path $base 'tools/ExcavationIcfAudit/ExcavationIcfAudit.csproj'), '-c', 'Release', '--', $generatedDir, '--db', $methodDb)
foreach ($relDll in $allPluginDlls) {
    $icfArgs += (Join-Path $base $relDll)
}
RunSdk $icfArgs

"PASS: $($plugins.Count) plugin builds (3 core + mode + 16 overlays + Hub), $($tests.Count) excavation pure-managed test suites, mode DLL PE metadata check, $($audits.Count) PE hook audits, and ExcavationIcfAudit across all $($allPluginDlls.Count) plugins (no hash enforcement, no game launch)."
