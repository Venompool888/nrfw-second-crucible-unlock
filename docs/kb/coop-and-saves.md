# 联机安全、存档保护与双线隔离专题

[← 知识库总索引](README.md) · [开发流程](../DEVELOPMENT-PROCESS.md)

本页定义两条线在联机确定性、玩家源存档保护及构建元数据判定上的统一工程边界。

## 1. 公开线联机安全模型

- **核心原则**：公开线面对公众可玩与联机场景；任何只修改本地内存而不受游戏确定性同步协议覆盖的功能，**严禁在未确认离线或未受控的联机帧里直接篡改模拟状态**，否则必然导致客户端脱同步（Desync）或掉线。
- **标准门禁层级**：
  1. **严格离线门禁（如 `NRFWDarakDualBoss` / `NRFWEchoCombo`）**：仅当 `frame.Game != null && frame.InstanceDataStorage != null && frame.Game.IsOffline == true` 时启用模拟注入、AI 接管、重弩 LB 连段覆盖与 Boss 痕迹倍率；多人会话全量旁路并输出一次性 `ONLINE_SKIP` 日志。
  2. **跨会话防残留清理**：若同一游戏进程先开过离线世界再进入联机房间，必须在 `InitializeContentSystem.OnInit` 与非离线 `EndOfFrame` 幂等撤销先前修改的静态动作事件或资产引用（`T-192` 的 `TryCleanLeapPoisonPuddleIfInjected` 即为此范例）。
  3. **联机房间显式开关（如 `NRFWArsenal`、`NRFWNecromancy`、`NRFWSpectre`）**：高风险扩充插件在公开线默认关闭联机房间启用（`allow_online_coop = false`），仅当维护者或玩家手动开启且全员通过配置签名/版本一致校验时才允许进入（禁止跳过未装 Mod 的访客）；死灵 `coop_sync = auto` 在联机时自动停用表情反应等本地差异项。
  4. **纯本地视觉例外（如 `TieShanKao`）**：仅在表现层混合本地渲染骨架且不写模拟、不发网络指令，仍需确保不污染原有表情轮盘数据与战斗动作层。

## 2. 存档安全矩阵与卸载风险

**铁律**：任何插件代码和工具链**严禁直接修改游戏原生 `.cerimal` / 源存档文件**，只能通过游戏内正常游玩流程触发或写入插件独立的 `UserData/` 配置文件。

| 风险级别 | 插件 / 功能类型 | 是否写入游戏存档 | 卸载或降级后果与保护要求 |
|---|---|---|---|
| **零持久化（安全）** | 试炼解锁（`CrucibleUnlock`）、第五试炼、野外 Boss 重战、拍照模式、`F9` 临时农田、铁山靠表现、达拉克残肢 AI | **不写入** | 卸载后世界恢复官方原状；其中翼母 `T-175` 等需显式守卫 `.cerimal` 存档与 `RecentEventsLog.Add` 避免写入自定义资产引用 |
| **商店 / 背包持久化（有依赖）** | `Necromancy` 自制 Boss 符文、`Spectre` 符文、`Arsenal` / `Exotics` / `TownEconomy` 恢复物品 | 放入埃莉诺货架或玩家背包后**会写入世界/角色存档** | 官方数据本就存在但未激活的物品影响较小；使用**自定义 GUID** 的武器/道具（如 `Weapons`、`Exotics` 烟斗、`Farming` 锄头/水壶、`JadeStaff`）及已进货的自制符文，卸载前应先卖掉/丢弃并备份存档 |
| **插件独立持久文件** | `Classes` 职业配置、`UserData/*.cfg` / `*.json` | 写于 `UserData/`，不进游戏存档 | 与游戏源存档隔离；删插件即失效 |

## 3. 挖掘线双隔离架构（T-068）

挖掘线只在维护者独立复制的副本游戏目录中运行，目标是彻底切断联网与 Steam 云存档污染：

1. **安装期校验与一次性播种**：
   - 安装器 `tools/nrfw-install.ps1` 在副本 `StreamingAssets/config_overrides.csv` 写入 `ForceOfflineMode=true` 与独立 `DataStorePath`（位于副本库根下，必须在 `LocalLow` 之外）。
   - 仅当目标存档根为空且无 `NRFW-SEEDED.json` 时从公开线存档只读复制一次并写入标记；已有标记则跳过；非空但缺标记直接拒绝安装。之后任何方向都不同步。
2. **运行时状态机（`NRFWExcavationMode.dll`）**：
   - 启动时校验 CSV 表头（`Path,Configuration,Override`）、独立存档路径与离线覆写，并递归拒绝存档根及其祖先、直属子目录、构建号下一级的目录联接（junction）或符号链接（symlink）。
   - 状态流转：`pending`（CSV 通过，放行叠加插件初始化，等待游戏确认存档根）→ `ready`（存档目录与离线状态双确认，每约 2 秒复查）→ `failed`（失配、读取超时 300s/600s 或连续 5 次异常，立即卸载 18 个叠加插件、撤回补丁并常驻红色告警）。
3. **已知限制**：`pending` 阶段叠加插件已开始运行；切到 `failed` 时只卸载插件与补丁，无法回滚此前已经改过的内存游戏状态；主菜单界面离线状态角标显示为 `?`。

## 4. 构建元数据、版本守卫与混装防护

- **构建元数据**：`Directory.Build.props` 在编译期注入 `GitBranch`、`GitCommit`、`GitDirty`、`BuildTimeUtc` 与 `NrfwLine`（`public` / `excavation`）。任何超过 ~8K 字符的环境变量 `PATH` 会让 `cmd.exe` 吞掉 `git` 调用导致 `commit=unknown`，因此所有验证与安装脚本强制通过 [NrfwEnv.ps1](../../tools/NrfwEnv.ps1) 的 `Get-NrfwShortPath` 构建。
- **启动横幅与防混装**：每个插件启动打印 `[nrfw-build] plugin=… version=… line=… commit=…`。公开线通过 `src/Shared/NrfwBuildInfo.cs`（挖掘线在独立构建属性与 `NRFWExcavationMode` 中校验）检测同一进程里混装 `public` 与 `excavation` 插件时会打印 `WARN` 并在角标标红 `[混装]`。
- **构建号守卫**：核心插件（及独立重型插件）在启动与初始化阶段只读检查目标是否为 `Build 22928553`（核对清单与关键文件尺寸，**不计算本地文件哈希**）；版本不符时降级停用并输出中英双语提示，防止对错误偏移盲打补丁。
