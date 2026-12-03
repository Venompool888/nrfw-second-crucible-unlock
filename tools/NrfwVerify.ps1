# Verify the GitHub-driven board against the ticket branch's merge base.
function Assert-NrfwBoardUnchanged([string]$Repo) {
    $board = 'docs/tickets/BOARD.md'
    . (Join-Path $PSScriptRoot 'NrfwInstall.Tree.ps1')
    function Get-TrunkTip($name) {
        foreach ($ref in "refs/remotes/origin/$name", "refs/heads/$name") {
            $tip = Invoke-NrfwGitLines $Repo @('rev-parse','--verify','--quiet',$ref) -Optional
            if ($tip) { return $tip[0] }
        }
    }
    # Handle git's exit codes ourselves: a missing optional ref is normal, and diff exit 1 is evidence.
    $PSNativeCommandUseErrorActionPreference = $false
    try {
        if (!(Get-Command git -CommandType Application -ErrorAction SilentlyContinue)) { throw 'Git unavailable.' }
        $branch = (Invoke-NrfwGitLines $Repo @('rev-parse','--abbrev-ref','HEAD'))[0]
        if ($branch -cin 'main','excavation' -or $branch -clike 'combo/*') { return }
        $main = Get-TrunkTip main
        $dig = Get-TrunkTip excavation
        $head = (Invoke-NrfwGitLines $Repo @('rev-parse','HEAD'))[0]
        $line = Get-NrfwBranchLine $Repo $branch $head $main $dig
        $trunk = if ($line -eq 'excavation') { $dig } else { $main }
        if (!$trunk) { throw "missing $line trunk." }
        $base = (Invoke-NrfwGitLines $Repo @('merge-base',$head,$trunk))[0]
        if (!(Invoke-NrfwGitLines $Repo @('ls-tree','--name-only',$base,'--',$board))) { return }
        $original = Invoke-NrfwGitLines $Repo @('show',"${base}:$board")
        if (!($original -match 'nrfw:github-board')) { return }
        # A local restore must not hide a committed or staged change.
        foreach ($target in @(@($base,$head), @('--cached',$base), @($base))) {
            & git -C $Repo diff --quiet @target -- $board
            if ($LASTEXITCODE -eq 1) { break }
            if ($LASTEXITCODE) { throw "git diff failed (exit $LASTEXITCODE)." }
        }
    } catch { Write-Warning "Skipping BOARD.md check: $($_.Exception.Message)"; return }
    if ($LASTEXITCODE -eq 1) { throw '看板由 GitHub 驱动，不要在工单分支修改 BOARD.md' }
}
