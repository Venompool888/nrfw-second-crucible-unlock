$ErrorActionPreference = 'Stop'
$sourceTools = Join-Path $PSScriptRoot '../tools'
$root = Join-Path ([IO.Path]::GetTempPath()) ('nrfw-test-' + [guid]::NewGuid())
$repo = Join-Path $root 'repo'
$tree = Join-Path $root 'test worktree'
$tools = Join-Path $tree 'tools'
$public = Join-Path $root 'original library/steamapps/common/NoRestForTheWicked'
$excavation = Join-Path $root 'excavation library/steamapps/common/NoRestForTheWicked'
$publicManifest = "$root/original library/steamapps/appmanifest_1371980.acf"
$copyManifest = "$root/excavation library/steamapps/appmanifest_1371980.acf"
$copyMarker = "$excavation/NRFW-COPY.json"
$assetDir = 'NoRestForTheWicked_Data/StreamingAssets'
$oldLocalAppData = $env:LOCALAPPDATA
$oldLinesConfig = $env:NRFW_LINES_CONFIG
$config = Join-Path $root 'settings/lines.json'
$install = "$tools/nrfw-install.ps1"
$status = "$tools/nrfw-status.ps1"
$copy = "$tools/nrfw-excavation-copy.ps1"
$script:passed = 0
function Assert($condition, [string]$message) {
    if (-not $condition) { throw "FAIL: $message" }
    $script:passed++
}
function Reject([scriptblock]$action, [string]$pattern) {
    $reason = try { & $action | Out-Null } catch { $_.Exception.Message }
    Assert ($reason -match $pattern) "expected rejection /$pattern/, got '$reason'"
}
function Put([string]$path, [string]$text) {
    [IO.Directory]::CreateDirectory((Split-Path -Parent $path)) | Out-Null
    [IO.File]::WriteAllText($path, $text)
}
function Fixture([string]$path, [string]$name, [string]$line, [string]$branch, [string]$version, [string]$dirty = 'false', [string]$buildCommit = $commit, [string]$author = 'Fixture author') {
    [IO.Directory]::CreateDirectory((Split-Path -Parent $path)) | Out-Null
    $lineAttribute = if ($line) { "[assembly: AssemblyMetadata(`"NrfwLine`", `"$line`")]" }
    $metadata = if ($branch) { "[assembly: AssemblyMetadata(`"GitBranch`", `"$branch`")]`n[assembly: AssemblyMetadata(`"GitCommit`", `"$buildCommit`")]" }
    Add-Type -OutputAssembly $path -TypeDefinition @"
