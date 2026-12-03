# Offline ticket snapshots contain only explicitly selected public metadata.
function Invoke-NrfwSnapshotGit {
    param([string]$RepositoryDirectory, [string[]]$GitArguments)
    # PS5.1 promotes redirected native stderr to ErrorRecords. Handle exit codes
    # explicitly in this local scope, without weakening the caller's error policy.
    $ErrorActionPreference = 'Continue'
    $PSNativeCommandUseErrorActionPreference = $false
    $output = @(& git -C $RepositoryDirectory @GitArguments 2>$null)
    $code = $LASTEXITCODE
    [pscustomobject]@{
        ExitCode = $code
        Output = @($output | ForEach-Object { "$_" })
    }
}

function Get-NrfwTicketSnapshotDirectory {
    if ($env:LOCALAPPDATA) { return (Join-Path $env:LOCALAPPDATA 'NRFW/ticket-snapshots') }
    if ($env:XDG_CACHE_HOME) { return (Join-Path $env:XDG_CACHE_HOME 'NRFW/ticket-snapshots') }
    return (Join-Path ([Environment]::GetFolderPath('UserProfile')) '.cache/NRFW/ticket-snapshots')
}

# Parse only the historical table's delivery column, never its issue links/title.
function ConvertFrom-NrfwLegacyBoardDeliveries {
    param([ValidateSet('public','excavation')][string]$Line,
          [string[]]$Lines, [object[]]$PullRequests)
    $base = if ($Line -eq 'public') { 'main' } else { 'excavation' }
    $mergeColumn = -1
    foreach ($row in $Lines) {
        if ($row -notmatch '^\|') {
            continue
        }
        $cells = @($row.Split('|') | ForEach-Object { $_.Trim() })
        if ($cells.Count -gt 2 -and $cells[1] -eq '工单') {
            $mergeColumn = -1
            for ($i = 0; $i -lt $cells.Count; $i++) {
                if ($cells[$i] -eq '合入') {
                    $mergeColumn = $i
                    break
                }
            }
            continue
        }
        if ($mergeColumn -lt 0 -or $cells.Count -le $mergeColumn -or $cells[1] -notmatch '^\[(T-\d{3,})\]\(') {
            continue
        }
        $id = $Matches[1]
        $delivery=[regex]::Replace($cells[$mergeColumn], '\[[^\]]*\]\((?!https://github\.com/Venompool888/nrfw-second-crucible-unlock/pull/\d+\))[^)]+\)', '')
        foreach ($match in [regex]::Matches($delivery, '(?<![A-Za-z])PR\s+#(\d+)(?!\d)')) {
            $number = [int]$match.Groups[1].Value
            foreach ($pr in $PullRequests) {
                if ($pr.number -eq $number -and $pr.merged_at -and $pr.base.ref -ceq $base -and $pr.merge_commit_sha -match '^[0-9a-f]{40}$') {
                    [pscustomobject]@{
                        line = $Line
                        id = $id
                        commit = $pr.merge_commit_sha
                    }
                }
            }
        }
    }
}

function Get-NrfwLegacyBoardDeliveries {
    param([object[]]$PullRequests,[string]$RepositoryDirectory=(Split-Path -Parent $PSScriptRoot))
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
        return
    }
    # Immutable pre-migration board revisions also linked by the replacement boards.
    $baselines = @{
        public = 'ce04f5f3decc3b7bbb0661e57ad876f6ab5109d3'
        excavation = '867ff5a62b97c70e0bed9a78d1a3a49d2c07f6cf'
    }
    foreach ($line in @('public', 'excavation')) {
        $revision = $baselines[$line]
        $object = "${revision}:docs/tickets/BOARD.md"
        $probe = Invoke-NrfwSnapshotGit -RepositoryDirectory $RepositoryDirectory -GitArguments @('cat-file', '-e', $object)
        # A shallow environment can still use GitHub and seed delivery evidence.
        if ($probe.ExitCode -ne 0) {
            continue
        }
        $read = Invoke-NrfwSnapshotGit -RepositoryDirectory $RepositoryDirectory -GitArguments @('show', $object)
        if ($read.ExitCode -ne 0) {
            throw "Cannot read existing historical board for line=$line."
        }
        ConvertFrom-NrfwLegacyBoardDeliveries -Line $line -Lines $read.Output -PullRequests $PullRequests
    }
}

