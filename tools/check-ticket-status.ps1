<# Read-only GitHub ticket metadata audit. Never changes issues, PRs, or labels.
   Closed tickets from before T-078 can retain historical exceptions. Missing metadata is reported
   as pending reconciliation, never inferred as approved or playtest-verified.
   FixturePath accepts {issues:[],pulls:[]} using GitHub REST field names. #>
[CmdletBinding()]
param([string]$FixturePath, [int]$IssueNumber=0, [int]$PullRequestNumber=0,
      [int]$LegacyThrough=77, [switch]$Json)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.Encoding]::UTF8
function Read-TicketApi([string]$Endpoint) {
    $raw=& gh api "repos/Venompool888/nrfw-second-crucible-unlock/$Endpoint" 2>$null
    if ($LASTEXITCODE -ne 0) {
        throw 'GitHub read failed; audit incomplete.'
    }
    $json=$raw -join "`n"
    if ($Endpoint.Contains('?') -and -not $json.TrimStart().StartsWith('[')) {
        throw 'GitHub list response was not an array; audit incomplete.'
    }
    return ($json | ConvertFrom-Json)
}
function Read-TicketPages([string]$Endpoint) {
    for ($page = 1; ; $page++) {
        $data=Read-TicketApi "$Endpoint&per_page=100&page=$page"
        $batch = @()
        if ($null -ne $data) {
            $batch = @($data)
        }
        foreach ($item in $batch) {
            $item
        }
        if ($batch.Count -lt 100) {
            break
        }
    }
}
if ($FixturePath) {
    $inputData = Get-Content -LiteralPath $FixturePath -Raw -Encoding UTF8 | ConvertFrom-Json
} else {
    $issues = if ($IssueNumber) {
        @(Read-TicketApi "issues/$IssueNumber")
    } elseif ($PullRequestNumber) {
        @()
    } else {
        @(Read-TicketPages 'issues?state=open')
    }
    $pulls = if ($PullRequestNumber) {
        @(Read-TicketApi "pulls/$PullRequestNumber")
    } elseif ($IssueNumber) {
        @()
    } else {
        @(Read-TicketPages 'pulls?state=open')
    }
    $inputData=[pscustomobject]@{issues=@($issues);pulls=@($pulls)}
}
$findings=[Collections.Generic.List[object]]::new()
function Add-TicketFinding($Kind,$Number,$Severity,$Code,$Message){
    $findings.Add([pscustomobject]@{
        kind = $Kind
        number = $Number
        severity = $Severity
        code = $Code
        message = $Message
    })
}
$stages=@('待审批','待做','进行中','待合入','待试玩验证','已验证','搁置','待核对')
foreach($issue in $inputData.issues){
    if ($issue.pull_request -or $issue.title -notmatch '^\s*T-(\d{3,})(?!\d)') {
        continue
    }
    $ticketNumber=[int]$Matches[1]
    if (-not $issue.number -or $issue.state -notin @('open','closed') -or $null -eq $issue.labels) {
        throw 'Incomplete issue metadata; audit incomplete.'
    }
    $labels = @($issue.labels | ForEach-Object {
        if ($_ -is [string]) {
            $_
        } else {
            $_.name
        }
    })
    $lines=@($labels|Where-Object {$_ -in @('line:public','line:excavation','line:tooling')})
    $phase=@($labels|Where-Object {$_ -in $stages})
    $legacy = $ticketNumber -le $LegacyThrough -and $issue.state -eq 'closed'
    if($lines.Count -ne 1){
        $severity=if($legacy -and $lines.Count -eq 0){'warning'}else{'error'}
        Add-TicketFinding issue $issue.number $severity line-count 'Exactly one recognized line is required; missing historical ownership needs reconciliation.'
    }
    if($phase.Count -ne 1){
        $severity=if($legacy -and $phase.Count -eq 0){'warning'}else{'error'}
        Add-TicketFinding issue $issue.number $severity stage-count 'Exactly one stage is required; missing historical stage means pending reconciliation.'
    }
    if('已验证' -in $phase -and $issue.state -ne 'closed'){
        Add-TicketFinding issue $issue.number error verified-open 'Verified tickets must be closed.'
    }
    if($issue.state -eq 'closed' -and '已验证' -notin $phase){
        $code=if('待试玩验证' -in $phase){'legacy-closed-awaiting-playtest'}else{'closed-not-verified'}
        Add-TicketFinding issue $issue.number warning $code 'Closure is not playtest acceptance; preserve explicit stage for playtest consumers.'
    }
}
foreach($pr in $inputData.pulls){
    if (-not $pr.number -or -not $pr.base.ref -or -not $pr.head.ref) {
        throw 'Incomplete PR metadata; audit incomplete.'
    }
    # Only standard task branches have a base inferred from their prefix. Shared
    # tooling/install branches with other names remain auditable without inventing a line.
    if($pr.head.ref -match '^(t|x)/T-\d{3,}(?:-|$)'){
        $expected=if($Matches[1] -eq 't'){'main'}else{'excavation'}
        if ($pr.base.ref -cne $expected) {
            Add-TicketFinding pull $pr.number error pr-base "Standard task branch requires base=$expected."
        }
    } else {
        Add-TicketFinding pull $pr.number info nonstandard-branch 'Shared/nonstandard branch: no line inferred; review its explicit target and delivery scope.'
    }
}
$result = [pscustomobject]@{
    schemaVersion = 1
    errors = @($findings | Where-Object severity -eq error).Count
    findings = @($findings.ToArray())
}
if ($Json) {
    $result | ConvertTo-Json -Depth 8
} else {
    foreach ($finding in $result.findings) {
        '{0}: {1} #{2} [{3}] {4}' -f $finding.severity, $finding.kind, $finding.number, $finding.code, $finding.message
    }
    'Ticket metadata errors: {0}' -f $result.errors
}
if ($result.errors -gt 0) {
    exit 1
}