using System;
using System.Reflection;
$metadata
$lineAttribute
[assembly: AssemblyMetadata("GitDirty", "$dirty")]
[assembly: MelonLoader.MelonInfo(typeof($name), "$name", "$version", "$author")]
namespace MelonLoader { public class MelonInfoAttribute : Attribute {
    public MelonInfoAttribute(Type t, string name, string version, string author) { }
} }
public class $name { }
"@
}
function FixtureGit([string]$At, [string[]]$GitArgs) {
    $out = & git -C $At @GitArgs 2>&1
    if ($LASTEXITCODE) { throw "Fixture git failed: $($GitArgs -join ' '): $out" }
    $out
}
try {
    $env:LOCALAPPDATA = Join-Path $root 'appdata'
    $env:NRFW_LINES_CONFIG = $null
    [IO.Directory]::CreateDirectory($repo) | Out-Null
    FixtureGit $repo @('init', '-b', 'main') | Out-Null
    FixtureGit $repo @('config', 'user.name', 'NRFW Fixture')
    FixtureGit $repo @('config', 'user.email', 'fixture@example.invalid')
    FixtureGit $repo @('config', 'commit.gpgsign', 'false')
    FixtureGit $repo @('commit', '--allow-empty', '-m', 'Baseline') | Out-Null
    FixtureGit $repo @('branch', 'excavation')
    FixtureGit $repo @('worktree', 'add', '-b', 't/T-021-test', $tree) | Out-Null
    Put "$tree/tracked.txt" 'tracked original'
    FixtureGit $tree @('add', 'tracked.txt')
    FixtureGit $tree @('commit', '-m', 'T-021: fixture ticket') | Out-Null
    $older = FixtureGit $tree @('rev-parse', '--short', 'HEAD')
    FixtureGit $repo @('commit', '--allow-empty', '-m', 'T-042 + T-043: already on main') | Out-Null
    FixtureGit $tree @('merge', '--no-ff', '-m', 'sync latest main (T-042 + T-043)', 'main') | Out-Null
    FixtureGit $repo @('switch', 'excavation') | Out-Null
    FixtureGit $repo @('commit', '--allow-empty', '-m', 'Excavation baseline') | Out-Null
    FixtureGit $repo @('branch', 't/T-047-dig')
    FixtureGit $repo @('commit', '--allow-empty', '-m', 'T-047: excavation-only commit') | Out-Null
    FixtureGit $tree @('update-ref', 'refs/heads/t/T-047-dig', 'excavation')
    FixtureGit $tree @('update-ref', 'refs/heads/t/T-049-stale', 'excavation')
    FixtureGit $tree @('commit', '--allow-empty', '-m', 'T-099: later than the build') | Out-Null
    FixtureGit $repo @('switch', 'main') | Out-Null
    $commit = FixtureGit $repo @('rev-parse', '--short', 'main')
    $digCommit = FixtureGit $repo @('rev-parse', '--short', 'excavation')
    [IO.Directory]::CreateDirectory($tools) | Out-Null
    Copy-Item "$sourceTools/NrfwInstall.*.ps1", "$sourceTools/nrfw-*.ps1" -Destination $tools
    . "$tools/NrfwInstall.Common.ps1"
    . "$tools/NrfwInstall.Status.ps1"
    $cfg = @{
        public = @{ gameRoot = $public; backupRoot = "$root/backups/public" }
        excavation = @{ gameRoot = $excavation; backupRoot = "$root/backups/excavation" }
    }
    Put $config ($cfg | ConvertTo-Json)
    Reject { Read-NrfwLines $config } 'public.*appmanifest_1371980\.acf'
    Put $publicManifest '"buildid" "101"'
    Reject { Read-NrfwLines $config } 'excavation.*appmanifest_1371980\.acf'
    Put $copyManifest '"buildid" "101"'
    $badConfig = "$root/settings/bad.json"
    $bad = Read-NrfwLines $config
    $bad.public.backupRoot = Join-Path (Split-Path -Parent $public) 'Game-backups'
    Put $badConfig ($bad | ConvertTo-Json)
    Reject { Read-NrfwLines $badConfig } 'public.*common'
    $bad = Read-NrfwLines $config
    $bad.excavation.gameRoot = Join-Path (Split-Path -Parent $public) 'Nested/steamapps/common/NoRestForTheWicked'
    Put $badConfig ($bad | ConvertTo-Json)
    Reject { Read-NrfwLines $badConfig -Create } 'public.*common'
    $bad.excavation.gameRoot = "$root/not a Steam library/Game"
    Put $badConfig ($bad | ConvertTo-Json)
    Reject { Read-NrfwLines $badConfig -Create } 'steamapps.*common'
    Put "$env:LOCALAPPDATA/NRFW/nrfw-lines.json" ($cfg | ConvertTo-Json)
    Assert ((& $status | Out-String) -match 'No recorded installation') 'shared LocalAppData default'
    $env:NRFW_LINES_CONFIG = "$root/bad-lines.json"
    Reject { & $status } 'nrfw-lines.example.json'
    Assert ((& $status -LinesConfig $config | Out-String) -match 'No recorded installation') 'explicit config overrides environment'
    $env:NRFW_LINES_CONFIG = $config
    Put "$public/NoRestForTheWicked.exe" 'fake game v1'
    Put "$public/MelonLoader/Latest.log" 'old loader run'
    Put "$public/Mods/Other.dll" 'third-party placeholder'
    Put "$public/UserData/MelonPreferences.cfg" 'preinstall'
    Put "$public/UserData/DemoCoreSettings.json" '{}'
    Put "$public/$assetDir/game.bin" 'game asset'
    Put "$public/version.dll" 'loader v1'
    Fixture "$root/first/DemoCore.dll" DemoCore public main '1.0.0'
    Fixture "$root/first/DemoOld.dll" DemoOld public main '1.0.0'
    Fixture "$root/second/DemoCore.dll" DemoCore '' main '2.0.0'
    Fixture "$root/dig/DemoDig.dll" DemoDig excavation excavation '1.1.0' 'false' $digCommit
    Fixture "$root/legacy-dig/LegacyDig.dll" LegacyDig '' 't/T-047-dig' '1.1.0' 'false' $digCommit
    Fixture "$root/dirty/Dirty.dll" Dirty public main '1.0.1' 'true'
    Fixture "$root/unknown/Unknown.dll" Unknown '' 't/T-021-test' '1.0.0' 'false' 'unknown'
    Assert ((Get-NrfwWorktree 't/T-021-test') -eq ($tree -replace '\\', '/')) 'resolve fixture linked worktree'
    Assert ((Get-NrfwSourceLine 't/T-021-test') -eq 'public' -and (Get-NrfwSourceLine 't/T-047-dig') -eq 'excavation' -and (Get-NrfwSourceLine 'x/example') -eq 'excavation' -and (Get-NrfwSourceLine 'combo/20261202-1') -eq 'public') 'infer explicit and ancestry-based lines'
    $unknown = Get-NrfwManifest public 't/T-021-test' "$root/unknown"
    Assert ($unknown.commit -eq 'unknown' -and ($unknown.tickets -join ',') -eq 'T-021,T-099') 'unknown identity stays unknown; sync merge tickets excluded'
    Fixture "$root/older/Older.dll" Older '' 't/T-021-test' '1.0.0' 'false' $older
    Assert (((Get-NrfwManifest public 't/T-021-test' "$root/older").tickets -join ',') -eq 'T-021') 'artifacts omit later tickets'
    Fixture "$root/stale/Stale.dll" Stale '' 't/T-049-stale' '1.0.0' 'false' $older
    $evidence = @(Get-NrfwManifest public 't/T-049-stale' "$root/stale" 3>&1)
    Assert ($evidence.Count -eq 2 -and $evidence[0].Message -match 'not an ancestor' -and ($evidence[1].tickets -join ',') -eq 'T-021') 'diverged ref warns and uses the artifact commit for line and tickets'
    Fixture "$root/gone/Gone.dll" Gone '' 't/T-021-gone' '1.0.0' 'false' $older
    $evidence = @(Get-NrfwManifest public 't/T-021-gone' "$root/gone" 3>&1)
    Assert ($evidence.Count -eq 2 -and $evidence[0].Message -match 'ref.*not found' -and ($evidence[1].tickets -join ',') -eq 'T-021') 'known artifact commit works even after source branch disappears'
    & {
        function Build-NrfwPlugins($Worktree) {
            Put "$Worktree/src/changed-by-build.txt" 'dirty after build'
            Get-Item "$root/unknown/Unknown.dll"
        }
        Put "$tree/backups/note.txt" 'local backup'
        Assert (-not @(Get-NrfwWorktreeChanges $tree).Count) 'untracked backups and tooling are not dirty'
        Put "$tree/tracked.txt" 'tracked changed'
        Reject { Get-NrfwManifest public 't/T-021-test' '' } 'is dirty'
        FixtureGit $tree @('restore', 'tracked.txt')
        foreach ($path in 'src/sample.txt', 'Directory.Build.custom', 'nested/a.props', 'nested/a.targets', 'a.sln', 'nested/a.csproj') {
            Put "$tree/$path" 'untracked build input'
            Assert (@(Get-NrfwWorktreeChanges $tree).Count -eq 1) "dirty build input: $path"
            Remove-Item -LiteralPath "$tree/$path"
        }
        Reject { Get-NrfwManifest public 't/T-021-test' '' } 'changed during build'
        Remove-Item -LiteralPath "$tree/src/changed-by-build.txt"
        Assert ((Get-NrfwManifest public 't/T-021-test' '' -AllowDirty).dirty) 'post-build change is recorded with -AllowDirty'
    }

    Assert (((Get-NrfwTickets 'combo/t041-t062-t063' @('T-012: sample', 'T-041: duplicate')) -join ',') -eq 'T-012,T-041,T-062,T-063') 'legacy combo and commit titles'
    Assert (((Get-NrfwTickets 'combo/20261202-1' @('T-066: sample and T-021')) -join ',') -eq 'T-021,T-066') 'dated combo uses only commit titles'
    Assert (Test-NrfwGameRunning $public @([pscustomobject]@{ Path = "$public/bin/game.exe" })) 'process under target'
    Assert (Test-NrfwGameRunning $public @([pscustomobject]@{ Path = $null })) 'unknown process path blocks'
    Assert (-not (Test-NrfwGameRunning $public @([pscustomobject]@{ Path = "$public-other/NoRestForTheWicked.exe" }))) 'sibling path does not match'
    Reject { Assert-NrfwGameStopped $public @([pscustomobject]@{ Path = "$public/NoRestForTheWicked.exe" }) } 'running'
    Reject { Assert-NrfwLine public @{ line = 'excavation' } @() } 'state line'
    $rules = Get-NrfwRefreshRules
    Assert ($rules.dirs -contains 'Mods' -and $rules.dirs -contains 'UserData' -and $rules.files -contains 'steam_appid.txt') 'refresh exclusions'
    $parent = Split-Path -Parent $public
    $beforeFiles = @(Get-ChildItem -LiteralPath $parent -File -Force).Name -join ';'
    $lock = Enter-NrfwGameLock $public
    try { Reject { Enter-NrfwGameLock $public } 'busy' } finally { $lock.Dispose() }

    Remove-Item -LiteralPath $copyManifest
    & $copy -Create -LinesConfig $config | Out-Null
    Assert ((Get-Content $copyManifest -Raw) -eq (Get-Content $publicManifest -Raw)) 'create copies Steam manifest'
    $identity = Read-NrfwJson $copyMarker
    Assert ($identity.source -eq (Get-NrfwFullPath $public) -and $identity.createdUtc -and $identity.appid -eq '1371980') 'create records copy identity'
    $swapped = "$root/settings/swapped.json"
    Put $swapped (@{ public = $cfg.excavation; excavation = $cfg.public } | ConvertTo-Json)
    Reject { & $copy -Refresh -LinesConfig $swapped } 'source.*NRFW-COPY'
    Reject { & $install -Line public -ArtifactsDir "$root/first" -Session a -LinesConfig $swapped } 'NRFW-COPY'
    Remove-Item -LiteralPath $copyMarker
    Reject { & $copy -Refresh -LinesConfig $config } 'target.*NRFW-COPY'
    Put "$excavation/probe.bin" 'only in existing copy'
    & $copy -Adopt -LinesConfig $config | Out-Null
    Assert ((Read-NrfwJson $copyMarker).source -eq (Get-NrfwFullPath $public) -and (Get-Content "$excavation/probe.bin" -Raw) -eq 'only in existing copy') 'adopt registers without mirroring'
    $identity.source = "$root/invalid source"
    Write-NrfwJson $copyMarker $identity
    Reject { & $copy -Refresh -LinesConfig $config } 'marker.*source'
    & $copy -Adopt -LinesConfig $config | Out-Null
    Assert ((Get-Content "$excavation/NoRestForTheWicked.exe" -Raw) -eq 'fake game v1') 'created full copy'
    Assert ((Get-Content "$excavation/steam_appid.txt" -Raw).Trim() -eq '1371980') 'copy AppID'
    $lnk = (New-Object -ComObject WScript.Shell).CreateShortcut("$excavation\NRFW 挖掘版.lnk")
    Assert ($lnk.TargetPath -eq "$excavation\NoRestForTheWicked.exe" -and $lnk.WorkingDirectory -eq $excavation) 'shortcut targets the copy'
    Reject { & $copy -Create -LinesConfig $config } 'not empty'
    Fixture "$public/Mods/NRFWEchoCombo.dll" EchoCombo '' '' '0.9.0' 'false' 'unknown' 'NRFW research'
    Fixture "$public/Mods/CrucibleUnlock.dll" OldCore '' '' '0.9.0' 'false' 'unknown' 'NRFW research'
    Fixture "$public/Mods/DemoCore.dll" DemoCore '' '' '0.9.0' 'false' 'unknown' 'NRFW research'
    Fixture "$public/Mods/RenamedBowgun.dll" RenamedBowgun '' '' '0.3.3' 'false' 'unknown' 'NRFW research'
    Fixture "$public/Mods/NRFWTrainer.dll" NRFWTrainer '' '' '1.0.0' 'false' 'unknown' 'nrfwmods'
    $baselineStatus = & $status | Out-String
    $baselineText = (@($baselineStatus) -join "`n")
Assert ($baselineText -match 'Extra NRFW DLLs:(?:[^\n]|\n    )*?NRFWEchoCombo\.dll' -and $baselineText -notmatch 'NRFWTrainer\.dll') 'status sees legacy NRFW but not third-party NRFWTrainer'
    Reject { & $install -Line public -ArtifactsDir "$root/dig" -Session a -LinesConfig $config } 'NrfwLine'
    Reject { & $install -Line public -ArtifactsDir "$root/legacy-dig" -Session a -LinesConfig $config } 'does not belong'
    Reject { & $install -Line public -ArtifactsDir "$root/missing" -Session a -LinesConfig $config } 'ArtifactsDir'
    Reject { & $install -Line public -ArtifactsDir "$root/dirty" -Session a -LinesConfig $config } 'Dirty build metadata'
    Assert ((Get-NrfwManifest public main "$root/dirty" -AllowDirty).dirty) 'dirty override stays visible in manifest'
    Reject { & $install -Line public -ArtifactsDir "$root/first" -Session '' } 'Session'
    $first = & $install -Line public -ArtifactsDir "$root/first" -Session a
    Assert ((@(Get-ChildItem -LiteralPath $parent -File -Force).Name -join ';') -eq $beforeFiles) 'installation leaves game parent untouched'
    Assert ((Get-ChildItem "$env:LOCALAPPDATA/NRFW/locks" -File).Count -eq 2) 'per-game locks live in LocalAppData'
    foreach ($legacy in 'DemoCore.dll', 'CrucibleUnlock.dll', 'NRFWEchoCombo.dll', 'RenamedBowgun.dll') {
        Assert ((Test-Path "$first/Mods/$legacy") -and ($legacy -eq 'DemoCore.dll' -or -not (Test-Path "$public/Mods/$legacy"))) "first install archives legacy $legacy"
    }
    Assert ((Test-Path "$public/Mods/NRFWTrainer.dll") -and -not (Test-Path "$first/Mods/NRFWTrainer.dll")) 'NRFW prefix alone does not retire third-party DLL'
    $state = Read-NrfwState $public
    Assert ($state.line -eq 'public' -and $state.current.dlls.Count -eq 2 -and $state.current.ref -eq 'main') 'first install state round trip'
    Assert ($state.current.dlls[0].version -eq '1.0.0' -and $state.current.dlls[0].commit -eq $commit -and $state.current.dirty -eq $false) 'PE plugin metadata persisted'
    Assert ((Test-Path "$first/UserData/DemoCoreSettings.json") -and (Test-Path "$first/MelonLoader/Latest.log")) 'settings and logs backed up'
    Reject { & $install -Line public -ArtifactsDir "$root/second" -Session b -LinesConfig $config } 'session a.*public'
    Assert ((Read-NrfwState $public).current.session -eq 'a') 'rejected install changes nothing'
    $dig = & $install -Line excavation -ArtifactsDir "$root/dig" -Session b -LinesConfig $config
    Assert ((Read-NrfwState $excavation).current.session -eq 'b') 'other line slot independent'
    Copy-Item "$root/first/DemoOld.dll" "$public/Mods/Floater.dll"
    Put "$excavation/UserData/preserve.json" 'copy-only'
    Put "$excavation/$assetDir/config_overrides.csv" 'copy override'
    Put "$excavation/version.dll" 'copy loader'
    Put "$excavation/obsolete.bin" 'obsolete'
    Put "$public/NoRestForTheWicked.exe" 'fake game v2 updated'
    Put "$public/SteamUpdate.bin" 'update'
    Put $publicManifest '"buildid" "102"'
    Put "$public/steam_appid.txt" 'not the copy setting'
    Put "$public/MelonLoader/Latest.log" 'new source log'
    Put "$public/UserData/DemoCoreSettings.json" '{"original":true}'
    Assert ((& $status -LinesConfig $config | Out-String) -match 'Floater\.dll[\s\S]*-Refresh|\-Refresh[\s\S]*Floater\.dll') 'status reports stray DLL and stale copy'
    & $copy -Refresh -LinesConfig $config | Out-Null
    Assert ((Get-Content $copyManifest -Raw) -eq (Get-Content $publicManifest -Raw) -and (Test-Path -LiteralPath $copyMarker)) 'refresh mirrors manifest and preserves marker'
    Assert ((Test-Path "$excavation/Mods/DemoDig.dll") -and -not (Test-Path "$excavation/Mods/DemoCore.dll")) 'refresh does not mirror Mods'
    Assert ((Get-Content "$excavation/UserData/preserve.json" -Raw) -eq 'copy-only' -and (Get-Content "$excavation/UserData/DemoCoreSettings.json" -Raw) -eq '{}') 'refresh keeps UserData'
    Assert ((Get-Content "$excavation/steam_appid.txt" -Raw).Trim() -eq '1371980' -and (Get-Content "$public/steam_appid.txt" -Raw) -eq 'not the copy setting') 'refresh preserves AppID and original'
    Assert (-not (Test-Path "$public/$assetDir/config_overrides.csv") -and (Get-Content "$excavation/$assetDir/config_overrides.csv" -Raw) -eq 'copy override' -and (Get-Content "$excavation/version.dll" -Raw) -eq 'copy loader') 'refresh preserves target-only overrides and loader proxy'
    $sourceTotals = Get-NrfwCopyTotals $public $rules
    $copyTotals = Get-NrfwCopyTotals $excavation $rules
    Assert ($sourceTotals.bytes -eq $copyTotals.bytes -and $sourceTotals.count -eq $copyTotals.count) 'refresh totals exclude protected files'
    Assert ((Get-Content "$excavation/MelonLoader/Latest.log" -Raw) -eq 'old loader run' -and (Test-Path "$excavation/NRFW 挖掘版.lnk")) 'refresh preserves logs and shortcut'
    Assert ((Test-Path "$excavation/SteamUpdate.bin") -and -not (Test-Path "$excavation/obsolete.bin")) 'refresh mirrors only game files'
    Remove-Item "$public/NoRestForTheWicked_Data" -Recurse
    & $copy -Refresh -LinesConfig $config | Out-Null
    Assert ((Get-Content "$excavation/$assetDir/config_overrides.csv" -Raw) -eq 'copy override' -and -not (Test-Path "$excavation/$assetDir/game.bin")) 'refresh keeps only the override even when its parent is absent in original'

    $next = & $install -Line public -ArtifactsDir "$root/second" -Session b -Force -LinesConfig $config
    $state = Read-NrfwState $public
    Assert ($state.current.overwrote.session -eq 'a' -and $state.history[0].session -eq 'a') 'forced install records overwritten slot'
    Assert ((Test-Path "$next/Mods/Floater.dll") -and (Test-Path "$next/Mods/DemoOld.dll") -and -not (Test-Path "$public/Mods/DemoOld.dll")) 'whole set replacement backs up strays and dropped DLLs'
    Assert ((Get-Content "$public/Mods/Other.dll" -Raw) -eq 'third-party placeholder') 'foreign DLL untouched'
    Put "$public/Mods/DemoOld.dll" 'legacy no-attribute DLL'
    $plan = Get-NrfwReplacePlan $public $state $state.current.dlls
    Assert ($plan.old.name -contains 'DemoOld.dll') 'historical filenames are recognized'
    Reject { Get-NrfwReplacePlan $public $state @(@{ file = 'Other.dll' }) } 'non-NRFW'
    $clock = (Get-Date).ToString('HH:mm:ss.fff')
    $loading = "[$clock] DemoCore v2.0.0`n[$clock] by NRFW research`n"
    $play = "[$clock] [Crucible_Unlock] 2026-12-02T00:00:00.0000000Z [third-spawn] RESULT expectedNpc=42; storedNpc=42`n"
    Assert (Test-NrfwGameplay @("[$clock] [necromancy] $clock coop-sync session offline=True (Update) mode=auto")) 'coop runtime marker'
    Assert (Test-NrfwGameplay @("[$clock] [Bowgun_Audio_Sync] [bowgun-repair] utc=2026-12-02T00:00:00Z HERO entity=42")) 'bowgun hero runtime marker'
    Assert (Test-NrfwGameplay @("[$clock] [NRFW_World_Events_Director] [world-events] new Quantum simulation detected; session baselines reset")) 'excavation runtime marker'
    Assert (-not (Test-NrfwGameplay @("[$clock] [NRFW_Third_Person_Camera] READY: press F8 in gameplay to toggle Gameplay <-> ThirdPerson."))) 'startup ready is not gameplay'
    $log = "$public/MelonLoader/Latest.log"
    Put $log $loading
    Reject { & $status -MarkPlaytested -Line public $log -LinesConfig $config } 'gameplay'
    Put $log ($loading + "[$clock] [DemoCore] [nrfw-build] plugin=DemoCore version=2.0.0 line=public branch=main commit=deadbad dirty=false built=2026-12-02T00:00:00Z`n" + $play)
    Assert ((& $status -LinesConfig $config | Out-String) -match 'MISMATCH') 'wrong banner commit detected'
    Reject { & $status -MarkPlaytested -Line public $log -LinesConfig $config } 'match'
    Put $log ($loading + $play)
    Put "$public/MelonLoader/Logs/session.log" ($loading + $play)
    [IO.File]::SetLastWriteTimeUtc("$public/MelonLoader/Logs/session.log", [IO.File]::GetLastWriteTimeUtc($log))
    Put "$excavation/MelonLoader/Latest.log" "[$clock] [DemoDig] [nrfw-build] plugin=DemoDig version=1.1.0 line=excavation branch=excavation commit=$digCommit dirty=false built=2026-12-02T00:00:00Z`n"
    $view = & $status -Html "$root/settings/status.html" -LinesConfig $config
    Assert (($view -join "`n") -match 'public +\| +excavation' -and ($view -join "`n") -match '1 launch\(es\); gameplay: yes' -and ($view -join "`n") -match 'DemoDig 1.1.0.* OK') 'side by side log status, banner and archived Latest deduplication'
    Assert ((Get-Content "$root/settings/status.html" -Raw) -match '未隔离') 'HTML includes same report'
    & $status -Html | Out-Null
    Assert (Test-Path "$env:LOCALAPPDATA/NRFW/nrfw-status.html") 'optional HTML path defaults to LocalAppData'
    Assert ((Get-NrfwDisplayWidth 'A中한カＢ') -eq 9 -and @($view | Where-Object { $_ -notlike 'HTML written:*' } | ForEach-Object { Get-NrfwDisplayWidth (($_ -split ' \| ', 2)[0]) } | Sort-Object -Unique).Count -eq 1) 'display-width alignment for CJK and fullwidth'
    $view | Write-Output
    & $status -MarkPlaytested -Line public $log -LinesConfig $config | Out-Null
    Assert ((Read-NrfwState $public).current.playtested.log -like '*Latest.log') 'playtest mark saved'
    $again = & $install -Line public -Source main -ArtifactsDir "$root/second" -Session c -LinesConfig $config
    Assert ((Read-NrfwState $public).current.session -eq 'c' -and (Test-Path "$again/rollback.ps1")) 'played slot permits another session'
    Put "$public/UserData/MelonPreferences.cfg" 'changed after installing'
    Reject { & "$again/rollback.ps1" -Session '' } 'Session'
    Reject { & "$again/rollback.ps1" -Session rollback-owner } 'session c.*public'
    $backupRecord = Read-NrfwJson "$again/installation.json"
    Assert ($backupRecord.primaryInstaller -eq (Get-NrfwFullPath "$repo/tools/nrfw-install.ps1") -and $backupRecord.originalInstaller -like '*test worktree*') 'rollback records main checkout and original paths'
    [IO.Directory]::CreateDirectory("$repo/tools") | Out-Null
    Copy-Item "$tools/*.ps1" "$repo/tools"
    Move-Item -LiteralPath $install -Destination "$install.off"
    & "$again/rollback.ps1" -Session rollback-owner -Force | Out-Null
    Move-Item -LiteralPath "$install.off" -Destination $install
    Assert ((Read-NrfwState $public).current.overwrote.session -eq 'c') 'forced rollback takes caller session and records prior occupant'
    Assert ((Get-Content "$public/UserData/MelonPreferences.cfg" -Raw) -eq 'preinstall') 'rollback restores preferences'
    $state = Read-NrfwState $public
    Assert ($state.current.action -eq 'rollback' -and $state.current.dlls.file -contains 'DemoOld.dll' -and $state.history[0].session -eq 'c') 'rollback records exact snapshot, including a legacy stray'
    & $install -Rollback $next -Session rollback-owner -Force -LinesConfig $config | Out-Null
    Assert ((Test-Path "$public/Mods/DemoOld.dll") -and (Test-Path "$public/Mods/Floater.dll")) 'older snapshot restores archived DLLs'
    & $install -Rollback $dig -Session b -LinesConfig $config | Out-Null
    Assert (-not (Test-Path "$excavation/Mods/DemoDig.dll") -and (Test-Path "$excavation/Mods/Other.dll")) 'rollback first install preserves foreign DLL'
    Assert (-not (Assert-NrfwSlot (Read-NrfwState $excavation) 'new-session')) 'an empty rollback does not tie up the slot'
    "PASS: $script:passed NRFW pipeline assertions, 0 failed (temporary game directories)."
} finally {
    $env:LOCALAPPDATA = $oldLocalAppData
    $env:NRFW_LINES_CONFIG = $oldLinesConfig
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
