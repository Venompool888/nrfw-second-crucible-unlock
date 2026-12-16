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
$oldUserProfile = $env:USERPROFILE
$fakeProfile = Join-Path $root 'profile'
$localLow = Join-Path $fakeProfile 'AppData/LocalLow'
$publicSave = Join-Path $localLow 'Moon Studios/NoRestForTheWicked/DataStore'
$digSave = Join-Path $root 'excavation library/DataStore'
$csv = "$excavation/$assetDir/config_overrides.csv"
$pluginConfig = "$excavation/UserData/NRFWExcavationMode.json"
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
    $env:USERPROFILE = $fakeProfile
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
    Copy-Item "$sourceTools/NrfwInstall.*.ps1", "$sourceTools/NrfwGameplay.ps1", "$sourceTools/NrfwTicketSnapshot.ps1", "$sourceTools/NrfwEnv.ps1", "$sourceTools/nrfw-install.ps1", "$sourceTools/nrfw-status.ps1", "$sourceTools/nrfw-excavation-copy.ps1" -Destination $tools
    . "$tools/NrfwEnv.ps1"
    $shortPath = Get-NrfwShortPath
    $gitDir = Split-Path -Parent (Get-Command git -CommandType Application | Select-Object -First 1).Source
    Assert ($shortPath.Length -lt 2000 -and ($shortPath -split [IO.Path]::PathSeparator) -contains $gitDir) 'short build PATH has ample cmd.exe headroom and contains git'
    foreach ($line in 'public', 'excavation') {
        Put "$tools/ticket-snapshots/$line.json" (@{ schemaVersion=1; line=$line; updatedUtc='2026-12-02T00:00:00Z'; tickets=@() } | ConvertTo-Json)
    }
    . "$tools/NrfwInstall.Common.ps1"
    . "$tools/NrfwInstall.Transaction.ps1"
    . "$tools/NrfwInstall.Status.ps1"
    # Resolve this dotnet shim before shortening PATH. Inspect the actual child environment.
    $probe = Join-Path $root 'build probe'
    Put "$probe/src/Probe.csproj" '<Project />'
    Put "$probe/src/bin/Release/Probe.dll" 'fixture output'
    Put "$probe/shim/dotnet.cmd" '@echo off
