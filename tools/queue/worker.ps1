#Requires -Version 7.0
# One approved job. Only the desktop service supplies a live receipt, on stdin.
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
[Console]::InputEncoding = [Text.UTF8Encoding]::new($false)
$tools = Split-Path -Parent $PSScriptRoot
. "$tools/NrfwInstall.Common.ps1"
. "$tools/NrfwInstall.Tree.ps1"
. "$tools/NrfwQueue.ps1"

function New-QueueCombo($Plan, [string]$Carry) {
    $stamp = Get-Date -Format yyyyMMdd
    $stem = "combo/$($Plan.line)-$stamp-"
    $numbers = @(Invoke-NrfwGit $NrfwRepo @('for-each-ref','--format=%(refname:short)',"refs/heads/$stem*","refs/remotes/origin/$stem*") |
        ForEach-Object { if ($_ -match '-(\d+)$') { [int]$Matches[1] } })
    $number = 1 + [int]($numbers | Measure-Object -Maximum).Maximum
    $name = "$stem$number"
    $path = Join-Path $queueRoot ("builds/" + $name.Replace('/','-'))
    Write-Host "QUEUE: 准备 $name"
    Invoke-NrfwGit $NrfwRepo @('worktree','add','-b',$name,$path,$Plan.base) | Out-Host
    foreach ($dir in 'vendor','.dotnet') {
        New-Item -ItemType Junction -Path "$path/$dir" -Target "$NrfwRepo/$dir" | Out-Null
    }
    # Keep the old slot's exact history, not the latest tip of its moving branches.
    $sources = @()
    if ($Carry) { $sources += @{ticket='上轮未试玩内容';commit=$Carry} }
    foreach ($row in ($sources + $Plan.items)) {
        $before = Invoke-NrfwGit $path @('rev-parse','HEAD')
        if (Test-NrfwGitAncestor $path $row.commit $before) { continue }
        Write-Host "QUEUE: 合并 $($row.ticket)"
        & git -C $path -c rerere.enabled=false merge --no-ff --no-edit -m "$name Merge $($row.ticket)" $row.commit | Out-Host
        if ($LASTEXITCODE) {
            $conflict = & {
                . "$tools/NrfwComboMerge.ps1"
                Resolve-NrfwVersionOnlyConflicts -Root $path
            }
            if (!$conflict.Resolved.Count -or $conflict.Remaining.Count) {
                throw "合并 $($row.ticket) 失败，保留 $name 供排查，未安装。"
            }
            Invoke-NrfwGit $path @('commit','--no-edit') | Out-Host
        }
        $after = Invoke-NrfwGit $path @('rev-parse','HEAD')
        & pwsh -NoProfile -File "$tools/nrfw-combo-merge.ps1" -Root $path -Check $after | Out-Host
        if ($LASTEXITCODE) { throw "$($row.ticket) 合并完整性检查未通过。" }
    }
    if ($Plan.line -eq 'public') {
        & { . "$tools/NrfwComboMerge.ps1"; Reset-NrfwPluginVersions $path } | Out-Host
    } else {
        $file = 'src/CrucibleUnlock/CrucibleUnlock.csproj'
        $project = [xml]::new()
        $project.PreserveWhitespace=$true
        $project.Load("$path/$file")
        $version = $project.SelectSingleNode('/Project/PropertyGroup/Version')
        $trunkProject = [xml]((Invoke-NrfwGit $path @('show',"$($Plan.base):$file")) -join [Environment]::NewLine)
        if ($trunkProject.SelectSingleNode('/Project/PropertyGroup/Version').InnerText -notmatch '^(\d+\.\d+\.\d+)$') { throw '无法确定挖掘版版本。' }
        $version.InnerText="$($Matches[1])-combo.$stamp-$number"
        $project.Save("$path/$file")
        Invoke-NrfwGit $path @('commit','--only','-m',"$name Set playtest version",'--',$file) | Out-Host
    }
    $name
}

