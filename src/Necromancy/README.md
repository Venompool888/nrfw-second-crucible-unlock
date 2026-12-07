# NRFW Necromancy（死灵起尸恢复）

独立 MelonLoader 插件 `NRFWNecromancy.dll`，不依赖 CrucibleUnlock。目标公测 Steam Build 22928553。工单：T-001。

## 做什么

1. **补系统**：后缀挂 `SystemSetup.CreateSystems`。实机确认原版生成的 105 个系统里没有 `CorpseMarkerSystem` 和 `RaisedMinionSystem`，插件把它们追加到根数组；会话前几帧再检查 `IsEnabledInHierarchy`，关着就 `Enable`。
2. **宝典可镶死灵符文**：后缀挂 `RunesAPI.Weapon.IsRuneCompatible` 的两个重载，只放行「治疗宝典（或无类别武器）+ 三枚原版死灵符文或已注册的 Boss 符文」，其他组合保持原判定。
3. **按角色发放（每个角色一次）**：`grant_character` 填的角色读档约 5 秒后，背包里没有治疗宝典就新建一本金色宝典，再把三枚符文直接写进它的符文槽 1–3（运行时先核对原生布局，不符就不写），然后请求 `ArmamentReload`；背包里没有散装符文时各补发 1 枚。发过的角色名记进 `granted_characters`。
4. **随从着色**：从 `RaisedMinionSystem.GetMinionFormationSlot` 记下随从实体，在主线程给它的 `EntityView` 补挂原版的 `RaisedMinionVisualEffect`（敌人模型上原本没有这个组件）。
5. **随从不误伤**：原生伤害入口按 `RaisedMinionComponent.Owner` 识别玩家召出的随从，拦截玩家↔随从和随从↔随从的伤害。范围技逐目标判断，投射物通过 `InstigatorRef` 追溯发射者并跳过受保护目标。玩家↔玩家以及与敌人的伤害交给原版结算。日志 `minion damage BLOCKED` 区分伤害拦截和投射物碰撞拦截。
6. **随从不自动回满、可选时限**：前缀挂 `HealthSystem.UpdateEnemyHealthRegen`，对随从跳过敌人脱战回血。原版数据没有随从时限；`minion_lifetime_seconds` 到时用 `DamageAPI.Kill` 结束随从，`CorpseMarkerSystem.OnNpcDied` 对到期随从不留尸体。
7. **传回距离**：`RaiseMinionActionData.MaxDistanceBeforeTeleport`（原版 20 米）乘 `minion_teleport_distance_multiplier`；后缀挂 `Frame.FrameEvents.RaisedMinionTeleported` 记每次随从传送（`minion TELEPORTED … moved=… m`）。
8. **诊断日志**：受击来源从原生 `EventDamageResolved` 内存读 `PayloadProxyGroup` 代理槽（互操作的托管副本截断了定长缓冲，`Main` 等读出来无效）；写入 `UserData/NRFWNecromancy.log` 和 MelonLoader 日志的 `[necromancy]` 行。

| 物品 | AssetGuid | 动作 | 要点 |
|---|---|---|---|
| raiseMinion | 2160606268309502004 | 22455697660660456 | 固定召出 npcRisenWildlingSwordA（2598229157892424643） |
| revive | 565977864064423183 | 943531419627853566 | `UseCorpseNpcType=true`，起来的是尸体原本的敌人 |
| healMinions | 4408421902141782894 | 2754443711296488034 | 随从各回复 50 点 |
| 治疗宝典 tomeOfHealing（副手） | 3937520191132810478 | 2452854199486692768（正式「治疗」符文动作） | 无正常获取途径 |

三枚符文都是长杖／魔杖符文（CompatibleClasses `[25, 24]`），`ThomasApproved=true`，都不在 `StrippedAssetGuidsSet` 中，运行时符文表序号 117／22／243。起尸：100 专注，搜尸半径 8，尸体 300 秒内有效，最多 5 名随从，随从生命/伤害按普通 0.5、精英/巨型 0.25、Boss 0.1 缩放，随从命中给玩家回 2 专注。治疗随从另耗 50 专注。

## 配置

`UserData/MelonPreferences.cfg`：

