<# Refresh public GitHub metadata only. Failed/incomplete downloads never replace a cache. #>
[CmdletBinding()]
param(
    [ValidateSet('public', 'excavation', 'all')][string]$Line = 'all',
    [string]$SnapshotDirectory,
    [string]$SeedSnapshotDirectory = (Join-Path $PSScriptRoot 'ticket-snapshots')
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
. (Join-Path $PSScriptRoot 'NrfwTicketSnapshot.ps1')

function Get-NrfwGitHubPages([string]$Endpoint) {
    $items = [Collections.Generic.List[object]]::new()
    for ($page = 1; ; $page++) {
        $raw = & gh api "repos/Venompool888/nrfw-second-crucible-unlock/${Endpoint}&per_page=100&page=$page" 2>$null
        if ($LASTEXITCODE -ne 0) {
            throw "GitHub download failed ($Endpoint page $page); previous snapshots retained."
        }
        $json = $raw -join "`n"
        if (-not $json.TrimStart().StartsWith('[')) {
            throw 'GitHub response was not an array; previous snapshots retained.'
        }
        $decoded = $json | ConvertFrom-Json
        $batch = @()
        if ($null -ne $decoded) {
            $batch = @($decoded)
        }
        foreach ($item in $batch) {
            $items.Add($item)
        }
        if ($batch.Count -lt 100) {
            break
        }
    }
    return $items.ToArray()
}

if (-not $SnapshotDirectory) {
    $SnapshotDirectory = Get-NrfwTicketSnapshotDirectory
}
# .NET paths do not follow Set-Location. Resolve using PowerShell's provider first.
$SnapshotDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($SnapshotDirectory)
$SeedSnapshotDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($SeedSnapshotDirectory)
$bundledSeedDirectory = Join-Path $PSScriptRoot 'ticket-snapshots'
$writingSeed = $SnapshotDirectory.TrimEnd([char[]]'\/') -eq $bundledSeedDirectory
New-Item -ItemType Directory -Path $SnapshotDirectory -Force | Out-Null
# Keep the lock file: deleting it after close races another process opening its inode.
$lockPath = Join-Path $SnapshotDirectory '.sync.lock'
$lock = $null
try {
    try {
        $lock = [IO.File]::Open($lockPath, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
    } catch {
        throw 'Another snapshot refresh owns this directory; existing snapshots retained.'
    }
    $issues = @(Get-NrfwGitHubPages 'issues?state=all')
    $prs = @(Get-NrfwGitHubPages 'pulls?state=closed')
    foreach ($issue in $issues) {
        if (-not $issue.number -or -not $issue.title -or $issue.state -notin @('open', 'closed') -or $null -eq $issue.labels) {
            throw 'Incomplete GitHub issue response; previous snapshots retained.'
        }
    }
    foreach ($pr in $prs) {
        if (-not $pr.number -or -not $pr.base.ref -or -not $pr.title -or -not $pr.PSObject.Properties['merged_at']) {
            throw 'Incomplete GitHub PR response; previous snapshots retained.'
        }
    }
    $directMerges = @(Get-NrfwDirectTicketMerges)
    $directMerges += @(Get-NrfwLegacyBoardDeliveries -PullRequests $prs)
    $knownSnapshots = @(
        foreach ($seedLine in @('public', 'excavation')) {
            if (Test-Path -LiteralPath (Join-Path $SeedSnapshotDirectory "$seedLine.json")) {
                try { Get-NrfwTicketSnapshot -Line $seedLine -SnapshotDirectory $SeedSnapshotDirectory }
                catch { Write-Warning "Could not read seed ticket snapshot for line=$seedLine; skipping it." }
            }
        }
    )
    $snapshots = @(ConvertTo-NrfwTicketSnapshots -Issues $issues -PullRequests $prs -DirectMerges $directMerges -KnownSnapshots $knownSnapshots -OmitTitle:$writingSeed)
    $selected = @($snapshots | Where-Object { $Line -eq 'all' -or $_.line -eq $Line })
    foreach ($snapshot in $selected) {
        $target = Join-Path $SnapshotDirectory ($snapshot.line + '.json')
        $temporary = Join-Path $SnapshotDirectory ('.snapshot-' + [guid]::NewGuid().ToString('N') + '.tmp')
        try {
            $snapshot | ConvertTo-Json -Depth 10 | Set-Content -LiteralPath $temporary -Encoding utf8
            if ([IO.File]::Exists($target)) {
                [IO.File]::Replace($temporary, $target, [System.Management.Automation.Language.NullString]::Value)
            } else {
                [IO.File]::Move($temporary, $target)
            }
        } finally {
            if (Test-Path -LiteralPath $temporary) {
                Remove-Item -LiteralPath $temporary
            }
        }
        Write-Output ("Updated line={0} tickets={1}" -f $snapshot.line, @($snapshot.tickets).Count)
    }
} finally {
    if ($null -ne $lock) {
        $lock.Dispose()
    }
}
