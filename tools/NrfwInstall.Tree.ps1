# T-075: branch tree, ticket board and dependency checks, read only from local git.
# Pure git reads: no network, no game files, no hashing. Every function takes the repository explicitly.

$NrfwTreeTicketPattern = 'T-\d{3,}(?!\d)'
$script:NrfwEncodingWarned = $false
$script:NrfwBranchLineCache = @{}

# Scope repeated tree reads to a caller-owned, immutable repository snapshot.
# Normal status and install calls do not opt in. Never cache a test result.
function Invoke-NrfwGitLines([string]$Repo, [string[]]$Arguments, [switch]$Optional) {
    if (Test-Path variable:NrfwTreeReadSnapshot) {
        if ($NrfwTreeReadSnapshot.Root -ceq $Repo) {
            $key = ($Arguments + [string]$Optional.IsPresent) -join [char]0
            if (!$NrfwTreeReadSnapshot.Reads.ContainsKey($key)) {
                $NrfwTreeReadSnapshot.Reads[$key] = Read-NrfwGitLines $Repo $Arguments -Optional:$Optional
            }
            $global:LASTEXITCODE = 0
            return ,$NrfwTreeReadSnapshot.Reads[$key]
        }
    }
    Read-NrfwGitLines $Repo $Arguments -Optional:$Optional
}

function Read-NrfwGitLines([string]$Repo, [string[]]$Arguments, [switch]$Optional) {
    $previous = $null
    try { $previous = [Console]::OutputEncoding; [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false) }
    catch {
        $previous = $null
        if (-not $script:NrfwEncodingWarned) {
            $script:NrfwEncodingWarned = $true
            Write-Warning "Could not switch git output to UTF-8 ($($_.Exception.Message)); Chinese board and ticket text may be misread."
        }
    }
    try {
        $out = & git -C $Repo @Arguments 2>$null
        $code = $LASTEXITCODE
    } finally {
        if ($previous) { try { [Console]::OutputEncoding = $previous } catch { } }
    }
    if ($code -ne 0) {
        if ($Optional) { $global:LASTEXITCODE = 0; return }   # an expected miss is not a failure for callers
        throw "Git failed: $($Arguments -join ' ')"
    }
    # Keep one-line output as an array so callers can index lines, not characters.
    return , @($out | ForEach-Object { "$_" })
}

function Test-NrfwGitAncestor([string]$Repo, [string]$Ancestor, [string]$Descendant) {
    if ((Test-Path variable:NrfwTreeReadSnapshot) -and $NrfwTreeReadSnapshot.Root -ceq $Repo) {
        $key = "ancestor:$Ancestor $Descendant"
        if (!$NrfwTreeReadSnapshot.Reads.ContainsKey($key)) {
            $NrfwTreeReadSnapshot.Reads[$key] = Test-NrfwGitAncestorDirect $Repo $Ancestor $Descendant
        }
        $global:LASTEXITCODE = 0
        return $NrfwTreeReadSnapshot.Reads[$key]
    }
    Test-NrfwGitAncestorDirect $Repo $Ancestor $Descendant
}

function Test-NrfwGitAncestorDirect([string]$Repo, [string]$Ancestor, [string]$Descendant) {
    & git -C $Repo merge-base --is-ancestor $Ancestor $Descendant 2>$null
    $code = $LASTEXITCODE
    # Exit code 1 means "not an ancestor"; don't leave it behind for callers that check LASTEXITCODE.
    $global:LASTEXITCODE = 0
    if ($code -eq 0) { return $true }
    if ($code -eq 1) { return $false }
    throw "Could not compare ancestry: $Ancestor $Descendant"
}

function Get-NrfwTrunkName([string]$Line) {
    if ($Line -eq 'excavation') { 'excavation' } else { 'main' }
}

function Resolve-NrfwBranch([string]$Repo, [string]$Name) {
    foreach ($ref in "refs/heads/$Name", "refs/remotes/origin/$Name") {
        $commit = Invoke-NrfwGitLines $Repo @('rev-parse', '--verify', '--quiet', "$ref^{commit}") -Optional
        if ($commit) { return @{ name = $Name; ref = $ref; commit = $commit[0] } }
    }
}

function Get-NrfwTicketIds([string[]]$Texts) {
    @(foreach ($text in $Texts) {
        foreach ($m in [regex]::Matches("$text", $NrfwTreeTicketPattern)) { $m.Value }
    }) | Sort-Object -Unique
}

function Get-NrfwBuildKind([string]$Line, [string]$Ref, [string]$Action) {
    if ($Action -eq 'rollback') { return 'rollback' }
    if (-not $Ref) { return 'other' }
    if ($Ref -ceq (Get-NrfwTrunkName $Line)) { return 'trunk' }
    if ($Ref -cmatch '^combo/') { return 'combo' }
    if ($Ref -cmatch '^[tx]/T-\d{3,}') { return 'ticket' }
    'other'
}

function Get-NrfwBoardCategory([string]$Section) {
    switch -Regex ($Section) {
        '^试玩验证通过|^已验证' { return 'verified' }
        '^已合入' { return 'merged' }
        '^搁置' { return 'shelved' }
        '^(待审批|待做|进行中|测试中|待合入)' { return 'open' }
    }
    'unknown'
}

$NrfwBoardRank = @{ unknown = 0; open = 1; shelved = 2; merged = 3; verified = 4 }