```
[NRFWNecromancy]
grant_character = "你的角色名"
granted_characters = ""
minion_lifetime_seconds = 600
minion_teleport_distance_multiplier = 3
minion_stuck_teleport_in_combat = false
minion_profile_boss = "stuck=offfollow"
minion_profile_giant = "stuck=offfollow"
minion_profile_elite = "stuck=offfollow"
minion_profile_normal = "stuck=offfollow"
minion_profile_overrides = ""
```

- `grant_character` 默认为空，即不发放；填上角色名（不区分大小写）才会给这个角色发。
- 想给已发过的角色再发一次，从 `granted_characters` 里删掉它的名字。
- `minion_lifetime_seconds` 填 0 表示随从一直存在，直到被打死。
- `minion_teleport_distance_multiplier`：没单独设 `teleport` 时，传回距离按原版 20 米乘此倍数（默认 3 = 60 米，1 = 原版）。
- `minion_npc`（T-010）：raiseMinion 召出谁。默认 `native`（原版野人剑士）。也可填 `warrick_boss`（变异者沃里克）、`warrick_enemy`（巨型档）、`wildling`（原版野人剑士）或 NpcData GUID；已有配置不会自动重置。目标解析不到 NpcData 时保持原版。revive 和 Boss 符文不受此项影响。
- `minion_max_active`（T-010）：换了召唤目标时 raiseMinion 同时在场上限，默认 1，0 = 原版 5，不会超过原版。沃里克按 Boss 档缩放（生命、伤害 ×0.1）。

### 随从幽魂外观（T-017）

- `UserData/NRFWNecromancyLook.cfg` 首次运行时生成，存盘后约 1 秒生效。每行 `key = value`，`#` 后是注释，键不区分大小写。
- `look`：默认 `ghost`（克制的暗灰苍白尸身，保留盔甲贴图细节），`stock` 退回原版着色。`blood`：默认 `off`（随从不再新增积血），`on` 保留原版积血。`vfx`：默认 `on`（挂骨骼死灵黑绿烟雾、零星幽绿鬼火与微尘，复活尸体改用暗青灰区分），`off` 仅保留材质。`refresh_seconds`：隔多久重写外观，默认 5 秒，0 关闭定时重写。
- 用 `raise.`、`revive.`、`boss.` 分别配置起尸、复活、Boss 随从。材质键包括 `tint`、`overlay`、`effect_color`、`emissive`、`effect_amount`、`effect_local_y`、`effect_rim_power`、`effect_opacity`、`effect_mask_local_y`、`effect_mask_uv`、`effect_mask_uv2`、`dithered_alpha`；粒子键包括 `smoke_color`、`smoke_rate`、`smoke_scale`、`wisp_color`、`wisp_rate`、`wisp_scale`、`dust_color`、`dust_rate`。全部可填 `none` 关闭。

### 表情反应（T-014，取代 T-012 的写死规则）