if "%1"=="nested" (echo %~f0>nested-sdk.txt & exit /b 0)
set PATH>child-path.txt
set DOTNET_ADD_GLOBAL_TOOLS_TO_PATH>child-tools.txt
if exist fail-build exit /b 1
call dotnet nested
exit /b %errorlevel%'
    $callerPath = $env:PATH
    $callerTools = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
    try {
        $env:PATH = (Join-Path $probe shim) + ';' + $callerPath
        $probePath = $env:PATH
        $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'true'
        $expectedPath = Get-NrfwShortPath -Extra (Join-Path $probe shim)
        Build-NrfwPlugins $probe | Out-Null
        Assert ((Get-Content "$probe/nested-sdk.txt").Trim() -eq (Join-Path $probe 'shim/dotnet.cmd')) 'nested task finds the selected SDK by name'
        Assert ((Get-Content "$probe/child-path.txt") -contains "PATH=$expectedPath" -and (Get-Content "$probe/child-tools.txt") -eq 'DOTNET_ADD_GLOBAL_TOOLS_TO_PATH=false') 'build child receives only short PATH and disables global tools'
        Assert ($env:PATH -ceq $probePath -and $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -ceq 'true') 'successful build restores caller environment'
        Put "$probe/fail-build" ''
        Reject { Build-NrfwPlugins $probe } 'Build failed'
        Assert ($env:PATH -ceq $probePath -and $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH -ceq 'true') 'failed build restores caller environment'
    } finally {
        $env:PATH = $callerPath
        $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $callerTools
    }
    # T-208: only complete, unmodified outputs of the same clean worktree
    # can be reused. A receipt never supplies file paths to the installer.
    & {
        . "$tools/NrfwInstall.Build.ps1"
        $sample = "$root/clean build"
        FixtureGit $root @('init','-b','main',$sample) | Out-Null
        $sdk = "$sample/.dotnet/dotnet.exe"
        Put $sdk 'fixture'
        Put "$sample/.dotnet/sdk/6/MSBuild.dll" 'fixture'
        Put "$sample/.gitignore" "vendor/`n.dotnet/`n.tmp/`n**/bin/`ntools/`n"
        Put "$sample/vendor/refs/Example.dll" 'reference'
        Put "$sample/vendor/generated/Game.dll" 'generated'
        foreach ($name in 'One','Two') {
            Put "$sample/src/$name/$name.csproj" "<Project><PropertyGroup><AssemblyName>Mod$name</AssemblyName></PropertyGroup></Project>"
        }
        FixtureGit $sample @('add','.')
        FixtureGit $sample @('-c','user.name=Fixture','-c','user.email=fixture','-c','commit.gpgsign=false','commit','-m','Build') | Out-Null
        $sampleTip = FixtureGit $sample @('rev-parse','HEAD')
        foreach ($name in 'One','Two') {
            Fixture "$sample/src/$name/bin/Release/Mod$name.dll" "Mod$name" public main '1.0.0' 'false' $sampleTip
        }
        [void][IO.Directory]::CreateDirectory("$sample/tools")
        Copy-Item "$sourceTools/NrfwInstall.*.ps1","$sourceTools/NrfwEnv.ps1","$sourceTools/nrfw-prepare-playtest.ps1" "$sample/tools"
        $overrides = @{}
        foreach ($name in Get-NrfwBuildOverrides) {
            $overrides[$name] = [Environment]::GetEnvironmentVariable($name)
            Remove-Item -LiteralPath "Env:$name"
        }
        try {
            $projects = Get-NrfwPluginProjects $sample
            $inputs = Get-NrfwBuildInputs $sample $sdk
            $outputs = Get-NrfwFileStamps $projects.Values
            Assert ($projects.Count -eq 2 -and $inputs -and $outputs) 'clean two-plugin fixture is eligible'
            Assert (!(Test-NrfwBuildReceipt $sample $inputs $projects)) 'loose DLLs cannot authorize reuse'
            Save-NrfwBuildReceipt $sample $sdk $inputs $projects $outputs
            $slash = $sample.Replace('\','/')
            Assert (Test-NrfwBuildReceipt $slash (Get-NrfwBuildInputs $slash $sdk) $projects) 'worktree path separator is immaterial'
            FixtureGit $sample @('branch','fixture-base')
            FixtureGit $sample @('branch','--set-upstream-to=fixture-base','main') | Out-Null
            Assert (Test-NrfwBuildReceipt $sample (Get-NrfwBuildInputs $sample $sdk) $projects) 'setting upstream alone preserves build readiness'
            $prepare = "$sample/tools/nrfw-prepare-playtest.ps1"
            Reject { & $prepare -Line excavation -Source main } 'Wrong line'
            $ready = & $prepare -Line public -Source main 6>&1 | Out-String
            Assert ($ready -match "line=public source=main commit=$sampleTip plugins=2") 'preparation pins an exact source without installation config or a real SDK'
            & {
                . "$sample/tools/NrfwInstall.Common.ps1"
                $pinned = Get-NrfwManifest public main '' -ExpectedCommit $sampleTip
                Assert ($pinned.sourceCommit -eq $sampleTip -and $pinned.dlls.Count -eq 2) 'matching pin reuses both prepared DLLs'
            }
            $prev = $env:DefineConstants
            try {
                $env:DefineConstants = 'CUSTOM'
                Assert (!(Get-NrfwBuildInputs $sample $sdk)) 'custom compilation requires rebuilding'
            } finally { $env:DefineConstants = $prev }
            Put "$sample/src/New.cs" 'change'
            Assert (!(Get-NrfwBuildInputs $sample $sdk)) 'untracked changes prevent reuse'
            Reject { & $prepare -Line public -Source main } 'Cannot prepare'
            Remove-Item -LiteralPath "$sample/src/New.cs"
            Put "$sample/vendor/generated/Game.dll" 'new generated reference'
            Assert (!(Test-NrfwBuildReceipt $sample (Get-NrfwBuildInputs $sample $sdk) $projects)) 'ignored reference changes invalidate the receipt'
            $next = Get-NrfwBuildInputs $sample $sdk
            Put "$sample/.dotnet/sdk/7/MSBuild.dll" 'fixture'
            Assert ($next -cne (Get-NrfwBuildInputs $sample $sdk)) 'SDK selection changes invalidate receipt'
            Put "$sample/src/One/bin/Release/ModOne.dll" 'replacement'
            Assert (!(Test-NrfwBuildReceipt $sample $inputs $projects)) 'any replaced DLL invalidates the entire set'
            Remove-Item -LiteralPath "$sample/src/Two/bin/Release/ModTwo.dll"
            Assert (!(Get-NrfwFileStamps $projects.Values)) 'missing DLL blocks reuse'
            Save-NrfwBuildReceipt $sample $sdk $next $projects $outputs
            Assert ([IO.File]::ReadAllText("$sample/.tmp/nrfw-install-build.txt") -ceq ($inputs + $outputs)) 'changed outputs cannot be certified'
        } finally {
            foreach ($name in $overrides.Keys) { [Environment]::SetEnvironmentVariable($name,$overrides[$name]) }
        }
        Reject { Get-NrfwManifest public main $sample -Rebuild } 'requires source projects'
    }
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
    Assert ((Read-NrfwLines $config).excavation.dataStoreRoot -eq $digSave) 'default save root is next to steamapps in the copy library'
    $bad = Read-NrfwLines $config
    foreach ($forbidden in @(
        @{ path = "$localLow/elsewhere"; message = 'dataStoreRoot.*LocalLow' }
        @{ path = (Split-Path -Parent $public); message = 'dataStoreRoot.*common' }
        @{ path = (Join-Path (Split-Path -Parent $excavation) 'Saves'); message = 'dataStoreRoot.*common' }
        @{ path = "$public/Saves"; message = 'dataStoreRoot.*outside' }
        @{ path = "$excavation/Saves"; message = 'dataStoreRoot.*outside' }
        @{ path = 'relative/saves'; message = 'dataStoreRoot.*absolute' }
    )) {
        $bad.excavation.dataStoreRoot = $forbidden.path
        Put $badConfig ($bad | ConvertTo-Json)
        Reject { Read-NrfwLines $badConfig } $forbidden.message
    }
    $bad.excavation.dataStoreRoot = "$root/alternate saves"
    Put $badConfig ($bad | ConvertTo-Json)
    Assert ((Read-NrfwLines $badConfig).excavation.dataStoreRoot -eq (Get-NrfwFullPath "$root/alternate saves")) 'custom absolute save root is honored'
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
    Put "$public/UserData/NRFWEchoCombos.json" '{"schemaVersion":1}'
    Put "$public/$assetDir/game.bin" 'game asset'
    Put "$public/version.dll" 'loader v1'
    Fixture "$root/first/DemoCore.dll" DemoCore public main '1.0.0'
    Fixture "$root/first/DemoOld.dll" DemoOld public main '1.0.0'
    Fixture "$root/first/NRFWEchoCombo.dll" EchoCombo public main '0.1.0-t026.6' 'false' $commit 'NRFW research'
    Fixture "$root/second/DemoCore.dll" DemoCore '' main '2.0.0'
    Fixture "$root/dig/DemoDig.dll" DemoDig excavation excavation '1.1.0' 'false' $digCommit
    Fixture "$root/legacy-dig/LegacyDig.dll" LegacyDig '' 't/T-047-dig' '1.1.0' 'false' $digCommit
    Fixture "$root/dirty/Dirty.dll" Dirty public main '1.0.1' 'true'
    Fixture "$root/unknown/Unknown.dll" Unknown '' 't/T-021-test' '1.0.0' 'false' 'unknown'
    Assert ((Get-NrfwWorktree 't/T-021-test') -eq ($tree -replace '\\', '/')) 'resolve fixture linked worktree'
    Assert ((Get-NrfwSourceLine 't/T-021-test') -eq 'public' -and (Get-NrfwSourceLine 't/T-047-dig') -eq 'excavation' -and (Get-NrfwSourceLine 'x/example') -eq 'excavation' -and (Get-NrfwSourceLine 'combo/20261202-1') -eq 'public') 'infer explicit and ancestry-based lines'
    Fixture "$root/empty/Empty.dll" Empty public main '1.0.0' 'false' ''
    Reject { Get-NrfwManifest public main "$root/empty" } "Empty.dll.*GitCommit.*''.*PATH"
    $ticketTip = FixtureGit $tree @('rev-parse', '--short', 'HEAD')
    Fixture "$root/ticket/Ticket.dll" Ticket public 't/T-021-test' '1.0.0' 'false' $ticketTip
    Assert (((Get-NrfwManifest public 't/T-021-test' "$root/ticket").tickets -join ',') -eq 'T-021,T-099') 'matching ticket build excludes sync merge tickets'
    Fixture "$root/older/Older.dll" Older '' 't/T-021-test' '1.0.0' 'false' $older
    Assert (((Get-NrfwManifest public 't/T-021-test' "$root/older").tickets -join ',') -eq 'T-021') 'artifacts omit later tickets'
    Fixture "$root/stale/Stale.dll" Stale '' 't/T-049-stale' '1.0.0' 'false' $older
    $evidence = @(Get-NrfwManifest public 't/T-049-stale' "$root/stale" 3>&1)
    Assert ($evidence.Count -eq 2 -and $evidence[0].Message -match 'not an ancestor' -and ($evidence[1].tickets -join ',') -eq 'T-021') 'diverged ref warns and uses the artifact commit for line and tickets'
    Fixture "$root/gone/Gone.dll" Gone '' 't/T-021-gone' '1.0.0' 'false' $older
    $evidence = @(Get-NrfwManifest public 't/T-021-gone' "$root/gone" 3>&1)
    Assert ($evidence.Count -eq 2 -and $evidence[0].Message -match 'ref.*not found' -and ($evidence[1].tickets -join ',') -eq 'T-021') 'known artifact commit works even after source branch disappears'
    # T-122: a build made from the source worktree just now must carry exactly the source tip.
    & {
        function Build-NrfwPlugins($Worktree) { Get-Item "$root/older/Older.dll" }
        Reject { Get-NrfwManifest public 't/T-021-test' '' } "GitCommit.*$older.*PATH"
    }
    & {
        function Build-NrfwPlugins($Worktree) { Get-Item "$root/ticket/Ticket.dll" }
        Assert ((Get-NrfwManifest public 't/T-021-test' '').commit -like "$ticketTip*") 'fresh source build at the tip is accepted'
    }
    & {
        function Build-NrfwPlugins($Worktree) {
            Put "$Worktree/src/changed-by-build.txt" 'dirty after build'
            Get-Item "$root/ticket/Ticket.dll"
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

    Assert (((Get-NrfwTickets 'combo/t041-t062-t1063' @('T-1012: sample', 'T-041: duplicate')) -join ',') -eq 'T-041,T-062,T-1012,T-1063') 'legacy combo and commit titles'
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
    Reject { & $install -Line excavation -ArtifactsDir "$root/dig" -Session b -LinesConfig $swapped } 'NRFW-COPY'
    Remove-Item -LiteralPath $copyMarker
    Reject { & $install -Line excavation -ArtifactsDir "$root/dig" -Session b -AllowNoModePlugin } 'target.*NRFW-COPY'
    Reject { & $copy -Refresh -LinesConfig $config } 'target.*NRFW-COPY'
    Put "$excavation/probe.bin" 'only in existing copy'
    & $copy -Adopt -LinesConfig $config | Out-Null
    Assert ((Read-NrfwJson $copyMarker).source -eq (Get-NrfwFullPath $public) -and (Get-Content "$excavation/probe.bin" -Raw) -eq 'only in existing copy') 'adopt registers without mirroring'
    $identity.source = "$root/invalid source"
    Write-NrfwJson $copyMarker $identity
    Reject { & $copy -Refresh -LinesConfig $config } 'marker.*source'
    Reject { & $install -Line excavation -ArtifactsDir "$root/dig" -Session b -AllowNoModePlugin } 'marker.*source'
    & $copy -Adopt -LinesConfig $config | Out-Null
    Assert ((Get-Content "$excavation/NoRestForTheWicked.exe" -Raw) -eq 'fake game v1') 'created full copy'
    Assert ((Get-Content "$excavation/steam_appid.txt" -Raw).Trim() -eq '1371980') 'copy AppID'
    # WScript.Shell cannot open a non-ANSI file name on every code page; read a copy under an ASCII name.
    Copy-Item -LiteralPath "$excavation\NRFW 挖掘版.lnk" -Destination "$root\shortcut-check.lnk" -Force
    $lnk = (New-Object -ComObject WScript.Shell).CreateShortcut("$root\shortcut-check.lnk")
    Assert ($lnk.TargetPath -eq "$excavation\NoRestForTheWicked.exe" -and $lnk.WorkingDirectory -eq $excavation) 'shortcut targets the copy'
    Reject { & $copy -Create -LinesConfig $config } 'not empty'
    Fixture "$public/Mods/NRFWEchoCombo.dll" EchoCombo '' '' '0.9.0' 'false' 'unknown' 'NRFW research'
    Fixture "$public/Mods/CrucibleUnlock.dll" OldCore '' '' '0.9.0' 'false' 'unknown' 'NRFW research'
    Fixture "$public/Mods/DemoCore.dll" DemoCore '' '' '0.9.0' 'false' 'unknown' 'NRFW research'
    Fixture "$public/Mods/RenamedBowgun.dll" RenamedBowgun '' '' '0.3.3' 'false' 'unknown' 'NRFW research'
    Fixture "$public/Mods/NRFWTrainer.dll" NRFWTrainer '' '' '1.0.0' 'false' 'unknown' 'nrfwmods'
    # Check actual status output against three ticket stages, including contradictory closure.
    $stageGame = Join-Path $root 'stage-fixture'
    $stageLines = @{ public = @{ gameRoot = $stageGame } }
    Put "$stageGame/Mods/NRFW-INSTALLED.json" (@{ line='public'; current=@{ installedUtc='2026-12-02T00:00:00Z'; tickets=@('T-901','T-902','T-903') } } | ConvertTo-Json -Depth 5)
    $stagePath = "$env:LOCALAPPDATA/NRFW/ticket-snapshots/public.json"
    $stageTickets = @(
        @{ id='T-901'; issue=901; state='closed'; labels=@('已验证','待试玩验证'); commits=@() },
        @{ id='T-902'; issue=902; state='closed'; labels=@('已验证','待决定'); commits=@() },
        @{ id='T-903'; issue=903; state='closed'; labels=@('待决定'); commits=@() }
    )
    Put $stagePath (@{ schemaVersion=1; line='public'; updatedUtc='2026-12-02T00:00:00Z'; tickets=$stageTickets } | ConvertTo-Json -Depth 5)
    $stages = (Get-NrfwStatusColumn public $stageLines) -join "`n"
    Assert ($stages -match '工单验收 T-901：待核对') 'closed ticket with conflicting stages requires reconciliation'
    Assert ($stages -match '工单验收 T-902：已验证') 'auxiliary labels do not conflict with a unique stage'
    Assert ($stages -match '工单验收 T-903：待核对') 'closed ticket without a stage requires reconciliation'
    Remove-Item -LiteralPath $stagePath

    $baselineStatus = & $status | Out-String
    $baselineText = (@($baselineStatus) -join "`n")
Assert ($baselineText -match 'Extra NRFW DLLs:(?:[^\n]|\n    )*?NRFWEchoCombo\.dll' -and $baselineText -notmatch 'NRFWTrainer\.dll') 'status sees legacy NRFW but not third-party NRFWTrainer'
    $wrongTip = FixtureGit $repo @('rev-parse','excavation')
    Reject { & $install -Line public -Source main -ExpectedCommit $wrongTip -Session a -LinesConfig $config } 'Prepared branch moved'
    Reject { & $install -Line public -Source main -ExpectedCommit $wrongTip -AllowDirty -Session a -LinesConfig $config } 'requires a clean'
    Reject { & $install -Line public -ArtifactsDir "$root/first" -ExpectedCommit $wrongTip -Session a -LinesConfig $config } 'requires a clean'
    Reject { & $install -Line public -ArtifactsDir "$root/dig" -Session a -LinesConfig $config } 'NrfwLine'
    Reject { & $install -Line public -ArtifactsDir "$root/legacy-dig" -Session a -LinesConfig $config } 'does not belong'
    Reject { & $install -Line public -ArtifactsDir "$root/missing" -Session a -LinesConfig $config } 'ArtifactsDir'
    Reject { & $install -Line public -ArtifactsDir "$root/dirty" -Session a -LinesConfig $config } 'Dirty build metadata'
    Assert ((Get-NrfwManifest public main "$root/dirty" -AllowDirty).dirty) 'dirty override stays visible in manifest'
    Reject { & $install -Line public -ArtifactsDir "$root/first" -Session '' } 'Session'
    Put "$public/$assetDir/config_overrides.csv" 'unexpected public override'
    Reject { & $install -Line public -ArtifactsDir "$root/first" -Session a } 'public.*config_overrides\.csv'
    Assert (((Get-NrfwStatusColumn public (Read-NrfwLines $config)) -join "`n") -match 'WARNING:.*config_overrides\.csv') 'public status flags the override'
    Remove-Item -LiteralPath "$public/$assetDir/config_overrides.csv"
    Put "$public/UserData/NRFWExcavationMode.json" '{}'
    Reject { & $install -Line public -ArtifactsDir "$root/first" -Session a } 'public.*NRFWExcavationMode\.json'
    Remove-Item -LiteralPath "$public/UserData/NRFWExcavationMode.json"
    $sharedCsv = Join-Path (Split-Path -Parent $publicSave) 'config_overrides.csv'
    Put $sharedCsv 'affects both games'
    Reject { & $install -Line public -ArtifactsDir "$root/first" -Session a } 'shared.*config_overrides\.csv.*public'
    Assert ((Get-Content -LiteralPath $sharedCsv -Raw) -ceq 'affects both games') 'shared override refusal does not change the file'
    Remove-Item -LiteralPath $sharedCsv
    foreach ($lineName in 'public', 'excavation') {
        $bad = Read-NrfwLines $config
        $bad[$lineName].backupRoot = "$localLow/Backups"
        Put $badConfig ($bad | ConvertTo-Json)
        Reject { & $install -Line public -ArtifactsDir "$root/first" -Session a -LinesConfig $badConfig } "$lineName.backupRoot.*LocalLow"
    }
    $bad = Read-NrfwLines $config
    $bad.public.backupRoot = Join-Path (Split-Path -Parent $excavation) 'Backups'
    Put $badConfig ($bad | ConvertTo-Json)
    Reject { & $install -Line public -ArtifactsDir "$root/first" -Session a -LinesConfig $badConfig } 'public.backupRoot.*common'
    & {
        function Get-Process { [pscustomobject]@{ Path = "$public/NoRestForTheWicked.exe" } }
        Reject { & $install -Line public -ArtifactsDir "$root/first" -Session a } 'Game is running'
    }
    Assert (-not (Read-NrfwState $public)) 'running-game refusal leaves public state untouched'
    $first = & $install -Line public -ArtifactsDir "$root/first" -Session a
    Assert ((@(Get-ChildItem -LiteralPath $parent -File -Force).Name -join ';') -eq $beforeFiles) 'installation leaves game parent untouched'
    Assert ((Get-ChildItem "$env:LOCALAPPDATA/NRFW/locks" -File).Count -eq 2) 'per-game locks live in LocalAppData'
    foreach ($legacy in 'DemoCore.dll', 'CrucibleUnlock.dll', 'NRFWEchoCombo.dll', 'RenamedBowgun.dll') {
        Assert ((Test-Path "$first/Mods/$legacy") -and ($legacy -in 'DemoCore.dll', 'NRFWEchoCombo.dll' -or -not (Test-Path "$public/Mods/$legacy"))) "first install archives legacy $legacy"
    }
    Assert ((Test-Path "$public/Mods/NRFWTrainer.dll") -and -not (Test-Path "$first/Mods/NRFWTrainer.dll")) 'NRFW prefix alone does not retire third-party DLL'
    $state = Read-NrfwState $public
    Assert ($state.line -eq 'public' -and $state.current.dlls.Count -eq 3 -and $state.current.ref -eq 'main') 'first install state round trip'
    Assert ($state.current.dlls[0].version -eq '1.0.0' -and $state.current.dlls[0].commit -eq $commit -and $state.current.dirty -eq $false) 'PE plugin metadata persisted'
    $echo = Read-NrfwDll (Get-Item -LiteralPath "$public/Mods/NRFWEchoCombo.dll")
    $recordedEcho = $state.current.dlls | Where-Object file -EQ NRFWEchoCombo.dll
    Assert ($echo.version -eq '0.1.0-t026.6' -and $recordedEcho.version -eq $echo.version -and $recordedEcho.line -eq 'public' -and $recordedEcho.commit -eq $commit) 'EchoCombo replacement and metadata recorded in public install'
    Assert ((Test-Path "$first/UserData/DemoCoreSettings.json") -and (Test-Path "$first/MelonLoader/Latest.log")) 'settings and logs backed up'
    Assert ((Get-Content -LiteralPath "$first/UserData/NRFWEchoCombos.json" -Raw) -ceq '{"schemaVersion":1}' -and (Get-Content -LiteralPath "$public/UserData/NRFWEchoCombos.json" -Raw) -ceq '{"schemaVersion":1}') 'EchoCombo configuration backed up without changing it'
    Reject { & $install -Line public -ArtifactsDir "$root/second" -Session b -LinesConfig $config } 'session a.*public'
    Assert ((Read-NrfwState $public).current.session -eq 'a') 'rejected install changes nothing'
    # Include the occupied slot's actual state bytes, not just its owner or timestamp.
    function GameSnapshot {
        $(foreach ($item in Get-ChildItem -LiteralPath $public -Force -Recurse | Sort-Object FullName) {
            $item.FullName
            if (-not $item.PSIsContainer) { [Convert]::ToBase64String([IO.File]::ReadAllBytes($item.FullName)) }
        }) -join "`n"
    }
    $beforeGame = GameSnapshot
    $beforeBackups = @(Get-ChildItem -LiteralPath $cfg.public.backupRoot -Force).Name -join ';'
    Copy-Item "$root/ticket/Ticket.dll" "$root/unknown" # One good DLL must not mask the unknown one.
    Reject { & $install -Line public -ArtifactsDir "$root/unknown" -Session b -Force } 'GitCommit.*unknown.*PATH.*git'
    Assert ((GameSnapshot) -ceq $beforeGame) 'unknown commit refusal preserves every game file, including state and slot'
    Assert ((@(Get-ChildItem -LiteralPath $cfg.public.backupRoot -Force).Name -join ';') -ceq $beforeBackups) 'unknown commit refusal creates no backup'
    Put "$publicSave/29466/game.dat" 'public baseline'
    Put "$publicSave/preferences.dat" 'public settings'
    $sourceBefore = Get-ChildItem -LiteralPath $publicSave -Recurse -File -Force | Sort-Object FullName | Select-Object FullName, Length, LastWriteTimeUtc | ConvertTo-Json -Compress
    Reject { & $install -Line excavation -ArtifactsDir "$root/dig" -Session b } 'NRFWExcavationMode\.dll.*AllowNoModePlugin'
    $linkTarget = New-Item -ItemType Directory -Path "$root/junction destination"
    $link = New-Item -ItemType Junction -Path "$root/linked folder" -Target $linkTarget.FullName
    try {
        foreach ($field in 'backupRoot', 'dataStoreRoot') {
            $bad = Read-NrfwLines $config
            $bad.excavation[$field] = Join-Path $link.FullName 'missing/leaf'
            Put $badConfig ($bad | ConvertTo-Json)
            Reject { & $install -Line excavation -ArtifactsDir "$root/dig" -Session b -AllowNoModePlugin -LinesConfig $badConfig } "$field.*reparse point"
        }
    } finally { [IO.Directory]::Delete($link.FullName) }
    foreach ($redirect in 'UserData', 'NoRestForTheWicked_Data', $assetDir) {
        $live = Join-Path $excavation $redirect
        Move-Item -LiteralPath $live -Destination "$live.saved"
        $link = New-Item -ItemType Junction -Path $live -Target $linkTarget.FullName
        try {
            Reject { & $install -Line excavation -ArtifactsDir "$root/dig" -Session b -AllowNoModePlugin } 'reparse point'
        } finally {
            [IO.Directory]::Delete($link.FullName)
            Move-Item -LiteralPath "$live.saved" -Destination $live
        }
    }
    Assert (-not (Get-ChildItem -LiteralPath $linkTarget.FullName -Force)) 'linked destinations were not written'
    Put "$digSave/unmarked.dat" 'existing save'
    Reject { & $install -Line excavation -ArtifactsDir "$root/dig" -Session b -AllowNoModePlugin } 'non-empty.*NRFW-SEEDED\.json'
    Assert ((Get-Content -LiteralPath "$digSave/unmarked.dat" -Raw) -eq 'existing save' -and -not (Test-Path $csv) -and -not (Test-Path "$excavation/Mods/DemoDig.dll")) 'refusal leaves the non-empty save and game untouched'
    Remove-Item -LiteralPath "$digSave/unmarked.dat"
    foreach ($runningGame in $public, $excavation) {
        & {
            function Get-Process {
                if ((Test-Path "$digSave.tmp-$PID/NRFW-SEEDED.json") -or (Test-Path "$digSave/NRFW-SEEDED.json")) {
                    Assert (-not (Test-Path "$excavation/Mods/DemoDig.dll") -and -not (Test-Path $pluginConfig) -and -not (Test-Path $csv)) 'post-copy process check comes before live replacement'
                    [pscustomobject]@{ Path = "$runningGame/NoRestForTheWicked.exe" }
                }
            }
            Reject { & $install -Line excavation -ArtifactsDir "$root/dig" -Session b -AllowNoModePlugin } 'Game is running'
        }
        Assert ((Test-Path $digSave) -and -not (Get-ChildItem -LiteralPath $digSave -Force) -and -not (Test-Path "$digSave.tmp-$PID") -and -not (Read-NrfwState $excavation)) 'post-copy refusal removes the new seed and retains the preexisting empty root'
    }
    $digResult = @(& $install -Line excavation -ArtifactsDir "$root/dig" -Session b -LinesConfig $config -AllowNoModePlugin 3>&1)
    $dig = $digResult | Where-Object { $_ -is [string] }
    Assert ($digResult.Message -contains '挖掘模式插件不在清单：仅靠 csv 隔离，无兜底与自检') 'missing guard plugin warns but installation succeeds'
    Assert ((Read-NrfwState $excavation).current.session -eq 'b') 'other line slot independent'
    $digRecord = Read-NrfwJson "$dig/installation.json"
    Assert ($digRecord.allowNoModePlugin -eq $true -and (Read-NrfwState $excavation).current.allowNoModePlugin -eq $true) 'exception is recorded in state and installation record'
    Assert ($digRecord.isolationBefore[$NrfwOverride] -eq $false -and $digRecord.isolationBefore[$NrfwExcavationConfig] -eq $false) 'installation records that neither isolation file existed'
    Assert ((Read-NrfwJson $copyMarker).seededDataStoreRoot -eq $digSave) 'first seed binds the copy to its datastore'
    & $copy -Adopt -LinesConfig $config | Out-Null
    Assert ((Read-NrfwJson $copyMarker).seededDataStoreRoot -eq $digSave) 're-adopting does not discard the seed binding'
    $markerPath = Join-Path $digSave 'NRFW-SEEDED.json'
    $markerText = Get-Content -LiteralPath $markerPath -Raw
    $seed = Read-NrfwJson $markerPath
    $sourceAfter = Get-ChildItem -LiteralPath $publicSave -Recurse -File -Force | Sort-Object FullName | Select-Object FullName, Length, LastWriteTimeUtc | ConvertTo-Json -Compress
    Assert ($sourceBefore -ceq $sourceAfter) 'seeding preserves public file count, size and modification times'
    Assert ((Get-Content "$digSave/29466/game.dat" -Raw) -ceq 'public baseline' -and (Get-Content "$digSave/preferences.dat" -Raw) -ceq 'public settings') 'seed copies the entire public save tree'
    Assert ($seed.seededUtc -and $seed.source -eq (Get-NrfwFullPath $publicSave) -and $seed.files -eq 2 -and $seed.bytes -eq 30) 'seed marker records the verified source, date and totals'
    $csvText = Get-Content -LiteralPath $csv -Raw
    $savePath = $digSave.Replace('\', '/')
    $expectedCsv = "Path,Configuration,Override`n,DataStorePath,$savePath`n,ForceOfflineMode,true`n"
    Assert ([Convert]::ToHexString([IO.File]::ReadAllBytes($csv)) -ceq [Convert]::ToHexString([Text.Encoding]::UTF8.GetBytes($expectedCsv))) 'override CSV bytes match exactly: UTF-8 without BOM, empty Path and LF'
    Assert ((New-NrfwOverridesCsv 'X:\saves, copy\存档') -ceq "Path,Configuration,Override`n,DataStorePath,`"X:/saves, copy/存档`"`n,ForceOfflineMode,true`n") 'override CSV quotes a path containing a comma'
    Assert ((New-NrfwOverridesCsv 'X:\saves"copy\DataStore') -ceq "Path,Configuration,Override`n,DataStorePath,`"X:/saves`"`"copy/DataStore`"`n,ForceOfflineMode,true`n") 'override CSV doubles embedded quotes'
    $plugin = Read-NrfwJson $pluginConfig
    Assert ($plugin.Count -eq 4 -and $plugin.configVersion -eq 1 -and $plugin.dataStoreRoot -eq $digSave -and $plugin.expectedGameRoot -eq (Get-NrfwFullPath $excavation) -and $plugin.originalGameRoot -eq (Get-NrfwFullPath $public)) 'plugin JSON has the agreed fields and paths'
    Assert (-not (Test-Path "$public/$assetDir/config_overrides.csv") -and -not (Test-Path "$public/UserData/NRFWExcavationMode.json")) 'isolation files only exist in the copy'

    Put "$publicSave/29466/game.dat" 'new public progress'
    Put "$publicSave/new.dat" 'never copied after seeding'
    Put "$digSave/29466/game.dat" 'independent dig progress'
    Put $csv 'previous CSV'
    Put $pluginConfig '{"previous":true}'
    Fixture "$root/dig/NRFWExcavationMode.dll" ExcavationMode excavation excavation '1.1.0' 'false' $digCommit
    $newSaveRoot = Join-Path $root 'alternate, save root'
    $bad = Read-NrfwLines $config
    $bad.excavation.dataStoreRoot = $newSaveRoot
    Put $badConfig ($bad | ConvertTo-Json)
    Reject { & $install -Line excavation -ArtifactsDir "$root/dig" -Session b -LinesConfig $badConfig } 'seededDataStoreRoot.*ReseedNewRoot'
    Assert (-not (Test-Path $newSaveRoot)) 'path change did not seed a new datastore'
    foreach ($corruption in 'size', 'path') {
        & {
            $fault = @{ applied = $false }
            function Copy-Item {
                param($LiteralPath, $Destination, [switch]$Force, [switch]$Recurse)
                Microsoft.PowerShell.Management\Copy-Item @PSBoundParameters
                if ($fault.applied -or $Destination -notlike '*excavation-save-*.tmp-*') { return }
                $a = Join-Path $Destination '29466/game.dat'
                $b = Join-Path $Destination 'preferences.dat'
                if (-not ([IO.File]::Exists($a) -and [IO.File]::Exists($b))) { return }
                if ($corruption -eq 'path') { [IO.File]::Move($a, "$a.renamed") }
                else {
                    $aBytes = [IO.File]::ReadAllBytes($a)
                    [IO.File]::WriteAllBytes($a, [IO.File]::ReadAllBytes($b))
                    [IO.File]::WriteAllBytes($b, $aBytes)
                }
                $fault.applied = $true
            }
            Reject { & $install -Line excavation -ArtifactsDir "$root/dig" -Session b } 'Save copy verification failed.*missing path or wrong size'
        }
    }
    Assert (-not (Get-ChildItem -LiteralPath $cfg.excavation.backupRoot -Directory -Filter 'excavation-save-*')) 'failed backup publishes no final or temporary tree'
    $digSecond = & $install -Line excavation -ArtifactsDir "$root/dig" -Session b
    $secondRecord = Read-NrfwJson "$digSecond/installation.json"
    Assert ($secondRecord.isolationBefore[$NrfwOverride] -eq $true -and $secondRecord.isolationBefore[$NrfwExcavationConfig] -eq $true) 'next installation records that both prior isolation files existed'
    Assert ((Get-Content "$digSave/29466/game.dat" -Raw) -ceq 'independent dig progress' -and -not (Test-Path "$digSave/new.dat") -and (Get-Content -LiteralPath $markerPath -Raw) -ceq $markerText) 'second install does not seed or change the marker'
    Assert ((Get-Content "$publicSave/29466/game.dat" -Raw) -ceq 'new public progress') 'second install never copies back'
    $saveBackup = @(Get-ChildItem -LiteralPath $cfg.excavation.backupRoot -Directory -Filter 'excavation-save-*')
    Assert ($saveBackup.Count -eq 1 -and (Get-Content "$($saveBackup[0].FullName)/29466/game.dat" -Raw) -ceq 'independent dig progress' -and (Get-Content "$($saveBackup[0].FullName)/NRFW-SEEDED.json" -Raw) -ceq $markerText) 'second install backs up the seeded save and marker'
    Assert ((Get-Content -LiteralPath $csv -Raw) -ceq $csvText -and (Read-NrfwJson $pluginConfig).configVersion -eq 1) 'second install refreshes both configuration files'

    $digLog = "$excavation/MelonLoader/Latest.log"
    $archivedDigLog = "$excavation/MelonLoader/Logs/newer.log"
    $installed = ([datetime](Read-NrfwState $excavation).current.installedUtc).ToUniversalTime()
    $ready = "[NRFW_Excavation_Mode] EXCAVATION MODE state=ready offline=True datastore=$savePath gameRoot=$excavation reason=-"
    $pending = "EXCAVATION MODE state=pending offline=unknown datastore=unknown gameRoot=$excavation reason=waiting"
    $statusLines = Read-NrfwLines $config
    $csvOnly = '存档: 仅 csv（插件未就绪或缺失）'
    $isolated = '存档: 已隔离（csv+插件就绪）'
    Put $digLog $ready
    [IO.File]::SetLastWriteTimeUtc($digLog, $installed.AddSeconds(-5))
    Assert ((Get-NrfwStatusColumn excavation $statusLines) -contains $csvOnly) 'pre-install ready logs do not count'
    Put $digLog "$pending`n$ready"
    [IO.File]::SetLastWriteTimeUtc($digLog, $installed.AddSeconds(1))
    $digStatus = Get-NrfwStatusColumn excavation $statusLines
    Assert ($digStatus -contains $isolated) 'latest ready + offline + matching datastore qualifies as isolated'
    Assert ($digStatus -contains "DataStore: $digSave" -and ($digStatus -join "`n") -match ([datetime]$seed.seededUtc).ToString('yyyy-MM-dd')) 'status shows save path and seed date'
    Put $archivedDigLog "$ready`n$pending"
    [IO.File]::SetLastWriteTimeUtc($archivedDigLog, $installed.AddSeconds(2))
    Assert ((Get-NrfwStatusColumn excavation $statusLines) -contains $csvOnly) 'only the last mode line in the newest run counts'
    Put $archivedDigLog ($ready.Replace($savePath, "$savePath/29466"))
    [IO.File]::SetLastWriteTimeUtc($archivedDigLog, $installed.AddSeconds(2))
    Assert ((Get-NrfwStatusColumn excavation $statusLines) -contains $isolated) 'runtime datastore may be a child of the configured root'
    foreach ($unready in $ready.Replace('state=ready', 'state=failed'), $ready.Replace('offline=True', 'offline=False'), $ready.Replace($savePath, 'unknown'), $ready.Replace($savePath, "$savePath-sibling"), $ready.Replace($excavation, $public)) {
        Put $archivedDigLog $unready
        [IO.File]::SetLastWriteTimeUtc($archivedDigLog, $installed.AddSeconds(2))
        Assert ((Get-NrfwStatusColumn excavation $statusLines) -contains $csvOnly) "unverified isolation: $unready"
    }
    Remove-Item -LiteralPath $archivedDigLog
    foreach ($badCsv in $csvText.Replace(',true', ',false'), $csvText.Replace($savePath, "$savePath-sibling")) {
        Put $csv $badCsv
        Assert ((Get-NrfwStatusColumn excavation $statusLines) -contains '存档: 未隔离') 'invalid CSV values are not isolated despite a ready log'
    }
    Put $csv $csvText
    $goodConfig = Get-Content -LiteralPath $pluginConfig -Raw
    foreach ($field in 'configVersion', 'dataStoreRoot', 'expectedGameRoot', 'originalGameRoot') {
        $wrong = Read-NrfwJson $pluginConfig
        $wrong[$field] = 'wrong'
        Write-NrfwJson $pluginConfig $wrong
        Assert ((Get-NrfwStatusColumn excavation $statusLines) -contains $csvOnly) "inconsistent plugin config: $field"
        Put $pluginConfig $goodConfig
    }
    Remove-Item -LiteralPath $pluginConfig
    Assert ((Get-NrfwStatusColumn excavation $statusLines) -contains $csvOnly) 'missing plugin config prevents ready status'
    Put $pluginConfig $goodConfig
    Remove-Item -LiteralPath $csv
    Assert ((Get-NrfwStatusColumn excavation $statusLines) -contains '存档: 未隔离') 'no override is not isolated despite a seed marker'
    Put $csv $csvText
    Remove-Item -LiteralPath $markerPath
    Assert ((Get-NrfwStatusColumn excavation $statusLines) -contains '存档: 未隔离') 'csv without a seed marker is not isolated'
    Put $markerPath $markerText
    Put $digLog 'old loader run'
    Put "$repo/tools/nrfw-install.ps1" "throw 'primary checkout not yet updated for T-068'"
    & "$digSecond/rollback.ps1" -Session b | Out-Null
    Remove-Item -LiteralPath "$repo/tools/nrfw-install.ps1"
    Assert ((Get-Content -LiteralPath $csv -Raw) -ceq 'previous CSV' -and (Get-Content -LiteralPath $pluginConfig -Raw) -ceq '{"previous":true}') 'generated rollback restores both prior files byte for byte even before main is updated'
    Assert ((Get-Content "$digSave/29466/game.dat" -Raw) -ceq 'independent dig progress' -and (Get-Content -LiteralPath $markerPath -Raw) -ceq $markerText) 'rollback leaves the independently evolving save alone'
    & {
        function Write-NrfwState { throw 'fixture state write failure' }
        $before = Read-NrfwState $excavation
        $candidate = Get-NrfwManifest excavation excavation "$root/dig"
        Reject { Invoke-NrfwReplacement $statusLines.excavation.gameRoot excavation $statusLines.excavation.backupRoot $config b $before $candidate $null '' @() $statusLines } 'fixture state write failure'
        Assert ((Get-Content -LiteralPath $csv -Raw) -ceq 'previous CSV' -and (Get-Content -LiteralPath $pluginConfig -Raw) -ceq '{"previous":true}' -and -not (Test-Path "$excavation/Mods/NRFWExcavationMode.dll")) 'failed transaction restores both isolation files and the DLL set'
    }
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
    $starting = "[$clock] [NRFW_World_Events_Director] [world-events] new Quantum simulation detected"
    $failure = "[$clock] [Unity] Destroying session due to content validation errors"
    Assert ((Get-NrfwWorldEvidence @($starting)) -eq 'unconfirmed') 'simulation startup is insufficient to confirm world entry'
    Assert ((Get-NrfwWorldEvidence @($play,$failure)) -eq 'failed') 'world-load failure supersedes earlier activity'
    Assert ((Get-NrfwWorldEvidence @($failure,$play)) -eq 'observed') 'world activity after a successful retry'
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
    Put $csv $csvText
    $view = & $status -Html "$root/settings/status.html" -LinesConfig $config
    Assert (($view -join "`n") -match '工单快照：仓库种子') 'offline status identifies the timestamped seed on first use'
    Assert (($view -join "`n") -match 'public +\| +excavation' -and ($view -join "`n") -match '1 launch\(es\); activity: yes' -and ($view -join "`n") -match '已观察到世界内活动' -and ($view -join "`n") -match 'DemoDig 1.1.0.* OK') 'side by side activity, world evidence, banner and archived Latest deduplication'
    Assert ((Get-Content "$root/settings/status.html" -Raw) -match '仅 csv') 'HTML includes same report'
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
    $legacyRecord = Read-NrfwJson "$dig/installation.json"
    $legacyRecord.Remove('isolationBefore')
    $legacyRecord.restore = @($legacyRecord.restore | Where-Object path -NotIn $NrfwOverride, $NrfwExcavationConfig)
    $legacyBackup = Join-Path $cfg.excavation.backupRoot 'legacy-record'
    Copy-Item -LiteralPath $dig -Destination $legacyBackup -Recurse
    Put "$legacyBackup/installation.json" (ConvertTo-Json -InputObject $legacyRecord -Depth 16)
    $legacyRollback = @(& $install -Rollback $legacyBackup -Session b 3>&1)
    Assert (($legacyRollback.Message -match 'predates.*preserving.*csv/json') -and (Test-Path $csv) -and (Test-Path $pluginConfig)) 'legacy rollback warns and preserves current isolation files'
    & $install -Rollback $dig -Session b -LinesConfig $config | Out-Null
    Assert (-not (Test-Path "$excavation/Mods/DemoDig.dll") -and (Test-Path "$excavation/Mods/Other.dll")) 'rollback first install preserves foreign DLL'
    Assert (-not (Test-Path $csv) -and -not (Test-Path $pluginConfig) -and (Test-Path $markerPath)) 'rollback to no isolation files removes them but keeps the seed marker'
    Assert (-not (Assert-NrfwSlot (Read-NrfwState $excavation) 'new-session')) 'an empty rollback does not tie up the slot'
    $reseed = & $install -Line excavation -ArtifactsDir "$root/dig" -Session b -LinesConfig $badConfig -ReseedNewRoot
    Assert ((Read-NrfwJson $copyMarker).seededDataStoreRoot -eq $newSaveRoot -and (Read-NrfwJson "$reseed/installation.json").reseedNewRoot -eq $true -and (Read-NrfwState $excavation).current.reseedNewRoot -eq $true) 'explicit reseed updates the binding and records authorization'
    Assert ((Get-Content "$newSaveRoot/29466/game.dat" -Raw) -ceq 'new public progress' -and (Get-Content "$digSave/29466/game.dat" -Raw) -ceq 'independent dig progress') 'explicit reseed copies to the new root without touching the old save'
    $newLines = Read-NrfwLines $badConfig
    $installed = ([datetime](Read-NrfwState $excavation).current.installedUtc).ToUniversalTime()
    Put $digLog ($ready.Replace($savePath, $newSaveRoot.Replace('\', '/')))
    [IO.File]::SetLastWriteTimeUtc($digLog, $installed.AddSeconds(1))
    Assert ((Get-NrfwStatusColumn excavation $newLines) -contains $isolated) 'status parses the quoted datastore path containing a comma'
    "PASS: $script:passed NRFW pipeline assertions, 0 failed (temporary game directories)."
} finally {
    $env:LOCALAPPDATA = $oldLocalAppData
    $env:NRFW_LINES_CONFIG = $oldLinesConfig
    $env:USERPROFILE = $oldUserProfile
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
