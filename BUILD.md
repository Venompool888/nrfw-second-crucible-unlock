# Build from source

Current main retains the `0.9.17` player defaults and includes the user-approved R17 Third Crucible source (internal core label `0.9.17-third-trial-candidate-r17`), the unchanged `0.3.3` bowgun audio/input component (`NRFWBowgunAudioSync`), and the standalone single-player necromancy plugin (`NRFWNecromancy`, currently `0.18.4`). The latest published stable download remains `0.9.17`; its hashes under `download/` describe that earlier release, not the current main build. See [R17 integration and known limits](research/third-trial/r17-main-integration.md).

## Local requirements

- Windows x64, PowerShell 7, .NET 6 SDK, a locally owned Steam copy of No Rest for the Wicked Build 22928553, and MelonLoader 0.7.3.
- Generated IL2CPP assemblies under `vendor/generated/` and MelonLoader/0Harmony references under `vendor/refs/`. `setup-local-refs.ps1` copies references for all four plugin projects (`CrucibleUnlock`, `BowgunRepair`, `Necromancy`, and `EchoCombo`), including the generated Wwise API reference and the optional `UnityEngine.ImageConversionModule.dll` used by `NRFWNecromancy` for Boss rune PNG icons (`BOSS_RUNE_PNG`).
- Matching `*.rgba.gz` assets for both bowls are included under `src/CrucibleUnlock/Assets/SecondBowlBlood/` and `src/CrucibleUnlock/Assets/ThirdBowlBlood/`.

## Solution and shared build settings

- `Directory.Build.props` centralizes common MSBuild settings across `src/`, `tests/`, and `tools/` (`TargetFramework=net6.0`, `PlatformTarget=x64`, `LangVersion=latest`, `AppendTargetFrameworkToOutputPath=false`, `DebugType=none`, and `VendorDir`/`VendorGeneratedDir`/`VendorRefsDir`), while preserving per-project settings such as `BOSS_RUNE_PNG` in `Necromancy.csproj` and `ImplicitUsings` / `Nullable` options.
- `NRFWMods.sln` includes 36 projects (4 plugins under `src/`, 26 pure-managed test suites under `tests/`, and 6 offline audit tools under `tools/`).

With the game closed, copy the required references from your own installation and build:

```powershell
./setup-local-refs.ps1 -GameRoot 'C:/Games/NoRestForTheWicked'
./verify-local.ps1
```

Adjust `-GameRoot` to your actual installation. `setup-local-refs.ps1` only reads the game installation and copies selected references into this repository's ignored `vendor/` directory. Do not substitute arbitrary game versions: the runtime build guard is intentionally exact.

`verify-local.ps1` auto-detects `./.dotnet/dotnet.exe` when `-Dotnet` is omitted (falling back to `dotnet` on `PATH`). It builds all four plugins, runs the PowerShell regressions (including install tests in temporary fake game directories), runs nine managed suites including `EchoComboTests` and a build-identity PE audit, and runs four hook/IL metadata audits (`BowgunHookAudit`, `BowgunInputMetadataGate`, `NecromancyHookAudit`, `EchoComboHookAudit`). Pure tests use managed fixtures; metadata tools inspect PE/IL without loading game assemblies. Pass `-Dotnet 'C:/path/to/dotnet.exe'` to select a specific .NET 6 executable.

For CI without game files, `.github/workflows/ci.yml` runs 26 pure-managed test projects and the PowerShell playtest checker regression under `tests/` (none of which reference `vendor/`) on push to `main` and pull requests.

For the complete R17 offline gate, use:

```powershell
./verify-third-trial.ps1
```

This runs 28 build, managed regression, PE/JIT metadata and source-resource tasks. Both gates prefer the repository SDK and shorten PATH for Windows child processes. The trial gate prefers `../item-db/.venv/Scripts/python.exe`, otherwise `python` or `py` on PATH. Use `-Dotnet`, `-Python` or `-ReportDirectory` to override its defaults.

The old `package-local.ps1` hash gate was removed. `package_r17.py` records the historical frozen R17 candidate and its installation baseline; this workflow does not regenerate those historical packages or publish a release.

For solution-wide or separate builds:

```powershell
dotnet build NRFWMods.sln -c Release
dotnet build src/CrucibleUnlock/CrucibleUnlock.csproj -c Release
dotnet build src/BowgunRepair/BowgunRepair.csproj -c Release
dotnet build src/Necromancy/Necromancy.csproj -c Release
dotnet build src/EchoCombo/EchoCombo.csproj -c Release
```

