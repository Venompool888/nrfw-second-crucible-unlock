# Resolve executables against the caller's PATH before reducing the child environment.
function Resolve-NrfwVerifyTool([string]$Override, [string]$Preferred, [string[]]$Commands) {
    if ($Override) { return (Get-Command $Override -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source }
    if (Test-Path -LiteralPath $Preferred -PathType Leaf) { return (Get-Item -LiteralPath $Preferred).FullName }
    foreach ($name in $Commands) {
        $command = Get-Command $name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($command) { return $command.Source }
    }
    throw "Cannot find $Preferred or $($Commands -join '/') on PATH."
}

function Set-NrfwVerifyPath([string]$Dotnet) {
    if ($env:OS -eq 'Windows_NT') {
        $git = (Get-Command git -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
        $env:PATH = @((Split-Path $git), (Split-Path $Dotnet), $PSHOME, "$env:SystemRoot\System32", $env:SystemRoot,
            "$env:SystemRoot\System32\WindowsPowerShell\v1.0") -join ';'
    }
}

function Assert-NrfwBoardUnchanged([string]$Repo) {
    $board = 'docs/tickets/BOARD.md'
    $path = Join-Path $Repo $board
    if (!(Test-Path -LiteralPath $path) -or !(Select-String -LiteralPath $path -SimpleMatch 'nrfw:github-board' -Quiet)) { return }
    . (Join-Path $PSScriptRoot 'NrfwInstall.Tree.ps1')
    $branch = (Invoke-NrfwGitLines $Repo @('rev-parse','--abbrev-ref','HEAD'))[0]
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
    if (!$trunk) { throw "Cannot check BOARD.md: missing $line trunk." }
    $base = (Invoke-NrfwGitLines $Repo @('merge-base',$head,$trunk))[0]
    & git -C $Repo diff --quiet $base -- $board
    if ($LASTEXITCODE -eq 1) { throw '看板由 GitHub 驱动，不要在工单分支修改 BOARD.md' }
    if ($LASTEXITCODE) { throw 'Cannot check BOARD.md against merge-base.' }
}
