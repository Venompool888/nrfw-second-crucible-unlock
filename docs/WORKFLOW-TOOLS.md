# 协调会话工作流工具与审查红旗清单（T-122）

本页收录 2026-12-03 挖掘线夜间协调中反复使用、并经过验证的做法。完整流程仍以 [开发流程](DEVELOPMENT-PROCESS.md) 为准，底层技术原理与扩展避坑见 [技术知识库](kb/README.md)。公开线已由 `Directory.Build.props` 按分支生成版本后缀，不再为测试号修改 csproj。合测脚本仍兼容旧工单分支和挖掘线；旧测试号与合测侧纯 `<Version>` 冲突时取合测侧，保留同文件其余已合并的改动。

所有工具只读本地游戏文件或完全不碰游戏：不安装、不启动游戏、不计算哈希。

## 工具一览

| 工具 | 做什么 | 谁用 |
|---|---|---|
| `tools/new-ticket.ps1 -Title '标题' -Line tooling -Labels 'task','P1','待审批' -BodyFile './issue.md'` | 从主检出跨线取号：锁内查全部 issue、建单、输出编号与链接并复查。复查断网时按链接人工核对，不要重新建单 | 建单人 |
| `tools/nrfw-verify-ticket.ps1 -Root <工单工作树>` | 按本线工单改动选择第 1 层，无法确认范围时跑全量。详见下文 T-203 | 日常自测 |
| `tools/nrfw-verify-plugin.ps1 -Root <worktree> -Plugin <插件> [-Tests …] [-Audits …]` | 单插件快速验证：Release 构建、测试项目、PE 钩子审计、ICF 审计。默认按约定找 `tests/<插件>Tests` 和 `tools/<插件>HookAudit`；名字不同的（例如公开线 CrucibleUnlock 的 `RuntimePolicyTests`、`BowgunHookAudit`）用 `-Tests`、`-Audits` 指定。成功时最后一行是 `VERIFY-ONE PASS: <插件> (…)`，括号里写明每一步跑了几个，没有的写 none | 所有 agent 改代码时自测 |
| `tools/nrfw-verify-full.ps1 -Root <worktree>` | 用短 PATH 和离线方法库跑分支自己的全量门禁。按分支所属的线选：`x/*`、`combo/excavation-*`、`excavation` 跑 `verify-excavation.ps1`，其余跑 `verify-local.ps1`；该有的门禁脚本缺失直接报错，不会退而求其次 | 合入前、装合测包前 |
| `tools/nrfw-combo-merge.ps1 -Root <合测 worktree> -Source <分支>` | 把工单分支合进 `combo/*`：只把两边仅差版本串的冲突块解决为合测侧（大小写敏感、逐块，块里必须有版本串），其余冲突留下；合并后做完整性核对。拒绝跨线来源（`t/*` 进挖掘合测包，或 `x/*` 进公开合测包）、拒绝在有未提交或未跟踪文件时合并；来源已合过时报告「已包含」 | 协调会话组合测包 |
| `tools/nrfw-combo-merge.ps1 -Root <合测 worktree> -Check <合并提交> [-Against HEAD]` | 只做完整性核对：对方分支相对合并基新增的行（版本串归一化后比较，按出现次数），是否都出现在合并结果里。整合修复是合并之后另外提交的，用 `-Against HEAD` 和最新提交比较 | 手工或小弟解完冲突后 |
| `tools/nrfw-finish-ticket.ps1 -Root <worktree> -Title "T-xxx: …" -Summary "…"` | 收尾：暂存常规源码目录、提交、隐私扫描、推送、开 PR 或在已开 PR 下留言、issue 标签 进行中→待合入。工单号取自分支名，issue 号按标题查；手工传的 `-Issue` 也会核对它确实是该工单的 issue，不是 PR。隐私扫描覆盖新提交的作者和提交者、合并基以来的全部改动（含合并解冲突）、要发出的 PR 文本；**有命中就不推送**，人工确认不是隐私后才加 `-AllowPrivacyHits`。PR 操作失败不会改标签 | 只限协调会话；小弟只交 worktree，不提交 |
| `tools/MetaQuery`（`dotnet run --project tools/MetaQuery -c Release -- vendor/generated <类型正则> [成员正则]`） | 只读查询互操作元数据：类型、基类、字段偏移、方法签名。只读 PE 元数据，不加载、不执行程序集 | 写钩子、审查互操作写法时 |
| `tools/NrfwEnv.ps1` | 共用助手：`Get-NrfwShortPath`、`Resolve-NrfwDotnet`、`Resolve-NrfwPython`、`Resolve-NrfwMethodDb`、`Set-NrfwBuildEnvironment` | 被上面的脚本和 `nrfw-install.ps1` 使用 |

### 日常按工单验证（T-203）

每次改动后，在主检出运行以下命令。两线都指向实际工单工作树。

```powershell
./tools/nrfw-verify-ticket.ps1 -Root <工单工作树>
```

