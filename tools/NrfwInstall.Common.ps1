$NrfwRepo = Split-Path -Parent $PSScriptRoot
$NrfwExe = 'NoRestForTheWicked.exe'
$NrfwStateFile = 'Mods/NRFW-INSTALLED.json'
$NrfwShortcut = 'NRFW 挖掘版.lnk'
$NrfwOverride = 'NoRestForTheWicked_Data/StreamingAssets/config_overrides.csv'
$NrfwExcavationConfig = 'UserData/NRFWExcavationMode.json'
$NrfwSeedMarker = 'NRFW-SEEDED.json'
$NrfwAppId = '1371980'
$NrfwCopyMarker = 'NRFW-COPY.json'

function Get-NrfwLocalPath([string]$Name) {
    Join-Path $env:LOCALAPPDATA "NRFW/$Name"
}

function Get-NrfwConfigPath([string]$Explicit) {
    $path = if ($Explicit) { $Explicit } elseif ($env:NRFW_LINES_CONFIG) { $env:NRFW_LINES_CONFIG } else { Get-NrfwLocalPath 'nrfw-lines.json' }
    Get-NrfwFullPath $path
}
Add-Type -AssemblyName System.Reflection.Metadata

function Get-NrfwFullPath([string]$Path) {
    [IO.Path]::TrimEndingDirectorySeparator([IO.Path]::GetFullPath($Path, $PWD.ProviderPath))
}

# T-125: default playtest report directory, two levels above the main checkout.
# Pure path-string arithmetic: Git for Windows marks .git Hidden, and Get-Item without -Force returns $null for it.
function Get-NrfwDefaultReportDir([string]$GitCommonDir) {
    if ([string]::IsNullOrWhiteSpace($GitCommonDir)) { return $null }
    $common = Get-NrfwFullPath $GitCommonDir.Trim()
    $checkout = [IO.Path]::GetDirectoryName($common)
    $project = if ($checkout) { [IO.Path]::GetDirectoryName([IO.Path]::GetDirectoryName($checkout)) }
    if ([string]::IsNullOrEmpty($project)) { return $null }
    Join-Path $project 'doc/试玩报告'
}

function Test-NrfwUnderPath([string]$Path, [string]$Root) {
    $prefix = (Get-NrfwFullPath $Root).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    (Get-NrfwFullPath $Path).StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)
}

function Read-NrfwJson([string]$Path) {
    Get-Content -LiteralPath $Path -Raw | ConvertFrom-Json -AsHashtable
}

function Write-NrfwAtomicFile([string]$Path, [byte[]]$Bytes, [switch]$NoClobber) {
    $temp = "$Path.$PID.tmp"
    $stream = [IO.File]::Open($temp, 'CreateNew', 'Write', 'None')
    try {
        try { $stream.Write($Bytes, 0, $Bytes.Length) } finally { $stream.Dispose() }
        [IO.File]::Move($temp, $Path, -not $NoClobber)
    } finally { [IO.File]::Delete($temp) }
}

function Write-NrfwJson([string]$Path, $Value) {
    Write-NrfwAtomicFile $Path ([Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $Value -Depth 16)))
}

function Assert-NrfwNoPathLinks([string]$Path, [string]$Label) {
    $parts = [Collections.Generic.Stack[string]]::new()
    for ($part = Get-NrfwFullPath $Path; $part; $part = [IO.Path]::GetDirectoryName($part)) { $parts.Push($part) }
    while ($parts.Count) {
        $part = $parts.Pop()
        $item = [IO.FileInfo]::new($part)
        $attributes = $item.Attributes
        if ($item.LinkTarget -or ([int]$attributes -ne -1 -and ($attributes -band [IO.FileAttributes]::ReparsePoint))) {
            throw "$Label must not use a reparse point: $part"
        }
    }
}

function Assert-NrfwOutsideGames([string]$Path, $Lines) {
    $parent = Split-Path -Parent $Path
    foreach ($game in $Lines.public.gameRoot, $Lines.excavation.gameRoot) {
        if ($Path -eq $game -or (Test-NrfwUnderPath $Path $game) -or $parent -eq $game -or
            (Test-NrfwUnderPath $game $parent)) { throw "Output path must be outside both games and their parent directories: $Path" }
    }
}

