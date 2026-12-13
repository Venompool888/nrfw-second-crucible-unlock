#Requires -Version 7.0
# T-122: shared build/verify environment for NRFW tooling. Dot-source it; it defines functions only.
#
# Why a short PATH: cmd.exe treats a PATH longer than about 8K characters as empty, so MSBuild's
# `git` Exec fails silently and builds get stamped with commit "unknown". Long-running agent
# sessions keep an old, bloated PATH even after the user PATH was trimmed.

$script:NrfwEnvNames = @('PATH', 'DOTNET_ADD_GLOBAL_TOOLS_TO_PATH', 'DOTNET_CLI_TELEMETRY_OPTOUT', 'DOTNET_NOLOGO',
    'DOTNET_SKIP_FIRST_TIME_EXPERIENCE', 'DOTNET_GENERATE_ASPNET_CERTIFICATE', 'DOTNET_CLI_HOME', 'NUGET_PACKAGES', 'TEMP', 'TMP', 'NRFW_METHOD_DB')

function Get-NrfwShortPath {
    [CmdletBinding()]
    param([string[]]$Extra = @())
    $windows = $env:SystemRoot
    if (-not $windows) { $windows = [Environment]::GetFolderPath('Windows') }
    $dirs = [Collections.Generic.List[string]]::new()
    foreach ($d in @("$windows\system32", $windows, "$windows\System32\Wbem", "$windows\System32\WindowsPowerShell\v1.0")) { $dirs.Add($d) }
    foreach ($tool in 'git', 'pwsh', 'gh', 'node') {
        $cmd = Get-Command $tool -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($cmd) { $dirs.Add((Split-Path -Parent $cmd.Source)) }
        elseif ($tool -eq 'git') { Write-Warning 'Git not found on PATH; public builds will use the -dev fallback.' }
    }
    foreach ($d in $Extra) { if ($d) { $dirs.Add($d) } }
    $seen = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    (@($dirs | Where-Object { $_ -and $seen.Add($_.TrimEnd('\', '/')) })) -join [IO.Path]::PathSeparator
}

function Resolve-NrfwDotnet {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Root, [string]$Dotnet)
    if ($Dotnet) { return (Get-Command $Dotnet -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source }
    $local = Join-Path $Root '.dotnet/dotnet.exe'
    if (Test-Path -LiteralPath $local -PathType Leaf) { return (Resolve-Path -LiteralPath $local).Path }
    $cmd = Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($cmd) { return $cmd.Source }
    throw "dotnet not found: expected $local (worktree junction to the main checkout's .dotnet) or dotnet on PATH."
}

function Resolve-NrfwPython {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Root, [string]$Python)
    if ($Python) { return (Get-Command $Python -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source }
    $local = Join-Path $Root '../item-db/.venv/Scripts/python.exe'
    if (Test-Path -LiteralPath $local -PathType Leaf) { return (Resolve-Path -LiteralPath $local).Path }
    foreach ($name in 'python','py') {
        $cmd = Get-Command $name -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($cmd) { return $cmd.Source }
    }
    throw "Python not found: expected $local or python/py on PATH."
}

# Offline MethodAddressToToken.db for the ICF audit. Order: $env:NRFW_METHOD_DB, the per-machine
# copy under %LOCALAPPDATA%/NRFW/offline-db, then <root>/vendor/generated. Never the game folder.
function Resolve-NrfwMethodDb {
    [CmdletBinding()]
    param([string]$Root)
    $candidates = @(
        $env:NRFW_METHOD_DB,
        $(if ($env:LOCALAPPDATA) { Join-Path $env:LOCALAPPDATA 'NRFW/offline-db/MethodAddressToToken.db' }),
        $(if ($Root) { Join-Path $Root 'vendor/generated/MethodAddressToToken.db' })
    ) | Where-Object { $_ }
    foreach ($c in $candidates) { if (Test-Path -LiteralPath $c -PathType Leaf) { return (Resolve-Path -LiteralPath $c).Path } }
    $null
}

# Snapshot / restore of every variable Set-NrfwBuildEnvironment may touch, for callers that run in-process.
function Save-NrfwEnvironment {
    $saved = @{}
    foreach ($n in $script:NrfwEnvNames) { $saved[$n] = [Environment]::GetEnvironmentVariable($n, 'Process') }
    $saved
}
function Restore-NrfwEnvironment([Parameter(Mandatory)][hashtable]$Saved) {
    # PowerShell turns $null into '' when it binds a .NET string parameter, so unset variables are removed explicitly.
    foreach ($n in $Saved.Keys) {
        if ($null -eq $Saved[$n]) { Remove-Item -LiteralPath "Env:$n" -ErrorAction SilentlyContinue }
        else { [Environment]::SetEnvironmentVariable($n, $Saved[$n], 'Process') }
    }
}

# Applies the short PATH and isolated .NET state to the current process (child processes inherit it).
# dotnet is resolved first and its directory kept, so a machine-wide SDK still works without the junction.
# Returns the dotnet path.
function Set-NrfwBuildEnvironment {
    [CmdletBinding()]
    param([Parameter(Mandatory)][string]$Root, [switch]$IsolateDotnetHome, [string]$Dotnet)
    $dotnet = Resolve-NrfwDotnet -Root $Root -Dotnet $Dotnet
    $env:PATH = Get-NrfwShortPath -Extra @(Split-Path -Parent $dotnet)
    $env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_NOLOGO = '1'
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
    if ($IsolateDotnetHome) {
        $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
        $env:DOTNET_CLI_HOME = Join-Path $Root '.dotnet-home'
        $env:NUGET_PACKAGES = Join-Path $Root '.nuget'
        $env:TEMP = Join-Path $Root '.tmp'
        $env:TMP = $env:TEMP
        foreach ($d in @($env:DOTNET_CLI_HOME, $env:NUGET_PACKAGES, $env:TEMP)) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
    }
    $db = Resolve-NrfwMethodDb -Root $Root
    if ($db) { $env:NRFW_METHOD_DB = $db }
    $dotnet
}
