#Requires -Version 7.0
# T-075: branch tree, ticket dependencies and the fixed install report. Pure git fixtures; runs on Windows and Linux.
$ErrorActionPreference = 'Stop'
$sourceTools = Join-Path $PSScriptRoot '../tools'
$root = Join-Path ([IO.Path]::GetTempPath()) ('nrfw-tree-test-' + [guid]::NewGuid())
$repo = Join-Path $root 'repo'
$script:passed = 0
function Assert($condition, [string]$message) {
    if (-not $condition) { throw "FAIL: $message" }
    $script:passed++
}
function Put([string]$path, [string]$text) {
    [IO.Directory]::CreateDirectory((Split-Path -Parent $path)) | Out-Null
    [IO.File]::WriteAllText($path, $text, [Text.UTF8Encoding]::new($false))
}
function G([string[]]$GitArgs) {
    # Discard the read snapshot before any fixture command can move a ref.
    $script:NrfwTreeReadSnapshot = $null
    $out = & git -C $repo @GitArgs 2>&1
    if ($LASTEXITCODE) { throw "Fixture git failed: $($GitArgs -join ' '): $out" }
    @($out | ForEach-Object { "$_" })
}
function Commit([string]$message) { G @('add', '-A') | Out-Null; G @('commit', '--allow-empty', '-q', '-m', $message) | Out-Null; @(G @('rev-parse', 'HEAD'))[0] }
function Ticket([string]$id, [string]$deps) {
    Put "$repo/docs/tickets/$id.md" "# $id fixture`n`n| 字段 | 值 |`n|---|---|`n| 线 | public |`n| 依赖 | $deps |`n`n## 进度记录`n`n| 依赖 | T-999 |`n"
}
$board = @'
# 工单看板

## 待审批（1）

| 工单 | GitHub |
|---|---|
| [T-103](T-103.md) | x |
| [T-104](T-104.md) | x |

## 已合入（1）

| 工单 | GitHub |
|---|---|
| [T-101](T-101.md) | x |
| [T-109](T-109.md) | x |

## 试玩验证通过（1）

| 工单 | GitHub |
|---|---|
| [T-102](T-102.md) | x |

## 搁置（1）

