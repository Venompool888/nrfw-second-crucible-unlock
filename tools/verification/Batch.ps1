#Requires -Version 7.0
# The gate owns the project list and arguments. Batch only the SDK operations
# used by these gates, and reject unknown command shapes instead of losing flags.
function Add-NrfwSdkStep($Steps, [string[]]$Command) {
    $run = $Command[0] -ceq 'run'
    if ($run -and $Command[1] -ceq '--project' -and $Command[3] -ceq '-c' -and
        $Command[4] -ceq 'Release' -and ($Command.Count -eq 5 -or $Command[5] -ceq '--')) {
        $project = $Command[2]
    } elseif (!$run -and $Command[0] -ceq 'build' -and ($Command[2..5] -join ' ') -ceq '-c Release -v minimal' -and $Command.Count -eq 6) {
        $project = $Command[1]
    } else { throw "Unsupported verification step: $($Command -join ' ')" }
    $Steps.Add(@{ Project = (Resolve-Path -LiteralPath $project).Path; Run = $run
                  Parameters = [string[]]@($Command | Select-Object -Skip 6) })
}

function Assert-NrfwBatchOutputs($Steps, $Outputs) {
    foreach ($step in $Steps) {
        $step.Dll = $Outputs[$step.Project]
        if (!$step.Dll) { throw "Missing target output: $($step.Project)" }
        foreach ($arg in $step.Parameters) {
            if ($arg -like '*.dll' -and [IO.Path]::GetFullPath($arg) -notin $Outputs.Values) {
                throw "Audit references a DLL outside the current build: $arg"
            }
        }
    }
}

