# 原生证据与复核入口

[知识库](README.md) · [设计单](design.md) · [实例](cases.md)

## 版本边界

本次复核针对 Steam 构建 **22928553**、Windows x64、IL2CPP 元数据 v31。REA 7.0.0 的本地元数据解析与二进制链接模块把方法记录关联到镜像，随后以指令、调用顺序、字段与运行库交叉检查。使用内存解析，不使用会生成本地文件哈希的检查入口。没有运行游戏。

该构建 228,654 条方法记录中，208,010 条有代码位置。部分方法没有独立代码体，部分共用地址。下列 R 编号是本库的主题索引，数字为此构建的元数据方法下标。RVA 是相对虚拟地址，**不能跨版本复用为补丁地址**。每行列出相关位置，方法之间不一定直接调用。

## R · 原生代码路径

| 主题 | 定位点 | 需要读到的行为 |
| --- | --- | --- |
| R01 输入 | `PlayerControllerData.TryQueuePlugin` #47902，RVA `0x5A81650`，`TryExecuteQueuedPlugin` #47904，主手候选 #48155 | 同索引比较在 #47902 +0x47，跳入成功路径。检查竞争、消费和清队 |
| R02 选招 | 主手 `ResolveAction` #48157，`WeaponStaticData.GetCombo` #56739、`GetNextAction` #56750 | 情境、装备、连段和起手的选择 |
| R03 拍位 | `ActionUtils.GetNextActionRefInCombo` #50511，RVA `0x5B9F510`，#50514、#50221、#50248 | 本构建起手两处子招引用比较在 +0x196 和 +0x1AB。再看同链判断、取消和清理 |
| R04 蓄力 | `MeleeAttackWindupData.Update` #46653、`GetDesiredAction` #46659、#46660、#46661、#46665–46667、#46652 | 按住状态、开窗、有效子招、费用、到期和起手排队 |
| R05 交付 | 起手 `ExecuteAction` #46656、回调 #46677、`SetupActionBeforeExecution` #50517、`ActionComponent.Execute` #50238、#46603、#46628–46629 | 比较进入动作本体前后的字段，区分通用与近战目标 |
| R06 费用 | `ActionData.CanAffordAction` #50339、#50340、#50346、`StatsSystem.Hero.CanAffordStamina` #58338、#58332 | 覆盖是否有效、费用资格、是否实际支付 |
| R07 时间 | `ActionSystem.UpdateActionLayerAction` #50483、#50487、#50298、#50304、#50308、#50310、#50316–50317、#50322–50323 | 分段与调速区、程序化取消及转向开关 |
| R08 移动 | `MeleeAttackDataBase.ExecuteMovement` #46604、#46605、#46606、#46610 | 下落、重力曲线、边沿保护、目标与拉伸 |
| R09 接触 | `ActionData.UpdateDamage` #50368、#50370–50371、`QuantumWeaponCollider.Overlap` #47032、#46627 | 窗口、形状、重叠、伤害解析的边界 |
| R10 蓄力反馈 | `TrySendChargeStartEvent` #46655、`PerformCleanup` #46650、#21550–21551、#38242–38246 | 开始、进度、停止及中断时的清理 |
| R11 视图 | `EntityView.UpdateActionViewActionComponent` #21030、`TimelineActionView` #19643–19645 | 状态对应的视图启动、更新和停止 |
| R12 骨架 | `UpdateAnimations.Tick` #12438、`MoonAnimator.OnAfterPlayableGraphEvaluated` #202796、#202816 | 动画图求值与后处理的先后 |
| R13 招架 | `PlayerControllerData.OnCreateEntityInstance` #47895、`ParryActionData.IsInParryWindow` #46688、#46687、#46690 | 程序化分支、控制器配置和成功条件 |

<a id="ids"></a>
## 字段速查 · 先认类型，再读编号

在本构建直接读取 `Quantum` 命名空间的枚举定义。下表选取设计和排查最常用的项。数字只在同一个枚举中有意义。例如 6 可以是下落入口、允许接下一击或重力倍率。排查时记录 **类型、名称、区间和所属动作**，不能只留下一个数字。