脚本从 `t/T-…` 或 `x/T-…` 与本线主干的共同祖先看工作区净改动，优先取本机的远端跟踪引用，含未暂存和未跟踪文件。仅在改动属于同一个已知独立插件时选用单插件验证。可以改插件、测试和 Hook 审计的 C# 文件，以及对应测试和审计的项目文件。插件项目文件只允许改版本号，可同时修改工单记录。比如修改 JadeStaff 时会构建插件，跑 JadeStaffTests、JadeStaffHookAudit 和单插件 ICF。Arsenal 还会跑运行时测试。项目和附加测试清单在 `tools/NrfwVerify.ps1` 的 `Get-NrfwTicketPlan`，新增套件时一起更新。

主干、合测、跨插件、共享源码、构建配置、工具脚本、未知路径、没有可识别改动等情况转入全量验证。无法读取 Git 状态或执行失败时检查报错。单插件 ICF 无法发现跨插件地址冲突，开 PR、合入和验证合测包时仍需 `./tools/nrfw-verify-full.ps1 -Root <工作树>`。

### 两线全量验证（T-206）

从主检出运行 `./tools/nrfw-verify-full.ps1 -Root <工作树>`。公开线也可在工作树根运行 `./verify-local.ps1`。挖掘线通过共用入口读取工作树内 `verify-excavation.ps1` 的完整构建、测试和审计参数，直接执行挖掘线原脚本仍为串行。旧版公开线工作树需要同步本线验证入口才能使用批量模式。

- 每次由 MSBuild 还原并构建全部项目。公开线共用本次构建读取的 Git 状态，版本生成仍由各插件的构建目标执行。以本轮构建输出清单核对 DLL 参数，避免审计旧输出。
- 独立进程执行全部托管套件与审计。审计工具使用 PEReader 的整文件预读选项，仍按原逻辑查每个方法体。挖掘线 ICF 仍一次传入全部插件。公开线的 PowerShell 回归各自启动进程并使用临时目录。分支树测试只在临时仓库不变时复用相同 Git 查询，变更前清空。
- 查日志中的 `BUILT`、`SUITE`、`EXECUTED` 和最后的总数、退出码。并行输出顺序可不同，只有所有任务成功才通过。不跨轮次复用测试结论。可加 `-Serial` 逐项执行，排查系统负载或新命令格式引起的问题。

### 公开线版本与看板守卫（T-121）

- csproj 只维护纯 `X.Y.Z`。`main` 原样发布；`t/T-NNN-*` 加 `-tNNN.r`（`r` 为相对 `origin/main` merge-base 的领先提交数，无远端引用则用本地 `main`）；`combo/public-YYYYMMDD-n` 加 `-combo.YYYYMMDD-n`。其他分支或 Git 信息不可用时加 `-dev`；旧项目已有后缀则原样保留。
- `verify-local.ps1` 以本线 merge-base 的 `docs/tickets/BOARD.md` 为准：带 `nrfw:github-board` 标记时，工单分支不得改写或删除该文件。主干和 `combo/*` 不受此限制；无 Git 或缺少主干历史时告警并跳过守卫。

### 短 PATH 与 unknown 提交号

cmd.exe 把超过约 8K 字符的 PATH 当成空的，MSBuild 里调用的 git 会悄悄失败，插件元数据被写成 `unknown`。长时间运行的 agent 会话会一直带着旧的超长 PATH，即使用户 PATH 已经精简过。现在：

- 上面的验证脚本和 `nrfw-install.ps1` 的构建步骤都使用 `Get-NrfwShortPath`（只含 Windows 系统目录和 git、pwsh、gh 所在目录）。
- `nrfw-install.ps1` 在备份、复制和写状态之前核对插件元数据：提交号为 unknown 或无效就拒绝安装；现场从源码构建的产物，提交号必须等于源分支最新提交。用 `-ArtifactsDir` 安装预构建产物时，保留 T-066 的行为：提交不是源分支祖先或源分支已删除时给警告，按产物提交推断工单。
- 装完先看报告里 `来源 … @ <提交>` 这一行，不应是 `unknown`。
- 已知限制（T-066 原有行为，T-122 未改）：预构建产物的提交形如十六进制但本地解析不到时，仍给警告后安装，工单推断按源分支最新提交做，不能当作「依赖已满足」的证据。

### 离线方法库

ICF 审计需要公测 22928553 的 `MethodAddressToToken.db`。查找顺序：环境变量 `NRFW_METHOD_DB`、本机 `%LOCALAPPDATA%/NRFW/offline-db/MethodAddressToToken.db`、`<worktree>/vendor/generated/`。验证脚本不从游戏目录读取它；本机副本只需从游戏的 MelonLoader 生成目录复制一次。

## 合测包合并流程