function Assert-NrfwSeparateLibraryPath([string]$Path, $Lines) {
    $common = Split-Path -Parent $Lines.public.gameRoot
    if ($Path -eq $common -or (Test-NrfwUnderPath $Path $common)) { throw "Backup and copy library roots must be outside the public steamapps/common directory: $Path" }
    foreach ($game in $Lines.public.gameRoot, $Lines.excavation.gameRoot) {
        if ($Path -eq $game -or (Test-NrfwUnderPath $Path $game)) { throw "Backup and copy library roots must be outside both game directories: $Path" }
    }
}

function Get-NrfwSteamLayout([string]$Game, [string]$Line) {
    $common = Split-Path -Parent $Game
    $steamApps = if ($common) { Split-Path -Parent $common }
    if (-not $steamApps -or (Split-Path -Leaf $common) -ne 'common' -or (Split-Path -Leaf $steamApps) -ne 'steamapps') {
        throw "$Line.gameRoot must have the layout <library>/steamapps/common/<game>: $Game"
    }
    $library = Split-Path -Parent $steamApps
    Assert-NrfwNoPathLinks $Game "$Line.gameRoot"
    @{ library = $library; manifest = Join-Path $steamApps "appmanifest_$NrfwAppId.acf" }
}

function Read-NrfwBuildId([string]$Manifest, [string]$Line) {
    if (-not [IO.File]::Exists($Manifest)) { throw "$Line Steam manifest missing: $Manifest" }
    if ((Get-Content -LiteralPath $Manifest -Raw) -notmatch '"buildid"\s+"(\d+)"') { throw "$Line Steam manifest has no valid buildid: $Manifest" }
    $Matches[1]
}

function Get-NrfwLocalLow {
    Join-Path $env:USERPROFILE 'AppData/LocalLow'
}

function Get-NrfwPersistentDataPath {
    Join-Path (Get-NrfwLocalLow) 'Moon Studios/NoRestForTheWicked'
}

function Get-NrfwPublicDataStore {
    Join-Path (Get-NrfwPersistentDataPath) 'DataStore'
}

function Get-NrfwSharedOverride {
    Join-Path (Get-NrfwPersistentDataPath) 'config_overrides.csv'
}

function Assert-NrfwStorageRoot([string]$Path, [string]$Label, $Lines, [switch]$GameRootsOnly) {
    $localLow = Get-NrfwFullPath (Get-NrfwLocalLow)
    if ($Path -eq $localLow -or (Test-NrfwUnderPath $Path $localLow)) { throw "$Label must be outside LocalLow: $Path" }
    foreach ($line in 'public', 'excavation') {
        $game = $Lines[$line].gameRoot
        $root = if ($GameRootsOnly) { $game } else { Split-Path -Parent $game }
        if ($Path -eq $root -or (Test-NrfwUnderPath $Path $root)) {
            $protected = if ($GameRootsOnly) { "$line game directory" } else { "$line steamapps/common and the game directory" }
            throw "$Label must be outside $protected`: $Path"
        }
    }
    Assert-NrfwNoPathLinks $Path $Label
}

