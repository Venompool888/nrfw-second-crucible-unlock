#Requires -Version 7.0
# T-122: functions for merging ticket branches into a combo (playtest) branch. Dot-source; defines functions only.
#
# Two lessons from 2026-12-03:
# - Most combo conflicts are version strings only (csproj <Version>, Policy Version consts, test asserts).
#   Resolving such a file with `git checkout --ours` takes the WHOLE ours file and silently drops the
#   ticket's cleanly merged hunks elsewhere in it (T-091 DuelHudLogPolicy, T-087 harness call were lost).
#   Only the conflict blocks may be replaced.
# - After every merge, check that the ticket's added lines actually reached the result.

# Only normalise a bare release number inside the project's <Version> element, not arbitrary data.
$script:NrfwVersionPattern = '(?<=<Version>)\d+\.\d+\.\d+(?=</Version>)|\d+\.\d+\.\d+-(?:combo\.\d{8}-\d+|t\d{3,}\.\d+)'
# Markers only count at the start of a line, as git writes them.
$script:NrfwConflictBlock = '(?ms)^<<<<<<< [^\r\n]*\r?\n(.*?)(?:^\|\|\|\|\|\|\| [^\r\n]*\r?\n.*?)?^=======\r?\n(.*?)^>>>>>>> [^\r\n]*(?:\r?\n|\z)'
$script:NrfwStrictUtf8 = [Text.UTF8Encoding]::new($false, $true)
# Placeholder that cannot occur in source text, so a literal "VERSION" in code never compares equal to a version.
$script:NrfwVersionToken = [string][char]1 + 'NRFW-VERSION' + [char]1

function Invoke-NrfwGit {
    param([Parameter(Mandatory)][string]$Root, [Parameter(Mandatory)][string[]]$GitArgs, [switch]$AllowFailure)
    # core.quotePath=false: non-ASCII paths come back verbatim instead of C-quoted.
    $out = & git -c core.quotePath=false -C $Root @GitArgs 2>&1
    $code = $LASTEXITCODE
    if ($code -and -not $AllowFailure) { throw "git $($GitArgs -join ' ') failed ($code): $($out -join ' ')" }
    [pscustomobject]@{ Code = $code; Lines = @($out | ForEach-Object { "$_" }) }
}

# Returns the text with every conflict block whose two sides differ only by version strings replaced by
# the ours side, or $null if any block differs in something else (the file then needs a human).
# Comparison is ordinal and exact apart from the version strings; a block must contain a version string.
function Resolve-NrfwVersionOnlyText {
    param([Parameter(Mandatory)][AllowEmptyString()][string]$Text, [string]$Pattern = $script:NrfwVersionPattern)
    $state = @{ Bad = $false; Blocks = 0 }
    $resolved = [regex]::Replace($Text, $script:NrfwConflictBlock, {
        param($m)
        $state.Blocks++
        $ours = $m.Groups[1].Value; $theirs = $m.Groups[2].Value
        $hasVersion = ($ours -match $Pattern) -or ($theirs -match $Pattern)
        if (-not $hasVersion -or (($ours -replace $Pattern, $script:NrfwVersionToken) -cne ($theirs -replace $Pattern, $script:NrfwVersionToken))) { $state.Bad = $true }
        $ours
    })
    if ($state.Blocks -eq 0 -or $state.Bad) { return $null }
    if ($resolved -match '(?m)^(?:(?:<<<<<<<|>>>>>>>|\|\|\|\|\|\|\|) |=======\r?$)') { return $null }   # unpaired or unparsed markers
    $resolved
}

# During a conflicted merge: resolve version-only files in place (staged), return what is left.
function Resolve-NrfwVersionOnlyConflicts {
    param([Parameter(Mandatory)][string]$Root, [string]$Pattern = $script:NrfwVersionPattern)
    $resolved = @(); $remaining = @()
    foreach ($file in (Invoke-NrfwGit $Root @('diff', '--name-only', '--diff-filter=U')).Lines) {
        if (-not $file) { continue }
        $path = Join-Path $Root $file
        if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { $remaining += $file; continue }   # delete/modify conflict
        $bytes = [IO.File]::ReadAllBytes($path)
        if ($bytes -contains 0) { $remaining += $file; continue }                                    # binary
        $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
        try { $text = $script:NrfwStrictUtf8.GetString($bytes, $(if ($bom) { 3 } else { 0 }), $bytes.Length - $(if ($bom) { 3 } else { 0 })) }
        catch { $remaining += $file; continue }                                                      # not UTF-8: never rewrite
        $new = Resolve-NrfwVersionOnlyText -Text $text -Pattern $Pattern
        if ($null -eq $new) { $remaining += $file; continue }
        [IO.File]::WriteAllText($path, $new, [Text.UTF8Encoding]::new($bom))
        Invoke-NrfwGit $Root @('add', '--', $file) | Out-Null
        $resolved += $file
    }
    [pscustomobject]@{ Resolved = $resolved; Remaining = $remaining }
}

