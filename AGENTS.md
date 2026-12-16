# AGENTS.md：在本仓库工作的 AI 先读这页

本仓库是《No Rest for the Wicked》的 MelonLoader 自研 mod（第二试炼解锁、死灵起尸、弩音同步等）和配套工具，公开仓库 `Venompool888/nrfw-second-crucible-unlock`。本页是摘要，完整规则见 [docs/DEVELOPMENT-PROCESS.md](docs/DEVELOPMENT-PROCESS.md)，有出入时以完整流程为准。

## 铁律

- 不启动、不操作游戏。试玩只由维护者本人进行。游戏文件、存档、日志只读。
- 不改游戏本体文件，不改源存档。不计算、不比对本地文件哈希。
- 临时恢复手动安装。维护者可直接运行 `tools/nrfw-install.ps1`，无需排队或网页批准。各会话仅在维护者明确指定本次安装时执行，不自行组包、安装、覆盖或回滚。禁止手抄 DLL。目标游戏在运行就停下，不结束进程。
- 不在主检出里切分支，一单一分支一 worktree。

## 两条线：完全独立

| | 公开线 `public` | 挖掘线 `excavation` |
|---|---|---|
| 定位 | 公众可玩、可联机、打磨发布 | 恢复、挖掘未放出内容的沙盒 |
| 主干 | `main` | `excavation` |
| 工单分支 | `t/T-xxx-slug`，从最新 `main` 拉 | `x/T-xxx-slug`，从最新 `excavation` 拉 |
| 第 2 层验证 | `verify-local.ps1` | `verify-excavation.ps1` |
| 游戏 | Steam 原安装目录 | 副本 `<副本库根>\steamapps\common\NoRestForTheWicked`（Steam 库结构，勿挪动） |
| 存档 | 游戏默认 DataStore（Steam 云） | `<副本库根>\DataStore`，强制离线，不上云 |
| 工单与看板 | `main` 的 `docs/tickets/` | `excavation` 的 `docs/tickets/` |
| 版本 / CHANGELOG | `main` 独占纯 `X.Y.Z`，本线 CHANGELOG | 本线自己的 `X.Y.Z`（核心插件也本线递增），本线 CHANGELOG |
| 补充文档 | — | `excavation` 主干上的 `docs/EXCAVATION-BRANCH.md` |

- 两条主干**互不同步、互不合并**。禁止把 `main` 合进 `excavation`，反过来也不行。
- 想把一边的修复带到另一边：在目标线开「移植」工单，重新实现或 cherry-pick，走目标线的全部流程。
- 核心插件（CrucibleUnlock、Necromancy、BowgunRepair）两线各自维护一份。
- 挖掘存档：挖掘模式第一次启用前，从公开线存档一次性复制（存档根为空且没有 `NRFW-SEEDED.json` 时复制；已有该标记就跳过；非空但无标记就拒绝安装）；之后任何方向都不同步。
- 挖掘模式（T-068）：副本 `StreamingAssets\config_overrides.csv` 写 `ForceOfflineMode` 和 `DataStorePath`，`NRFWExcavationMode.dll` 兜底并自检；自检失败，所有挖掘叠加插件停用。
- 两线共用的只有：`tools/`、GitHub issue 编号、隐私规则和铁律。**`tools/` 只在 `main` 上维护，两条线都从主检出（`main` 所在目录，不是 worktree）运行。**
- 线由构建元数据 `NrfwLine` 判定，插件启动横幅 `[nrfw-build] plugin=… version=… line=… commit=…`。版本号只在本线内比较，看版本必须同时看 `line`。

## 工单流程

状态：待审批 → 待做 → 进行中 → 待合入 → 已合入·待试玩验证 → 已验证（关单）/ 试玩未通过（回到进行中或开修复单）。搁置另列。