function ConvertFrom-NrfwBoard([string[]]$Lines) {
    $board = @{}
    $section = $null
    foreach ($line in $Lines) {
        if ($line -match '^##\s+(?<name>[^（(]+)') { $section = $Matches.name.Trim(); continue }
        if (-not $section) { continue }
        if ($line -match '^\|\s*\[(?<id>T-\d{3,})\]') {
            $id = $Matches.id
            $category = Get-NrfwBoardCategory $section
            # A ticket listed twice (a leftover row) takes its most advanced section.
            if (-not $board.ContainsKey($id) -or $NrfwBoardRank[$category] -gt $NrfwBoardRank[$board[$id].category]) {
                $board[$id] = @{ section = $section; category = $category }
            }
        }
    }
    $board
}

function Get-NrfwTicketBoard([string]$Repo, [string]$TrunkCommit) {
    if (-not $TrunkCommit) { return @{} }
    $text = Invoke-NrfwGitLines $Repo @('show', "${TrunkCommit}:docs/tickets/BOARD.md") -Optional
    $marker = $text -cmatch '^<!-- nrfw:github-board (public|excavation) -->$'
    $board = ConvertFrom-NrfwBoard $text
    if ($marker) {
        $line = ($marker[0] -split ' ')[2]
        $reachable = Get-NrfwFirstParentSet $Repo $TrunkCommit @{}
        $legacy = $text -cmatch '^<!-- nrfw:legacy-board ([0-9a-f]{40}) -->$'
        if ($legacy) {
            $baseline = ($legacy[0] -split ' ')[2]
            if ($reachable.Contains($baseline)) {
                $old = Invoke-NrfwGitLines $Repo @('show', "${baseline}:docs/tickets/BOARD.md") -Optional
                $board = ConvertFrom-NrfwBoard $old
            }
        }
    }
    . (Join-Path $PSScriptRoot 'NrfwTicketSnapshot.ps1')
    # A stale snapshot or legacy table can omit a merge whose ticket branch is already gone.
    $history = Get-NrfwTicketMergeHistory $Repo $TrunkCommit
    foreach ($id in $history.Keys) {
        if ($board[$id].category -notin 'merged', 'verified', 'shelved') {
            $board[$id] = @{ category = 'merged'; section = '已合入' }
        }
    }
    if (-not $marker) { return $board }
    $snapshot = Get-NrfwTicketSnapshot -Line $line
    foreach ($ticket in $snapshot.tickets) {
        # A later withdrawal leaves the original merge in first-parent history.
        if ('搁置' -in $ticket.labels -or ($board[$ticket.id].category -eq 'shelved' -and $ticket.state -eq 'closed' -and '已验证' -notin $ticket.labels)) {
            $board[$ticket.id] = @{ category = 'shelved'; section = '搁置' }
            continue
        }
        # A label alone cannot satisfy an install dependency at a historical fork.
        if ($ticket.commits.Count) {
            $missing = @($ticket.commits | Where-Object { -not $reachable.Contains($_) })
            if ($missing.Count) { $board.Remove($ticket.id); continue }
            $verified = (Get-NrfwTicketStage $ticket) -eq '已验证'
            $board[$ticket.id] = if ($verified) { @{ category = 'verified'; section = '已验证' } }
                                 else { @{ category = 'merged'; section = '已合入' } }
        } elseif ($board[$ticket.id].category -notin 'merged', 'verified') {
            $stage = @($ticket.labels | Where-Object { $_ -in '待审批','待做','进行中','待合入','搁置' })
            if ($stage.Count -eq 1) {
                $board[$ticket.id] = @{ category = (Get-NrfwBoardCategory $stage[0]); section = $stage[0] }
            }
        }
    }
    return $board
}

function ConvertFrom-NrfwTicketDependencies([string]$Ticket, [string[]]$Lines) {
    foreach ($line in $Lines) {
        if ($line -match '^\|\s*依赖\s*\|(?<value>.*)\|\s*$' -or $line -match '^\s*[-*]\s*依赖\s*[:：为](?<value>[^。]*)') {
            # Text in brackets is a reason or a remark, e.g. 「无（相关 T-066）」 or 「T-041（要用它的格式）」.
            $value = $Matches.value -replace '（[^）]*）', ' ' -replace '\([^)]*\)', ' '
            return @(Get-NrfwTicketIds @($value) | Where-Object { $_ -ne $Ticket })
        }
        if ($line -match '^##\s') { break }
    }
    @()
}

function Get-NrfwTicketDependencies([string]$Repo, [string]$Ticket, [string[]]$Commits) {
    # Union of every copy (the branch's and the trunk's): a 依赖 added on the trunk after the fork still counts.
    @(foreach ($commit in $Commits | Where-Object { $_ } | Select-Object -Unique) {
        $text = Invoke-NrfwGitLines $Repo @('show', "${commit}:docs/tickets/$Ticket.md") -Optional
        if ($text) { ConvertFrom-NrfwTicketDependencies $Ticket $text }
    }) | Sort-Object -Unique
}

function Get-NrfwFirstParentSet([string]$Repo, [string]$TrunkCommit, [hashtable]$Cache) {
    $set = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    if (-not $TrunkCommit) { return , $set }
    $key = "first-parent:$TrunkCommit"
    if ($Cache -and $Cache.ContainsKey($key)) { return , $Cache[$key] }
    $lines = Invoke-NrfwGitLines $Repo @('rev-list', '--first-parent', $TrunkCommit)
    foreach ($c in $lines) { $null = $set.Add($c) }
    if ($Cache) { $Cache[$key] = $set }
    return , $set
}

