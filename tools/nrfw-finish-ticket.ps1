#Requires -Version 7.0
# T-122: finish a reviewed piece of work on a ticket branch: stage the usual source paths, commit,
# privacy-scan everything that is about to become public, push, open the PR (or comment on the open one)
# and move the issue label 进行中 -> 待合入. The ticket id comes from the branch name and the issue number
# is looked up (or checked) by title, so a PR number can no longer be passed by mistake.
#
#   pwsh -NoProfile -File tools/nrfw-finish-ticket.ps1 -Root <worktree> -Title "T-095: ..." -Summary "..." `
#        [-Round "Round 4"] [-Base excavation] [-Issue 163] [-Trailer "Co-Authored-By: ..."] [-PrFooter "..."] `
#        [-NoPush] [-AllowPrivacyHits]
#
# Privacy hits stop the script before anything is pushed; review them, fix the commit, or pass
# -AllowPrivacyHits once you have confirmed they are not private data (e.g. synthetic test fixtures).
# Coordinator sessions only: workers hand over a worktree and never run this (see docs/WORKFLOW-TOOLS.md).
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory)][string]$Title,
    [Parameter(Mandatory)][string]$Summary,
    [string]$Round = '',
    [string]$Base,
    [int]$Issue,
    [string]$Ticket,
    [string[]]$Trailer = @(),
    [string]$PrFooter = '',
    [string[]]$Paths = @('src', 'tests', 'tools', 'docs', 'research', 'verify-excavation.ps1', 'verify-local.ps1', 'BUILD.md'),
    [string]$Repo = 'Venompool888/nrfw-second-crucible-unlock',
    [switch]$NoPush,
    [switch]$AllowPrivacyHits
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NrfwFinishTicket.ps1')
# Not named Git: PowerShell command lookup is case-insensitive and functions win over git.exe.
function Invoke-FinishGit([string[]]$GitArgs) {
    $out = & git -c core.quotePath=false -C $Root @GitArgs 2>&1
    if ($LASTEXITCODE) { throw "git $($GitArgs -join ' ') failed ($LASTEXITCODE): $($out -join ' ')" }
    @($out | ForEach-Object { "$_" })
}
$Root = (Resolve-Path -LiteralPath $Root).Path
$branch = (Invoke-FinishGit @('branch', '--show-current') | Select-Object -First 1)
if (-not $branch) { throw "Detached HEAD in $Root." }
if ($branch -in 'main', 'excavation') { throw "Refusing to commit on trunk '$branch'; work on a ticket branch." }
if (-not $Base) { $Base = Get-NrfwDefaultBase $branch }
$branchTicket = Get-NrfwTicketId $branch
if ($Ticket -and $branchTicket -and $Ticket -ne $branchTicket) { throw "-Ticket $Ticket does not match branch '$branch' ($branchTicket)." }
if (-not $Ticket) { $Ticket = $branchTicket }
if ($Issue) {
    # An explicit number must be an issue (not a PR) of this ticket.
    if (-not $Ticket) { throw "Cannot check -Issue #$Issue without a ticket id; pass -Ticket T-xxx." }
    $view = gh issue view $Issue -R $Repo --json title,url 2>$null | ConvertFrom-Json
    if ($LASTEXITCODE -or -not $view -or $view.url -notmatch '/issues/\d+$') { throw "#$Issue is not an issue in $Repo (a PR number?)." }
    if ($view.title -notmatch ('^' + [regex]::Escape($Ticket) + '(?![0-9])')) { throw "#$Issue is '$($view.title)', not $Ticket." }
} else {
    if (-not $Ticket) { throw "No ticket id in branch '$branch'; pass -Ticket T-xxx or -Issue <number>." }
    $issues = gh issue list -R $Repo --state all --limit 30 --search "$Ticket in:title" --json number,title | ConvertFrom-Json
    if ($LASTEXITCODE) { throw "gh issue list failed." }
    $Issue = Resolve-NrfwTicketIssue -Ticket $Ticket -Issues @($issues)
}
Write-Host "branch $branch -> base $Base, $Ticket issue #$Issue"