- 反应表在 `UserData/NRFWNecromancyReactions.json`。文件不存在时插件按 `roar_gesture`／`roar_action` 写出默认表，里面只有一条 T-012 的规则：你的沃里克（Boss 版、巨型版）在你做「凶残之力」时放延迟范围攻击，每只随从冷却 3 秒。改完存盘，下次进游戏或读档时生效（会话开始时检查文件修改时间）。
- 每条规则：`who`（NPC 资产 GUID／`profile:名字`／`tier:boss|giant|elite|normal`／`*`，可写一组）、`gesture`（表情 GUID）、`action`（动作 GUID，一个或一组，最多 16 个）、`pick`（`first`／`random`／`cycle`）、`cooldown`（秒，0–600，默认 3）、`mode`（目前只有 `force`）、`name`（日志用）。GUID 建议写成带引号的字符串。
- 匹配：发表情时，你召出的每只随从各自取最具体的一条规则（NPC GUID ＞ profile ＞ 档位 ＞ `*`，同级取文件里靠前的），各放各的招；没有规则的随从不受影响。冷却按随从计。`random` 用（随从, 模拟时间）的哈希选，不动游戏的随机数。
- `profile:名字` 匹配 T-013 给随从选中的配置名：`boss`／`giant`／`elite`／`normal`（按档位）、`default`（取不到 NPC 数据时）或 `npc:<NPC GUID>`（`minion_profile_overrides` 里单独配的）。随从出生后几帧内才选好配置，这之前 `profile:` 规则不匹配。
- 写错的规则被跳过，日志 `reactions rule REJECTED rule #n: 原因`；整个文件读不了（JSON 坏、没有 `rules`、`version` 不是 1）时日志 `reactions file INVALID`，并退回内置的沃里克规则。`mode: prefer`（让 AI 自己选招时加权）还没做，写了会被拒。
- `minion_spawned_allies`（T-161 / T-139，默认 `true`）：随从自己召出的子怪（背誓人拆盾小怪、海妖逐级分裂体、瘟疫自爆怪 4 只小虫）加入随从所在队伍并继承起尸/复活外观（Boss 符文/起尸为绿、尸体复活为蓝），同时计入全局 5 个新召唤上限（已有分裂/子怪溢出不删且不拦）；无论开关，缺 `UseNavDataComponent` 时都会从召唤者复制，找不到导航来源则安全移除；并拦截内联在 `ActionData.UpdateCustomEvents`（667）与 `DestroyAllSpawnedMinions` 的无刷怪器空引用崩溃。
- `roar_enabled`：总开关，默认 `true`。`roar_gesture`／`roar_action` 现在只在生成默认表时用；非空已有反应表在内存中会自动补齐缺失的内置规则（如背誓人「敬礼」放盾/装盾），除非配置为 `"rules": []` 或手动覆盖同 NPC 与表情。删掉 JSON 文件即可按新值重新生成。
- 日志：每次做表情 `gesture GUID=… matched=yes|no`（前 60 次）；放招 `reaction minion entity=… npc=名字/档位 rule=#n(name) action GUID=… layer=1 -> 结果 executingNow=…`；+0.5 s／+1.5 s `reaction trace … executing=…`；没人放招时 `reaction gesture matched but no minion commanded: … [每只随从的原因]`；动作 GUID 不是 ActionData 时 `reaction action not resolved: GUID (asset type …)`。
- 已知 GUID：表情凶残之力 bestialPower `2126111680215882670`、fisticuffs `1770795828947168763`、敬礼 salute `1098964258206622719`（背誓人做此表情放下小盾怪物，小盾存活时再次做此表情装回盾）；沃里克的动作：延迟范围攻击 `4386907888524794362`、下劈短震波 `1578638975510328898`、跳劈（快）`2630019745959013014`。插剑震波内／中／外圈（`3660829114871757151` 等）是招式生成的震波实体，不是动作。其他敌人的动作 GUID 要靠离线读包（T-014 第二阶段的本地对照表）。

- `minion_profile_boss` / `giant` / `elite` / `normal` 分别用于 Boss、巨型、精英和普通随从；NPC 数据暂时取不到时，重试后用普通档。
- `minion_profile_overrides` 按十进制 NPC 资产 GUID 整条替换分档配置，例如 `"123:teleport=50,stuck=never;456:follow_start=6"`。
- `teleport`、`follow_start`、`follow_stop`、`formation_radius`、`enemy_search_radius`、`avoid_radius` 的单位是米；`follow_speed` 和 `avoid_speed` 是速度倍数。没填的数值保持召唤时的值。
- `stuck=offfollow`（默认）沿用 0.16.1 的卡住拦截规则：离主人 10 米内一律不传，范围内跟随中最多拦 10 秒、未跟随时最近 5 秒打中过敌人可续拦；`never` 让跟随中的随从也按未跟随的规则拦；`vanilla` 不拦这名随从的卡住传送。没写 `stuck=` 的分档或覆盖按 `offfollow` 处理。高度与远距离拦截不分档，仍由全局配置控制。`minion_stuck_teleport_in_combat=true` 强制所有随从使用原版卡住逻辑。

### Boss 召唤符文（T-015）

