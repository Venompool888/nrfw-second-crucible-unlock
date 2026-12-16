<#
.SYNOPSIS
  After a playtest: which tickets awaiting playtest verification are included in the plugin
  versions this game run actually loaded (DEVELOPMENT-PROCESS.md section 7a).

.DESCRIPTION
  Read-only. Reads MelonLoader logs, the selected line's local git history and a line-scoped
  ticket snapshot. Unless -Offline, refreshes that snapshot first. Never touches the game,
  the installed plugins or any issue.

  For every ticket labelled 待试玩验证 (open or closed):
    - finds its merge commits from the snapshot and selected-line first-parent merge history;
    - finds which plugins they changed, judging each plugin by its newest such merge;
    - checks whether that merge or its second parent is an ancestor of the plugin's [nrfw-build] commit;
    - for each plugin without a banner, checks the t<ticket> suffix or the X.Y.Z baseline instead.
  A session with only startup lines cannot verify a ticket. -Log accepts literal paths, including
  commas. To check several paths, pass a PowerShell array (e.g. -Log @('first.log', 'second.log')).

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools/playtest-ticket-check.ps1 -Line public -Log <MelonLoader>\Logs\<session>.log

  Add -Line excavation for the excavation ticket snapshot/ref. With -Offline, only the current
  snapshot is read. If refresh fails, cached ticket results are UNKNOWN and cannot verify tickets.
