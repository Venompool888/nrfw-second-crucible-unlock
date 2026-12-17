# `excavation` 分支说明（永久独立挖掘与复原分支）

> **2026-12-02 两线独立（T-069）**：`excavation` 是独立主干，不再与 `main` 同步或合并；跨线带修复走「移植」工单。挖掘线工单分支用 `x/T-xxx-slug`，合测包 `combo/excavation-YYYYMMDD-n`，工单与看板放本主干 `docs/tickets/`。本线完整流程见 `docs/DEVELOPMENT-PROCESS.md`，AI 操作摘要见仓库根 `AGENTS.md`。安装与状态工具只在 `main` 维护，从主检出运行。

## 分支定位与边界

- **永久独立长期分支**：`excavation` 基于 `main` 创建，用于汇总公测版（`public / 22928553`）全部挖掘与复原特性（共 18 个挖掘工单与独立扩展插件：T-045～T-047、T-049～T-061、T-175、T-183、T-190 等）。
- **两条主干互不同步、互不合并**：本线核心插件独立维护。跨线修复在目标线开「移植」工单，重新实现或 cherry-pick，走目标线完整流程；不把 `main` 合进 `excavation`，也不把 `excavation` 合进 `main`。
- **安装与原文件保护**：自研 mod 完成构建和必要离线验证、目标副本游戏已退出且试玩槽允许时，按常设授权仅从主检出用 `tools/nrfw-install.ps1` 安装；副本中的插件与配置由脚本备份并可回滚。不得启动或操作游戏、改游戏本体原文件或源存档，也不计算本地文件哈希。

---