function Read-NrfwLines([string]$Path, [switch]$Create) {
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) { throw "No config at '$Path'. Copy tools/nrfw-lines.example.json to the chosen location and set both paths for each line." }
    $lines = Read-NrfwJson $Path
    foreach ($key in 'public', 'excavation') {
        foreach ($field in 'gameRoot', 'backupRoot') {
            $value = $lines[$key][$field]
            if (-not $value -or -not [IO.Path]::IsPathFullyQualified($value)) { throw "$key.$field must be an absolute path." }
            $lines[$key][$field] = Get-NrfwFullPath $value
        }
    }
    $pub = $lines.public.gameRoot; $dig = $lines.excavation.gameRoot
    if ($pub -eq $dig -or (Test-NrfwUnderPath $pub $dig) -or (Test-NrfwUnderPath $dig $pub)) { throw 'The two game directories must be separate, non-nested roots.' }
    $steam = Get-NrfwSteamLayout $pub public
    $copy = Get-NrfwSteamLayout $dig excavation
    if ($steam.library -eq $copy.library) { throw 'The excavation copy must use a separate library (outside public steamapps/common).' }
    Assert-NrfwSeparateLibraryPath $copy.library $lines
    $save = $lines.excavation.dataStoreRoot ?? (Join-Path $copy.library 'DataStore')
    if (-not [IO.Path]::IsPathFullyQualified($save)) { throw 'excavation.dataStoreRoot must be an absolute path.' }
    $save = $lines.excavation.dataStoreRoot = Get-NrfwFullPath $save
    Assert-NrfwStorageRoot $save 'excavation.dataStoreRoot' $lines
    foreach ($key in 'public', 'excavation') {
        $backup = $lines[$key].backupRoot
        Assert-NrfwStorageRoot $backup "$key.backupRoot" $lines
        if ($backup -eq $save -or (Test-NrfwUnderPath $backup $save)) { throw "$key.backupRoot must be outside excavation.dataStoreRoot: $backup" }
    }
    $null = Read-NrfwBuildId $steam.manifest public
    if (-not $Create -or [IO.File]::Exists($copy.manifest)) { $null = Read-NrfwBuildId $copy.manifest excavation }
    $lines
}

function Assert-NrfwOriginal([string]$Root) {
    if (Test-Path -LiteralPath (Join-Path $Root $NrfwCopyMarker)) { throw "The public/source game must not have $NrfwCopyMarker (marked excavation copy): $Root" }
}

function Assert-NrfwCopyMarker([string]$Source, [string]$Target) {
    if ($Source -eq $Target -or (Test-NrfwUnderPath $Source $Target) -or (Test-NrfwUnderPath $Target $Source)) {
        throw 'Source and copy target must be separate, non-nested roots.'
    }
    $path = Join-Path $Target $NrfwCopyMarker
    Assert-NrfwNoPathLinks $path $NrfwCopyMarker
    if (-not [IO.File]::Exists($path)) { throw "Excavation target needs $NrfwCopyMarker; register the existing copy with -Adopt." }
    $marker = Read-NrfwJson $path
    if ($marker.source -ne $Source -or $marker.appid -ne $NrfwAppId -or -not $marker.createdUtc) {
        throw "Invalid copy marker: source, appid or creation time does not match the configured copy: $path"
    }
    $marker
}

function Read-NrfwState([string]$Root) {
    $path = Join-Path $Root $NrfwStateFile
    if (Test-Path -LiteralPath $path -PathType Leaf) { Read-NrfwJson $path }
}

function Write-NrfwState([string]$Root, $State) {
    [IO.Directory]::CreateDirectory((Join-Path $Root 'Mods')) | Out-Null
    Write-NrfwJson (Join-Path $Root $NrfwStateFile) $State
}

function Assert-NrfwLine([string]$Line, $State, $Dlls) {
    if ($State -and $State.line -ne $Line) { throw "Installed state line '$($State.line)' does not match '$Line'." }
    foreach ($dll in $Dlls) {
        if ($null -ne $dll.line -and $dll.line -ne $Line) { throw "NrfwLine '$($dll.line)' in $($dll.file) does not match '$Line'." }
    }
}

function Assert-NrfwGameRoot([string]$Root) {
    if (-not [IO.File]::Exists((Join-Path $Root $NrfwExe))) { throw "Game executable not found: $Root" }
}

function Test-NrfwGameRunning([string]$Root, $Processes = @(Get-Process -Name 'NoRestForTheWicked' -ErrorAction Ignore)) {
    foreach ($process in $Processes) {
        $path = try { $process.Path } catch { $null }
        if (-not $path -or (Test-NrfwUnderPath $path $Root)) { return $true }
    }
    return $false
}

function Assert-NrfwGameStopped([string]$Root, $Processes = @(Get-Process -Name 'NoRestForTheWicked' -ErrorAction Ignore)) {
    if (Test-NrfwGameRunning $Root $Processes) { throw "Game is running (or its executable path is unavailable): $Root" }
}