function Get-NrfwCommitSet([string]$Repo, [string[]]$Arguments, [string]$Key, [hashtable]$Cache) {
    # rev-list output as a set, cached by $Key.
    if ($Cache -and $Cache.ContainsKey($Key)) { return , $Cache[$Key] }
    $set = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    $lines = Invoke-NrfwGitLines $Repo $Arguments -Optional
    foreach ($c in $lines) { if ($c) { $null = $set.Add($c) } }
    if ($Cache) { $Cache[$Key] = $set }
    return , $set
}

function Get-NrfwOwnCommits([string]$Repo, $Ref, [string]$TrunkCommit, $Refs, [hashtable]$Cache) {
    # The ticket branch's own commits: not trunk history, not merges (syncs), and not commits that came from another
    # ticket branch it was forked from or merged in (that branch's tip is an ancestor of this tip). When some of what is
    # left carries the branch's ticket id in its title (the repo's "T-0xx: ..." convention), only those count.
    $key = "own:${TrunkCommit}:$($Ref.name):$($Ref.commit)"
    if ($Cache -and $Cache.ContainsKey($key)) { return , $Cache[$key] }
    $id = @(Get-NrfwTicketIds @($Ref.name))[0]
    $exclude = @()
    if ($TrunkCommit) { $exclude += "^$TrunkCommit" }
    $merged = Invoke-NrfwGitLines $Repo @('for-each-ref', '--merged', $Ref.commit, '--format=%(refname)%09%(objectname)', 'refs/heads/t', 'refs/heads/x', 'refs/remotes/origin/t', 'refs/remotes/origin/x') -Optional
    foreach ($row in $merged) {
        $parts = "$row" -split "`t", 2
        if ($parts.Count -lt 2 -or $parts[1] -ieq $Ref.commit) { continue }
        $otherId = @(Get-NrfwTicketIds @($parts[0]))[0]
        if (-not $otherId -or $otherId -ceq $id) { continue }
        $exclude += "^$($parts[1])"
    }
    $rows = Invoke-NrfwGitLines $Repo (@('rev-list', '--no-merges', '--format=%H%x09%s', $Ref.commit) + $exclude) -Optional
    $all = @(); $titled = @()
    foreach ($row in $rows) {
        if ("$row" -like 'commit *') { continue }
        $parts = "$row" -split "`t", 2
        if ($parts[0] -notmatch '^[0-9a-f]{40}$') { continue }
        $all += $parts[0]
        if ($id -and $parts.Count -gt 1 -and $parts[1] -cmatch "$([regex]::Escape($id))(?!\d)") { $titled += $parts[0] }
    }
    $set = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($c in $(if ($titled.Count) { $titled } else { $all })) { $null = $set.Add($c) }
    if ($Cache) { $Cache[$key] = $set }
    return , $set
}

function Test-NrfwOwnCommitsIn([string]$Repo, $Ref, [string]$Build, [string]$TrunkCommit, $Refs, [hashtable]$Cache) {
    # Does $Build contain at least one of the ticket branch's own commits? Set intersection, so it does not depend on
    # which merge base git picks when the branch and the build have both synced the trunk.
    $own = Get-NrfwOwnCommits $Repo $Ref $TrunkCommit $Refs $Cache
    if (-not $own.Count) { return $false }
    $exclude = if ($TrunkCommit) { @("^$TrunkCommit") } else { @() }
    $inBuild = Get-NrfwCommitSet $Repo (@('rev-list', $Build) + $exclude) "build:${TrunkCommit}:${Build}" $Cache
    foreach ($c in $own) { if ($inBuild.Contains($c)) { return $true } }
    $false
}

function Test-NrfwDependencies([string[]]$Tickets, [hashtable]$DependencyMap, [hashtable]$BaseBoard, [hashtable]$TipBoard = @{}, [hashtable]$InBuild = @{}, [hashtable]$InTrunk = @{}) {
    # A dependency is satisfied only when its code is in this build's own history:
    # - BaseBoard (the trunk board at the build's fork point) lists it as merged or verified; or
    # - one of its ticket branch tips is an ancestor of the build (InBuild), already in the trunk (InTrunk) or not.
    # TipBoard/InTrunk without InBuild means merged into the trunk after this branch forked: not synced, not satisfied.
    foreach ($ticket in $Tickets | Sort-Object -Unique) {
        foreach ($dep in @($DependencyMap[$ticket]) | Where-Object { $_ } | Sort-Object -Unique) {
            $base = $BaseBoard[$dep].category
            $tip = $TipBoard[$dep].category
            $how = if ($tip -eq 'shelved' -or $base -eq 'shelved') { 'shelved' }
            elseif ($base -eq 'verified') { 'trunk-verified' }
            elseif ($base -eq 'merged') { 'trunk-merged' }
            elseif ($InBuild[$dep]) { if ($InTrunk[$dep]) { 'trunk-merged' } elseif ('partial' -eq $InBuild[$dep]) { 'included-older' } else { 'included' } }
            elseif ($tip -in 'merged', 'verified' -or $InTrunk[$dep]) { 'not-synced' }
            else { 'missing' }
            $section = $BaseBoard[$dep].section ?? $TipBoard[$dep].section
            @{ ticket = $ticket; dependency = $dep; satisfied = $how -in 'trunk-verified', 'trunk-merged', 'included', 'included-older'; how = $how; boardSection = $section }
        }
    }
}

function Get-NrfwBoardAt([string]$Repo, [string]$Commit, [hashtable]$Cache) {
    if (-not $Commit) { return @{} }
    if ($Cache -and $Cache.ContainsKey("board:$Commit")) { return $Cache["board:$Commit"] }
    $board = Get-NrfwTicketBoard $Repo $Commit
    if ($Cache) { $Cache["board:$Commit"] = $board }
    $board
}

