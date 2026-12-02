# T-075: the fixed install report every agent must paste after saying "installed".
# Built only from the game's Mods/NRFW-INSTALLED.json record (plus the dependency check), never from memory.

function Get-NrfwBuildKindText([string]$Kind, [string]$Line, $Current) {
    switch ($Kind) {
        'trunk' { "主干 $(Get-NrfwTrunkName $Line) 最新（包含主干上全部已合入工单）" }
        'ticket' { "单工单测试版（主干 + $(@($Current.tickets) -join ', ')，未合入主干）" }
        'combo' { "合测包（主干 + $(@($Current.tickets) -join ', ')，只用于试玩，永不合入）" }
        'rollback' { "回滚（恢复到备份 $([IO.Path]::GetFileName("$($Current.rollbackOf)".TrimEnd('\', '/')))）" }
        default { if ($Current.ref) { '其他分支（不是主干、工单分支或合测包，按流程不应安装）' } else { '来源未记录（旧版记录或手动安装）' } }
    }
}

function Format-NrfwInstallReport($State, [string]$Line, [TimeZoneInfo]$Zone = [TimeZoneInfo]::Local, $Dependencies = @()) {
    $lineLabel = if ($Line -eq 'excavation') { '挖掘线 excavation（游戏副本，独立离线存档）' } else { '公开线 public（Steam 原安装目录）' }
    $current = $State.current
    '===== NRFW 安装报告（原样转给维护者，不要只说「装好了」）====='
    "游戏: $lineLabel"
    if (-not $current -or -not $current.installedUtc) {
        '状态: 这份游戏没有安装记录'
        '=============================================================='
        return
    }
    $kind = Get-NrfwBuildKind $Line $current.ref $current.action
    $commit = if ($current.commit) { "$($current.commit)".Substring(0, [Math]::Min(12, "$($current.commit)".Length)) } else { 'unknown' }
    $dirty = if ($null -eq $current.dirty) { 'unknown' } else { "$($current.dirty)".ToLowerInvariant() }
    "安装时间: $(Format-NrfwLocalTime $current.installedUtc $Zone)"
    "类型: $(Get-NrfwBuildKindText $kind $Line $current)"
    "来源: $($current.ref ?? '(未记录)') @ $commit（dirty: $dirty）"
    $versions = @($current.dlls | Where-Object { $_ } | ForEach-Object { "$($_.name) $($_.version)" })
    "版本: $(if ($versions.Count) { $versions -join ' · ' } else { '-' })"
    $trunk = Get-NrfwTrunkName $Line
    $tickets = @($current.tickets | Where-Object { $_ })
    "包含工单（相对 $trunk）: $(if ($tickets.Count) { $tickets -join ', ' } elseif ($kind -eq 'trunk') { "无额外工单（就是 $trunk 最新）" } else { '-' })"
    $deps = @($Dependencies | Where-Object { $_ })
    $missing = @($deps | Where-Object { -not $_.satisfied })
    $recorded = if ($current -is [Collections.IDictionary]) { $current.Contains('dependencies') } else { $null -ne $current.PSObject.Properties['dependencies'] }
    $depText = if (-not $deps.Count -and -not $recorded -and $kind -ne 'trunk') { '未记录（这次安装早于依赖检查）' }
    elseif (-not $deps.Count) { '无' }
    elseif ($missing.Count) { "未满足 → " + (($missing | ForEach-Object { Format-NrfwDependencyText $_ }) -join '；') }
    else { "已满足 → " + (($deps | ForEach-Object { Format-NrfwDependencyText $_ }) -join '；') }
    "依赖: $depText"
    if ($current.allowMissingDependencies) { '依赖检查: 用 -AllowMissingDependencies 跳过（工单进度记录必须写明原因）' }
    "会话: $($current.session)"
    $over = $current.overwrote
    "覆盖: $(if ($over) { "会话 $($over.session) 未试玩的安装（$(@($over.tickets) -join ', ')；$(Format-NrfwLocalTime $over.installedUtc $Zone)）" } else { '无' })"
    $slot = if ($current.playtested) { "已试玩（$(Format-NrfwLocalTime $current.playtested.utc $Zone) 标记），槽空闲" }
    elseif (-not @($current.dlls).Count) { '空（没有安装 NRFW 插件）' }
    else { '已占用，等维护者试玩；试玩核对后 nrfw-status.ps1 -MarkPlaytested 释放' }
    "试玩槽: $slot"
    if ($current.backup) { "回滚: 备份 $([IO.Path]::GetFileName("$($current.backup)".TrimEnd('\', '/')))（其中的 rollback.ps1）" }
    '查看: ./tools/nrfw-status.ps1 -Html（网页含当前安装和分支树）'
    '=============================================================='
}