$tmp = Join-Path ([IO.Path]::GetTempPath()) ('nrfw-finish-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tmp | Out-Null
try {
    $existingPaths = @($Paths | Where-Object { Test-Path -LiteralPath (Join-Path $Root $_) })
    # --no-renames: a staged rename from outside -Paths shows its deleted source too.
    $preStaged = @(Invoke-FinishGit @('diff', '--cached', '--name-only', '--no-renames') | Where-Object { $_ })
    $outside = @($preStaged | Where-Object { $f = $_; -not ($existingPaths | Where-Object { $f -eq $_ -or $f.StartsWith("$_/") }) })
    if ($outside) { throw "Already staged outside -Paths (add them to -Paths or unstage): $($outside -join ', ')" }
    if ($existingPaths) { Invoke-FinishGit (@('add', '-A', '--') + $existingPaths) | Out-Null }
    if (Invoke-FinishGit @('diff', '--cached', '--name-only')) {
        $mf = Join-Path $tmp 'commit.txt'
        [IO.File]::WriteAllText($mf, (New-NrfwCommitMessage -Title $Title -Summary $Summary -Issue $Issue -Trailer $Trailer), [Text.UTF8Encoding]::new($false))
        Invoke-FinishGit @('commit', '-q', '-F', $mf) | Out-Null
    } else { Write-Host "nothing staged" }
    Write-Host ("HEAD " + (Invoke-FinishGit @('log', '--oneline', '-1')))
    $left = Invoke-FinishGit @('status', '--short')
    if ($left) { Write-Host "UNCOMMITTED LEFT (outside -Paths):"; $left | ForEach-Object { Write-Host "  $_" } }

    # Scan what becomes public: identities and messages of the new commits, every new commit's own patch
    # (a value added in one commit and removed in the next is still published; -m --first-parent also
    # shows merge resolutions, which plain `git log -p` hides), and the PR text.
    Invoke-FinishGit @('fetch', '-q', 'origin', $Base) | Out-Null
    $upstream = "origin/$Base"
    $scan = @(Invoke-FinishGit @('log', '--format=%an <%ae>%n%cn <%ce>%n%B', "$upstream..HEAD"))
    $scan += Invoke-FinishGit @('log', '-p', '-m', '--first-parent', '--format=', "$upstream..HEAD")
    $scan += @($Title, $Summary, $Round, $PrFooter) + $Trailer
    $hits = @(Find-NrfwPrivacyHits -Lines $scan)
    if ($hits) {
        Write-Host "PRIVACY HITS:"
        $hits | Select-Object -First 15 | ForEach-Object { $l = $_.Trim(); Write-Host ("  " + $l.Substring(0, [Math]::Min(160, $l.Length))) }
        if (-not $AllowPrivacyHits) { throw "Not pushed: review the privacy hits above, amend the commit, or rerun with -AllowPrivacyHits if they are not private." }
    }
    if ($NoPush) { Write-Host "-NoPush: committed locally only."; return }

    Invoke-FinishGit @('push', '-u', 'origin', $branch) | Select-Object -Last 1 | ForEach-Object { Write-Host $_ }
    $existing = gh pr list -R $Repo --head $branch --base $Base --state open --json number --jq '.[0].number' 2>$null
    if ($LASTEXITCODE) { throw "gh pr list failed; the branch is pushed but no PR was touched." }
    if ($existing) {
        $cf = Join-Path $tmp 'comment.md'
        [IO.File]::WriteAllText($cf, (@($Round, $Summary) | Where-Object { $_ }) -join "`n`n", [Text.UTF8Encoding]::new($false))
        $out = gh pr comment $existing -R $Repo --body-file $cf 2>&1
        if ($LASTEXITCODE) { throw "gh pr comment failed: $out" }
        Write-Host "PR #$existing comment: $($out | Select-Object -Last 1)"
    } else {
        $bf = Join-Path $tmp 'body.md'
        [IO.File]::WriteAllText($bf, ((@("Refs #$Issue", $Summary, $PrFooter) | Where-Object { $_ }) -join "`n`n"), [Text.UTF8Encoding]::new($false))
        # Long bodies with <a|b>-like tokens have broken gh's GraphQL call before; keep the body plain.
        $out = gh pr create -R $Repo --base $Base --head $branch --title $Title --body-file $bf 2>&1
        if ($LASTEXITCODE) { throw "gh pr create failed: $out" }
        Write-Host "PR: $($out | Select-Object -Last 1)"
    }
    gh issue edit $Issue -R $Repo --remove-label '进行中' --add-label '待合入' *> $null
    $labelFailed = [bool]$LASTEXITCODE
} finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}
if ($labelFailed) { Write-Error "Pushed and PR updated, but #$Issue could not be moved to 待合入; set the label by hand." -ErrorAction Continue; exit 1 }
