<#
.SYNOPSIS
  After a playtest: which tickets awaiting playtest verification are included in the plugin
  versions this game run actually loaded (DEVELOPMENT-PROCESS.md section 7a).

.DESCRIPTION
  Read-only. Reads MelonLoader logs, the local git history and (unless -Offline) the GitHub
  issue list. Never touches the game, the installed plugins or any issue.

  For every ticket labelled 待试玩验证 (open or closed):
    - finds its merge commits on -Ref (default origin/main) using BOARD.md and first-parent merges;
    - finds which plugins they changed, judging each plugin by its newest such merge;
    - checks whether that merge or its second parent is an ancestor of the plugin's [nrfw-build] commit;
    - for each plugin without a banner, checks the t<ticket> suffix or the X.Y.Z baseline instead.
  A session with only startup lines cannot verify a ticket.

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools/playtest-ticket-check.ps1 -Log <MelonLoader>\Logs\<session>.log
#>
param(
    [Parameter(Mandatory = $true)][string[]]$Log,
    [Alias('MainRef')][string]$Ref = 'origin/main',
    [string]$Label = '待试玩验证',
    [switch]$Offline
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
# powershell -File passes "-Log a,b" as one string; accept comma-separated paths.
$Log = @($Log | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim().Trim('"').Trim("'") } | Where-Object { $_ } | ForEach-Object { Convert-Path -LiteralPath $_ })
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

function Invoke-Git([string[]]$GitArgs, [switch]$ExitCode) {
    $ErrorActionPreference = 'Continue'
    $PSNativeCommandUseErrorActionPreference = $false
    $out = & git @GitArgs 2>&1
    $code = $LASTEXITCODE
    if ($ExitCode) { return $code }
    if ($code -eq 0) { $out | Where-Object { $_ -is [string] } }
}

# ---- 1. plugins this run loaded -------------------------------------------------------------
function Read-LoadedPlugins([string]$Path) {
    $lines = @(Get-Content -LiteralPath $Path -Encoding UTF8)
    $loaded = @{}
    $commits = @{}
    $start = ''
    $enteredGame = $false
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
        }
        # Initialization, hook-install and main-menu messages are not gameplay evidence.
        if ($line -match '\[bowgun-repair\]\s+utc=\S+\s+HERO entity=|\[runtime-unlock\]\s+matched reads:|\[necromancy\]\s+[\d:.]+\s+(systems:|hook FIRST HIT |grant waiting:)|\[Unity\].*\b(?:loaded gameplay scene|gameplay scene loaded)\b') {
            $enteredGame = $true
        }
    }
    return @{ Plugins = $loaded; Commits = $commits; Start = $start; EnteredGame = $enteredGame }
}

# ---- 2. src directory -> plugin name (from MelonInfo on the selected ref) --------------------
$dirPlugin = @{}
foreach ($line in (Invoke-Git @('grep', '-n', '-F', 'MelonInfo(', $Ref, '--', 'src/*.cs'))) {
    if ($line -notmatch ':((?<dir>src/[^/]+)/[^:]+):\d+:.*MelonInfo\(\s*typeof\([^)]*\)\s*,\s*(?:"(?<literal>[^"]+)"|(?<constant>[\w.]+))\s*,') { continue }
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

# Find the plugin projects that compile the shared source from the selected ref.
$sharedPluginDirs = @(foreach ($entry in (Invoke-Git @('grep', '-l', '-F', 'Shared', $Ref, '--', 'src/*.csproj'))) {
    if ($entry -notmatch ':(?<path>(?<dir>src/[^/]+)/[^/]+\.csproj)$') { continue }
    $dir = $Matches['dir']
    if (-not $dirPlugin.ContainsKey($dir)) { continue }
    $project = [xml]((Invoke-Git @('show', $entry)) -join "`n")
    if ($project.Project.ItemGroup.Compile.Include -match '^\.\.[/\\]Shared[/\\]') { $dir }
})

# ---- 3. tickets awaiting playtest verification -----------------------------------------------
$boardPath = Join-Path $repo 'docs/tickets/BOARD.md'
$board = @(Get-Content -LiteralPath $boardPath -Encoding UTF8)
if ($Ref -ne 'origin/main') { $board += @(Invoke-Git @('show', "${Ref}:docs/tickets/BOARD.md")) }
$tickets = @()
if (-not $Offline) {
    $json = & gh issue list --label $Label --state all --limit 300 --json number,title,state 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $json) { throw "gh issue list failed; rerun with -Offline to use BOARD.md only." }
    foreach ($it in ($json -join "`n" | ConvertFrom-Json)) {
        if ($it.title -match 'T-(\d{3})') {
            $tickets += [pscustomobject]@{ Id = "T-$($Matches[1])"; Num = [int]$Matches[1]; Issue = $it.number; State = $it.state; Title = $it.title }
        }
    }
} else {
    foreach ($row in $board) {
        if ($row -notmatch '^\| \[T-(\d{3})\]') { continue }
        $num = $Matches[1]
        if ($row -match [regex]::Escape($Label)) {
            $tickets += [pscustomobject]@{ Id = "T-$num"; Num = [int]$num; Issue = ''; State = '?'; Title = '' }
        }
    }
}