# Public combo builds derive their suffix from the branch, even when an old csproj merged cleanly.
function Reset-NrfwPluginVersions([string]$Root) {
    $changed = foreach ($file in (Invoke-NrfwGit $Root @('ls-files','--','src/*.csproj')).Lines) {
        $path = Join-Path $Root $file
        $project = [Xml.XmlDocument]::new()
        $project.PreserveWhitespace = $true
        $project.Load($path)
        $edited = $false
        foreach ($version in $project.SelectNodes('/Project/PropertyGroup/Version')) {
            if ($version.InnerText -match '^(\d+\.\d+\.\d+)-\S+$') {
                $version.InnerText = $Matches[1]
                $edited = $true
            }
        }
        if ($edited) { $project.Save($path); $file }
    }
    if ($changed) {
        Invoke-NrfwGit $Root (@('commit','--only','-m','combo: normalize plugin versions','--') + @($changed)) | Out-Null
        Write-Host 'Normalized public combo plugin versions in a separate commit.'
    }
}

# For merge commit $Merge: every line the merged-in side (second parent) added relative to the merge base
# should appear in the merge result's copy of that file, at least as often as the merged-in side has it.
# Version strings are normalised on both sides, so a line that differs only by version still counts.
# Returns one entry per file with missing lines. Heuristic: an integration may legitimately rewrite a
# line, and lines shorter than -MinLength (e.g. "return;") are not checked, so every hit needs a look
# and a clean result is strong but not absolute evidence.
# -Against compares with a later commit instead of the merge itself (when integration fixes were
# committed separately after the merge).
function Test-NrfwMergeCompleteness {
    param([Parameter(Mandatory)][string]$Root, [string]$Merge = 'HEAD', [string]$Against, [string]$Pattern = $script:NrfwVersionPattern, [int]$MinLength = 8)
    if (-not $Against) { $Against = $Merge }
    elseif ((Invoke-NrfwGit $Root @('merge-base', '--is-ancestor', $Merge, $Against) -AllowFailure).Code) { throw "-Against $Against must be the merge $Merge itself or a later commit on top of it." }
    $parents = (Invoke-NrfwGit $Root @('rev-list', '--parents', '-n', '1', $Merge)).Lines[0] -split ' '
    if ($parents.Count -lt 3) { throw "$Merge is not a merge commit." }
    $ours = $parents[1]; $theirs = $parents[2]
    $base = (Invoke-NrfwGit $Root @('merge-base', $ours, $theirs)).Lines[0]
    $token = $script:NrfwVersionToken
    $norm = { param($s) ($s -replace $Pattern, $token).Trim() }   # keys are compared ordinally
    $report = @()
    foreach ($file in (Invoke-NrfwGit $Root @('diff', '--name-only', '--diff-filter=AMR', $base, $theirs)).Lines) {
        if (-not $file) { continue }
        $diff = (Invoke-NrfwGit $Root @('diff', '-U0', $base, $theirs, '--', $file)).Lines
        $added = @($diff | Where-Object { $_.StartsWith('+') -and -not $_.StartsWith('+++') } |
            ForEach-Object { & $norm $_.Substring(1) } | Where-Object { $_.Length -ge $MinLength })
        if (-not $added) { continue }
        $show = Invoke-NrfwGit $Root @('show', "${Against}:$file") -AllowFailure
        $theirsFile = (Invoke-NrfwGit $Root @('show', "${theirs}:$file")).Lines
        $count = [Collections.Generic.Dictionary[string, int]]::new([StringComparer]::Ordinal)
        if (-not $show.Code) { foreach ($l in $show.Lines) { $k = & $norm $l; $count[$k] = 1 + $(if ($count.ContainsKey($k)) { $count[$k] } else { 0 }) } }
        $need = [Collections.Generic.Dictionary[string, int]]::new([StringComparer]::Ordinal)
        foreach ($l in $theirsFile) { $k = & $norm $l; $need[$k] = 1 + $(if ($need.ContainsKey($k)) { $need[$k] } else { 0 }) }
        $have = { param($d, $k) if ($d.ContainsKey($k)) { $d[$k] } else { 0 } }
        $missing = @($added | Sort-Object -Unique -CaseSensitive | Where-Object { (& $have $count $_) -lt (& $have $need $_) })
        if ($missing) { $report += [pscustomobject]@{ File = $file; Missing = @($missing | ForEach-Object { $_.Replace($token, 'VERSION') }); Deleted = [bool]$show.Code } }
    }
    $report
}

# Line of a branch name: excavation (x/*, combo/excavation-*, excavation), public (t/*, combo/public-*, main), or $null.
function Get-NrfwBranchLine {
    param([Parameter(Mandatory)][string]$Ref)
    $name = $Ref -replace '^(refs/heads/|refs/remotes/)?(origin/)?', ''
    if ($name -like 'x/*' -or $name -like 'combo/excavation-*' -or $name -eq 'excavation') { return 'excavation' }
    if ($name -like 't/*' -or $name -like 'combo/public-*' -or $name -eq 'main') { return 'public' }
    $null
}
