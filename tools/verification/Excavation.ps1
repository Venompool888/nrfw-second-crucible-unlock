#Requires -Version 7.0
param([Parameter(Mandatory)][string]$Gate,[Parameter(Mandatory)][string]$Sdk)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/Batch.ps1"
$steps = [Collections.Generic.List[object]]::new()
function Register-NrfwSdkStep {
    Add-NrfwSdkStep $steps $args
    $global:LASTEXITCODE = 0
}
# The excavation gate supplies the entire command sequence via its -Dotnet
# parameter. Defer its summary until every real process has passed.
$global:LASTEXITCODE = 0
$messages = & $Gate -Dotnet Register-NrfwSdkStep 6>&1
if ($LASTEXITCODE) { $messages; exit $LASTEXITCODE }
if (!$steps.Count -or $steps[-1].Project -notlike '*ExcavationIcfAudit.csproj') {
    throw 'Expected a final all-plugin ICF audit. Use -Serial for a different gate.'
}
Invoke-NrfwBatch $steps $Sdk
$messages
