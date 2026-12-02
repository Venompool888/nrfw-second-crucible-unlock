# `excavation` 分支说明（永久独立挖掘与复原分支）

> **2026-12-02 两线独立（T-069）**：`excavation` 是独立主干，不再与 `main` 同步或合并；跨线带修复走「移植」工单。挖掘线工单分支用 `x/T-xxx-slug`，合测包 `combo/excavation-YYYYMMDD-n`，工单与看板放本主干 `docs/tickets/`。本线完整流程见 `docs/DEVELOPMENT-PROCESS.md`，AI 操作摘要见仓库根 `AGENTS.md`。安装与状态工具只在 `main` 维护，从主检出运行。

## 分支定位与边界

- **永久独立长期分支**：`excavation` 基于 `main` 创建，用于汇总公测版（`public / 22928553`）全部挖掘与复原特性（共 17 个已过审工单：T-044～T-047、T-049～T-061）。
- **两条主干互不同步、互不合并**：本线核心插件独立维护。跨线修复在目标线开「移植」工单，重新实现或 cherry-pick，走目标线完整流程；不把 `main` 合进 `excavation`，也不把 `excavation` 合进 `main`。
- **安装与原文件保护**：自研 mod 完成构建和必要离线验证、目标副本游戏已退出且试玩槽允许时，按常设授权仅从主检出用 `tools/nrfw-install.ps1` 安装；副本中的插件与配置由脚本备份并可回滚。不得启动或操作游戏、改游戏本体原文件或源存档，也不计算本地文件哈希。

---

## 全部模块清单（统一总控台 + 17 个挖掘工单）

> 说明：本分支共包含 **21 个插件**（3 个核心插件、16 个独立挖掘叠加插件、统一总控台 `NRFWExcavationHub.dll` 和隔离检查 `NRFWExcavationMode.dll`）。离线验证包含纯托管测试、PE 元数据 Hook 审计和 **`ExcavationIcfAudit`**（MSVC `/OPT:ICF` RVA 唯一性及 IL2CPP 安全门禁）。

### 统一总控台与「考古残片档案馆」（`NRFWExcavationHub.dll`）

- **唯一主入口**：游戏中按 **`F2`** 打开／关闭「恶意不息 · 考古挖掘总控台（Cerim Archive）」，按 `Esc` 关闭；打开期间自动接管鼠标游标并屏蔽底层角色移动／出招／快捷键输入。
- **零耦合自动对接**：17 个模块全部实现 `ExcavationHubBridge` 静态桥接契约；当 `NRFWExcavationHub.dll` 存在时自动将各模块收纳入 8 大左侧分组（`总览与指引`、`职业与随从`、`沙盒与世界`、`战斗与试炼`、`农耕与家园`、`城镇与装备`、`生存模式`、`考古档案馆`），并抑制旧的独立悬浮面板与 `Ctrl+F6..F11` 面板热键；若单独拆出使用任一模块 DLL，仍自动退回独立模式与完整 CJK 字体。
- **内置「考古残片档案馆 (Archaeology Codex)」**：收录公测版 `public / 22928553` 的 24 条精选考古残片（未开放地图与删减场景、拆解与未实装系统、未放出剧情与人物线索、待深挖遗珠），严格区分 `[实证 · Public 22928553]` 与 `[剧情推断 / 设计还原]`，并支持一键跳转功能页、传送勘探删减场景（含 `sacramentBuilderInterior` 与 `hillsCaveC`）与安全召唤农民 Willem 展示。

