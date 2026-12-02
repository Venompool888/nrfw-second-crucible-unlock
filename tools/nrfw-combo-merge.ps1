#Requires -Version 7.0
# T-122: merge one ticket branch into a combo (playtest) branch safely, or check an existing merge.
#
#   pwsh -NoProfile -File tools/nrfw-combo-merge.ps1 -Root <combo worktree> -Source origin/x/T-095-...
#   pwsh -NoProfile -File tools/nrfw-combo-merge.ps1 -Root <combo worktree> -Check <merge commit> [-Against HEAD]
#
# Merge mode: requires a clean combo/* branch (no staged, unstaged or untracked files) and a source of the
# same line, runs `git merge --no-ff --no-edit`, resolves conflict blocks that differ only by version
# strings to the combo side (block by block, never the whole file), commits when nothing else is left,
# then runs the completeness check.
# Exit codes: 0 merged and complete, or source already contained; 2 real conflicts left (merge stays in
# progress for a human or worker; rerun with -Check <commit> after committing); 3 completeness check
# found lines to inspect.
[CmdletBinding(DefaultParameterSetName = 'Merge')]
param(
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory, ParameterSetName = 'Merge')][string]$Source,
    [Parameter(Mandatory, ParameterSetName = 'Check')][string]$Check,
    [Parameter(ParameterSetName = 'Check')][string]$Against,
    [Parameter(ParameterSetName = 'Merge')][switch]$NoCommit,
    [Parameter(ParameterSetName = 'Merge')][switch]$AllowNonCombo,
    [Parameter(ParameterSetName = 'Merge')][switch]$AllowCrossLine,
    [string]$VersionPattern
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NrfwComboMerge.ps1')
$Root = (Resolve-Path -LiteralPath $Root).Path
$pattern = if ($VersionPattern) { $VersionPattern } else { $script:NrfwVersionPattern }

function Write-Completeness([string]$Commit, [string]$Result) {
    $report = @(Test-NrfwMergeCompleteness -Root $Root -Merge $Commit -Against $Result -Pattern $pattern)
    if (-not $report) { Write-Host "COMPLETE: every line the merged branch added is in $(if ($Result) { $Result } else { $Commit }) (version strings normalised; lines under 8 characters not checked)."; return 0 }
    Write-Host "INSPECT: lines the merged branch added that are not in the result (may be legitimate rewrites):"
    foreach ($r in $report) {
        Write-Host ("  {0}{1}: {2} line(s)" -f $r.File, $(if ($r.Deleted) { ' (deleted in result)' } else { '' }), $r.Missing.Count)
        $r.Missing | Select-Object -First 3 | ForEach-Object { Write-Host ("      " + $_.Substring(0, [Math]::Min(110, $_.Length))) }
    }
    3
}

if ($PSCmdlet.ParameterSetName -eq 'Check') { exit (Write-Completeness $Check $Against) }

$branch = ((Invoke-NrfwGit $Root @('branch', '--show-current')).Lines | Select-Object -First 1)
if (-not $AllowNonCombo -and $branch -notlike 'combo/*') { throw "Refusing to merge into '$branch': this tool is for combo/* playtest branches (use -AllowNonCombo deliberately)." }
if (-not $AllowCrossLine) {
    $targetLine = Get-NrfwBranchLine $branch; $sourceLine = Get-NrfwBranchLine $Source
    if (-not $sourceLine) { throw "Cannot tell which line '$Source' belongs to; pass a branch name (origin/x/..., origin/t/...) or -AllowCrossLine deliberately." }
    if ($targetLine -and $targetLine -ne $sourceLine) { throw "Refusing cross-line merge: '$Source' is $sourceLine, '$branch' is $targetLine. The two lines never merge into each other; port the fix with a ticket on the target line." }
}
$dirty = @((Invoke-NrfwGit $Root @('status', '--porcelain', '--untracked-files=normal')).Lines | Where-Object { $_ })
if ($dirty) { throw "Working tree has uncommitted or untracked files; commit, clean or ignore them first: $($dirty[0..([Math]::Min(4, $dirty.Count - 1))] -join '; ')" }

$before = (Invoke-NrfwGit $Root @('rev-parse', 'HEAD')).Lines[0]
$mergeArgs = @('merge', '--no-ff', '--no-edit')
if ($NoCommit) { $mergeArgs += '--no-commit' }
$merge = Invoke-NrfwGit $Root ($mergeArgs + $Source) -AllowFailure
if ($merge.Code) {
    $conflicts = @((Invoke-NrfwGit $Root @('diff', '--name-only', '--diff-filter=U')).Lines | Where-Object { $_ })
    if (-not $conflicts) { throw "git merge failed without conflicts: $($merge.Lines -join ' ')" }
    $result = Resolve-NrfwVersionOnlyConflicts -Root $Root -Pattern $pattern
    Write-Host ("Version-only conflicts resolved to the combo side: {0}" -f $result.Resolved.Count)
    if ($result.Remaining.Count) {
        Write-Host "CONFLICTS LEFT (merge still in progress; resolve block by block, commit, then run -Check <commit>):"
        $result.Remaining | ForEach-Object { Write-Host "  $_" }
        exit 2
    }
    if ($NoCommit) { Write-Host "All conflicts were version-only; staged, not committed (-NoCommit)."; exit 0 }
    Invoke-NrfwGit $Root @('commit', '--no-edit') | Out-Null
} elseif ($NoCommit) {
    if (-not (Test-Path -LiteralPath (Join-Path (Invoke-NrfwGit $Root @('rev-parse', '--absolute-git-dir')).Lines[0] 'MERGE_HEAD'))) { Write-Host "ALREADY CONTAINED: $Source is already merged into $branch."; exit 0 }
    Write-Host "Merged without conflicts; staged, not committed (-NoCommit). Run -Check <commit> after committing."
    exit 0
}
$after = (Invoke-NrfwGit $Root @('rev-parse', 'HEAD')).Lines[0]
if ($branch -clike 'combo/public-*') { Reset-NrfwPluginVersions $Root }
if ($after -eq $before) { Write-Host "ALREADY CONTAINED: $Source is already merged into $branch; nothing to do."; exit 0 }
Write-Host ("MERGED $Source into $branch at " + $after.Substring(0, 12))
exit (Write-Completeness $after 'HEAD')
