# A receipt identifies a single clean build in this worktree. Never take paths
# or project names from it. Recompute the complete set from the current source.
function Get-NrfwPluginProjects([string]$Root) {
    $projects = [ordered]@{}
    foreach ($p in Get-ChildItem -LiteralPath "$Root/src" -Recurse -Filter '*.csproj' -File) {
        if ($p.DirectoryName -match '[/\\](?:bin|obj)[/\\]') { continue }
        $xml = [xml][IO.File]::ReadAllText($p.FullName)
        $name = $xml.SelectSingleNode('/Project/PropertyGroup/AssemblyName').InnerText ?? $p.BaseName
        if (!$name -or $name -match '[/\\:]') { throw "Invalid plugin name in $p" }
        $projects.Add($p.FullName, [IO.Path]::GetFullPath("$($p.DirectoryName)/bin/Release/$name.dll"))
    }
    if (!$projects.Count) { throw 'No plugin projects under src.' }
    $projects
}

function Get-NrfwFileStamps([string[]]$Paths) {
    $result = [Text.StringBuilder]::new()
    foreach ($path in $Paths) {
        $file = [IO.FileInfo]::new($path)
        if (!$file.Exists -or $file.LinkTarget) { return }
        [void]$result.AppendLine("$($file.FullName)|$($file.Length)|$($file.LastWriteTimeUtc.Ticks)|$($file.CreationTimeUtc.Ticks)")
    }
    $result.ToString()
}

function Get-NrfwBuildOverrides {
    $pattern = '^(MSBuild|Nrfw(Line|Batch|Generate)|_Git|Vendor|Csc|Custom(Before|After)|DirectoryBuild|' +
        'DefineConstants$|Optimize$|Platform(Target)?$|TargetFramework|RuntimeIdentifier|LangVersion$|' +
        'AssemblyName$|OutputPath$|BaseOutputPath$|Version(Suffix|Prefix)?$|RunAnalyzers|NoStandardLib|' +
        'AllowUnsafeBlocks|Debug(Type|Symbols)|Nullable$|Deterministic$|PublicSign$|SignAssembly$|UseAppHost$|DOTNET_MSBUILD)'
    [Environment]::GetEnvironmentVariables().Keys -match $pattern
}

