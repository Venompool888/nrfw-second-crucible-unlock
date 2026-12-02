#Requires -Version 7.0
[CmdletBinding()]
param(
    [Parameter(Mandatory, ParameterSetName = 'Create')][switch]$Create,
    [Parameter(Mandatory, ParameterSetName = 'Refresh')][switch]$Refresh,
    [Parameter(Mandatory, ParameterSetName = 'Adopt')][switch]$Adopt,
    [Parameter(ParameterSetName = 'Create')]
    [Parameter(ParameterSetName = 'Refresh')][switch]$DesktopShortcut,
    [string]$LinesConfig
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'NrfwInstall.Common.ps1')
. (Join-Path $PSScriptRoot 'NrfwInstall.Transaction.ps1')
$LinesConfig = Get-NrfwConfigPath $LinesConfig
$lines = Read-NrfwLines $LinesConfig -Create:$Create
Assert-NrfwOutsideGames $LinesConfig $lines
$source = $lines.public.gameRoot
$target = $lines.excavation.gameRoot
Assert-NrfwOriginal $source
Assert-NrfwGameRoot $source
if (-not $Create) { Assert-NrfwGameRoot $target }
$sourceManifest = (Get-NrfwSteamLayout $source public).manifest
$targetManifest = (Get-NrfwSteamLayout $target excavation).manifest
$sourceLock = Enter-NrfwGameLock $source
try {
    $targetLock = Enter-NrfwGameLock $target
    try {
        if ($Create -and (Test-Path -LiteralPath $target) -and (Get-ChildItem -LiteralPath $target -Force | Select-Object -First 1)) { throw 'Create target is not empty.' }
        Assert-NrfwOriginal $source
        Assert-NrfwGameStopped $source
        Assert-NrfwGameStopped $target
        if ($Adopt) {
            $markerPath = Join-Path $target $NrfwCopyMarker
            Assert-NrfwNoPathLinks $markerPath $NrfwCopyMarker
            $marker = @{ source = $source; createdUtc = [datetime]::UtcNow.ToString('o'); appid = $NrfwAppId }
            if ([IO.File]::Exists($markerPath)) {
                $existing = Read-NrfwJson $markerPath
                if ($existing.seededDataStoreRoot) { $marker.seededDataStoreRoot = $existing.seededDataStoreRoot }
            }
            Write-NrfwJson $markerPath $marker
            $lines.excavation.Remove('sourceBuild')
            Write-NrfwJson $LinesConfig $lines
            "Registered existing excavation copy: $target"
            return
        }
        if ($Refresh) {
            $null = Assert-NrfwCopyMarker $source $target
            Assert-NrfwLine excavation (Read-NrfwState $target) @()
        }
        $rules = if ($Refresh) { Get-NrfwRefreshRules } else { @{ dirs = @(); files = @() } }
        $protectedAncestor = if ($Refresh) { Get-NrfwOverrideAncestor $source $target }
        $excludedDirs = $rules.dirs + @($protectedAncestor | Where-Object { $_ })
        $argsCopy = @($source, $target, '/COPY:DAT', '/DCOPY:DAT', '/R:1', '/W:1', '/NP', '/NFL', '/NDL')
        if ($Refresh) {
            $argsCopy += @('/MIR', '/XD') + @(foreach ($name in $excludedDirs) { Join-Path $source $name; Join-Path $target $name })
            $argsCopy += @('/XF') + @(foreach ($name in $rules.files) { Join-Path $source $name; Join-Path $target $name })
        } else { $argsCopy += '/E' }
        $build = Read-NrfwBuildId $sourceManifest public
        $PSNativeCommandUseErrorActionPreference = $false
        $output = & robocopy @argsCopy
        if ($LASTEXITCODE -ge 8) { throw "Robocopy failed ($LASTEXITCODE):`n$($output -join "`n")" }
        if ($protectedAncestor) { Clear-NrfwOverrideSiblings $target $protectedAncestor }
        $from = Get-NrfwCopyTotals $source $rules
        $to = Get-NrfwCopyTotals $target $rules
        if ($from.count -ne $to.count -or $from.bytes -ne $to.bytes -or $build -ne (Read-NrfwBuildId $sourceManifest public)) {
            throw "Copy verification failed: source $($from.count) files/$($from.bytes) bytes, copy $($to.count) files/$($to.bytes) bytes; check that Steam did not update during the operation."
        }
        $manifestStage = "$targetManifest.$PID.tmp"
        try {
            Copy-NrfwVerified $sourceManifest $manifestStage
            if ((Read-NrfwBuildId $manifestStage excavation) -ne $build -or (Read-NrfwBuildId $sourceManifest public) -ne $build) {
                throw 'Steam build changed during copy. Close Steam updates and rerun the operation.'
            }
            [IO.File]::Move($manifestStage, $targetManifest, $true)
        } finally { [IO.File]::Delete($manifestStage) }
        if ($Create) {
            Set-Content -LiteralPath (Join-Path $target 'steam_appid.txt') -Value $NrfwAppId -Encoding ascii -NoNewline
            $cloned = Read-NrfwState $target
            if ($cloned) {
                Write-NrfwState $target @{ line = 'excavation'; gameRoot = $target; current = $null; history = @(); knownDlls = @(Get-NrfwKnownDlls $cloned | Sort-Object -Unique) }
            }
            # WScript.Shell cannot save a .lnk whose name is outside the ANSI code page (the name is Chinese),
            # so save under an ASCII name and rename it.
            $shell = New-Object -ComObject WScript.Shell
            $temporary = Join-Path $target 'nrfw-shortcut.tmp.lnk'
            $link = $shell.CreateShortcut($temporary)
            $link.TargetPath = Join-Path $target $NrfwExe
            $link.WorkingDirectory = $target
            $link.Save()
            Move-Item -LiteralPath $temporary -Destination (Join-Path $target $NrfwShortcut) -Force
            Write-NrfwJson (Join-Path $target $NrfwCopyMarker) @{ source = $source; createdUtc = [datetime]::UtcNow.ToString('o'); appid = $NrfwAppId }
        }
        if ($DesktopShortcut) { Copy-Item -LiteralPath (Join-Path $target $NrfwShortcut) -Destination ([Environment]::GetFolderPath('DesktopDirectory')) -Force }
        $lines.excavation.Remove('sourceBuild')
        Write-NrfwJson $LinesConfig $lines
        "Verified $($to.count) files / $($to.bytes) bytes. Excavation copy: $target"
    } finally { $targetLock.Dispose() }
} finally { $sourceLock.Dispose() }
