#Requires -Version 7.0
# Finish a playable change while the developer is still working. Only read
# Git and build outputs, or compile the projects in the selected worktree.
# No game configuration, packaging, slot reservation or installation.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet('public','excavation')][string]$Line,
    [Parameter(Mandatory)][ValidateNotNullOrEmpty()][string]$Source
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/NrfwInstall.Common.ps1"
. "$PSScriptRoot/NrfwInstall.Tree.ps1"
. "$PSScriptRoot/NrfwInstall.Build.ps1"
. "$PSScriptRoot/NrfwEnv.ps1"
$Line = $Line.ToLowerInvariant()
$Source = $Source -creplace '^refs/heads/', ''
$tree = Get-NrfwWorktree $Source
$tip = Invoke-NrfwGit $tree @('rev-parse','--verify','HEAD')
if ($Source -cmatch '^(main$|t/|combo/public-)') { $expected = 'public' }
elseif ($Source -cmatch '^(excavation$|x/|combo/excavation-)') { $expected = 'excavation' }
else { throw 'Select a trunk, ticket or line-specific combo branch.' }
if ($Line -ne $expected) { throw "Wrong line for $Source." }
$sdk = Resolve-NrfwDotnet -Root $tree
if (!(Get-NrfwBuildInputs $tree $sdk)) {
    throw 'Cannot prepare a reusable build. Check git status including untracked files, SDK, references and build overrides.'
}
$missing = @(Get-NrfwBuildDependencies $NrfwRepo $Line $Source $tip | Where-Object { !$_.satisfied })
if ($missing) { throw "Unmet ticket dependencies: $($missing.dependency -join ', ')" }
$manifest = Get-NrfwManifest $Line $Source ''
if ($manifest.sourceCommit -ne $tip -or $manifest.dirty -or
    ($Line -eq 'excavation' -and $manifest.dlls.file -notcontains 'NRFWExcavationMode.dll')) {
    throw 'Source changed or the plugin set is not ready.'
}
$projects = Get-NrfwPluginProjects $tree
if (!(Test-NrfwBuildReceipt $tree (Get-NrfwBuildInputs $tree $sdk) $projects)) {
    throw 'No matching build receipt after preparation.'
}
Write-Host "BUILD READY (not installed) line=$Line source=$Source commit=$tip plugins=$($projects.Count)"
