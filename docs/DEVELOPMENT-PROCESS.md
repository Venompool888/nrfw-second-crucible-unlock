# NRFW mod 开发流程（两条线，仓库标准）

本文是本仓库两条产品线的完整流程。2026-12-02 维护者授权协调会话（Claude）自主决定并执行，取代旧规则里「`main` 单向同步到 `excavation`」「挖掘线叠加只增不改核心插件」两条。

适用对象：维护者、协作者、所有 AI 会话和小弟（pi / Codex / DSH / agy）。挖掘线的补充说明在 `excavation` 主干的 `docs/EXCAVATION-BRANCH.md`。

本文是公开文件：不写本机绝对路径、用户名、邮箱、SteamID、存档文件名。本机路径一律用占位符，例如 `<副本库根>`、`<主检出>`（`main` 所在的主目录）。

## 0. 两条线一页纸

| | 公开线 public | 挖掘线 excavation |
|---|---|---|
| 用途 | 公众可玩、可联机，打磨后发布 | 恢复和挖掘未放出内容的沙盒 |
| 主干 | `main` | `excavation` |
| 工单分支 | `t/T-xxx-slug`，从最新 `main` 拉 | `x/T-xxx-slug`，从最新 `excavation` 拉 |
| 工单文件与看板 | `main` 的 `docs/tickets/` | `excavation` 的 `docs/tickets/` |
| 游戏 | Steam 原安装目录 | 副本 `<副本库根>\steamapps\common\NoRestForTheWicked`（Steam 库结构，勿挪动） |
| 存档 | 游戏默认 DataStore（Steam 云） | `<副本库根>\DataStore`，强制离线、不上云（T-068） |
| 第 2 层测试 | `verify-local.ps1` | `verify-excavation.ps1` |
| 版本与 CHANGELOG | 本线自己的 `X.Y.Z` 和 CHANGELOG | 本线自己的 `X.Y.Z` 和 CHANGELOG（核心插件也是） |
| GitHub 标签 | `line:public` | `line:excavation` |

- **两条主干互不同步、互不合并。** 禁止把 `main` 合进 `excavation`，也禁止反过来。一边的修复要带到另一边，走第 6 节的移植工单。
- 核心插件（CrucibleUnlock、Necromancy、BowgunRepair）两线各维护一份，各自递增版本。
- 挖掘存档以公开线存档为基准：挖掘模式第一次启用前一次性复制，之后两边各走各的，任何方向都不同步。
- 两线共用的只有：
  - 工具链 `tools/`（安装、状态、日志核对脚本）。只在 `main` 上维护，从 `<主检出>` 运行，两条线都用它。
  - GitHub issue 编号空间。
  - 隐私规则和项目铁律（第 9 节）。
- 第三种工单线 **tooling**：只改 `main` 上的 `tools/`、构建配置（`Directory.Build.props`）、验证入口（`verify-*.ps1`）、工具与流程测试（`tests/*.Tests.ps1` 等）和流程文档，不改插件源码；两线共用。分支 `t/T-xxx-slug`，工单放 `main`，标签 `line:tooling`。

## 1. 工单

### 1.1 先有工单再动工

- 所有工作先建工单：GitHub issue（`Venompool888/nrfw-second-crucible-unlock`）加本地文件 `docs/tickets/T-xxx.md`，两边一一对应。一张工单只管一件事。
- 类型：**feature**（玩家用得到的功能或规则）、**task**（几小时内能完成的具体工作，大 feature 先拆）、**bug**（写清在做什么、复现步骤、实际结果、期望结果、脱敏后的证据）。
- 设计讨论、决定和决定的变更都写进工单进度记录，不只留在聊天里。

### 1.2 编号

编号全局唯一。优先在主检出运行以下脚本（标题不带 T 号）；拿到编号和链接后提交本线工单文件：

```powershell
./tools/new-ticket.ps1 -Title '工单标题' -Line tooling -Labels 'task','P1','待审批' -BodyFile './issue-body.md'
```

脚本在本机独占锁里查询全部 open/closed issue、取最大 T 号加一、创建并复查。锁不跨机器；发现同号时按提示改号，不要重复建单。手工备选：协调其他建单人暂停，分页查所有标题，最大号加一，创建后再查一次。

```powershell
gh api --paginate 'repos/Venompool888/nrfw-second-crucible-unlock/issues?state=all&per_page=100' --jq '.[] | select(.pull_request == null) | .title' |
  Select-String -Pattern 'T-(\d+)' -AllMatches | ForEach-Object Matches | ForEach-Object { [int]$_.Groups[1].Value } | Measure-Object -Maximum
```

只看本地 `docs/tickets/` 不够：另一条线的工单不在当前分支上。

### 1.3 线、标签与存放