| 工单 | 模块简介 | 插件 DLL | 版本号 | 快捷入口 | 对应单测 / PE 审计 |
|---|---|---|---|---|---|
| 总控台 | 统一考古挖掘总控台、零方块 CJK 主题与 24 条考古残片档案馆 | `NRFWExcavationHub.dll` | `0.1.0-excavation.1` | `F2`（主入口）／`Esc` 关闭 | `ExcavationHubTests` / `ExcavationHubHookAudit` |
| [T-044](tickets/T-044.md) | 官方越肩第三人称视角切换（Gameplay ↔ ThirdPerson） | `NRFWThirdPerson.dll` | `0.1.0-t044.1` | `F7`（直达）／`F2` 总控台调参 | `ThirdPersonTests` / `ThirdPersonHookAudit` |
| [T-045](tickets/T-045.md) | 世界系统补完（低语台多级升级 + 隐藏物品图鉴） | `NRFWWorldExtras.dll` | `0.1.0-t045.1` | `F2` 总控台查看状态 | `WorldExtrasTests` / `WorldExtrasHookAudit` |
| [T-046](tickets/T-046.md) | 潜行刺客流派（隐身、幽灵术、贴墙潜行/听觉联防、全武器弹反处决） | `NRFWStealth.dll` | `0.1.0-t046.1` | `F2` 总控台开关与一键领幽灵术 | `StealthTests` / `StealthHookAudit` |
| [T-047](tickets/T-047.md) | 未放出装备、战盾符文与流血体系扩展 | `NRFWArsenal.dll` | `0.1.0-t047.1` | `F2` 总控台商店速查 | `ArsenalTests` / `ArsenalHookAudit` |
| [T-049](tickets/T-049.md) | 三大未实装武器大类复原（双节棍 / 双手重弩 / 太刀） | `NRFWWeapons.dll` | `0.1.0-t049.1` | `F2` 总控台商店速查 | `WeaponsTests` / `WeaponsHookAudit` |
| [T-050](tickets/T-050.md) | 试炼深度扩展（隐藏房 ArenaF1 + Weight=0 真实回声 + 第五试炼 BossHorde） | `CrucibleUnlock.dll`（扩展核心插件） | `0.11.0-t050.1` | 试炼祭坛／`F2` 总控台查看 | `CrucibleExpansionTests` / `CrucibleExpansionHookAudit` |
| [T-051](tickets/T-051.md) | 官方硬核生存模式（饥饿/口渴/体温与 HUD，默认安全待机） | `NRFWSurvival.dll` | `0.1.0-t051.2` | `F6`（HUD）／`F2` 总控台软启用 | `SurvivalTests` / `SurvivalHookAudit` |
| [T-052](tickets/T-052.md) | 家园种田系统复原（可耕种农田地块与作物生长） | `NRFWFarming.dll` | `0.1.0-t052.2` | `F2` 总控台（独立模式 `F9`） | `FarmingTests` / `FarmingHookAudit` |
| [T-053](tickets/T-053.md) | 官方 PvP 决斗、圣城绞刑架 FFA 与回合制竞技场复原 | `NRFWPvpArena.dll` | `0.1.0-t053.2` | `F2` 总控台（独立模式 `Ctrl+F10`） | `PvpArenaTests` / `PvpArenaHookAudit` |
| [T-054](tickets/T-054.md) | 佣兵随行、VIP 护送、宠物领路与怪群互殴 | `NRFWAllies.dll` | `0.1.0-t054.1` | `F2` 总控台（独立模式 `Ctrl+F7`） | `AlliesTests` / `AlliesHookAudit` |
| [T-055](tickets/T-055.md) | 大世界 Boss 无限重战与删减 Boss 招式/处决恢复 | `NRFWBossRematch.dll` | `0.1.0-t055.1` | `F2` 总控台（独立模式 `Ctrl+F8`） | `BossRematchTests` / `BossRematchHookAudit` |
| [T-056](tickets/T-056.md) | 官方录片拍照、隐藏景点漫游（含建造师室内与丘陵洞穴 C）、木桩与刷怪器 | `NRFWSandboxTools.dll` | `0.1.0-t056.1` | `F11`（纯净拍照）／`F2` 总控台（独立模式 `F10`） | `SandboxToolsTests` / `SandboxToolsHookAudit` |
| [T-057](tickets/T-057.md) | 城镇高阶商人 L4–L6、未用金色独特词条、8 高阶指环与 ORCA 避障 | `NRFWTownEconomy.dll` | `0.1.0-t057.1` | `F2` 总控台查看状态与避障开关 | `TownEconomyTests` / `TownEconomyHookAudit` |
| [T-058](tickets/T-058.md) | 职业与特质系统自研后端复原（20 职业 / 60 特质） | `NRFWClasses.dll` | `0.1.0-t058.1` | `F2` 总控台（独立模式 `Ctrl+F6`） | `ClassesTests` / `ClassesHookAudit` |
| [T-059](tickets/T-059.md) | 异域副手武器（烟斗/钩爪/头骨/鞭）、捕兽夹与原型法术补完 | `NRFWExotics.dll` | `0.1.0-t059.1` | `F2` 总控台商店速查 | `ExoticsTests` / `ExoticsHookAudit` |
| [T-060](tickets/T-060.md) | 世界导演（活动日历倍率、自定义难度、昼夜天气与模块化硬核开关） | `NRFWWorldEvents.dll` | `0.1.0-t060.1` | `F2` 总控台（独立模式 `Ctrl+F9`） | `WorldEventsTests` / `WorldEventsHookAudit` |
| [T-061](tickets/T-061.md) | 未投放悬赏精英狩猎、6 档家园舒适度面板与农民 Willem | `NRFWBountiesWillem.dll` | `0.1.0-t061.1` | `F2` 总控台（独立模式 `Ctrl+F11`） | `BountiesWillemTests` / `BountiesWillemHookAudit` |

---

## 热键总表（零冲突校验）

全分支全部热键均采用焦点门控、严格修饰键隔离（裸键强制 `!Ctrl && !Alt && !Shift`）与边沿触发检测，并为自由相机预留 `F8`：