function Get-NrfwTicketMergeHistory([string]$RepositoryDirectory, [string]$Ref) {
    $history = @{}
    $result = Invoke-NrfwSnapshotGit $RepositoryDirectory @('log', '--first-parent', '--merges', '--format=%H%x09%s', $Ref)
    foreach ($row in $result.Output) {
        $commit, $subject = $row -split "`t", 2
        # Only attribute the merge to its source ticket branch or to explicit leading ticket IDs.
        if ($subject -cmatch '^Merge pull request #\d+ from [^/\s]+/[tx]/(T-\d{3,})-\S+(?:\s|$)' -or
            $subject -cmatch "^Merge branch '[tx]/(T-\d{3,})-[^']+' into (?:main|excavation)$") {
            $ids = @($Matches[1])
        } elseif ($subject -cmatch '^(T-\d{3,}(?:\s*[,/+&、]\s*T-\d{3,})*)\s*(?::|：)') {
            $ids = $Matches[1] -split '\s*[,/+&、]\s*' | Select-Object -Unique
        } else { continue }
        foreach ($id in $ids) {
            if (-not $history.ContainsKey($id)) { $history[$id] = [Collections.Generic.List[string]]::new() }
            $history[$id].Add($commit)
        }
    }
    return $history
}

function Get-NrfwTicketStage($Ticket) {
    $stages = @($Ticket.labels | Where-Object { $_ -in '待审批','待做','进行中','待合入','待试玩验证','已验证','搁置','待核对' })
    if ($stages.Count -ne 1 -or ($stages[0] -eq '已验证' -and $Ticket.state -ne 'closed')) { return '待核对' }
    return $stages[0]
}

function Get-NrfwTicketSnapshot {
    param([Parameter(Mandatory)][ValidateSet('public','excavation')][string]$Line,
          [string]$SnapshotDirectory)
    if (-not [string]::IsNullOrWhiteSpace($SnapshotDirectory)) {
        return (Read-NrfwTicketSnapshot (Join-Path $SnapshotDirectory "$Line.json") $Line 'directory')
    }
    $paths = [ordered]@{
        cache = Join-Path (Get-NrfwTicketSnapshotDirectory) "$Line.json"
        seed = Join-Path $PSScriptRoot "ticket-snapshots/$Line.json"
    }
    foreach ($source in $paths.Keys) {
        $path = $paths[$source]
        if (-not (Test-Path -LiteralPath $path)) { continue }
        try { return (Read-NrfwTicketSnapshot $path $Line $source) }
        catch { Write-Warning "Could not read $source ticket snapshot for line=$Line; skipping it." }
    }
}

function Read-NrfwTicketSnapshot([string]$Path, [string]$Line, [string]$Source) {
    if (-not (Test-Path -LiteralPath $Path)) { throw "Ticket snapshot not found for line=$Line." }
    $snapshot = Get-Content -LiteralPath $Path -Raw -Encoding UTF8 -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop
    if ($snapshot.schemaVersion -ne 1 -or $snapshot.line -cne $Line -or
        $null -eq $snapshot.tickets -or -not $snapshot.updatedUtc) {
        throw "Invalid ticket snapshot for line=$Line."
    }
    foreach ($ticket in $snapshot.tickets) {
        if ($ticket.id -notmatch '^T-\d{3,}$' -or $ticket.issue -isnot [long] -and $ticket.issue -isnot [int] -or
            $ticket.issue -le 0 -or $ticket.state -notin @('open','closed') -or
            $null -eq $ticket.labels -or $null -eq $ticket.commits) { throw "Invalid ticket record for line=$Line." }
        foreach ($commit in $ticket.commits) {
            if ($commit -notmatch '^[0-9a-f]{40}$') { throw "Invalid merge commit in snapshot." }
        }
    }
    $snapshot | Add-Member -NotePropertyName source -NotePropertyValue $source -Force
    return $snapshot
}