- 工单表头必须有「线」一行：`public`、`excavation` 或 `tooling`。issue 加对应标签 `line:public` / `line:excavation` / `line:tooling`。
- 其他标签：类型（`feature`、`task`、`bug`）、优先级（`P0`–`P3`）、模块（`area:*`）。阶段只用一个：`待审批`、`待做`、`进行中`、`待合入`、`待试玩验证`、`已验证`、`搁置`、`待核对`；`待决定` 是可叠加的辅助标签。
- 存放：public 和 tooling 工单在 `main` 的 `docs/tickets/`；excavation 工单在 `excavation` 的 `docs/tickets/`。移植工单放目标线。各线 `BOARD.md` 是 GitHub 实时筛选入口，不再逐单登记；工具线归公开视图。GitHub 标签及 open/closed 状态是阶段来源，主检出的 `./tools/sync-ticket-snapshot.ps1` 默认只刷新本机快照；仓库内置种子仅由维护者显式指定 `-SnapshotDirectory ./tools/ticket-snapshots`，经 tooling PR 审查后更新。

### 1.4 审批

- 审批人：维护者，或维护者授权的协调会话。2026-12-02 起 Claude 协调会话可以自主批准、合入、关单，**每次都要在工单进度记录里写明依据**。
- 审批前不动工（去掉 issue 的「待审批」标签才算批准）。例外：开发中新发现的 bug，建单后可以直接修。

### 1.5 状态

| 状态 | 含义 | GitHub |
|---|---|---|
| 待审批 | 刚建单 | 标签 `待审批` |
| 待做 | 已批准，没开工 | 标签 `待做`，issue 打开 |
| 进行中 | 有分支在做 | 标签 `进行中`，issue 打开 |
| 待合入 | PR 已开，第 1、2 层通过，审查通过 | 标签 `待合入`，PR 打开 |
| 已合入·待试玩验证 | 已合入本线主干 | 标签 `待试玩验证`，issue 打开 |
| 已验证 | 试玩日志核对通过；工具线按工单验收 | 标签 `已验证`，issue 关闭 |
| 试玩未通过 | 回到「进行中」，或另开修复单 | 进度记录写明 |
| 搁置 | 暂时不做，代码留在任务分支 | 标签 `搁置` |
| 待核对 | 历史单缺阶段或阶段事实不明 | 标签 `待核对`；缺标签也进入快照待核对区 |

每次转换阶段时先移除旧阶段标签，再加新阶段标签；保持唯一。已关闭但没有 `已验证` 标签的历史单不得自动算已验证，先列入待核对。GitHub 上可实时查看本线全部开放工单；离线状态页使用本机快照并注明页面生成时间；缓存自身记录 `updatedUtc`，不能把页面时间当 GitHub 数据更新时间。旧手工看板可在各线 `BOARD.md` 的固定 Git 链接追溯。

### 1.6 依赖（T-075）

- 工单表头有「依赖」一行：写这张工单**必须先有**的其他工单号，例如 `| 依赖 | T-041、T-052（要用它的数据格式） |`；没有就写「无」。括号里写原因。只写真正的前置条件，「相关」写进「相关工单」。
- 建单时就写；开发中发现新依赖，改表头并在进度记录里写一句。
- 被依赖的工单先合入本线主干（或先一起进合测包），再测依赖它的工单。
- 依赖以本线主干上的工单文件和分支上的工单文件两边合起来为准（主干上后加的依赖也算）。
- 依赖只写同一条线的工单。工具线工单只在 `main` 上，挖掘线工单不要把它写成依赖。
- 安装脚本会按表头检查（在构建之前）。被依赖的工单的代码必须**在这次安装的提交历史里**，满足其一才算：
  - 这个分支从主干拉出（或最后一次同步主干）时，本线主干历史已包含该工单的合入提交；旧看板只作历史兼容证据，实时阶段标签本身不能证明代码已包含；
  - 它的工单分支（`t/T-xxx-…` / `x/T-xxx-…`，本地优先，没有本地分支才看 origin）有自己的提交，且这些提交在这次安装的历史里：已在主干里就算已合入，不在主干里就算随本次一起安装（合测包）。刚建、还没有提交的工单分支不算证据。「自己的提交」不含同步主干的合并提交，也不含从别的工单分支带来的提交（从它拉出或把它合进来的）；标题带本工单号的提交优先。所以工单分支的提交标题一定要以本工单号开头（AGENTS.md 第 5 条）：不带工单号的提交只能尽力判断，叠在别的工单分支上且那个分支后来又有新提交时，可能被算错。
- 被依赖的工单已合入主干、但这个分支还没同步主干，也算没满足：先同步本线主干再装。只在提交标题里提到的工单号不算包含；单工单测试版只算自己的工单，合测包只算它包含的未合入工单分支。
- 依赖没满足就**拒绝安装**，并说明缺哪张、为什么。`./tools/nrfw-status.ps1 -Tree` 的分支树里，依赖没满足的分支会标「✗ T-xxx 依赖 T-yyy：…」。
- 表头里括号中的文字是原因或备注，括号里的工单号不算依赖（`无（相关 T-066）` 就是没有依赖）。
- 在分支上删掉一条依赖，要等这个分支合入后才生效（主干上那份还写着）；在那之前确需安装，用 `-AllowMissingDependencies` 并在进度记录写明。

## 2. 分支与 worktree

- 主干上不能有坏代码。一单一分支一 worktree：

  | 线 | 分支 | 拉出点 |
  |---|---|---|
  | public | `t/T-xxx-slug` | 最新 `main` |
  | excavation | `x/T-xxx-slug` | 最新 `excavation` |
  | tooling | `t/T-xxx-slug` | 最新 `main` |