function Get-NrfwDependencyChecks([string]$Repo, [string]$TrunkCommit, $Refs, [string[]]$Tickets, [string]$SourceCommit, [hashtable]$Cache = @{}) {
    if (-not $Tickets.Count -or -not $SourceCommit) { return @() }
    $map = @{}
    foreach ($ticket in $Tickets) { $map[$ticket] = @(Get-NrfwTicketDependencies $Repo $ticket @($SourceCommit, $TrunkCommit)) }
    $deps = @($map.Values | ForEach-Object { $_ } | Where-Object { $_ } | Sort-Object -Unique)
    if (-not $deps.Count) { return @() }
    $fork = if ($TrunkCommit) { Invoke-NrfwGitLines $Repo @('merge-base', $TrunkCommit, $SourceCommit) -Optional }
    $baseBoard = if ($fork) { Get-NrfwBoardAt $Repo $fork[0] $Cache } else { @{} }
    $tipBoard = Get-NrfwBoardAt $Repo $TrunkCommit $Cache
    $firstParent = Get-NrfwFirstParentSet $Repo $TrunkCommit $Cache
    $inBuild = @{}; $inTrunk = @{}
    foreach ($dep in $deps) {
        foreach ($r in @($Refs.Values | Where-Object { $_.name -cmatch "^[tx]/$([regex]::Escape($dep))(-|$)" })) {
            if ($firstParent.Contains($r.commit)) { continue }   # no commits of its own yet
            if (Test-NrfwGitAncestor $Repo $r.commit $SourceCommit) { $inBuild[$dep] = 'full' }
            elseif (-not $inBuild[$dep] -and (Test-NrfwOwnCommitsIn $Repo $r $SourceCommit $TrunkCommit $Refs $Cache)) { $inBuild[$dep] = 'partial' }
            if ($TrunkCommit -and (Test-NrfwGitAncestor $Repo $r.commit $TrunkCommit)) { $inTrunk[$dep] = $true }
        }
    }
    @(Test-NrfwDependencies $Tickets $map $baseBoard $tipBoard $inBuild $inTrunk)
}

function Get-NrfwTicketGraph([string]$Repo, [string]$TrunkCommit, $Refs) {
    # One walk for all ticket tips. A missing node is on trunk only if the
    # complete walk succeeded. Large or nonstandard histories use direct Git.
    $tips = @($Refs.Values | Where-Object name -CMatch '^[tx]/' | ForEach-Object commit | Sort-Object -Unique)
    if (!$TrunkCommit -or !$tips.Count -or $tips.Count -gt 400) { return }
    $rows = Invoke-NrfwGitLines $Repo (@('rev-list','--parents','--topo-order','--reverse','--max-count=5001') + $tips + "^$TrunkCommit") -Optional
    if (!$rows -or $rows.Count -gt 5000) { return }
    $parents = [ordered]@{}
    foreach ($row in $rows) {
        if ($row -notmatch '^[0-9a-f]{40}( [0-9a-f]{40})*$') { return }
        $id, $rest = $row.Split(' ')
        $parents[$id] = @($rest | Where-Object { $_ })
    }
    $parents
}

function Get-NrfwComboMembers([string]$Repo, [string]$ComboCommit, [string]$TrunkCommit, $Refs, [hashtable]$Cache = @{}) {
    # Open ticket branches the combo contains commits of, even if the branch moved on after the combo was built.
    # Branches the trunk board lists as merged or verified are not open, even when old rewritten history makes git disagree.
    $board = Get-NrfwBoardAt $Repo $TrunkCommit $Cache
    $graph = Get-NrfwTicketGraph $Repo $TrunkCommit $Refs
    if ($graph) {
        $inCombo = Get-NrfwCommitSet $Repo @('rev-list',$ComboCommit,"^$TrunkCommit") "build:${TrunkCommit}:${ComboCommit}" $Cache
        # Parents precede their children. No common commit outside trunk
        # means no possible ticket contribution, even from a stacked branch.
        $overlap = @{}
        foreach ($node in $graph.Keys) {
            $overlap[$node] = $inCombo.Contains($node) -or ($graph[$node] | Where-Object { $overlap[$_] })
        }
    }
    @(foreach ($r in $Refs.Values) {
        if ($r.name -cnotmatch '^[tx]/') { continue }
        $id = @(Get-NrfwTicketIds @($r.name))[0]
        if ($id -and $board[$id].category -in 'merged', 'verified') { continue }
        if ($graph) {
            if (!$overlap[$r.commit]) { continue }
            # A single non-merge commit above trunk is its branch's only
            # possible own commit. Stacked branches still need the full rules.
            $parents = $graph[$r.commit]
            if ($parents.Count -eq 0 -or ($parents.Count -eq 1 -and !$graph.Contains($parents[0]))) {
                if ($inCombo.Contains($r.commit)) { $r.name }
                continue
            }
        } elseif ($TrunkCommit -and (Test-NrfwGitAncestor $Repo $r.commit $TrunkCommit)) { continue }
        if (Test-NrfwOwnCommitsIn $Repo $r $ComboCommit $TrunkCommit $Refs $Cache) { $r.name }
    }) | Sort-Object
}

