#Requires -Version 7.0
# T-125: nrfw-playtest-report.ps1 must find the default report directory without -OutDir,
# also when Git for Windows has marked .git Hidden.
$ErrorActionPreference = 'Stop'
$script:passed = 0
function Assert($condition, [string]$message) {
    if (-not $condition) { throw "FAIL: $message" }
    $script:passed++
}
$root = Join-Path ([IO.Path]::GetTempPath()) ('nrfw-reportdir-' + [guid]::NewGuid())
try {
    & {
        . (Join-Path $PSScriptRoot '../tools/NrfwInstall.Common.ps1')
        $checkout = Join-Path $root 'project/repos/crucible-mod'
        $git = Join-Path $checkout '.git'
        [IO.Directory]::CreateDirectory($git) | Out-Null
        $hidden = $false
        if ($IsWindows) {
            [IO.File]::SetAttributes($git, [IO.FileAttributes]::Hidden -bor [IO.FileAttributes]::Directory)
            $hidden = ([IO.File]::GetAttributes($git) -band [IO.FileAttributes]::Hidden) -ne 0
            Assert $hidden 'fixture .git is Hidden on Windows'
            # Counter-example: the pre-fix lookup returned nothing for a Hidden .git.
            Assert ($null -eq (Get-Item -LiteralPath $git -ErrorAction Ignore)) 'Get-Item without -Force misses a Hidden .git (the T-125 bug)'
        }
        $expected = Join-Path (Join-Path $root 'project') 'doc/试玩报告'
        Assert ((Get-NrfwDefaultReportDir $git) -eq $expected) "default report dir from .git (hidden=$hidden)"
        Assert ((Get-NrfwDefaultReportDir ($git + [IO.Path]::DirectorySeparatorChar)) -eq $expected) 'trailing separator on the git common dir'
        Assert ((Get-NrfwDefaultReportDir "  $git`n") -eq $expected) 'git output with surrounding whitespace and newline'
        Assert ($null -eq (Get-NrfwDefaultReportDir '')) 'empty git output gives no directory'
        Assert ($null -eq (Get-NrfwDefaultReportDir $null)) 'missing git output gives no directory'
        $shallow = [IO.Path]::GetPathRoot($root)
        Assert ($null -eq (Get-NrfwDefaultReportDir (Join-Path $shallow '.git'))) 'too shallow a checkout gives no directory instead of a wrong one'
    }
    $source = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../tools/nrfw-playtest-report.ps1') -Raw
    Assert ($source.Contains('Get-NrfwDefaultReportDir')) 'report script uses the shared resolver'
    Assert (-not ($source -match 'Get-Item\s+-LiteralPath\s+\$common')) 'report script no longer resolves .git with Get-Item'
} finally {
    $gitDir = Join-Path $root 'project/repos/crucible-mod/.git'
    if ($IsWindows -and [IO.Directory]::Exists($gitDir)) {
        [IO.File]::SetAttributes($gitDir, [IO.FileAttributes]::Normal)
    }
    if ([IO.Directory]::Exists($root)) { [IO.Directory]::Delete($root, $true) }
}
"PASS: NrfwReportDir.Tests ($script:passed assertions)"
