<#
.SYNOPSIS
  After a playtest: which tickets awaiting playtest verification are included in the plugin
  versions this game run actually loaded (DEVELOPMENT-PROCESS.md section 7a).

.DESCRIPTION
  Read-only. Reads MelonLoader logs, the local git history and (unless -Offline) the GitHub
  issue list. Never touches the game, the installed plugins or any issue.

  For every ticket labelled 待试玩验证 (open or closed):
    - finds its merge commits on main (commits named in its BOARD.md row plus every
      first-parent "Merge ...T-xxx...:" commit);
    - finds which plugins they changed (src/<plugin>/), judging each plugin by the newest of
      those merges that changed it;
    - decides whether the loaded version of each of those plugins contains it:
        * the version carries t<ticket> (single-ticket test build or combo)  -> included;
        * otherwise the main baseline X.Y.Z of the version: included when the ticket's merge
          commit is on main before the version moved past X.Y.Z;
        * anything that cannot be decided is reported as UNKNOWN (check by hand).

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools/playtest-ticket-check.ps1 -Log <MelonLoader>\Logs\<session>.log
#>
param(
    [Parameter(Mandatory = $true)][string[]]$Log,
    [string]$MainRef = 'origin/main',
    [string]$Label = '待试玩验证',
    [switch]$Offline
)

$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
# powershell -File passes "-Log a,b" as one string; accept comma-separated paths.
$Log = @($Log | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim().Trim('"').Trim("'") } | Where-Object { $_ })
$repo = Split-Path -Parent $PSScriptRoot
Set-Location $repo

function Invoke-Git([string[]]$GitArgs) {
    $out = & git @GitArgs 2>$null
    if ($LASTEXITCODE -ne 0) { return $null }
    return $out
}

# ---- 1. plugins this run loaded -------------------------------------------------------------
function Read-LoadedPlugins([string]$Path) {
    $lines = Get-Content -LiteralPath $Path -Encoding UTF8
    $loaded = @{}
    for ($i = 0; $i -lt $lines.Count - 1; $i++) {
        if ($lines[$i + 1] -match '^\[[\d:.]+\]\s+by NRFW research\s*$' -and
            $lines[$i] -match '^\[[\d:.]+\]\s+(?<name>.+?)\s+v(?<ver>\S+)\s*$') {
            $loaded[$Matches['name']] = $Matches['ver']
        }
    }
    $start = ''
    foreach ($l in $lines) { if ($l -match '^\[(?<t>[\d:.]+)\]') { $start = $Matches['t']; break } }
    return @{ Plugins = $loaded; Start = $start }
}

# ---- 2. plugin name -> src directory (from MelonInfo) ----------------------------------------
$pluginDir = @{}
foreach ($f in Get-ChildItem -Path (Join-Path $repo 'src') -Recurse -Filter *.cs) {
    $m = Select-String -LiteralPath $f.FullName -Pattern 'MelonInfo\(\s*typeof\([^)]*\)\s*,\s*"([^"]+)"' -Encoding UTF8 | Select-Object -First 1
    if ($m) {
        $rel = $f.FullName.Substring($repo.Length + 1) -replace '\\', '/'
        $pluginDir[$m.Matches[0].Groups[1].Value] = ($rel -split '/')[0..1] -join '/'
    }
}
$dirPlugin = @{}
foreach ($k in $pluginDir.Keys) { $dirPlugin[$pluginDir[$k]] = $k }

# ---- 3. tickets awaiting playtest verification -----------------------------------------------
$boardPath = Join-Path $repo 'docs/tickets/BOARD.md'
$board = Get-Content -LiteralPath $boardPath -Encoding UTF8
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
        if ($row -match '^\| \[T-(\d{3})\]' -and $row -match [regex]::Escape($Label)) {
            $tickets += [pscustomobject]@{ Id = "T-$($Matches[1])"; Num = [int]$Matches[1]; Issue = ''; State = '?'; Title = '' }
        }
    }
}

