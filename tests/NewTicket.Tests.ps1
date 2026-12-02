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
        '{"number":90,"title":"T-008 linked to T-999"}'
        if ($calls.Contains('create')) {
            if ($scenario -eq 'offline') { $global:LASTEXITCODE = 1; return }
            '{"number":123,"title":"T-1000: New ticket"}'
            if ($scenario -eq 'collision') { '{"number":124,"title":"T-1000: Concurrent ticket"}' }
        }
    } elseif ($args[0] -eq 'issue' -and $args[1] -eq 'create') {
        if ('T-1000: New ticket' -notin $args -or 'line:tooling' -notin $args -or 'P1' -notin $args -or 'body.md' -notin $args) { throw "Bad creation arguments: $args" }
        $calls.Add('create'); $url
    } else { throw "Unexpected gh invocation: $args" }
}
try {
    foreach ($scenario in 'ok','collision','offline') {
        $calls = [Collections.Generic.List[string]]::new()
        try {
            & $script -Title 'New ticket' -Line tooling -Labels task,P1 -BodyFile body.md 3>&1 | ForEach-Object {
                if ($_ -ceq "T-1000 $url") { $calls.Add('published') }
                elseif ($_ -is [System.Management.Automation.WarningRecord] -and "$_" -like "*$url*人工核对*") { $calls.Add('warning') }
                else { throw "Unexpected result: $_" }
            }
            if ($scenario -eq 'collision') { throw 'Expected collision error' }
            if ($LASTEXITCODE) { throw "Successful creation signalled a retry: $LASTEXITCODE" }
        } catch {
            if ($scenario -ne 'collision' -or $_ -notlike '*T-1000*改号*') { throw }
        }
        $expected = if ($scenario -eq 'offline') { 'list/create/published/list/warning' } else { 'list/create/published/list' }
        if (($calls -join '/') -ne $expected) { throw "Wrong sequence: $calls" }
        [IO.File]::OpenWrite($lockPath).Dispose()
    }
    'PASS: locked ticket allocation, creation, collision recheck and lock release (mock gh)'
} finally {
    if (Test-Path $env:LOCALAPPDATA) { Remove-Item $env:LOCALAPPDATA -Recurse -Force }
    $env:LOCALAPPDATA = $oldAppData
}
