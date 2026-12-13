#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName='List')]
param(
    [Parameter(Mandatory,ParameterSetName='Add')]
    [Parameter(Mandatory,ParameterSetName='Remove')]
    [ValidateSet('public','excavation')][string]$Line,
    [Parameter(Mandatory,ParameterSetName='Add')]
    [Parameter(Mandatory,ParameterSetName='Remove')]
    [ValidatePattern('^T-\d{3,}$')][string]$Ticket,
    [Parameter(Mandatory,ParameterSetName='Add')][string]$Source,
    [Parameter(Mandatory,ParameterSetName='Add')][ValidateLength(1,80)][string]$Note,
    [Parameter(Mandatory,ParameterSetName='Remove')][switch]$Withdraw,
    [Parameter(Mandatory,ParameterSetName='Web')][switch]$Web
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/NrfwInstall.Common.ps1"
. "$PSScriptRoot/NrfwQueue.ps1"

if ($Web) {
    try {
        $node = (Get-Command node.exe -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
        $entry = "$queueRoot/desktop.json"
        $mutex = Enter-NrfwQueueLock 'launcher'
        try {
            $running = if (Test-Path -LiteralPath $entry) { Read-NrfwJson $entry }
            if (!$running -or !(Get-Process -Id $running.pid -ErrorAction Ignore | Where-Object ProcessName -eq node)) {
                $service = Join-Path $PSScriptRoot 'queue/server.mjs'
                $process = Start-Process $node -ArgumentList @('"' + $service + '"') -WorkingDirectory $NrfwRepo -WindowStyle Hidden -PassThru -RedirectStandardError "$queueRoot/server.err"
                for ($i=0; $i -lt 80; $i++) {
                    Start-Sleep -Milliseconds 100
                    if ($process.HasExited) { throw (Get-Content "$queueRoot/server.err" -Raw) }
                    if (Test-Path -LiteralPath $entry) {
                        $running = Read-NrfwJson $entry
                        if ($running.pid -eq $process.Id) { break }
                    }
                }
                if ($running.pid -ne $process.Id) { throw '启动试玩中心超时。' }
            }
            if ($running.url -cnotmatch '^http://127\.0\.0\.1:\d+/#\w{64}$') { throw '本机入口异常' }
            Start-Process $running.url
        } finally { $mutex.Dispose() }
    } catch {
        Add-Type -AssemblyName System.Windows.Forms
        [Windows.Forms.MessageBox]::Show($_.Exception.Message,'NRFW 试玩中心') | Out-Null
        throw
    }
    return
}
if (!$Line) { Read-NrfwRequests; return }
$Line=$Line.ToLowerInvariant()
$Ticket=$Ticket.ToUpperInvariant()
if (!$Withdraw) {
    if (!$Note.Trim() -or $Note -match '[\p{Cc}\p{Zl}\p{Zp}]') { throw '请用一句话写明操作和预期。' }
    $tip = Get-NrfwQueueTip $Line $Ticket $Source
    $tree = Get-NrfwWorktree $Source
    if (@(Get-NrfwWorktreeChanges $tree).Count) { throw '请先提交改动。' }
}
$lock = Enter-NrfwQueueLock
try {
    $items = @(Read-NrfwRequests)
    $old = $items | Where-Object { $_.line -eq $Line -and $_.ticket -eq $Ticket }
    if ($Withdraw -and !$old) { throw "$Ticket 不在队列" }
    $items = @($items | Where-Object { $_.line -ne $Line -or $_.ticket -ne $Ticket })
    if (!$Withdraw) {
        $items += @{
            line=$Line; ticket=$Ticket; note=$Note.Trim(); source=$Source; commit=$tip
            id=[guid]::NewGuid().ToString('N'); created=($old.created ?? [datetime]::UtcNow)
        }
    }
    Write-NrfwJson $queueFile @{schema=1;items=@($items | Sort-Object created -Stable)}
} finally { $lock.Dispose() }
if ($Withdraw) { "$Ticket 已撤回" } else { "$Ticket 已排队，未安装。$Note" }