| 工单 | GitHub |
|---|---|
| [T-108](T-108.md) | x |
'@
$zone = [TimeZoneInfo]::CreateCustomTimeZone('Fixture+10', [timespan]::FromHours(10), 'Fixture+10', 'Fixture+10')
try {
    [IO.Directory]::CreateDirectory($repo) | Out-Null
    G @('init', '-q', '-b', 'main') | Out-Null
    G @('config', 'maintenance.auto', 'false') | Out-Null
    G @('config', 'user.name', 'NRFW Fixture') | Out-Null
    G @('config', 'user.email', 'fixture') | Out-Null
    G @('config', 'commit.gpgsign', 'false') | Out-Null
    G @('config', 'core.autocrlf', 'false') | Out-Null
    Put "$repo/docs/tickets/BOARD.md" $board
    Put "$repo/README.md" 'fixture'
    $null = Commit 'Baseline'
    G @('branch', 'excavation') | Out-Null

    # Merged ticket (waiting for playtest) and merged + verified ticket.
    G @('switch', '-q', '-c', 't/T-101-merged') | Out-Null
    Put "$repo/a.txt" 'a'; $null = Commit 'T-101: merged work'
    G @('switch', '-q', 'main') | Out-Null
    G @('merge', '-q', '--no-ff', '-m', 'Merge T-101', 't/T-101-merged') | Out-Null
    G @('switch', '-q', '-c', 't/T-102-verified') | Out-Null
    Put "$repo/b.txt" 'b'; $null = Commit 'T-102: verified work'
    G @('switch', '-q', 'main') | Out-Null
    G @('merge', '-q', '--no-ff', '-m', 'Merge T-102', 't/T-102-verified') | Out-Null
    # T-109 was squash-merged: the board says merged, but its branch commit is not an ancestor of main.
    G @('switch', '-q', '-c', 't/T-109-squashed') | Out-Null
    Put "$repo/s.txt" 'squash'; $null = Commit 'T-109: original commit'
    G @('switch', '-q', 'main') | Out-Null
    Put "$repo/s.txt" 'squash'; $null = Commit 'T-109: squashed (#9)'
    # Dependency timing: T-113 forks before T-112 merges; T-114 forks after the merge but before the board records it.
    G @('switch', '-q', '-c', 't/T-113-stale') | Out-Null
    Ticket 'T-113' 'T-112'; $t113 = Commit 'T-113: stale work'
    G @('switch', '-q', '-c', 't/T-112-dep', 'main') | Out-Null
    Put "$repo/d.txt" 'dep'; $null = Commit 'T-112: dependency work'
    G @('switch', '-q', 'main') | Out-Null
    G @('merge', '-q', '--no-ff', '-m', 'Merge T-112', 't/T-112-dep') | Out-Null
    G @('switch', '-q', '-c', 't/T-114-synced') | Out-Null
    Ticket 'T-114' 'T-112（要它的接口）'; $t114 = Commit 'T-114: synced work'
    G @('switch', '-q', 'main') | Out-Null
    Put "$repo/docs/tickets/BOARD.md" ($board -replace '\| \[T-109\]\(T-109\.md\) \| x \|', "| [T-109](T-109.md) | x |`n| [T-112](T-112.md) | x |")
    $null = Commit 'Record T-112 merge'
    # T-115 depends on open T-104 and only mentions it in a commit title.
    G @('switch', '-q', '-c', 't/T-115-mention') | Out-Null
    Ticket 'T-115' 'T-104'; $t115 = Commit 'T-115: needs T-104 (see T-104 notes)'
    G @('switch', '-q', 'main') | Out-Null
    # T-116 was just created with no commits; T-117 depends on it.
    G @('branch', 't/T-116-empty') | Out-Null
    G @('switch', '-q', '-c', 't/T-117-needs-empty') | Out-Null
    Ticket 'T-117' 'T-116'; $t117 = Commit 'T-117: work'
    # T-118 forks with 依赖 无; the trunk adds T-104 to its header afterwards.
    G @('switch', '-q', '-c', 't/T-118-late', 'main') | Out-Null
    Ticket 'T-118' '无'; $t118 = Commit 'T-118: work'
    G @('switch', '-q', 'main') | Out-Null
    Ticket 'T-118' 'T-104'; $null = Commit 'T-118: record dependency on T-104'
    # Combo built from T-119 (needs T-104, absent); T-119 moves on after the combo.
    G @('switch', '-q', '-c', 't/T-119-moves', 'main') | Out-Null
    Ticket 'T-119' 'T-104'; $null = Commit 'T-119: first'
    G @('switch', '-q', '-c', 'combo/public-20261204-1', 'main') | Out-Null
    G @('merge', '-q', '--no-ff', '-m', 'combo T-119', 't/T-119-moves') | Out-Null
    $combo2 = @(G @('rev-parse', 'HEAD'))[0]
    G @('switch', '-q', 't/T-119-moves') | Out-Null
    Put "$repo/m.txt" 'moved'; $null = Commit 'T-119: second'
    # Combo with T-122 and its dependency T-121; T-121 moves on after the combo.
    G @('switch', '-q', '-c', 't/T-121-base', 'main') | Out-Null
    Put "$repo/n.txt" 'base'; $null = Commit 'T-121: base'
    G @('switch', '-q', '-c', 't/T-122-top', 'main') | Out-Null
    Ticket 'T-122' 'T-121'; $null = Commit 'T-122: top'
    G @('switch', '-q', '-c', 'combo/public-20261204-2', 'main') | Out-Null
    G @('merge', '-q', '--no-ff', '-m', 'combo T-121', 't/T-121-base') | Out-Null
    G @('merge', '-q', '--no-ff', '-m', 'combo T-122', 't/T-122-top') | Out-Null
    $combo3 = @(G @('rev-parse', 'HEAD'))[0]
    G @('switch', '-q', 't/T-121-base') | Out-Null
    Put "$repo/n.txt" 'base 2'; $null = Commit 'T-121: later'
    # Stacked branches: T-124 and T-125 fork from unmerged T-123; a combo holds T-123 and the board-merged T-109.
    G @('switch', '-q', '-c', 't/T-123-a', 'main') | Out-Null
    Put "$repo/o.txt" 'a'; $null = Commit 'T-123: a'
    G @('switch', '-q', '-c', 't/T-124-b') | Out-Null
    Ticket 'T-124' 'T-198'; $null = Commit 'T-124: b'
    G @('switch', '-q', '-c', 't/T-125-c', 't/T-123-a') | Out-Null
    Ticket 'T-125' 'T-124'; $t125 = Commit 'T-125: c'
    G @('switch', '-q', '-c', 'combo/public-20261204-3', 'main') | Out-Null
    G @('merge', '-q', '--no-ff', '-m', 'combo T-123', 't/T-123-a') | Out-Null
    G @('merge', '-q', '--no-ff', '-m', 'old squashed T-109', 't/T-109-squashed') | Out-Null
    $combo4 = @(G @('rev-parse', 'HEAD'))[0]
    # T-127 took T-126, then both synced a newer trunk commit: git's single merge base is that trunk commit.
    $env:GIT_AUTHOR_DATE = $env:GIT_COMMITTER_DATE = '2001-01-01T00:00:00Z'
    G @('switch', '-q', '-c', 't/T-126-dep', 'main') | Out-Null
    Put "$repo/p.txt" 'dep'; $null = Commit 'T-126: dep'
    G @('switch', '-q', '-c', 't/T-127-user', 'main') | Out-Null
    Ticket 'T-127' 'T-126'; $null = Commit 'T-127: user'
    G @('merge', '-q', '--no-ff', '-m', 'take T-126', 't/T-126-dep') | Out-Null
    $env:GIT_AUTHOR_DATE = $env:GIT_COMMITTER_DATE = '2001-06-01T00:00:00Z'
    G @('switch', '-q', 'main') | Out-Null
    Put "$repo/q.txt" 'later'; $null = Commit 'main: later work'
    G @('switch', '-q', 't/T-126-dep') | Out-Null
    G @('merge', '-q', '--no-ff', '-m', 'sync main', 'main') | Out-Null
    G @('switch', '-q', 't/T-127-user') | Out-Null
    G @('merge', '-q', '--no-ff', '-m', 'sync main', 'main') | Out-Null
    $t127 = @(G @('rev-parse', 'HEAD'))[0]
    Remove-Item Env:GIT_AUTHOR_DATE, Env:GIT_COMMITTER_DATE
    G @('switch', '-q', 'main') | Out-Null
    $mainTip = @(G @('rev-parse', 'HEAD'))[0]

    # Open tickets: T-103 depends on T-104 (open); T-104 depends on T-101 (merged) and lists itself.
    G @('switch', '-q', '-c', 't/T-104-open') | Out-Null
    Ticket 'T-104' 'T-101、T-104'
    $t104 = Commit 'T-104: <b>bold</b> work'
    G @('switch', '-q', '-c', 't/T-103-open', 'main') | Out-Null
    Ticket 'T-103' 'T-104（需要它的数据格式）'
    $t103old = Commit 'T-103: first'
    Put "$repo/c.txt" 'c'; $t103 = Commit 'T-103: second'
    G @('update-ref', 'refs/remotes/origin/t/T-103-open', $t103old) | Out-Null
    G @('update-ref', 'refs/remotes/origin/t/T-107-remote-only', $t104) | Out-Null

    # Combo package with both open tickets.
    G @('switch', '-q', '-c', 'combo/public-20261203-1', 'main') | Out-Null
    G @('merge', '-q', '--no-ff', '-m', 'combo T-103', 't/T-103-open') | Out-Null
    G @('merge', '-q', '--no-ff', '-m', 'combo T-104', 't/T-104-open') | Out-Null
    $comboOld = @(G @('rev-parse', 'HEAD'))[0]
    $combo = Commit 'T-103 + T-104: combo version'

    # Shelved open ticket on public.
    G @('switch', '-q', '-c', 't/T-108-shelved', 'main') | Out-Null
    $null = Commit 'T-108: parked'

    # Excavation line: an x/ branch, and an old t/ branch based on excavation history.
    G @('switch', '-q', 'excavation') | Out-Null
    Put "$repo/dig.txt" 'dig'; $null = Commit 'Excavation baseline'
    G @('switch', '-q', '-c', 'x/T-105-dig') | Out-Null
    $null = Commit 'T-105: dig work'
    G @('switch', '-q', '-c', 't/T-106-old-dig', 'excavation') | Out-Null
    $null = Commit 'T-106: old style dig'
    G @('switch', '-q', 'main') | Out-Null

    . (Join-Path $sourceTools 'NrfwInstall.Common.ps1')
    . (Join-Path $sourceTools 'NrfwInstall.Tree.ps1')
    . (Join-Path $sourceTools 'NrfwInstall.Report.ps1')
    $script:NrfwTreeReadSnapshot = @{ Root = $repo; Reads = [hashtable]::new([StringComparer]::Ordinal) }

    # Build kinds.
    Assert ((Get-NrfwBuildKind public main install) -eq 'trunk') 'main is the public trunk'
    Assert ((Get-NrfwBuildKind excavation main install) -eq 'other') 'main is not the excavation trunk'
    Assert ((Get-NrfwBuildKind excavation excavation install) -eq 'trunk') 'excavation trunk'
    Assert ((Get-NrfwBuildKind public 't/T-103-open' install) -eq 'ticket') 'ticket branch'
    Assert ((Get-NrfwBuildKind excavation 'x/T-105-dig' install) -eq 'ticket') 'x ticket branch'
    Assert ((Get-NrfwBuildKind public 'combo/public-20261203-1' install) -eq 'combo') 'combo branch'
    Assert ((Get-NrfwBuildKind public main rollback) -eq 'rollback') 'rollback wins'
    Assert ((Get-NrfwBuildKind public 'feature/x' install) -eq 'other') 'unknown branch'
    Assert ((Get-NrfwBuildKind public 't/T10-bad' install) -eq 'other') 'malformed ticket branch'

    # Board and dependency parsing.
    $parsed = ConvertFrom-NrfwBoard ($board -split "`n")
    Assert ($parsed['T-101'].category -eq 'merged' -and $parsed['T-102'].category -eq 'verified' -and $parsed['T-103'].category -eq 'open' -and $parsed['T-108'].category -eq 'shelved') 'board sections map to categories'
    Assert ($parsed['T-102'].section -eq '试玩验证通过') 'board section name without count'
    Assert (-not $parsed.ContainsKey('T-999')) 'unknown tickets are absent'
    Assert ((@(ConvertFrom-NrfwTicketDependencies 'T-104' @('| 依赖 | T-101、T-104 |')) -join ',') -eq 'T-101') 'dependencies exclude the ticket itself'
    Assert (@(ConvertFrom-NrfwTicketDependencies 'T-104' @('| 依赖 | 无 |')).Count -eq 0) 'no dependencies'
    Assert (@(ConvertFrom-NrfwTicketDependencies 'T-104' @('## 进度记录', '| 依赖 | T-001 |')).Count -eq 0) 'only the header table counts'
    Assert ((@(Get-NrfwTicketDependencies $repo 'T-103' @($t103, $mainTip)) -join ',') -eq 'T-104') 'ticket file read from the branch tip'
    Assert (@(Get-NrfwTicketDependencies $repo 'T-103' @($mainTip)).Count -eq 0) 'ticket file missing on trunk means no dependencies'
    $checks = @(Test-NrfwDependencies @('T-103') @{ 'T-103' = @('T-104') } $parsed)
    Assert ($checks.Count -eq 1 -and -not $checks[0].satisfied -and $checks[0].how -eq 'missing') 'open dependency outside the build is missing'
    $checks = @(Test-NrfwDependencies @('T-103', 'T-104') @{ 'T-103' = @('T-104'); 'T-104' = @('T-101') } $parsed -InBuild @{ 'T-104' = $true })
    Assert (@($checks | Where-Object satisfied).Count -eq 2) 'dependencies satisfied by inclusion and by trunk'
    Assert (($checks | Where-Object dependency -EQ 'T-104').how -eq 'included' -and ($checks | Where-Object dependency -EQ 'T-101').how -eq 'trunk-merged') 'satisfaction reason recorded'
    $checks = @(Test-NrfwDependencies @('T-110') @{ 'T-110' = @('T-102') } $parsed)
    Assert ($checks[0].how -eq 'trunk-verified') 'verified dependency'
    $checks = @(Test-NrfwDependencies @('T-110') @{ 'T-110' = @('T-104') } $parsed -TipBoard @{ 'T-104' = @{ category = 'merged'; section = '已合入' } })
    Assert ($checks[0].how -eq 'not-synced' -and -not $checks[0].satisfied) 'merged after the fork point is not in the build'
    $build = @(Get-NrfwBuildDependencies $repo public 't/T-103-open' $t103)
    Assert ($build.Count -eq 1 -and -not $build[0].satisfied -and $build[0].how -eq 'missing') 'single ticket build without its dependency fails the check'
    $build = @(Get-NrfwBuildDependencies $repo public 'combo/public-20261203-1' $combo)
    Assert (@($build | Where-Object { -not $_.satisfied }).Count -eq 0 -and ($build | Where-Object dependency -EQ 'T-104').how -eq 'included') 'combo with its dependency passes the check'
    Assert (@(Get-NrfwBuildDependencies $repo public main $mainTip).Count -eq 0) 'trunk install has nothing to check'
    $build = @(Get-NrfwBuildDependencies $repo public 't/T-113-stale' $t113)
    Assert ($build.Count -eq 1 -and $build[0].how -eq 'not-synced' -and -not $build[0].satisfied) 'branch forked before its dependency merged must sync first'
    Assert ((Format-NrfwDependencyText $build[0]) -match '还没同步主干') 'not-synced wording'
    $build = @(Get-NrfwBuildDependencies $repo public 't/T-114-synced' $t114)
    Assert ($build.Count -eq 1 -and $build[0].satisfied -and $build[0].how -eq 'trunk-merged') 'merged dependency counts from git before the board records it'
    $build = @(Get-NrfwBuildDependencies $repo public 't/T-115-mention' $t115)
    Assert ($build.Count -eq 1 -and $build[0].ticket -eq 'T-115' -and $build[0].how -eq 'missing') 'a ticket named in a commit title is not included'
    $build = @(Get-NrfwBuildDependencies $repo public 't/T-117-needs-empty' $t117)
    Assert ($build.Count -eq 1 -and $build[0].how -eq 'missing') 'a dependency branch with no commits of its own is not merged'
    $build = @(Get-NrfwBuildDependencies $repo public 't/T-118-late' $t118)
    Assert ($build.Count -eq 1 -and $build[0].dependency -eq 'T-104' -and -not $build[0].satisfied) 'a dependency added on the trunk after the fork counts'
    $build = @(Get-NrfwBuildDependencies $repo public 'combo/public-20261204-1' $combo2)
    Assert ($build.Count -eq 1 -and $build[0].ticket -eq 'T-119' -and $build[0].how -eq 'missing') 'combo member that moved on is still checked'
    $build = @(Get-NrfwBuildDependencies $repo public 'combo/public-20261204-2' $combo3)
    Assert ($build.Count -eq 1 -and $build[0].satisfied -and $build[0].how -eq 'included-older') 'dependency included at an older commit'
    $members = @(Get-NrfwComboMembers $repo $combo4 $mainTip (Get-NrfwBranchRefs $repo))
    Assert (($members -join ',') -eq 't/T-123-a') 'stacked branch and board-merged branch are not combo members'
    # Compare the batched walk against the original per-branch membership rules.
    $refs = Get-NrfwBranchRefs $repo
    $tipBoard = Get-NrfwTicketBoard $repo $mainTip
    $direct = @{}
    foreach ($point in $combo,$combo2,$combo3,$combo4) {
        $expected = @(foreach ($r in $refs.Values) {
            if ($r.name -cnotmatch '^[tx]/' -or (Test-NrfwGitAncestor $repo $r.commit $mainTip)) { continue }
            $id = @(Get-NrfwTicketIds @($r.name))[0]
            if ($tipBoard[$id].category -in 'merged','verified') { continue }
            if (Test-NrfwOwnCommitsIn $repo $r $point $mainTip $refs $direct) { $r.name }
        }) | Sort-Object
        $actual = @(Get-NrfwComboMembers $repo $point $mainTip $refs)
        Assert (($actual -join ',') -ceq ($expected -join ',')) 'the graph and direct Git agree on combo members'
    }
    Assert (@(Get-NrfwBuildDependencies $repo public 'combo/public-20261204-3' $combo4).Count -eq 0) 'stacked branch outside the combo is not checked'
    $build = @(Get-NrfwBuildDependencies $repo public 't/T-125-c' $t125)
    Assert ($build.Count -eq 1 -and $build[0].dependency -eq 'T-124' -and $build[0].how -eq 'missing') 'shared base commits do not count as the dependency'
    $build = @(Get-NrfwBuildDependencies $repo public 't/T-127-user' $t127)
    Assert ($build.Count -eq 1 -and $build[0].satisfied -and $build[0].how -eq 'included-older') 'dependency found when both branches synced the trunk'
    $null = Test-NrfwGitAncestor $repo $t113 $mainTip
    Assert ($LASTEXITCODE -eq 0) 'ancestry probe leaves LASTEXITCODE clean'
    Assert ((@(ConvertFrom-NrfwTicketDependencies 'T-120' @('| 依赖 | T-041要用它的格式 |')) -join ',') -eq 'T-041') 'ticket id followed by Chinese text'
    Assert (@(ConvertFrom-NrfwTicketDependencies 'T-120' @('| 依赖 | 无（相关 T-066） |')).Count -eq 0) 'ids in brackets are remarks'
    Assert ((@(ConvertFrom-NrfwTicketDependencies 'T-120' @('| 依赖 | T-041 (see T-050), T-1021 |')) -join ',') -eq 'T-041,T-1021') 'ignore bracketed mentions and keep the entire four-digit dependency'
    $dup = ConvertFrom-NrfwBoard @('## 测试中（1）', '| [T-120](T-120.md) | x |', '## 已合入（1）', '| [T-120](T-120.md) | x |')
    Assert ($dup['T-120'].category -eq 'merged') 'a leftover row does not hide a merged ticket'

    # Branch resolution and line inference.
    Assert ((Resolve-NrfwBranch $repo 't/T-107-remote-only').ref -eq 'refs/remotes/origin/t/T-107-remote-only') 'remote-only branch resolves through origin'
    Assert ((Resolve-NrfwBranch $repo 't/T-103-open').commit -eq $t103) 'local branch wins over origin'
    Assert ($null -eq (Resolve-NrfwBranch $repo 'nope')) 'missing branch resolves to null'
    $digTip = (Resolve-NrfwBranch $repo excavation).commit
    Assert ((Get-NrfwBranchLine $repo 't/T-106-old-dig' (Resolve-NrfwBranch $repo 't/T-106-old-dig').commit $mainTip $digTip) -eq 'excavation') 'old t/ branch on excavation history belongs to excavation'
    Assert ((Get-NrfwBranchLine $repo 't/T-103-open' $t103 $mainTip $digTip) -eq 'public') 't/ branch from main belongs to public'
    Assert ((Get-NrfwBranchLine $repo 'combo/excavation-20261203-1' $t103 $mainTip $digTip) -eq 'excavation') 'combo line from its name'

    # Public tree with an installed combo package.
    $state = @{ line = 'public'; current = @{
        ref = 'combo/public-20261203-1'; commit = $combo; dirty = $false; installedUtc = '2026-12-02T04:35:10.0000000Z'; session = 'agent-b'
        tickets = @('T-103', 'T-104'); playtested = $null; action = 'install'; backup = '/backups/install-20261202T043510Z-public'
        dlls = @(@{ name = 'Crucible Unlock'; version = '0.11.5-combo.20261203-1' }, @{ name = 'NRFW Necromancy'; version = '0.26.6-combo.20261203-1' })
        dependencies = @(Test-NrfwDependencies @('T-103', 'T-104') @{ 'T-103' = @('T-104'); 'T-104' = @('T-101') } $parsed -InBuild @{ 'T-104' = $true })
        overwrote = @{ session = 'agent-a'; tickets = @('T-103'); installedUtc = '2026-12-02T03:00:00Z' }
    } }
    $model = Get-NrfwTreeModel $repo public $state
    $names = @($model.branches.name)
    Assert ($model.trunk.name -eq 'main' -and $model.trunk.commit -eq $mainTip) 'public trunk'
    Assert ($names -contains 't/T-103-open' -and $names -contains 't/T-104-open' -and $names -contains 'combo/public-20261203-1' -and $names -contains 't/T-101-merged') 'open, combo and merged-waiting branches are shown'
    Assert ($names -notcontains 't/T-102-verified' -and $model.hidden -ge 1) 'verified branches are hidden by default'
    Assert ($names -notcontains 'x/T-105-dig' -and $names -notcontains 't/T-106-old-dig') 'excavation branches stay out of the public tree'
    Assert ($names -contains 't/T-107-remote-only') 'remote-only branches are included'
    Assert ($names[0] -eq 'combo/public-20261203-1') 'combo packages are listed first'
    $comboRow = $model.branches | Where-Object name -EQ 'combo/public-20261203-1'
    Assert ($comboRow.status -eq 'combo' -and ($comboRow.members -join ',') -eq 't/T-103-open,t/T-104-open,t/T-107-remote-only') 'combo members are open ticket branches contained in it'
    Assert ($comboRow.installedHere -and -not $comboRow.installedStale) 'installed marker on the combo'
    Assert (@($comboRow.dependencies | Where-Object { -not $_.satisfied }).Count -eq 0) 'combo carries its dependency'
    $row103 = $model.branches | Where-Object name -EQ 't/T-103-open'
    Assert ($row103.status -eq 'open' -and $row103.ahead -eq 2 -and $row103.behind -eq 0 -and $row103.fork -eq $mainTip) 'ahead/behind and fork point'
    Assert ((@($row103.dependencies | Where-Object { -not $_.satisfied }).dependency -join ',') -eq 'T-104') 'single ticket branch with unmerged dependency'
    Assert (@($model.warnings | Where-Object { $_ -match 't/T-103-open.*T-103 依赖 T-104.*不要单独' }).Count -eq 1) 'dependency warning'
    Assert (($model.branches | Where-Object name -EQ 't/T-101-merged').status -eq 'merged') 'merged branch waiting for playtest'
    Assert ($names -notcontains 't/T-108-shelved') 'shelved branches are hidden by default'
    $all = Get-NrfwTreeModel $repo public $state -All
    Assert (($all.branches | Where-Object name -EQ 't/T-108-shelved').status -eq 'shelved') 'shelved branch under -All'
    Assert ((@($all.branches.name) -contains 't/T-102-verified') -and $all.hidden -eq 0 -and ($all.branches | Where-Object name -EQ 't/T-102-verified').status -eq 'verified') '-All shows verified branches'
    $staleState = @{ line = 'public'; current = $state.current.Clone() }
    $staleState.current.commit = $comboOld
    $staleRow = (Get-NrfwTreeModel $repo public $staleState).branches | Where-Object name -EQ 'combo/public-20261203-1'
    Assert ($staleRow.installedHere -and $staleRow.installedStale) 'stale install detected when the branch moved on'
    $gone = @{ line = 'public'; current = $state.current.Clone() }
    $gone.current.ref = 't/T-199-deleted'
    Assert (@((Get-NrfwTreeModel $repo public $gone).warnings | Where-Object { $_ -match 'T-199-deleted.*不在' }).Count -eq 1) 'deleted install source warns'
    Assert (-not (Get-NrfwTreeModel $repo public @{ line = 'excavation'; current = $state.current }).installed) 'state of the other line is ignored'

    # Text and HTML rendering.
    $text = (Format-NrfwTreeText $model $zone) -join "`n"
    Assert ($text -match '公开线 public · 主干 main @ ' + $mainTip.Substring(0, 7)) 'tree header'
    Assert ($text -match '├─ ○ combo/public-20261203-1' -and $text -match '└─ ') 'tree connectors'
    Assert ($text -match '◀ 当前安装 ' + $combo.Substring(0, 7) + '，2026-12-02 14:35:10 本机（UTC\+10:00） / 2026-12-02 04:35:10Z，会话 agent-b，未试玩') 'installed badge with local and UTC time'
    Assert ($text -match '✗ T-103 依赖 T-104：未合入主干' -and $text -match '✓ T-104 依赖 T-101：已合入主干') 'dependency lines'
    $squash = $model.branches | Where-Object name -EQ 't/T-109-squashed'
    Assert ($squash.status -eq 'merged' -and $squash.boardMerged -and (@($squash.tickets) -join ',') -eq 'T-109') 'board-merged branch outside trunk history counts as merged'
    Assert ($text -match '◆ 已合入主干、等下次试玩一起验证（3 个分支）：T-112, T-109, T-101' -and $text -notmatch '○ t/T-101-merged') 'merged branches collapse into one line'
    $allText = (Format-NrfwTreeText (Get-NrfwTreeModel $repo public $state -All) $zone) -join "`n"
    Assert ($allText -match '○ t/T-109-squashed  已合入[^\n]*看板记为已合入，但分支有 1 个提交不在主干里' -and $allText -notmatch '◆ ') '-All lists merged branches one by one'
    Assert ($allText -match '○ t/T-107-remote-only[^\n]*看板上没有这张工单') 'ticket missing from the board is called out'
    $html = ConvertTo-NrfwTreeHtml $model $zone
    Assert ($html -match '<details><summary>已合入主干、等下次试玩一起验证（3 个分支）' -and $html -match '<code>t/T-109-squashed</code>') 'HTML groups merged branches in a details element'
    Assert ($html -match '&lt;b&gt;bold&lt;/b&gt;' -and $html -notmatch '<b>bold') 'HTML encodes commit subjects'
    Assert ($html -match 'class="st-combo"' -and $html -match 'class="installed"' -and $html -match 'class="dep bad"') 'HTML marks status, install and dependencies'
    $trunkState = @{ line = 'public'; current = @{ ref = 'main'; commit = $mainTip; installedUtc = '2026-12-01T23:00:00Z'; session = 's'; tickets = @(); action = 'install'; playtested = @{ utc = '2026-12-02T01:00:00Z' }; dlls = @(@{ name = 'X'; version = '1.0.0' }) } }
    $trunkText = (Format-NrfwTreeText (Get-NrfwTreeModel $repo public $trunkState) $zone) -join "`n"
    Assert ($trunkText -match '● main[^\n]*\n│    ◀ 当前安装[^\n]*已试玩') 'installed marker on the trunk'

    # Excavation tree.
    $dig = Get-NrfwTreeModel $repo excavation $null
    Assert ($dig.trunk.name -eq 'excavation' -and (@($dig.branches.name) -join ',') -match 'x/T-105-dig' -and (@($dig.branches.name) -join ',') -match 't/T-106-old-dig') 'excavation tree'
    Assert (@($dig.branches.name | Where-Object { $_ -match 'T-10[34]' }).Count -eq 0) 'public tickets stay out of the excavation tree'

    # Missing trunk.
    $empty = Join-Path $root 'empty'
    [IO.Directory]::CreateDirectory($empty) | Out-Null
    & git -C $empty init -q -b other 2>&1 | Out-Null
    $none = Get-NrfwTreeModel $empty public $null
    Assert (-not $none.trunk -and $none.warnings[0] -match '找不到主干 main') 'missing trunk is a warning, not a crash'
    Assert ((Format-NrfwTreeText $none) -join "`n" -match '分支树不可用') 'missing trunk text'
    Assert ((ConvertTo-NrfwTreeHtml $none) -match '分支树不可用') 'missing trunk HTML'

    # Install report.
    $report = (Format-NrfwInstallReport $state public $zone $state.current.dependencies) -join "`n"
    Assert ($report -match '安装时间: 2026-12-02 14:35:10 本机（UTC\+10:00） / 2026-12-02 04:35:10Z') 'report install time in local and UTC'
    Assert ($report -match '类型: 合测包（主干 \+ T-103, T-104' -and $report -match "来源: combo/public-20261203-1 @ $($combo.Substring(0, 12))（dirty: false）") 'report kind and source'
    Assert ($report -match '版本: Crucible Unlock 0\.11\.5-combo\.20261203-1 · NRFW Necromancy') 'report versions'
    Assert ($report -match '包含工单（相对 main）: T-103, T-104' -and $report -match '依赖: 已满足') 'report tickets and dependencies'
    Assert ($report -match '覆盖: 会话 agent-a' -and $report -match '试玩槽: 已占用' -and $report -match '回滚: 备份 install-20261202T043510Z-public') 'report overwrite, slot and backup name'
    Assert ($report -notmatch '/backups/') 'report keeps local paths out'
    $trunkReport = (Format-NrfwInstallReport $trunkState public $zone) -join "`n"
    Assert ($trunkReport -match '类型: 主干 main 最新' -and $trunkReport -match '无额外工单（就是 main 最新）' -and $trunkReport -match '依赖: 无' -and $trunkReport -match '试玩槽: 已试玩') 'trunk report'
    $missingReport = (Format-NrfwInstallReport $state public $zone @(Test-NrfwDependencies @('T-103') @{ 'T-103' = @('T-104') } $parsed)) -join "`n"
    Assert ($missingReport -match '依赖: 未满足 → T-103 依赖 T-104') 'report shows unmet dependencies'
    Assert ((Format-NrfwInstallReport $null excavation $zone) -join "`n" -match '挖掘线[\s\S]*没有安装记录') 'report without an install record'
    $oldState = @{ line = 'public'; current = @{ ref = 't/T-103-open'; commit = $t103; installedUtc = '2026-12-01T00:00:00Z'; session = 'old'; tickets = @('T-103'); dlls = @() } }
    Assert ((Format-NrfwInstallReport $oldState public $zone) -join "`n" -match '依赖: 未记录（这次安装早于依赖检查）') 'old record without dependencies is not reported as none'
    $noRef = @{ line = 'public'; current = @{ installedUtc = '2026-12-01T00:00:00Z'; session = 'old'; dlls = @() } }
    Assert ((Format-NrfwInstallReport $noRef public $zone) -join "`n" -match '类型: 来源未记录') 'record without a ref'
    $rollbackState = @{ line = 'public'; current = @{ ref = 'main'; action = 'rollback'; rollbackOf = '/backups/install-20261201T000000Z-public'; installedUtc = '2026-12-02T00:00:00Z'; session = 'r'; dlls = @() } }
    $rollbackReport = (Format-NrfwInstallReport $rollbackState public $zone) -join "`n"
    Assert ($rollbackReport -match '类型: 回滚（恢复到备份 install-20261201T000000Z-public）' -and $rollbackReport -match '试玩槽: 空') 'rollback report'

    # The status script draws the tree without a lines config (install markers skipped).
    $tools = Join-Path $repo 'tools'
    [IO.Directory]::CreateDirectory($tools) | Out-Null
    Copy-Item "$sourceTools/NrfwInstall.*.ps1", "$sourceTools/NrfwGameplay.ps1", "$sourceTools/NrfwTicketSnapshot.ps1", "$sourceTools/nrfw-status.ps1" -Destination $tools
    $cli = (& "$tools/nrfw-status.ps1" -Tree -LinesConfig (Join-Path $root 'missing.json') 3>$null) -join "`n"
    Assert ($cli -match '公开线 public · 主干 main' -and $cli -match '挖掘线 excavation · 主干 excavation' -and $cli -match 'combo/public-20261203-1') 'nrfw-status -Tree without config'
    $cli = (& "$tools/nrfw-status.ps1" -Tree -Line excavation -All -LinesConfig (Join-Path $root 'missing.json') 3>$null) -join "`n"
    Assert ($cli -notmatch '公开线' -and $cli -match 'x/T-105-dig') 'nrfw-status -Tree -Line excavation'

    # Script parameters are case-insensitive variables: a local `$report = …` would overwrite the -Report switch.
    foreach ($script in 'nrfw-status.ps1', 'nrfw-install.ps1') {
        $ast = [Management.Automation.Language.Parser]::ParseFile((Join-Path $sourceTools $script), [ref]$null, [ref]$null)
        $params = @($ast.ParamBlock.Parameters | Where-Object { $_.StaticType -eq [switch] } | ForEach-Object { $_.Name.VariablePath.UserPath })
        $clash = @($ast.FindAll({ param($n) $n -is [Management.Automation.Language.AssignmentStatementAst] -and $n.Left -is [Management.Automation.Language.VariableExpressionAst] }, $false) |
            Where-Object { $_.Left.VariablePath.UserPath -in $params } |
            ForEach-Object { $_.Left.VariablePath.UserPath })
        Assert ($clash.Count -eq 0) "$script does not reuse a switch parameter name as a local variable ($($clash -join ', '))"
    }

    # After migration, GitHub's current labels cannot move code into an earlier build.
    G @('switch', '-q', 'main') | Out-Null
    $oldBoardTip = @(G @('rev-parse', 'HEAD'))[0]
    Put "$repo/docs/tickets/BOARD.md" "<!-- nrfw:github-board public -->`n<!-- nrfw:legacy-board $oldBoardTip -->"
    $before = Commit 'Switch to GitHub board'
    $delivery = Commit 'T-130: squashed delivery'
    Ticket 'T-131' 'T-132'
    Ticket 'T-133' 'T-134'
    $preMerge = Commit 'T-131: needs T-132'
    G @('switch', '-qc', 't/T-132-deleted') | Out-Null
    Put "$repo/dependency.txt" 'fixture'
    $null = Commit 'T-132: dependency work'
    G @('switch', '-q', 'main') | Out-Null
    G @('merge', '-q', '--no-ff', '-m', 'Merge pull request #132 from fixture/t/T-132-needs-T-134', 't/T-132-deleted') | Out-Null
    G @('branch', '-d', 't/T-132-deleted') | Out-Null
    $postMerge = @(G @('rev-parse', 'HEAD'))[0]
    Put "$repo/docs/tickets/BOARD.md" $board
    $legacyBoardCommit = Commit 'Legacy board with no T-132 row'
    $previousLocalData = $env:LOCALAPPDATA
    try {
        $env:LOCALAPPDATA = Join-Path $root 'fixture-local-data'
        $row = @{ id='T-130'; issue=130; title='T-130 fixture'; labels=@('line:public','已验证'); state='closed'; commits=@($delivery) }
        $withdrawn = @{ id='T-108'; issue=108; title='T-108 fixture'; labels=@('line:public'); state='closed'; commits=@($oldBoardTip) }
        $snapshot = @{ schemaVersion=1; line='public'; updatedUtc='2026-12-02T00:00:00Z'; tickets=@($row,$withdrawn) }
        Put "$env:LOCALAPPDATA/NRFW/ticket-snapshots/public.json" ($snapshot | ConvertTo-Json -Depth 5)
        $earlier = Get-NrfwTicketBoard $repo $before
        $later = Get-NrfwTicketBoard $repo $delivery
        Assert ($earlier['T-101'].category -eq 'merged') 'pre-migration historical merge records survive'
        Assert (-not $earlier.ContainsKey('T-130')) 'current verification cannot satisfy a build before its delivery'
        Assert ($later['T-130'].category -eq 'verified') 'offline snapshot with reachable local delivery'
        $dependency = @(Test-NrfwDependencies @('T-131') @{ 'T-131'=@('T-108') } $later $later @{ 'T-108'='full' } @{ 'T-108'=$true })
        Assert ($later['T-108'].category -eq 'shelved' -and -not $dependency[0].satisfied) 'withdrawn delivery stays shelved even when its original merge is reachable'
        $post = @(Get-NrfwDependencyChecks $repo $postMerge @{} @('T-131') $postMerge)
        Assert ($post[0].satisfied -and $post[0].how -eq 'trunk-merged') 'same-line merge satisfies a dependency absent from the snapshot after its branch is deleted'
        $incidental = @(Get-NrfwDependencyChecks $repo $postMerge @{} @('T-133') $postMerge)
        Assert (-not $incidental[0].satisfied -and $incidental[0].how -eq 'missing') 'a ticket mentioned in a PR branch slug cannot satisfy a dependency'
        $pre = @(Get-NrfwDependencyChecks $repo $postMerge @{} @('T-131') $preMerge)
        Assert (-not $pre[0].satisfied -and $pre[0].how -eq 'not-synced') 'deleted dependency branch still requires synchronizing past its merge'
        $cachePath = "$env:LOCALAPPDATA/NRFW/ticket-snapshots/public.json"
        Put $cachePath '{broken'
        $post = @(Get-NrfwDependencyChecks $repo $postMerge @{} @('T-131') $postMerge 3>$null)
        Assert ($post[0].satisfied) 'unreadable cache does not prevent checking dependencies from history'
        $legacy = @(Get-NrfwDependencyChecks $repo $legacyBoardCommit @{} @('T-131') $legacyBoardCommit)
        Assert ($legacy[0].satisfied -and $legacy[0].how -eq 'trunk-merged') 'history also covers a missing dependency on a line still using the old board'
    } finally { $env:LOCALAPPDATA = $previousLocalData }

    "PASS: $script:passed NRFW tree/report assertions, 0 failed (temporary git repository)."
    # Ancestry probes end on `git merge-base --is-ancestor` exit code 1 by design; don't let it read as a failure.
    $global:LASTEXITCODE = 0
} finally {
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
