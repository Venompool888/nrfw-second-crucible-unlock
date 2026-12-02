# 工单与分支流程

完整规则见 [开发流程](../DEVELOPMENT-PROCESS.md)。本页说明工单文件与 GitHub 阶段的分工。

## 工单记录

- 每件事有一张 GitHub issue 和本线 `docs/tickets/T-xxx.md`。编号在两线间全局唯一，用主检出的 `tools/new-ticket.ps1` 取号并建 issue（手工备选见开发流程 1.2）。public、tooling 工单文件放 `main`；excavation 放 `excavation`。跨线移植在目标线开新单，不合并两条主干。
- 表头写类型、优先级、线、模块、状态、负责会话、分支、合入提交、依赖、相关工单。依赖写必须先合入的同线工单号，没有则写「无」；安装器会按提交历史和工单表头核验，不能只凭阶段标签认定依赖满足（开发流程 1.6）。
- bug 记录复现步骤、实际与期望结果、脱敏证据。每次批准、合入、验收和回退的依据写进进度记录。原始试玩日志、截图和本机路径不进仓库。
- `BOARD.md` 是 GitHub 实时筛选入口，不逐单维护 Markdown 工单行。旧手工表在该页的固定 Git 链接可追溯。主检出的 `./tools/sync-ticket-snapshot.ps1` 默认只刷新本机缓存；仓库内置种子仅由维护者显式指定 `-SnapshotDirectory ./tools/ticket-snapshots`，经 tooling PR 审查后更新。状态页注明生成时间，显示游戏活动和世界进入证据，并提示工单验收以 GitHub 记录为准。

## GitHub 标签与状态

- 归属线恰好一个：`line:public`、`line:tooling`、`line:excavation`。工具线工单进入公开视图。
- 阶段恰好一个：`待审批` → `待做` → `进行中` → `待合入` → `待试玩验证` → `已验证`。另有 `搁置`、`待核对`；`待决定` 是辅助标签，不是阶段。阶段变化先删旧标签，再加新标签。历史工单缺阶段或标签与开关状态冲突，进入待核对，不靠旧看板猜测。
- `待审批` 表示尚未批准；`待合入` 需 PR、第 1/2 层通过与独立审查；`待试玩验证` 表示已经合入本线主干但尚未按判据通过试玩；`已验证` 对应关闭的 issue。工具线无实机试玩时按工单约定的离线验收结论关单。
- 同时保留类型 `feature` / `task` / `bug`、优先级 `P0`–`P3`、模块 `area:*` 标签。GitHub 标签和 open/closed 是当前阶段来源，本机快照只是带时间的只读投影。

## 分支、PR 与交付

- 一单一分支一 worktree：public / tooling 用 `t/T-xxx-slug`，从最新 `main` 拉；excavation 用 `x/T-xxx-slug`，从最新 `excavation` 拉。主检出始终停在 `main`；工具脚本只在 `main` 维护并从主检出运行。
- PR 指向本线主干，正文写 `Refs #n`，不写 `Closes`。合入后 issue 保持打开并切到 `待试玩验证`；只有本线实际加载版本和工单判据核对通过才切 `已验证` 并关单。合测包仅供试玩，永不合入。