1. 合测分支先保持干净（没有未提交改动）。
2. 每个工单分支依次运行 `nrfw-combo-merge.ps1 -Source origin/<分支>`。
   - 退出码 0：已合并且完整性核对通过，或来源已包含。公开合测包在合并后还会检查所有插件 csproj，即使没有冲突也会去掉旧测试后缀；只有发生改动才追加 `combo: normalize plugin versions`。挖掘包保留手写版本。若手工解决冲突或用了 `-NoCommit`，先提交合并，再用同一 `-Source` 重跑以归一版本，用 `-Check <合并提交> -Against HEAD` 核对。
   - 退出码 2：留有真正的代码冲突，merge 停在进行中。人工或小弟逐块解决（两边行为都保留；对方的新钩子或回调也要带上合测侧已有的退出守卫等约定），提交后运行 `-Check <提交>`。
   - 退出码 3：核对发现对方新增的行不在结果里。逐条看：可能是整合时合理的改写（例如守卫放进了重构后的结构、接口改了签名、一行拆成多行），也可能是被丢掉的代码。大量整合的合并（例如一次解 100 个冲突）会列出不少待查行，这是预期的。少于 8 个字符的行（如 `return;`）不检查，所以「完整」是很强的证据，但不是绝对保证。
3. **不要用 `git checkout --ours/--theirs <文件>` 解决「只差版本串」的冲突。** 它会取整个文件的一边，同一文件里对方已干净合并的改动也一起丢掉。2026-12-03 就因此丢过 T-091 的 `DuelHudLogPolicy` 和 T-087 的伪实机测试入口。
4. 全部合完后跑 `nrfw-verify-full.ps1`，通过后再推送、安装。

## 审查红旗清单

小弟交回的改动不必通读，但出现下面任何一项都要打开细看。左栏每一条都在 2026-12-03 实际拦下过问题，或是已证实的崩溃模式。

| 红旗 | 为什么危险 | 怎么查 |
|---|---|---|
| 新增原生钩子（Harmony 或 Dobby） | 两个插件对同一 RVA 各挂一个 Dobby 钩子会递归栈溢出（T-080）；ICF 折叠的方法共享地址 | 全仓搜同一方法是否已被别的插件挂钩；跑 ICF 审计；回调必须整体 try/catch |
| catch 块或钩子里可能抛异常的代码（`Dictionary.Add`、强转、读 Il2Cpp 字段） | 异常逃出每帧执行的原生路径，会变成每帧重抛，约 15–20 秒后原生看门狗退出游戏 | 重复键用索引器或 `TryAdd`；钩子最外层 try/catch 并限速记日志 |
| 热路径上的全局枚举（`Resources.FindObjectsOfTypeAll`、全场景 `FindObjectsOfType`、每帧 `GetComponentsInChildren`） | 每次随从死亡或每帧扫全内存，混战时卡顿 | 只查自己的对象集合（例如该随从的 renderer），或缓存 |
| 释放 Addressables 句柄 | 引用计数归零会卸载资源包，还活着的实例丢失网格和材质 | 只释放自己额外拿的那份引用，并且只在代际边界（换会话、换资源上下文）释放 |
| 复用 InstanceDataStorage 行或 InstanceGuid | 原生侧可能按 Guid 记录已销毁的实例（例如视图侧的 PseudoDestroyLinkedEntity），复用会让新实体被跳过 | 没有反汇编证据证明安全就不复用，改用上限 |
| 运行时克隆资产只进 DynamicAssetDB | 原生 Resolve 每帧抛异常（T-087） | 在 `InitializeContentSystem.OnInit` 的 postfix 里 `storage.Add` 并读回 |
| 非主线程访问 Il2Cpp 或 Unity | 未附加线程调用 il2cpp 会直接访问冲突 | 后台线程只处理复制出来的托管数据 |
| 遍历集合时修改它 | `Dictionary.Remove` 在 .NET 6 下允许，但 `Clear`、`Add` 会让枚举器抛异常 | 先收集再删，或确认只调用了 `Remove` |
| 挂在角色骨骼下的自建物体 | 被 `GibSystem.m_allBones` 收进去，销毁后每次近战命中都抛（T-048） | 销毁前从骨骼表摘除，并挪离骨架 |
| 测试被改松（断言删除、期望改成和新行为一致） | 掩盖行为回归；2026-12-03 有一轮把 T-066 的三条既有断言改成了相反的期望 | `git diff tests/` 里看被改的原有断言，确认改动符合需求 |
| 整文件取一边解决冲突 | 丢掉对方已干净合并的改动 | 合并后跑 `nrfw-combo-merge.ps1 -Check` |

## 交给小弟时的约定

- 提示词写明已证实的故障模式作为标尺，只做一个工单或一个审计维度，给出验证命令（`nrfw-verify-plugin.ps1`）。
- 每个修复都要带一条在修复前会失败的测试（反例）。
- 小弟交回后只审高风险的几块；发现问题用同一会话追问（`-r`），一般 2–4 分钟修好，不用重派。
- 小弟不提交、不推送、不合入；收尾由协调会话用 `nrfw-finish-ticket.ps1` 完成。
