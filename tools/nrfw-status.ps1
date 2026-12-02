#Requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'View')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Html')][switch]$Html,
    [Parameter(ParameterSetName = 'Html', Position = 0)][string]$HtmlPath,
    [Parameter(Mandatory, ParameterSetName = 'Mark')][switch]$MarkPlaytested,
    [Parameter(Mandatory, ParameterSetName = 'Mark')]
    [Parameter(ParameterSetName = 'Tree')]
    [Parameter(ParameterSetName = 'Report')]
    [ValidateSet('public', 'excavation')][string]$Line,
    [Parameter(Mandatory, ParameterSetName = 'Mark', Position = 0)][string]$Log,
    [Parameter(Mandatory, ParameterSetName = 'Tree')][switch]$Tree,
    [Parameter(Mandatory, ParameterSetName = 'Report')][switch]$Report,
    [Parameter(ParameterSetName = 'Tree')][Parameter(ParameterSetName = 'Html')][switch]$All,
    [string]$LinesConfig
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NrfwInstall.Common.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Transaction.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Status.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Report.ps1')
$names = if ($Line) { @($Line.ToLowerInvariant()) } else { @('public', 'excavation') }
if ($Tree) {
    # The tree only needs git; install markers are added when the lines config is readable.
    $lines = try { Read-NrfwLines (Get-NrfwConfigPath $LinesConfig) } catch { Write-Warning "No install markers: $($_.Exception.Message)"; $null }
    foreach ($name in $names) {
        $state = if ($lines) { Read-NrfwState $lines[$name].gameRoot }
        Format-NrfwTreeText (Get-NrfwTreeModel $NrfwRepo $name $state -All:$All)
        ''
    }
    return
}
$lines = Read-NrfwLines (Get-NrfwConfigPath $LinesConfig)
if ($Report) {
    foreach ($name in $names) {
        $state = Read-NrfwState $lines[$name].gameRoot
        Format-NrfwInstallReport $state $name -Dependencies @($state.current.dependencies)
    }
    return
}
if ($MarkPlaytested) {
    $Line = $Line.ToLowerInvariant()
    $Log = Get-NrfwFullPath $Log
    $other = if ($Line -eq 'public') { 'excavation' } else { 'public' }
    if (Test-NrfwUnderPath $Log $lines[$other].gameRoot) { throw 'Log belongs to the other game directory.' }
    Set-NrfwPlaytested $lines[$Line].gameRoot $Line $Log
    "Marked $Line playtested."
} else {
    $statusText = @(Format-NrfwStatus $lines)
    if ($Html) {
        if (-not $HtmlPath) { $HtmlPath = Get-NrfwLocalPath 'nrfw-status.html' }
        $HtmlPath = Get-NrfwFullPath $HtmlPath
        Assert-NrfwOutsideGames $HtmlPath $lines
        [IO.Directory]::CreateDirectory((Split-Path -Parent $HtmlPath)) | Out-Null
        $encode = { param($s) [Net.WebUtility]::HtmlEncode("$s") }
        $cells = foreach ($name in 'public', 'excavation') {
            $items = @(Get-NrfwStatusColumn $name $lines | ForEach-Object { '<li>' + (& $encode $_) + '</li>' })
            "<td><ul>$($items -join '')</ul></td>"
        }
        # T-075: what is installed right now (one card per game), then the branch tree of each line.
        $now = foreach ($name in 'public', 'excavation') {
            $state = Read-NrfwState $lines[$name].gameRoot
            $text = @(Format-NrfwInstallReport $state $name -Dependencies @($state.current.dependencies) | Select-Object -Skip 1 -SkipLast 1)
            "<div class=`"now`"><pre>$((($text | ForEach-Object { & $encode $_ }) -join "`n"))</pre></div>"
        }
        $trees = foreach ($name in 'public', 'excavation') {
            try { ConvertTo-NrfwTreeHtml (Get-NrfwTreeModel $NrfwRepo $name (Read-NrfwState $lines[$name].gameRoot) -All:$All) }
            catch { "<section class=`"tree`"><p class=`"warn`">$(& $encode $name) 分支树生成失败：$(& $encode $_.Exception.Message)</p></section>" }
        }
        $legend = '<p class="legend"><span><span class="dot" style="background:#2b6cb0"></span>主干</span><span><span class="dot" style="background:#3182ce"></span>未合入</span><span><span class="dot" style="background:#805ad5"></span>合测包</span><span><span class="dot" style="background:#d69e2e"></span>已合入·待试玩验证</span><span><span class="dot" style="background:#38a169"></span>已验证</span><span class="installed" style="display:inline">◀ 当前安装</span></p>'
        $stamp = [datetime]::Now.ToString('yyyy-MM-dd HH:mm:ss')
        $style = 'body{font-family:system-ui,sans-serif;margin:24px}table{border-collapse:collapse;width:100%;table-layout:fixed}td,th{border:1px solid #8884;padding:8px 12px;vertical-align:top;text-align:left}ul{margin:0;padding-left:18px}li{margin:3px 0;overflow-wrap:anywhere}pre{white-space:pre-wrap;margin:0;font-size:14px}' + $NrfwTreeCss
        "<!doctype html><html lang=`"zh-CN`"><meta charset=`"utf-8`"><title>NRFW status</title><style>$style</style><h1>NRFW 两份游戏安装状态</h1><p>生成于 $stamp（只读快照，重新运行 nrfw-status.ps1 -Html 刷新）</p><h2>现在装的是什么</h2>$($now -join '')<h2>两份游戏详情</h2><table><tr><th>公开线 public</th><th>挖掘线 excavation</th></tr><tr>$($cells -join '')</tr></table><h2>分支树</h2>$legend$($trees -join '')</html>" |
            Set-Content -LiteralPath $HtmlPath -Encoding UTF8
        $statusText
        "HTML written: $HtmlPath"
        return
    }
    $statusText
}
