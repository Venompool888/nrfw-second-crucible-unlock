#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Title,
    [Parameter(Mandatory)][ValidateSet('public','excavation','tooling')][string]$Line,
    [string[]]$Labels = @(),
    [Parameter(Mandatory)][string]$BodyFile
)
$ErrorActionPreference = 'Stop'
$repo = 'Venompool888/nrfw-second-crucible-unlock'
function Get-TicketNumbers {
    # The issues endpoint includes PRs; filter them out before scanning every page.
    $rows = & gh api --paginate "repos/$repo/issues?state=all&per_page=100" --jq '.[] | select(.pull_request == null) | {number,title} | @json'
    if ($LASTEXITCODE) { throw 'gh failed to list issues.' }
    foreach ($row in $rows) {
        $issue = $row | ConvertFrom-Json
        foreach ($m in [regex]::Matches($issue.title, 'T-([0-9]+)')) {
            [pscustomobject]@{ ticket = [int]$m.Groups[1].Value; issue = $issue.number }
        }
    }
}
$lockDir = Join-Path $env:LOCALAPPDATA 'NRFW/locks'
[IO.Directory]::CreateDirectory($lockDir) | Out-Null
$timer = [Diagnostics.Stopwatch]::StartNew()
do {
    try { $lock = [IO.File]::Open("$lockDir/new-ticket.lock", 'OpenOrCreate', 'ReadWrite', 'None'); break }
    catch [IO.IOException] {
        if ($timer.Elapsed.TotalSeconds -ge 60) { throw 'Timed out waiting for new-ticket.lock (60s).' }
        Start-Sleep -Milliseconds 200
    }
} while ($true)
try {
    $max = (Get-TicketNumbers | Measure-Object -Property ticket -Maximum).Maximum
    $next = [int]$max + 1
    $id = 'T-{0:000}' -f $next
    $arguments = @('issue','create','--repo',$repo,'--title',"${id}: $Title",'--body-file',$BodyFile,'--label',"line:$($Line.ToLowerInvariant())")
    foreach ($label in $Labels) { $arguments += @('--label',$label) }
    $link = & gh @arguments
    if ($LASTEXITCODE -or $link -notmatch '/issues/(\d+)$') { throw "Could not confirm gh issue create: $link" }
    $number = [int]$Matches[1]
    Write-Output "$id $link"
    try { $conflicts = @(Get-TicketNumbers | Where-Object { $_.ticket -eq $next -and $_.issue -ne $number }) }
    catch {
        Write-Warning "$id 已创建：$link；复查失败，请人工核对编号，不要重新建单。$($_.Exception.Message)"
        $global:LASTEXITCODE = 0 # Creation succeeded; do not signal a retry to a calling script.
        return
    }
    if ($conflicts) { throw "$id 已创建：$link；与 issue #$($conflicts.issue -join ', #') 同号，请改号。" }
} finally { $lock.Dispose() } # Keep the lock file; the open handle owns the lock.
