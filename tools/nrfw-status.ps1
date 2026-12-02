#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'View')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Html')][switch]$Html,
    [Parameter(ParameterSetName = 'Html', Position = 0)][string]$HtmlPath,
    [Parameter(Mandatory, ParameterSetName = 'Mark')][switch]$MarkPlaytested,
    [Parameter(Mandatory, ParameterSetName = 'Mark')][ValidateSet('public', 'excavation')][string]$Line,
    [Parameter(Mandatory, ParameterSetName = 'Mark', Position = 0)][string]$Log,
    [string]$LinesConfig
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NrfwInstall.Common.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Transaction.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Status.ps1')
$lines = Read-NrfwLines (Get-NrfwConfigPath $LinesConfig)
if ($MarkPlaytested) {
    $Line = $Line.ToLowerInvariant()
    $Log = Get-NrfwFullPath $Log
    $other = if ($Line -eq 'public') { 'excavation' } else { 'public' }
    if (Test-NrfwUnderPath $Log $lines[$other].gameRoot) { throw 'Log belongs to the other game directory.' }
    Set-NrfwPlaytested $lines[$Line].gameRoot $Line $Log
    "Marked $Line playtested."
} else {
    $report = @(Format-NrfwStatus $lines)
    if ($Html) {
        if (-not $HtmlPath) { $HtmlPath = Get-NrfwLocalPath 'nrfw-status.html' }
        $HtmlPath = Get-NrfwFullPath $HtmlPath
        Assert-NrfwOutsideGames $HtmlPath $lines
        [IO.Directory]::CreateDirectory((Split-Path -Parent $HtmlPath)) | Out-Null
        $cells = foreach ($name in 'public', 'excavation') {
            $items = @(Get-NrfwStatusColumn $name $lines | ForEach-Object { '<li>' + [Net.WebUtility]::HtmlEncode($_) + '</li>' })
            "<td><ul>$($items -join '')</ul></td>"
        }
        $stamp = [datetime]::Now.ToString('yyyy-MM-dd HH:mm:ss')
        $style = 'body{font-family:system-ui,sans-serif;margin:24px}table{border-collapse:collapse;width:100%;table-layout:fixed}td,th{border:1px solid #8884;padding:8px 12px;vertical-align:top;text-align:left}ul{margin:0;padding-left:18px}li{margin:3px 0;overflow-wrap:anywhere}'
        "<!doctype html><html lang=`"zh-CN`"><meta charset=`"utf-8`"><title>NRFW status</title><style>$style</style><h1>NRFW 两份游戏安装状态</h1><p>生成于 $stamp（只读快照，重新运行 nrfw-status.ps1 -Html 刷新）</p><table><tr><th>公开线 public</th><th>挖掘线 excavation</th></tr><tr>$($cells -join '')</tr></table></html>" |
            Set-Content -LiteralPath $HtmlPath -Encoding UTF8
        $report
        "HTML written: $HtmlPath"
        return
    }
    $report
}
