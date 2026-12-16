#Requires -Version 7.0
# T-122: focused layer-1 check for ONE plugin inside a worktree, for quick iteration on a ticket:
# Release build + its test project(s) + its PE hook audit(s) + ExcavationIcfAudit on its DLL. By
# convention the tests are tests/<Plugin>Tests and the audit tools/<Plugin>HookAudit; plugins whose
# suites are named differently (e.g. CrucibleUnlock's RuntimePolicyTests and BowgunHookAudit on main)
# pass them with -Tests / -Audits. Steps that do not exist are reported as "none", never silently.
# Short PATH, worktree-local .NET state, offline method DB (see NrfwEnv.ps1). No install, no game, no hash.
#
#   pwsh -NoProfile -File tools/nrfw-verify-plugin.ps1 -Root <worktree> -Plugin Arsenal [-Dll NRFWArsenal.dll]
#        [-Tests tests/X/X.csproj,...] [-Audits tools/Y/Y.csproj,...] [-NoAudit] [-NoTests]
#
# Prints "VERIFY-ONE PASS: <Plugin> (...)" last on success; throws on the first failing step.
# The merge gate is still the branch's full verify (tools/nrfw-verify-full.ps1).
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Root,
    [Parameter(Mandatory)][string]$Plugin,
    [string]$Dll,
    [string[]]$Tests = @(),
    [string[]]$Audits = @(),
    [switch]$VersionAudit,
    [switch]$NoAudit,
    [switch]$NoTests
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NrfwEnv.ps1')
$Root = (Resolve-Path -LiteralPath $Root).Path
$project = Join-Path $Root "src/$Plugin/$Plugin.csproj"
if (-not (Test-Path -LiteralPath $project)) { throw "No plugin project: $project" }

$saved = Save-NrfwEnvironment
$ran = [ordered]@{ tests = 'none'; audits = 'none'; icf = 'none' }
try {
    $dotnet = Set-NrfwBuildEnvironment -Root $Root -IsolateDotnetHome
    function Invoke-Step([string]$Label, [string[]]$DotnetArgs) {
        Write-Host "=== $Label ==="
        & $dotnet @DotnetArgs
        if ($LASTEXITCODE -ne 0) { throw "FAILED ($Label): dotnet $($DotnetArgs -join ' ')" }
    }
    function Get-Projects([string[]]$Given, [string]$Conventional) {
        $list = if ($Given) { @($Given | ForEach-Object { if ([IO.Path]::IsPathRooted($_)) { $_ } else { Join-Path $Root $_ } }) } else { @(Join-Path $Root $Conventional) }
        foreach ($p in $list) { if ($Given -and -not (Test-Path -LiteralPath $p)) { throw "Project not found: $p" } }
        @($list | Where-Object { Test-Path -LiteralPath $_ })
    }

    if (-not $Dll) {
        $Dll = switch ($Plugin) { 'CrucibleUnlock' { 'CrucibleUnlock.dll' } 'BowgunRepair' { 'NRFWBowgunAudioSync.dll' } 'TieShanKao' { 'TieShanKao.dll' } default { "NRFW$Plugin.dll" } }
    }
    $dllPath = Join-Path $Root "src/$Plugin/bin/Release/$Dll"
    Invoke-Step "build $Plugin" @('build', $project, '-c', 'Release', '-v', 'minimal')
    if (-not (Test-Path -LiteralPath $dllPath)) { throw "Build output not found: $dllPath (pass -Dll if the assembly name differs)" }

    if (-not $NoTests) {
        $testProjects = Get-Projects $Tests "tests/${Plugin}Tests/${Plugin}Tests.csproj"
        foreach ($t in $testProjects) {
            $testArgs = @('run', '--project', $t, '-c', 'Release')
            # Same as verify-excavation.ps1: the mode suite checks the built DLL's line metadata only when given it.
            if ([IO.Path]::GetFileNameWithoutExtension($t) -eq 'ExcavationModeTests') { $testArgs += @('--', $dllPath) }
            Invoke-Step "tests $([IO.Path]::GetFileNameWithoutExtension($t))" $testArgs
        }
        if ($testProjects) { $ran.tests = $testProjects.Count }
    } else { $ran.tests = 'skipped' }

    $generated = Join-Path $Root 'vendor/generated'
    if (-not $NoAudit) {
        $auditProjects = Get-Projects $Audits "tools/${Plugin}HookAudit/${Plugin}HookAudit.csproj"
        foreach ($a in $auditProjects) {
            $auditArgs = @('run', '--project', $a, '-c', 'Release', '--', $generated, $dllPath)
            if ($VersionAudit) {
                $version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
                if (!$version) { throw "Missing audit version in $project" }
                $auditArgs += $version
            }
            Invoke-Step "hook audit $([IO.Path]::GetFileNameWithoutExtension($a))" $auditArgs
        }
        if ($auditProjects) { $ran.audits = $auditProjects.Count }
        $icf = Join-Path $Root 'tools/ExcavationIcfAudit/ExcavationIcfAudit.csproj'
        if (Test-Path -LiteralPath $icf) {
            $db = Resolve-NrfwMethodDb -Root $Root
            if (-not $db) { throw "ICF audit needs an offline MethodAddressToToken.db: set NRFW_METHOD_DB or copy it to %LOCALAPPDATA%/NRFW/offline-db/ (see docs/WORKFLOW-TOOLS.md)." }
            Invoke-Step "ICF audit $Dll" @('run', '--project', $icf, '-c', 'Release', '--', $generated, '--db', $db, $dllPath)
            $ran.icf = 'ran'
        }
    } else { $ran.audits = 'skipped'; $ran.icf = 'skipped' }
} finally {
    Restore-NrfwEnvironment $saved
}
Write-Host ("VERIFY-ONE PASS: $Plugin (build ok; test projects: {0}; hook audits: {1}; ICF: {2})" -f $ran.tests, $ran.audits, $ran.icf)