function ConvertTo-NrfwTicketSnapshots {
    param([Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Issues,
          [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$PullRequests,
          [object[]]$DirectMerges=@(), [object[]]$KnownSnapshots=@(), [switch]$ForSeed)
    $now = [DateTime]::UtcNow.ToString('o')
    foreach ($line in @('public','excavation')) {
        $base = if ($line -eq 'public') { 'main' } else { 'excavation' }
        $tickets = @(foreach ($issue in $Issues) {
            if ($issue.pull_request) { continue }
            $labels = @($issue.labels | ForEach-Object { $_.name })
            if ($issue.title -notmatch '^\s*(T-\d{3,})(?!\d)') { continue }
            $id = $Matches[1]
            $commits = @(foreach ($pr in $PullRequests) {
                if (-not $pr.merged_at -or $pr.base.ref -cne $base) { continue }
                $idPattern = '(?<![A-Za-z0-9])' + [regex]::Escape($id) + '(?![A-Za-z0-9])'
                $primary = ''
                if ($pr.title -match '^\s*((?:T-\d{3,})(?:\s*[,/+&、]\s*T-\d{3,})*)\s*(?::|：|\s|$)') { $primary = $Matches[1] }
                $branchTask = [string]$pr.head.ref -match ('^(?:t|x)/' + [regex]::Escape($id) + '(?:-|$)')
                $body = [regex]::Replace([string]$pr.body, '(?ms)^\s*```.*?^\s*```[^\r\n]*', '')
                $declared = $false
                foreach ($declaration in [regex]::Matches($body, '(?im)^\s*Refs\s+([^\r\n]+)$')) {
                    $refs = $declaration.Groups[1].Value
                    # An independent declaration, never a quoted example or a foreign repository reference.
                    if ($refs -match '^(?:(?:#\d+|https://github\.com/Venompool888/nrfw-second-crucible-unlock/issues/\d+)[\s,;]*)+$' -and
                        $refs -match ('(?:#|/issues/)' + $issue.number + '(?!\d)')) { $declared = $true }
                }
                if ($primary -match $idPattern -or $branchTask -or $declared) {
                    if ($pr.merge_commit_sha -notmatch '^[0-9a-f]{40}$') { throw 'Merged PR missing merge commit.' }
                    $pr.merge_commit_sha
                }
            })
            $commits += @($DirectMerges | Where-Object { $_.line -ceq $line -and $_.id -ceq $id -and $_.commit -match '^[0-9a-f]{40}$' } | ForEach-Object { $_.commit })
            # Shallow/new checkouts may lack old merge objects. Preserve only the
            # immutable delivery evidence of the same issue identity and target line;
            # current labels/state/title always come from this complete GitHub response.
            foreach ($known in $KnownSnapshots) {
                if ($known.line -cne $line) {
                    continue
                }
                foreach ($record in $known.tickets) {
                    if ($record.id -ceq $id -and $record.issue -eq $issue.number) {
                        $commits += @($record.commits | Where-Object { $_ -match '^[0-9a-f]{40}$' })
                    }
                }
            }
            $commits = @($commits | Sort-Object -Unique)
            $belongs = "line:$line" -in $labels -or ($line -eq 'public' -and 'line:tooling' -in $labels)
            if (-not $belongs -and $commits.Count -eq 0) { continue }
            # Never publish arbitrary labels or suspicious title content into local artifacts.
            $safeLabels = @($labels | Where-Object { $_ -match '^[\p{L}\p{N} :_./-]{1,80}$' -and $_ -notmatch '(?i)([A-Z]:[\\/]|\b7656119\d{10}\b)' })
            if ($ForSeed) {
                $safeLabels = @($safeLabels | Where-Object { $_ -cmatch '^(?:line:(?:public|excavation|tooling)|area:[a-z0-9-]{1,32}|P[0-3]|bug|feature|task|enhancement|待审批|待做|进行中|待合入|待试玩验证|已验证|搁置|待核对|待决定)$' })
            }
            $record = [ordered]@{id=$id;issue=[long]$issue.number;state=([string]$issue.state).ToLowerInvariant();labels=$safeLabels;commits=$commits}
            if (-not $ForSeed) {
                $title = [string]$issue.title
                if ($title -match '(?i)([A-Z]:[\\/]|\\\\|[\w.+-]+@[\w.-]+\.[a-z]{2,}|\b7656119\d{10}\b)' -or $title -match '[\r\n\x00-\x1f]') { $title = $id }
                $record.title = $title
            }
            [pscustomobject]$record
        })
        [pscustomobject][ordered]@{schemaVersion=1;line=$line;updatedUtc=$now;tickets=@($tickets | Sort-Object id)}
    }
}

function Get-NrfwDirectTicketMerges {
    param([string]$RepositoryDirectory=(Split-Path -Parent $PSScriptRoot))
    if (-not (Get-Command git -ErrorAction SilentlyContinue)) { return }
    foreach ($line in @('public','excavation')) {
        $branch=if($line -eq 'public'){'main'}else{'excavation'}
        $selected=$null
        foreach($ref in @("refs/remotes/origin/$branch","refs/heads/$branch")) {
            $probe = Invoke-NrfwSnapshotGit -RepositoryDirectory $RepositoryDirectory -GitArguments @('show-ref', '--verify', '--quiet', $ref)
            if ($probe.ExitCode -eq 0) {
                $selected = $ref
                break
            }
        }
        if (-not $selected) {
            continue
        }
        $read = Invoke-NrfwSnapshotGit -RepositoryDirectory $RepositoryDirectory -GitArguments @('log', '--first-parent', '--merges', '--format=%H%x09%s', $selected)
        if ($read.ExitCode -ne 0) {
            throw "Cannot read first-parent merge evidence for line=$line."
        }
        $pattern="^([0-9a-f]{40})`tMerge branch '(?:t|x)/(T-\d{3,})-[^']+' into " + [regex]::Escape($branch) + '$'
        foreach ($row in $read.Output) {
            if ($row -cmatch $pattern) {
                [pscustomobject]@{
                    line = $line
                    id = $Matches[2]
                    commit = $Matches[1]
                }
            }
        }
    }
}