function Enter-NrfwGameLock([string]$Root) {
    $directory = Get-NrfwLocalPath 'locks'
    [IO.Directory]::CreateDirectory($directory) | Out-Null
    $key = [Text.Encoding]::UTF8.GetBytes((Get-NrfwFullPath $Root).ToUpperInvariant())
    $sha = [Security.Cryptography.SHA256]::Create()
    try { $id = [BitConverter]::ToString($sha.ComputeHash($key)).Replace('-', '') } finally { $sha.Dispose() }
    $path = Join-Path $directory "$id.lock"
    try { [IO.File]::Open($path, 'OpenOrCreate', 'ReadWrite', 'None') }
    catch { throw "NRFW game slot busy or cannot be locked: $Root ($($_.Exception.Message))" }
}

function Assert-NrfwSlot($State, [string]$Session, [switch]$Force) {
    $current = $State.current
    if ($current.dlls.Count -and $current.session -ne $Session -and -not $current.playtested) {
        $owner = @{ session = $current.session; line = $State.line; tickets = @($current.tickets); installedUtc = $current.installedUtc }
        if (-not $Force) { throw "Slot occupied by session $($owner.session), line $($owner.line), tickets: $($owner.tickets -join ', '); combine test builds or queue (only -Force overrides)." }
        $owner
    }
}

function Read-NrfwDll([IO.FileInfo]$File) {
    $stream = $File.OpenRead()
    try {
        $pe = [System.Reflection.PortableExecutable.PEReader]::new($stream)
        try {
            if (-not $pe.HasMetadata) { return }
            $md = [System.Reflection.Metadata.PEReaderExtensions]::GetMetadataReader($pe)
            if (-not $md.IsAssembly) { return }
            $assembly = $md.GetAssemblyDefinition()
            $metadata = @{}
            $name = $md.GetString($assembly.Name)
            $version = $assembly.Version.ToString()
            $info = $null
            foreach ($handle in $assembly.GetCustomAttributes()) {
                $attribute = $md.GetCustomAttribute($handle)
                $ctor = $attribute.Constructor
                if ($ctor.Kind -eq 'MemberReference') {
                    $type = $md.GetMemberReference([System.Reflection.Metadata.MemberReferenceHandle]$ctor).Parent
                } elseif ($ctor.Kind -eq 'MethodDefinition') {
                    $type = $md.GetMethodDefinition([System.Reflection.Metadata.MethodDefinitionHandle]$ctor).GetDeclaringType()
                } else { continue }
                if ($type.Kind -eq 'TypeReference' -or $type.GetType().Name -eq 'TypeReferenceHandle') {
                    $definition = $md.GetTypeReference([System.Reflection.Metadata.TypeReferenceHandle]$type)
                } elseif ($type.Kind -eq 'TypeDefinition' -or $type.GetType().Name -eq 'TypeDefinitionHandle') {
                    $definition = $md.GetTypeDefinition([System.Reflection.Metadata.TypeDefinitionHandle]$type)
                } else { continue }
                $attributeName = $md.GetString($definition.Namespace) + '.' + $md.GetString($definition.Name)
                $blob = $md.GetBlobReader($attribute.Value)
                if ($blob.ReadUInt16() -ne 1) { continue }
                switch ($attributeName) {
                    'System.Reflection.AssemblyMetadataAttribute' {
                        $key = $blob.ReadSerializedString()
                        $metadata[$key] = $blob.ReadSerializedString()
                    }
                    'System.Reflection.AssemblyInformationalVersionAttribute' { $version = $blob.ReadSerializedString() }
                    'MelonLoader.MelonInfoAttribute' {
                        $null = $blob.ReadSerializedString()
                        $info = @{ name = $blob.ReadSerializedString(); version = $blob.ReadSerializedString(); author = $blob.ReadSerializedString() }
                    }
                }
            }
            @{
                file = $File.Name; name = $info.name ?? $name; version = $info.version ?? $version
                melonName = $info.name; melonAuthor = $info.author
                size = $File.Length; modifiedUtc = $File.LastWriteTimeUtc.ToString('o'); sourcePath = $File.FullName
                hasGitBranch = $metadata.ContainsKey('GitBranch'); branch = $metadata.GitBranch; commit = $metadata.GitCommit
                line = $metadata.NrfwLine; buildTimeUtc = $metadata.BuildTimeUtc
                dirty = if ($metadata.GitDirty -in 'true', 'false') { [bool]::Parse($metadata.GitDirty) } else { $null }
            }
        } finally { $pe.Dispose() }
    } catch [System.BadImageFormatException] { return }
    finally { $stream.Dispose() }
}