#>
param(
    [Parameter(Mandatory = $true)][string[]]$Log,
    [Alias('MainRef')][string]$Ref,
    [string]$Label = '待试玩验证',
    [switch]$Offline,
    [string]$Line,
    [string]$SnapshotDirectory
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$Log = @($Log | ForEach-Object { Convert-Path -LiteralPath $_ })
$repo = Split-Path -Parent $PSScriptRoot
. (Join-Path $PSScriptRoot 'NrfwGameplay.ps1')

function Invoke-Git([string[]]$GitArgs, [switch]$ExitCode) {
    $ErrorActionPreference = 'Continue'
    $PSNativeCommandUseErrorActionPreference = $false
    $out = & git -C $repo @GitArgs 2>&1
    $code = $LASTEXITCODE
    if ($ExitCode) { return $code }
    if ($code -eq 0) { $out | Where-Object { $_ -is [string] } }
}

# Resolve the line/ref before reading plugin metadata. Standard branch names carry their line;
# other refs require an explicit line and must resolve locally.
$refWasSpecified = -not [string]::IsNullOrWhiteSpace($Ref)
function Get-RefLine([string]$Value) {
    $name = $Value -replace '^(?:refs/(?:heads|remotes/origin)/|origin/)',''
    if ($name -eq 'main' -or $name -match '^(t/|combo/public-)') { return 'public' }
    if ($name -eq 'excavation' -or $name -match '^(x/|combo/excavation-)') { return 'excavation' }
}
$refLine = if ($refWasSpecified) { Get-RefLine $Ref } else { $null }
if (-not $Line -and $refLine) { $Line = $refLine }
if (-not $Line -and $refWasSpecified) {
    $resolvedForLine = Invoke-Git @('rev-parse', '--verify', '--quiet', "$Ref^{commit}")
    if (-not $resolvedForLine) { throw "Ref '$Ref' does not exist as a commit." }
    $reachable = @{}
    foreach ($candidate in @('public=origin/main','public=main','excavation=origin/excavation','excavation=excavation')) {
        $parts = $candidate -split '=', 2
        if ((Invoke-Git @('merge-base', '--is-ancestor', $resolvedForLine, $parts[1]) -ExitCode) -eq 0) { $reachable[$parts[0]] = $true }
    }
    if ($reachable.Count -eq 1) { $Line = @($reachable.Keys)[0] }
    else { throw "Cannot infer line from ref '$Ref'; specify -Line explicitly." }
}
if (-not $Line) { $Line = 'public' }
if ($Line -notin 'public', 'excavation') { throw "Line must be public or excavation: $Line" }
if ($refLine -and $refLine -ne $Line) { throw "Ref $Ref does not belong to line $Line." }
if (-not $refWasSpecified) {
    $trunk = if ($Line -eq 'public') { 'main' } else { 'excavation' }
    $Ref = $trunk
    if ((Invoke-Git @('show-ref', '--verify', '--quiet', "refs/remotes/origin/$trunk") -ExitCode) -eq 0 -and
        (Invoke-Git @('merge-base', '--is-ancestor', "refs/remotes/origin/$trunk", "refs/heads/$trunk") -ExitCode) -ne 0) {
        $Ref = "origin/$trunk"
    }
} else {
    $resolvedRef = Invoke-Git @('rev-parse', '--verify', '--quiet', "$Ref^{commit}")
    if (-not $resolvedRef) { throw "Ref '$Ref' does not exist as a commit." }
    if (-not $refLine) {
        $otherTrunk = if ($Line -eq 'public') { 'excavation' } else { 'main' }
        $otherReachable = $false
        foreach ($candidate in @("origin/$otherTrunk", $otherTrunk)) {
            if ((Invoke-Git @('merge-base', '--is-ancestor', $resolvedRef, $candidate) -ExitCode) -eq 0) { $otherReachable = $true; break }
        }
        $sameTrunk = if ($Line -eq 'public') { 'main' } else { 'excavation' }
        $sameReachable = $false
        foreach ($candidate in @("origin/$sameTrunk", $sameTrunk)) {
            if ((Invoke-Git @('merge-base', '--is-ancestor', $resolvedRef, $candidate) -ExitCode) -eq 0) { $sameReachable = $true; break }
        }
        if ($otherReachable -and -not $sameReachable) { throw "Ref '$Ref' is reachable only from the other line; selected line is $Line." }
    }
}

# ---- 1. plugins this run loaded -------------------------------------------------------------
function Read-LoadedPlugins([string]$Path) {
    $lines = @(Get-Content -LiteralPath $Path -Encoding UTF8)
    $loaded = @{}
    $commits = @{}
    $linesByPlugin = @{}
    $start = ''
    for ($i = 0; $i -lt $lines.Count - 1; $i++) {
        if ($lines[$i + 1] -match '^\[[\d:.]+\]\s+by NRFW research\s*$' -and
            $lines[$i] -match '^\[[\d:.]+\]\s+(?<name>.+?)\s+v(?<ver>\S+)\s*$') {
            $loaded[$Matches['name']] = $Matches['ver']
        }
    }
    foreach ($line in $lines) {
        if (-not $start -and $line -match '^\[(?<t>[\d:.]+)\]') { $start = $Matches['t'] }
        if ($line -match '\[nrfw-build\] plugin=(?<name>.+?) version=(?<version>\S+) line=\S+ branch=\S+ commit=(?<commit>\S+) dirty=\S+ built=\S+\s*$') {
            $name = $Matches['name']
            $loaded[$name] = $Matches['version']
            $commits[$name] = $Matches['commit']
            if ($line -match '\[nrfw-build\] plugin=.+? version=\S+ line=(?<buildLine>\S+)') { $linesByPlugin[$name] = $Matches['buildLine'] }
        }
    }
    return @{ Plugins = $loaded; Commits = $commits; Lines = $linesByPlugin; Start = $start; Activity = Test-NrfwGameplay $lines; WorldEvidence = Get-NrfwWorldEvidence $lines }
}

# ---- 2. src directory -> plugin name (from MelonInfo on the selected ref) --------------------
$dirPlugin = @{}
foreach ($sourceRow in (Invoke-Git @('grep', '-n', '-F', 'MelonInfo(', $Ref, '--', 'src/*.cs'))) {
    if ($sourceRow -notmatch ':((?<dir>src/[^/]+)/[^:]+):\d+:.*MelonInfo\(\s*typeof\([^)]*\)\s*,\s*(?:"(?<literal>[^"]+)"|(?<constant>[\w.]+))\s*,') { continue }
    $dir = $Matches['dir']
    if ($Matches['literal']) { $dirPlugin[$dir] = $Matches['literal']; continue }
    $constant = ($Matches['constant'] -split '\.')[-1]
    $pattern = '\bconst[[:space:]]+string[[:space:]]+' + $constant + '[[:space:]]*='
    foreach ($definition in (Invoke-Git @('grep', '-h', '-E', $pattern, $Ref, '--', "$dir/*.cs"))) {
        if ($definition -match ('\bconst\s+string\s+' + $constant + '\s*=\s*"([^"]+)"')) {
            $dirPlugin[$dir] = $Matches[1]
            break
        }
    }
}

# Find the plugin projects that compile the shared source or bundled module directories from the selected ref.
$dirCsprojDir = @{}
foreach ($k in @($dirPlugin.Keys)) { $dirCsprojDir[$k] = $k }
$sharedPluginDirs = @()
foreach ($entry in (Invoke-Git @('ls-tree', '-r', '--name-only', $Ref, '--', 'src/') | Where-Object { $_ -like '*.csproj' })) {
    if ($entry -notmatch '^(?<dir>src/[^/]+)/[^/]+\.csproj$') { continue }
    $dir = $Matches['dir']
    if (-not $dirPlugin.ContainsKey($dir)) { continue }
    $project = [xml]((Invoke-Git @('show', "${Ref}:${entry}")) -join "`n")
    foreach ($inc in @($project.Project.ItemGroup.Compile.Include)) {
        if (-not $inc) { continue }
        if ($inc -match '^\.\.[/\\]Shared[/\\]') {
            if ($sharedPluginDirs -notcontains $dir) { $sharedPluginDirs += $dir }
        } elseif ($inc -match '^\.\.[/\\](?<mod>[^/\\]+)[/\\]') {
            $modName = $Matches['mod']
            $modDir = 'src/' + $modName
            if ($modName -notin '.', '..', 'Shared' -and -not $dirPlugin.ContainsKey($modDir)) {
                $dirPlugin[$modDir] = $dirPlugin[$dir]
                $dirCsprojDir[$modDir] = $dir
            }
        }
    }
}

# ---- 3. tickets awaiting playtest verification -----------------------------------------------
$snapshotScript = Join-Path $PSScriptRoot 'NrfwTicketSnapshot.ps1'
if (-not (Test-Path -LiteralPath $snapshotScript -PathType Leaf)) { throw "Ticket snapshot reader is missing: $snapshotScript" }
. $snapshotScript
$refreshError = $null
if (-not $Offline) {
    $syncScript = Join-Path $PSScriptRoot 'sync-ticket-snapshot.ps1'
    if (-not (Test-Path -LiteralPath $syncScript -PathType Leaf)) { $refreshError = "Ticket snapshot refresh script is missing: $syncScript" }
    else {
        try {
            $syncArgs = @{ Line = $Line }
            if ($SnapshotDirectory) { $syncArgs.SnapshotDirectory = $SnapshotDirectory }
            & $syncScript @syncArgs | Out-Null
        } catch { $refreshError = $_.Exception.Message }
    }
}
$snapshotUncertain = [bool]$refreshError
try {
    $snapshotArgs = @{ Line = $Line }
    if ($SnapshotDirectory) { $snapshotArgs.SnapshotDirectory = $SnapshotDirectory }
    $snapshot = Get-NrfwTicketSnapshot @snapshotArgs
    if (-not $snapshot) { throw "Ticket snapshot not found for line=$Line." }
} catch {
    if ($refreshError) { throw "Ticket snapshot unavailable after refresh failure: $refreshError; $($_.Exception.Message)" }
    throw
}
$snapshotOrigin = if ($snapshot.source -eq 'directory') { 'directory: ' + $SnapshotDirectory } else { $snapshot.source }
$snapshotUpdated = if ($snapshot.updatedUtc -is [datetime]) { $snapshot.updatedUtc.ToUniversalTime().ToString('o') } else { [string]$snapshot.updatedUtc }
$tickets = @()
$ticketById = @{}
foreach ($it in $snapshot.tickets) {
    $labelled = @($it.labels) -contains $Label
    $legacyPendingState = $it.state -match '待试玩验证|awaiting playtest|playtest verification'
    if (-not $labelled -and -not $legacyPendingState) { continue }
    # Legacy snapshot/board records may not have line labels. The snapshot itself is line-scoped.
    if ($it.id -notmatch '^T-(\d{3,})$') { continue }
    $num = [int]$Matches[1]
    $tickets += [pscustomobject]@{
        Id = $it.id; Num = $num; Issue = $it.issue; State = $it.state; Title = $it.title
        Merges = @($it.commits | Where-Object { $_ -match '^[0-9a-f]{7,40}$' })
    }
}
# A ticket can reach the ref in several merges, including a later version bump or a shared merge.
$refMerges = Get-NrfwTicketMergeHistory $repo $Ref
$snapshotMergeMissing = @{}
function Find-MergeCommits([string]$Id) {
    $found = New-Object System.Collections.Generic.List[string]
    foreach ($sha in $ticketById[$Id].Merges) {
        $resolved = Invoke-Git @('rev-parse', '--verify', '--quiet', ($sha + '^{commit}'))
        if (-not $resolved -or (Invoke-Git @('merge-base', '--is-ancestor', $resolved, $Ref) -ExitCode) -ne 0) { $snapshotMergeMissing[$Id] = $true; continue }
        if (-not $found.Contains($resolved)) { $found.Add($resolved) }
    }
    if ($snapshotMergeMissing[$Id]) { return @() }
    foreach ($merge in $refMerges[$Id]) {
        if (-not $found.Contains($merge)) { $found.Add($merge) }
    }
    return $found
}

foreach ($ticket in $tickets) { $ticketById[$ticket.Id] = $ticket }

function Select-Newest([string[]]$Shas) {
    $newest = $null
    foreach ($s in $Shas) {
        if (-not $newest) { $newest = $s; continue }
        if ((Invoke-Git @('merge-base', '--is-ancestor', $newest, $s) -ExitCode) -eq 0) { $newest = $s }
    }
    return $newest
}

# ---- 4. commit verdicts and legacy version ranges ------------------------------------------
function Test-CommitIncluded([string]$Sha, [string]$BuildCommit) {
    if ($BuildCommit -notmatch '^[0-9a-f]{7,40}$') { return @('unknown', 'no usable nrfw-build commit') }
    $build = Invoke-Git @('rev-parse', '--verify', '--quiet', "$BuildCommit^{commit}")
    if (-not $build) { return @('unknown', "本地仓库没有该提交：$BuildCommit") }
    $mergeCheck = Invoke-Git @('merge-base', '--is-ancestor', $Sha, $build) -ExitCode
    if ($mergeCheck -eq 0) { return @('yes', "commit $BuildCommit contains the merge") }
    $tip = Invoke-Git @('rev-parse', '--verify', '--quiet', "$Sha^2")
    $tipCheck = if ($tip) { Invoke-Git @('merge-base', '--is-ancestor', $tip, $build) -ExitCode } else { 1 }
    if ($tipCheck -eq 0) { return @('yes', "commit $BuildCommit contains the ticket branch tip") }
    if ($mergeCheck -eq 1 -and $tipCheck -eq 1) { return @('no', "commit $BuildCommit：构建早于工单最终合入的那一轮") }
    return @('unknown', "cannot check ancestry for build commit $BuildCommit")
}

# Only legacy logs without a build commit use csproj history, and only for the
# trunk baseline range. The loaded version itself always comes from the log.
$versionEndCache = @{}
function Get-VersionEnd([string]$Dir, [string]$Base) {
    $key = "$Dir|$Base"
    if ($versionEndCache.ContainsKey($key)) { return $versionEndCache[$key] }
    $path = Invoke-Git @('ls-tree', '--name-only', $Ref, '--', "$Dir/") | Where-Object { $_ -like '*.csproj' } | Select-Object -First 1
    $result = $null
    if ($path) {
        $commits = Invoke-Git @('rev-list', '--first-parent', $Ref, '--', $path)
        $newer = $null
        foreach ($c in $commits) {
            $text = (Invoke-Git @('show', "${c}:$path")) -join "`n"
            $v = if ($text -match '<Version>([^<]+)</Version>') { $Matches[1].Trim() } else { '' }
            if ($v -eq $Base) {
                if ($newer) { $result = (Invoke-Git @('rev-parse', "$newer^1")) } else { $result = (Invoke-Git @('rev-parse', $Ref)) }
                break
            }
            $newer = $c
        }
    }
    $versionEndCache[$key] = $result
    return $result
}

function Test-Included([string]$Sha, [string]$Dir, [string]$base) {
    if ($base -notmatch '^\d+\.\d+\.\d+$') { return @('unknown', "no build commit for non-release version $base; trunk history cannot establish inclusion") }
    $end = Get-VersionEnd $Dir $base
    if (-not $end) { return @('unknown', "baseline $base never appears on $Ref for $Dir") }
    switch (Invoke-Git @('merge-base', '--is-ancestor', $Sha, $end) -ExitCode) {
        0 { return @('yes', "merged on $Ref within baseline $base") }
        1 { return @('no', "merged on $Ref after baseline $base") }
        default { return @('unknown', "cannot check ancestry for baseline $base") }
    }
}

# ---- 5. report -------------------------------------------------------------------------------
foreach ($path in $Log) {
    $run = Read-LoadedPlugins $path
    Write-Output ''
    Write-Output ("=== Log: {0} (first line {1})" -f (Split-Path -Leaf $path), $run.Start)
    Write-Output ("  工单快照：line={0} source={1} updatedUtc={2}" -f $Line,$snapshotOrigin,$snapshotUpdated)
    if ($snapshotUncertain) { Write-Output "  工单快照刷新不确定：$refreshError；以下只能标 UNKNOWN，不能作为验证依据。" }
    foreach ($k in ($run.Plugins.Keys | Sort-Object)) { Write-Output ("  loaded: {0} v{1}" -f $k, $run.Plugins[$k]) }
    Write-Output $(if ($run.Activity) { '  游戏活动：是' } else { '  游戏活动：未见' })
    Write-Output ("  世界进入证据：{0}" -f (Format-NrfwWorldEvidence $run.WorldEvidence))
    if ($run.Plugins.Count -eq 0) { Write-Output '  No "<name> v<version> / by NRFW research" lines found.'; continue }
    if (-not $run.Activity) { continue }
    Write-Output ''

    $rows = @()
    foreach ($t in ($tickets | Sort-Object Num -Unique)) {
        $merges = @(Find-MergeCommits $t.Id)
        $verdict = ''; $why = @(); $plugins = @()
        if ($snapshotUncertain) {
            $verdict = 'UNKNOWN'; $why += "snapshot refresh uncertain: $refreshError"
        } elseif ($merges.Count -eq 0) {
            $verdict = 'UNKNOWN'; $why += "no merge commit found in $Line ticket snapshot or selected-line git history ($Ref)"
        } else {
            # plugin dir -> merges that changed it; judge each plugin by its newest such merge
            $byDir = @{}
            foreach ($m in $merges) {
                foreach ($f in (Invoke-Git @('diff', '--name-only', "$m^1", $m))) {
                    if ($f -notlike 'src/*/*') { continue }
                    $dirs = if ($f -like 'src/Shared/*') { $sharedPluginDirs } else { ($f -split '/')[0..1] -join '/' }
                    foreach ($d in $dirs) {
                        if (-not $byDir.ContainsKey($d)) { $byDir[$d] = New-Object System.Collections.Generic.List[string] }
                        if (-not $byDir[$d].Contains($m)) { $byDir[$d].Add($m) }
                    }
                }
            }
            if ($byDir.Count -eq 0) { $verdict = 'NO-PLUGIN-CODE'; $why += 'its merges changed no src/<plugin>/ files' }
            $states = @()
            foreach ($d in ($byDir.Keys | Sort-Object)) {
                $name = $dirPlugin[$d]
                if (-not $name) { $states += 'unknown'; $why += "$d has no MelonInfo name"; continue }
                $plugins += $name
                if (-not $run.Plugins.ContainsKey($name)) { $states += 'no'; $why += "$name not loaded"; continue }
                if ($run.Lines.ContainsKey($name) -and $run.Lines[$name] -ne $Line) { $states += 'unknown'; $why += "$name banner line=$($run.Lines[$name]) does not match selected line=$Line"; continue }
                $sha = Select-Newest $byDir[$d].ToArray()
                $r = if ($run.Commits.ContainsKey($name)) {
                    Test-CommitIncluded $sha $run.Commits[$name]
                } else {
                    $csprojDir = if ($dirCsprojDir.ContainsKey($d)) { $dirCsprojDir[$d] } else { $d }
                    Test-Included $sha $csprojDir $run.Plugins[$name]
                }
                $states += $r[0]; $why += "${name}: $($r[1])"
            }
            if (-not $verdict) {
                if ($states -contains 'unknown') { $verdict = 'UNKNOWN' }
                elseif (($states | Where-Object { $_ -eq 'yes' }).Count -eq $states.Count) { $verdict = 'INCLUDED' }
                elseif ($states -contains 'yes') { $verdict = 'PARTIAL' }
                else { $verdict = 'NOT-INCLUDED' }
            }
        }
        $rows += [pscustomobject]@{
            Ticket  = $t.Id
            Issue   = if ($t.Issue) { "#$($t.Issue) $($t.State)" } else { '' }
            Merge   = if ($merges.Count) { ($merges | ForEach-Object { $_.Substring(0, 7) }) -join ',' } else { '-' }
            Verdict = $verdict
            Reason  = ($why -join '; ')
        }
    }
    $rows | Format-Table -AutoSize -Wrap | Out-String -Width 220 | Write-Output
    $todo = @($rows | Where-Object { $_.Verdict -eq 'INCLUDED' -or $_.Verdict -eq 'PARTIAL' -or $_.Verdict -eq 'UNKNOWN' })
    if ($todo.Count) {
        Write-Output 'Next: check each INCLUDED ticket against its acceptance section; PARTIAL/UNKNOWN need a manual look.'
        foreach ($r in $todo) { Write-Output ("  {0} [{1}] docs/tickets/{0}.md" -f $r.Ticket, $r.Verdict) }
        if ($run.WorldEvidence -ne 'observed') { Write-Output '  世界内活动证据不足：以上仅为候选，不能据此验证工单。' }
    } else {
        Write-Output 'No ticket awaiting playtest verification is included in this run.'
    }
}
