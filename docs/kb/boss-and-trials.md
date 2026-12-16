# 敌人、Boss AI、多 Boss 协同与试炼体系专题

[← 知识库总索引](README.md) · [第三试炼档案](../../research/third-trial/README.md)

本页沉淀仓库在未放出敌人复原、多 Boss 协同遇敌、试炼房间推进与楼层防崩上的通用方案。

## 1. 试炼场（Crucible）结构与安全推进

| 试炼入口 | 公开线（`main`） | 挖掘线（`excavation`） | 核心共用防线 |
|---|---|---|---|
| 第 2 试炼 | 解锁进入 + 修好献祭盆/地面血路 + 8 关固定推进与奖励房（沃里克 → 膨胀沃里克 → 达拉克 → 瘟疫达拉克 → 检查点 → 裂魂双子 → 蛛马 → 背誓人 → 奖励房） | 同公开线基础 + 隐藏竞技场房 `infiniteDungeonArenaF1` 与隐藏回声扩展（T-050） | 不写存档；每帧开始恢复回声上限（T-115） |
| 第 3 试炼 | 7 个双怪战斗房（14 种敌人含 4 种未放出变体）+ 奖励房 | 同左，额外恢复 `inquisitor_bruiser` 红袍（T-180）与 `dead_tide_bruiser` 渔夫原体（T-181） | `research/enemy-restoration/bindings.json` 维护 `blocked_actions`（T-077/T-090）；重入清理视图（T-108/T-163/T-195） |
| 第 4 试炼 | 离线：守誓者三人议会 → 背誓人 → 奖励房；联机：经典单层（背誓人 → 奖励房） | 可通过 `UserData/NRFWFourthTrial.json`（`schema_version = 2`）与 `FourthTrialBossApi` 切换 `winged_mother`（默认）、`keepers`、`broken_vow`、6 种 BossRush 或 1–4 人自定义组合（T-185） | 禁用 `enable_fourth_keepers` 时必须回退经典单层；禁止联机修改 |
| 第 5 试炼 | — | 第 5 雕像开启原生 `BossHorde` 7 Boss 连战 + 奖励房（T-050） | 可重复挑战，不写存档 |

- **洗牌防崩与献祭门禁（T-042）**：先后在不同雕像献祭触发「Impossible shuffle」崩溃，必须在每次生成楼层前重修洗牌表；已有试炼进行中或站在区外献祭时拒绝献祭并触发原生提示。
- **未放出动作原型缺失兜底（T-077 / T-090）**：原版数据中部分敌人的法术动作引用了在构建 `22928553` 中被剥离的 `SpawnEntityEvents.entityToSpawn` 原型（如第三试炼第 2 房 `inquisitor_staff` 的 5 个动作）。直接触发会在 `ActionData.SpawnEntity` 引发每帧 NRE 看门狗闪退；必须在静态审计阶段识别并将危险动作加入 `bindings.json` 的 `blocked_actions` 屏蔽表。

## 2. 多 Boss 遭遇战通用拼装清单（T-089 / T-183 / T-185 / T-192）

还原「真双 Boss」或「多 Boss 议会」而不破坏原生结算、血条或试炼余烬掉落，需同时满足以下 6 项：

1. **场地接管与同房复用**：通过 `BossRoomEncounterPolicy` / `BossRoomEncounterRuntime` 接管 `infiniteDungeonBossC` 生成覆盖，在 `AfterAllAssociatedEnemiesDied` 时按流程保持战斗活跃（`KEEP_BATTLE_ALIVE`）并在第 1 层清空后复用同一竞技场进入第 2 层（如背誓人）或奖励房；局部生成失败须整组回滚。
2. **双阶段斜坡贴地生成**：多成员同时生成时必须对齐斜坡地形高度（如两阶段地面捕捉），防止成员浮空或卡进地底；如使用外部场景 Boss（如翼母 `EncounterOwnershipMode.ExternalScene`），Boss 死亡/过层/重置时必须立即清理全部召唤物与残留障碍（T-175）。
3. **推进与狂暴归属**：每个正式 Boss 成员需设 `IsMainBossProxy = true`（防单个倒下即提前开门）并在队友阵亡时按设计激活幸存狂暴；对试炼余烬掉落需在 `InfiniteDungeonDirector.GetAmountForEnemy` 抑制重复结算，确保一场只掉一份标准数量。
4. **多 Boss HUD 延迟挂载与防鬼影**：切换至 `MultipleHealthBarsForMultipleBossesStrategy` 时需延迟挂载，预加载 23 个 `NpcEntityData` 子类 `MethodTable`，并通过 `SetElementsCount` 裁剪多余血条防止幽灵空条残留，战斗结束切回单 Boss 策略。
5. **12 语标题与本地化**：多 Boss 标题与死亡通告须注入完整 12 语键，避免出现未翻译占位键。
6. **联机 / 离线差异路由**：公开线上凡未在联机侧做过确定性适配的多 Boss 遭遇，必须保持联机走原生或经典路线并显式清理离线注入痕迹。

