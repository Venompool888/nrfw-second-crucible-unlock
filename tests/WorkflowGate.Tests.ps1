# Exercise the production MSBuild targets and board gate in a disposable repository.
param([string]$Dotnet)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
. "$root/tools/NrfwVerify.ps1"
. "$root/tools/NrfwEnv.ps1"
$Dotnet = Resolve-NrfwDotnet -Root $root -Dotnet $Dotnet
$saved = Save-NrfwEnvironment
$dir = Join-Path ([IO.Path]::GetTempPath()) ('nrfw-workflow-' + [guid]::NewGuid())
New-Item -ItemType Directory $dir | Out-Null
Push-Location $dir
try {
    $Dotnet = Set-NrfwBuildEnvironment -Root $root -Dotnet $Dotnet
    Copy-Item "$root/Directory.Build.props" .
    Set-Content fixture.csproj '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><Version>1.2.3</Version><NrfwGenerateVersion>true</NrfwGenerateVersion></PropertyGroup></Project>'
    function CheckVersion($expected, $baseline = '1.2.3') {
        # Dependencies stay fixed while Git branches and display versions change.
        $restore = @(if (Test-Path obj/project.assets.json) { '--no-restore' })
        $log = & $Dotnet build fixture.csproj --nologo "-p:Version=$baseline" @restore 2>&1
        if ($LASTEXITCODE) { throw ($log -join "`n") }
        $info = (Get-Item bin/Debug/fixture.dll).VersionInfo
        $generated = Get-Content obj/Debug/NrfwPluginVersion.g.cs -Raw
        if ($info.ProductVersion -cne $expected -or $info.FileVersion -ne '1.2.3.0' -or !$generated.Contains("`"$expected`"")) {
            throw "Expected $expected, got $($info.ProductVersion), $($info.FileVersion), $generated"
        }
    }
    function G { & git @args; if ($LASTEXITCODE) { throw "git $args failed" } }
    CheckVersion '1.2.3-dev' # source archive
    G init -qb main
    G config user.name Fixture
    G config user.email fixture
    New-Item -ItemType Directory docs/tickets | Out-Null
    $board = 'docs/tickets/BOARD.md'
    Set-Content $board '<!-- nrfw:github-board public -->'
    G add docs; G commit -qm baseline
    CheckVersion '1.2.3'
    G switch -qc t/T-001-fixture
    G commit -q --allow-empty -m ticket
    CheckVersion '1.2.3-t001.1' # local main fallback
    G update-ref refs/remotes/origin/main HEAD
    CheckVersion '1.2.3-t001.0'
    CheckVersion '1.2.3-t045.7' '1.2.3-t045.7'
    G update-ref -d refs/remotes/origin/main
    G branch -D main | Out-Null
    CheckVersion '1.2.3-dev' # no merge-base: do not invent a ticket revision
    function ExpectWarning([scriptblock]$Action, $pattern) {
        $warnings = @(& $Action 3>&1 | Where-Object { $_ -is [System.Management.Automation.WarningRecord] })
        if (!($warnings -match $pattern)) { throw "Expected warning: $pattern" }
    }
    ExpectWarning { Assert-NrfwBoardUnchanged $dir } 'trunk'
    G branch main HEAD~1
    G switch -qc t/T-1000-fixture
    CheckVersion '1.2.3-t1000.1'

    function ExpectBlocked {
        try { Assert-NrfwBoardUnchanged $dir } catch {
            if ($_.Exception.Message -like '*看板由 GitHub 驱动*') { return }; throw
        }
        throw 'Changed board accepted on ticket branch'
    }
    Assert-NrfwBoardUnchanged $dir
    & {
        function git { throw 'fixture: early Git probe failed' }
        ExpectWarning { Assert-NrfwBoardUnchanged $dir } 'early Git probe failed'
    }
    Add-Content $board 'working tree edit'
    & { $PSNativeCommandUseErrorActionPreference = $true; ExpectBlocked }
    G commit -qam 'board edit'; ExpectBlocked
    G switch -qc combo/public-20261203-2
    CheckVersion '1.2.3-combo.20261203-2'; Assert-NrfwBoardUnchanged $dir
    G switch -qc other
    CheckVersion '1.2.3-dev'
    G switch -qc excavation
    Assert-NrfwBoardUnchanged $dir
    G switch --quiet --detach
    CheckVersion '1.2.3-dev' # name-rev display hint must not drive the version
    G switch -qc x/T-002-fixture
    Assert-NrfwBoardUnchanged $dir # differs from main, not from excavation
    Add-Content $board 'excavation edit'; ExpectBlocked
    Set-Content $board 'legacy table'; ExpectBlocked
    Remove-Item $board; ExpectBlocked
    G restore $board
    G switch --orphan unrelated 2>$null
    G commit --allow-empty -qm unrelated
    ExpectWarning { Assert-NrfwBoardUnchanged $dir } 'merge-base'
    G switch -qc main-legacy main
    Set-Content $board 'legacy table'; G commit -qam 'legacy trunk'
    G branch -f main HEAD
    G switch -qc t/T-003-legacy
    Set-Content $board '<!-- nrfw:github-board public -->'; Assert-NrfwBoardUnchanged $dir
    if ($env:OS -eq 'Windows_NT') {
        $env:PATH = $env:SystemRoot
        ExpectWarning { Set-NrfwBuildEnvironment -Root $root -Dotnet $Dotnet } 'git'
        ExpectWarning { Assert-NrfwBoardUnchanged $dir } 'git'
        CheckVersion '1.2.3-dev'
    }
    'PASS: branch versions, legacy version and line-specific board guard'
} finally { Restore-NrfwEnvironment $saved; Pop-Location; Remove-Item $dir -Recurse -Force }