function Get-NrfwKnownDlls($State) {
    $State.knownDlls
    $State.current.dlls.file
    foreach ($record in $State.history) { $record.dlls.file }
}

function Test-NrfwPlugin([string]$FileName, [string[]]$KnownNames, $Metadata) {
    $FileName -in $KnownNames -or $Metadata.hasGitBranch -or $Metadata.melonAuthor -ceq 'NRFW research'
}

function Get-NrfwInstalledDlls([string]$Root, $State) {
    $known = @(Get-NrfwKnownDlls $State)
    foreach ($file in Get-ChildItem -LiteralPath (Join-Path $Root 'Mods') -Filter '*.dll' -File -Force -ErrorAction Ignore) {
        if (Test-NrfwPlugin $file.Name $known $null) { $file; continue }
        if (Test-NrfwPlugin $file.Name $known (Read-NrfwDll $file)) { $file }
    }
}

function Get-NrfwReplacePlan([string]$Root, $State, $Manifest) {
    $old = @(Get-NrfwInstalledDlls $Root $State)
    $seen = @{}
    foreach ($dll in $Manifest) {
        if ($dll.file -ne [IO.Path]::GetFileName($dll.file) -or $dll.file -notlike '*.dll' -or $seen.ContainsKey($dll.file)) {
            throw "Invalid or duplicate DLL name: $($dll.file)"
        }
        $seen[$dll.file] = $true
        if ((Test-Path -LiteralPath (Join-Path $Root "Mods/$($dll.file)")) -and $dll.file -notin $old.Name) {
            throw "Would overwrite non-NRFW file: $($dll.file)"
        }
    }
    @{ old = $old; install = @($Manifest | Where-Object { $_ }); retire = @($old | Where-Object Name -NotIn @($Manifest.file)) }
}

function Invoke-NrfwGit([string]$Repo, [string[]]$Arguments) {
    $out = & git -C $Repo @Arguments
    if ($LASTEXITCODE -ne 0) { throw "Git failed: $($Arguments -join ' ')" }
    $out
}

function Get-NrfwTickets([string]$Source, [string[]]$Titles) {
    $tickets = foreach ($title in $Titles) {
        foreach ($m in [regex]::Matches($title, 'T-\d{3,}(?!\d)')) { $m.Value }
    }
    if ($Source -match '^combo/t\d{3,}(?:-t\d{3,})+$') {
        $tickets += foreach ($m in [regex]::Matches($Source, 't(\d{3,})')) { 'T-' + $m.Groups[1].Value }
    }
    $tickets | Sort-Object -Unique
}

function Get-NrfwMainRefs {
    foreach ($ref in 'refs/heads/main', 'refs/remotes/origin/main') {
        $commit = & git -C $NrfwRepo rev-parse --verify --quiet "$ref^{commit}"
        if ($LASTEXITCODE -eq 0) { $commit }
    }
}

function Get-NrfwSourceLine([string]$Source, [string]$Commit = $Source) {
    if ($Source -cmatch '^combo/excavation-') { return 'excavation' }
    if ($Source -cmatch '^(main$|combo/)') { return 'public' }
    if ($Source -cmatch '^(excavation($|/)|x/)') { return 'excavation' }
    $dig = & git -C $NrfwRepo rev-parse --verify --quiet 'refs/heads/excavation^{commit}'
    if (-not $dig) { $dig = & git -C $NrfwRepo rev-parse --verify --quiet 'refs/remotes/origin/excavation^{commit}' }
    if (-not $dig) { throw 'Cannot infer source line: excavation ref not found.' }
    $base = Invoke-NrfwGit $NrfwRepo @('merge-base', $Commit, $dig)
    $mainRefs = @(Get-NrfwMainRefs)
    if (-not $mainRefs.Count) { throw 'Cannot infer source line: main ref not found.' }
    foreach ($main in $mainRefs) {
        & git -C $NrfwRepo merge-base --is-ancestor $base $main
        if ($LASTEXITCODE -eq 0) { return 'public' }
        if ($LASTEXITCODE -ne 1) { throw "Could not check source ancestry: $Source" }
    }
    'excavation'
}

