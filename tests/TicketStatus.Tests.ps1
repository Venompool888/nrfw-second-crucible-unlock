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
    $stages = '待审批','待做','进行中','待合入','待试玩验证','已验证','搁置','待核对'
    foreach ($stage in $stages[0..6]) {
        $row = $board | Where-Object { $_ -match "^\| $stage \|" }
        $links = [regex]::Matches($row, '\?q=([^)]*)\)')
        $expectedCount = if ($stage -eq '待试玩验证') { 2 } else { 1 }
        if ($links.Count -ne $expectedCount) { throw "Missing board filter for $stage" }
        foreach ($link in $links) {
            $query = [uri]::UnescapeDataString($link.Groups[1].Value)
            foreach ($other in $stages) {
                $qualifier = if ($other -eq $stage) { ' label:"{0}"' -f $other } else { ' -label:"{0}"' -f $other }
                if (-not $query.Contains($qualifier)) { throw "Board filter for $stage is missing $qualifier" }
            }
            if ($query.Contains('-label:"待决定"')) { throw 'Auxiliary label must not count as a stage conflict.' }
        }
    }
    for ($i = 0; $i -lt $stages.Count - 1; $i++) {
        $stage = $stages[$i]
        $row = $board | Where-Object { $_ -match ('^  - \[{0}与其他阶段冲突\]' -f $stage) }
        $query = [uri]::UnescapeDataString([regex]::Match($row, '\?q=([^)]*)\)').Groups[1].Value)
        $others = ($stages[($i + 1)..7] | ForEach-Object { 'label:"{0}"' -f $_ }) -join ' OR '
        if (-not $query.EndsWith((' label:"{0}" AND ({1})' -f $stage, $others)) -or $query -match 'is:(open|closed)') {
            throw "Reconciliation must find conflicts with $stage in both open and closed tickets."
        }
    }
    $ci = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../.github/workflows/ci.yml') -Raw
    if ($ci -notmatch '(?m)^permissions:\r?\n  contents: read\r?$') { throw 'CI should grant only read access to contents by default.' }
    if ($ci -notmatch '(?m)^      - uses: actions/checkout@v\d+\r?\n        with:\r?\n          persist-credentials: false\r?$') { throw 'CI checkout should not persist credentials.' }
    # The invalid fixture is expected to exit 1. GitHub's pwsh wrapper propagates
    # LASTEXITCODE after the script returns, so clear it only after all assertions pass.
    $global:LASTEXITCODE = 0
    Write-Output 'PASS: 96 ticket metadata, board and CI assertions.'
} finally {
    $resolved=[IO.Path]::GetFullPath($testRoot)
    $allowed=[IO.Path]::GetFullPath($PSScriptRoot).TrimEnd([IO.Path]::DirectorySeparatorChar)+[IO.Path]::DirectorySeparatorChar
    if(-not $resolved.StartsWith($allowed,[StringComparison]::OrdinalIgnoreCase)){throw 'Unsafe test cleanup path.'}
    if(Test-Path -LiteralPath $resolved){Remove-Item -LiteralPath $resolved -Recurse -Force}
}