- `UserData/NRFWNecromancyBossRunes.json` 首次运行时生成，默认沃里克和步战回声骑士各一枚。仍需 8 米内有尸体；各自独立计数，默认每种最多 1 只，可同时在场。沿用原版起尸专注消耗和 Boss 倍率，可镶长杖、魔杖、治疗宝典。
- JSON 是数组，支持注释和尾逗号。每条设唯一 `key`（小写字母、数字、下划线）、唯一 `slot`（整数 0–255）、`npc`（正数 NpcData GUID，建议用字符串）；可配 `enabled`（默认 `true`）、`max_active`（1–5，默认 1）、`icon` 和 `name_zh`／`name_en`／`desc_zh`／`desc_en`。非法条目跳过并记日志；整文件读不出则用默认表。改完重启游戏。
- `slot` 决定存档 GUID，发放后不要改或复用。基数 `0x0000543031350000 + slot × 0x10`；物品 `I` 和动作 `A` 分别加 1、2，再置 `0xC000000000000000`，内部 ItemData 键加 3，再置 `0x8000000000000000`。`key` 用于发放记录。
- `boss_runes_enabled` 默认 `true`；`text_language` 为 `zh`（默认）或 `en`。**Boss 符文不再直接发进背包**（T-025 第 2 轮）：到埃莉诺那里买，见下面「附魔商店、任意武器与宝典／法典」。旧的散装发放调用的是只弹拾取提示、不把物品放进背包的接口，所以每次进游戏都提示获得一批符文而背包里没有。`granted_boss_runes` 现在只记 `角色名:@codex-chest`（第四试炼箱子，T-030）、`角色名:@codex`／`角色名:@tome`；旧版本记下的 `角色名:符文key` 留着无害，不再读取。
- 图标已内置在 `NRFWNecromancy.dll` 中（全部 21 枚 Boss 符文与死灵法典，**512×512 RGBA 透明底 PNG**）；若同时在 `UserData/NRFWNecromancyBossRunes/` 放入同名 PNG（`icon` 只填文件名，例如 `warrick.png`），仍会优先读取磁盘文件以便自定义覆盖。留空或无法解码时回退原版图标。
- **退役但保留物品**：保留插件及原规则（含自定义 slot），设 `boss_runes_enabled=false`。这只停新增货架、补货、赠予和宝箱投放；旧符文及法典仍以原 GUID 登记。读档前检查 `registration=compatibility-only`，并确认 `boss-runes READ` 对应条目已就绪。只关闭单条规则也保留其定义，不要删行或重新分配 slot。
- **彻底卸载不等于兼容模式**：先退出并备份角色、世界及规则。要保留私有物品，就继续使用兼容模式，或恢复从未含这些物品的备份。要迁移到原版，只在备份副本上清空已镶符文、散装符文、法典、箱子及商店库存，复核所有相关角色和世界后再卸载。仅取下符文并不能保留它。无插件读档遇未知物品会跳过，未知槽符文变空；此时不要覆盖原档。没有经过验证的自动无损转换。

### 死灵法典副手（T-023）

- **独立副手装备**：从治疗宝典克隆独立的 `WeaponStaticData`、5 张 `InstanceDataStorage` 查表记录及不带 0 号「治疗」格的 `RuntimeArmament`；发件时为白色（`White`，0.22.0-t025.4 起；之前是金色）、等级 1、0/1 宝石槽、1/4 附魔，2/3 号槽预装沃里克与回声骑士召唤符文，1/4 号槽留空。
- **自定义图标与标题**：读取 `UserData/NRFWNecromancyBossRunes/necromancy_codex.png`（`512×512` 透明底 PNG），并深度克隆 `HeroItemDataAsset.ItemNameMsg` 覆盖标题为「死灵法典 / Necromancy Codex」，避免与治疗宝典共用 `LocalizedMessage` 资产。
- **视图与弹反动作修复**：通过 `ViewsLookup` 映射音频与 `tomeOfHealingView.prefab`，并在 `ParryActionView.OnStartView` 补全原本丢失 `FieldID=0` DataLink 的 `MoonReference<MoonAnimator>` 解析，恢复右手持书挥击弹反动画。
- **获取方式**（T-030，`0.25.0` 起）：打败第四试炼的背誓人后进奖励房，那只特殊大箱（出独特武器的那只）里多一本白色死灵法典，已镶好沃里克和回声骑士符文。每个角色只出一次：法典从箱子里拿走后，`granted_boss_runes` 记 `角色:@codex-chest`；开了箱但没拿就离开不记，下次通关还会出。只认 CrucibleUnlock 的第四试炼私有路线，第二试炼的奖励房不出；箱子原来的战利品照出。开关 `codex_in_fourth_trial_chest`（默认开）。日志看 `boss-runes CODEX chest:`。
- **旧的自动发放**：`codex_auto_grant`（默认关）打开后，才会像以前那样进世界时给 `boss_tome_character` 指定的角色直接发 1 本（记 `角色:@codex`，没有法典时退回治疗宝典记 `@tome`）。已经在背包里的法典不受影响。卸载插件后存档中该自制物品无法解析，请保留备份。