1. **取号建 issue**：从主检出运行 `./tools/new-ticket.ps1 -Title '标题' -Line tooling -Labels 'task','P1','待审批' -BodyFile './issue-body.md'`（按实际选线和标签）。脚本加锁取号、建单并复查；手工备选见开发流程 1.2。
2. **建单**：issue 加工单文件 `docs/tickets/T-xxx.md`，必须写「线」：public / excavation / tooling（tooling = 只改 `main` 上的 `tools/`、构建配置、验证入口、工具测试和流程文档，不改插件源码），和「依赖」：必须先合入的工单号，没有写「无」（开发流程 1.6）。加归属线标签和唯一阶段标签 `待审批`。public、tooling 工单放 `main`，excavation 工单放 `excavation`，移植工单放目标线。`BOARD.md` 是 GitHub 实时筛选入口，不逐单手改。
3. **审批**：维护者，或维护者授权的协调会话批准，依据写进工单进度记录。批准前不动工（开发中新发现的 bug 除外）。
4. **开 worktree**（在主检出里执行）：
   ```powershell
   git fetch origin
   git worktree add ../crucible-mod-wt/T-xxx -b t/T-xxx-slug origin/main          # public / tooling
   git worktree add ../crucible-mod-wt/T-xxx -b x/T-xxx-slug origin/excavation    # excavation
   ```
   进入新 worktree 后用目录联接补上被忽略的依赖：
   ```powershell
   New-Item -ItemType Junction -Path vendor -Target ../../crucible-mod/vendor
   New-Item -ItemType Junction -Path .dotnet -Target ../../crucible-mod/.dotnet
   ```
5. **开发**：提交小而完整，信息以工单号开头 `T-xxx: …`。公开线工单分支不再手改 csproj 版本；构建自动生成 `-tNNN.r` 或合测后缀，主干发布时只改纯 `X.Y.Z`。挖掘线仍按本线规则。只同步本线主干。
6. **测试**：每次改动从主检出跑 `./tools/nrfw-verify-ticket.ps1 -Root <工单工作树>`，自动选第 1 层（构建 + 纯逻辑测试 + PE 元数据审计，挖掘线加单插件 ICF），范围不明时跑全量。开 PR 和合入前仍跑第 2 层全量（见上表）。第 3 层是维护者试玩加日志。
7. **审查与 PR**：至少一次独立审查；隐私扫描；`git push -u origin <分支>`；`gh pr create --base <本线主干>`，正文写 `Refs #n`（不写 `Closes`）、测试结果、风险、试玩验收点。工单改「待合入」。
8. **合入**：满足下方清单后 `gh pr merge <n> --merge`。随后在本线主干定纯 `X.Y.Z`、写本线 CHANGELOG，工单补合入记录，issue 阶段改为 `待试玩验证`。再拉取最新主干：public / tooling 在主检出里 `git pull --ff-only`；excavation 在 `excavation` 的 worktree 里 `git pull --ff-only`。需要本机缓存时运行 `./tools/sync-ticket-snapshot.ps1`（默认只写本机缓存），不手改看板行。
9. **试玩核对**：见下方「试玩后核对」。通过就关单，没通过写进度记录。

## 安装与状态（在主检出里用 PowerShell 7 执行）

**把等待放在开发收尾阶段。** ChatGPT、Gemini 和其他会话完成可试玩改动后，在最终提交和规定验证结束时，对准备交给维护者的确切分支运行 `./tools/nrfw-prepare-playtest.ps1 -Line <线> -Source '<分支>'`。合入后若改为试玩主干，改用更新后的本线主干准备。只检查或编译工作树，不组包、不占槽、不安装。纯文档和工具工单跳过。成功后简短告知「已备好，未安装」，附线、分支、完整提交号。失败时说明原因。