## 3. 典型 Boss AI 与物理难题解法库

| 案例（来源工单） | 曾出现的问题 | 经验证的根因与解法 |
|---|---|---|
| **达拉克二阶段残肢**（T-183 / T-192 / T-194） | ① 变身后残肢原地停在 `deadLoop` 不动；② 给第 0 帧加上战斗碰撞体后飞出动画被阻断、残肢凭空闪现；③ 原地转向滑步 | ① 克隆 7 个私有资产补齐 9 招式零盲区 AI 与 21 条 3D 音效；② **生成前 296 帧保持原版 `ColliderType=None` 与 `darakMutantHeadCharCtrlData` 沿 `RmCurve` 飞出 `+6.9m`，落地 `[wake]` 后再延迟晋升战斗圆柱体碰撞体与 `CharacterControllerComponent.InitCachedValues`**（禁调 ICF 折叠的 `PhysicsFlagsComponent.set_Enabled`）；③ `MainCombatSpeed=0` + `AcceptanceDist=100m` + `RootMotionStretchMode.None` + 固定 `1.0` 平衡曲线实现 `380°/s` 原地无滑步转向 |
| **守誓者三人议会**（T-089 / T-186 / T-187） | ① 大剑抓投无法翻滚躲开；② 双人协同投盾接力时搭档倒下或落点不安全卡死 | ① 在 `1.1s` 抓投前摇期间每帧刷新 `PairedActionComponent.InstanceData.ShouldLockVictim`，让翻滚与走位可脱离锁定；② 新增 `BossRoomGround` 几何安全检与 `ContinueSoloGrab` 单人兜底收尾 |
| **飞翼母虫**（T-175） | ① 产卵/吸顶尖啸召唤未解禁；② 圣城误按热键刷怪破坏安全区；③ 寄生蝠击中播放人类主角尖叫 | ① 解除静音并共用 `CooldownChannel.A2` 冷却；② 裸键 `F7`/`Shift+F7` 强制焦点、对话与圣城安全区门控 + 纯 NavMesh 落点；③ 钩 `WwiseWeaponCompanion.OnWeaponStrikeConnected` 分流纯怪物音效 |
| **回声骑士闪现连招**（T-026 / T-146） | 闪现隐身期间被打断或死亡导致实体永久隐身/无敌；死灵随从误触发 | 区分敌对与死灵随从身份；按 `IntPtr` 记录渲染/AI/免伤原始状态，任何死亡、销毁、25 秒超时或切局立即 `RestoreOwned` |
| **背誓人补完**（T-027 / T-033） | 盾砸地面伤害区图案先淡出、伤害却还在持续 | 延长地面贴花计时并与多段砸地各自独立计时绑定，确保视觉区与伤害窗同生同灭 |
| **大剑/重锤敌人换体**（T-180 / T-181） | 复制体/代理骨骼导致材质错乱、被裁剪冻结成 T-Pose 或死后触发 `GibSystem` 崩溃 | 原地替换活跃 `SkinnedMeshRenderer`、`AlwaysAnimate` + 刷新 `MoonAnimator` 缓存、回退前先 `GibSystem.ResetAndClear()`；缺失时仅在单实例本地回退，绝不拉垮整套 `EnemyRestorationRuntime` |

> **建议**：所有新建 Boss / 敌人测试遵循「先离线测试 + PE 钩子签名/反回归守卫（例如 `DarakDualBossHookAudit` 明确拒绝生成期覆写碰撞体），再交维护者实机试玩」。