function Get-NrfwBuildTickets([string]$Repo, [string]$Line, [string]$SourceRef, [string]$SourceCommit, [string]$TrunkCommit, $Refs) {
    # Same ticket set as the branch tree: a ticket branch is its own ticket; a combo is the open ticket branches it
    # contains. Ticket numbers merely mentioned in commit titles do not count.
    switch (Get-NrfwBuildKind $Line $SourceRef install) {
        'ticket' { return @(Get-NrfwTicketIds @($SourceRef)) }
        'combo' {
            if (-not $SourceCommit) { return @() }
            return @(Get-NrfwTicketIds (@(Get-NrfwComboMembers $Repo $SourceCommit $TrunkCommit $Refs) + @($SourceRef)))
        }
    }
    @()
}

function Get-NrfwBuildDependencies([string]$Repo, [string]$Line, [string]$SourceRef, [string]$SourceCommit) {
    if (-not $SourceRef -or -not $SourceCommit) { return @() }
    # Get-NrfwBuildTickets has no outstanding ticket set for a trunk.
    if ($SourceRef -ceq (Get-NrfwTrunkName $Line)) { return @() }
    $trunk = Resolve-NrfwBranch $Repo (Get-NrfwTrunkName $Line)
    $refs = Get-NrfwBranchRefs $Repo
    $tickets = @(Get-NrfwBuildTickets $Repo $Line $SourceRef $SourceCommit $trunk.commit $refs)
    @(Get-NrfwDependencyChecks $Repo $trunk.commit $refs $tickets $SourceCommit)
}

function Format-NrfwDependencyText($Check) {
    $how = switch ($Check.how) {
        'trunk-verified' { '已在主干并验证' }
        'trunk-merged' { '已合入主干' }
        'included' { '随本次一起安装' }
        'included-older' { '随本次一起安装（包含它较早的提交，不是该分支最新）' }
        'not-synced' { '已合入主干，但这个分支还没同步主干（先同步主干再装）' }
        'shelved' { '工单已搁置，请核对其撤出记录' }
        default { '未合入主干，也不在本次安装里' }
    }
    "$($Check.ticket) 依赖 $($Check.dependency)：$how"
}

function Get-NrfwBranchLine([string]$Repo, [string]$Name, [string]$Tip, [string]$MainCommit, [string]$ExcavationCommit) {
    if ($Name -cmatch '^combo/excavation-') { return 'excavation' }
    if ($Name -ceq 'main' -or $Name -cmatch '^combo/') { return 'public' }
    if ($Name -ceq 'excavation' -or $Name -cmatch '^(excavation/|x/)') { return 'excavation' }
    if (-not $ExcavationCommit -or -not $MainCommit) { return 'public' }
    $key = "$Repo|$Tip|$MainCommit|$ExcavationCommit"
    if ($script:NrfwBranchLineCache.ContainsKey($key)) { return $script:NrfwBranchLineCache[$key] }
    $base = Invoke-NrfwGitLines $Repo @('merge-base', $Tip, $ExcavationCommit) -Optional
    $result = if (-not $base) { 'public' } elseif (Test-NrfwGitAncestor $Repo $base[0] $MainCommit) { 'public' } else { 'excavation' }
    $script:NrfwBranchLineCache[$key] = $result
    $result
}

function Get-NrfwBranchRefs([string]$Repo) {
    $branches = [ordered]@{}
    $rows = Invoke-NrfwGitLines $Repo @('for-each-ref', '--format=%(refname)%09%(objectname)%09%(committerdate:iso-strict)%09%(subject)', 'refs/heads', 'refs/remotes/origin')
    foreach ($row in $rows) {
        $parts = $row -split "`t", 4
        if ($parts.Count -lt 3) { continue }
        $ref = $parts[0]
        $name = if ($ref -like 'refs/heads/*') { $ref.Substring(11) } elseif ($ref -like 'refs/remotes/origin/*') { $ref.Substring(20) } else { continue }
        if ($name -ceq 'HEAD') { continue }
        if ($name -cnotmatch '^([tx]/T-\d{3,}|combo/)') { continue }
        $local = $ref -like 'refs/heads/*'
        if ($branches.Contains($name) -and -not $local) { continue }
        $branches[$name] = @{ name = $name; ref = $ref; commit = $parts[1]; date = $parts[2]; subject = if ($parts.Count -gt 3) { $parts[3] } else { '' }; local = $local }
    }
    $branches
}

function Get-NrfwInstalledMarker($State, [string]$Line) {
    $current = $State.current
    if (-not $State -or -not $current -or $State.line -ne $Line) { return }
    @{
        ref = $current.ref; commit = $current.commit; installedUtc = $current.installedUtc; session = $current.session
        tickets = @($current.tickets); playtested = [bool]$current.playtested; action = $current.action
        kind = Get-NrfwBuildKind $Line $current.ref $current.action
    }
}

