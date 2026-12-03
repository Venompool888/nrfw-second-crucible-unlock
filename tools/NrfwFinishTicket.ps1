#Requires -Version 7.0
# T-122: pure helpers for tools/nrfw-finish-ticket.ps1. Dot-source; defines functions only.

# "T-095" from a branch like x/T-095-port-t048-gib-bones, t/T-117-abort-classifier, or a title.
function Get-NrfwTicketId {
    param([AllowEmptyString()][string]$Text)
    if ($Text -match '(?<![A-Za-z0-9])T-(\d{3,})(?![0-9])') { return "T-$($Matches[1])" }
    $null
}

# Excavation ticket and combo branches target `excavation`; everything else targets `main`.
function Get-NrfwDefaultBase {
    param([Parameter(Mandatory)][string]$Branch)
    if ($Branch -like 'x/*' -or $Branch -like 'combo/excavation-*') { 'excavation' } else { 'main' }
}

# Issue number for a ticket id. $Issues: objects with number/title (from `gh issue list --json number,title`,
# which lists issues only, never PRs). Exactly one issue whose title starts with the id must match.
function Resolve-NrfwTicketIssue {
    param([Parameter(Mandatory)][string]$Ticket, [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Issues)
    $rx = '^' + [regex]::Escape($Ticket) + '(?![0-9])\s*[:：\s]'
    $hits = @($Issues | Where-Object { $_.title -match $rx })
    if ($hits.Count -eq 1) { return [int]$hits[0].number }
    if ($hits.Count -eq 0) { throw "No issue titled '${Ticket}: ...' found; pass -Issue <number>." }
    throw "Several issues match ${Ticket}: $(($hits | ForEach-Object { '#' + $_.number }) -join ', '); pass -Issue <number>."
}

# Lines that look like private data: a local path (drive path that is not a regex escape such as \d\d:\d\d,
# UNC path, Unix home directory), a SteamID64 or SteamID3, or an e-mail address other than the known
# noreply addresses. Heuristic: the finish script refuses to push while there are hits unless the caller
# reviewed them and passes -AllowPrivacyHits.
function Find-NrfwPrivacyHits {
    param([AllowEmptyCollection()][string[]]$Lines)
    $patterns = @(
        '(?<![\\\w])[A-Za-z]:[\\/](?!path[\\/]to)',
        '(?<![\\\w])\\\\[\w.-]+\\[\w$.-]+',
        '(?<![\w/~.])/(?:home|Users)/[^/\s<>"'']+/',
        '(?<!\d)7656119\d{10}(?!\d)',
        '\[U:1:\d+\]'
    )
    $allowedMail = '^(?:noreply@anthropic\.com|[\w.+-]+@users\.noreply\.github\.com)$'
    @($Lines | Where-Object {
        $line = $_
        if ($patterns | Where-Object { $line -match $_ }) { return $true }
        foreach ($m in [regex]::Matches($line, '(?<![\w.+-])[\w.+-]+@[\w-]+(?:\.[\w-]+)*\.[A-Za-z]{2,}')) {
            if ($m.Value -notmatch $allowedMail) { return $true }
        }
        $false
    })
}

# Commit message with optional trailers (e.g. a Co-Authored-By line supplied by the caller).
function New-NrfwCommitMessage {
    param([Parameter(Mandatory)][string]$Title, [string]$Summary, [int]$Issue, [string[]]$Trailer = @())
    $parts = @($Title)
    if ($Summary) { $parts += $Summary }
    if ($Issue) { $parts += "Refs #$Issue" }
    $trail = @($Trailer | Where-Object { $_ })
    if ($trail) { $parts += ($trail -join "`n") }
    ($parts -join "`n`n") + "`n"
}
