# Standalone regression suite; no network, game files, or real logs.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../tools/NrfwTicketSnapshot.ps1')
$script:passed = 0
function Assert-Snapshot($Condition, [string]$Message) {
    if (-not $Condition) { throw $Message }
    $script:passed++
}
function New-TestIssue($Number, $Id, $Line='excavation') {
    [pscustomobject]@{number=$Number;title="$Id test";state='closed';labels=@([pscustomobject]@{name="line:$Line"},[pscustomobject]@{name='待试玩验证'},[pscustomobject]@{name='custom-label'})}
}
function New-TestPr($Number, $Base, $Title, $Body='', $Branch='x/unrelated') {
    [pscustomobject]@{number=$Number;base=[pscustomobject]@{ref=$Base};head=[pscustomobject]@{ref=$Branch};title=$Title;body=$Body;merged_at='2026-12-02T00:00:00Z';merge_commit_sha=('{0:x40}' -f $Number)}
}
$issues = @(New-TestIssue 1 'T-001'; New-TestIssue 2 'T-002')
$prs = @(
    (New-TestPr 10 'main' 'T-001: tools'),
    (New-TestPr 11 'main' 'T-090: unrelated' 'depends on T-002'),
    (New-TestPr 12 'main' 'T-090: unrelated' '> Refs #2'),
    (New-TestPr 13 'main' 'T-090: unrelated' 'Refs https://github.com/foreign/repo/issues/2'),
    (New-TestPr 14 'main' 'T-090: unrelated' ('```text' + "`nRefs #2`n" + '```')),
    (New-TestPr 15 'main' 'T-090: tools' 'Refs #1'),
    (New-TestPr 16 'excavation' 'T-001, T-002: plugin'),
    (New-TestPr 17 'excavation' 'other' '' 'x/T-002-fix')
)
$snapshots = @(ConvertTo-NrfwTicketSnapshots -Issues $issues -PullRequests $prs)
$public = $snapshots | Where-Object line -eq public
$excavation = $snapshots | Where-Object line -eq excavation
Assert-Snapshot (@($public.tickets).Count -eq 1) 'Incidental/quoted/foreign references must not imply delivery.'
Assert-Snapshot (@($public.tickets[0].commits).Count -eq 2) 'Multiple direct deliveries must survive.'
Assert-Snapshot (@($excavation.tickets).Count -eq 2) 'Explicit owning line must be retained.'
Assert-Snapshot (@($excavation.tickets[1].commits).Count -eq 2) 'Multi-ticket title and source branch must associate.'
Assert-Snapshot ('custom-label' -in $public.tickets[0].labels) 'Custom labels must survive.'
Assert-Snapshot (@($public.tickets[0].commits | Where-Object { $_ -eq ('{0:x40}' -f 16) }).Count -eq 0) 'Other base must not leak merge commits.'
$direct=@([pscustomobject]@{line='excavation';id='T-002';commit=('a'*40)})
$withDirect=@(ConvertTo-NrfwTicketSnapshots -Issues $issues -PullRequests @() -DirectMerges $direct)
Assert-Snapshot ('a'*40 -in $withDirect[1].tickets[1].commits) 'Explicit target-line direct merge missing.'
Assert-Snapshot (@($withDirect[0].tickets).Count -eq 0) 'Direct merge leaked to other line.'
$known=@([pscustomobject]@{line='public';tickets=@(
    [pscustomobject]@{id='T-001';issue=1;state='closed';labels=@('已验证');commits=@('e'*40)},
    [pscustomobject]@{id='T-002';issue=999;commits=@('f'*40)},
    [pscustomobject]@{id='T-099';issue=99;commits=@('f'*40)}
)})
$current=New-TestIssue 1 'T-001'
$current.state='open'
$preserved=@(ConvertTo-NrfwTicketSnapshots -Issues @($current,$issues[1]) -PullRequests @() -KnownSnapshots $known)
Assert-Snapshot (@($preserved[0].tickets).Count -eq 1 -and 'e'*40 -in $preserved[0].tickets[0].commits) 'Seed delivery lost without historical git refs.'
Assert-Snapshot ($preserved[0].tickets[0].state -eq 'open' -and '已验证' -notin $preserved[0].tickets[0].labels) 'Seed stage contaminated fresh GitHub metadata.'
Assert-Snapshot (@($preserved[1].tickets[0].commits).Count -eq 0) 'Known delivery leaked across target lines.'
$legacyRows=@(
    '| 工单 | GitHub | 标题 | 合入 |',
    '|---|---|---|---|',
    '| [T-004](T-004.md) | [#5](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/5) | mentioned PR #11 | PR #14 |',
    '| [T-005](T-005.md) | PR #11 | unrelated | PR #14 |',
    '| [T-034](T-034.md) | #61 | unrelated PR #11 | PR #55 |',
    '| [T-090](T-090.md) | #90 | unrelated | [PR #14](https://github.com/foreign/repo/pull/14) |',
    '| [T-091](T-091.md) | #91 | unrelated | PR #16 |'
)
$historicalPrs=@((New-TestPr 14 'main' 'unrelated');(New-TestPr 55 'main' 'unrelated');(New-TestPr 16 'excavation' 'unrelated'))
$historical=@(ConvertFrom-NrfwLegacyBoardDeliveries -Line public -Lines $legacyRows -PullRequests $historicalPrs)
Assert-Snapshot ($historical.Count -eq 3) 'Historical delivery must use only merge column and actual target PR base.'
Assert-Snapshot ($historical[0].id -eq 'T-004' -and $historical[0].commit -eq ('{0:x40}' -f 14)) 'Shared historical PR #14 missing.'
Assert-Snapshot ($historical[2].id -eq 'T-034' -and $historical[2].commit -eq ('{0:x40}' -f 55)) 'Shared historical PR #55 missing.'
# Exercise actual native stderr before replacing git with the pure fixture below.
$missingRepository = Join-Path $PSScriptRoot ('.missing-git-probe-' + [guid]::NewGuid().ToString('N'))
$optionalBoards = @(Get-NrfwLegacyBoardDeliveries -PullRequests $historicalPrs -RepositoryDirectory $missingRepository)
$optionalMerges = @(Get-NrfwDirectTicketMerges -RepositoryDirectory $missingRepository)
Assert-Snapshot ($optionalBoards.Count -eq 0 -and $optionalMerges.Count -eq 0) 'Optional native git failures must not abort PS5 refresh.'
Assert-Snapshot ($ErrorActionPreference -eq 'Stop') 'Native git probe changed caller error policy.'
function git {
    $global:LASTEXITCODE=0
    $command=$args -join ' '
    if($command -match ' log ' -and $command -match 'origin/excavation$') {
        ('b'*40)+"`tMerge branch 't/T-002-fixture' into excavation"
        ('c'*40)+"`tUnrelated change mentioning T-001"
        ('d'*40)+"`tMerge branch 't/T-001-wrong-target' into main"
    } elseif ($command -match ' log .* fixture-history$') {
        ('a'*40)+"`tMerge pull request #1 from fixture/x/T-101-needs-T-103"
        ('b'*40)+"`tT-101, T-102: fix mentions T-103"
        ('c'*40)+"`tMerge unrelated change (depends on T-104)"
        ('d'*40)+"`tMerge branch 't/T-105-needs-T-106' into excavation"
    }
}
$evidence=@(Get-NrfwDirectTicketMerges -RepositoryDirectory 'fixture-only')
Assert-Snapshot ($evidence.Count -eq 1 -and $evidence[0].line -eq 'excavation' -and $evidence[0].id -eq 'T-002') 'Direct evidence must require exact target merge subject.'
$history = Get-NrfwTicketMergeHistory 'fixture-only' 'fixture-history'
Assert-Snapshot (($history.Keys | Sort-Object) -join ',' -ceq 'T-101,T-102,T-105') 'History must ignore incidental ticket mentions in subjects and branch slugs.'
Assert-Snapshot ($history['T-101'].Count -eq 2 -and ('b'*40) -in $history['T-102'] -and ('d'*40) -in $history['T-105']) 'History must preserve PR, shared, and direct delivery identities.'
$empty = @(ConvertTo-NrfwTicketSnapshots -Issues @() -PullRequests @())
Assert-Snapshot ($empty.Count -eq 2 -and @($empty[0].tickets).Count -eq 0) 'Successful empty results must remain empty.'