function Get-NrfwTreeModel([string]$Repo, [string]$Line, $State, [switch]$All) {
    $trunkName = Get-NrfwTrunkName $Line
    $main = Resolve-NrfwBranch $Repo 'main'
    $dig = Resolve-NrfwBranch $Repo 'excavation'
    $trunk = if ($Line -eq 'excavation') { $dig } else { $main }
    $installed = Get-NrfwInstalledMarker $State $Line
    $model = @{ line = $Line; trunk = $null; branches = @(); installed = $installed; hidden = 0; warnings = @(); expanded = [bool]$All }
    if (-not $trunk) {
        $model.warnings += "找不到主干 $trunkName（本地和 origin 都没有）"
        return $model
    }
    $trunkInfo = Invoke-NrfwGitLines $Repo @('log', '-1', '--format=%cI%x09%s', $trunk.commit)
    $parts = $trunkInfo[0] -split "`t", 2
    $model.trunk = @{ name = $trunkName; commit = $trunk.commit; date = $parts[0]; subject = $parts[1]; installedHere = $installed -and $installed.ref -ceq $trunkName }
    $board = Get-NrfwTicketBoard $Repo $trunk.commit
    $refs = Get-NrfwBranchRefs $Repo
    $candidates = @(foreach ($b in $refs.Values) {
        $b.line = Get-NrfwBranchLine $Repo $b.name $b.commit $main.commit $dig.commit
        if ($b.line -eq $Line) { $b }
    })
    $treeCache = @{}
    $firstParent = Get-NrfwFirstParentSet $Repo $trunk.commit $treeCache
    foreach ($b in $candidates) {
        # A branch with no commits of its own sits on the trunk's first-parent chain: it is not "merged".
        $b.merged = -not $firstParent.Contains($b.commit) -and (Test-NrfwGitAncestor $Repo $b.commit $trunk.commit)
    }
    foreach ($b in $candidates) {
        $b.kind = if ($b.name -cmatch '^combo/') { 'combo' } else { 'ticket' }
        $own = @(Get-NrfwTicketIds @($b.name))
        # A ticket branch is its own ticket; only combos collect tickets from their commits (like the installer does).
        $b.tickets = if ($b.kind -eq 'ticket' -and $own.Count) { $own }
        elseif ($b.merged) { $own }
        else { @(Get-NrfwTicketIds (@($b.name) + @(Invoke-NrfwGitLines $Repo @('log', '--no-merges', '--format=%s', "$($trunk.commit)..$($b.commit)")))) }
        if (-not $b.merged) {
            $counts = (Invoke-NrfwGitLines $Repo @('rev-list', '--left-right', '--count', "$($trunk.commit)...$($b.commit)"))[0] -split '\s+'
            $b.behind = [int]$counts[0]; $b.ahead = [int]$counts[1]
            $fork = Invoke-NrfwGitLines $Repo @('merge-base', $trunk.commit, $b.commit) -Optional
            $b.fork = if ($fork) { $fork[0] } else { $null }
        } else { $b.ahead = 0; $b.behind = $null; $b.fork = $null }
        $b.members = @()
        if ($b.kind -eq 'combo') {
            $b.members = @(Get-NrfwComboMembers $Repo $b.commit $trunk.commit $refs $treeCache)
            $b.tickets = @(Get-NrfwTicketIds (@($b.tickets) + @($b.members)))
        }
        $statusTickets = if ($b.kind -eq 'ticket' -and $own.Count) { $own } else { $b.tickets }
        $categories = @($statusTickets | ForEach-Object { $board[$_].category } | Where-Object { $_ })
        $b.boardKnown = [bool]$categories.Count
        # The board wins when it says merged but the branch is not an ancestor (rewritten history or later commits).
        $b.boardMerged = -not $b.merged -and $b.kind -eq 'ticket' -and $categories.Count -and
            @($categories | Where-Object { $_ -notin 'merged', 'verified' }).Count -eq 0
        $b.status = if ($b.kind -eq 'combo') { if ($b.merged) { 'combo-merged' } else { 'combo' } }
        elseif ($categories -contains 'shelved') { 'shelved' }
        elseif ($b.merged -or $b.boardMerged) {
            if ($categories.Count -and @($categories | Where-Object { $_ -ne 'verified' }).Count -eq 0) { 'verified' }
            elseif ($categories -contains 'merged' -or $categories -contains 'verified') { 'merged' }
            else { 'merged-untracked' }
        } else { 'open' }
        $b.boardSection = @($statusTickets | ForEach-Object { $board[$_].section } | Where-Object { $_ } | Select-Object -Unique) -join ' / '
        $b.dependencies = @()
        $b.installedHere = $installed -and $installed.ref -ceq $b.name
        $b.installedStale = $b.installedHere -and $installed.commit -and $installed.commit -ne 'unknown' -and
            -not $b.commit.StartsWith($installed.commit, [StringComparison]::OrdinalIgnoreCase)
    }
    $visible = @(foreach ($b in $candidates) {
        $keep = $All -or $b.installedHere -or $b.status -in 'open', 'combo', 'merged'
        if ($keep) { $b }
    })
    $model.hidden = $candidates.Count - $visible.Count
    # Dependencies matter only for what is not in the trunk yet (and for whatever is installed).
    $cache = $treeCache; $cache["board:$($trunk.commit)"] = $board
    foreach ($b in $visible) {
        if ($b.status -notin 'open', 'combo' -and -not $b.installedHere) { continue }
        $depTickets = if ($b.kind -eq 'combo') { @(Get-NrfwTicketIds @($b.members)) } else { $b.tickets }
        $b.dependencies = @(Get-NrfwDependencyChecks $Repo $trunk.commit $refs $depTickets $b.commit $cache)
    }
    $order = @{ combo = 0; open = 1; shelved = 2; merged = 3; 'combo-merged' = 4; 'merged-untracked' = 5; verified = 6 }
    $model.branches = @($visible | Sort-Object @{ Expression = { $order[$_.status] } }, @{ Expression = { try { [datetimeoffset]::Parse($_.date, [Globalization.CultureInfo]::InvariantCulture) } catch { [datetimeoffset]::MinValue } }; Descending = $true })
    if ($installed -and -not $model.trunk.installedHere -and -not @($model.branches | Where-Object installedHere).Count) {
        $model.warnings += "当前安装的来源 $($installed.ref) 不在本地或 origin 的分支里（分支可能已删除）"
    }
    foreach ($b in $model.branches) {
        foreach ($d in $b.dependencies | Where-Object { -not $_.satisfied }) {
            $model.warnings += "$($b.name)：$(Format-NrfwDependencyText $d)，不要单独安装或试玩"
        }
    }
    $model
}

