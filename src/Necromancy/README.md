# NRFW Necromancy｜死灵法师

[English](../../docs/necromancy.md) · [快速安装](../../INSTALL-QUICK.zh-CN.md)

`NRFWNecromancy.dll` 是独立插件，不需要试炼核心。只支持 Steam 公测分支（`public`）Build 22928553；已验证的加载器为 MelonLoader 0.7.3。[GitHub Releases](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases) 上可下载的版本是 **0.26.4**（`v0.11.0`）；此页也标出 **0.27.1** 和 **0.27.2** 中尚未发布的改动。

## 获取符文与法典

- **普通死灵符文：**「起尸」默认召唤野人剑士，「复活」让尸体原来的敌人为你作战，「治疗随从」给随从回血。召唤需要 8 米内有尸体；三枚符文可镶在长杖、魔杖和治疗宝典上。离线把 `grant_character` 设为你要领书的角色名（不区分大小写），进世界后插件会尝试给该角色一册金色治疗宝典（如背包没有），并把三枚符文写进宝典槽位。从 **0.27.2** 起，`grant_character` 只把符文写进宝典槽位，不再发放散装副本。当前可下载的 **0.26.4** 仍会尝试预览发放缺少的散装符文，可能只弹拾取提示而不入包。每个角色只尝试一次，默认不发放。
- **Boss 召唤符文：**默认表有 21 枚，包括沃里克、步战和骑马回声骑士等，同样需要 8 米内有尸体。埃莉诺的附魔商店每种卖一枚，离线再次进入世界时可补货；插件不会直接发散装 Boss 符文。默认可镶在武器上（盾牌、提灯和火把除外），也可镶在治疗宝典和死灵法典上。
- **死灵法典：**白色副手装备，预装沃里克与步战回声骑士，另外留两个空槽。装了试炼核心后，离线打完第四试炼的背誓人，开原本出独特武器的大箱；每个角色可拿一次，取走才记录。只装死灵法师时，可用 `codex_auto_grant = true` 和 `boss_tome_character` 指定领取角色；无法注册法典时回退到镶有 Boss 符文的治疗宝典。第四试炼奖励箱路线尚未实机验证。

## 游玩前须知

启动游戏后先在主菜单等至少 8 秒再进世界。进得太早，这次启动的 Boss 自定义名称、法典弹反和宝典／法典镶嵌可能不生效；退出游戏再启动。