### 附魔商店、任意武器与宝典／法典（T-025）

- `boss_runes_any_weapon` 默认 `true`：Boss 符文的 `CompatibleClasses` 换成全部真武器类别（`WeaponClass` 1–37，去掉 19 徒手、26 火把、28 空号），RuneData 和 HeroRuneData 两份都改。埃莉诺的符文界面直接读这份列表，所以她会列出所有武器。盾牌、提灯都是 `Class=None`，不在列表里。关掉则同原版起尸符文，只能镶长杖／魔杖（宝典和法典不受这个开关影响，见下一条）。
- **治疗宝典和死灵法典**：在埃莉诺的符文界面里选中这两样时，背包里的 Boss 符文和三枚起尸符文都会出现在可镶列表里。原版界面有两道卡：金色品质的武器一律当「独特武器」锁住整个界面（T-001 发的治疗宝典是金色；法典从 0.22.0-t025.4 起是白色，不走这道卡）；符文列表按武器实例的类别筛，这两样类别为空，一枚都不显示。插件只对这两样物品放开这两道卡；模拟层的镶嵌命令本来就只看槽位（已解锁、空着、非固定、同一符文不重复）。盾牌不受影响。放开金色锁后，这两样上的符文在她那里也能提取和销毁。
- `boss_runes_in_shop` 默认 `true`：埃莉诺每种 Boss 符文卖 1 枚，白色品质，价格沿用起尸符文的物品基值。两条路同时走：① 进货表（等级 1、4、5、6；2、3 继承 1）加行，每日进货时带上；② 进入世界约 5 秒后，直接给她**已有的货架**补上缺的符文（包装就绪的才补）。买走的符文下次进入世界会再补 1 枚。进货表写在共享的静态资源上，每次进入世界先删掉旧会话加的行再重加。
- **生效时机**：进入世界后马上就能买（日志 `boss-runes eleanor L<n> shelf=… had=… added=…`）。她从没进过货的等级没有货架，等原版首次进货时由进货表带上。
- **存档风险**：没卖掉的库存会存进世界档。某枚 Boss 符文还在她店里时，保留其兼容登记，不要删除规则或直接卸载插件：读档时商店库存遇到未注册的物品会抛异常，是否整档读不出未验证。先备份世界档。
- **法典是白板**（0.22.0-t025.4 起，维护者要求）：新发的死灵法典和 Boss 宝典用白色品质。存档里旧版本发的金色法典，进入世界约 5 秒后用游戏自带的 `EnchantmentsAPI.TryChangeItemRarity` 改成白色（它写 `ItemComponent.Rarity` 并按新品质重掷附魔，不动符文槽），日志 `boss-runes CODEX plain: entity=… rarity 3 -> 0 changed=True`。每次进入世界只处理背包里找到的第一本。金色锁的放行补丁保留，给金色治疗宝典和没改成功的法典兜底。
- **界面排序表**（0.22.0-t025.4 起）：商店、背包和图鉴的排序都调 `InventoryHelper.GetItemTypeOrderNumber`，它查一张启动时按原版物品清单建好的表，表里没有的物品直接抛 `KeyNotFoundException`。0.22.0-t025.3 把 Boss 符文放上埃莉诺货架后，她的购买页整页不显示就是这个原因。现在每枚注册好的 Boss 符文按原版起尸符文的序号、法典按治疗宝典的序号补进这张表（日志 `boss-runes item order: added=…`）。**货架上的 Boss 符文已经存进世界档**，所以换成不含本单的插件版本（包括 `main` 和其他工单的测试版）时，她的购买页会一直是空的。- **符文名称与提示框标题**（0.22.0-t025.5 起）：21 枚 Boss 符文的中文名称和描述改为维护者定稿的版本，描述是「形容 + 换行 + 作用」两行。物品提示框读包装的 `ItemNameMsg`，原版起尸符文没有这条，克隆出的符文标题曾显示 `RAISEMINION(CLONE)`；现在每枚符文从治疗宝典克隆一条自己的名称消息（日志 `boss-runes NAME-MSG set on …`）。
- T-029 从原版起尸与复生共用的 `castWall` 恢复玩家左手抬手。在英雄动画层识别实际施放的起尸与普通 Boss 召唤动作，原生未起播时补上同一片段。试玩可用 `raise castWall NATIVE` 与 `START` 对照播放路径。步战回声骑士使用 T-018 演出。
- **后装钩子只在主菜单装**（0.22.0-t025.3 起）：Boss 名字、法典招架和符文界面这 5 个钩子，在游戏首帧后约 8 秒、还没进任何世界时一次装好（日志 `late hooks installing at main menu`）。装原生钩子会短暂冻结其他线程；0.22.0-t025.2 在进世界约 1 秒时装，模拟线程正停在 CrucibleUnlock 的 `StatsComponent.GetStat` 跳板里，被挪回 `GetStat+5` 后执行到半截指令，游戏以 `0xc000001d` 退出（两次必现）。如果启动后 8 秒内就进了世界，这次运行不装（日志 `late hooks SKIPPED`），名字、招架和宝典／法典镶嵌都不生效，重开游戏即可。

