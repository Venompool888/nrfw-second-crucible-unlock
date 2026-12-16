#Requires -Version 7.0
# T-122: combo merge (version-only conflict blocks, completeness check), finish-ticket helpers and the
# shared build environment. Pure git fixtures in a temp directory; no network, no game.
# Sample private-looking values are assembled at run time so this file itself passes the privacy scan.
$ErrorActionPreference = 'Stop'
$tools = Join-Path $PSScriptRoot '../tools'
. (Join-Path $tools 'NrfwComboMerge.ps1')
. (Join-Path $tools 'NrfwFinishTicket.ps1')
. (Join-Path $tools 'NrfwEnv.ps1')
$root = Join-Path ([IO.Path]::GetTempPath()) ('nrfw-workflow-test-' + [guid]::NewGuid())
$script:passed = 0
function Assert($condition, [string]$message) {
    if (-not $condition) { throw "FAIL: $message" }
    $script:passed++
}
function Put([string]$path, [string]$text) {
    [IO.Directory]::CreateDirectory((Split-Path -Parent $path)) | Out-Null
    [IO.File]::WriteAllText($path, $text, [Text.UTF8Encoding]::new($false))
}
function G([string]$repo, [string[]]$GitArgs) {
    $out = & git -C $repo @GitArgs 2>&1
    if ($LASTEXITCODE) { throw "Fixture git failed: $($GitArgs -join ' '): $out" }
    @($out | ForEach-Object { "$_" })
}
function New-Repo([string]$name) {
    $repo = Join-Path $root $name
    New-Item -ItemType Directory -Force $repo | Out-Null
    G $repo @('init', '-q', '-b', 'main') | Out-Null
    G $repo @('config', 'user.email', ('fixture' + '@' + 'example.invalid')) | Out-Null
    G $repo @('config', 'user.name', 'fixture') | Out-Null
    G $repo @('config', 'core.autocrlf', 'false') | Out-Null
    $repo
}
function Commit([string]$repo, [string]$message) { G $repo @('add', '-A') | Out-Null; G $repo @('commit', '-q', '-m', $message) | Out-Null }
function Policy([string]$version, [string]$extra = '', [string]$nl = "`n") {
    (@('namespace Demo', '{', '    internal static class DemoPolicy', '    {',
       "        internal const string Version = `"$version`";", '', '        internal static int Limit => 64;') +
     @($(if ($extra) { $extra })) + @('    }', '}', '')) -join $nl
}
$mergeScript = Join-Path $tools 'nrfw-combo-merge.ps1'
function Invoke-Merge([string]$repo, [string[]]$extra) {
    $out = & pwsh -NoProfile -File $mergeScript -Root $repo @extra 2>&1
    [pscustomobject]@{ Code = $LASTEXITCODE; Text = ($out | ForEach-Object { "$_" }) -join "`n" }
}
function Block([string]$ours, [string]$theirs) { "<<<<<<< HEAD`n$ours=======`n$theirs>>>>>>> theirs`n" }

try {
    # Full gates must preserve the actual audit inputs and propagate failures.
    . "$tools/verification/Batch.ps1"
    $batchDir = Join-Path $root 'batch'
    Put "$batchDir/Test.csproj" '<Project />'
    $steps = [Collections.Generic.List[object]]::new()
    Add-NrfwSdkStep $steps @('run','--project',"$batchDir/Test.csproj",'-c','Release','--','--db','offline',"$batchDir/Plugin.dll")
    Assert ($steps.Count -eq 1 -and $steps[0].Parameters.Count -eq 3 -and $steps[0].Parameters[0] -ceq '--db') 'audit arguments reach the executable unchanged'
    $outputs = @{}
    $outputs[$steps[0].Project] = "$batchDir/Test.dll"
    Put "$batchDir/Plugin.dll" 'old output'
    $blocked = try { Assert-NrfwBatchOutputs $steps $outputs; $false } catch { $_ -match 'outside the current build' }
    Assert $blocked 'a leftover DLL cannot stand in for a redirected build output'
    $outputs['plugin'] = [IO.Path]::GetFullPath("$batchDir/Plugin.dll")
    Assert-NrfwBatchOutputs $steps $outputs
    $blocked = try { Add-NrfwSdkStep $steps @('publish','test'); $false } catch { $_ -match 'Unsupported' }
    Assert $blocked 'unrecognised SDK operations fail closed'
    Put "$batchDir/gate.ps1" 'param($Dotnet) exit 17'
    & pwsh -NoProfile -File "$tools/verification/Excavation.ps1" -Gate "$batchDir/gate.ps1" -Sdk unused | Out-Null
    Assert ($LASTEXITCODE -eq 17) 'a gate can reject its input before running the batch'

    # --- 1. pure text resolution ---------------------------------------------------------------------
    $versionOnly = "a`n" + (Block "  Version = `"0.1.0-combo.20261203-1`";`n" "  Version = `"0.1.0-t091.3`";`n") + "b`n"
    Assert ((Resolve-NrfwVersionOnlyText -Text $versionOnly) -eq "a`n  Version = `"0.1.0-combo.20261203-1`";`nb`n") 'version-only block resolves to the combo side'
    $crlf = $versionOnly -replace "`n", "`r`n"
    Assert ((Resolve-NrfwVersionOnlyText -Text $crlf) -eq ("a`n  Version = `"0.1.0-combo.20261203-1`";`nb`n" -replace "`n", "`r`n")) 'CRLF conflict blocks are recognised (the 12-03 regex missed them)'
    Assert ($null -eq (Resolve-NrfwVersionOnlyText -Text (Block "        Run(1);`n" "        TestDuelHudLogs();`n        Run(1);`n"))) 'a block that differs in code is left for a human'
    Assert ($null -eq (Resolve-NrfwVersionOnlyText -Text (Block "  V = `"0.1.0-combo.20261203-1`"; Run();`n" "  V = `"0.1.0-t091.3`"; run();`n"))) 'comparison is case-sensitive: Run() vs run() is a real difference'
    Assert ($null -eq (Resolve-NrfwVersionOnlyText -Text (Block "  Run();`n" "  Run(); `n"))) 'a block without any version string is never auto-resolved'
    $diff3 = "<<<<<<< HEAD`n<Version>0.26.4-combo.20261203-1</Version>`n||||||| base`n<Version>0.26.4</Version>`n=======`n<Version>0.26.4-t095.4</Version>`n>>>>>>> theirs`n"
    Assert ((Resolve-NrfwVersionOnlyText -Text $diff3) -eq "<Version>0.26.4-combo.20261203-1</Version>`n") 'diff3-style blocks with a base section are handled'
    Assert ($null -eq (Resolve-NrfwVersionOnlyText -Text "no markers`n")) 'text without conflict blocks is not "resolved"'
    $inline = "x = `"<<<<<<< not a marker`";`n" + (Block "<Version>0.1.0-combo.20261203-1</Version>`n" "<Version>0.1.0-t102.2</Version>`n")
    Assert ((Resolve-NrfwVersionOnlyText -Text $inline) -eq "x = `"<<<<<<< not a marker`";`n<Version>0.1.0-combo.20261203-1</Version>`n") 'marker text in the middle of a line is content, not a marker'
    Assert ($null -eq (Resolve-NrfwVersionOnlyText -Text ((Block "<Version>0.1.0-combo.20261203-1</Version>`n" "<Version>0.1.0-t102.2</Version>`n") + "<<<<<<< HEAD`nunpaired`n"))) 'an unpaired marker blocks auto-resolution'
    Assert ($null -eq (Resolve-NrfwVersionOnlyText -Text ((Block "<Version>0.1.0-combo.20261203-1</Version>`n" "<Version>0.1.0-t102.2</Version>`n") + "=======`n"))) 'an orphan separator line blocks auto-resolution'
    Assert ($null -eq (Resolve-NrfwVersionOnlyText -Text (Block "  V = `"0.1.0-combo.20261203-1`";`n" "  V = `"VERSION`";`n"))) 'a literal "VERSION" in code is not mistaken for a version string'

    # --- 2. merge into a combo branch keeps the ticket's clean hunks in a version-conflicted file ------
    $repo = New-Repo 'combo'
    Put "$repo/src/Demo/DemoPolicy.cs" (Policy '0.1.0')
    Put "$repo/src/Demo/Other.cs" "class Other {}`n"
    Commit $repo 'base'
    G $repo @('checkout', '-q', '-b', 'x/T-091-demo') | Out-Null
    Put "$repo/src/Demo/DemoPolicy.cs" (Policy '0.1.0-t091.3' '        internal static bool LogDuelHudChange(bool previous, bool current) => previous != current;')
    Put "$repo/src/Demo/Other.cs" "class Other { int Added = 1; }`n"
    Commit $repo 'T-091: duel hud log policy'
    G $repo @('checkout', '-q', 'main') | Out-Null
    G $repo @('checkout', '-q', '-b', 'combo/excavation-20261203-1') | Out-Null
    Put "$repo/src/Demo/DemoPolicy.cs" (Policy '0.1.0-combo.20261203-1')
    Commit $repo 'combo: versions'
    $m = Invoke-Merge $repo @('-Source', 'x/T-091-demo')
    Assert ($m.Code -eq 0) "merge with only version conflicts succeeds and is complete (exit $($m.Code)): $($m.Text)"
    $policy = [IO.File]::ReadAllText("$repo/src/Demo/DemoPolicy.cs")
    Assert ($policy.Contains('0.1.0-combo.20261203-1') -and -not $policy.Contains('t091.3')) 'combo version kept'
    Assert ($policy.Contains('LogDuelHudChange')) "the ticket's non-conflicting hunk in the same file survives (lost on 12-03 with checkout --ours)"
    Assert ([IO.File]::ReadAllText("$repo/src/Demo/Other.cs").Contains('Added')) 'clean files merge normally'
    Assert ((@(G $repo @('rev-list', '--parents', '-n', '1', 'HEAD'))[0] -split ' ').Count -eq 3) 'a merge commit was created'
    Assert ((Invoke-Merge $repo @('-Check', 'HEAD')).Code -eq 0) '-Check on the good merge reports complete'
    $again = Invoke-Merge $repo @('-Source', 'x/T-091-demo')
    Assert ($again.Code -eq 0 -and $again.Text -match 'ALREADY CONTAINED') 'merging an already contained source reports it instead of checking an unrelated commit'

    # --- 3. counterexample: whole-file "ours" resolution is caught by the completeness check -----------
    G $repo @('checkout', '-q', '-b', 'combo/excavation-20261203-2', 'HEAD~1') | Out-Null
    & git -C $repo merge --no-ff --no-edit x/T-091-demo *> $null
    & git -C $repo checkout --ours -- src/Demo/DemoPolicy.cs
    G $repo @('add', '-A') | Out-Null
    G $repo @('commit', '-q', '--no-edit') | Out-Null
    $report = @(Test-NrfwMergeCompleteness -Root $repo -Merge HEAD)
    Assert ($report.Count -eq 1 -and $report[0].File -eq 'src/Demo/DemoPolicy.cs' -and ($report[0].Missing -join '') -match 'LogDuelHudChange') 'completeness check names the dropped line of a checkout --ours merge'
    $c = Invoke-Merge $repo @('-Check', 'HEAD')
    Assert ($c.Code -eq 3 -and $c.Text -match 'INSPECT' -and $c.Text -match 'DemoPolicy') '-Check exits 3 and prints the file to inspect'

    # --- 3b. completeness: dropped versioned business line and dropped duplicate are both found --------
    G $repo @('checkout', '-q', '-b', 'x/T-110-calls', 'main') | Out-Null
    Put "$repo/src/Demo/Calls.cs" "class Calls {`n  void A() { Log(`"start 0.1.0-t110.2`"); Tick(); Tick(); }`n}`n"
    Commit $repo 'T-110: calls'
    G $repo @('checkout', '-q', '-b', 'combo/excavation-20261203-3', 'main') | Out-Null
    G $repo @('merge', '-q', '--no-ff', '--no-edit', 'x/T-110-calls') | Out-Null
    Assert (@(Test-NrfwMergeCompleteness -Root $repo -Merge HEAD).Count -eq 0) 'a faithful merge of the calls file is complete'
    Put "$repo/src/Demo/Calls.cs" "class Calls {`n  void A() { Tick(); }`n}`n"
    G $repo @('add', '-A') | Out-Null; G $repo @('commit', '-q', '--amend', '--no-edit') | Out-Null
    $calls = @(Test-NrfwMergeCompleteness -Root $repo -Merge HEAD)
    Assert ($calls.Count -eq 1 -and ($calls[0].Missing -join ' ') -match 'Log\("start VERSION"\)') 'a dropped line that carries a version string is still reported'
    Put "$repo/src/Demo/Calls.cs" "class Calls {`n  void A() { Log(`"start 0.1.0-combo.20261203-1`"); Tick(); Tick(); }`n}`n"
    G $repo @('add', '-A') | Out-Null; G $repo @('commit', '-q', '--amend', '--no-edit') | Out-Null
    Assert (@(Test-NrfwMergeCompleteness -Root $repo -Merge HEAD).Count -eq 0) 'the same line with the combo version counts as present'
    $calledMerge = @(G $repo @('rev-parse', 'HEAD'))[0]
    Put "$repo/src/Demo/Calls.cs" "class Calls {`n  void A() { Log(`"start 0.1.0-combo.20261203-1`"); tick(); Tick(); }`n}`n"
    Commit $repo 'combo: later integration commit'
    $later = @(Test-NrfwMergeCompleteness -Root $repo -Merge $calledMerge -Against HEAD)
    Assert ($later.Count -eq 1 -and ($later[0].Missing -join ' ') -match 'Tick\(\); Tick\(\)') '-Against compares with a later commit, case-sensitively (tick() is not Tick())'
    $threw = $false; try { Test-NrfwMergeCompleteness -Root $repo -Merge HEAD -Against $calledMerge | Out-Null } catch { $threw = $_.Exception.Message -match 'Against' }
    Assert $threw '-Against must be the merge or a later commit, never an unrelated or earlier one'

    # --- 4. real conflicts stay in progress for a human -----------------------------------------------
    G $repo @('checkout', '-q', '-b', 'x/T-095-clash', 'main') | Out-Null
    Put "$repo/src/Demo/DemoPolicy.cs" ((Policy '0.1.0-t095.4') -replace 'Limit => 64', 'Limit => 32')
    Commit $repo 'T-095: limit 32'
    G $repo @('checkout', '-q', 'combo/excavation-20261203-1') | Out-Null
    Put "$repo/src/Demo/DemoPolicy.cs" ((Get-Content "$repo/src/Demo/DemoPolicy.cs" -Raw) -replace 'Limit => 64', 'Limit => 128')
    Commit $repo 'combo: limit 128'
    $k = Invoke-Merge $repo @('-Source', 'x/T-095-clash')
    Assert ($k.Code -eq 2 -and $k.Text -match 'CONFLICTS LEFT' -and $k.Text -match 'DemoPolicy') 'a code conflict exits 2 and names the file'
    Assert (Test-Path "$repo/.git/MERGE_HEAD") 'the merge is left in progress, not aborted'
    Assert ((Get-Content "$repo/src/Demo/DemoPolicy.cs" -Raw) -match '<<<<<<<') 'the real conflict markers are untouched'
    G $repo @('merge', '--abort') | Out-Null

    # --- 5. CRLF file with only a version conflict -----------------------------------------------------
    $csprojLines = @('<Project>', '  <PropertyGroup>', '    <Version>0.1.0</Version>', '  </PropertyGroup>', '  <ItemGroup>', '    <Compile Include="Old.cs" />', '  </ItemGroup>', '</Project>', '')
    G $repo @('checkout', '-q', 'main') | Out-Null
    Put "$repo/src/Demo/Crlf.csproj" ($csprojLines -join "`r`n")
    Put "$repo/src/Demo/Latin1.txt" "base`n"
    Commit $repo 'base: crlf csproj'
    G $repo @('checkout', '-q', '-b', 'x/T-102-crlf') | Out-Null
    $ticket = $csprojLines.Clone(); $ticket[2] = '    <Version>0.1.0-t102.2</Version>'; $ticket = $ticket[0..5] + @('    <Compile Include="New.cs" />') + $ticket[6..8]
    Put "$repo/src/Demo/Crlf.csproj" ($ticket -join "`r`n")
    [IO.File]::WriteAllBytes("$repo/src/Demo/Latin1.txt", [byte[]](0x56, 0x3D, 0x30, 0x2E, 0x31, 0x2E, 0x30, 0x2D, 0x74, 0x31, 0x30, 0x32, 0x2E, 0x32, 0x20, 0xE9, 0x0A))
    Commit $repo 'T-102: crlf csproj'
    G $repo @('checkout', '-q', 'combo/excavation-20261203-1') | Out-Null
    G $repo @('merge', '-q', '--no-ff', '--no-edit', 'main') | Out-Null
    $combo = $csprojLines.Clone(); $combo[2] = '    <Version>0.1.0-combo.20261203-1</Version>'
    Put "$repo/src/Demo/Crlf.csproj" ($combo -join "`r`n")
    [IO.File]::WriteAllBytes("$repo/src/Demo/Latin1.txt", [byte[]](0x56, 0x3D, 0x30, 0x2E, 0x31, 0x2E, 0x30, 0x2D, 0x63, 0x6F, 0x6D, 0x62, 0x6F, 0x2E, 0x32, 0x30, 0x32, 0x36, 0x31, 0x32, 0x30, 0x33, 0x2D, 0x31, 0x20, 0xE9, 0x0A))
    Commit $repo 'combo: crlf csproj version'
    $x = Invoke-Merge $repo @('-Source', 'x/T-102-crlf')
    $csproj = [IO.File]::ReadAllText("$repo/src/Demo/Crlf.csproj")
    Assert ($x.Code -eq 2 -and $x.Text -match 'Latin1\.txt' -and $x.Text -notmatch 'Crlf\.csproj') "the non-UTF-8 file is left for a human, the CRLF csproj is resolved (exit $($x.Code)): $($x.Text)"
    Assert ($csproj.Contains("0.1.0-combo.20261203-1") -and $csproj.Contains('New.cs') -and $csproj.Contains("`r`n") -and $csproj -notmatch '<<<<<<<') "CRLF version-only conflict resolved, ticket's added line and line endings kept"
    G $repo @('merge', '--abort') | Out-Null

    # Public combo inherits the trunk's pure version; a legacy ticket still writes its suffix.
    G $repo @('checkout', '-q', '-b', 't/T-1002-legacy', 'main') | Out-Null
    Put "$repo/src/Demo/Crlf.csproj" (($ticket -replace 't102\.2','t1002.2') -join "`r`n")
    Commit $repo 'T-1002: legacy ticket'
    G $repo @('checkout', '-q', '-b', 'combo/public-20261203-1', 'main') | Out-Null
    Put "$repo/src/Demo/Crlf.csproj" (($csprojLines -replace '0\.1\.0','0.1.1') -join "`r`n")
    Commit $repo 'public release baseline'
    $publicMerge = Invoke-Merge $repo @('-Source','t/T-1002-legacy')
    Assert ($publicMerge.Code -eq 0) "legacy ticket into pure public combo must merge and pass completeness: $($publicMerge.Text)"
    $project = [xml](Get-Content "$repo/src/Demo/Crlf.csproj" -Raw)
    Assert ($project.Project.PropertyGroup.Version -ceq '0.1.1' -and 'New.cs' -in $project.Project.ItemGroup.Compile.Include) 'pure combo baseline and clean ticket addition both survive'
    Assert ($null -eq (Resolve-NrfwVersionOnlyText -Text (Block "Package=0.1.0`n" "Package=0.1.1`n"))) 'arbitrary pure version-like data is not auto-resolved'

    # A clean merge can bring legacy suffixes in without producing conflict markers.
    G $repo @('checkout', '-q', '-b', 't/T-1003-clean', 'main') | Out-Null
    foreach ($file in 'src/Demo/Crlf.csproj','src/Second/Second.csproj','tests/Test.csproj') {
        Put "$repo/$file" ($csprojLines -replace '0\.1\.0','0.1.0-t1003.2' -join "`r`n")
    }
    Commit $repo 'T-1003: old test versions'
    G $repo @('checkout', '-q', '-b', 'combo/public-20261203-2', 'main') | Out-Null
    $cleanMerge = Invoke-Merge $repo @('-Source','t/T-1003-clean')
    Assert ($cleanMerge.Code -eq 0 -and (G $repo @('log','-1','--format=%s')) -ceq 'combo: normalize plugin versions') "clean merge has a separate normalization commit: $($cleanMerge.Text)"
    Assert (((G $repo @('rev-list','--parents','-n','1','HEAD^')) -split ' ').Count -eq 3) 'normalization follows the merge commit'
    foreach ($file in 'src/Demo/Crlf.csproj','src/Second/Second.csproj') {
        Assert ((Get-Content "$repo/$file" -Raw).Contains('<Version>0.1.0</Version>')) 'all plugin projects normalized'
    }
    Assert ((Get-Content "$repo/tests/Test.csproj" -Raw).Contains('0.1.0-t1003.2')) 'non-plugin project left alone'
    G $repo @('branch','x/T-1003-clean','t/T-1003-clean') | Out-Null
    G $repo @('checkout','-q','-b','combo/excavation-20261203-4','main') | Out-Null
    $digMerge = Invoke-Merge $repo @('-Source','x/T-1003-clean')
    Assert ($digMerge.Code -eq 0 -and (Get-Content "$repo/src/Demo/Crlf.csproj" -Raw).Contains('0.1.0-t1003.2')) 'excavation keeps handwritten suffix after a clean merge'

    # --- 6. safety rails -------------------------------------------------------------------------------
    G $repo @('checkout', '-q', 'main') | Out-Null
    $s = Invoke-Merge $repo @('-Source', 'x/T-091-demo')
    Assert ($s.Code -ne 0 -and $s.Text -match 'combo/\*') 'refuses to merge into a non-combo branch'
    G $repo @('checkout', '-q', '-b', 't/T-200-public', 'main') | Out-Null
    Put "$repo/src/Demo/Public.cs" "class Public {}`n"
    Commit $repo 'T-200: public line'
    G $repo @('checkout', '-q', 'combo/excavation-20261203-1') | Out-Null
    $cross = Invoke-Merge $repo @('-Source', 't/T-200-public')
    Assert ($cross.Code -ne 0 -and $cross.Text -match 'cross-line') 'refuses a public-line source into an excavation combo'
    $sha = @(G $repo @('rev-parse', 't/T-200-public'))[0]
    $bySha = Invoke-Merge $repo @('-Source', $sha)
    Assert ($bySha.Code -ne 0 -and $bySha.Text -match 'Cannot tell which line') 'a bare commit id (unknown line) is refused instead of slipping past the line check'
    Put "$repo/src/Demo/Other.cs" "dirty`n"
    $d = Invoke-Merge $repo @('-Source', 'x/T-102-crlf')
    Assert ($d.Code -ne 0 -and $d.Text -match 'uncommitted') 'refuses to merge over uncommitted changes'
    G $repo @('checkout', '--', 'src/Demo/Other.cs') | Out-Null
    Put "$repo/src/Demo/Untracked.cs" "class Untracked {}`n"
    $u = Invoke-Merge $repo @('-Source', 'x/T-102-crlf')
    Assert ($u.Code -ne 0 -and $u.Text -match 'untracked') 'refuses to merge with untracked source files lying around'
    Remove-Item -LiteralPath "$repo/src/Demo/Untracked.cs"
    Assert ((Get-NrfwBranchLine 'origin/x/T-095-a') -eq 'excavation' -and (Get-NrfwBranchLine 'refs/heads/t/T-117-a') -eq 'public' -and $null -eq (Get-NrfwBranchLine 'feature/x')) 'branch line inference'

    # --- 7. finish-ticket helpers -----------------------------------------------------------------------
    Assert ((Get-NrfwTicketId 'x/T-095-port-t048-gib-bones') -eq 'T-095') 'ticket id from an excavation branch'
    Assert ((Get-NrfwTicketId 't/T-117-abort-classifier') -eq 'T-117') 'ticket id from a public branch'
    Assert ($null -eq (Get-NrfwTicketId 'combo/excavation-20261203-1')) 'combo branches carry no ticket id'
    Assert ((Get-NrfwDefaultBase 'x/T-095-a') -eq 'excavation' -and (Get-NrfwDefaultBase 'combo/excavation-20261203-1') -eq 'excavation') 'excavation branches target excavation'
    Assert ((Get-NrfwDefaultBase 't/T-117-a') -eq 'main' -and (Get-NrfwDefaultBase 'combo/public-20261203-1') -eq 'main') 'other branches target main'
    $issues = @(
        [pscustomobject]@{ number = 163; title = 'T-095: 移植 T-048 到挖掘线' },
        [pscustomobject]@{ number = 300; title = 'T-0950: unrelated longer id' },
        [pscustomobject]@{ number = 301; title = 'Follow-up to T-095 crash' }
    )
    Assert ((Resolve-NrfwTicketIssue -Ticket 'T-095' -Issues $issues) -eq 163) 'issue resolved by exact title prefix (the 12-03 PR-number mix-up)'
    $threw = $false; try { Resolve-NrfwTicketIssue -Ticket 'T-999' -Issues $issues | Out-Null } catch { $threw = $_.Exception.Message -match 'No issue' }
    Assert $threw 'missing issue is an error, not a guess'
    $threw = $false; try { Resolve-NrfwTicketIssue -Ticket 'T-095' -Issues ($issues + [pscustomobject]@{ number = 9; title = 'T-095：duplicate' }) | Out-Null } catch { $threw = $_.Exception.Message -match 'Several' }
    Assert $threw 'ambiguous issues are an error'
    $at = '@'
    $clean = @(
        "elseif (`$line -match '^(?:\[[^\]]+\]\s*)*(?:\d\d:\d\d:\d\d\.\d+\s+)?deinitialize')",
        'see <游戏目录>/MelonLoader/Logs and src/Users/readme',
        "Co-Authored-By: Claude <noreply${at}anthropic.com>",
        "author <someone${at}users.noreply.github.com>")
    $dirtyLines = @(
        ('copied from C' + ':\Users\someone\save.dat'),
        ('share ' + '\\' + 'nas01\saves'),
        ('home ' + '/' + 'home/someone/.config'),
        ('steam id ' + '7656119' + '8000000000'),
        ('steam3 [U' + ':1:12345]'),
        "mail me at person${at}example.com",
        "staff mail someone${at}anthropic.com")
    Assert (@(Find-NrfwPrivacyHits -Lines $clean).Count -eq 0) 'regex escapes, placeholders, repo paths and noreply addresses are not hits'
    $hits = @(Find-NrfwPrivacyHits -Lines $dirtyLines)
    Assert ($hits.Count -eq $dirtyLines.Count) "drive, UNC and home paths, SteamID64/3 and real e-mail addresses are all hits (got $($hits.Count) of $($dirtyLines.Count))"
    $msg = New-NrfwCommitMessage -Title 'T-122: tools' -Summary 'Summary line.' -Issue 222 -Trailer @("Co-Authored-By: X <x${at}users.noreply.github.com>")
    Assert ($msg -eq "T-122: tools`n`nSummary line.`n`nRefs #222`n`nCo-Authored-By: X <x${at}users.noreply.github.com>`n") 'commit message layout'

    # --- 8. shared environment ------------------------------------------------------------------------
    $short = Get-NrfwShortPath
    Assert ($short.Length -lt 2000) "short PATH stays far below cmd.exe's 8K limit ($($short.Length) chars)"
    $gitDir = Split-Path -Parent (Get-Command git -CommandType Application | Select-Object -First 1).Source
    Assert (($short -split [IO.Path]::PathSeparator) -contains $gitDir) 'short PATH keeps git reachable for the build metadata'
    $extraDir = Join-Path $root 'sdk'
    Assert ((Get-NrfwShortPath -Extra @($extraDir)) -split [IO.Path]::PathSeparator -contains $extraDir) 'extra directories (the resolved dotnet) are kept'
    # Resolve Python against the caller's PATH, before applying the short build PATH.
    $pythonRoot = Join-Path $root 'python/worktree'
    New-Item -ItemType Directory -Force $pythonRoot | Out-Null
    $venv = Join-Path $root 'python/item-db/.venv/Scripts/python.exe'
    $bin = Join-Path $root 'python/bin'
    $originalPath = $env:PATH
    try {
        $env:PATH = $bin
        Put "$bin/py.exe" ''; Put "$bin/python.exe" ''; Put $venv ''
        Assert ((Resolve-NrfwPython $pythonRoot) -eq $venv) 'prefer the sibling venv over PATH'
        Assert ((Resolve-NrfwPython $pythonRoot -Python 'py') -eq (Join-Path $bin 'py.exe')) 'explicit Python wins over venv'
        Remove-Item $venv
        Assert ((Resolve-NrfwPython $pythonRoot) -eq (Join-Path $bin 'python.exe')) 'prefer python to py on PATH'
        Remove-Item "$bin/python.exe"
        Assert ((Resolve-NrfwPython $pythonRoot) -eq (Join-Path $bin 'py.exe')) 'use py if python is absent'
    } finally { $env:PATH = $originalPath }
    $dbDir = Join-Path $root 'db'; Put "$dbDir/env.db" 'x'; Put "$dbDir/gen/vendor/generated/MethodAddressToToken.db" 'y'
    New-Item -ItemType Directory -Force "$dbDir/a-directory" | Out-Null
    $savedEnv = Save-NrfwEnvironment; $savedLocal = $env:LOCALAPPDATA
    try {
        $env:LOCALAPPDATA = Join-Path $root 'no-local'
        $env:NRFW_METHOD_DB = "$dbDir/env.db"
        Assert ((Resolve-NrfwMethodDb -Root "$dbDir/gen") -eq (Resolve-Path "$dbDir/env.db").Path) 'NRFW_METHOD_DB wins'
        $env:NRFW_METHOD_DB = "$dbDir/a-directory"
        Assert ((Resolve-NrfwMethodDb -Root "$dbDir/gen") -eq (Resolve-Path "$dbDir/gen/vendor/generated/MethodAddressToToken.db").Path) 'a NRFW_METHOD_DB that names a directory does not shadow a real file'
        $env:NRFW_METHOD_DB = ''
        Assert ($null -eq (Resolve-NrfwMethodDb -Root (Join-Path $root 'nowhere'))) 'no DB anywhere returns null (callers then fail with guidance)'
        $env:TEMP = 'changed'
        Restore-NrfwEnvironment $savedEnv
        Assert ($env:TEMP -eq $savedEnv['TEMP'] -and $env:NRFW_METHOD_DB -eq $savedEnv['NRFW_METHOD_DB']) 'environment snapshot restores every touched variable'
    } finally { Restore-NrfwEnvironment $savedEnv; $env:LOCALAPPDATA = $savedLocal }

    . "$tools/NrfwVerify.ps1"
    $ticket = New-Repo 'ticket'
    foreach ($project in 'src/JadeStaff','tests/JadeStaffTests','tools/JadeStaffHookAudit','tools/ExcavationIcfAudit',
                         'src/Arsenal','tests/ArsenalTests','tests/ArsenalRuntimeHarnessTests','tools/ArsenalHookAudit') {
        Put "$ticket/$project/$(Split-Path $project -Leaf).csproj" '<Project/>'
    }
    Put "$ticket/src/JadeStaff/JadeStaff.csproj" "<Project>`n<Version>0.1.0</Version>`n</Project>"
    Put "$ticket/src/JadeStaff/Old.cs" 'old'
    Commit $ticket 'base'
    Assert (!(Get-NrfwTicketPlan $ticket)) 'trunk uses full verification'
    G $ticket @('branch','excavation') | Out-Null
    G $ticket @('checkout','-qb','x/T-201-example') | Out-Null
    Put "$ticket/docs/tickets/T-201.md" 'notes'
    Commit $ticket 'ticket only'
    Assert (!(Get-NrfwTicketPlan $ticket)) 'no plugin cannot claim a focused pass'
    Put "$ticket/tests/JadeStaffTests/Program.cs" 'test'
    Assert ((Get-NrfwTicketPlan $ticket).Plugin -eq 'JadeStaff') 'untracked test selects its plugin'
    Commit $ticket 'tests'
    Put "$ticket/src/JadeStaff/Old.cs" 'new'
    $plan = Get-NrfwTicketPlan $ticket
    Assert ($plan.Tests -eq 'tests/JadeStaffTests/JadeStaffTests.csproj' -and
            $plan.Audits -eq 'tools/JadeStaffHookAudit/JadeStaffHookAudit.csproj') 'same owner in committed tests and unstaged source'
    Put "$ticket/src/JadeStaff/JadeStaff.csproj" "<Project>`n<AssemblyName>Other</AssemblyName>`n</Project>"
    Assert (!(Get-NrfwTicketPlan $ticket)) 'changed output must not audit an old DLL'
    Put "$ticket/src/JadeStaff/JadeStaff.csproj" "<Project>`n<Version>0.1.0-t201.1</Version>`n</Project>"
    Assert ((Get-NrfwTicketPlan $ticket).Plugin -eq 'JadeStaff') 'own project version changes stay focused'
    # Exercise the actual dispatcher, with failing stand-ins so a false pass is observable.
    $runner = "$root/dispatcher"
    New-Item -ItemType Directory $runner | Out-Null
    Copy-Item "$tools/NrfwVerify.ps1","$tools/nrfw-verify-ticket.ps1" -Destination $runner
    Put "$runner/nrfw-verify-plugin.ps1" 'param($Root,$Plugin,$Tests,$Audits,[switch]$VersionAudit) throw "failed check for $Plugin"'
    Put "$runner/nrfw-verify-full.ps1" 'exit 17'
    $result = & pwsh -NoProfile -File "$runner/nrfw-verify-ticket.ps1" -Root $ticket 2>&1
    Assert ($LASTEXITCODE -ne 0 -and ($result -match 'failed check for JadeStaff')) 'focused failure propagates'
    Put "$ticket/src/Shared/Policy.cs" 'shared'
    Assert (!(Get-NrfwTicketPlan $ticket)) 'untracked shared file forces full'
    & pwsh -NoProfile -File "$runner/nrfw-verify-ticket.ps1" -Root $ticket | Out-Null
    Assert ($LASTEXITCODE -eq 17) 'full gate exit code propagates'
    G $ticket @('add','src/Shared/Policy.cs') | Out-Null
    Assert (!(Get-NrfwTicketPlan $ticket)) 'staged shared file forces full'
    G $ticket @('checkout','-q','-b','t/T-222-example','main') | Out-Null
    G $ticket @('restore','--staged','--worktree','.') | Out-Null
    Put "$ticket/src/Arsenal/A.cs" 'source'
    Commit $ticket 'plugin'
    $plan = Get-NrfwTicketPlan $ticket
    Assert ($plan.Plugin -eq 'Arsenal' -and $plan.Tests.Count -eq 2 -and $plan.VersionAudit) 'public also selects harness and version audit'
    G $ticket @('mv','src/JadeStaff/Old.cs','src/Arsenal/Moved.cs') | Out-Null
    Assert (!(Get-NrfwTicketPlan $ticket)) 'cross-plugin rename checks both sides'
    G $ticket @('mv','src/Arsenal/Moved.cs','src/JadeStaff/Old.cs') | Out-Null
    Put "$ticket/src/CrucibleUnlock/CrucibleUnlock.csproj" '<Project><ItemGroup><Compile Include="..\Arsenal\**\*.cs"/></ItemGroup></Project>'
    Commit $ticket 'consolidate'
    G $ticket @('branch','-f','main','HEAD') | Out-Null
    Put "$ticket/src/Arsenal/A.cs" 'edited'
    Assert (!(Get-NrfwTicketPlan $ticket)) 'second plugin consuming the same sources requires full verification'

    Write-Host "PASS: $($script:passed) NRFW workflow tool assertions, 0 failed (temporary git fixtures)."
    # Fixture git probes (for example `git merge-base --is-ancestor`) can leave exit code 1 by design; a pass must not read as a failure (T-141).
    $global:LASTEXITCODE = 0
} finally {
    Remove-Item -LiteralPath $root -Recurse -Force -ErrorAction SilentlyContinue
}