| 文档与说明 | 内容 |
| --- | --- |
| [玩家动作知识库](actions/README.md) | 新招式的输入、连段、蓄力、位移、投射物与反馈，附设计单和验收矩阵 |
| [跨线技术知识库（`main`）](https://github.com/Venompool888/nrfw-second-crucible-unlock/blob/main/docs/kb/README.md) | IL2CPP/钩子、Quantum/资产注入、联机与存档隔离、多 Boss 与演播室管线 |
| [第四试炼外部配置说明](FOURTH-TRIAL-CONFIG.md) | `UserData/NRFWFourthTrial.json` 自定义开局 Boss 与 `FourthTrialBossApi` 扩展接口 |

## 全部模块清单（3 核心 + 模式检查 + 18 挖掘扩展）
> 说明：本分支共包含 **22 个插件**（3 个核心插件 `CrucibleUnlock.dll` `0.11.6` / `NRFWNecromancy.dll` `0.26.8` / `NRFWBowgunAudioSync.dll` `0.3.3`、隔离检查 `NRFWExcavationMode.dll` `0.1.4`，以及 18 个独立挖掘叠加插件）。自 **T-135** 起移除 `F2` 总控台（`NRFWExcavationHub.dll`）与各插件按 `F` 键呼出的独立面板，仅保留 `NRFWExcavationMode.dll` 左下角 uGUI 隔离状态角标与失败告警；自 **T-127** 起移除越肩相机插件（`NRFWThirdPerson.dll` / T-044）。离线验证包含纯托管测试、PE 元数据 Hook 审计和 **`ExcavationIcfAudit`**（MSVC `/OPT:ICF` RVA 唯一性及 IL2CPP 安全门禁）。

| 工单 | 模块简介 | 插件 DLL | 版本号 | 入口 / 配置 | 对应单测 / PE 审计 |
|---|---|---|---|---|---|
| [T-045](tickets/T-045.md) | 世界系统补完（低语台多级升级 + 隐藏物品图鉴） | `NRFWWorldExtras.dll` | `0.1.0` | 配置文件 | `WorldExtrasTests` / `WorldExtrasHookAudit` |
| [T-046](tickets/T-046.md) | 潜行刺客流派（隐身、幽灵术、贴墙潜行/听觉联防、全武器弹反处决） | `NRFWStealth.dll` | `0.1.3` | 符文商人与战斗触发 | `StealthTests` / `StealthHookAudit` |
| [T-047](tickets/T-047.md) | 未放出装备、战盾符文与流血体系扩展（含 T-195 稀有度修复） | `NRFWArsenal.dll` | `0.1.5` | 城镇商人商店 | `ArsenalTests` / `ArsenalHookAudit` |
| [T-049](tickets/T-049.md) | 三大未实装武器大类复原（双节棍 / 双手重弩 / 太刀） | `NRFWWeapons.dll` | `0.1.1` | 城镇商人商店 | `WeaponsTests` / `WeaponsHookAudit` |
| [T-186](tickets/T-186.md) / [T-185](tickets/T-185.md) | 试炼核心扩展（第二/三试炼复原 + 第四试炼外置配置与守誓者议会 + T-180/T-181 原体 + T-195 视图重入） | `CrucibleUnlock.dll` | `0.11.6` | 第四尊雕像、`UserData/NRFWFourthTrial.json` | `FourthKeepersCombatTests` / `RuntimePolicyTests` / `ThirdTrialRuntimeTests` |
| [T-050](tickets/T-050.md) | 试炼深度扩展（隐藏房 ArenaF1 + Weight=0 真实回声 + 第五试炼 BossHorde） | `CrucibleUnlock.dll`（并入核心） | `0.11.6` | 试炼祭坛 | `CrucibleExpansionTests` / `CrucibleExpansionHookAudit` |
| [T-051](tickets/T-051.md) | 官方硬核生存模式（饥饿/口渴/体温，默认安全待机） | `NRFWSurvival.dll` | `0.1.0-t051.2` | 配置文件（T-135 已移除饥饿条 HUD） | `SurvivalTests` / `SurvivalHookAudit` |
| [T-052](tickets/T-052.md) | 家园种田系统复原（可耕种农田地块与作物生长） | `NRFWFarming.dll` | `0.1.0` | `F9`（摆放农田） | `FarmingTests` / `FarmingHookAudit` |
| [T-053](tickets/T-053.md) | 官方 PvP 决斗、圣城绞刑架 FFA 与回合制竞技场复原 | `NRFWPvpArena.dll` | `0.1.0-t053.3` | 配置文件与护甲上架（T-135 已移除召唤竞技场大师/本地比赛面板） | `PvpArenaTests` / `PvpArenaHookAudit` |
| [T-054](tickets/T-054.md) | 佣兵随行、VIP 护送、宠物领路与怪群互殴 | `NRFWAllies.dll` | `0.1.0` | 仅配置文件「敌人互殴」（T-135 已移除召唤/宠物面板入口） | `AlliesTests` / `AlliesHookAudit` |
| [T-055](tickets/T-055.md) | 大世界 Boss 无限重战与删减 Boss 招式/处决恢复 | `NRFWBossRematch.dll` | `0.1.0-t055.1` | 配置文件自动重战（T-135 已移除手动重置面板） | `BossRematchTests` / `BossRematchHookAudit` |
| [T-056](tickets/T-056.md) | 官方录片拍照、隐藏景点漫游（含建造师室内与丘陵洞穴 C）、木桩与刷怪器 | `NRFWSandboxTools.dll` | `0.1.1` | `F11` 纯净拍照（T-135 已移除传送/木桩/刷怪器/自由镜头/慢动作/画质预设面板） | `SandboxToolsTests` / `SandboxToolsHookAudit` |
| [T-057](tickets/T-057.md) | 城镇高阶商人 L4–L6、未用金色独特词条、8 高阶指环与 ORCA 避障 | `NRFWTownEconomy.dll` | `0.1.4` | 城镇商人商店 | `TownEconomyTests` / `TownEconomyHookAudit` |
| [T-058](tickets/T-058.md) | 职业与特质系统自研后端复原（20 职业 / 60 特质） | `NRFWClasses.dll` | `0.1.0-t058.1` | 仅手改 `UserData/NRFWClasses_profiles.json`（T-135 已移除选职面板） | `ClassesTests` / `ClassesHookAudit` |
| [T-059](tickets/T-059.md) | 异域副手武器（烟斗/钩爪/头骨/鞭）、捕兽夹与原型法术补完（含 T-195 重入修复） | `NRFWExotics.dll` | `0.1.3` | 城镇商人商店 | `ExoticsTests` / `ExoticsHookAudit` |
| [T-060](tickets/T-060.md) | 世界导演（活动日历倍率、自定义难度、昼夜天气与模块化硬核开关） | `NRFWWorldEvents.dll` | `0.1.0-t060.1` | 配置文件（T-135 已移除时间跳转/一键重置天气与区域面板） | `WorldEventsTests` / `WorldEventsHookAudit` |
| [T-061](tickets/T-061.md) | 未投放悬赏精英狩猎、6 档家园舒适度面板与农民 Willem | `NRFWBountiesWillem.dll` | `0.1.0-t061.1` | 仅保留后台钩子与数据读取，当前无可见效果或交互入口（T-135 已移除面板） | `BountiesWillemTests` / `BountiesWillemHookAudit` |
| [T-183](tickets/T-183.md) | 达拉克二阶段残肢双 Boss 战还原（残肢 AI / 毒洼 / 双血条 / 狂暴） | `NRFWDarakDualBoss.dll` | `0.1.1` | 配置文件 | `DarakDualBossTests` / `DarakDualBossHookAudit` |
| [T-175](tickets/T-175.md) | 飞翼母虫（The Winged Mother）Boss 战复原（产卵、尖啸召援、寄生蝠与落石） | `NRFWWingedMother.dll` | `0.1.0` | `F7` / `Shift+F7`（焦点/安全区门控）与配置文件 | `WingedMotherTests` / `WingedMotherHookAudit` |
| [T-190](tickets/T-190.md) / [T-202](tickets/T-202.md) / [T-207](tickets/T-207.md) | 捷德长棍（三段默认普攻、`T-197` 回旋刃、`T-199` 蓄力交接、`T-202` 手感与 `DB4` 招架、`T-207` 低扫双踢判定与棍声、翡翠玉段） | `NRFWJadeStaff.dll` | `0.1.3` | 菲尔莫尔商店、默认首次入包与 `%LOCALAPPDATA%/NRFW/JadeStaffAssets/` | `JadeStaffTests` / `JadeStaffHookAudit` |

---

## 热键总表（零冲突校验）

全分支全部热键均采用焦点门控、严格修饰键隔离（裸键强制 `!Ctrl && !Alt && !Shift`）与边沿触发检测，已移除全部 F 键面板快捷键：

| 热键 | 归属插件 | 作用 |
|---|---|---|
| `F7` | `NRFWWingedMother.dll`（T-175） | 发起/重开飞翼母虫 Boss 战（严格裸键，焦点/对话/圣城安全区门控，纯 NavMesh 落点；可在配置 `AllowSacramentSpawn` 放开圣城） |
| `Shift+F7` | `NRFWWingedMother.dll`（T-175） | 中止当前飞翼母虫 Boss 战并清理全部召唤物与擒抱锁定（焦点门控） |
| `F8` | （预留给自由相机） | 本分支不占用 |
| `F9` | `NRFWFarming.dll`（T-052） | 在角色前方生成可耕种农田地块（严格裸键） |
| `F11` | `NRFWSandboxTools.dll`（T-056） | 一键切换纯净拍照画面（隐藏/恢复 UI、水印与版本号，严格裸键） |

---

## 单机与存档安全说明

1. **版本门控**：各插件均校验目标构建版本（公测 `public / 22928553`），遇到版本不匹配时安全退化为只读/不生效状态，避免盲打偏移或破坏帧状态。
2. **单机离线优先**：凡涉及刷怪、数值改写、状态机干预、职业/特质、生存/世界导演与 PvP 试验的模块，均带有联机/非单机门控或默认保守（Vanilla-Safe）开关；请勿在公开联机或共享多人世界中盲目启用实验项。
3. **源存档保护**：自研持久化状态（如职业点数、配置偏好、面板记忆等）均写入独立插件配置或匿名槽位 JSON，**不直接改写游戏源存档文件**；实机试玩前仍建议先手动备份角色与世界存档。
4. **按需启用**：18 个叠加插件均为独立 DLL，可按需在挖掘副本中启用，但依赖下面的挖掘模式检查。

## 挖掘模式（T-068）

`NRFWExcavationMode.dll` 只装在挖掘副本。安装器提供 `UserData/NRFWExcavationMode.json`、副本 `StreamingAssets/config_overrides.csv` 和 `DataStore/NRFW-SEEDED.json`。插件校验 CSV 的 `Path,Configuration,Override` 表头、独立存档路径和 `ForceOfflineMode=true`，并拒绝存档根及其所有祖先、直属子目录、构建号目录下一级的 junction／symlink；通过后才加装 Harmony 兜底。

查看日志中最后一条 `EXCAVATION MODE`：`pending` 允许叠加插件初始化，但隔离尚未确认；存档目录和离线状态两项都正确才进入 `ready`。就绪后仍每约 2 秒复查：发现失配、存档读取超时（已初始化但 300 秒仍未读到存在的目录，或首次取得 `ViewFrame.Active` 后 600 秒仍未初始化）或连续 5 次读取异常即转为 `failed`，卸载 18 个叠加插件、撤掉补丁，并显示红色警告。缺少模式插件也会停用叠加插件；第四试炼的守誓者路线也要求当前离线会话和独立存档已通过检查。其余核心功能保持原有行为。

左下角仅保留基于 uGUI `ScreenSpaceOverlay` Canvas 渲染的 `NRFW 挖掘版` 隔离状态角标（插件版本、短提交号，以及离线／独立存档的 `✓`、`?` 或 `✗`）。绿＝就绪，黄＝等待确认，红＝失败。在副本的 `UserData/MelonPreferences.cfg` 将 `[NRFWExcavationMode]` 下的 `show_version_label` 设为 `false` 可关闭角标；失败红框仍会显示。

挖掘存档默认放在副本 Steam 库根下的 `DataStore`，必须位于 LocalLow 之外。公开线存档只读复制一次；以后两个存档根不再同步，挖掘档永不回流公开线。挖掘档无云备份，由安装器在安装前按大小和时间做本地备份，不算哈希。

### 已知限制

- CSV 核对通过后，叠加插件在 `pending` 阶段即放行，此时游戏实际存档目录尚未确认。
- 失败停用会撤掉叠加补丁，但不会回滚插件已经修改的游戏状态。
- 主菜单阶段无法确认离线状态，角标显示 `?`。

---

## 本地构建与离线验证命令

> 下列构建与验证命令在仓库根目录或本分支 worktree 执行；它们不启动游戏、不安装插件、不校验本地文件哈希。测试版安装另从 `main` 主检出运行统一脚本，遵守退出检查与试玩槽规则。

```powershell
# 1. 全量编译解决方案（22 插件 + 纯托管测试 + 工具，要求 0 Warning / 0 Error）
.\.dotnet\dotnet.exe build NRFWMods.sln -c Release

# 2. 一键运行 excavation 全量验证（22 插件构建 + 25 套纯托管测试 + 模式 DLL PE 元数据检查 + 19 套 PE Hook 审计 + ExcavationIcfAudit）
powershell -ExecutionPolicy Bypass -File .\verify-excavation.ps1

# 3. 运行原有核心插件与第三/第四试炼离线验证
powershell -ExecutionPolicy Bypass -File .\verify-local.ps1
powershell -ExecutionPolicy Bypass -File .\verify-third-trial.ps1
```

全量 ICF 审计需要离线 `MethodAddressToToken.db`：放入 `vendor/generated/`，或将 `NRFW_METHOD_DB` 指向独立离线副本。验证脚本不会从 Steam 安装目录查找它。

无 `vendor/` 环境（如 GitHub Actions）可直接运行全部 41 套纯托管测试（入口见 `.github/workflows/ci.yml`）。
