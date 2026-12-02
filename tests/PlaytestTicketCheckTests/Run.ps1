$ErrorActionPreference = 'Stop'
$repo = Join-Path (Split-Path (Split-Path $PSScriptRoot)) '.tmp'
$fixture = Join-Path $repo ('playtest-ticket-check-' + [guid]::NewGuid())
New-Item -ItemType Directory -Path $fixture -Force | Out-Null
Push-Location $fixture
try {
    function RunFixtureGit([string[]]$Arguments) {
        $ErrorActionPreference = 'Continue'
        $output = & git @Arguments 2>&1
        if ($LASTEXITCODE -ne 0) { throw "Fixture git failed: $($Arguments -join ' ')`n$output" }
        $output | Where-Object { $_ -is [string] }
    }
    function Check([string]$Name, [string[]]$Lines, [string[]]$Expected) {
        $logPath = Join-Path $fixture "$Name.log"
        Set-Content -LiteralPath $logPath -Value $Lines -Encoding UTF8
        $report = & ./tools/playtest-ticket-check.ps1 -Offline -Ref excavation -Log $logPath | Out-String
        foreach ($pattern in $Expected) {
            if ($report -notmatch $pattern -or $report -match '(?m)^\s*T-\s') {
                throw "FAIL: $Name (expected $pattern)`n$report"
            }
        }
        Write-Output "PASS: $Name"
    }
    RunFixtureGit @('init', '-q', '-b', 'main')
    RunFixtureGit @('config', 'user.name', 'Fixture')
    RunFixtureGit @('config', 'user.email', 'fixture')
    RunFixtureGit @('config', 'commit.gpgsign', 'false')
    RunFixtureGit @('config', 'core.autocrlf', 'false')
    New-Item -ItemType Directory -Path 'tools', 'src/TestMod', 'src/LegacyMod', 'src/Unrelated', 'src/Shared', 'docs/tickets' | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../../tools/playtest-ticket-check.ps1'), (Join-Path $PSScriptRoot '../../tools/NrfwGameplay.ps1') -Destination 'tools'
    Set-Content 'src/TestMod/TestMod.cs' '[assembly: MelonInfo(typeof(TestMod.Entry), TestMod.Identity.PluginName, "1.0.0", "NRFW research")]'
    Set-Content 'src/TestMod/Identity.cs' 'internal static class Identity { internal const string PluginName = "Test Mod"; }'
    Set-Content 'src/LegacyMod/LegacyMod.cs' '[assembly: MelonInfo(typeof(LegacyMod.Entry), "Legacy Mod", "1.0.0", "NRFW research")]'
    Set-Content 'src/Unrelated/Unrelated.cs' '[assembly: MelonInfo(typeof(Unrelated.Entry), "Unrelated", "1.0.0", "NRFW research")]'
    foreach ($mod in 'TestMod', 'LegacyMod') {
        Set-Content "src/$mod/$mod.csproj" '<Project><PropertyGroup><Version>1.0.0</Version></PropertyGroup><ItemGroup><Compile Include="../Shared/BuildInfo.cs" /></ItemGroup></Project>'
    }
    Set-Content 'src/Shared/BuildInfo.cs' '// Fixture shared code'
    Set-Content 'docs/tickets/BOARD.md' '# Fixture main board' -Encoding UTF8
    RunFixtureGit @('add', 'src', 'docs/tickets/BOARD.md')
    RunFixtureGit @('commit', '-qm', 'Fixture baseline')
    $before = RunFixtureGit @('rev-parse', '--short', 'HEAD')
    RunFixtureGit @('branch', 'excavation')
    RunFixtureGit @('checkout', '-qb', 'x/T-123-fixture')
    Add-Content 'src/TestMod/TestMod.cs' '// Fixture ticket change'
    Add-Content 'src/LegacyMod/LegacyMod.cs' '// Fixture ticket change'
    RunFixtureGit @('commit', '-qam', 'Fixture ticket')
    $tip = RunFixtureGit @('rev-parse', '--short', 'HEAD')
    RunFixtureGit @('checkout', '-q', 'excavation')
    RunFixtureGit @('merge', '--no-ff', '-qm', 'Merge T-123: fixture ticket', 'x/T-123-fixture')
    $merged = RunFixtureGit @('rev-parse', '--short', 'HEAD')
    Add-Content 'src/Shared/BuildInfo.cs' '// Fixture shared-only change'
    RunFixtureGit @('commit', '-qam', 'Fixture shared-only ticket')
    $shared = RunFixtureGit @('rev-parse', '--short', 'HEAD')
    Set-Content 'docs/tickets/BOARD.md' @(
        ('| [T-123](T-123.md) | 待试玩验证 | `{0}` |' -f $merged),
        ('| [T-124](T-124.md) | 待试玩验证 | `{0}` |' -f $shared)
    ) -Encoding UTF8
    RunFixtureGit @('commit', '-qam', 'Fixture excavation board')
    RunFixtureGit @('checkout', '-q', 'main')

    $load = @('[00:00:01.000] Test Mod v1.0.0-t123.1', '[00:00:01.001] by NRFW research',
              '[00:00:01.002] Legacy Mod v1.0.0-t123.1', '[00:00:01.003] by NRFW research')
    $play = '[00:00:05.000] [Bowgun_Audio_Sync] [bowgun-repair] utc=2026-12-02T00:00:05.0000000Z HERO entity=1'
    $banner = '[00:00:02.000] [Test_Mod] [nrfw-build] plugin=Test Mod version=1.0.0-t123.1 line=excavation branch=excavation commit={0} dirty=false built=2026-12-02T00:00:00.0000000Z'
    $legacyBanner = $banner.Replace('Test_Mod', 'Legacy_Mod').Replace('Test Mod', 'Legacy Mod')
    Check 'offline-ticket-id-and-legacy-version' ($load + $play) 'T-123 \[INCLUDED\] docs/tickets/T-123.md'
    Check 'legacy-baseline-on-selected-ref' (($load -replace '-t123\.1', '') + $play) @('T-123 \[INCLUDED\]', 'Test Mod: merged on excavation within baseline')
    Check 'mixed-banner-and-legacy-version' ($load + ($banner -f $merged) + $play) @('T-123 \[INCLUDED\]', 'Legacy Mod: version .* names T-123', "Test Mod: commit $merged contains")
    Check 'ticket-branch-tip-includes-ticket' ($load + ($banner -f $tip) + $play) @('T-123 \[INCLUDED\]', "Test Mod: commit $tip contains the ticket branch tip")
    Check 'earlier-build-overrides-version-suffix' ($load + ($banner -f $before) + ($legacyBanner -f $before) + $play) @('T-123\s+\S+\s+NOT-INCLUDED', '构建早于工单最终合入的那一轮')
    Check 'missing-local-commit-is-unknown' ($load + ($banner -f ('a' * 40)) + $play) @('T-123 \[UNKNOWN\]', '本地仓库没有该提交')
    Check 'shared-only-ticket-maps-to-linking-plugins' ($load + ($banner -f $shared) + ($legacyBanner -f $shared) + $play) @('T-124 \[INCLUDED\]', "Legacy Mod: commit $shared contains", "Test Mod: commit $shared contains")
    Check 'crucible-gameplay' ($load + '[00:00:05.000] [Crucible_Unlock] [runtime-unlock] matched reads: quest=1 condition=0 inverted=1') 'T-123 \[INCLUDED\]'
    Check 'necromancy-gameplay' ($load + '[00:00:05.000] [necromancy] 00:00:05.000 hook FIRST HIT RaisedMinionSystem.Update') 'T-123 \[INCLUDED\]'
    Check 'startup-only-is-not-playtest' ($load + ($banner -f $merged) + '[00:00:03.000] [Bowgun_Audio_Sync] [bowgun-repair] utc=2026-12-02T00:00:03.0000000Z INSTALLED version=1.0.0') '未进入游戏，不能验证'
    Check 'literal,path' ($load + $play) @('=== Log: literal,path\.log', 'T-123 \[INCLUDED\]')
    $logs = @((Join-Path $fixture 'literal,path.log'), (Join-Path $fixture 'startup-only-is-not-playtest.log'))
    $report = & ./tools/playtest-ticket-check.ps1 -Offline -Ref excavation -Log $logs | Out-String
    if ($report -notmatch '=== Log: literal,path\.log' -or $report -notmatch '=== Log: startup-only-is-not-playtest\.log') {
        throw "FAIL: array of literal log paths`n$report"
    }
    Write-Output 'PASS: array of literal log paths'
} finally {
    Pop-Location
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