### Boss 召唤出场（T-018）

- `boss_entrance_enabled` 默认 `true`；关闭只跳过出场，不影响召唤。单条符文可用 `entrance.enabled: false` 关闭。没写 `entrance` 时仅回声骑士有默认出场：玩家动作在 2 秒截断；随从召出当帧直接从下砸动作时间轴 2.2 秒处开始（已在高空，不经过地下那段），落地后接 Taunt Short。
- 在 Boss 符文表的 `entrance` 里填 `minion_actions`（按顺序执行的 1–4 个动作 GUID）。`player_action` 省略或填 0 时不播放玩家动作；`player_action_seconds` 为 0.1–10 秒（默认 2）。GUID 建议用十进制字符串。
- `minion_delay_seconds` 是首招前奏到重放的等待时间，`minion_start_seconds` 是首招正式播放的时间轴起点；两者均为 0–10 秒，默认 0。延迟为 0 时跳过前奏，直接从指定起点播放。
- `invincible`、`pause_ai` 默认 `true`，只在出场期间生效；该随从也不会响应表情。配置无效或动作资产找不到时仍正常召出。修改后重启游戏。
- `pause_ai` 关的是 Boss 控制器实体上的 AI（随从 `PawnComponent.ControllerRef` 指向的实体，找不到再用随从本体；T-028，0.22.1 起才真正生效）。日志 `entrance guards ... aiPaused=True ai=pawn.controller=<id>` 表示已暂停；查不到时写明原因。

### 联机同步安全模式（T-032，`0.26.0` 起，未实机试玩）

游戏联机时每端各跑一份模拟并互相比对校验和，插件写进模拟的东西各端必须在同一帧完全一样。安全模式下插件只做「只看帧内数据、资产和配置」的写入。**双方都要装同一版本，下面的配置也要一样。**