# A ticket can reach the ref in several merges, including a later version bump or a shared merge.
$refMerges = @(Invoke-Git @('log', $Ref, '--first-parent', '--merges', '--format=%H%x09%s'))
function Find-MergeCommits([string]$Id) {
    $found = New-Object System.Collections.Generic.List[string]
    foreach ($row in $board) {
        if ($row -match ('^\| \[' + [regex]::Escape($Id) + '\]')) {
            foreach ($m in [regex]::Matches($row, '`([0-9a-f]{7,40})`')) {
                $sha = Invoke-Git @('rev-parse', '--verify', '--quiet', ($m.Groups[1].Value + '^{commit}'))
                if ($sha) {
                    if ((Invoke-Git @('merge-base', '--is-ancestor', $sha, $Ref) -ExitCode) -eq 0 -and -not $found.Contains($sha)) { $found.Add($sha) }
                }
            }
        }
    }
    foreach ($l in $refMerges) {
        $parts = $l -split "`t", 2
        if ($parts.Count -eq 2 -and $parts[1] -match ('^Merge\b[^:]*\b' + [regex]::Escape($Id) + '\b') -and -not $found.Contains($parts[0])) {
            $found.Add($parts[0])
        }
    }
    return $found
}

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

function Test-Included([string]$Sha, [int]$Num, [string]$Dir, [string]$Version) {
    $pre = if ($Version.Contains('-')) { $Version.Substring($Version.IndexOf('-') + 1) } else { '' }
    foreach ($m in [regex]::Matches($pre, '(?<![0-9a-z])t(\d{3})')) {
        if ([int]$m.Groups[1].Value -eq $Num) { return @('yes', "version $Version names T-$('{0:000}' -f $Num)") }
    }
    $base = ($Version -split '-', 2)[0]
    if ($base -notmatch '^\d+\.\d+\.\d+$') { return @('unknown', "cannot read a baseline from $Version") }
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
    if ($run.Plugins.Count -eq 0) { Write-Output '  No "<name> v<version> / by NRFW research" lines found.'; continue }
    foreach ($k in ($run.Plugins.Keys | Sort-Object)) { Write-Output ("  loaded: {0} v{1}" -f $k, $run.Plugins[$k]) }
    if (-not $run.EnteredGame) { Write-Output '  未进入游戏，不能验证'; continue }
    Write-Output ''

    $rows = @()
    foreach ($t in ($tickets | Sort-Object Num -Unique)) {
        $merges = @(Find-MergeCommits $t.Id)
        $verdict = ''; $why = @(); $plugins = @()
        if ($merges.Count -eq 0) {
            $verdict = 'UNKNOWN'; $why += "no merge commit found on $Ref (check BOARD.md / git log)"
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
                $sha = Select-Newest $byDir[$d].ToArray()
                $r = if ($run.Commits.ContainsKey($name)) {
                    Test-CommitIncluded $sha $run.Commits[$name]
                } else {
                    Test-Included $sha $t.Num $d $run.Plugins[$name]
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
    } else {
        Write-Output 'No ticket awaiting playtest verification is included in this run.'
    }
}
