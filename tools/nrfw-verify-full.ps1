#Requires -Version 7.0
# T-122: run a worktree's own full gate (layer 1 + 2) with the short PATH and the offline method DB.
# The gate follows the branch's line: excavation branches (x/*, combo/excavation-*, excavation) must
# have verify-excavation.ps1; everything else runs verify-local.ps1. A missing expected gate is an
# error, never a silent fallback. No install, no game launch, no hash.
#
#   pwsh -NoProfile -File tools/nrfw-verify-full.ps1 -Root <worktree> [-Script <gate.ps1>]
#
# Exit code is the gate script's exit code; prints ELAPSED at the end.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Root,
    [string]$Script,
    [switch]$Serial
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NrfwEnv.ps1')
$Root = (Resolve-Path -LiteralPath $Root).Path
if (-not $Script) {
    $branch = (& git -C $Root branch --show-current 2>$null | Select-Object -First 1)
    if (-not $branch) { throw "Detached HEAD in ${Root}: cannot tell the line; pass -Script verify-excavation.ps1 or -Script verify-local.ps1." }
    $excavation = $branch -like 'x/*' -or $branch -like 'combo/excavation-*' -or $branch -eq 'excavation'
    $Script = if ($excavation) { 'verify-excavation.ps1' } else { 'verify-local.ps1' }
}
$gate = Join-Path $Root $Script
if (-not (Test-Path -LiteralPath $gate -PathType Leaf)) { throw "Gate script not found for this branch: $gate" }

$saved = Save-NrfwEnvironment
$start = Get-Date
$code = 1
try {
    $sdk = Set-NrfwBuildEnvironment -Root $Root
    if ($Script -eq 'verify-excavation.ps1' -and -not $env:NRFW_METHOD_DB) {
        throw "verify-excavation.ps1 runs the full ICF audit and needs an offline MethodAddressToToken.db: set NRFW_METHOD_DB or copy it to %LOCALAPPDATA%/NRFW/offline-db/."
    }
    Write-Host "=== $Script in $Root (PATH $($env:PATH.Length) chars; method DB: $(if ($env:NRFW_METHOD_DB) { 'set' } else { 'none' })) ==="
    Push-Location $Root
    try {
        if (!$Serial -and $Script -eq 'verify-excavation.ps1' -and
            (Select-String -LiteralPath $gate -SimpleMatch 'RunSdk $icfArgs' -Quiet)) {
            & pwsh -NoProfile -File "$PSScriptRoot/verification/Excavation.ps1" -Gate $gate -Sdk $sdk
        } elseif ($Serial -and $Script -eq 'verify-local.ps1' -and (Get-Command $gate).Parameters.ContainsKey('Serial')) {
            & pwsh -NoProfile -File $gate -Serial
        } else {
            & pwsh -NoProfile -File $gate
        }
        $code = $LASTEXITCODE
    } finally { Pop-Location }
} finally {
    Restore-NrfwEnvironment $saved
}
Write-Host ("ELAPSED " + [int]((Get-Date) - $start).TotalSeconds + "s, exit " + $code)
exit $code