# Shadow gh only within this isolated test process.
$global:nrfwSnapshotTestMode = 'pages'
$global:nrfwSnapshotTestCalls = [Collections.Generic.List[string]]::new()
function gh {
    param($Api, $Endpoint)
    $global:nrfwSnapshotTestCalls.Add($Endpoint)
    if ($global:nrfwSnapshotTestMode -eq 'failure') { $global:LASTEXITCODE=1; return 'failure' }
    $global:LASTEXITCODE=0
    if ($global:nrfwSnapshotTestMode -eq 'malformed') { return '{"message":"bad"}' }
    if ($global:nrfwSnapshotTestMode -eq 'empty' -or $Endpoint -notmatch 'issues\?state=all.*page=1$') { return '[]' }
    $page = @(1..100 | ForEach-Object { New-TestIssue $_ ('T-{0:000}' -f $_) 'public' })
    foreach ($name in 'area:workflow','P0','P3','P4','bug','feature','task','enhancement','待决定','unlisted example') {
        $page[0].labels += [pscustomobject]@{name=$name}
    }
    return (ConvertTo-Json -InputObject $page -Depth 6 -Compress)
}
$root = Join-Path $PSScriptRoot ('.snapshot-test-' + [guid]::NewGuid().ToString('N'))
$emptySeeds=Join-Path $root 'empty-seeds'
New-Item -ItemType Directory -Path $emptySeeds -Force | Out-Null
try {
    Push-Location $root
    try {
        & (Join-Path $PSScriptRoot '../tools/sync-ticket-snapshot.ps1') -SnapshotDirectory './relative-cache' -SeedSnapshotDirectory './empty-seeds' | Out-Null
        & (Join-Path $PSScriptRoot '../tools/sync-ticket-snapshot.ps1') -SnapshotDirectory './relative-cache' -SeedSnapshotDirectory './empty-seeds' | Out-Null
        $relative = Get-NrfwTicketSnapshot -Line public -SnapshotDirectory './relative-cache'
        Assert-Snapshot (@($relative.tickets).Count -eq 100) 'Relative snapshot paths did not resolve from PowerShell location.'
    } finally {
        Pop-Location
    }
    $global:nrfwSnapshotTestCalls.Clear()
    & (Join-Path $PSScriptRoot '../tools/sync-ticket-snapshot.ps1') -SnapshotDirectory $root -SeedSnapshotDirectory $emptySeeds | Out-Null
    $loaded = Get-NrfwTicketSnapshot -Line public -SnapshotDirectory $root
    Assert-Snapshot (@($loaded.tickets).Count -eq 100) 'Full first page was truncated.'
    Assert-Snapshot (@($global:nrfwSnapshotTestCalls | Where-Object { $_ -match 'issues.*page=2$' }).Count -eq 1) 'Pagination did not request final empty page.'
    $known[0] | Add-Member -NotePropertyName schemaVersion -NotePropertyValue 1
    $known[0] | Add-Member -NotePropertyName updatedUtc -NotePropertyValue '2026-12-02T00:00:00Z'
    # Keep injected seed valid while covering an identity mismatch and removed issue.
    foreach($seedRow in $known[0].tickets){
        if(-not $seedRow.PSObject.Properties['state']){$seedRow|Add-Member state 'closed'}
        if(-not $seedRow.PSObject.Properties['labels']){$seedRow|Add-Member labels @('已验证')}
    }
    $known[0] | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $emptySeeds 'public.json') -Encoding UTF8
    & (Join-Path $PSScriptRoot '../tools/sync-ticket-snapshot.ps1') -SnapshotDirectory $root -SeedSnapshotDirectory $emptySeeds | Out-Null
    $seedRefresh=Get-NrfwTicketSnapshot -Line public -SnapshotDirectory $root
    Assert-Snapshot ('e'*40 -in $seedRefresh.tickets[0].commits) 'Refresh discarded injected immutable seed delivery.'
    Assert-Snapshot ('已验证' -notin $seedRefresh.tickets[0].labels) 'Refresh copied seed stage.'
    $previous = Get-Content -LiteralPath (Join-Path $root 'public.json') -Raw
    foreach ($mode in @('failure','malformed')) {
        $global:nrfwSnapshotTestMode = $mode
        $failed = $false
        try { & (Join-Path $PSScriptRoot '../tools/sync-ticket-snapshot.ps1') -SnapshotDirectory $root -SeedSnapshotDirectory $emptySeeds | Out-Null } catch { $failed=$true }
        Assert-Snapshot $failed 'Bad download unexpectedly succeeded.'
        Assert-Snapshot ((Get-Content -LiteralPath (Join-Path $root 'public.json') -Raw) -ceq $previous) 'Bad download replaced previous cache.'
    }
    $held=[IO.File]::Open((Join-Path $root '.sync.lock'),[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None)
    try {
        $failed=$false
        try { & (Join-Path $PSScriptRoot '../tools/sync-ticket-snapshot.ps1') -SnapshotDirectory $root -SeedSnapshotDirectory $emptySeeds | Out-Null } catch {$failed=$true}
        Assert-Snapshot $failed 'Concurrent refresh did not respect exclusive lock.'
        Assert-Snapshot ((Get-Content -LiteralPath (Join-Path $root 'public.json') -Raw) -ceq $previous) 'Concurrent refresh damaged previous snapshot.'
        $engine=(Get-Process -Id $PID).Path
        $savedErrorPreference=$ErrorActionPreference
        try {
            $ErrorActionPreference='Continue'
            $other=@(& $engine -NoProfile -File (Join-Path $PSScriptRoot '../tools/sync-ticket-snapshot.ps1') -SnapshotDirectory $root -SeedSnapshotDirectory $emptySeeds 2>&1)
        } finally {$ErrorActionPreference=$savedErrorPreference}
        Assert-Snapshot ($LASTEXITCODE -ne 0 -and ($other -join "`n") -match 'Another snapshot refresh owns') 'Separate process bypassed directory lock.'
    } finally {$held.Dispose()}
    $global:nrfwSnapshotTestMode='empty'
    & (Join-Path $PSScriptRoot '../tools/sync-ticket-snapshot.ps1') -SnapshotDirectory $root -SeedSnapshotDirectory $emptySeeds | Out-Null
    Assert-Snapshot (@((Get-NrfwTicketSnapshot -Line public -SnapshotDirectory $root).tickets).Count -eq 0) 'Successful empty download did not replace cache.'
    # Use fixture tools/cache so neither the real seed nor the user's cache is written.
    $fixtureTools = Join-Path $root 'tools'
    $fixtureSeeds = Join-Path $fixtureTools 'ticket-snapshots'
    New-Item -ItemType Directory -Path $fixtureSeeds -Force | Out-Null
    Copy-Item (Join-Path $PSScriptRoot '../tools/NrfwTicketSnapshot.ps1'), (Join-Path $PSScriptRoot '../tools/sync-ticket-snapshot.ps1') -Destination $fixtureTools
    Copy-Item (Join-Path $root 'public.json') -Destination $fixtureSeeds
    . (Join-Path $fixtureTools 'NrfwTicketSnapshot.ps1')
    $oldLocalData = $env:LOCALAPPDATA
    try {
        $env:LOCALAPPDATA = Join-Path $root 'appdata'
        $cacheDirectory = Get-NrfwTicketSnapshotDirectory
        New-Item -ItemType Directory -Path $cacheDirectory -Force | Out-Null
        $cachePath = Join-Path $cacheDirectory 'public.json'
        foreach ($badCache in @('', '{broken')) {
            [IO.File]::WriteAllText($cachePath, $badCache)
            $fallback = @(Get-NrfwTicketSnapshot -Line public 3>&1)
            Assert-Snapshot ($fallback[0] -is [Management.Automation.WarningRecord] -and $fallback[-1].source -eq 'seed') 'Empty or broken cache must warn and use the bundled seed.'
        }
        $seedPath = Join-Path $fixtureSeeds 'public.json'
        Set-Content -LiteralPath $seedPath -Value '{broken'
        $fallback = @(Get-NrfwTicketSnapshot -Line public 3>&1)
        Assert-Snapshot ($fallback.Count -eq 2 -and @($fallback | Where-Object { $_ -is [Management.Automation.WarningRecord] }).Count -eq 2) 'Broken cache and seed must warn and continue without a snapshot.'

        $global:nrfwSnapshotTestMode = 'pages'
        $sync = Join-Path $fixtureTools 'sync-ticket-snapshot.ps1'
        & $sync -Line public 3>$null | Out-Null
        & $sync -Line public -SnapshotDirectory $fixtureSeeds 3>$null | Out-Null
        $local = Get-NrfwTicketSnapshot -Line public
        Assert-Snapshot ($local.source -eq 'cache' -and $local.tickets[0].title -eq 'T-001 test') 'Local refresh keeps the title.'
        $seed = Get-NrfwTicketSnapshot -Line public -SnapshotDirectory $fixtureSeeds
        Assert-Snapshot ($seed.tickets.Count -eq 100 -and -not ($seed.tickets | Where-Object { $_.PSObject.Properties['title'] })) 'Seed refresh must write no title fields.'
        Assert-Snapshot ('custom-label' -in $local.tickets[0].labels -and 'unlisted example' -in $local.tickets[0].labels) 'Local cache may still retain unlisted labels.'
        $allowedLabels = 'line:public','待试玩验证','area:workflow','P0','P3','bug','feature','task','enhancement','待决定'
        Assert-Snapshot (-not (Compare-Object $allowedLabels $seed.tickets[0].labels)) 'Seed refresh must keep exactly the allowed labels.'
    } finally { $env:LOCALAPPDATA = $oldLocalData }
    foreach ($line in 'public', 'excavation') {
        $seedFile = Join-Path $PSScriptRoot "../tools/ticket-snapshots/$line.json"
        $bundled = Get-Content -LiteralPath $seedFile -Raw -Encoding UTF8 | ConvertFrom-Json
        Assert-Snapshot (-not ($bundled.tickets | Where-Object { $_.PSObject.Properties['title'] })) "Checked-in $line seed still stores titles."
        Assert-Snapshot (-not ($bundled.tickets.labels | Where-Object { $_ -cnotmatch '^(?:(?:line|area):.+|P[0-3]|bug|feature|task|enhancement|待审批|待做|进行中|待合入|待试玩验证|已验证|搁置|待核对|待决定)$' })) "Checked-in $line seed stores unlisted labels."
    }
    Write-Output "PASS: $script:passed ticket snapshot assertions."
} finally {
    $resolvedRoot = [IO.Path]::GetFullPath($root)
    $allowedRoot = [IO.Path]::GetFullPath($PSScriptRoot).TrimEnd([IO.Path]::DirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
    if (-not $resolvedRoot.StartsWith($allowedRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'Test cleanup escaped the test directory.' }
    if (Test-Path -LiteralPath $resolvedRoot) { Remove-Item -LiteralPath $resolvedRoot -Recurse -Force }
}
