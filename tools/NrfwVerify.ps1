# Verify the GitHub-driven board against the ticket branch's merge base.
function Assert-NrfwBoardUnchanged([string]$Repo) {
    $board = 'docs/tickets/BOARD.md'
    if (!(Get-Command git -CommandType Application -ErrorAction SilentlyContinue)) { Write-Warning 'Skipping BOARD.md check: Git unavailable.'; return }
    . (Join-Path $PSScriptRoot 'NrfwInstall.Tree.ps1')
    $branchRow = Invoke-NrfwGitLines $Repo @('rev-parse','--abbrev-ref','HEAD') -Optional
    if (!$branchRow) { Write-Warning 'Skipping BOARD.md check: no Git HEAD.'; return }
    $branch = $branchRow[0]
    if ($branch -cin 'main','excavation' -or $branch -clike 'combo/*') { return }
    function Get-TrunkTip($name) {
        foreach ($ref in "refs/remotes/origin/$name", "refs/heads/$name") {
            $tip = Invoke-NrfwGitLines $Repo @('rev-parse','--verify','--quiet',$ref) -Optional
            if ($tip) { return $tip[0] }
        }
    }
    $main = Get-TrunkTip main
    $dig = Get-TrunkTip excavation
    $head = (Invoke-NrfwGitLines $Repo @('rev-parse','HEAD'))[0]
    $line = Get-NrfwBranchLine $Repo $branch $head $main $dig
    $trunk = if ($line -eq 'excavation') { $dig } else { $main }
    if (!$trunk) { Write-Warning "Skipping BOARD.md check: missing $line trunk."; return }
    # Shallow clones or $PSNativeCommandUseErrorActionPreference can turn a missing merge-base into an exception.
    try { $baseRow = Invoke-NrfwGitLines $Repo @('merge-base',$head,$trunk) -Optional } catch { $baseRow = $null }
    if (!$baseRow) { Write-Warning "Skipping BOARD.md check: no merge-base with $line trunk."; return }
    $base = $baseRow[0]
    try { $original = Invoke-NrfwGitLines $Repo @('show',"${base}:$board") -Optional } catch { $original = $null }
    if (!($original -match 'nrfw:github-board')) { return }
    # Check the branch tip, index and worktree; a local restore cannot hide a committed change.
    foreach ($target in @(@($base,$head), @('--cached',$base), @($base))) {
        & git -C $Repo diff --quiet @target -- $board
        if ($LASTEXITCODE -eq 1) { throw '看板由 GitHub 驱动，不要在工单分支修改 BOARD.md' }
        if ($LASTEXITCODE) { throw 'Cannot check BOARD.md against merge-base.' }
    }
}