function Get-NrfwWorktree([string]$Source, [string]$ExpectedCommit) {
    $path = $null
    foreach ($row in (Invoke-NrfwGit $NrfwRepo @('worktree', 'list', '--porcelain', '-z')) -split "`0") {
        if ($row.StartsWith('worktree ')) { $path = $row.Substring(9); $tip = $null }
        if ($row.StartsWith('HEAD ')) { $tip = $row.Substring(5) }
        if ($row -ceq "branch refs/heads/$Source") {
            if ($ExpectedCommit -and $tip -ne $ExpectedCommit) { throw 'Prepared branch moved. Check the requested version before installing.' }
            return $path
        }
    }
    throw "No worktree checked out at branch '$Source'."
}

function Build-NrfwPlugins([string]$Worktree, [switch]$Rebuild) {
    . (Join-Path $PSScriptRoot 'NrfwEnv.ps1')
    . (Join-Path $PSScriptRoot 'NrfwInstall.Build.ps1')
    $dotnet = Resolve-NrfwDotnet -Root $Worktree # Resolve before shortening PATH.
    $projects = Get-NrfwPluginProjects $Worktree
    $inputs = if ($projects.Count -gt 1) { Get-NrfwBuildInputs $Worktree $dotnet }
    if (!$Rebuild -and (Test-NrfwBuildReceipt $Worktree $inputs $projects)) {
        Write-Host "Reusing $($projects.Count) Release plugins from the same clean worktree."
        foreach ($file in $projects.Values) { Get-Item -LiteralPath $file -ErrorAction Stop }
        return
    }
    $oldPath = $env:PATH
    $oldGlobalTools = $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH
    Push-Location -LiteralPath $Worktree
    try {
        $env:PATH = Get-NrfwShortPath -Extra (Split-Path -Parent $dotnet)
        $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
        if ($projects.Count -eq 1) {
            & $dotnet build @($projects.Keys)[0] -c Release --no-incremental | Out-Host
            if ($LASTEXITCODE) { throw 'Build failed.' }
        } else {
            Invoke-NrfwPluginRebuild $Worktree $dotnet $projects
            Save-NrfwBuildReceipt $Worktree $dotnet $inputs $projects (Get-NrfwFileStamps $projects.Values)
        }
        foreach ($file in $projects.Values) { Get-Item -LiteralPath $file -ErrorAction Stop }
    } finally {
        $env:PATH = $oldPath
        $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = $oldGlobalTools
        Pop-Location
    }
}

function Get-NrfwWorktreeChanges([string]$Tree) {
    # One NUL-delimited record per path, including both sides of renames.
    $status = Invoke-NrfwGit $Tree @('--no-optional-locks','status','--porcelain','--no-renames','-uall','-z')
    foreach ($row in $status -split "`0") {
        if (!$row) { continue }
        if (!$row.StartsWith('?? ') -or $row.Substring(3) -match '^src/|(?:^|/)Directory\.Build\.[^/]+$|\.(props|targets|sln|csproj)$') { $row }
    }
}