维护者紧接着说「装上我玩玩」「装上」「安装刚才那个」等，且目标唯一，即已明确授权本次安装。直接执行 `./tools/nrfw-install.ps1 -Line <线> -Source '<刚才的分支>' -ExpectedCommit '<刚才的完整提交号>' -Session '<本会话唯一标识>'`，成功后立即原样转发安装报告。无需再次询问、重新跑全量验证、联网查工单或预先生成状态页。举例、询问和讨论流程不算安装指令。目标不清时只问缺少的信息。提交变化、槽冲突、游戏运行或检查失败时停止，不能自行换版本或绕过保护。见[开发流程 4.2](docs/DEVELOPMENT-PROCESS.md#42-默认节奏主干优先)。

```powershell
./tools/nrfw-install.ps1 -Line public -Source main -Session '<你的会话标识>'
./tools/nrfw-install.ps1 -Line excavation -Source excavation -Session '<你的会话标识>'
./tools/nrfw-status.ps1                       # 两份游戏并排：线、来源提交、工单、试玩情况
./tools/nrfw-status.ps1 -Report               # 当前安装的固定格式报告（转给维护者用）
./tools/nrfw-status.ps1 -Tree                 # 两条线的分支树：装在哪、领先/落后、依赖（-All 列出全部分支）
./tools/nrfw-status.ps1 -Html                 # 同时写一页本地网页：现在装的是什么 + 详情 + 分支树
./tools/nrfw-status.ps1 -MarkPlaytested -Line public -Log '<这次试玩的日志>'
./tools/nrfw-install.ps1 -Rollback '<安装备份目录>' -Session '<你的会话标识>'
```

- 每份游戏一个试玩槽。安装后 `Mods\NRFW-INSTALLED.json` 是这份游戏的唯一权威记录。本机路径只写在 `%LOCALAPPDATA%\NRFW\nrfw-lines.json`（样例 `tools/nrfw-lines.example.json`），细节见 [BUILD.md](BUILD.md#local-test-installation)。
- `-Session` 用自己会话的唯一标识，不照抄示例或别的会话。
- **安装报告**：安装成功后脚本打印「===== NRFW 安装报告 … =====」，把这段**原样**转给维护者，不要只说「装好了」。里面有安装时间、类型、来源分支和提交、包含的工单、依赖、会话。之后再看用 `-Report`。见开发流程 4.6。
- **依赖**：被依赖的工单的代码不在这次安装的提交历史里（没合入主干、本分支没同步主干、或没放进合测包），安装脚本会拒绝。先合入被依赖的工单并同步本分支，或把它放进合测包；`-AllowMissingDependencies` 只在确知不影响试玩时用，并写进工单进度记录。
- **主干优先**：工单过了第 1/2 层和审查就尽快合入本线主干；槽平时装本线主干最新版，一次试玩验证所有「已合入·待试玩验证」的工单。
- **高风险工单**（可能崩溃、改存档、改联机协议）先实机验证再合入：装单工单测试版；同线还有别的待测工单时，建合测包分支 `combo/<线>-YYYYMMDD-n`（从本线主干拉，依次合入各工单分支），版本 `<本线版本>-combo.YYYYMMDD-n`。
- 合测包分支名必须带线：`combo/public-YYYYMMDD-n` 或 `combo/excavation-YYYYMMDD-n`，工具据此判定线。
- 槽被别的会话「已安装未试玩」占用：不覆盖，不擅自 `-Force`。先 `./tools/nrfw-status.ps1` 看对方装了什么；等对方试玩结束，或新建**完整包含对方全部工单**的合测包后用 `-Force` 安装（只此一种情况可用 `-Force`），并在相关工单进度记录写明。见开发流程 4.4。

## 合入清单（协调会话可自主执行）

- 工单已批准；分支已同步本线主干（只同步本线主干）。
- 第 1 层和第 2 层通过。
- 至少一次独立审查（另一个模型，或多角度审查加反驳复核），没有未处理的高、中严重度问题。
- PR 写了 `Refs #n`、测试结果、风险、试玩验收点；隐私扫描通过。
- 合入后立即定版本、写 CHANGELOG、更新工单和 issue 阶段标签 `待试玩验证`，再拉取最新主干（public / tooling 在主检出，excavation 在 `excavation` 的 worktree，都用 `git pull --ff-only`）。
- **不合入**：会动源存档、会自动启动游戏、违反只读铁律的改动；维护者明确「暂缓」的工单。

## 试玩后核对

联网时先从主检出运行 `./tools/sync-ticket-snapshot.ps1` 更新本机两线缓存，再按下面原流程扫描；离线时直接扫描，并用 `playtest-ticket-check.ps1 -Offline` 核对，查看输出的 as-of（`updatedUtc`）判断时效。无网不阻断扫描，不另建定时任务。

```powershell
./tools/nrfw-playtest-scan.ps1                # 只读：找出游戏已退出、尚未分析的试玩会话
./tools/nrfw-playtest-scan.ps1 -Json          # 输出未处理队列
./tools/nrfw-playtest-report.ps1 -Id <会话id>  # 生成本机报告骨架（不入库）
./tools/playtest-ticket-check.ps1 -Log '<这次试玩的日志>'                  # public
./tools/playtest-ticket-check.ps1 -Log '<这次试玩的日志>' -Ref excavation  # excavation
./tools/nrfw-playtest-scan.ps1 -Ack <会话id> -Note '<结论摘要>'
```

1. 先从这次日志的横幅确认实际加载的线、版本和提交，不看游戏目录里现在装的文件。
2. 用 `playtest-ticket-check.ps1` 找出这次包含的待验证工单，逐条按工单「试玩验收」判据核对，同时看相关异常。
3. 全部通过：issue 阶段标签改 `已验证` 并关单，工单补核对记录；实时看板随 GitHub 更新。部分覆盖或有问题：不关单，在进度记录写清确认了哪些、还差哪些，必要时开 bug 单。
4. 只启动到菜单、没进游戏的会话只记录，不验证工单。
5. 分析完用 `nrfw-status.ps1 -MarkPlaytested` 释放槽，再 `-Ack` 这条会话。
6. 不自行回退已合入的主干，启动即崩溃这类明确回归除外（回退也要记录）。需要维护者决定的事写进报告并在通知里点明。

## 现在玩的是哪个版本

- 游戏内常驻角标：公开线「NRFW 公开版 <版本> · <短提交>」（T-070）；挖掘线「NRFW 挖掘版 <版本> · 离线 · 独立存档 ✓/✗」，状态失败时变红（T-068）。可在 MelonPreferences 关闭。
- 游戏外：`./tools/nrfw-status.ps1`，以各自的 `Mods\NRFW-INSTALLED.json` 为准；`-Report` 看固定格式报告，`-Tree` 看分支树和当前安装位置，`-Html` 写成网页。

## 隐私与公开内容

- issue、PR、提交信息、仓库文件都是公开的：不写真实邮箱、真名、角色名（写「测试角色 A / B」）、SteamID、本机路径、存档文件名、服务器地址。
- push 前先 `git fetch origin`，再对分支全部补丁和提交信息跑机器扫描，有命中就改掉，然后人工再看一遍（开发流程 5.3）：
  ```powershell
  git log -p --format='%an <%ae>%n%B' origin/main..HEAD |
    Select-String -Pattern '[A-Za-z]:[\\/]Users[\\/]', '\b7656119\d{10}\b', '(?<!noreply)@(?!users\.noreply\.github\.com)[\w-]+\.[a-z]{2,}'
  ```
  挖掘线把 `origin/main` 换成 `origin/excavation`。
- 提交身份用 GitHub noreply 邮箱；AI 参与的提交带 `Co-Authored-By`。
- 试玩日志、截图、试玩报告只留本机，不进仓库。

## 文档

| 文档 | 内容 |
|---|---|
| [docs/kb/README.md](docs/kb/README.md) | 跨线技术知识库：IL2CPP/钩子、Quantum/资产、联机存档、多 Boss/试炼、武器投射物与版本漂移 |
| [docs/DEVELOPMENT-PROCESS.md](docs/DEVELOPMENT-PROCESS.md) | 完整流程：两线规则、工单、分支与版本、测试分层、安装测试、合入、试玩核对、发布 |
| [docs/tickets/README.md](docs/tickets/README.md)、[BOARD.md](docs/tickets/BOARD.md) | 工单写法与本线 GitHub 实时筛选入口 |
| [BUILD.md](BUILD.md) | 构建、本机线路配置、挖掘副本、安装与回滚 |
| `docs/EXCAVATION-BRANCH.md`（仅 `excavation` 主干） | 挖掘线模块、热键、存档安全、本地验证命令；玩家动作知识库见 `docs/actions/README.md` |
| [CHANGELOG.md](CHANGELOG.md) | 本线版本记录 |
