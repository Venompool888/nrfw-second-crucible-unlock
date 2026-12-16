# NRFW 技术知识库总索引

本知识库汇总《No Rest for the Wicked》Mod 开发在 **公开线（`main`）** 与 **挖掘线（`excavation`）** 两条独立主干上沉淀的底层机制、避坑准则与实作范式，面向 AI 协作会话、审查人员与维护者。

- **对照基线**：官方 Steam 公测分支 `public` **Build 22928553**（MelonLoader 0.7.3，Unity 6000.1.15f1，IL2CPP 元数据 v31）；`main @ f22fb2a`（8 个插件），`excavation @ 448d979`（22 个插件）。
- **标注口径**：「原生」= 在指定构建代码或数据中直接观察到的行为；「项目」= 仓库当前已合入实现；「建议」= 可调整的工程约定；「待验」= 尚待实机试玩或补充运行证据。
- **行为铁律**：不启动或操作游戏，不改游戏本体与源存档，不计算本地文件哈希；本库不记录任何本机绝对路径、真实邮箱、SteamID 或存档文件名。

## 你要做什么

| 目标 | 推荐入口 | 离开这一页时应掌握 |
|---|---|---|
| 写新 Harmony / Dobby 钩子，避免递归崩或打中 ICF 折叠方法 | [IL2CPP 与原生钩子避坑](il2cpp-and-hooks.md) | `NativeDetourCoordinator`、`/OPT:ICF` 审计、被剥离接口与异常看门狗隔离 |
| 注入运行时克隆资产、挂载骨骼/布料/音效或更新商店表 | [Quantum 模拟与资产视图](quantum-and-assets.md) | `FrameVerified` 边界、`DynamicExplicit` 注册、退回主菜单重入与清理生命周期 |
| 处理公开线联机门控、存档风险与挖掘线隔离自检 | [联机安全、存档保护与双线隔离](coop-and-saves.md) | `IsOffline` 门禁、跨会话残余清理、挖掘模式 `pending/ready/failed` 状态机 |
| 还原未放出敌人、多 Boss 协同、试炼房间与推进流程 | [敌人、Boss AI 与试炼体系](boss-and-trials.md) | `blocked_actions` 剥离兜底、双血条预加载、`RmCurve` 飞出延时晋升碰撞体 |
| 做投射物追踪/贴地、多骨骼软物理武器或演播室动作管线 | [武器、投射物与演播室管线](weapons-projectiles-and-studio.md) | 绕身出射分离、地形抬升、11/32 骨物理、CerimStudio 整数帧窗口 |
| 设计玩家近战普攻、蓄力、招架、下落与手感验收（挖掘线） | [玩家动作知识库（`excavation`）](https://github.com/Venompool888/nrfw-second-crucible-unlock/blob/excavation/docs/actions/README.md) | 输入排队、起手交付、费用回退、时钟重定时、承重脚与握持间隙量测 |
| 应对游戏版本升级、核对双线文档漂移或回填试玩待验项 | [知识库维护与版本漂移复核](maintenance-and-drift.md) | 升级构建复核顺序、跨线文档同步触发条件与待实机验证总表 |

## 按症状快速排查

| 现象 / 报错 | 先查哪里 | 核心原因线索 |
|---|---|---|
| 首帧或首次调用即栈溢出 `0xc00000fd` | [多插件共享 Dobby 钩子](il2cpp-and-hooks.md#dobby-shared) | 同一 RVA 挂两个 `NativeHook<T>` 覆盖了 `±2GB` 跳板槽；须走 `NativeDetourCoordinator` |
| 冷启动 7–8 秒崩溃 `coreclr.dll+0x9685a` (`0xc0000005`) | [CoreCLR 延迟槽位解析](il2cpp-and-hooks.md#coreclr-preload) | 钩父类 `EntityView` 虚槽前未预加载子类（如 `PlayerControllerView`）元数据 |
| 进世界约 15–20 秒后原生看门狗退出（`0xc0000409`） | [异常隔离与看门狗](il2cpp-and-hooks.md#watchdog) | 每帧回调（`Update`/钩子）向原生逃逸异常或高频 `Dictionary.Add` 冲突 |
| 调用 `AudioClip.Create` / 两参 `SetParent` / 非 Legacy `SetCurve` 异常 | [IL2CPP 剥离接口](il2cpp-and-hooks.md#stripped-apis) | Unity 6000.1.15f1 IL2CPP 构建裁剪了对应 API；需走合规替代或离线桩审计 |
| 退回主菜单二次进图被弹回，`TargetAssetNotFound` 或 `has invalid rarity!` | [跨会话重入与悬空引用](quantum-and-assets.md#session-reentry) | 静态资产残留了上一局的 `DynamicExplicit` GUID，或未按 `UniqueItemConfig` 写稀有度 |
| 写 `ArmamentActionSelectionSetNew` 后世界加载报 `OverflowException` | [值类型映射 ABI 陷阱](il2cpp-and-hooks.md#enum-map-abi) | 托管 `set_Item` 传入了装箱指针而非 8 字节结构体载荷；必须走 `SelectionMapWriter` |
| 换装/代理骨骼销毁后近战命中必崩或角色滞留 T-Pose | [骨骼、布料与 GibSystem](quantum-and-assets.md#rig-cloth-gib) | `GibSystem.m_allBones` 残留已销毁变换，或改完网格未设 `AlwaysAnimate` 与刷新可见性缓存 |
| 玩家动作多按没反应、蓄力跳变、滑步或断连 | [动作症状表（`excavation`）](https://github.com/Venompool888/nrfw-second-crucible-unlock/blob/excavation/docs/actions/README.md) | 区分 `QueuedPluginIndex` 单槽、起手 `Windup` 边沿、时钟倍率与根轨替换 |

## 仓库配套索引

- **玩家功能与版本百科**：[公开版改动详表](../wiki/public-line.md) · [挖掘版改动详表](../wiki/excavation-line.md) · [挖掘线主干说明（`excavation`）](https://github.com/Venompool888/nrfw-second-crucible-unlock/blob/excavation/docs/EXCAVATION-BRANCH.md)
- **研发流程与工具链**：[AGENTS.md](../../AGENTS.md) · [开发流程](../DEVELOPMENT-PROCESS.md) · [协调工作流与审查红旗](../WORKFLOW-TOOLS.md) · [ActionTable 离线导出](../../tools/ActionTable/README.md)
- **专项历史研究**：[第三试炼还原档案](../../research/third-trial/README.md) · [死灵随从导航静默分析](../../research/necromancy/teleport-navdata-static-notes.md)
