#Requires -Version 7.0
$ErrorActionPreference='Stop'
$old=@{ LOCALAPPDATA=$env:LOCALAPPDATA; USERPROFILE=$env:USERPROFILE; NRFW_LINES_CONFIG=$env:NRFW_LINES_CONFIG }
$tmp=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$root=Join-Path $tmp ('nrfw-queue-'+[guid]::NewGuid())
$repo="$root/repo"
$tools="$repo/tools"
$public="$root/game/steamapps/common/NoRestForTheWicked"
$passed=0
function Check($ok,$message) {
    if (!$ok) { throw "queue regression: $message" }
    $script:passed++
}
function PutFile($name,$body) {
    [IO.Directory]::CreateDirectory((Split-Path $name)) | Out-Null
    [IO.File]::WriteAllText($name,$body)
}
function FixtureGit([string[]]$arguments) {
    & git -C $repo @arguments | Out-Null
    if ($LASTEXITCODE) { throw "fixture git failed $arguments" }
}
function Api($path,$payload) {
    if (!$payload) { return Invoke-RestMethod "$origin/$path" -Headers $headers -NoProxy }
    Invoke-RestMethod "$origin/$path" -Headers $headers -NoProxy -ContentType application/json -Method Post -Body ($payload | ConvertTo-Json)
}
function AwaitJob {
    for ($i=0; $i -lt 1200; $i++) {
        Start-Sleep -Milliseconds 50
        $state = Api state
        if (!$state.job.running) { return $state }
    }
    throw 'worker timeout'
}
try {
    $env:USERPROFILE="$root/profile"
    $env:LOCALAPPDATA="$root/local"
    $env:NRFW_LINES_CONFIG="$root/settings.json"
    PutFile $env:NRFW_LINES_CONFIG (@{
        public=@{gameRoot=$public;backupRoot="$root/backup/public"}
        excavation=@{gameRoot="$root/dig/steamapps/common/NoRestForTheWicked";backupRoot="$root/backup/dig"}
    } | ConvertTo-Json)
    foreach ($d in 'game','dig') { PutFile "$root/$d/steamapps/appmanifest_1371980.acf" '"buildid" "123"' }
    PutFile "$public/NoRestForTheWicked.exe" 'fixture'
    PutFile "$repo/.gitignore" "vendor$([char]10).dotnet$([char]10)tools$([char]10)"
    PutFile "$repo/vendor/placeholder" ''
    PutFile "$repo/.dotnet/placeholder" ''
    PutFile "$repo/verify-local.ps1" 'if (Test-Path "$env:LOCALAPPDATA/reject") { exit 1 }; exit 0'
    FixtureGit @('init','-q','-b','main')
    # No background repository maintenance in this disposable fixture.
    FixtureGit @('config','maintenance.auto','false')
    FixtureGit @('config','user.name','Fixture')
    FixtureGit @('config','user.email','fixture@users.noreply.github.com')
    FixtureGit @('config','commit.gpgsign','false')
    FixtureGit @('add','.')
    FixtureGit @('commit','-qm','Base')
    FixtureGit @('worktree','add','-q','-b','excavation',"$root/excavation",'main')
    $dig="$root/dig/steamapps/common/NoRestForTheWicked"
    PutFile "$dig/NoRestForTheWicked.exe" 'fixture'
    PutFile "$dig/NRFW-COPY.json" (@{source=[IO.Path]::GetFullPath($public);appid='1371980';createdUtc=[datetime]::UtcNow} | ConvertTo-Json)
    PutFile "$root/dig/DataStore/NRFW-SEEDED.json" '{}'
    PutFile "$root/excavation/verify-excavation.ps1" 'exit 0'
    PutFile "$root/excavation/src/CrucibleUnlock/CrucibleUnlock.csproj" '<Project><PropertyGroup><Version>1.0.0</Version></PropertyGroup></Project>'
    FixtureGit @('-C',"$root/excavation",'add','.')
    FixtureGit @('-C',"$root/excavation",'commit','-qm','dig base')
    FixtureGit @('worktree','add','-q','-b','x/T-664-queue',"$root/664",'excavation')
    PutFile "$root/664/docs/tickets/T-664.md" '- 线：`excavation`'
    FixtureGit @('-C',"$root/664",'add','.')
    FixtureGit @('-C',"$root/664",'commit','-qm','T-664: ready')
    foreach ($id in '661','662','663') {
        FixtureGit @('worktree','add','-q','-b',"t/T-$id-queue","$root/$id",'main')
        $field = if ($id -eq '663') { '- 线：public' } else { '| 线 | public |' }
        PutFile "$root/$id/docs/tickets/T-$id.md" $field
        FixtureGit @('-C',"$root/$id",'add','.')
        FixtureGit @('-C',"$root/$id",'commit','-qm',"T-$($id): ready")
    }
    $src=Join-Path $PSScriptRoot '../tools'
    [IO.Directory]::CreateDirectory($tools)|Out-Null
    Copy-Item "$src/*.ps1" $tools
    Copy-Item "$src/queue" $tools -Recurse
    # Use a fixture plugin in place of the SDK. All authorization, Git, metadata,
    # dependency, replacement, queue and report code runs unmodified.
    Add-Content "$tools/NrfwInstall.Common.ps1" @'
function Build-NrfwPlugins($Worktree) {
    $id = & git -C $Worktree rev-parse HEAD
    $branch = & git -C $Worktree branch --show-current
    $fixtureLine = if ($branch -like 'combo/excavation-*') { 'excavation' } else { 'public' }
    $dll = if ($fixtureLine -eq 'excavation') { "$env:LOCALAPPDATA/NRFWExcavationMode.dll" } else { "$env:LOCALAPPDATA/Fixture.dll" }
    if (Test-Path $dll) { Remove-Item -LiteralPath $dll }
    Add-Type -OutputAssembly $dll -TypeDefinition @"
using System.Reflection;
[assembly: AssemblyMetadata("GitBranch", "$branch")]
[assembly: AssemblyMetadata("GitCommit", "$id")]
[assembly: AssemblyMetadata("GitDirty", "false")]
[assembly: AssemblyMetadata("NrfwLine", "$fixtureLine")]
public class Fixture {}
"@
    Get-Item $dll
}
'@
    $cli="$tools/nrfw-queue.ps1"
    foreach($id in '661','662') { & $cli -Line public -Source "t/T-$id-queue" -Ticket "T-$id" -Note "操作 $id" | Out-Null }
    $stopped=try { & "$tools/nrfw-install.ps1" -Line public -Source 't/T-669-missing' -Session manual; $false } catch { $_ -match 'T-669-missing' }
    Check $stopped 'direct installation reaches source checks without web approval'
    $wrong=try { & $cli -Line excavation -Source t/T-661-queue -Ticket T-661 -Note 'wrong'; $false } catch { $_ -match '不匹配' }
    Check $wrong 'cross-line refused'
    $node=Start-Process node.exe -ArgumentList ('"'+$tools+'/queue/server.mjs"') -WindowStyle Hidden -PassThru -RedirectStandardError "$root/node.err"
    $entry="$env:LOCALAPPDATA/NRFW/queue/desktop.json"
    for ($i=0; $i -lt 80 -and !(Test-Path $entry); $i++) { Start-Sleep -Milliseconds 100 }
    Check (Test-Path $entry) "server startup $(Get-Content "$root/node.err")"
    $origin,$secret=(Get-Content $entry -Raw|ConvertFrom-Json).url -split '/#'
    $headers=@{Origin=$origin;Authorization="Bearer $secret"}
    Check ((Invoke-WebRequest "$origin/state" -NoProxy -SkipHttpErrorCheck).StatusCode -eq 403) 'unauthenticated read'
    $fake = @{origin=$origin;key=('a'*64)} | ConvertTo-Json -Compress
    $result = $fake | & pwsh -NoProfile -NonInteractive -File "$tools/queue/worker.ps1"
    Check ($LASTEXITCODE -ne 0 -and ($result -join ' ') -match 'FAIL:') 'independent worker refused'
    . "$tools/NrfwInstall.Tree.ps1"
    Check ((ConvertFrom-NrfwTicketDependencies T-777 @('- 依赖：T-778')) -eq 'T-778') 'list dependency'
    $ids=@((Api state).items.id)
    $batch=Api preview @{line='public';ids=$ids}
    & $cli -Line public -Source t/T-661-queue -Ticket T-661 -Note '更新' | Out-Null
    $denied=try { Api confirm @{id=$batch.id};$false } catch { $_.Exception.Response.StatusCode -eq 409 }
    Check $denied 'changed selection invalidates approval'
    $ids=@((Api state).items.id)
    Check ($ids.Count -eq 2) 'replace rather than duplicate'
    . "$tools/NrfwInstall.Common.ps1"
    . "$tools/NrfwQueue.ps1"
    $queueItems=@(Read-NrfwRequests)
    $baseId = & git -C $repo rev-parse main
    $choice = @{line='public';base=$baseId;items=@($queueItems[0])}
    $blocked=try { Assert-NrfwSelection $choice $queueItems[1].commit ''; $false } catch { $_ -match '一起勾选' }
    Check $blocked 'unselected commit in build'
    FixtureGit @('worktree','add','-q','-b','t/T-667-next',"$root/667",'main')
    FixtureGit @('-C',"$root/667",'commit','-qm','T-667: first','--allow-empty')
    $carried = & git -C $repo rev-parse t/T-667-next
    FixtureGit @('-C',"$root/667",'commit','-qm','T-667: middle','--allow-empty')
    $middle = & git -C $repo rev-parse t/T-667-next
    FixtureGit @('-C',"$root/667",'commit','-qm','T-667: latest','--allow-empty')
    $blocked=try { Assert-NrfwSelection $choice $middle $carried; $false } catch { $_ -match 'T-667' }
    Check $blocked 'intermediate revision of an unselected carried ticket'
    $batch=Api preview @{line='public';ids=$ids}
    PutFile "$env:LOCALAPPDATA/reject" ''
    Api confirm @{id=$batch.id} | Out-Null
    $state=AwaitJob
    Check (!$state.job.success -and $state.job.stage -match '验证失败' -and !$state.slots.public -and $state.items.Count -eq 2) "failed gate $($state.job.tail)"
    Remove-Item -LiteralPath "$env:LOCALAPPDATA/reject"
    $denied=try { Api confirm @{id=$batch.id};$false } catch { $_.Exception.Response.StatusCode -eq 409 }
    Check $denied 'approval replay'
    $batch=Api preview @{line='public';ids=$ids}
    & $cli -Line public -Source t/T-663-queue -Ticket T-663 -Note '下次' | Out-Null
    Api confirm @{id=$batch.id} | Out-Null
    $state=AwaitJob
    Check $state.job.success "automatic installation $($state.job.tail)"
    Check ($state.slots.public.notes.Count -eq 2 -and $state.items.Count -eq 1 -and $state.items[0].ticket -eq 'T-663') 'new arrival waits'
    Check ((Test-Path "$public/Mods/Fixture.dll") -and !$state.slots.excavation) 'separate targets'
    & $cli -Line public -Ticket T-663 -Withdraw | Out-Null
    Check (!(Api state).items.Count) 'withdraw'
    $first=$state.slots.public.commit
    & $cli -Line public -Source t/T-663-queue -Ticket T-663 -Note '新一轮' | Out-Null
    $batch=Api preview @{line='public';ids=@((Api state).items.id)}
    Api confirm @{id=$batch.id} | Out-Null
    $state=AwaitJob
    Check ($state.job.success -and $state.slots.public.notes.Count -eq 3) "retain old notes $($state.job.tail)"
    FixtureGit @('merge-base','--is-ancestor',$first,$state.slots.public.commit)
    PutFile "$env:LOCALAPPDATA/NRFW/offline-db/MethodAddressToToken.db" 'fixture'
    & $cli -Line excavation -Source x/T-664-queue -Ticket T-664 -Note '挖掘版' | Out-Null
    $batch=Api preview @{line='excavation';ids=@((Api state).items.id)}
    Api confirm @{id=$batch.id} | Out-Null
    $state=AwaitJob
    Check ($state.job.success -and $state.slots.excavation.notes.Count -eq 1 -and $state.slots.public.notes.Count -eq 3) "excavation $($state.job.tail)"
    PutFile "$root/excavation/src/CrucibleUnlock/CrucibleUnlock.csproj" '<Project><PropertyGroup><Version>1.0.1</Version></PropertyGroup></Project>'
    PutFile "$root/excavation/docs/tickets/T-665.md" '- 线为 excavation，版本升级'
    FixtureGit @('-C',"$root/excavation",'add','.')
    FixtureGit @('-C',"$root/excavation",'commit','-qm','T-665: version')
    & $cli -Line excavation -Source excavation -Ticket T-665 -Note '保留上一轮' | Out-Null
    $batch=Api preview @{line='excavation';ids=@((Api state).items.id)}
    Api confirm @{id=$batch.id} | Out-Null
    $state=AwaitJob
    $version=& git -C $repo show "$($state.slots.excavation.commit):src/CrucibleUnlock/CrucibleUnlock.csproj"
    Check ($state.job.success -and $state.slots.excavation.notes.Count -eq 2 -and ($version -join '') -match '1\.0\.1-combo') "version conflict $($state.job.tail)"
    Write-Host "Playtest queue tests: $passed passed"
} finally {
    if ($node -and !$node.HasExited) { $node.Kill(); $node.WaitForExit() }
    foreach($k in $old.Keys) { [Environment]::SetEnvironmentVariable($k,$old[$k]) }
    if ((Test-Path -LiteralPath $root) -and (Split-Path ([IO.Path]::GetFullPath($root))) -eq $tmp.TrimEnd('\','/') -and
        (Split-Path $root -Leaf) -match '^nrfw-queue-[a-f0-9-]+$') {
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