try {
    $request = [Console]::ReadLine() | ConvertFrom-Json -AsHashtable
    $parent = (Get-Process -Id $PID).Parent
    $desktop = Read-NrfwJson "$queueRoot/desktop.json"
    if ($parent.ProcessName -ne 'node' -or $parent.Id -ne $desktop.pid -or $desktop.url.Split('/#')[0] -cne $request.origin) {
        throw '只能从本机试玩中心启动安装。'
    }
    if ($request.origin -cnotmatch '^http://127\.0\.0\.1:\d+$' -or $request.key -cnotmatch '^[a-f0-9]{64}$') { throw '缺少网页批准。' }
    $response = Invoke-WebRequest -Uri "$($request.origin)/claim" -Method Post -NoProxy -TimeoutSec 5 -MaximumRedirection 0 -ContentType 'application/json' -Body (
        @{key=$request.key;session=$request.session} | ConvertTo-Json)
    $receipt = $response.Content | ConvertFrom-Json -AsHashtable
    if ($receipt.ok -ne $true) { throw '本轮批准无效。' }
    $jobLock = Enter-NrfwQueueLock 'worker' 1
    $plan = $receipt.plan
    $line = $plan.line
    $config = Get-NrfwConfigPath ''
    $lines = Read-NrfwLines $config
    $game = $lines[$line].gameRoot
    if ($game -ne (Get-NrfwFullPath $plan.settings[$line].gameRoot)) { throw '游戏路径发生变化。' }
    Assert-NrfwGameStopped $game
    $state = Read-NrfwState $game
    Assert-NrfwQueueSlot $plan $state
    Assert-NrfwRequestBatch $plan
    $source = if ($line -eq 'public') { 'main' } else { 'excavation' }
    $carry = if ($state.current -and !$state.current.playtested) { $state.current.commit }
    if ($carry -and $carry -cnotmatch '^[a-f0-9]{7,64}$') { throw '旧版本提交无法识别。' }
    # A trunk contains all merged work. Never silently include a deferred request.
    $selected = @($plan.items.ticket)
    $other = if ($line -eq 'public') { 'excavation' } else { 'main' }
    $foreign = Invoke-NrfwGit $NrfwRepo @('rev-parse',"refs/heads/$other")
    foreach ($row in $plan.items) {
        $fork = Invoke-NrfwGit $NrfwRepo @('merge-base',$foreign,$row.commit)
        if (!(Test-NrfwGitAncestor $NrfwRepo $fork $plan.base)) { throw "$($row.ticket) 含另一线的提交。" }
    }
    if ($carry -or @($plan.items | Where-Object { $_.source -ne $source }).Count) {
        $source = New-QueueCombo $plan $carry
    }
    $tree = Get-NrfwWorktree $source
    $commit = Invoke-NrfwGit $tree @('rev-parse','HEAD')
    if ($source -notlike 'combo/*' -and $commit -cne $plan.base) { throw '主干已更新。' }
    foreach ($id in (@($plan.base) + @($plan.items.commit) + @($carry))) {
        if ($id -and !(Test-NrfwGitAncestor $tree $id $commit)) { throw "缺少批准的提交 $id" }
    }
    Write-Host 'QUEUE: 核对工单和依赖'
    Assert-NrfwSelection $plan $commit $carry
    $refs = Get-NrfwBranchRefs $NrfwRepo
    $members = @(Get-NrfwBuildTickets $NrfwRepo $line $source $commit $plan.base $refs)
    $preserved = if ($carry) { @(Get-NrfwBuildTickets $NrfwRepo $line $state.current.ref $carry $plan.base $refs) }
    foreach ($id in $members) {
        if ($id -notin $selected -and $id -notin $preserved) { throw "会额外带入 $id，请一起排队并勾选。" }
    }
    $checks = @(Get-NrfwDependencyChecks $NrfwRepo $plan.base $refs $selected $commit)
    foreach ($check in $checks) { if (!$check.satisfied) { throw (Format-NrfwDependencyText $check) } }
    if (@(Get-NrfwWorktreeChanges $tree).Count) { throw '检测到未提交的改动。' }
    Write-Host 'QUEUE: 构建并运行本线完整验证'
    & pwsh -NoProfile -File "$tools/nrfw-verify-full.ps1" -Root $tree
    if ($LASTEXITCODE) { throw '本线验证失败，未安装。请查看执行记录。' }
    Write-Host 'QUEUE: 核对批准范围并构建安装版本'
    $queuePermit = @{plan=$plan; session=$request.session; source=$source; commit=$commit; game=$game; force=[bool]$carry}
    & "$tools/nrfw-install.ps1" -Line $line -Source $source -Session $request.session -Force:([bool]$carry)
} catch {
    Write-Host "FAIL: $($_.Exception.Message)"
    Write-Host $_.ScriptStackTrace
    exit 1
} finally {
    if ($jobLock) { $jobLock.Dispose() }
}
