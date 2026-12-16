$ErrorActionPreference = 'Stop'
$repo = Join-Path (Split-Path (Split-Path $PSScriptRoot)) '.tmp'
$fixture = Join-Path $repo ('playtest-ticket-check-' + [guid]::NewGuid())
$oldLocalAppData = $env:LOCALAPPDATA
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
        $report = & ./tools/playtest-ticket-check.ps1 -Offline -Ref excavation -SnapshotDirectory $snapDir -Log $logPath | Out-String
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
    $env:LOCALAPPDATA = Join-Path $fixture 'appdata'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../../tools/playtest-ticket-check.ps1'), (Join-Path $PSScriptRoot '../../tools/NrfwGameplay.ps1'), (Join-Path $PSScriptRoot '../../tools/NrfwTicketSnapshot.ps1'), (Join-Path $PSScriptRoot '../../tools/sync-ticket-snapshot.ps1') -Destination 'tools'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../../tools/ticket-snapshots') -Destination 'tools' -Recurse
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
    RunFixtureGit @('merge', '--no-ff', '-qm', "Merge branch 'x/T-123-fixture' into excavation", 'x/T-123-fixture')
    $merged = RunFixtureGit @('rev-parse', '--short', 'HEAD')
    Add-Content 'src/Shared/BuildInfo.cs' '// Fixture shared-only change'
    RunFixtureGit @('commit', '-qam', 'Fixture shared-only ticket')
    $shared = RunFixtureGit @('rev-parse', '--short', 'HEAD')
    Set-Content 'docs/tickets/BOARD.md' @(
        ('| [T-123](T-123.md) | 待试玩验证 | `{0}` |' -f $merged),
        ('| [T-1024](T-1024.md) | 待试玩验证 | `{0}` |' -f $shared)
    ) -Encoding UTF8
    RunFixtureGit @('commit', '-qam', 'Fixture excavation board')
    RunFixtureGit @('checkout', '-q', 'main')

    RunFixtureGit @('checkout', '-qb', 't/T-125-tooling')
    Set-Content 'src/Unrelated/PublicOnly.cs' '// public only'
    RunFixtureGit @('add', 'src/Unrelated/PublicOnly.cs')
    RunFixtureGit @('commit', '-qm', 'T-125: public only')
    RunFixtureGit @('checkout', '-q', 'main')
    RunFixtureGit @('merge', '--no-ff', '-qm', "Merge branch 't/T-125-tooling' into main", 't/T-125-tooling')
    $publicOnlyMerge = RunFixtureGit @('rev-parse', 'HEAD')

    $mergeFull = RunFixtureGit @('rev-parse', $merged)
    $sharedFull = RunFixtureGit @('rev-parse', $shared)
    $snapDir = Join-Path $fixture 'tools/ticket-snapshots'
    New-Item -ItemType Directory -Path $snapDir -Force | Out-Null
    $issues = @(
        @{ number=123; title='T-123 Fixture'; state='open'; pull_request=$null; labels=@(@{name='line:excavation'},@{name='待试玩验证'}) },
        @{ number=124; title='T-1024 Shared'; state='closed'; pull_request=$null; labels=@(@{name='line:excavation'},@{name='待试玩验证'}) },
        @{ number=104; title='T-068 Excavation mode'; state='open'; pull_request=$null; labels=@(@{name='line:excavation'},@{name='待试玩验证'}) },
        @{ number=125; title='T-125 Tooling'; state='open'; pull_request=$null; labels=@(@{name='line:tooling'},@{name='待试玩验证'}) }
    )
    $prs = @(
        @{ number=123; base=@{ref='excavation'}; head=@{ref='x/T-123-fixture'}; title='T-123 Fixture'; body='Refs #123'; merged_at='2026-12-02T00:00:00Z'; merge_commit_sha=$mergeFull },
        @{ number=124; base=@{ref='excavation'}; head=@{ref='x/T-1024-shared'}; title='T-1024 Shared'; body='Refs #124'; merged_at='2026-12-02T00:00:00Z'; merge_commit_sha=$sharedFull },
        @{ number=104; base=@{ref='main'}; head=@{ref='t/T-068-main'}; title='T-068 main delivery'; body='Refs #104'; merged_at='2026-12-02T00:00:00Z'; merge_commit_sha=$publicOnlyMerge }
    )
    . (Join-Path (Get-Location) 'tools/NrfwTicketSnapshot.ps1')
    foreach ($snapshot in (ConvertTo-NrfwTicketSnapshots -Issues $issues -PullRequests $prs)) {
        Set-Content -LiteralPath (Join-Path $snapDir ($snapshot.line + '.json')) -Value (ConvertTo-Json -InputObject $snapshot -Depth 8) -Encoding UTF8
    }
    Set-Content -LiteralPath (Join-Path $fixture 'issues.json') -Value (ConvertTo-Json -InputObject $issues -Depth 8) -Encoding UTF8
    Set-Content -LiteralPath (Join-Path $fixture 'pulls.json') -Value (ConvertTo-Json -InputObject $prs -Depth 8) -Encoding UTF8
    $global:nrfwFixtureGhFail = $false
    $global:nrfwFixtureGhRoot = $fixture
    function global:gh {
        param([string]$Command,[string]$Endpoint)
        if ($global:nrfwFixtureGhFail) { $global:LASTEXITCODE=1; return 'simulated GitHub unavailable' }
        $global:LASTEXITCODE=0
        if ($Endpoint -match '/pulls\?') { return [IO.File]::ReadAllText((Join-Path $global:nrfwFixtureGhRoot 'pulls.json')) }
        return [IO.File]::ReadAllText((Join-Path $global:nrfwFixtureGhRoot 'issues.json'))
    }

    $load = @('[00:00:01.000] Test Mod v1.0.0-t123.1', '[00:00:01.001] by NRFW research',
              '[00:00:01.002] Legacy Mod v1.0.0-t123.1', '[00:00:01.003] by NRFW research')
    $play = '[00:00:05.000] [Bowgun_Audio_Sync] [bowgun-repair] utc=2026-12-02T00:00:05.0000000Z HERO entity=1'
    $banner = '[00:00:02.000] [Test_Mod] [nrfw-build] plugin=Test Mod version=1.0.0-t123.1 line=excavation branch=excavation commit={0} dirty=false built=2026-12-02T00:00:00.0000000Z'
    $legacyBanner = $banner.Replace('Test_Mod', 'Legacy_Mod').Replace('Test Mod', 'Legacy Mod')
    foreach ($suffix in 't123.1','dev','combo.20261203-2') {
        Check "legacy-$suffix-without-commit" (($load -replace 't123\.1', $suffix) + $play) @('T-123 \[UNKNOWN\]', 'no build commit for non-release version')
    }
    Check 'legacy-baseline-on-selected-ref' (($load -replace '-t123\.1', '') + $play) @('T-123 \[INCLUDED\]', 'Test Mod: merged on excavation within baseline')
    Check 'mixed-banner-and-legacy-version' ($load + ($banner -f $merged) + $play) @('T-123 \[UNKNOWN\]', 'Legacy Mod: no build commit for non-release version', "Test Mod: commit $merged contains")
    Check 'ticket-branch-tip-includes-ticket' ($load + ($banner -f $tip) + ($legacyBanner -f $tip) + $play) @('T-123 \[INCLUDED\]', "Test Mod: commit $tip contains the ticket branch tip")
    Check 'earlier-build-overrides-version-suffix' ($load + ($banner -f $before) + ($legacyBanner -f $before) + $play) @('T-123.*NOT-INCLUDED', '构建早于工单最终合入的那一轮')
    Check 'missing-local-commit-is-unknown' ($load + ($banner -f ('a' * 40)) + $play) @('T-123 \[UNKNOWN\]', '本地仓库没有该提交')
    Check 'shared-only-ticket-maps-to-linking-plugins' ($load + ($banner -f $shared) + ($legacyBanner -f $shared) + $play) @('T-1024 \[INCLUDED\]', "Legacy Mod: commit $shared contains", "Test Mod: commit $shared contains")
    $snapshotLog = Join-Path $fixture 'snapshot-included.log'
    Set-Content -LiteralPath $snapshotLog -Value ($load + ($banner -f $merged) + ($legacyBanner -f $merged) + $play) -Encoding UTF8
    $legacyPowerShell = (Get-Command powershell.exe -ErrorAction Stop).Source
    $legacyOutput = & $legacyPowerShell -NoProfile -ExecutionPolicy Bypass -File './tools/playtest-ticket-check.ps1' -Offline -Line excavation -Ref excavation -SnapshotDirectory $snapDir -Log $snapshotLog 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0 -or $legacyOutput -notmatch '游戏活动：是' -or $legacyOutput -notmatch 'updatedUtc=') { throw "FAIL: Windows PowerShell 5.1 checker entry`n$legacyOutput" }
    Write-Output 'PASS: Windows PowerShell 5.1 checker entry with real snapshot reader'
    $online = & ./tools/playtest-ticket-check.ps1 -Line excavation -Ref excavation -SnapshotDirectory $snapDir -Log $snapshotLog 2>&1 | Out-String
    if ($online -notmatch 'T-123 \[INCLUDED\]' -or $online -notmatch 'line=excavation source=directory: .*updatedUtc=') { throw "FAIL: online snapshot path and metadata`n$online" }
    Write-Output 'PASS: online snapshot path'
    $global:nrfwFixtureGhFail = $true
    $degraded = & ./tools/playtest-ticket-check.ps1 -Line excavation -Ref excavation -SnapshotDirectory $snapDir -Log $snapshotLog 2>&1 | Out-String
    $global:nrfwFixtureGhFail = $false
    if ($degraded -notmatch 'T-123 \[UNKNOWN\]' -or $degraded -notmatch 'GitHub download failed') { throw "FAIL: failed refresh remains uncertain`n$degraded" }
    Write-Output 'PASS: failed refresh remains uncertain'
    $publicReport = & ./tools/playtest-ticket-check.ps1 -Offline -Line public -Ref main -SnapshotDirectory $snapDir -Log $snapshotLog | Out-String
    if ($publicReport -match 'T-123' -or $publicReport -match 'T-1024' -or $publicReport -notmatch 'T-125') { throw "FAIL: line isolation and tooling ownership`n$publicReport" }
    if ($publicReport -notmatch 'T-068') { throw "FAIL: public snapshot includes public-line T-068 delivery`n$publicReport" }
    Write-Output 'PASS: line isolation'
    $refConflict = try { & ./tools/playtest-ticket-check.ps1 -Line excavation -Ref main -SnapshotDirectory $snapDir -Log $snapshotLog 2>&1 | Out-String } catch { $_.Exception.Message }
    if ($refConflict -notmatch 'does not belong to line excavation') { throw "FAIL: conflicting line/ref is rejected`n$refConflict" }
    Write-Output 'PASS: explicit line/ref conflict'
    $wrongBannerLog = Join-Path $fixture 'wrong-banner-line.log'
    Set-Content -LiteralPath $wrongBannerLog -Value ($load + ($banner.Replace('line=excavation','line=public') -f $merged) + $play) -Encoding UTF8
    $wrongBanner = & ./tools/playtest-ticket-check.ps1 -Offline -Line excavation -Ref excavation -SnapshotDirectory $snapDir -Log $wrongBannerLog | Out-String
    if ($wrongBanner -notmatch 'T-123 \[UNKNOWN\]' -or $wrongBanner -notmatch 'banner line=public does not match selected line=excavation') { throw "FAIL: mismatched log banner cannot verify line ticket`n$wrongBanner" }
    Write-Output 'PASS: mismatched banner line stays unknown'
    $releaseLoad = $load -replace '-t123\.1', ''
    Check 'crucible-gameplay' ($releaseLoad + '[00:00:05.000] [Crucible_Unlock] [runtime-unlock] matched reads: quest=1 condition=0 inverted=1') 'T-123 \[INCLUDED\]'
    Check 'necromancy-gameplay' ($releaseLoad + '[00:00:05.000] [necromancy] 00:00:05.000 hook FIRST HIT RaisedMinionSystem.Update') 'T-123 \[INCLUDED\]'
    Check 'startup-only-is-not-playtest' ($load + ($banner -f $merged) + '[00:00:03.000] [Bowgun_Audio_Sync] [bowgun-repair] utc=2026-12-02T00:00:03.0000000Z INSTALLED version=1.0.0') @('游戏活动：未见', '世界进入证据：未确认')
    Check 'literal,path' ($releaseLoad + $play) @('=== Log: literal,path\.log', 'T-123 \[INCLUDED\]')
    $logs = @((Join-Path $fixture 'literal,path.log'), (Join-Path $fixture 'startup-only-is-not-playtest.log'))
    $report = & ./tools/playtest-ticket-check.ps1 -Offline -Ref excavation -Log $logs | Out-String
    if ($report -notmatch '=== Log: literal,path\.log' -or $report -notmatch '=== Log: startup-only-is-not-playtest\.log') {
        throw "FAIL: array of literal log paths`n$report"
    }
    Write-Output 'PASS: array of literal log paths'
    $env:LOCALAPPDATA = Join-Path $fixture 'missing-cache'
    $seedReport = & ./tools/playtest-ticket-check.ps1 -Offline -Line excavation -Ref excavation -Log $snapshotLog | Out-String
    $env:LOCALAPPDATA = Join-Path $fixture 'appdata'
    if ($seedReport -notmatch 'line=excavation source=seed updatedUtc=') { throw "FAIL: missing local cache uses bundled seed`n$seedReport" }
    Write-Output 'PASS: missing local cache uses seed snapshot'
    RunFixtureGit @('update-ref', 'refs/remotes/origin/excavation', 'excavation')
    RunFixtureGit @('checkout', '-qb', 'x/T-123-second', 'excavation')
    Add-Content 'src/TestMod/TestMod.cs' '// Fixture second delivery'
    RunFixtureGit @('commit', '-qam', 'T-123: second delivery')
    RunFixtureGit @('checkout', '-q', 'excavation')
    RunFixtureGit @('merge', '--no-ff', '-qm', 'T-123, T-126: second delivery depends on T-068', 'x/T-123-second')
    $second = RunFixtureGit @('rev-parse', '--short', 'HEAD')
    Check 'stale-snapshot-first-delivery-is-partial' ($load + ($banner -f $merged) + ($legacyBanner -f $merged) + $play) @('T-123 \[PARTIAL\]', '构建早于工单最终合入的那一轮')
    Check 'stale-snapshot-second-delivery-is-included' ($load + ($banner -f $second) + ($legacyBanner -f $merged) + $play) 'T-123 \[INCLUDED\]'
    Check 'incidental-ticket-mention-is-not-a-delivery' ($load + ($banner -f $second) + ($legacyBanner -f $merged) + $play) 'T-068 \[UNKNOWN\]'
    $defaultRef = & ./tools/playtest-ticket-check.ps1 -Offline -Line excavation -SnapshotDirectory $snapDir -Log $snapshotLog | Out-String
    if ($defaultRef -notmatch 'T-123 \[PARTIAL\]') { throw "FAIL: default checker ref sees local trunk ahead of origin`n$defaultRef" }
    Write-Output 'PASS: default ref sees local trunk ahead of origin'

    $cached = Get-Content -LiteralPath (Join-Path $snapDir 'excavation.json') -Raw | ConvertFrom-Json
    $ticket123 = $cached.tickets | Where-Object id -eq 'T-123'
    $ticket123.commits = @($ticket123.commits) + $publicOnlyMerge
    Set-Content -LiteralPath (Join-Path $snapDir 'excavation.json') -Value (ConvertTo-Json -InputObject $cached -Depth 8) -Encoding UTF8
    $staleMerge = & ./tools/playtest-ticket-check.ps1 -Offline -Line excavation -Ref excavation -SnapshotDirectory $snapDir -Log $snapshotLog | Out-String
    if ($staleMerge -notmatch 'T-123 \[UNKNOWN\]' -or $staleMerge -notmatch 'no merge commit found') { throw "FAIL: newest merge outside selected line is uncertain`n$staleMerge" }
    Write-Output 'PASS: snapshot merge outside selected ref cannot be included'
    Remove-Item -LiteralPath (Join-Path $snapDir 'excavation.json')
    $noCache = try { & ./tools/playtest-ticket-check.ps1 -Offline -Line excavation -Ref excavation -SnapshotDirectory $snapDir -Log $snapshotLog 2>&1 | Out-String } catch { $_.Exception.Message }
    if ($noCache -notmatch 'Ticket snapshot not found for line=excavation') { throw "FAIL: missing cache does not read BOARD`n$noCache" }
    Write-Output 'PASS: missing cache does not read BOARD'

    # Bundled module directory without its own MelonInfo/csproj maps to the hosting plugin.
    RunFixtureGit @('checkout', '-q', 'main')
    New-Item -ItemType Directory -Path 'src/BundledSub' | Out-Null
    Set-Content 'src/BundledSub/Feature.cs' 'namespace BundledSub { internal static class Feature {} }'
    Set-Content 'src/TestMod/TestMod.csproj' '<Project><PropertyGroup><Version>1.0.0</Version></PropertyGroup><ItemGroup><Compile Include="../Shared/BuildInfo.cs" /><Compile Include="../BundledSub/**/*.cs" /></ItemGroup></Project>'
    RunFixtureGit @('add', 'src/BundledSub/Feature.cs', 'src/TestMod/TestMod.csproj')
    RunFixtureGit @('commit', '-qm', 'Add bundled module to TestMod')
    RunFixtureGit @('checkout', '-qb', 't/T-127-bundled', 'main')
    Add-Content 'src/BundledSub/Feature.cs' '// bundled module fix'
    RunFixtureGit @('commit', '-qam', 'T-127: bundled module fix')
    RunFixtureGit @('checkout', '-q', 'main')
    RunFixtureGit @('merge', '--no-ff', '-qm', 'T-127: bundled module fix', 't/T-127-bundled')
    $bundledMerge = RunFixtureGit @('rev-parse', 'HEAD')
    $bundledShort = RunFixtureGit @('rev-parse', '--short', 'HEAD')
    $bundledIssues = $issues + @(@{ number=127; title='T-127 Bundled module'; state='open'; pull_request=$null; labels=@(@{name='line:public'},@{name='待试玩验证'}) })
    $bundledPrs = $prs + @(@{ number=127; base=@{ref='main'}; head=@{ref='t/T-127-bundled'}; title='T-127 Bundled module'; body='Refs #127'; merged_at='2026-12-02T00:00:00Z'; merge_commit_sha=$bundledMerge })
    foreach ($snapshot in (ConvertTo-NrfwTicketSnapshots -Issues $bundledIssues -PullRequests $bundledPrs)) {
        Set-Content -LiteralPath (Join-Path $snapDir ($snapshot.line + '.json')) -Value (ConvertTo-Json -InputObject $snapshot -Depth 8) -Encoding UTF8
    }
    $bundledLog = Join-Path $fixture 'bundled-module-maps-to-host-plugin.log'
    $bundledBanner = $banner -replace 'line=excavation', 'line=public'
    Set-Content -LiteralPath $bundledLog -Value ($load + ($bundledBanner -f $bundledShort) + $play) -Encoding UTF8
    $bundledReport = & ./tools/playtest-ticket-check.ps1 -Offline -Line public -Ref main -SnapshotDirectory $snapDir -Log $bundledLog | Out-String
    if ($bundledReport -notmatch 'T-127 \[INCLUDED\]' -or $bundledReport -notmatch 'Test Mod: commit') {
        throw "FAIL: bundled-module-maps-to-host-plugin`n$bundledReport"
    }
    Write-Output 'PASS: bundled-module-maps-to-host-plugin'
} finally {
    $env:LOCALAPPDATA = $oldLocalAppData
    Remove-Item Function:\gh -ErrorAction SilentlyContinue
    Remove-Variable nrfwFixtureGhFail,nrfwFixtureGhRoot -Scope Global -ErrorAction SilentlyContinue
    Pop-Location
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