These build and verification commands do not install into a real game or launch it. Runtime coverage and limits are recorded in `CHANGELOG.md` and the version-specific `release-manifest.json`; static checks do not establish PS hardware support or audible onset.

For repeated combination playtest builds, enable conflict-resolution reuse in this repository with `git config rerere.enabled true`. When the same ticket branches conflict again, Git can reuse the recorded resolution. Review the resulting diff before committing.

## Local test installation

Copy [`tools/nrfw-lines.example.json`](tools/nrfw-lines.example.json) to `%LOCALAPPDATA%\NRFW\nrfw-lines.json` (create the `NRFW` directory if needed) and set each `gameRoot` and `backupRoot` to an absolute path. This config is shared by all worktrees; `-LinesConfig` takes precedence over `NRFW_LINES_CONFIG`, which takes precedence over the default. Each `gameRoot` must be `<library>/steamapps/common/NoRestForTheWicked`; the loader's build guard looks two levels up for `steamapps/appmanifest_1371980.acf`. Use the original Steam library for `public` and a separate library outside the repository for `excavation` (~45 GB). Keep backup roots outside LocalLow and both `steamapps/common` trees. Backup and excavation save paths must not pass through a junction or symlink.

Close both games before running these commands. `-Create` requires an empty target and copies the game (including an existing MelonLoader installation) and Steam manifest. If the copy already exists in the required layout with its own manifest, verify that the configured excavation path is the copy and use `-Adopt` instead; it registers the copy in `NRFW-COPY.json` and the shared config without copying files. After a Steam update, `-Refresh` requires that marker, mirrors the game and manifest, and preserves the copy's Mods, UserData, MelonLoader, loader proxy, AppID, override CSV and shortcut. Status compares the two manifest build IDs.

```powershell
./tools/nrfw-excavation-copy.ps1 -Create   # new copy only
./tools/nrfw-excavation-copy.ps1 -Adopt    # existing copy instead
./tools/nrfw-excavation-copy.ps1 -Refresh  # after a Steam update
```

Start public builds through Steam. For the excavation copy, keep Steam running and manually open `NRFW 挖掘版.lnk`; `-DesktopShortcut` on `-Create` also places it on the desktop. `-Adopt` leaves existing shortcuts and `steam_appid.txt` alone. Install excavation mode before playing the copy; an unconfigured copy can still use the public save.

Use PowerShell 7, Git and Node.js 22 or newer on Windows. No npm packages are needed. Only the maintainer uses the desktop queue to approve an installation. From the primary checkout, submit a clean ticket branch or its current trunk. A new submission for the same line and ticket replaces the revision. A moved branch must be resubmitted. The web service runs on loopback only and exits after 30 minutes without clients or active work. Requests, isolated combo worktrees and execution logs stay under `%LOCALAPPDATA%/NRFW/queue`. Keep the browser URL and local files private. The local approval gate prevents accidental installs, not hostile processes with the same Windows account.

```powershell
./tools/nrfw-queue.ps1 -Line public -Ticket T-xxx -Source t/T-xxx-slug -Note 'Describe one action and expected result'
./tools/nrfw-queue.ps1 -Line excavation -Ticket T-yyy -Source x/T-yyy-slug -Note 'Describe one action and expected result'
./tools/nrfw-queue.ps1 -Web
./tools/nrfw-status.ps1 -Html
./tools/nrfw-status.ps1 -MarkPlaytested -Line public -Log 'X:/path/to/MelonLoader/Latest.log'
./tools/nrfw-install.ps1 -Rollback 'X:/path/to/backups/install-record' -Session '<你的会话标识>'
```

The excavation save root defaults to `<copy library>/DataStore`, next to `steamapps`. To override it, set `excavation.dataStoreRoot` to an absolute path outside LocalLow, both game directories and both `steamapps/common` trees. Excavation installation requires `NRFW-COPY.json` pointing to the configured original, and `NRFWExcavationMode.dll` in the manifest. The first install copies the public DataStore read-only into staging, verifies every relative path and file size, and rechecks that both games are stopped before replacing any DLLs. A non-empty save root without `NRFW-SEEDED.json` is refused. The copy marker records the seeded root; changing the root requires `-ReseedNewRoot`. The two saves evolve independently and **never sync in either direction**. Later installs stage and verify `backupRoot/excavation-save-<time>` before publishing the backup. No hashes are used, and plugin rollback does not restore saves.