- 建 worktree（在 `<主检出>` 里运行）：

  ```powershell
  git fetch origin
  git worktree add ..\crucible-mod-wt\T-xxx -b t/T-xxx-slug origin/main          # public / tooling
  git worktree add ..\crucible-mod-wt\T-xxx -b x/T-xxx-slug origin/excavation    # excavation
  ```

  worktree 里没有被忽略的 `vendor/` 和 `.dotnet/`，用目录联接指回 `<主检出>`：

  ```powershell
  cmd /c mklink /J ..\crucible-mod-wt\T-xxx\vendor vendor
  cmd /c mklink /J ..\crucible-mod-wt\T-xxx\.dotnet .dotnet
  ```

- **不在 `<主检出>` 里切分支。** 它始终停在 `main`。
- 提交小而完整，信息以工单号开头：`T-001: …`。提交身份用 GitHub noreply 邮箱，AI 参与的提交带 `Co-Authored-By`。
- 经常把**本线主干**合进自己的分支，合完重跑测试。只同步本线主干，不碰另一条线。
- 不把别的会话没合入的工单分支混进自己的分支。唯一例外是合测包分支（第 4 节），它只用来试玩，永不合入主干。

## 2a. 版本号与构建标识

### 线由构建元数据判定

- 构建把 `GitBranch`、`GitCommit`、`GitDirty`、`BuildTimeUtc`、`NrfwLine` 写进 `AssemblyMetadata`（T-067）。取不到的项记为 `unknown`。
- `NrfwLine` 的判定顺序：
  1. 显式覆盖 `-p:NrfwLine=public|excavation` 优先。
2. 按分支名：`main`、`combo/public-*`（及旧名 `combo/t…`）为 `public`；`excavation`、`excavation/*`、`x/*`、`combo/excavation-*` 为 `excavation`。
  3. 其他分支（含 `t/*` 和 detached HEAD）按 Git 历史：`git merge-base HEAD excavation` 是 `main` 或 `origin/main` 的祖先时为 `public`，否则为 `excavation`。判定不了时，`t/*` 回退为 `public`，其余为 `unknown`。
- 插件在 `OnInitializeMelon` 一开始打印横幅：

  ```text
  [nrfw-build] plugin=<名> version=<版本> line=<线> branch=<分支> commit=<短提交> dirty=<true/false/unknown> built=<UTC ISO8601>
  ```

  同一份游戏里公开线和挖掘线插件混装时打印 `WARN`。
- **版本号只在本线内比较。** 两条线的 `0.12.0` 不是同一个东西。看版本必须同时看 `line`。

### 两线各自的版本规则

| | 公开线 | 挖掘线 |
|---|---|---|
| 主干正式版 | `main` 独占纯 `X.Y.Z` | `excavation` 独占本线的纯 `X.Y.Z`，核心插件也在本线自己递增 |
| 单工单测试版 | `<main版本>-tNNN.r`，例 `0.11.4-t070.1` | `<本线版本>-tNNN.r`，例 `0.12.0-t068.2` |
| 合测包 | `<main版本>-combo.YYYYMMDD-n` | `<本线版本>-combo.YYYYMMDD-n` |

- 公开线工单分支不再手改 csproj 版本，主干发布时只改纯 `X.Y.Z`。构建按检出的分支生成显示版本：`t/T-NNN-*` 的 `r` 是从与 `origin/main` 的 merge-base 到 HEAD 的提交数（无远端引用才用本地 `main`）；`combo/public-YYYYMMDD-n` 直接取日期和序号。其他分支、detached HEAD、无 Git 用 `-dev`。旧分支 csproj 已带后缀则原样使用；挖掘线仍按本线规则。
- 未合入的分支禁止用纯 `X.Y.Z` 作为构建产物的显示版本。
- 合入主干时把版本定为纯 `X.Y.Z`（`Z`：bug 修复和小改；`Y`：新功能），写进本线的 CHANGELOG。
- 旧格式（`<基线>-combo.t017-t018.1`、分支 `combo/t041-t062-t063`）仍可被工具识别，新包不再用。

## 3. 测试分层（本项目的「CI」）

本项目**不能自动启动游戏**，没有实机自动测试层，由维护者试玩加插件日志代替。

| 层 | 什么时候 | public / tooling | excavation |
|---|---|---|---|
| 1 | 每次改动 | 对应插件构建 + 纯逻辑测试 + PE 元数据审计（如 `tools/NecromancyHookAudit`），不开游戏 | 同左，用本线的测试和审计 |
| 2 | 开 PR 前、合入前 | `./verify-local.ps1`；涉及试炼内容再跑 `./verify-third-trial.ps1`（需要本地离线资源） | `./verify-excavation.ps1`（全部插件构建、纯逻辑测试、Hook 审计、ICF 审计） |
| 3 | 维护者试玩 | 维护者本人启动游戏，插件把关键步骤写进日志，试玩后按第 7 节核对 | 同左 |