| 热键 | 归属插件 | 作用 |
|---|---|---|
| `F2` | `NRFWExcavationHub.dll` | 开关统一考古挖掘总控台与「考古残片档案馆」（`Esc` 关闭） |
| `F6` | `NRFWSurvival.dll`（T-051） | 切换生存模式 HUD 显示（严格裸键） |
| `F7` | `NRFWThirdPerson.dll`（T-044） | 切换原版俯视角 ↔ 官方越肩第三人称视角（严格裸键） |
| `F8` | （预留给自由相机） | 本分支不占用 |
| `F11` | `NRFWSandboxTools.dll`（T-056） | 一键切换纯净拍照画面（隐藏/恢复 UI、水印与版本号，严格裸键） |
| `F9` / `F10` / `Ctrl+F6`..`Ctrl+F11` | 各独立插件 | **仅当未安装 `NRFWExcavationHub.dll` 时启用**；安装总控台后统一由 `F2` 接管，彻底消除多窗口重叠与误触 |

---

## 单机与存档安全说明

1. **版本门控**：各插件均校验目标构建版本（公测 `public / 22928553`），遇到版本不匹配时安全退化为只读/不生效状态，避免盲打偏移或破坏帧状态。
2. **单机离线优先**：凡涉及刷怪、数值改写、状态机干预、职业/特质、生存/世界导演与 PvP 试验的模块，均带有联机/非单机门控或默认保守（Vanilla-Safe）开关；请勿在公开联机或共享多人世界中盲目启用实验项。
3. **源存档保护**：自研持久化状态（如职业点数、配置偏好、面板记忆等）均写入独立插件配置或匿名槽位 JSON，**不直接改写游戏源存档文件**；实机试玩前仍建议先手动备份角色与世界存档。
4. **按需启用**：16 个叠加插件均为独立 DLL，可按需在挖掘副本中启用，但依赖下面的挖掘模式检查。

## 挖掘模式（T-068）

`NRFWExcavationMode.dll` 只装在挖掘副本。安装器提供 `UserData/NRFWExcavationMode.json`、副本 `StreamingAssets/config_overrides.csv` 和 `DataStore/NRFW-SEEDED.json`。插件校验 CSV 的 `Path,Configuration,Override` 表头、独立存档路径和 `ForceOfflineMode=true`，并拒绝存档根及其所有祖先、直属子目录、构建号目录下一级的 junction／symlink；通过后才加装 Harmony 兜底。

查看日志中最后一条 `EXCAVATION MODE`：`pending` 允许叠加插件初始化，但隔离尚未确认；存档目录和离线状态两项都正确才进入 `ready`。就绪后仍每约 2 秒复查：发现失配、存档读取超时（已初始化但 300 秒仍未读到存在的目录，或首次取得 `ViewFrame.Active` 后 600 秒仍未初始化）或连续 5 次读取异常即转为 `failed`，卸载 16 个叠加插件及总控台、撤掉补丁，并显示红色警告。缺少模式插件也会停用叠加插件及总控台；三个核心插件不受此门控。

左下角默认显示 `NRFW 挖掘版`、插件版本、短提交号，以及离线／独立存档的 `✓`、`?` 或 `✗`。绿＝就绪，黄＝等待确认，红＝失败。在副本的 `UserData/MelonPreferences.cfg` 将 `[NRFWExcavationMode]` 下的 `show_version_label` 设为 `false` 可关闭角标；失败红框仍会显示。

挖掘存档默认放在副本 Steam 库根下的 `DataStore`，必须位于 LocalLow 之外。公开线存档只读复制一次；以后两个存档根不再同步，挖掘档永不回流公开线。挖掘档无云备份，由安装器在安装前按大小和时间做本地备份，不算哈希。

### 已知限制

- CSV 核对通过后，叠加插件在 `pending` 阶段即放行，此时游戏实际存档目录尚未确认。
- 失败停用会撤掉叠加补丁，但不会回滚插件已经修改的游戏状态。
- 主菜单阶段无法确认离线状态，角标显示 `?`。

---

## 本地构建与离线验证命令

> 下列构建与验证命令在仓库根目录或本分支 worktree 执行；它们不启动游戏、不安装插件、不校验本地文件哈希。测试版安装另从 `main` 主检出运行统一脚本，遵守退出检查与试玩槽规则。

```powershell
# 1. 全量编译解决方案（21 插件 + 43 纯托管测试 + 24 工具，要求 0 Warning / 0 Error）
.\.dotnet\dotnet.exe build NRFWMods.sln -c Release

# 2. 一键运行 excavation 全量验证（21 插件构建 + 19 套纯托管测试 + 模式 DLL PE 元数据检查 + 18 套 PE Hook 审计 + ExcavationIcfAudit）
powershell -ExecutionPolicy Bypass -File .\verify-excavation.ps1

# 3. 运行原有核心插件与第三/第四试炼离线验证
powershell -ExecutionPolicy Bypass -File .\verify-local.ps1
powershell -ExecutionPolicy Bypass -File .\verify-third-trial.ps1
```

全量 ICF 审计需要离线 `MethodAddressToToken.db`：放入 `vendor/generated/`，或将 `NRFW_METHOD_DB` 指向独立离线副本。验证脚本不会从 Steam 安装目录查找它。

无 `vendor/` 环境（如 GitHub Actions）可直接运行全部 43 套纯托管测试（入口见 `.github/workflows/ci.yml`）。
