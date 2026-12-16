#Requires -Version 7.0
# Daily checks only. PRs and merges still require nrfw-verify-full.ps1.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Root)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NrfwVerify.ps1')
$Root = (Resolve-Path -LiteralPath $Root).Path
$timer = [Diagnostics.Stopwatch]::StartNew()
$plan = Get-NrfwTicketPlan $Root
if (!$plan) {
    Write-Host 'No isolated plugin scope. Running full verification.'
    & "$PSScriptRoot/nrfw-verify-full.ps1" -Root $Root
    exit $LASTEXITCODE
}
Write-Host "Layer 1 only: $($plan.Plugin). Run nrfw-verify-full.ps1 before PR or merge."
Push-Location $Root
try {
    & "$PSScriptRoot/nrfw-verify-plugin.ps1" -Root $Root @plan
} finally { Pop-Location }
Write-Host ('Layer 1 elapsed {0:F2}s' -f $timer.Elapsed.TotalSeconds)
