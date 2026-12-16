# A null plan always means full verification. Only independent plugins with a
# known test and audit contract are eligible. Shared inputs (including Classes,
# which supplies PublicBuildGate to ExcavationMode) stay on the full gate.
function Get-NrfwTicketPlan([string]$Repo) {
    function Read-GitPaths([string[]]$GitArgs) {
        $lines = & git -C $Repo @GitArgs
        if ($LASTEXITCODE) { throw "Cannot determine verification scope: git $($GitArgs[0]) failed." }
        $lines
    }
    if (Read-GitPaths @('rev-parse','--show-prefix')) { throw 'Pass the worktree root, not a subdirectory.' }
    $branch = Read-GitPaths @('branch','--show-current')
    if ($branch -cnotmatch '^[tx]/T-[0-9]+-') { return }
    $dig = $branch.StartsWith('x/')
    $trunk = if ($dig) { 'excavation' } else { 'main' }
    $refs = Read-GitPaths @('for-each-ref','--format=%(refname)',"refs/remotes/origin/$trunk","refs/heads/$trunk")
    if ("refs/remotes/origin/$trunk" -in $refs) { $ref = "refs/remotes/origin/$trunk" }
    elseif ("refs/heads/$trunk" -in $refs) { $ref = "refs/heads/$trunk" }
    else { return }
    $base = Read-GitPaths @('merge-base','HEAD',$ref)
    # The working tree relative to the fork includes committed and staged edits.
    # Show both sides of moves, plus new files not yet added to the index.
    $paths = @(Read-GitPaths @('diff','--no-renames','--name-only',$base,'--'))
    $paths += @(Read-GitPaths @('ls-files','--others','--exclude-standard'))
    $plugins = if ($dig) {
        'Allies','Arsenal','BossRematch','BountiesWillem','DarakDualBoss','Exotics','Farming','JadeStaff',
        'PvpArena','SandboxTools','Stealth','Survival','TownEconomy','Weapons','WingedMother','WorldEvents','WorldExtras'
    } else { 'Arsenal','DarakDualBoss','EchoCombo','Necromancy','Spectre','TieShanKao' }
    $extra = @{
        Arsenal = 'ArsenalRuntimeHarnessTests'
        WorldExtras = 'WorldExtrasRuntimeTests'
        TieShanKao = 'TieShanKaoRigTests'
    }
    $changes = @($paths | Where-Object { $_ -cnotmatch '^docs/tickets/T-[0-9]+\.md$' })
    if (!$changes) { return }
    foreach ($plugin in $plugins) {
        $suites = @("${plugin}Tests")
        if ($extra[$plugin]) { $suites += $extra[$plugin] }
        if ($plugin -eq 'Necromancy') {
            $suites = 'NecromancyBossRuneTests','NecromancyLookTests','NecromancyProfileTests','NecromancyReactionTests'
        }
        $audit = "${plugin}HookAudit"
        $pattern = "^(src/$plugin|tools/$audit|tests/($($suites -join '|')))/.+\.cs$"
        $tests = @($suites | ForEach-Object { "tests/$_/$_.csproj" })
        $audits = @("tools/$audit/$audit.csproj")
        $project = "src/$plugin/$plugin.csproj"
        $required = $tests + $audits + $project
        if ($changes | Where-Object { $_ -cnotmatch $pattern -and $_ -cnotin $required }) { continue }
        if ($dig) { $required += 'tools/ExcavationIcfAudit/ExcavationIcfAudit.csproj' }
        foreach ($path in $required) {
            if (!(Test-Path -LiteralPath (Join-Path $Repo $path) -PathType Leaf)) { return }
        }
        # The audit expects the normal Release DLL. Never pair a redirected
        # build with an old DLL left in that directory by a previous run.
        if ($project -cin $changes) {
            $diff = Read-GitPaths @('diff','--no-ext-diff','--no-textconv','-U0',$base,'--',$project)
            $edits = @($diff -cmatch '^[-+](?![-+]{2} )')
            if (!$edits -or ($edits -cnotmatch '^[-+]\s*<(Version|InformationalVersion)>[0-9A-Za-z.+-]+</\1>\s*$')) { return }
        }
        # A second plugin may compile the same files (e.g. consolidated public builds).
        foreach ($other in Get-ChildItem -Path (Join-Path $Repo 'src/*/*.csproj') -File) {
            if ($other.BaseName -eq $plugin) { continue }
            $xml = (Get-Content -LiteralPath $other.FullName -Raw).Replace('\','/')
            if ($xml -match "/$plugin/") { return }
        }
        return @{
            Plugin = $plugin
            Tests = $tests
            Audits = $audits
            VersionAudit = !$dig -and $plugin -in 'Arsenal','DarakDualBoss','EchoCombo'
        }
    }
}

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