function Invoke-NrfwBatch($Steps, [string]$Dotnet, [string[]]$Scripts = @()) {
    if (!$Steps.Count) { throw 'Empty verification batch.' }
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $list = [IO.Path]::Combine($env:TEMP, "verify-$([guid]::NewGuid()).list")
    $jobs = @()
    try {
        if ($IsWindows) {
            # Git for Windows cmd/git.exe is a launcher for the native git.exe.
            $launcher = (Get-Command git -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
            if ($launcher -match '\\cmd\\git.exe$') {
                foreach ($prefix in 'ucrt64','mingw64') {
                    $bin = Join-Path (Split-Path $launcher -Parent) "../$prefix/bin"
                    if (Test-Path -LiteralPath "$bin/git.exe") {
                        $env:PATH = (Resolve-Path $bin).Path + ';' + $env:PATH
                        break
                    }
                }
            }
        }
        # Only a complete, clean worktree may supply an install receipt. A
        # missing receipt forces a fresh plugin build before certifying it.
        . "$PSScriptRoot/../NrfwInstall.Build.ps1"
        $root = $PWD.ProviderPath
        $inputs = $null
        $fresh = $false
        if ([IO.Directory]::Exists("$root/src") -and (Get-Command git -ErrorAction Ignore)) {
            $inputs = Get-NrfwBuildInputs $root $Dotnet
            if ($inputs) {
                $plugins = Get-NrfwPluginProjects $root
                if (@($plugins.Keys | Where-Object { $_ -notin $Steps.Project }).Count) { $inputs = $null }
                else { $fresh = !(Test-NrfwBuildReceipt $root $inputs $plugins) }
            }
        }
        if ($Scripts.Count) {
            $jobs += $Scripts | ForEach-Object -Parallel {
                $watch = [Diagnostics.Stopwatch]::StartNew()
                $parameters = @()
                if ($_ -like '*WorkflowGate.Tests.ps1') { $parameters = @('-Dotnet',$using:Dotnet) }
                & pwsh -NoProfile -File $_ @parameters 2>&1
                if ($LASTEXITCODE) { throw "FAILED $_ (exit $LASTEXITCODE)" }
                "SUITE $_ $([math]::Round($watch.Elapsed.TotalSeconds,2))s"
            } -ThrottleLimit 5 -AsJob
        }
        $projects = @($Steps.Project | Sort-Object -Unique)

        # MSBuild worker nodes on SDK 6 drop empty environment variables,
        # which can invalidate inherited Git config. Keep Git metadata intact.
        $nodes = if (Get-ChildItem Env:GIT_CONFIG_VALUE_* | Where-Object { !$_.Value }) { 1 } else { 5 }
        $groups = @(@{ Projects = $projects; List = $list })
        if (!$Scripts.Count -and $nodes -eq 1) {
            # The three trees are independent. Keep project references such
            # as ArsenalTests -> ArsenalRuntimeHarnessTests in one build.
            $groups = @($projects | Group-Object { Split-Path (Split-Path $_) } | ForEach-Object {
                @{ Projects = $_.Group; List = "$list-$([guid]::NewGuid())" }
            })
        }
        $public = [bool]$Scripts.Count
        if ($fresh) {
            foreach ($group in $groups) {
                $source = @($group.Projects | Where-Object { $plugins.Contains($_) })
                if ($source.Count) {
                    [IO.File]::WriteAllLines("$($group.List).plugins", [string[]]$source)
                    $group.FreshPlugins = $true
                }
            }
        }
        $batchDir = $PSScriptRoot
        $builds = $groups | ForEach-Object -Parallel {
            $options = @()
            if ($_.FreshPlugins) { $options += '-p:CleanPlugins=true' }
            if ($using:public) { $options += "-p:PublicProps=$using:batchDir/../../Directory.Build.props" }
            [IO.File]::WriteAllLines($_.List, [string[]]$_.Projects)
            & $using:Dotnet msbuild "$using:batchDir/Batch.proj" -restore -t:Build "-m:$using:nodes" -p:Configuration=Release "-p:ProjectList=$($_.List)" -v:minimal @options 2>&1
            if ($LASTEXITCODE) { throw "Full verification build failed (exit $LASTEXITCODE)." }
        } -ThrottleLimit 3 -AsJob
        try {
            Receive-Job $builds -Wait -ErrorAction Stop
            if ($builds.State -ne 'Completed') { throw 'Batch build failed.' }
        } finally { Wait-Job $builds | Out-Null; Remove-Job $builds }
        $outputs = @{}
        foreach ($row in ($groups | ForEach-Object { [IO.File]::ReadAllLines("$($_.List).outputs") })) {
            $source,$dll = $row.Split('|')
            if (!$source -or !$dll -or $outputs.ContainsKey($source) -or !(Test-Path -LiteralPath $dll -PathType Leaf)) {
                throw "Unexpected MSBuild target output: $row"
            }
            $outputs[$source] = $dll
        }
        Assert-NrfwBatchOutputs $Steps $outputs
        if ($inputs) {
            foreach ($p in $plugins.Keys) {
                if ($outputs[$p] -ne $plugins[$p]) { $inputs = $null; break }
            }
            $built = Get-NrfwFileStamps $plugins.Values
        }
        Write-Host "BUILT $($projects.Count) projects in $([math]::Round($timer.Elapsed.TotalSeconds,2))s"
        $jobs += $Steps | Where-Object Run | Sort-Object { $_.Project -notlike '*Audit.csproj' } | ForEach-Object -Parallel {
            $parameters = $_.Parameters
            & $using:Dotnet $_.Dll @parameters 2>&1
            if ($LASTEXITCODE) { throw "FAILED $($_.Project) (exit $LASTEXITCODE)" }
            "EXECUTED $($_.Project)"
        } -ThrottleLimit $(if ($public) { 3 } else { 5 }) -AsJob
        foreach ($job in $jobs) {
            Receive-Job $job -Wait -ErrorAction Stop
            if ($job.State -ne 'Completed' -or ($job.ChildJobs | Where-Object State -ne 'Completed')) {
                throw 'At least one verification task did not complete.'
            }
        }
        if ($inputs) { Save-NrfwBuildReceipt $root $Dotnet $inputs $plugins $built }
        Write-Host "Full verification executed $(@($Steps | Where-Object Run).Count) managed programs and $($Scripts.Count) PowerShell suites."
    } finally {
        foreach ($job in $jobs) { Wait-Job $job | Out-Null; Remove-Job $job }
        foreach ($group in $groups) {
            [IO.File]::Delete($group.List)
            [IO.File]::Delete("$($group.List).outputs")
            [IO.File]::Delete("$($group.List).plugins")
        }
    }
}