function Get-NrfwManifest([string]$Line, [string]$Source, [string]$ArtifactsDir, [switch]$AllowDirty, [switch]$Rebuild, [string]$ExpectedCommit) {
    $Source = $Source -creplace '^refs/heads/', ''
    $dirty = $null
    if ($ArtifactsDir) {
        if ($Rebuild) { throw '-Rebuild requires source projects, not -ArtifactsDir.' }
        if (-not (Test-Path -LiteralPath $ArtifactsDir -PathType Container)) { throw "ArtifactsDir not found: $ArtifactsDir" }
        $files = @(Get-ChildItem -LiteralPath $ArtifactsDir -File -Filter '*.dll' -Force)
    } else {
        if (-not $Source) { throw 'Specify -Source or -ArtifactsDir.' }
        $tree = Get-NrfwWorktree $Source $ExpectedCommit
        $before = @(Get-NrfwWorktreeChanges $tree) -join "`n"
        $dirty = [bool]$before
        if ($dirty -and -not $AllowDirty) { throw "Source worktree '$Source' is dirty; use -AllowDirty to record that explicitly." }
        $files = @(Build-NrfwPlugins $tree -Rebuild:$Rebuild)
        $after = @(Get-NrfwWorktreeChanges $tree) -join "`n"
        if ($before -cne $after) {
            if (-not $AllowDirty) { throw "Source worktree '$Source' changed during build; rerun or explicitly use -AllowDirty." }
            $dirty = $true
        }
    }
    if (-not $files.Count) { throw 'No plugin DLLs in the source set.' }
    $rebuildHint = '构建时 PATH 过长可能导致 git 不可用。请确认 git 可用，用短 PATH 从目标源提交重新构建整套插件后再安装。'
    $dlls = @(foreach ($file in $files | Sort-Object Name) {
        $dll = Read-NrfwDll $file
        if (-not $dll -or -not (Test-NrfwPlugin $file.Name @() $dll)) { throw "Not an NRFW plugin build: $($file.Name)" }
        if ($dll.commit -notmatch '^[a-f0-9]{7,64}$') {
            throw "拒绝安装：$($file.Name) 的 GitCommit 无效（'$($dll.commit)'）。$rebuildHint"
        }
        $dll
    })
    Assert-NrfwLine $Line $null $dlls
    $branches = @($dlls.branch | Where-Object { $_ -and $_ -ne 'unknown' } | Sort-Object -Unique)
    if (-not $Source -and $branches.Count -eq 1) { $Source = $branches[0] }
    if (-not $Source -or $branches.Count -gt 1 -or ($branches.Count -eq 1 -and $branches[0] -cne $Source)) { throw 'DLL GitBranch values must match a single -Source.' }
    $sourceTip = if ($ArtifactsDir) { & git -C $NrfwRepo rev-parse --verify --quiet --end-of-options "$Source^{commit}" }
    $commits = @($dlls.commit | Sort-Object -Unique)
    $identities = @(foreach ($commit in $commits) {
        $resolved = & git -C $NrfwRepo rev-parse --verify --quiet "$commit^{commit}"
        if ($LASTEXITCODE -eq 0) { @{ id = $resolved; resolved = $true } } else { @{ id = $commit; resolved = $false } }
    })
    if (@($identities.id | Sort-Object -Unique).Count -gt 1) { throw "拒绝安装：插件来自不同的提交（$($commits -join ', ')）。$rebuildHint" }
    $identity = $identities[0].id
    $evidence = $sourceTip
    $lineRef = $Source
    if (-not $ArtifactsDir) {
        # Built from the source worktree just now: the stamped commit must be exactly that worktree's HEAD
        # (not "$Source^{commit}", which a tag of the same name could shadow).
        $sourceTip, $headRef = Invoke-NrfwGit $tree @('rev-parse','HEAD','--symbolic-full-name','HEAD')
        if ($headRef -cne "refs/heads/$Source") { throw 'Source branch changed during build.' }
        $evidence = $sourceTip
        if (-not $sourceTip) { throw "拒绝安装：无法解析源 '$Source' 的提交，不能核对插件。请确认本地源分支存在后重试。" }
        if (-not $identities[0].resolved -or $identity -ne $sourceTip) {
            throw "拒绝安装：插件 GitCommit '$($commits[0])' 与源 '$Source' 的提交 '$sourceTip' 不匹配。$rebuildHint"
        }
    } elseif ($identities[0].resolved) {
        # Prebuilt artifacts may come from an older commit of the branch (T-066 behaviour, kept).
        $evidence = $identity
        if (-not $sourceTip) {
            Write-Warning "Source ref '$Source' not found; using artifact GitCommit $evidence."
            $lineRef = $evidence
        } else {
            & git -C $NrfwRepo merge-base --is-ancestor $evidence $sourceTip
            if ($LASTEXITCODE -eq 1) {
                Write-Warning "Artifact GitCommit $evidence is not an ancestor of '$Source'; using the artifact commit."
                $lineRef = $evidence
            } elseif ($LASTEXITCODE -ne 0) { throw "Could not compare artifact ancestry: $Source" }
        }
    } elseif (-not $sourceTip) { throw "Source ref '$Source' not found and no artifact GitCommit can be resolved." }
    else { Write-Warning "Artifact GitCommit $identity cannot be resolved; using '$Source' for ticket and line inference only." }
    if (@($dlls | Where-Object { $null -eq $_.line }).Count -and (Get-NrfwSourceLine $lineRef $evidence) -ne $Line) { throw "Source '$Source' does not belong to line '$Line' at $evidence." }
    if ($dlls.dirty -contains $true) { $dirty = $true }
    elseif ($null -eq $dirty -and $dlls.dirty -notcontains $null) { $dirty = $false }
    if ($dirty -and -not $AllowDirty) { throw 'Dirty build metadata; use -AllowDirty to record that explicitly.' }
    $trunk = if ($Line -eq 'excavation') { 'excavation' } else { 'main' }
    $base = if (!$ArtifactsDir -and $Source -ceq $trunk) {
        # Both HEAD and the checked-out branch were confirmed above.
        $sourceTip
    } elseif ($Line -eq 'excavation') {
        @('refs/heads/excavation', 'refs/remotes/origin/excavation') | Where-Object { & git -C $NrfwRepo rev-parse --verify --quiet $_ 2>$null; $LASTEXITCODE -eq 0 } | Select-Object -First 1
    } else { Get-NrfwMainRefs | Select-Object -First 1 }
    if (-not $base) { throw "Cannot calculate tickets: trunk ref for line '$Line' not found." }
    $titles = if ($base -ne $evidence) { @(Invoke-NrfwGit $NrfwRepo @('log', '--no-merges', '--format=%s', "$base..$evidence")) }
    @{ ref = $Source; commit = $identity; dirty = $dirty; dlls = $dlls; tickets = @(Get-NrfwTickets $Source $titles); sourceCommit = $evidence }
}