function Get-NrfwStatusLabel([string]$Status) {
    switch ($Status) {
        'open' { '未合入' }
        'shelved' { '搁置' }
        'combo' { '合测包（只试玩，不合入）' }
        'combo-merged' { '合测包（内容已全在主干）' }
        'merged' { '已合入·待试玩验证' }
        'merged-untracked' { '已合入' }
        'verified' { '已验证' }
        default { $Status }
    }
}

function Format-NrfwShortCommit([string]$Commit) {
    if (-not $Commit) { return '-' }
    $Commit.Substring(0, [Math]::Min(7, $Commit.Length))
}

function Format-NrfwLocalTime($Utc, [TimeZoneInfo]$Zone = [TimeZoneInfo]::Local) {
    if (-not $Utc) { return '-' }
    $instant = ([datetime]$Utc).ToUniversalTime()
    $local = [TimeZoneInfo]::ConvertTimeFromUtc($instant, $Zone)
    $offset = $Zone.GetUtcOffset($instant)
    $sign = if ($offset -lt [timespan]::Zero) { '-' } else { '+' }
    '{0} 本机（UTC{1}{2:hh\:mm}） / {3}' -f $local.ToString('yyyy-MM-dd HH:mm:ss'), $sign, $offset.Duration(), $instant.ToString('yyyy-MM-dd HH:mm:ssZ')
}

function Format-NrfwInstalledBadge($Installed, [TimeZoneInfo]$Zone = [TimeZoneInfo]::Local) {
    $played = if ($Installed.playtested) { '已试玩' } else { '未试玩' }
    "◀ 当前安装 $(Format-NrfwShortCommit $Installed.commit)，$(Format-NrfwLocalTime $Installed.installedUtc $Zone)，会话 $($Installed.session)，$played"
}

function Format-NrfwBranchSummary($Branch) {
    $bits = @(Get-NrfwStatusLabel $Branch.status)
    if ($Branch.kind -eq 'ticket' -and -not $Branch.boardKnown) { $bits += '看板上没有这张工单' }
    if ($Branch.boardMerged -and $Branch.ahead -eq 0) { $bits += '看板记为已合入，分支没有自己的提交（快进合入，或已和主干一致）' }
    elseif ($Branch.boardMerged) { $bits += "看板记为已合入，但分支有 $($Branch.ahead) 个提交不在主干里（旧历史或合入后的新提交）" }
    elseif (-not $Branch.merged) {
        if ($Branch.ahead -eq 0) { $bits += '没有自己的提交' }
        $bits += "领先 $($Branch.ahead) / 落后 $($Branch.behind)"
        if ($Branch.fork) { $bits += "从 $(Format-NrfwShortCommit $Branch.fork) 拉出" }
    }
    if ($Branch.kind -eq 'combo' -and $Branch.members.Count) { $bits += "成员 $($Branch.members -join ', ')" }
    elseif ($Branch.tickets.Count) { $bits += "工单 $($Branch.tickets -join ', ')" }
    if ($Branch.boardSection) { $bits += "看板：$($Branch.boardSection)" }
    $bits -join ' · '
}

function Split-NrfwTreeRows($Model) {
    # Merged branches waiting for the next playtest collapse into one row unless -All, installed, or a dependency is unmet.
    $rows = @(); $group = @()
    foreach ($b in $Model.branches) {
        $quiet = -not $Model.expanded -and $b.status -eq 'merged' -and -not $b.installedHere -and
            -not @($b.dependencies | Where-Object { -not $_.satisfied }).Count
        if ($quiet) { $group += $b } else { $rows += $b }
    }
    @{ rows = $rows; group = $group }
}

function Format-NrfwMergedGroup($Group) {
    $ids = @($Group | ForEach-Object { if ($_.tickets.Count) { $_.tickets } else { $_.name } } | Sort-Object -Unique -Descending)
    "已合入主干、等下次试玩一起验证（$($Group.Count) 个分支）：$($ids -join ', ')"
}

function Format-NrfwTreeText($Model, [TimeZoneInfo]$Zone = [TimeZoneInfo]::Local) {
    $label = if ($Model.line -eq 'excavation') { '挖掘线 excavation' } else { '公开线 public' }
    if (-not $Model.trunk) {
        "$label：分支树不可用"
        foreach ($w in $Model.warnings) { "  ! $w" }
        return
    }
    $t = $Model.trunk
    "$label · 主干 $($t.name) @ $(Format-NrfwShortCommit $t.commit)（$(([datetime]$t.date).ToString('yyyy-MM-dd HH:mm'))）"
    $rows = @()
    $rows += , @("● $($t.name)  主干最新：$($t.subject)", $(if ($t.installedHere) { Format-NrfwInstalledBadge $Model.installed $Zone }), @())
    $split = Split-NrfwTreeRows $Model
    foreach ($b in $split.rows) {
        $extra = @()
        if ($b.installedHere) {
            $extra += Format-NrfwInstalledBadge $Model.installed $Zone
            if ($b.installedStale) { $extra += '! 装的是旧提交：分支之后又有新提交，需要重装才算最新' }
        }
        foreach ($d in $b.dependencies) { $extra += "$(if ($d.satisfied) { '✓' } else { '✗' }) $(Format-NrfwDependencyText $d)" }
        $rows += , @("○ $($b.name)  $(Format-NrfwBranchSummary $b)", $null, $extra)
    }
    if ($split.group.Count) { $rows += , @("◆ $(Format-NrfwMergedGroup $split.group)", $null, @()) }
    for ($i = 0; $i -lt $rows.Count; $i++) {
        $last = $i -eq $rows.Count - 1
        $head = if ($last) { '└─ ' } else { '├─ ' }
        $pad = if ($last) { '     ' } else { '│    ' }
        $head + $rows[$i][0]
        if ($rows[$i][1]) { $pad + $rows[$i][1] }
        foreach ($e in $rows[$i][2]) { $pad + $e }
    }
    if ($Model.hidden) { "  （另有 $($Model.hidden) 个已验证、搁置或早已合入的分支未列出，加 -All 显示全部）" }
    foreach ($w in $Model.warnings) { "  ! $w" }
}

