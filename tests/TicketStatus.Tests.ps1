$ErrorActionPreference='Stop'
$testRoot=Join-Path $PSScriptRoot ('.ticket-status-test-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot|Out-Null
try {
    $fixture=[ordered]@{issues=@(
        @{number=1;title='T-078 new';state='open';labels=@('line:tooling','待做','待决定')},
        @{number=2;title='T-020 historical';state='closed';labels=@('line:public','待试玩验证')},
        @{number=3;title='T-022 missing historical';state='closed';labels=@('line:public')}
    );pulls=@(
        @{number=10;head=@{ref='x/T-079-target-work'};base=@{ref='excavation'}},
        @{number=11;head=@{ref='x/install-excavation-shared'};base=@{ref='excavation'}}
    )}
    $path=Join-Path $testRoot 'fixture.json'
    $fixture|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $path -Encoding UTF8
    $engine=(Get-Process -Id $PID).Path
    $raw=& $engine -NoProfile -File (Join-Path $PSScriptRoot '../tools/check-ticket-status.ps1') -FixturePath $path -Json
    if($LASTEXITCODE -ne 0){throw 'Valid and historical fixtures must not fail.'}
    $result=($raw -join "`n")|ConvertFrom-Json
    if('legacy-closed-awaiting-playtest' -notin $result.findings.code -or 'stage-count' -notin $result.findings.code){throw 'Historical reconciliation evidence missing.'}
    $fixture.issues=@(
        @{number=4;title='T-078 invalid';state='open';labels=@('line:public','line:excavation','已验证','待做')},
        @{number=5;title='T-080 missing';state='open';labels=@('待决定')},
        @{number=6;title='T-026 reopened';state='open';labels=@('line:public')}
    )
    $fixture.pulls=@(@{number=12;head=@{ref='t/T-080-wrong-base'};base=@{ref='excavation'}})
    $fixture|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $path -Encoding UTF8
    $raw=& $engine -NoProfile -File (Join-Path $PSScriptRoot '../tools/check-ticket-status.ps1') -FixturePath $path -Json
    if($LASTEXITCODE -ne 1){throw 'Invalid fixture must fail.'}
    $result=($raw -join "`n")|ConvertFrom-Json
    if (-not ($result.findings | Where-Object { $_.number -eq 6 -and $_.severity -eq 'error' -and $_.code -eq 'stage-count' })) {
        throw 'An open historical ticket that loses its stage must be flagged.'
    }
    foreach($code in @('line-count','stage-count','verified-open','pr-base')){if($code -notin $result.findings.code){throw "Missing check: $code"}}
    $board = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../docs/tickets/BOARD.md') -Encoding UTF8
    $verifiedLink = [uri]::UnescapeDataString(($board | Where-Object { $_ -match '^\| 已验证 \|' }))
    foreach ($stage in '待审批','待做','进行中','待合入','待试玩验证','搁置','待核对') {
        if (-not $verifiedLink.Contains(('-label:"{0}"' -f $stage))) { throw "Verified board filter does not exclude conflicting stage: $stage" }
    }
    $ci = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../.github/workflows/ci.yml') -Raw
    if ($ci -notmatch '(?m)^permissions:\r?\n  contents: read\r?$') { throw 'CI should grant only read access to contents by default.' }
    if ($ci -notmatch '(?m)^      - uses: actions/checkout@v\d+\r?\n        with:\r?\n          persist-credentials: false\r?$') { throw 'CI checkout should not persist credentials.' }
    # The invalid fixture is expected to exit 1. GitHub's pwsh wrapper propagates
    # LASTEXITCODE after the script returns, so clear it only after all assertions pass.
    $global:LASTEXITCODE = 0
    Write-Output 'PASS: 17 ticket metadata, board and CI assertions.'
} finally {
    $resolved=[IO.Path]::GetFullPath($testRoot)
    $allowed=[IO.Path]::GetFullPath($PSScriptRoot).TrimEnd([IO.Path]::DirectorySeparatorChar)+[IO.Path]::DirectorySeparatorChar
    if(-not $resolved.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe test cleanup path.'}
    if(Test-Path -LiteralPath $resolved){Remove-Item -LiteralPath $resolved -Recurse -Force}
}