- `coop_sync`：`auto`（默认）在线会话才进安全模式，离线世界行为不变；`on` 始终进安全模式，可以先单机试；`off` 始终按原逻辑。
- 安全模式下照常工作：起尸、复活、治疗随从、Boss 符文召唤、任意武器镶嵌、防误伤、随从不回血、传回距离倍数、`minion_npc`、Boss 随从换区重绑导航、表情反应（任何玩家做表情，他的随从都会反应）、出场演出（任何召唤者）、随从外观。
- 安全模式下换成固定规则：拦传送只看当前帧——离主人 `minion_stuck_hold_near_radius` 米内一律拦；在传回范围内且没在跟随时拦。没有 10 秒上限，也不看「最近打中过敌人」。表情反应的 `pick: cycle` 按 `random` 处理，`profile:` 规则按 NPC 现算。
- 安全模式下关掉：随从时限、间距环、助战传送、Boss 随从兜底传送和闲置跟随、分档配置里的数值和 `stuck=` 模式、进世界时给附魔师货架补货、旧金色法典改白、法典／宝典／符文发放、第四试炼宝箱出法典。在线会话里附魔师的进货表也不加 Boss 符文（没卖掉的库存会随世界存档上传）。每项第一次跳过时写一行 `coop-sync SKIP <功能>`。
- 两端必须相同：插件版本、`coop_sync`、`minion_team`、`minion_teleport_distance_multiplier`、`minion_npc`、`minion_max_active`、`minion_stuck_teleport_in_combat`、`minion_height_teleport_in_range`、`minion_stuck_hold_near_radius`、`minion_height_hold_max_dy`、`boss_runes_enabled`、`boss_runes_any_weapon`、`boss_runes_in_shop`、`boss_entrance_enabled`、`boss_minion_nav_dynamic_search`、`roar_enabled`，以及 `NRFWNecromancyBossRunes.json`、`NRFWNecromancyReactions.json`。其他改模拟的插件也要相同。外观配置 `NRFWNecromancyLook.cfg`、文字语言、图标可以不同。
- 日志怎么比：
  - `coop-sync session offline=<bool> ... safe=<bool> ... version=...`：每个会话一行，两人都应是 `safe=True`、版本相同。
  - `coop-sync config settings=<十六进制> runes=<十六进制>(n) reactions=<十六进制>(n)`：三个值两人必须相同，哪个不同就是哪份配置不一样。
  - `coop-sync FP frame=<帧号> minions=<n> hash=<十六进制> heroes=<n> heroHash=<十六进制>`：每 300 个确认帧一行（有随从时）。两人日志里相同帧号的 `hash` 相同，说明随从状态一致；第一处不同的帧号就是分叉点。`heroHash` 不同而 `hash` 相同，说明分叉不在随从身上。
  - `coop-sync DESYNC counter a -> b`：游戏自己的失步计数变了。
  - `coop-sync assets frame=... dynamicResolved=n sameObject=m runeTable=k`：Boss 符文资产在当前帧里能不能解析；后加入的一端 `sameObject` 可能小于 `dynamicResolved`，属于预期。
- 已知没解决：出场演出进行中（约 7 秒）有人加入；表情反应冷却窗口内有人加入；服务器如果自己也跑模拟，双方都装也无法同步。详见工单 T-032。

## 构建与离线核验

```powershell
./.dotnet/dotnet.exe build src/Necromancy/Necromancy.csproj -c Release
./.dotnet/dotnet.exe run --project tools/NecromancyHookAudit -c Release -- vendor/generated src/Necromancy/bin/Release/NRFWNecromancy.dll
./.dotnet/dotnet.exe run --project tests/NecromancyReactionTests -c Release
./.dotnet/dotnet.exe run --project tests/NecromancyBossRuneTests -c Release
```

审计只读 PE 元数据：核对全部 hook 签名唯一存在、调用的接口签名、类型继承，并测试纯逻辑（符文放行、布局校验、按角色发放、敌我规则、时限换算、传回距离倍数）。`NecromancyReactionTests` 不需要游戏文件，测反应表的读取、匹配优先级、冷却、选招和必须被拒的写法。

## 限制

- 三枚符文没有本地化名字，界面可能显示为空名或内部名；宝典图标可能是占位图。
- 联机：双方都装同一版本、同样配置时走上面的安全模式（`0.26.0` 起，未实机试玩）；只有一方装，或两边版本、配置不同，会失步。
- 跨区域传送时如果游戏重建了随从实体，时限会重新计时（待实机日志确认）。
- 原版 GUID 的已发物品属于存档内容，卸载插件不会删除；自制 Boss 符文例外（见上面的卸载风险）。
- `boss_tome_character`（0.18.1）：给该角色一次性发一本新的金色治疗宝典，所有就绪的 Boss 符文直接写进宝典符文槽；记录为 `granted_boss_runes` 里的 `角色:@tome`。同一角色的散装 Boss 符文若已镶在宝典上则不再另发。
