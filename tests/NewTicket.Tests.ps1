# No live gh: both paginated listing calls and creation are simulated.
$ErrorActionPreference = 'Stop'
$oldAppData = $env:LOCALAPPDATA
$env:LOCALAPPDATA = Join-Path ([IO.Path]::GetTempPath()) ('nrfw-ticket-' + [guid]::NewGuid())
$script = Join-Path $PSScriptRoot '../tools/new-ticket.ps1'
$lockPath = Join-Path $env:LOCALAPPDATA 'NRFW/locks/new-ticket.lock'
$url = 'https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/123'
function gh {
    try { [IO.File]::OpenRead($lockPath).Dispose(); throw 'gh called without exclusive lock' } catch [IO.IOException] { }
    $global:LASTEXITCODE = 0
    if ($args[0] -eq 'api') {
        if ('--paginate' -notin $args -or -not ($args -match 'state=all')) { throw 'Incomplete issue list' }
        $calls.Add('list')
        '{"number":90,"title":"T-008 linked to T-098"}'
        if ($calls.Contains('create')) {
            '{"number":123,"title":"T-099: New ticket"}'
            if ($collision) { '{"number":124,"title":"T-099: Concurrent ticket"}' }
        }
    } elseif ($args[0] -eq 'issue' -and $args[1] -eq 'create') {
        if ('T-099: New ticket' -notin $args -or 'line:tooling' -notin $args -or 'P1' -notin $args -or 'body.md' -notin $args) { throw "Bad creation arguments: $args" }
        $calls.Add('create'); $url
    } else { throw "Unexpected gh invocation: $args" }
}
try {
    foreach ($collision in $false,$true) {
        $calls = [Collections.Generic.List[string]]::new()
        try {
            $out = & $script -Title 'New ticket' -Line tooling -Labels task,P1 -BodyFile body.md
            if ($collision -or "$out" -notlike "*T-099*$url*") { throw 'Wrong new-ticket result' }
        } catch {
            if (!$collision -or $_ -notlike '*T-099*改号*') { throw }
        }
        if (($calls -join '/') -ne 'list/create/list') { throw "Wrong sequence: $calls" }
        [IO.File]::OpenWrite($lockPath).Dispose()
    }
    'PASS: locked ticket allocation, creation, collision recheck and lock release (mock gh)'
} finally {
    if (Test-Path $env:LOCALAPPDATA) { Remove-Item $env:LOCALAPPDATA -Recurse -Force }
    $env:LOCALAPPDATA = $oldAppData
}
