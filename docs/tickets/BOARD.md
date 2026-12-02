# 工单看板

工单在 GitHub 上：https://github.com/Venompool888/nrfw-second-crucible-unlock/issues （标签：类型、优先级、area:模块、待审批、待决定、待试玩验证、已验证）。本地文件和 GitHub issue 一一对应。流程见 `README.md` 和 `../DEVELOPMENT-PROCESS.md`。

状态：待审批 → 待做 → 进行中 → 测试中 → 已合入 → 试玩验证通过；暂时放弃的工单放「搁置」，代码留在任务分支。审批通过前不动工。

## 待审批（2）

| 工单 | GitHub | 类型 | 优先级 | 模块 | 标题 |
|---|---|---|---|---|---|
| [T-026](T-026.md) | [#44](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/44) | feature | P2 | echo-combo | 回声骑士自定义 AI 闪现组合技（兼容演播室招式表 JSON） |
| [T-022](T-022.md) | [#37](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/37) | bug | P3 | necromancy | Boss 随从跟随的收尾：`IDLE-FOLLOW` 距离按编队算，减少兜底传送 |

## 待做（0）

## 进行中（1）

| 工单 | GitHub | 类型 | 优先级 | 模块 | 标题 |
|---|---|---|---|---|---|
| [T-108](T-108.md) | [#179](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/179) | bug | P2 | third-trial / enemy-restoration / broken-vow | 第三试炼恢复敌人与背誓人补完的运行时健壮性（`0.11.8-t108.1`，待试玩） |

## 测试中（0）

## 搁置（1）

| 工单 | GitHub | 类型 | 优先级 | 模块 | 标题 | 代码 |
|---|---|---|---|---|---|---|
| [T-021](T-021.md) | [#33](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/33) | feature | P2 | performance | 性能优化与实时管线诊断插件（NRFW Performance 0.3.0；2026-12-01 维护者决定暂时放弃，已从 `main` 撤出） | 分支 `t/T-021-performance-optimizer`（`2edc3a9`） |

## 已合入（40）

| 工单 | GitHub | 类型 | 优先级 | 模块 | 标题 | 合入 |
|---|---|---|---|---|---|---|
| [T-065](T-065.md) | [#99](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/99) | bug | P2 | necromancy | 随从助战传送落点实体地面核验与深坑救援（Necromancy 0.27.1，待试玩验证） | PR #176 · `ab549f4` |
| [T-092](T-092.md) | [#153](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/153) | task | P1 | workflow | 试玩扫描归档并分析 Player.log：异常风暴、看门狗退出与 Windows 崩溃事件分类（工具，待试玩验证） | PR #161 · `d52756d` |
| [T-041](T-041.md) | [#74](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/74) | bug | P1 | third-trial | 修复第三试炼恢复敌人实战缺陷：双匕首 12 招 0 伤与动作级弹反视图缺失（Crucible Unlock 0.11.7；法杖部分由 T-077 替代，测试版 `0.11.0-t041.1` 已试玩双匕首，合入版待试玩验证） | PR #156 · `6d96d8b` |
| [T-077](T-077.md) | [#125](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/125) | bug | P1 | third-trial | 第三试炼法杖审判者放法术卡死后闪退：完整恢复 10/10 招式与 5 个缺失原型法术（Crucible Unlock 0.11.6，测试版 `0.11.5-t077.4` 已试玩通过，合入版待试玩验证） | PR #150 · `8a0ed3d` |
| [T-076](T-076.md) | [#122](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/122) | feature | P2 | necromancy | 死灵随从召唤地底升起过渡（反转试炼下沉曲线 + 地面融池特效，Necromancy 0.27.0，待试玩验证） | PR #124 · `a7ce4e2` |
| [T-075](T-075.md) | [#121](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/121) | task | P1 | workflow | 安装可追溯：固定安装报告、状态页分支树、工单依赖 | PR #123 |
| [T-068](T-068.md) | [#104](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/104) | feature | P1 | workflow / excavation | 挖掘模式：挖掘副本整体离线、使用独立存档，不满足条件时叠加插件全部停用 | PR #110 · `3aa84ca`（工具，main）；PR #113 · `ab27e2a`（插件，excavation） |
| [T-069](T-069.md) | [#107](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/107) | task | P1 | workflow | 两条线完全独立 + 流程规则重建 + AI 协作框架（AGENTS） | PR #112 · `bf8f6df` |
| [T-071](T-071.md) | [#109](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/109) | task | P1 | workflow | 试玩后自动核对日志：游戏关闭后发现新会话、核对待验证工单、出报告、通知维护者 | PR #114 · `8329239` |
| [T-070](T-070.md) | [#108](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/108) | feature | P2 | crucible | 游戏内版本角标：公开线常驻显示「NRFW 公开版 版本 · 提交」（Crucible Unlock 0.11.5，待试玩验证） | PR #111 · `0b48db3` |
| [T-066](T-066.md) | [#102](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/102) | task | P1 | workflow | 统一安装流水线：两份游戏各装一条线、整套安装、状态文件、并发保护、一条命令看两边装的是什么（安装工具，待试玩验证） | PR #106 · `d64df44` |
| [T-067](T-067.md) | [#103](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/103) | task | P1 | workflow | 构建标识统一：全部插件启动横幅打印线／分支／提交／脏标记；混装告警；修 playtest-ticket-check（Crucible Unlock 0.11.4 / Necromancy 0.26.6 / Bowgun Audio Sync 0.3.4，待试玩验证） | PR #105 · `56cbcd2` |
| [T-043](T-043.md) | [#76](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/76) | bug | P1 | crucible | 在线世界里第三、第四试炼的雕像无法献祭（就绪改为只按帧内容判定，Crucible Unlock 0.11.3，待试玩验证） | PR #101 · `5a60e21` |
| [T-042](T-042.md) | [#75](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/75) | bug | P1 | crucible | 献祭后 Impossible shuffle 闪退（会话级洗牌表被指定楼层删空，生成前自愈）；加献祭玩家限制（Crucible Unlock 0.11.2，待试玩验证） | PR #100 · `73d046f` |
| [T-048](T-048.md) | [#81](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/81) | bug | P1 | crucible / necromancy | 联机第二试炼第 6 层刷成瘟疫达拉克（检查点后的场地内容没改写），击杀后因随从特效残留骨骼引用刷异常闪退（Crucible Unlock 0.11.1 + Necromancy 0.26.5，待试玩验证） | PR #82 · `f5f55d4` |
| [T-040](T-040.md) | [#72](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/72) | feature | P1 | third-trial | 第三试炼改版为 7 房双怪搭配并新增 4 种未放出敌人（共 14 种，Crucible Unlock 0.11.0，待试玩验证） | PR #73 · `97ca9a9` |
| [T-037](T-037.md) | [#65](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/65) | bug | P2 | necromancy | 部分起尸随从沉到地面以下约 2 米（Necromancy 0.26.4：沉入地下时抬回地面；根因未查清，矫正未实机触发，待试玩验证） | PR #71 · `1db9115` |
| [T-036](T-036.md) | [#63](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/63) | bug | P2 | necromancy | 原版起尸随从换区域后不走路，导航网格不重绑（Necromancy 0.26.3；`0.25.0` 合测包已试玩：换区域后重绑并恢复走路） | PR #70 · `c183423` |
| [T-035](T-035.md) | [#62](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/62) | bug | P2 | necromancy | 随从召出后先出现在地面下（Necromancy 0.26.2，待试玩验证） | PR #64 |
| [T-034](T-034.md) | [#61](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/61) | bug | P1 | 启动 | PR #55 合测包在献祭辅助方法预编译时退出（Necromancy 0.26.1 / Crucible Unlock 0.10.3，待试玩验证） | PR #55 |
| [T-031](T-031.md) | [#54](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/54) | bug | P2 | necromancy | 活随从短暂失去幽魂外观（Necromancy 0.26.1 / Crucible Unlock 0.10.3，待试玩验证） | PR #55 |
| [T-033](T-033.md) | [#57](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/57) | bug | P2 | broken-vow | 背誓人盾砸地的地面图案淡出后仍会周期扣血（Necromancy 0.26.1 / Crucible Unlock 0.10.3，待试玩验证） | PR #55 |
| [T-039](T-039.md) | [#68](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/68) | bug | P1 | third-trial | 修复第三试炼视图注册 `set_ViewConfigsRef(null)` 空引用与非阻塞喷火特效（`Crucible Unlock 0.10.2` 已构建待安装；同代码 `0.10.1-t039.1` 已试玩割血进房并推至第 8 房以后） | PR #69 · `e5bf63e` |
| [T-032](T-032.md) | [#56](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/56) | feature | P2 | necromancy | 联机同步：在线世界安全模式（双方都装同版本时不失步），第一轮（Necromancy 0.26.0，合入版待安装；单机和两人都未试玩，待试玩验证） | PR #58（工单文档 PR #60 · `8a1a5b5`） |
| [T-038](T-038.md) | [#66](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/66) | bug | P1 | third-trial | 第三试炼恢复敌人全面修复：去重换双匕首审判者、补正衣装/词条/反应/空SoundHost与巨锤喷火特效（`Crucible Unlock 0.10.1`，合入版已安装，待试玩验证） | PR #67 · `2f83238` |
| [T-030](T-030.md) | [#51](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/51) | feature | P2 | necromancy / fourth-trial | 第四试炼背誓人奖励房宝箱掉落死灵法典（预镶沃里克、回声骑士符文；Necromancy 0.25.0，合入版已安装，待试玩验证） | PR #52 · `6a5c0cb` |
| [T-029](T-029.md) | [#50](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/50) | bug | P3 | necromancy | 恢复死灵起尸与普通召唤的左手抬手动作（Necromancy 0.24.1，待试玩验证） | PR #53 · `3d817ba` |
| [T-019](T-019.md) | [#28](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/28) | task | P1 | workflow | 统一工程基建与离线验证门禁（`NRFWMods.sln`、`Directory.Build.props`、无哈希 `verify-local.ps1`、纯逻辑 CI） | PR #30 · `e1b0758` |
| [T-013](T-013.md) | [#17](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/17) | feature | P2 | necromancy | 召唤物分档行为配置 + 随从间距环与助战传送（Necromancy 0.24.0；测试版 0.22.0-t013.2 已安装未试玩，合入版待试玩验证） | PR #22 · `c055932` |
| [T-025](T-025.md) | [#42](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/42) | feature | P2 | necromancy | Boss 符文进附魔商店，可镶到任何武器（盾牌除外）以及治疗宝典、死灵法典（Necromancy 0.23.0；测试版 0.22.0-t025.5 已试玩，合入版待试玩验证） | PR #43 · `eb859ec` |
| [T-028](T-028.md) | [#46](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/46) | bug | P2 | necromancy | Boss 随从出场演出从没暂停过 AI：`AiControllerComponent` 在控制器实体上 | PR #49 · `0c34a0c` |
| [T-027](T-027.md) | [#47](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/47) | feature | P1 | broken-vow / fourth-trial | 背誓人完整化补完与第四试炼直通入口（Crucible Unlock 0.10.0，待试玩验证） | PR #48 · `135b8e3` |
| [T-017](T-017.md) | [#26](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/26) | feature | P3 | necromancy | 随从幽魂外观重做（不积血、分层冷色、可配置）——含骨骼死气烟雾/鬼火粒子 | PR #32 · `816d773` |
| [T-024](T-024.md) | [#40](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/40) | feature | P2 | necromancy | 全部 Boss 召唤符文 + 每个 Boss 的默认表情反应 | PR #41 · `67f8bf7` |
| [T-016](T-016.md) | [#24](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/24) | bug | P2 | necromancy | Boss 召唤符文召出的随从在试炼场景不跟随玩家（只靠 20 米传回追上） | PR #36 · `5960699` |
| [T-014](T-014.md) | [#20](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/20) | feature | P2 | necromancy | 通用表情 → 招式反应（任何召唤物、多种表情各有反应）——第一阶段 + 多招 `pick` + 第二阶段离线对照表；第二阶段运行时部分、第四阶段未做 | PR #21 · `a05a963`；PR #39 · `539f55d` |
| [T-002](T-002.md) | [#3](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/3) | task | P2 | workflow | 采用 OriCoop 工作流（工单、分支、分层测试、PR） | PR #11 · `9fdcb86` |
| [T-001](T-001.md) | [#2](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/2) | feature | P2 | necromancy | 恢复未放出的死灵起尸玩法（raiseMinion / revive / healMinions + 治疗宝典） | PR #14 · `6a3e998` |
| [T-004](T-004.md) | [#5](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/5) | bug | P2 | necromancy | 治疗宝典镶不上死灵符文 | PR #14 · `6a3e998` |
| [T-005](T-005.md) | [#6](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/6) | bug | P3 | necromancy | 召唤出的随从没有颜色区别 | PR #14 · `6a3e998` |

## 试玩验证通过（11）

| 工单 | GitHub | 类型 | 优先级 | 模块 | 标题 | 合入 | 验证 |
|---|---|---|---|---|---|---|---|
| [T-023](T-023.md) | [#38](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/38) | feature | P2 | necromancy | 死灵法典副手装备（自定义图标/标题/4 槽位/预装沃里克与回声骑士符文/修复弹反挥书动作） | PR #45 · `5d5c62e` | 2026-11-29 · 0.21.0-t023.5 日志 |
| [T-018](T-018.md) | [#27](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/27) | feature | P3 | necromancy | 回声骑士召唤出场演出（玩家凶残之力起手 → 从天而降带 AOE → Taunt Short → 正常随从逻辑） | PR #35 · `dfc1316` | 2026-11-28 · 0.18.4-t018.3 日志 |
| [T-015](T-015.md) | [#23](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/23) | feature | P2 | necromancy | 自制 Boss 召唤符文（每枚召一种 Boss、带自己的图标）——首批沃里克、回声骑士 | PR #25 · `43a3b2b` | 2026-11-28 · 0.18.4 日志 |
| [T-003](T-003.md) | [#4](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/4) | bug | P1 | necromancy | 起尸系统在原版里没有注册，起尸无法运行 | PR #14 · `6a3e998` | 2026-11-28 · 0.17.0 日志 |
| [T-006](T-006.md) | [#7](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/7) | bug | P2 | necromancy | 随从与玩家互相误伤（联机玩家之间的友伤保持不变） | PR #14 · `6a3e998` | 2026-11-28 · 0.17.0 日志（仅「随从不伤召唤者」） |
| [T-007](T-007.md) | [#8](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/8) | bug | P2 | necromancy | 随从跟着传送后血量回满 | PR #14 · `6a3e998` | 2026-11-28 · 0.15.16 日志 |
| [T-008](T-008.md) | [#9](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/9) | feature | P3 | necromancy | 随从在场时限 | PR #14 · `6a3e998` | 2026-11-28 · 0.15.16 日志 |
| [T-009](T-009.md) | [#12](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/12) | feature | P3 | necromancy | 随从传回距离拉远到 3 倍 | PR #14 · `6a3e998` | 2026-11-28 · 0.17.0 日志 |
| [T-010](T-010.md) | [#13](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/13) | feature | P2 | necromancy | 起尸召出的随从改成沃里克 | PR #18 · `ab6f0a6` | 2026-11-28 · 0.17.0 日志 |
| [T-011](T-011.md) | [#15](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/15) | bug | P1 | necromancy | 0.13.1 战斗中崩溃：寻路实体缺导航组件；随从按水平距离与高度差决定是否传回 | PR #19 · `0936148` | 2026-11-28 · 0.17.0 日志 |
| [T-012](T-012.md) | [#16](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/16) | feature | P2 | necromancy | 发表情「怒吼」时让召出的沃里克放插剑震波 | PR #18 · `ab6f0a6` | 2026-11-28 · 0.15.16 画面 + 0.17.0 日志 |
