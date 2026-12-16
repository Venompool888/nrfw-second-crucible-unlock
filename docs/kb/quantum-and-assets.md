# Quantum 模拟、资产注入与视图生命周期专题

[← 知识库总索引](README.md) · [IL2CPP 与原生钩子](il2cpp-and-hooks.md)

本页整理 Quantum ECS 帧边界、运行时克隆资产注册、退回主菜单跨会话重入、骨骼与布料物理管线以及音效/商店接入的标准做法。

## 1. Verified 帧与 Predicted 帧边界

- **原生**：Quantum 模拟在回滚预测模型下运行，同一帧号可能在预测阶段（`!frame.IsVerified`）执行多次，随后在权威确认帧（`frame.IsVerified == true`）重新推进。
- **项目准则**：
  - **资产注册与持久状态写入**：优先且默认只在 `Frame.IsVerified` 执行；仅当某次生成在预测帧即需要视图解析时（如 `T-183`/`T-192` 的达拉克残肢），在 `EndOfFrameSystem.Update`（`IsVerified`）预热注册的同时提供幂等的预测帧临时桥接，并在回滚/切局时安全撤回。
  - **回声上限与一次性恢复**：如 `T-144` 将 `EchoCapRepair` 恢复限定在 `Frame.IsVerified`，防止预测回滚误触发恢复逻辑。
  - **表现去重**：音效、VFX、日志与诊断计数器必须按执行身份 / 帧边界去重，不能在预测重放时重复播种或触发多份表现。
  - **挖掘线延迟写表守卫**：挖掘线的商店写表与共享表修改在 `excavation` 上通过 `FrameWriteGate` 等待 `NRFWExcavationMode` 状态就绪，并在下次内容初始化前执行 `RetireStock` 清理，避免污染后续会话。

## 2. 运行时克隆资产与注册范式

- **项目（T-087、T-163、T-175、T-183、T-190、T-192）**：
  1. **私有 GUID 命名空间**：禁止修改或覆写原包 `quantumDatabase.bin` 的静态资产身份。自定义或克隆资产统一使用 `AssetGuidType.DynamicExplicit` 私有负 GUID 段（例如达拉克残肢 `0xC000543138330001..0006, 0008`、翼母 `0xC000543137350001..0014` 子段、长棍 `0x00004A4144450000UL` 掩码子空间）。
  2. **注册时机与双侧一致性**：仅仅写入 `DynamicAssetDB` 会导致原生 `Resolve` 每帧抛异常（`T-087`）；必须在 `InitializeContentSystem.OnInit` Postfix（或对应资产发布通道）通过 `storage.Add`（参见 [ArmamentPublication](../../src/Shared/ArmamentPublication.cs)）完成发布并**立即回读校验**，失败时按栈逆序 `Undo` 回滚。
  3. **禁止复用行号或 `InstanceGuid`**：视图侧的 `PseudoDestroyLinkedEntity` 等逻辑会按 `InstanceGuid` 缓存已销毁实体；在没有反汇编证据证明安全之前，严禁复用 `InstanceDataStorage` 行或旧 `InstanceGuid`（`T-141` / 红旗清单）。
  4. **序列化往返与创建表所有权**：对修改后的动作/连段/资产需做 `IAssetSerializerExtensions` 往返校验，并明确记录 `CreatedAssets` 所有权以便卸载或会话切换时清理。

<a id="session-reentry"></a>
## 3. 退回主菜单与跨会话重入（T-163 / T-195）

单进程下「进世界 → 退回主菜单 → 再次进世界」是极高频崩溃点，主要来自四类跨会话残留：

| 残留位置 | 典型报错 / 症状 | 项目根治方案 |
|---|---|---|
| 静态 `WeaponStaticData` 引用了上一局的动态负 GUID 碰撞体 | `WeaponCollider[...] Reason TargetAssetNotFound` | 进程级缓存原版基线 `WeaponCollider`，在 `BeforeContentInit`（早于 `ValidateAssets`）自动还原悬空动态引用（T-163 / T-195） |
| 商店表 `PersistentItemInstance` / 活体货架稀有度未与物品原型对齐 | 二次进图 `ValidateAssets` 报 `has invalid rarity!` | 统一按 `HeroItemData.UniqueItemConfig`（`IsUnique ? UniqueRarity : White`）解析稀有度（T-163 / T-195） |
| 视图解析器强行写入 `ctx.m_allAssets` 或未在 `ResourceManager` 切换时退租旧 wrapper | `VIEW IDENTITY CONFLICT` / `Foreign runtime cache collision` | 移除对 `ctx.m_allAssets` 的越权写入；通过 [ViewOwnership](../../src/Shared/ViewOwnership.cs) 追踪自有条目，在 `RetireContext` / `ReleaseEntries` 与重绑前先退租旧会话 wrapper |
| 动作资产（如飞扑毒洼事件）跨会话留存至新局或联机局 | 联机帧状态污染或逻辑异常 | 在 `InitializeContentSystem.OnInit` 与非离线 `EndOfFrame` 幂等清理（如 `TryCleanLeapPoisonPuddleIfInjected`，T-192） |