function ConvertTo-NrfwTreeHtml($Model, [TimeZoneInfo]$Zone = [TimeZoneInfo]::Local) {
    $e = { param($s) [Net.WebUtility]::HtmlEncode("$s") }
    $label = if ($Model.line -eq 'excavation') { '挖掘线 excavation' } else { '公开线 public' }
    if (-not $Model.trunk) {
        $warn = ($Model.warnings | ForEach-Object { "<li>$(& $e $_)</li>" }) -join ''
        return "<section class=`"tree`"><h3>$(& $e $label)</h3><p class=`"warn`">分支树不可用</p><ul>$warn</ul></section>"
    }
    $t = $Model.trunk
    $split = Split-NrfwTreeRows $Model
    $items = foreach ($b in $split.rows) {
        $deps = foreach ($d in $b.dependencies) {
            $cls = if ($d.satisfied) { 'dep ok' } else { 'dep bad' }
            "<span class=`"$cls`">$(if ($d.satisfied) { '✓' } else { '✗' }) $(& $e (Format-NrfwDependencyText $d))</span>"
        }
        $badge = if ($b.installedHere) {
            $stale = if ($b.installedStale) { "<span class=`"dep bad`">装的是旧提交，分支之后又有新提交</span>" }
            "<span class=`"installed`">$(& $e (Format-NrfwInstalledBadge $Model.installed $Zone))</span>$stale"
        }
        "<li class=`"st-$($b.status)`"><span class=`"dot`"></span><code>$(& $e $b.name)</code> <span class=`"pill`">$(& $e (Get-NrfwStatusLabel $b.status))</span> <span class=`"meta`">$(& $e (Format-NrfwBranchSummary $b))</span> <span class=`"meta`">@ $(& $e (Format-NrfwShortCommit $b.commit)) · $(& $e $b.subject)</span>$badge$($deps -join '')</li>"
    }
    if ($split.group.Count) {
        $names = ($split.group | ForEach-Object { "<code>$(& $e $_.name)</code>" }) -join ' '
        $items = @($items) + "<li class=`"st-merged`"><span class=`"dot`"></span><details><summary>$(& $e (Format-NrfwMergedGroup $split.group))</summary><span class=`"meta`">$names</span></details></li>"
    }
    $trunkBadge = if ($t.installedHere) { "<span class=`"installed`">$(& $e (Format-NrfwInstalledBadge $Model.installed $Zone))</span>" }
    $hidden = if ($Model.hidden) { "<p class=`"meta`">另有 $($Model.hidden) 个已验证、搁置或早已合入的分支未列出（nrfw-status.ps1 -Tree -All 查看全部）。</p>" }
    $warnings = if ($Model.warnings.Count) { '<ul class="warn">' + (($Model.warnings | ForEach-Object { "<li>$(& $e $_)</li>" }) -join '') + '</ul>' }
    "<section class=`"tree`"><h3>$(& $e $label)</h3><ul class=`"branches`"><li class=`"st-trunk`"><span class=`"dot`"></span><code>$(& $e $t.name)</code> <span class=`"pill`">主干</span> <span class=`"meta`">@ $(& $e (Format-NrfwShortCommit $t.commit)) · $(& $e $t.subject)</span>$trunkBadge<ul>$($items -join '')</ul></li></ul>$hidden$warnings</section>"
}

$NrfwTreeCss = '.tree ul{list-style:none;margin:0;padding-left:22px}.tree ul ul{border-left:2px solid #8886;margin-left:6px}.tree details{display:inline-block}.tree summary{cursor:pointer}.tree li{position:relative;margin:6px 0;padding-left:16px}.tree ul ul>li::before{content:"";position:absolute;left:-2px;top:.75em;width:14px;border-top:2px solid #8886}.dot{display:inline-block;width:10px;height:10px;border-radius:50%;margin-right:6px;background:#888}.st-trunk>.dot{background:#2b6cb0;width:12px;height:12px}.st-open>.dot{background:#3182ce}.st-merged>.dot{background:#d69e2e}.st-verified>.dot,.st-merged-untracked>.dot{background:#38a169}.st-combo>.dot,.st-combo-merged>.dot{background:#805ad5}.st-shelved>.dot{background:#a0aec0}.pill{font-size:12px;padding:1px 6px;border-radius:9px;border:1px solid #8886}.meta{color:#666;font-size:13px}.installed{display:block;margin-top:2px;font-weight:600;color:#c05621}.dep{display:block;font-size:13px}.dep.ok{color:#2f855a}.dep.bad{color:#c53030;font-weight:600}.warn{color:#c53030}.now{border:2px solid #c05621;border-radius:8px;padding:8px 14px;margin:12px 0}.legend span{margin-right:14px}'
