#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-f]{32}$')][string]$Id,
    [string]$OutDir
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NrfwInstall.Common.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Status.ps1')

$queued = Get-NrfwLocalPath "playtest/queue/$Id.json"
if (-not [IO.File]::Exists($queued)) { throw "Queued session not found: $Id" }
$record = Read-NrfwJson $queued
if (-not $OutDir) {
    $common = try { & git -C $NrfwRepo rev-parse --path-format=absolute --git-common-dir 2>$null } catch { $null }
    $checkout = if ($common -and $LASTEXITCODE -eq 0) { (Get-Item -LiteralPath $common -ErrorAction Ignore).Parent }
    $project = $checkout.Parent.Parent
    if (-not $project) { throw 'Cannot locate the project doc directory from the main checkout. Specify -OutDir.' }
    $OutDir = Join-Path $project.FullName 'doc/试玩报告'
}
$OutDir = Get-NrfwFullPath $OutDir
if ($OutDir -eq $record.gameRoot -or (Test-NrfwUnderPath $OutDir $record.gameRoot)) { throw 'Report output must be outside the game directory.' }
$start = ([datetime]$record.startUtc).ToUniversalTime()
$end = ([datetime]$record.endUtc).ToUniversalTime()
$date = $start.ToLocalTime().ToString('yyyy-MM-dd')
$time = $start.ToLocalTime().ToString('HHmm')
$path = Join-Path $OutDir "$date-$($record.line)-$time.md"
$compared = @(Compare-NrfwRun $record @{ current = $record.install; line = $record.line } | ForEach-Object { "- $($_.text)" })
$mode = $record.excavationMode
$checkTickets = [regex]::Matches($record.playtestTicketCheck, '(?m)^[ \t]+(T-\d{3}) \[(?:INCLUDED|PARTIAL|UNKNOWN)\] docs/tickets/') | ForEach-Object { $_.Groups[1].Value }
$tickets = @($record.install.tickets + $checkTickets | Where-Object { $_ } | Sort-Object -Unique)
$rows = if ($tickets.Count) { $tickets | ForEach-Object { "| $_ |  |  |  |" } } else { '|  |  |  |  |' }
$fence = '```'
$markdown = @"
# 试玩报告：$date $($record.line)

- 线路：$($record.line)
- 游戏根：$($record.gameRoot)
- 日志：$($record.logPath)
- 会话：$($start.ToString('o')) 至 $($end.ToString('o')) (UTC)
- 是否进入游戏：$(if ($record.gameplay) { '是' } else { '否' })

## 安装来源与工单

- 来源：$($record.install.ref ?? '未记录') @ $($record.install.commit ?? '未记录')
- 安装会话：$($record.install.session)
- 安装时间：$(([datetime]$record.install.installedUtc).ToUniversalTime().ToString('o')) (UTC)
- 工单：$(if ($record.install.tickets.Count) { $record.install.tickets -join ', ' } else { '无' })
- 安装插件：$(@($record.install.dlls | ForEach-Object { "$($_.name) $($_.version)" }) -join ', ')

## 插件版本／横幅一致性

$(if ($compared.Count) { $compared -join "`n" } else { '无插件记录' })

## 错误摘要

错误/异常：$($record.errors.count) 行（最多摘录前 5 条）。

$fence
$($record.errors.summaries -join "`n")
$fence

## 挖掘模式

$(if ($mode) { "state=$($mode.state) offline=$($mode.offline) datastore=$($mode.datastore)" } else { '无 EXCAVATION MODE 记录' })

## playtest-ticket-check

$fence
$($record.playtestTicketCheck)
$fence

## 核对结论

| 工单 | 判据 | 结论 | 证据 |
| --- | --- | --- | --- |
$($rows -join "`n")
"@
[IO.Directory]::CreateDirectory($OutDir) | Out-Null
Set-Content -LiteralPath $path -Value $markdown -Encoding UTF8
$path