<a id="rig-cloth-gib"></a>
## 4. 动画、骨架、布料与 `GibSystem` 生命周期

- **原生管线顺序（T-172 实证）**：
  `Moon.AnimationControl.UpdateAnimations.Tick` 评估 `PlayableGraph` 写入主角真实骨架 `Skeleton_GRP/root_JNT/...` → `MoonAnimator.OnAfterPlayableGraphEvaluated(float)` 执行 `RunPostprocessChain`（含扭转骨与重定位）→ `MoonClothUpdate` 更新布料物理（`MoonMeshCloth`、`MoonClothComponent`、`MoonClothCollider`）→ Unity 蒙皮渲染。
- **护甲与武器挂载原则**：
  - 主角护甲（`HeroArmourView` + `AttachableRigItem`）直接缝合在真实 `*_JNT` 骨架上。**不要用自建代理骨架替换 `SkinnedMeshRenderer.bones`**（否则护甲、布料与碰撞体全部停在原地）；需要外部驱动全身姿态时，在 `OnAfterPlayableGraphEvaluated` 之前混合写入真实 `*_JNT` 骨骼并在暂停帧（`delta <= 0`）跳过混合。
  - 拔出武器/盾牌时，`CharacterWeapon.OnUnsheathed` 会将渲染节点重挂到 `HumanoidViewAvatar` 的 4 个手部挂点（`RightHandWeaponSocket`、`LeftHandWeaponSocket`、`LeftHandShieldSocket`、`LeftHandCrossbowSocket`），它们位于 `Skeleton_GRP` 下而非 `HeroWeaponView` 子树内；隐藏或替换手持道具时必须同时扫描这 4 个挂点且按指针去重，清理时只恢复原本 `enabled == true` 的渲染器（T-172）。
- **变体换体（`SkinnedMeshRenderer` 原地替换，T-180 / T-181）**：
  - 第三试炼 `inquisitor_bruiser` / `dead_tide_bruiser` 等单网格换体直接替换宿主活跃 `SkinnedMeshRenderer`（跳过未激活子网格），将 `Animator.cullingMode` 提为 `AlwaysAnimate` 并主动使 `MoonAnimator` 可见性缓存失效，防止 T-Pose 裁剪冻结。
  - **销毁顺序铁律（T-048 / T-180）**：游戏 `GibSystem.m_allBones` 会收集骨骼下的子节点。归池/回退时，**必须先执行 `GibSystem.ResetAndClear()` 并剪除空的 `m_skin` 引用**，再恢复宿主网格/骨骼并销毁代理骨；否则下一次近战命中即抛异常。
- **Addressables 句柄与视效清理**：只释放插件自己额外申请的句柄，且仅在代际边界（换会话、换资源上下文）释放，避免引用计数归零把场景正在使用的网格/材质卸掉；回声/隐身等材质淡出状态须按原生 `IntPtr` 记录原始值并支持随时打断与世界重置恢复（`T-146`）。

## 5. 音频与商店接入范式

- **音频两条合规路线**：
  1. **原生 Wwise 3D 音频（优先，T-183 / T-186 / T-192）**：挂载私有子物体 `SoundHost`（如 `DarakHeadAudio`）播放 `Character` / `Combat` 音库事件，结合动作窗口与位移滞回（如翼母 `WingedMotherGroundMotionTracker`）触发，并遵守取消时立刻停止规则；在联机或切局时随实体安全卸载。
  2. **Pure-.NET `winmm.dll` 兜底（T-172）**：当因裁剪接口无法运行时构造 Unity `AudioClip` 而需播放本地合规短音频时，采用独立混音器 + `waveOut` 环形缓冲，用互斥锁保护设备句柄并在暂停/打断/失焦时调用 `waveOutReset` 立即截断。
- **商店、词条与多语言接入**：
  - 城镇商人升级导演修复时，必须在写 `UpgradeLevels` 前通过 `ActivityAPI.GetActivityIdx(f, actRef)` 主动解析有效非负索引（失败回退 `-1`），绝不能置 `null`（`T-182`）。
  - 商人货架补货仅在离线模式下修改 L1/L4/L5/L6 进货表或活体货架；使用自定义 `AssetGuid` 的物品必须确保本地化覆盖（12 语键或中/英兜底）与图标资源（内置透明 PNG + 磁盘优先回退，见 `T-169`、`T-088`）在卸载时能无害回退或明确提示存档影响。