# A ticket can reach main through several merges (code, a later version bump, docs only, or a
# merge shared with other tickets), so collect all of them: every commit named in its BOARD.md
# row plus every first-parent "Merge ...T-xxx...:" commit on main.
$mainMerges = @(Invoke-Git @('log', $MainRef, '--first-parent', '--merges', '--format=%H%x09%s'))
function Find-MergeCommits([string]$Id) {
    $found = New-Object System.Collections.Generic.List[string]
    foreach ($row in $board) {
        if ($row -match ('^\| \[' + [regex]::Escape($Id) + '\]')) {
            foreach ($m in [regex]::Matches($row, '`([0-9a-f]{7,40})`')) {
                $sha = Invoke-Git @('rev-parse', '--verify', '--quiet', ($m.Groups[1].Value + '^{commit}'))
                if ($sha) {
                    & git merge-base --is-ancestor $sha $MainRef 2>$null
                    if ($LASTEXITCODE -eq 0 -and -not $found.Contains($sha)) { $found.Add($sha) }
                }
            }
        }
    }
    foreach ($l in $mainMerges) {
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
        & git merge-base --is-ancestor $newest $s 2>$null
        if ($LASTEXITCODE -eq 0) { $newest = $s }
    }
    return $newest
}

# ---- 4. which main commit range carries a plugin version X.Y.Z ------------------------------
$versionEndCache = @{}
function Get-VersionEnd([string]$Dir, [string]$Base) {
    $key = "$Dir|$Base"
    if ($versionEndCache.ContainsKey($key)) { return $versionEndCache[$key] }
    $csproj = Get-ChildItem -Path (Join-Path $repo $Dir) -Filter *.csproj | Select-Object -First 1
    $result = $null
    if ($csproj) {
        $path = "$Dir/$($csproj.Name)"
        $commits = Invoke-Git @('rev-list', '--first-parent', $MainRef, '--', $path)
        $newer = $null
        foreach ($c in $commits) {
            $text = (Invoke-Git @('show', "${c}:$path")) -join "`n"
            $v = if ($text -match '<Version>([^<]+)</Version>') { $Matches[1].Trim() } else { '' }
            if ($v -eq $Base) {
                if ($newer) { $result = (Invoke-Git @('rev-parse', "$newer^1")) } else { $result = (Invoke-Git @('rev-parse', $MainRef)) }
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
    if ($base -notmatch '^\d+\.\d+\.\d+$') { return @('unknown', "cannot read a main baseline from $Version") }
    $end = Get-VersionEnd $Dir $base
    if (-not $end) { return @('unknown', "baseline $base never appears on $MainRef for $Dir") }
    & git merge-base --is-ancestor $Sha $end 2>$null
    if ($LASTEXITCODE -eq 0) { return @('yes', "merged on main within baseline $base") }
    return @('no', "merged on main after baseline $base")
}

# ---- 5. report -------------------------------------------------------------------------------
foreach ($path in $Log) {
    $run = Read-LoadedPlugins $path
    Write-Output ''
    Write-Output ("=== Log: {0} (first line {1})" -f (Split-Path -Leaf $path), $run.Start)
    if ($run.Plugins.Count -eq 0) { Write-Output '  No "<name> v<version> / by NRFW research" lines found.'; continue }
    foreach ($k in ($run.Plugins.Keys | Sort-Object)) { Write-Output ("  loaded: {0} v{1}" -f $k, $run.Plugins[$k]) }
    Write-Output ''

    $rows = @()
    foreach ($t in ($tickets | Sort-Object Num)) {
        $merges = @(Find-MergeCommits $t.Id)
        $verdict = ''; $why = @(); $plugins = @()
        if ($merges.Count -eq 0) {
            $verdict = 'UNKNOWN'; $why += 'no merge commit found on main (check BOARD.md / git log)'
        } else {
            # plugin dir -> merges that changed it; judge each plugin by its newest such merge
            $byDir = @{}
            foreach ($m in $merges) {
                foreach ($f in (Invoke-Git @('diff', '--name-only', "$m^1", $m))) {
                    if ($f -like 'src/*/*') {
                        $d = ($f -split '/')[0..1] -join '/'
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
                $r = Test-Included $sha $t.Num $d $run.Plugins[$name]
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
