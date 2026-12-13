# The worker holds a one-use approval in its own scope. No CLI switch or persistent
# approval file. The old rollback helpers still require a local human confirmation.
function Confirm-NrfwInstall([string]$Caller) {
    if ($Rollback) {
        Add-Type -AssemblyName System.Windows.Forms
        $answer = [Windows.Forms.MessageBox]::Show(
            "确定回滚 $Line 到 $($manifest.ref) @ $($manifest.commit)？将替换当前插件。$([Environment]::NewLine)$Rollback",
            'NRFW 回滚确认','YesNo','Warning','Button2')
        if ($answer -ne 'Yes') { throw '回滚已取消。' }
        return
    }
    if ($Maintenance -and !$Force -and ($ArtifactsDir -or $ReseedNewRoot) -and
        !$AllowMissingDependencies -and !$AllowDirty -and !$AllowNoModePlugin) { return }
    $expected = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot 'queue/worker.ps1'))
    if ($Caller -ne $expected -or !$queuePermit -or $queuePermit.used -or $queuePermit.session -cne $Session -or
        $queuePermit.plan.line -cne $Line -or $queuePermit.source -cne $Source -or $queuePermit.game -ne $game -or
        $queuePermit.force -ne [bool]$Force -or $Maintenance -or $ArtifactsDir -or $AllowDirty -or $AllowNoModePlugin -or
        $AllowMissingDependencies -or $ReseedNewRoot) {
        throw '安装需要维护者在试玩中心确认。请用 tools/nrfw-queue.ps1 排队，-Force 不能绕过批准。'
    }
    $queuePermit.used = $true
    $queuePermit
}

function Confirm-NrfwMaintenance($Manifest,$State) {
    if ($State.current -and !$State.current.playtested) { throw '当前版本未试玩，不允许通过维护模式覆盖。' }
    Add-Type -AssemblyName System.Windows.Forms
    $message = @(
        "确认手动维护 $Line 并替换整套插件？"
        "$($Manifest.ref) @ $($Manifest.commit)"
        "工单：$($Manifest.tickets -join ', ')"
        "预构建目录：$ArtifactsDir"
        "允许更换挖掘存档根：$ReseedNewRoot"
        "目标：$game"
        "挖掘存档根：$($lines.excavation.dataStoreRoot)"
    ) -join [Environment]::NewLine
    if ([Windows.Forms.MessageBox]::Show($message,'NRFW 专项维护','YesNo','Warning','Button2') -ne 'Yes') {
        throw '已取消维护。'
    }
}

function Lock-NrfwApprovedBatch($Approval, $Manifest, $State) {
    . "$PSScriptRoot/NrfwQueue.ps1"
    $plan = $Approval.plan
    $guard = Enter-NrfwQueueLock
    try {
        Assert-NrfwQueueSlot $plan $State
        Assert-NrfwRequestBatch $plan
        if ($Manifest.sourceCommit -cne $Approval.commit -or $Manifest.ref -cne $Approval.source -or $Manifest.dirty) {
            throw '构建版本与批准版本不符。'
        }
        $notes = @()
        $carry = if ($Approval.force) { $State.current.commit }
        Assert-NrfwSelection $plan $Manifest.sourceCommit $carry
        if ($Approval.force) {
            if ($Manifest.ref -notlike "combo/$($plan.line)-*" -or
                !(Test-NrfwGitAncestor $NrfwRepo $State.current.commit $Manifest.sourceCommit)) {
                throw '新包没有完整保留上轮提交。'
            }
            $notes = @($plan.previous.notes | Where-Object { $_ -and $_.ticket -notin $plan.items.ticket })
        }
        $Manifest.queueNotes = @($notes + $plan.items)
        $Manifest.tickets = @(Get-NrfwBuildTickets $NrfwRepo $plan.line $Manifest.ref $Manifest.sourceCommit $plan.base (Get-NrfwBranchRefs $NrfwRepo))
        $guard
    } catch { $guard.Dispose(); throw }
}

function Complete-NrfwBatch($Approval) {
    . "$PSScriptRoot/NrfwQueue.ps1"
    $remaining = @(Read-NrfwRequests | Where-Object { $_.id -notin $Approval.plan.items.id })
    Write-NrfwJson $queueFile @{ schema=1; items=$remaining }
}