**推荐单机。** 首次游玩和卸载前请[备份存档](../../INSTALL-QUICK.zh-CN.md#卸载或回退)。埃莉诺未售出的自制 Boss 符文会写进世界档；卸载、回退到不兼容版本或停用对应符文后可能读档报错，是否会导致整档无法读取尚未验证。未加载插件时，自制法典可能丢失，已镶的自制符文可能变成空槽；不要用这样的状态覆盖唯一存档。

## 联机

联机安全模式 `coop_sync` 可用，但**尚未实机验证**。所有玩家必须使用**同一版本、同一配置**，包括 Boss 符文与表情反应 JSON。`auto` 默认在线启用（无法确认会话类型时也采用安全模式）；也可用 `on` 在单机体验限制。不要用 `off` 联机。

- **保留：**起尸、复活、治疗随从、Boss 召唤和镶嵌、专属 Boss 出场、外观、现存随从的防误伤、不自动回满血、传回距离倍数和换区后的导航重搜。Boss 符文按资产 ID 而非对象身份识别；专属 Boss 出场不只对本机召唤者生效。
- **改用固定规则：**启用卡住保护时，只看当前状态：随从在主人附近，或在传回距离内且没有跟随时，拦下卡住传送。不看计时、最近命中或分档 `stuck` 设置。
- **停用：**随从寿命、间距、助战传送、Boss 跟随兜底传送与闲置跟随、分档数值、已消失随从的伤害来源缓存、货架补货、旧金色法典转白、角色发放和第四试炼箱内法典。在线不把自制符文加入埃莉诺的进货表。
- **从 0.27.2 起（尚未发布）：**安全模式停用随从表情反应和 `minion_npc` 召唤目标替换。在线世界的地底升起自动只保留视觉和音效，不暂停 AI、不提供免伤，不受 `coop_sync` 设置影响。两项都不必手动设置。视觉错误达到上限时只停用随从视觉表现，不会一并停用模拟或编队逻辑。
- **旧版：**当前可下载的 0.26.4 在安全模式下不会停用表情反应，联机试用请设 `roar_enabled = false`。地底升起从尚未发布的 0.27.1 开始提供，该版仍需设 `minion_rise_pause_ai = false` 才能只保留表现。
- **仅离线：**随从沉地修正和深坑救援。

## 设置

启动一次游戏后退出，编辑 `UserData/MelonPreferences.cfg` 中已有的 `[NRFWNecromancy]` 区块，保存后重新启动。不要覆盖其他插件的区块。表中的「联机」指安全模式；「是」只说明代码没关掉该项，不代表已实机验证。

| 键名 | 默认值 | 范围或可选值 | 说明 | 联机 |
|---|---|---|---|---|
| `coop_sync` | `"auto"` | `auto` / `on` / `off` | 自动／总是／从不启用安全模式。 | 是 |
| `grant_character` | `""` | 角色名或留空 | 指定领取预镶三枚普通符文的治疗宝典的角色。 | 否 |
| `granted_characters` | `""` | 逗号分隔的角色名 | 普通宝典发放记录；删掉一项可重试。 | 否 |
| `boss_runes_enabled` | `true` | `true` / `false` | 注册自制 Boss 符文。 | 是 |
| `boss_runes_any_weapon` | `true` | `true` / `false` | 关闭时只允许长杖、魔杖和两种书镶 Boss 符文。 | 是 |
| `boss_runes_in_shop` | `true` | `true` / `false` | 给埃莉诺的进货表加 Boss 符文并补货。 | 否 |
| `text_language` | `"zh"` | `zh` / `en` | Boss 符文的显示语言。 | 是，仅显示 |
| `boss_entrance_enabled` | `true` | `true` / `false` | 播放已配置的 Boss 专属出场。 | 是 |
| `codex_in_fourth_trial_chest` | `true` | `true` / `false` | 在第四试炼奖励大箱加一本法典，每角色一次。 | 否 |
| `codex_auto_grant` | `false` | `true` / `false` | 允许进世界时直接发放法典。 | 否 |
| `boss_tome_character` | `""` | 角色名或留空 | 自动发放的目标；需要打开 `codex_auto_grant`。 | 否 |
| `granted_boss_runes` | `""` | 逗号分隔的 `角色名:@codex-chest`、`角色名:@codex` 或 `角色名:@tome` | 法典与 Boss 宝典领取记录；删掉一项可重试，旧的散装记录会忽略。 | 否 |
| `minion_lifetime_seconds` | `600` | 整数，≥0 秒 | 到期后随从消失；`0` 不限时。 | 否 |
| `minion_team` | `"players_noff"` | `players_noff` / `native` | 将玩家阵营随从放入无友伤阵营，或保留原阵营。 | 是 |
| `minion_spawned_allies` | `true` | `true` / `false` | 随从自己召出的子怪（背誓人的盾、海妖逐级分裂体、瘟疫自爆怪 4 只小虫）同步改为随从阵营与对应起尸/复活外观，计入全局 5 个新召唤上限（已有分裂/子怪溢出不删且不拦）；无论开关，缺导航组件的都会补上，找不到来源的直接移除，同时拦截并清理内联在 `UpdateCustomEvents`（667）与 `DestroyAllSpawnedMinions` 的无刷怪器空引用崩溃。 | 是 |
| `minion_teleport_distance_multiplier` | `3` | 正数，上限 50；≤0 保持原版 | 传回距离倍数；原版 20 米，默认 60 米。 | 是 |
| `minion_npc` | `"native"` | `native` / `warrick_boss` / `warrick_enemy` / `wildling` / 正整数 NPC 资产 GUID | 替换「起尸」召出的敌人，不影响「复活」或 Boss 符文。 | 否（0.27.2 起） |
| `minion_max_active` | `1` | 整数 `0`–`5` | 只在替换起尸目标时生效；`0` 用原版上限 5。 | 否（0.27.2 起） |
| `minion_follow_diagnostics` | `false` | `true` / `false` | 记录离主人较远时的随从移动和跟随状态（含下沉诊断行）。已存的设置保持原值。 | 是，仅日志 |
| `minion_sink_correction` | `true` | `true` / `false` | 抬回沉地随从；0.27.1 还提供深坑救援，见下文。 | 否，仅离线 |
| `minion_stuck_teleport_in_combat` | `false` | `true` / `false` | `true` 用原版卡住传送；`false` 开启卡住保护。 | 是，固定规则 |
| `minion_stuck_hold_max_seconds` | `10` | 整数，≥0 秒 | 近处半径外卡住保护的限时；`0` 表示未跟随时不限时，跟随时仍用 10 秒。 | 否 |
| `minion_stuck_hold_near_radius` | `10` | ≥0 米 | 主人周围的立体保护半径；`0` 关闭近距离保护。 | 是 |
| `minion_height_hold_max_dy` | `8` | ≥0 米 | 在水平传回距离内，允许拦截传送的最大高差；`0` 不限高差。 | 是 |
| `minion_height_teleport_in_range` | `false` | `true` / `false` | `true` 保留原版高差传送；`false` 在范围内拦截。 | 是 |
| `minion_spacing` | `true` | `true` / `false` | 让随从按体型分开站位；关闭时用原版阵型。 | 否 |
| `minion_assist_teleport` | `true` | `true` / `false` | 主人开战、身边没有随从时，拉一个随从来助战。 | 否 |
| `minion_assist_radius` | `6` | `2`–`30` 米 | 判定随从是否在主人身边的水平距离。 | 否 |
| `minion_assist_health_ratio` | `0.5` | `0`–`1` | 随从都在作战时，主人血量低于此比例才拉随从；`0` 不拉。 | 否 |
| `minion_assist_cooldown_seconds` | `6` | `1`–`120` 秒 | 同一主人两次助战传送的最短间隔。 | 否 |
| `boss_minion_follow_teleport_seconds` | `1.5` | `0`–`10` 秒 | Boss 随从跟随时原地卡多久才触发兜底传送；`0` 关闭。 | 否 |
| `boss_minion_idle_follow_seconds` | `3` | `0`–`30` 秒 | Boss 随从闲置多久才丢掉目标并走回主人身边；出招时等待加倍，`0` 关闭。 | 否 |
| `boss_minion_nav_dynamic_search` | `true` | `true` / `false` | Boss 符文随从换区后重新搜寻导航网格。 | 是 |
| `minion_nav_dynamic_search` | `true` | `true` / `false` | 其他随从换区后重新搜寻导航网格。 | 是 |
| `minion_profile_boss` | `"stuck=offfollow"` | 见下文 | Boss 档跟随配置。 | 数值和 `stuck` 不生效 |
| `minion_profile_giant` | `"stuck=offfollow"` | 见下文 | 巨型档跟随配置。 | 数值和 `stuck` 不生效 |
| `minion_profile_elite` | `"stuck=offfollow"` | 见下文 | 精英档跟随配置。 | 数值和 `stuck` 不生效 |
| `minion_profile_normal` | `"stuck=offfollow"` | 见下文 | 普通档跟随配置。 | 数值和 `stuck` 不生效 |
| `minion_profile_overrides` | `""` | `GUID:键=值,键=值;GUID:键=值` | 按 NPC 资产 GUID 整条替换分档配置。 | 数值和 `stuck` 不生效 |
| `roar_enabled` | `true` | `true` / `false` | 让随从响应匹配的表情（默认包含沃里克响应「凶残之力」、背誓人响应「敬礼」放下/重装小盾等）。 | 0.27.2 起安全模式停用；旧版需手动关闭 |
| `roar_gesture` | `"2126111680215882670"` | 十进制表情资产 GUID 字符串 | 只用于生成默认反应表。 | 同 `roar_enabled` |
| `roar_action` | `"4386907888524794362"` | 十进制动作资产 GUID 字符串 | 只用于生成默认反应表。 | 同 `roar_enabled` |
| `minion_rise_enabled` | `true` | `true` / `false` | 开启地底升起；已有专属出场的 Boss 不重复播放。仅开发版。 | 是，0.27.2 起仅视觉和音效 |
| `minion_rise_duration_seconds` | `1.2` | `0.3`–`4.0` 秒 | 地底升起时长。仅开发版。 | 是 |
| `minion_rise_pause_ai` | `true` | `true` / `false` | 升起期间暂停 AI 并免伤。仅开发版。 | 0.27.2 起仅离线；0.27.1 联机需手动关闭 |
| `minion_rise_vfx` | `"ghost"` | `ghost` / `original` / `off` | 幽蓝紫效果／原版试炼红黑效果／关闭地面特效和声音。仅开发版。 | 是，仅表现 |

**跟随配置：**用逗号分隔 `键=值`。`stuck` 可选 `offfollow`（默认保护规则）、`never`（跟随中的随从也按未跟随规则保护）、`vanilla`（原版）。`teleport`、`follow_start`、`follow_stop`、`formation_radius`、`enemy_search_radius`、`avoid_radius`、`spacing` 用米；`follow_speed`、`avoid_speed` 用倍数。数值必须非负且在游戏定点数范围内；未填的项不覆盖。NPC 覆盖示例：`"123:teleport=50,stuck=vanilla;456:follow_start=6"`（GUID 为占位值）。安全模式下覆盖不改跟随数值；在 0.27.2 之前，仍可影响安全模式下反应表的 `profile:` 匹配。

**深坑救援（仅开发版）：**`minion_sink_correction` 开启且离线时，如果随从站在主人下方至少 8 米的地面上，与主人水平距离不超过 20 米，且能找到主人脚下的地面，就把它拉回主人所在楼层。等待升起或正在升起时跳过。深坑救援尚未实机验证。

## 进阶文件

- `UserData/NRFWNecromancyBossRunes.json` 是完整的 Boss 符文表，首次运行会生成。未改过的表含 21 枚；每种默认最多一只，可配置 `max_active`（`1`–`5`）。改完重启。**不要更改或复用已经进入存档的符文 `slot`**。全套 21 枚 Boss 符文与死灵法典的 `512×512` 图标已内嵌在 `NRFWNecromancy.dll` 中，无需再解压图标包；如在 `UserData/NRFWNecromancyBossRunes/` 放入同名 PNG，会优先加载磁盘文件以供自定义替换。
- `UserData/NRFWNecromancyReactions.json` 是表情反应表。已有文件时 `roar_gesture` 和 `roar_action` 不会覆盖它；先备份再移开文件，可按当前设置重新生成。非空的已有配置会在内存中自动补齐缺失的内置默认规则（例如背誓人「敬礼」放盾/装盾），除非写成 `"rules": []` 或手动覆盖同 NPC 与表情。
- `UserData/NRFWNecromancyLook.cfg` 调整随从外观：`look = ghost`（默认）或 `stock`，`blood = off`（默认）或 `on`，`vfx = on`（默认）或 `off`，`refresh_seconds = 5`（默认，`0` 关闭定时重写）。