The installer atomically writes `config_overrides.csv` and `UserData/NRFWExcavationMode.json` only in the excavation copy. Rollback restores or removes each file according to the backup record; older records without this information preserve existing files and warn. Public installs refuse either file in the target or a shared `config_overrides.csv` in LocalLow. Status reports isolation as ready only with a valid CSV, matching plugin JSON and a seed marker, plus a post-install log that confirms ready/offline for the copy and reports a datastore at or under the configured root. CSV-only status is not runtime confirmation.

`-Source` selects the matching checked-out Git worktree. The installer builds its plugin projects under `src/` in Release and takes only their own DLLs from `bin/Release/`. The base public set is `CrucibleUnlock.dll`, `NRFWBowgunAudioSync.dll` and `NRFWNecromancy.dll`. A public source containing T-026 automatically includes `NRFWEchoCombo.dll`; excavation likewise includes its own branch-specific plugin projects. Set up the build references in the source worktree first. Alternatively, `-ArtifactsDir` supplies **the whole set** in a flat directory; `-Source` can be inferred if the DLLs agree on `GitBranch`. A resolvable artifact `GitCommit` takes precedence over a moved branch for ticket and ancestry checks. The queue requires clean builds. For exceptional manual maintenance only, `-Maintenance` plus `-ArtifactsDir` or `-ReseedNewRoot` requires an empty or released slot and a local Windows confirmation. Rollback also requires local confirmation. No agent may approve these actions. Without `GitDirty`, a prebuilt DLL's dirty status may be unknown.

Use your own unique `-Session` for every work session (for example, your Claude session ID); replace the placeholder above, do not reuse it or another session's ID. The same requirement applies to `rollback.ps1`. `-Html` writes to `%LOCALAPPDATA%\NRFW\nrfw-status.html` unless you specify a different report path. Do not overwrite another session's unplayed slot without coordination (see [development process §4](docs/DEVELOPMENT-PROCESS.md#4-安装测试版)). Mark only a post-install log with matching plugin identities and gameplay evidence. The script prints the backup path and generates `rollback.ps1` there; both rollback forms restore the backed-up DLLs and captured settings and record a new state. Logs are kept as evidence, not restored over live logs. No script launches the game.

### 试玩后自动核对

用 PowerShell 7，在试玩退出后运行：

```powershell
pwsh -NoProfile -File tools/nrfw-playtest-scan.ps1
pwsh -NoProfile -File tools/nrfw-playtest-scan.ps1 -Json
pwsh -NoProfile -File tools/nrfw-playtest-report.ps1 -Id '<队列 ID>'
pwsh -NoProfile -File tools/nrfw-playtest-scan.ps1 -Ack '<队列 ID>' -Note '已核对'
```

扫描复用双线安装配置（可用 `-LinesConfig` 覆盖），仅将当前安装之后的日志会话入队。枚举日志前后任一次发现对应游戏在运行，就跳过它的 `Latest.log` 和最新归档。会话时间优先读日志开头的完整启动日期时间，否则读归档文件名；`Latest.log` 与归档前 40 行相同则保留归档，无法确定日期的单独 `Latest.log` 不入队。默认打印新入队会话，`-Json` 扫描后列出全部未处理记录。扫描不改游戏或存档，队列保存在 `%LOCALAPPDATA%\NRFW\playtest\`。

两条线共用 Unity 日志。退出后尽早扫描：若 `Player.log` 或 `Player-prev.log` 的 Subsystems 路径与本次游戏根一致，且 UTC 时间与会话重叠，原文会归档到 `%LOCALAPPDATA%\NRFW\playtest\unity-logs\<会话ID>.log`。两份都已轮替时记录 `unity log unavailable (overwritten)`，仍可依据本次游戏的 Windows 应用事件判断退出原因。

报告默认写到仓库外的项目根 `doc/试玩报告/`，也可传 `-OutDir`。输出必须在两条线的游戏根、`excavation.dataStoreRoot` 和 `%USERPROFILE%\AppData\LocalLow` 以外，且路径不可经过 junction/symlink；可用 `-LinesConfig` 覆盖默认双线配置。文件名为 `YYYY-MM-DD-<line>-HHmmss-<id8>.md`，只有 `-Force` 才会替换已有报告。报告中的离线工单检查不是验收结论；按[开发流程 §7a](docs/DEVELOPMENT-PROCESS.md#7a-试玩后核对待验证工单每次试玩都做2026-12-02-维护者要求) 核对证据、填写结论后再 `-Ack`。`-Ack` 只归档队列记录，不会关单或释放试玩槽。