- 挂 hook 的方法签名必须由第 1 层元数据审计逐个核对，不能只靠编译通过。
- bug 修复带回归测试：能写成纯逻辑测试的就写（修复前失败、修复后通过）；只能实机观察的，在工单「试玩验收」一节写明日志判据（看哪一行、什么值算修好）。
- 新测试要能失败：用几组错误输入证明判定会挂。不准改弱或删除断言、跳过测试、对特定输入特判。
- 插件日志带来源、时间和关键参数（实体、槽位、版本），方便和试玩时间点对上。调试循环：先有可复现的失败（日志哪一行）→ 加诊断或测试验证猜想 → 定位 → 修 → 回归。不靠猜着改。
- 在主检出用 PowerShell 7 运行。日常第 1 层用 `./tools/nrfw-verify-ticket.ps1 -Root <工单工作树>` 自动选择相关项目。共享改动、跨插件或范围不明时自动跑全量。手动指定项目仍可用 `tools/nrfw-verify-plugin.ps1`。范围和限制见 [协调会话工作流工具](WORKFLOW-TOOLS.md)。

- 开 PR 和合入前，两线第 2 层统一从主检出用 `./tools/nrfw-verify-full.ps1 -Root <工作树>` 执行。该入口使用工作树自己的本线检查清单，批量构建、并行验证，全部通过才成功。需要逐项诊断时加 `-Serial`。试炼专项验证仍按上表执行。

## 4. 安装测试版

### 4.1 基本规则