function Get-NrfwBuildInputs([string]$Root, [string]$Sdk) {
    $Root = [IO.Path]::GetFullPath($Root)
    $Sdk = [IO.Path]::GetFullPath($Sdk)
    # The repo uses the stock SDK and fixed references. A build with custom
    # MSBuild inputs is never a source of reusable binaries, or a consumer.
    if (Get-NrfwBuildOverrides) { return }
    $sdkDir = [IO.Path]::Combine([IO.Path]::GetDirectoryName($Sdk),'sdk')
    if (![IO.Directory]::Exists($sdkDir)) { return }
    # Include ignored inputs (resources, shared sources and vendor references).
    # A changed ticket base can change the generated version without moving HEAD.
    $state = @(& git -C $Root --no-optional-locks status --branch --no-ahead-behind --porcelain=v2 -uall)
    if ($LASTEXITCODE -or !$state.Count -or $state[0] -notmatch '^# branch.oid [a-f0-9]+$' -or
        ($state -cnotmatch '^# branch\.')) { return }
    # A first push can add an upstream without changing the build. Keep the
    # actual branch, HEAD and version inputs independent of tracking status.
    $state = @($state -cmatch '^# branch\.(oid|head) ')
    if ($state -cmatch '^# branch.head t/') {
        $state += & git -C $Root for-each-ref '--format=%(refname) %(objectname)' refs/heads/main refs/remotes/origin/main refs/heads/excavation
        if ($LASTEXITCODE) { return }
    }
    $paths = [Collections.Generic.List[string]]::new()
    $paths.Add($Sdk)
    foreach ($folder in [IO.Directory]::EnumerateDirectories($sdkDir)) {
        $paths.Add([IO.Path]::Combine($folder, 'MSBuild.dll'))
    }
    $parent = [IO.Directory]::GetParent($Root)
    while ($parent) {
        foreach ($name in 'global.json','Directory.Build.targets','Directory.Build.props','Directory.Packages.props') {
            $candidate = [IO.Path]::Combine($parent.FullName, $name)
            if ([IO.File]::Exists($candidate)) { $paths.Add($candidate) }
        }
        $parent = $parent.Parent
    }
    foreach ($dir in 'src','vendor/refs','vendor/generated') {
        $base = [IO.Path]::GetFullPath("$Root/$dir")
        if (![IO.Directory]::Exists($base)) { return }
        $pending = [Collections.Generic.Stack[string]]::new()
        $pending.Push($base)
        while ($pending.Count) {
            $folder = $pending.Pop()
            foreach ($sub in [IO.Directory]::EnumerateDirectories($folder)) {
                if ([IO.Path]::GetFileName($sub) -in 'obj','bin') { continue }
                if ([IO.DirectoryInfo]::new($sub).LinkTarget) { return }
                $pending.Push($sub)
            }
            $paths.AddRange([IO.Directory]::GetFiles($folder))
        }
    }
    foreach ($file in [IO.Directory]::EnumerateFiles($Root)) {
        if ($file -match '\.(props|targets|config|json)$') { $paths.Add($file) }
    }
    $paths.Sort([StringComparer]::Ordinal)
    $inputs = Get-NrfwFileStamps $paths
    if ($inputs) { "v2`n$($state -join "`n")`n$inputs" }
}

function Test-NrfwBuildReceipt($Root, $Inputs, $Projects) {
    if (!$Inputs) { return $false }
    $path = "$Root/.tmp/nrfw-install-build.txt"
    if (![IO.File]::Exists($path) -or ([IO.DirectoryInfo]::new("$Root/.tmp")).LinkTarget -or
        ([IO.FileInfo]::new($path)).LinkTarget) { return $false }
    $outputs = Get-NrfwFileStamps $Projects.Values
    $outputs -and [IO.File]::ReadAllText($path) -ceq ($Inputs + $outputs)
}

function Save-NrfwBuildReceipt($Root, $Sdk, $Inputs, $Projects, $Outputs) {
    if (!$Inputs -or !$Outputs -or $Outputs -cne (Get-NrfwFileStamps $Projects.Values) -or
        $Inputs -cne (Get-NrfwBuildInputs $Root $Sdk)) { return }
    $dir = [IO.Directory]::CreateDirectory("$Root/.tmp")
    if ($dir.LinkTarget) { return }
    $temp = "$dir/$([guid]::NewGuid()).tmp"
    try {
        [IO.File]::WriteAllText($temp, ($Inputs + $Outputs))
        [IO.File]::Move($temp, "$dir/nrfw-install-build.txt", $true)
    } finally { [IO.File]::Delete($temp) }
}

function Invoke-NrfwPluginRebuild($Root, $Sdk, $Projects) {
    # SDK 6 drops empty Git configuration values on secondary worker nodes.
    # For independent projects use separate batches in that environment.
    $single = [bool](Get-ChildItem Env:GIT_CONFIG_VALUE_* | Where-Object { !$_.Value })
    if ($single -and $Projects.Count -ge 8 -and
        !($Projects.Keys | Where-Object { [IO.File]::ReadAllText($_) -match '<ProjectReference\b' })) {
        $groups = @(0..3 | ForEach-Object { [ordered]@{} })
        $index = 0
        foreach ($p in $Projects.Keys) {
            $groups[$index++ % $groups.Count].Add($p, $Projects[$p])
        }
        $scriptPath = $PSCommandPath
        $job = $groups | ForEach-Object -Parallel {
            $ErrorActionPreference = 'Stop'
            . $using:scriptPath
            Invoke-NrfwRebuildGroup $using:Root $using:Sdk $_ 1
        } -AsJob
        try {
            Receive-Job $job -Wait -ErrorAction Stop | Out-Host
            if ($job.State -ne 'Completed' -or ($job.ChildJobs | Where-Object State -ne 'Completed')) {
                throw 'Plugin build failed.'
            }
        } finally { Wait-Job $job | Out-Null; Remove-Job $job }
    } else {
        Invoke-NrfwRebuildGroup $Root $Sdk $Projects $(if ($single) { 1 } else { 5 }) | Out-Host
    }
}

function Invoke-NrfwRebuildGroup($Root, $Sdk, $Projects, $Nodes) {
    $list = [IO.Path]::GetTempFileName()
    try {
        [IO.File]::WriteAllLines($list, [string[]]$Projects.Keys)
        $options = @()
        $props = "$Root/Directory.Build.props"
        if ([IO.File]::Exists($props) -and [IO.File]::ReadAllText($props).Contains('<Target Name="ReadNrfwRepository"')) {
            $options += "-p:PublicProps=$props"
        }
        & $Sdk msbuild "$PSScriptRoot/verification/Batch.proj" -restore -t:Build "-m:$nodes" -p:InstallBuild=true -p:Configuration=Release "-p:ProjectList=$list" -v:minimal @options
        if ($LASTEXITCODE) { throw "Build failed (exit $LASTEXITCODE)." }
        $seen = @{}
        foreach ($row in [IO.File]::ReadAllLines("$list.outputs")) {
            $project,$file = $row.Split('|',2)
            if (!$file -or $seen[$project] -or $Projects[$project] -ne $file -or ![IO.File]::Exists($file)) {
                throw "Unexpected plugin build output: $row"
            }
            $seen[$project] = $true
        }
        if ($seen.Count -ne $Projects.Count) { throw 'Incomplete plugin build output.' }
    } finally {
        [IO.File]::Delete($list)
        [IO.File]::Delete("$list.outputs")
    }
}