| 类型与本构建类型下标 | 编号与字段 | 该看什么 |
| --- | --- | --- |
| `ArmamentActionType` 10935 | 0 Specials，1 NormalCombos，2 RunCombos，3 QuickstepCombos，4 RollCombos，5 Knockdowns，6 PlungeAttacks，7 Parries | 先选入口和拍位，再查引用的动作 |
| `QuantumActionSectionId` 8547 | 2 InterruptibleByAll，3 InterruptibleByMovement，4 InterruptibleByAction，5 InterruptibleByConcreteAction，6 InterruptibleByNextAttack，40 InterruptibleByRun | 写清接受哪种打断，继续核对动作类型或具体引用 |
| 同上 | 10 AllowActionQueueing，11 AllowNormalAttack，12 AllowChargeAttack，13 ParryWindow，14 Impact | 排队、起手交付、招架和冲击分别观察 |
| 同上 | 18 ApplyDamage，24 LeftFootDown，25 RightFootDown，27 Windup，30 AlignWithGround，36 InAir，43 ApplyAdditionalCost，44 DetectInputChange | 给接触、支撑、状态和附加费用找观测点。存在枚举不保证本招写了这个段 |
| `QuantumFPCurveId` 8548 | 1 DirectionControlMultiplier，3 RotateToTargetMultiplier，6 GravityMultiplier，12 OrientationControl，14 RootMotionStretch，15 RotateToTargetAngleOffset，18 ChargeDamageMultiplier | 先查本招是否配置曲线，再查使用者、采样时间和缺省值 |
| `AttackSectionId` 8552 | −1 Startup，1 Active，−2 Recovery，0 Idle | 动作阶段。和时间线上的可取消段、碰撞窗分别读取 |

## Q · 按版本复核运行数据

从主检出的 [ActionTable 说明](../../tools/ActionTable/README.md)了解类型树和运行库的读取方式。工具在主检出维护和运行，导出表只留本机。以下为分析时的取数口径，基础对照表不直接给出下面所有统计。

- **Q1**　按类型标出 `ArmamentActionSelectionDataAsset`，按运行时记录身份连接后解析 `SelectionData`。本次成功读取 235 张表，其中 187 张有普攻。按槽逐条计引用，再按动作身份去重。606 个普攻槽中有 314 个直接近战、286 个起手和 6 个弓类。外层 `ChargeAction` 都为空。普通 / 蓄力伤害覆盖分别启用 494 / 7 次。另按 `NormalAttack`、`ChargedAttack` 和 `AllowOvercharge` 字段复查全库起手集合，得到 168 个对象。这个数不能与槽引用数混用。
- **Q2**　选择表 `scimitar`、`halberds` 和 `staves` 分别对照首拍与后续拍。先读起手段 11 / 12，再读各子招碰撞窗、排队段 10、接招段 6 和重定时。固定点秒值按原始值除以 65536，再乘 60 取就近整数用于表格。临界判断保留原始精度。
- **Q3**　下落和招架分别按槽 6 和 7 去重。检查下落标志、曲线 6 和段 14，招架检查段 13。沿控制器 `3630411870483920096` 的插件列表复核 `2649344157635976578` 的招架起止。体力规则对照模拟配置 `2758110222954783787` 的 `AllowNegativeStamina`。

## P · 项目参照与更新

- **P1**　[动作规则](../../src/JadeStaff/JadeStaffPolicy.cs)、[起手与衍生](../../src/JadeStaff/Moves/JadeHeavyAndParryMoves.cs)、[注册与判定](../../src/JadeStaff/JadeStaffRegistry.cs)、[连段切分](../../src/JadeStaff/JadeStudioCombo.cs)。读实际发布的选择表和时间线，不能只看默认常量。
- **P2**　[片段裁切](../../src/JadeStaff/JadeCombatClips.cs)、[视图取样](../../src/JadeStaff/JadeStaffAnimator.cs)、[姿态混合](../../src/JadeStaff/JadePoseBlend.cs)、[武器显示](../../src/JadeStaff/JadeStaffWeaponVisual.cs)、[收招重放](../../tests/JadeStaffTests/SpinRecoveryTests.cs)。

游戏更新时先按名字、签名、类型和调用关系重新定位，再核对字段和运行时数据。更新受影响的例子和版本标记，未重验的旧结论保留适用版本。只变更模组时先复查 P 项与回归指标。原生取数只能证明该路径存在，不能单独证明实机一定选择了它。