- **只用 `tools/nrfw-install.ps1` 安装**，禁止手抄 DLL。命令在 `<主检出>` 根目录的 PowerShell 7 里运行。本机线路配置、建副本、刷新和回滚见 [BUILD.md](../BUILD.md#local-test-installation)。
- 每份游戏一个试玩槽：公开线一个，挖掘线一个，互不占用。
- 每次都传自己的唯一 `-Session`（例如本会话 ID）。不要照抄示例或别的会话的标识。
- 脚本自己会：检查目标游戏已退出（在运行就停下，不结束进程）；备份相关 DLL、配置和日志；整套替换 NRFW 插件；写 `Mods\NRFW-INSTALLED.json`；生成回滚脚本。不计算哈希。
- 挖掘线安装还会（T-068）：在副本的 `StreamingAssets\` 写 `config_overrides.csv`；清单里必须有 `NRFWExcavationMode.dll`；公开线目标里出现这个 csv 时拒绝安装。存档种子按挖掘存档根的状态处理：
  - 根为空、没有 `NRFW-SEEDED.json`：一次性从公开线 DataStore 复制种子（只读源存档，写标记）。两份游戏都须已退出，否则拒绝。
  - 有 `NRFW-SEEDED.json`：跳过复制。
  - 根非空但没有标记，或已绑定的根缺标记：拒绝安装。先查明原因，不要手动补标记。
  - 改换存档根：加 `-ReseedNewRoot`。

```powershell
./tools/nrfw-install.ps1 -Line public -Source main -Session '<会话标识>'
./tools/nrfw-install.ps1 -Line excavation -Source excavation -Session '<会话标识>'
./tools/nrfw-install.ps1 -Line public -Source t/T-xxx-slug -Session '<会话标识>'
./tools/nrfw-install.ps1 -Rollback '<备份目录>\install-<时间>-<线>' -Session '<会话标识>'
```

`-Source` 选中已检出的对应 worktree。来源有未提交改动时默认拒绝，`-AllowDirty` 才继续，并在状态里标为 dirty。

### 4.2 默认节奏：主干优先

- 工单通过第 1、2 层和审查后，尽快合入本线主干（第 5 节）。
- 试玩槽平时装**本线主干最新版**。一次试玩同时验证所有「已合入·待试玩验证」的工单，不用轮流排队。
- 临时恢复手动安装。维护者可直接运行主检出的安装脚本，无需排队或网页批准。开发、协调和自动化会话仅在维护者明确指定本次操作时组包、安装或回滚。合入、空槽、排队都不会自动安装。
- 可试玩改动交付前，先完成规定的验证。最后一次提交、推送或合入后，在主检出对实际要试玩的分支运行 `./tools/nrfw-prepare-playtest.ps1 -Line <public 或 excavation> -Source '<分支>'`。已合入的改动先更新本线主干，再准备该主干。未合入时使用该工单的实际分支。仅做文档或工具改动时无需准备。准备只会核对或构建工作树中的 Release 输出，不生成合测包，不占用试玩槽，不接触游戏、存档或安装配置，不能代替验证或安装。看到 `BUILD READY` 后才提示「已备好，未安装」，附线、分支、完整提交号，保留这些信息供下一条指令使用。准备失败则说明具体阻碍。
- 如果紧接着收到「装上我玩玩」等明确请求，且上下文只有一个已备好的目标，直接执行下列命令。无需重复确认、等待网络、再次跑全量或先查状态页。成功后按 4.6 立即原样转发报告。勿把示例、提问、未来意向当作当前安装请求。多个候选无法区分时只澄清目标。未提前准备的明确安装请求仍可按 4.1 执行。不要跨会话猜测「最近一次」指的是哪个版本。

```powershell
./tools/nrfw-install.ps1 -Line <线> -Source '<刚才的分支>' -ExpectedCommit '<完整提交号>' -Session '<本会话唯一标识>'
```

安装脚本照常即时检查游戏、槽、来源、依赖和备份。相同提交的产物失效时会重建。分支已移动时停止，报告变化，不移除提交限制来改装其他版本。游戏运行、槽冲突及其他拒绝按原规则处理。安装成功也不启动游戏。

### 4.3 高风险工单：先试玩再合入

可能崩溃、会改存档、会改联机协议的工单，先实机验证再合入：

- 同线没有别的待测工单：装单工单测试版（`-Source t/T-xxx-slug` 或 `x/T-xxx-slug`）。
- 同线还有别的待测工单：建合测包分支 `combo/<线>-YYYYMMDD-n`，从本线主干拉，依次合入各工单分支：

  ```powershell
  git fetch origin
  git worktree add ..\crucible-mod-wt\combo-public-20261203-1 -b combo/public-20261203-1 origin/main
  git -C ..\crucible-mod-wt\combo-public-20261203-1 merge --no-ff t/T-xxx-slug
  git -C ..\crucible-mod-wt\combo-public-20261203-1 merge --no-ff t/T-yyy-slug
  ```

  公开线构建自动生成 `<主干版本>-combo.YYYYMMDD-n`，不为测试号提交 csproj；挖掘线按本线规则设置版本。合并提交标题写成员工单号。跑第 1、2 层，再 `-Source combo/public-20261203-1` 安装。
- 合测包分支只用于试玩，**永不合入主干**。试玩通过后，各成员工单分别走第 5 节合入。
- 合测包公布（装好或交给维护者试玩清单）后**冻结**：这期间修好的新工单进下一轮，不再重组本轮包；确需替换（例如本轮包有启动即崩溃的问题）时，新包换新序号并作废旧包，清单同步改名。
- 合测包分支名必须带线：公开线 `combo/public-YYYYMMDD-n`，挖掘线 `combo/excavation-YYYYMMDD-n`；`Directory.Build.props` 与安装脚本按此判定线，挖掘线合测包的工单清单以 `excavation` 为基线计算。
- 工单有「依赖」且被依赖的工单的代码不在这个分支里（还没合入本线主干，或已合入但本分支没同步主干）时，单工单测试版装不上（见 1.6）：先合入被依赖的工单并同步本分支，或把它一起放进合测包。只有确知不影响试玩时才加 `-AllowMissingDependencies`，并在工单进度记录写明原因。

### 4.4 槽被占用

脚本报告槽被别的会话「已安装未试玩」占用时：

1. **停下，不覆盖。** 先 `./tools/nrfw-status.ps1`（或 `-Tree`）看对方装的是什么分支、哪些工单、什么时候装的。
2. 二选一：
   - 等对方试玩结束、标记试玩后再装；
   - 把自己的工单并进对方的合测包（或以对方的来源为基础新建合测包），新包**完整包含对方安装的全部工单**，再安装。只有这种情况可以加 `-Force`，状态文件会记录被覆盖的会话；同时在相关工单进度记录里写明。
3. 不在其他情况下用 `-Force`。
4. 占槽会话暂未响应时，保留当前安装，告知维护者。

### 4.5 释放试玩槽

按第 7 节分析完这次试玩日志后，标记试玩，释放槽：

```powershell
./tools/nrfw-status.ps1 -MarkPlaytested -Line public -Log '<队列记录里的 logPath>'
```

`-Log` 用扫描队列记录里的 `logPath`，即归档日志 `MelonLoader\Logs\<会话>.log`。之后又启动过游戏时不要用 `Latest.log`：它已被新会话覆盖。

只标记安装之后、插件身份一致、确实进入了游戏的日志。只启动到菜单不算试玩。

### 4.6 安装报告：不要只说「装好了」（T-075）

几个会话并行时，维护者回来要能一眼分清现在装的是谁、什么时候、包含哪些工单。所以：

- 安装成功后，`nrfw-install.ps1` 会打印一段「===== NRFW 安装报告 … =====」。**安装的会话必须把这段原样转给维护者**，不改写、不只说「装好了」「已安装」。报告里有：游戏（线）、安装时间（本机时间和 UTC）、类型（主干 / 单工单测试版 / 合测包 / 回滚）、来源分支和提交、各插件版本、包含的工单（相对本线主干）、依赖是否满足、会话、覆盖了谁、试玩槽状态、回滚目录名。
- 事后想再看，或怀疑别的会话后来又装过：`./tools/nrfw-status.ps1 -Report` 打印当前记录的同一格式报告。报告以 `Mods\NRFW-INSTALLED.json` 为准，谁最后装的就是谁。
- 报告的「安装时间」和你自己记得的时间对不上，说明之后有别的会话装过，以报告为准，并告诉维护者。
- 没有成功安装就不要说装了；安装被拒绝（槽被占用、依赖没满足、游戏在运行）时，原样转告脚本的拒绝原因。

## 5. 合入主干

### 5.1 谁来合

协调会话（维护者授权主导本项目的 Claude 会话）可以自主判断并合入，在工单进度记录里写明依据。其他会话和小弟把工单做到「待合入」为止。

### 5.2 合入前判断清单（全部满足）

1. 工单已批准。
2. 分支已与**本线主干**同步，同步后重跑测试。
3. 第 1 层 + 第 2 层通过（public / tooling：`verify-local.ps1`；excavation：`verify-excavation.ps1`）。
4. 至少一次独立审查（另一个模型审 diff，或多角度审查加反驳复核），没有未处理的高、中严重度问题。审查要包括测试的改动。
5. PR 已开：正文写 `Refs #n`、改了什么、第 1/2 层结果（附通过数）、风险、试玩验收点。
6. 隐私扫描通过（5.3）。
7. 高风险工单（4.3）已有一次通过的试玩。
8. **联机确定性**：凡依据本机状态（本机配置、墙钟、托管字典、本机错误计数）决定是否写模拟帧的改动，要么只在确认离线时执行（`Frame.Game?.IsOffline == true`），要么改成只看帧内容的无状态判断；中途加入的玩家拿不到这些本机状态。表现层异常不得关掉模拟逻辑。
9. **不让能用的功能退化**：修法若会让今天能用的功能失效或变差（例如为了保险把整段逻辑在线退回原生、把查询改成只认同一帧），必须写清代价并由协调会话取舍；代价大于原问题时改记「已知限制」，另找办法。

**不合入：** 任何会改动源存档、会自动启动游戏、违反只读铁律的改动；维护者明确说「暂缓」的工单。

**审查做法（2026-12-03 验证有效）：**
- 找问题：同一片代码交给两种不同模型各扫一遍（例如 DSH 与 pi），结果几乎不重叠；合并后交第三个审查者逐条判「成立 / 不成立」，清单里混入一条编造的、明显不成立的条目当诱饵，诱饵被判成立就整轮不可信。
- 修完：另一个模型只读复审 diff；意见交回原实现会话（保留上下文）修，复审到没有高、中问题为止，一般 1–3 轮。
- 原生结论（地址、字段、调用顺序）至少由协调会话亲自反汇编或读原始数据抽查一条。

### 5.3 隐私扫描

分支的全部补丁和提交信息里不能出现真实邮箱、玩家名或角色名、SteamID、本机路径、存档文件名、服务器地址。指代角色写「测试角色 A / B」。先跑机器检查，再人工看一遍补丁里的名字和文件名：

```powershell
git log -p --format='%an <%ae>%n%B' origin/main..HEAD |
  Select-String -Pattern '\b[A-Za-z]:[\\/](?!path[\\/]to)', '\b7656119\d{10}\b', '(?<!noreply)@(?!users\.noreply\.github\.com)[\w-]+\.[a-z]{2,}'
```

挖掘线把 `origin/main` 换成 `origin/excavation`。盘符路径规则会命中所有本机路径（包括 `D:` 上的副本库、备份根、`SteamLibrary`），逐条人工判断；真实路径改成占位符再推。

### 5.4 推送、PR、合入

```powershell
git push -u origin t/T-xxx-slug
gh pr create --base main --title 'T-xxx: <标题>' --body-file <PR说明文件>
```

挖掘线用 `--base excavation`。正文写 `Refs #n`，**不写 `Closes`**，合入时不自动关单。

记录只写一处为准：改了什么、测试数、审查结论、风险、试玩验收点写在 **PR 正文**；工单进度记录写一行结论加 PR 链接；issue 只用标签表示阶段，评论只在阶段变化或需要维护者注意时写。

满足 5.2 后合入（保留合并提交）：

```powershell
gh pr merge <PR号> --merge
```

### 5.5 合入后立即做

1. 在本线主干上把涉及插件的版本定为纯 `X.Y.Z`，写本线 CHANGELOG，提交 `T-xxx: Release …` 并推送。
2. 工单状态改「已合入·待试玩验证」，填「合入提交」，补进度记录（含合入依据）；不手改本线 `BOARD.md` 的工单行。
3. issue 移除旧阶段标签、加 `待试玩验证`，留一条完成说明：原因、改法、测试结果、PR 链接、试玩验收点。需要离线状态页新数据时刷新本机快照。
4. 拉取最新主干：public / tooling 在 `<主检出>` 里 `git pull --ff-only`；excavation 在 `excavation` 的 worktree 里 `git pull --ff-only`。
5. 告知维护者可手动安装的本线来源（4.2）。

## 6. 跨线移植

- 想把一条线的修复带到另一条线：在**目标线**开一张移植工单，标题写「移植 T-xxx 到 <线>」，正文引用原工单。
- 在目标线的工单分支上重新实现，或 `git cherry-pick -x <提交>`，按目标线的规则构建、测试、审查、合入，版本也按目标线递增。
- 禁止用 `git merge main` 进 `excavation` 或反过来来「顺便」带改动。
- tooling 工单不需要移植：工具只在 `main` 上，两线都从 `<主检出>` 运行。

## 7. 试玩后核对

- 试玩只能由维护者本人进行。试玩前在工单里定具体目标（例如「召一个随从，传送后血量不回满」）。
- 原始素材（日志、截图、录音）只留本机，不进仓库。问题对应到工单，严重程度按影响 × 频率。
- 报告的退出类型为「看门狗异常风暴」时，先看「Unity 日志与退出原因」的风暴分组，再按首末 UTC 到归档日志核对原始异常与堆栈。
- 修好的工单在包含它的那次试玩核对通过后才标「已验证」。
- 维护者玩完不一定会说。核对由 7b 的定时任务自动触发；会话里收到试玩消息时按 7a 手动做。两者判据相同。

## 7a. 试玩后核对待验证工单（手动）

联网时先在 `<主检出>` 运行 `./tools/sync-ticket-snapshot.ps1`，只更新本机两线缓存，再按原流程扫描、出报告和逐条核对。离线时直接扫描，核对脚本加 `-Offline`；以输出的 as-of（`updatedUtc`）时间判断缓存时效，过旧或不明时保持 `UNKNOWN` 并人工核对，不强制联网。

每次分析试玩日志，都要顺带核对本线所有带「待试玩验证」标签的工单（issue 开着或已关都算）：

1. **先确认这次实际加载的版本。** 从这次试玩的 MelonLoader 日志读 `[nrfw-build]` 横幅（老插件读 `<插件名> v<版本>`），不要看游戏目录里现在装的文件，别的会话可能在试玩后换过。同时看 `line=`，确认是哪条线。
2. **列出这次包含哪些待验证工单**（在 `<主检出>` 运行）：

   ```powershell
   ./tools/playtest-ticket-check.ps1 -Log '<这次试玩的日志>'
   ./tools/playtest-ticket-check.ps1 -Log '<这次试玩的日志>' -Ref excavation
   ```

   第一行用于公开线，第二行用于挖掘线；无网络时加 `-Offline`。脚本只读：按横幅提交号判断每张工单的合入提交是否被这次构建包含，没有横幅的插件只对纯 `X.Y.Z` 按主干基线判断；测试版缺构建提交号时标为 `UNKNOWN`，后缀不能证明包含工单。结论：
   - `INCLUDED`：包含；
   - `NOT-INCLUDED`：不包含；
   - `PARTIAL`：改了多个插件，只包含一部分；
   - `UNKNOWN`：判断不了，人工核对；
   - `NO-PLUGIN-CODE`：只改了文档或工具。

   只有启动日志、没进入游戏的会话判为「未进入游戏，不能验证」。
3. **逐条核对。** 对每张包含的工单，按工单「试玩验收」一节的日志判据逐条核对，同时看这次日志里有没有与该改动相关的异常、`FAIL`、`SKIPPED`、`DESYNC`。日志读取按项目约定委派子代理，主会话核对关键证据。
4. **全部通过 → 关单：**

   ```powershell
   gh issue edit <n> --remove-label 待试玩验证 --add-label 已验证
   gh issue close <n> --comment '<核对说明>'
   ```

   issue 已关闭的只改标签并留言。核对说明写：日志会话时间、线、加载版本、逐条判据和对应日志行（脱敏）。工单状态改「已验证」并补进度记录；GitHub 实时筛选随标签更新，离线状态页按需刷新快照。
5. **只覆盖一部分**（例如联机验收点这次没玩到）**或发现问题：** 不关单，在进度记录写清这次确认了哪几条、还差哪几条。问题按第 3 节调试循环处理；需要时回到「进行中」或另开 bug 单。
6. 这次没包含的工单不动，留到包含它的那次试玩。
7. 分析完成后按 4.5 标记试玩，释放槽。

## 7b. 自动核对（定时任务）

本机定时任务 `nrfw-playtest-check`（Claude 桌面 scheduled task，日间每 30 分钟）按下面的顺序做。手动补跑时也照这个顺序。

联网可先从 `<主检出>` 运行 `./tools/sync-ticket-snapshot.ps1` 更新本机缓存，再从第 1 步扫描；无网时直接从第 1 步继续，使用缓存/种子并查看 as-of（`updatedUtc`），不新增定时任务、不因无法刷新阻断扫描。

1. **扫描**（只读）：

   ```powershell
   ./tools/nrfw-playtest-scan.ps1 -Json
   ```

   扫两份游戏的 `MelonLoader\Logs\*.log` 和 `Latest.log`，找出「游戏已退出、尚未分析」的会话，写入 `%LOCALAPPDATA%\NRFW\playtest\queue\`。每条记录有：线、日志路径、起止时间、当时的安装状态快照、加载的插件与横幅、游戏活动和世界进入证据、MelonLoader 异常计数、`EXCAVATION MODE` 状态。扫描也会按游戏根和 UTC 时间重叠归档共享的 `Player.log` 或 `Player-prev.log`，记录 Unity E/X 统计、退出标记与会话结束后 30 秒内的应用崩溃事件；轮替后两份都不匹配时仍入队。没有新会话就结束。
2. **出报告骨架**，每个新会话一份：

   ```powershell
   ./tools/nrfw-playtest-report.ps1 -Id <队列记录ID>
   ```

   写到项目工作目录的 `doc/试玩报告/YYYY-MM-DD-<线>-<时间>.md`（仓库外，本机）。内容含版本、插件、横幅一致性、游戏活动和世界进入证据、异常摘要、Unity 日志与退出原因、`playtest-ticket-check` 结果。
3. **子代理读日志**：区分日志会话和实际加载版本，列关键计数和异常。主会话核对关键证据，填报告的「核对结论」小节。
4. **按判据处理工单**（同 7a 第 3–6 步）：通过的关单；没通过的写进度记录，必要时开 bug 单。
5. **只启动到菜单、没进游戏的会话**：只记录，不验证工单，不标记试玩。
6. **释放槽**：进入了游戏的会话，按 4.5 执行 `-MarkPlaytested`。
7. **确认队列**：

   ```powershell
   ./tools/nrfw-playtest-scan.ps1 -Ack <队列记录ID> -Note '<一句话结论>'
   ```

8. **通知维护者**：推送一行摘要（线、版本、几张通过、几张未通过、报告文件名）。

需要维护者决定的事（判据不明确、疑似回归要不要回退）写进报告，并在通知里点明。不自行回退已合入的主干。唯一例外是启动即崩溃这类明确回归：可以回退，回退也要写进工单、报告和通知。

## 8. 「现在玩的是哪个版本」

| 在哪看 | 看什么 |
|---|---|
| 游戏内，公开线 | 屏幕角落常驻小字「NRFW 公开版 <版本> · <短提交>」，由 CrucibleUnlock 显示（T-070）。测试版带「· 测试版」，混装时变红 |
| 游戏内，挖掘线 | 「NRFW 挖掘版 <版本> · 离线 · 独立存档 ✓/✗」，由 NRFWExcavationMode 显示（T-068）。自检失败时变红，挖掘叠加插件全部停用 |
| 游戏外 | `./tools/nrfw-status.ps1`：两份游戏并排，列出线、来源分支和提交、类型、包含的工单、谁什么时候装的、是否已试玩、横幅与状态文件是否一致、挖掘存档是否已隔离 |
| 安装报告 | `./tools/nrfw-status.ps1 -Report`：每份游戏一段固定格式的报告（见 4.6），可以直接转给维护者 |
| 分支树 | `./tools/nrfw-status.ps1 -Tree`（`-Line public` 只看一条线）：每条线的主干和所有在做的分支，标出当前装在哪个分支、装的是不是分支最新提交、领先/落后多少、合测包成员、依赖是否满足；已合入等试玩的分支收成一行。加 `-All` 也列出已验证、搁置和早已合入的分支。只读 git，不需要游戏 |
| 网页 | `./tools/nrfw-status.ps1 -Html`，默认写到 `%LOCALAPPDATA%\NRFW\nrfw-status.html`：顶部「现在装的是什么」两张卡片，中间两份游戏详情，底部两条线的分支树 |
| 权威记录 | 每份游戏的 `Mods\NRFW-INSTALLED.json`。每次安装后它是唯一权威记录 |
| 日志 | MelonLoader 日志里的 `[nrfw-build]` 横幅（真正加载了什么） |

- 角标可以在 MelonPreferences 里关掉（公开线：`CrucibleUnlock` 分类的 `show_version_label`）。
- 启动挖掘版只用桌面快捷方式「NRFW 挖掘版」（需要 Steam 在运行）；公开版从 Steam 库启动。

## 9. 不能做的事（铁律摘要）

完整约束以项目本机的 AGENTS.md 为准，这里是摘要：

1. **不启动、不操作游戏**（含启动器、Steam 启动、游戏界面、控制器输入）。不结束游戏进程。
2. 游戏文件、存档、配置、日志只读。不修改、覆盖、删除、移动、注入或补丁游戏本体文件。自研 mod 只用安装脚本安装：不覆盖、不删除游戏原有文件，NRFW 插件整套替换并可回滚。
3. 修改源存档要维护者针对那一次单独同意，并先确认游戏已退出、备份、核对备份大小。挖掘存档种子复制只读公开线存档，已随 T-068 批准。
4. 不计算、不比对本地文件哈希。
5. 不手抄 DLL；不在槽被占用时擅自 `-Force`；不在依赖没满足时擅自 `-AllowMissingDependencies`。安装后原样转交安装报告，不只说「装好了」。
6. 两条主干互不合并。
7. 不在 `<主检出>` 里切分支；不直接在主干上开发。
8. 合测包分支永不合入主干。
9. 公开内容（issue、PR、提交、仓库文件）不写真名、角色名、SteamID、本机路径、存档文件名。本地研究文档（仓库外的 `doc/`、`backups/`）可以保留完整信息，但不复制进仓库。

## 10. 发布 release

- 每个 GitHub release 的介绍开头（标题和适用版本之后）必须有一节「最简安装」，用最简单的话写「xxx 放到 xxx」，格式固定如下（只列本次附带的文件，版本号按实际改）：

  ```
  ## 最简安装

  先装好 MelonLoader 0.7.3，然后：

  - `CrucibleUnlock.dll` 放到 `游戏目录\Mods\`
  - `NRFWBowgunAudioSync.dll` 放到 `游戏目录\Mods\`
  - `NRFWNecromancy.dll` 放到 `游戏目录\Mods\`
  - `NRFWNecromancyBossRunes-icons.zip` 解压到 `游戏目录\UserData\`

  然后启动游戏。

  游戏目录就是放 `NoRestForTheWicked.exe` 的那个文件夹。只想要死灵法师就只放 `NRFWNecromancy.dll`；图标包可以不放；换文件前先关游戏。
  ```

- 介绍的其余部分沿用 v0.10.0 起的结构：各插件改动、新增设置、升级、测试情况、注意事项、下载表。
