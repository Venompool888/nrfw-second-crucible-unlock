$queueRoot = Get-NrfwLocalPath 'queue'
$queueFile = Join-Path $queueRoot 'requests.json'

function Enter-NrfwQueueLock([string]$Name = 'requests', [int]$Attempts = 100) {
    [IO.Directory]::CreateDirectory($queueRoot) | Out-Null
    for ($i=0; $i -lt $Attempts; $i++) {
        try { return [IO.File]::Open("$queueRoot/$Name.lock", 'OpenOrCreate', 'ReadWrite', 'None') }
        catch [IO.IOException] { Start-Sleep -Milliseconds 50 }
    }
    throw '队列忙，请稍后重试。'
}

function Read-NrfwRequests {
    if ([IO.File]::Exists($queueFile)) {
        $data = Read-NrfwJson $queueFile
        if ($data.schema -ne 1 -or $data.items -isnot [array]) { throw '试玩队列格式异常，未覆盖。' }
        $data.items
    }
}

function Get-NrfwQueueTip([string]$Line, [string]$Ticket, [string]$Source) {
    $prefix = if ($Line -ceq 'public') { 't' } elseif ($Line -ceq 'excavation') { 'x' } else { throw '未知线路' }
    $base = if ($prefix -eq 't') { 'main' } else { 'excavation' }
    if ($Ticket -cnotmatch '^T-\d{3,}$' -or ($Source -cne $base -and $Source -cnotmatch "^$prefix/$Ticket-[a-zA-Z0-9._-]+$")) {
        throw "工单号、线路与来源不匹配：$Ticket / $Source"
    }
    $tip = Invoke-NrfwGit $NrfwRepo @('rev-parse','--verify',"refs/heads/$Source^{commit}")
    $doc = Invoke-NrfwGit $NrfwRepo @('show',"$($tip):docs/tickets/$Ticket.md")
    $fields = @(foreach ($entry in $doc) {
        if ($entry -match '^##\s') { break }
        if (($entry -replace '`','') -match '^\s*(?:\|\s*线\s*\||[-*]\s*线\s*[:：为])\s*(\w+)\s*(?:\||，|,|$)') {
            $Matches[1]
        }
    })
    if ($fields.Count -ne 1 -or $fields[0] -cne $Line) {
        throw "请在 $Source 的 $Ticket 工单表头写明本线 $Line。"
    }
    $tip
}

function Assert-NrfwSelection($Plan, [string]$Commit, [string]$Carry) {
    # An unselected branch may have advanced again after another ticket forked it.
    # Compare the delta with its individual commits, not just today's tip or ID.
    $exclude = @("^$($Plan.base)")
    if ($Carry) { $exclude += "^$Carry" }
    $delta = @(Invoke-NrfwGit $NrfwRepo (@('log','--no-merges','--format=%s',$Commit) + $exclude))
    foreach ($subject in $delta) {
        if ($subject -cmatch '^(T-\d{3,})(?:\s|:|：|$)' -and $Matches[1] -notin $Plan.items.ticket) {
            throw "$($Matches[1]) 有未选中的新增提交，请一起勾选。"
        }
    }
    foreach ($entry in Read-NrfwRequests) {
        if ($entry.line -ne $Plan.line -or $entry.id -in $Plan.items.id) { continue }
        if ($entry.commit -cnotmatch '^[a-f0-9]{40,64}$') { throw '申请提交无效' }
        if ((Test-NrfwGitAncestor $NrfwRepo $entry.commit $Commit) -and
            (!$Carry -or !(Test-NrfwGitAncestor $NrfwRepo $entry.commit $Carry))) {
            throw "$($entry.ticket) 的代码也在这个版本中。请一起勾选，或先撤回重复申请。"
        }
    }
}

function Assert-NrfwRequestBatch($Plan) {
    $items = @(Read-NrfwRequests)
    if (!$Plan.items.Count) { throw '未选择工单' }
    foreach ($row in $Plan.items) {
        $match = @($items | Where-Object { $_.line -ceq $Plan.line -and $_.ticket -ceq $row.ticket })
        if ($match.Count -ne 1 -or $match[0].id -cne $row.id -or $match[0].source -cne $row.source -or
            $match[0].commit -cne $row.commit -or $match[0].note -cne $row.note) {
            throw "$($row.ticket) 已更新或撤回，请重新选择。"
        }
        if ((Get-NrfwQueueTip $Plan.line $row.ticket $row.source) -cne $row.commit) {
            throw "$($row.ticket) 分支已变化，请开发会话更新申请。"
        }
    }
    $base = if ($Plan.line -ceq 'public') { 'main' } else { 'excavation' }
    if ((Invoke-NrfwGit $NrfwRepo @('rev-parse',"refs/heads/$base")) -cne $Plan.base) {
        throw '主干已更新，请重新确认。'
    }
}

function Assert-NrfwQueueSlot($Plan, $State) {
    $slot = $State.current
    if ("$($slot.commit)" -cne "$($Plan.previous.commit)" -or "$($slot.session)" -cne "$($Plan.previous.session)" -or
        [bool]$slot.playtested -ne [bool]$Plan.previous.playtested -or
        ($slot -and ([datetime]$slot.installedUtc).ToUniversalTime().Ticks -ne ([datetime]$Plan.previous.installedUtc).ToUniversalTime().Ticks)) {
        throw '试玩槽已变化，请重新确认。'
    }
    if ($slot -and !$slot.playtested -and (!$slot.commit -or $slot.dirty -ne $false)) { throw '无法安全保留未试玩的旧版本。' }
}