function Get-NrfwRefreshRules {
    @{ dirs = @('Mods', 'UserData', 'MelonLoader'); files = @('version.dll', 'steam_appid.txt', $NrfwOverride, $NrfwShortcut, $NrfwCopyMarker) }
}

function Get-NrfwOverrideAncestor([string]$Source, [string]$Target) {
    if (-not [IO.File]::Exists((Join-Path $Target $NrfwOverride))) { return }
    $parent = ''
    foreach ($segment in ($NrfwOverride -split '/' | Select-Object -SkipLast 1)) {
        $parent = ($parent + '/' + $segment).TrimStart('/')
        if (-not [IO.Directory]::Exists((Join-Path $Source $parent))) { return $parent }
    }
}

function Clear-NrfwOverrideSiblings([string]$Target, [string]$Ancestor) {
    # /MIR purges an entire extra directory regardless of /XF. Exclude it, then prune everything but the protected file.
    $keep = Get-NrfwFullPath (Join-Path $Target $NrfwOverride)
    $dir = Join-Path $Target $Ancestor
    while ($dir -ne $keep) {
        foreach ($entry in Get-ChildItem -LiteralPath $dir -Force) {
            if ($entry.FullName -ne $keep -and -not ($entry.PSIsContainer -and (Test-NrfwUnderPath $keep $entry.FullName))) {
                Remove-Item -LiteralPath $entry.FullName -Recurse -Force
            }
        }
        $child = [IO.Path]::GetRelativePath($dir, $keep).Split([IO.Path]::DirectorySeparatorChar)[0]
        $dir = Join-Path $dir $child
    }
}

function Get-NrfwCopyTotals([string]$Root, $Rules) {
    $count = 0; $bytes = [long]0
    $pending = [Collections.Generic.Stack[string]]::new()
    $pending.Push($Root)
    while ($pending.Count) {
        foreach ($item in Get-ChildItem -LiteralPath ($pending.Pop()) -Force) {
            $relative = [IO.Path]::GetRelativePath($Root, $item.FullName).Replace('\', '/')
            if ($item.PSIsContainer) {
                if ($relative -notin $Rules.dirs) { $pending.Push($item.FullName) }
            } elseif ($relative -notin $Rules.files) { $count++; $bytes += $item.Length }
        }
    }
    @{ count = $count; bytes = $bytes }
}

function Get-NrfwGameBuild([string]$Root, [string]$Line) {
    Read-NrfwBuildId (Get-NrfwSteamLayout $Root $Line).manifest $Line
}
