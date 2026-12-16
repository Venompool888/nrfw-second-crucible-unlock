# 第四试炼外部配置与场景 Boss 扩展说明（`UserData/NRFWFourthTrial.json`）

Crucible Unlock 现支持通过外部配置文件 `<游戏目录>/UserData/NRFWFourthTrial.json` 自定义**第四试炼开局 Boss**（仅离线单机模式生效；公开线联机对局始终自动回退到经典单层背誓人路线，防止联机不同步）。

首次启动游戏并加载 `CrucibleUnlock.dll` 时，若该文件不存在，模组会自动按当前线的默认配置生成一份 `schema_version = 2` 模板（挖掘线 `enable_fourth_keepers = true` 时默认为 `preset = "winged_mother"` + `include_broken_vow = true`；若是未改动过的旧版 `schema_version = 1` 默认 `keepers` 模板，会自动一次性迁移至 `schema_version = 2` 的 `winged_mother`；任何已自定义文件或 `schema_version >= 2` 文件均不会被覆盖）。修改配置后，**无需重启游戏**，返回主菜单重新进入离线世界（触发 `InitializeContentSystem.OnInit`）即可自动热重载生效。

---

## 内置预设（`preset`）

| `preset` 值 | 含义 | 说明 |
|---|---|---|
| `keepers` | 守誓者三人议会 | `BossC` 场内守誓者 3 人组（仅公开线或含守誓者模块的构建可用；若不可用自动回退 `broken_vow`） |
| `broken_vow` | 经典背誓人 | 原版第四试炼单层背誓人直通 |
| `warrick` | 堕落战士沃里克 | 原生 BossRush 第 1 层 |
| `bloated_warrick` | 膨胀沃里克 / 堕落外壳 | 原生 BossRush 第 2 层 |
| `darak` | 达拉克 | 原生 BossRush 第 3 层 |
| `plagued_darak` | 瘟疫达拉克 | 原生 BossRush 第 4 层 |
| `riven_twins` | 裂生双子 | 原生 BossRush 第 5 层 |
| `echo_knight` | 回声骑士 | 原生 BossRush 第 6 层 |
| `winged_mother` | 飞翼母虫（挖掘线默认） | 优先读取飞翼母虫插件私有 NPC（`0xC000543137350001`），未装插件时回退原包 `npcSpiderBatBoss`（`1782536985815069009`） |
| `custom` | 完全自定义 | 读取 `custom_nugget_guid` 或 `members` 列表（1–4 名成员） |

---

## 配置字段说明

```json
{
  "schema_version": 2,
  "enabled": true,
  "preset": "winged_mother",
  "include_broken_vow": true,
  "encounter_id": "",
  "donor_floor_guid": 402881206395237272,
  "donor_nugget_guid": 1895530167724632230,
  "donor_spawner_npc_guid": 92273670,
  "donor_zone_guid": -874381071,
  "custom_nugget_guid": 0,
  "hud_mode": "auto",
  "force_is_boss": true,
  "defer_boss_traces_until_all_dead": true,
  "members": []
}
```

- `enabled`：设为 `false` 时恢复当前线默认路线。
- `include_broken_vow`：`true` = 打完开局 Boss 后继续进入背誓人再进奖励房；`false` = 击败开局 Boss 后直接进奖励房（`preset = "broken_vow"` 时不会重复打两次背誓人）。
- `hud_mode`：`"auto"`（1 人单血条，2–4 人多血条）、`"single"`、`"multi"`、`"native"`（保留宿主房原生血条）、`"suppress"`（隐藏底栏血条）。
- `force_is_boss`：为 `true` 时强制将自定义生成的成员标记为 Boss（关闭头顶小血条、禁用背刺/处决）。
- `defer_boss_traces_until_all_dead`：多成员同时在场时，延迟到最后一名成员死亡再掉落试炼痕迹。

### `members[]` 成员字段

`npc_guid` 与 `fallback_npc_guid` 同时支持 JSON 整数、十进制字符串、或 `"0x..."` 十六进制字符串（方便填写高 2 位为 `0xC000...` 的私有 `DynamicAssetDB` GUID）：

```json
{
  "schema_version": 1,
  "enabled": true,
  "preset": "custom",
  "include_broken_vow": true,
  "encounter_id": "winged-mother-crucible",
  "hud_mode": "single",
  "members": [
    {
      "npc_guid": "0xC000543137350001",
      "fallback_npc_guid": 1782536985815069009,
      "display_name_zh": "飞翼母虫",
      "display_name_en": "The Winged Mother",
      "health_multiplier": 1.0,
      "damage_multiplier": 1.0,
      "poise_damage_bonus": 0.0,
      "poise_defense_bonus": 0.0,
      "buildup_threshold_multiplier": 1.0
    }
  ]
}
```

也可用 `profile_key` 直接引用第三试炼恢复怪物（如 `"keeper_greatsword"`、`"keeper_sword_shield_left"` 等），最多 4 名成员。若省略 `x` / `y` / `z` / `facing`，模组会按人数自动排布在 `BossC` 场心并贴地对齐。

---

## 供外部插件接入的扩展接口：`CrucibleUnlock.FourthTrialBossApi`

其他 MelonLoader 插件（例如 `NRFWWingedMother`）可直接引用或反射调用 `CrucibleUnlock.FourthTrialBossApi`：

- `RegisterPreset(string presetName, Func<FourthTrialOpeningConfig> factory)`：注册专属预设名称（例如 `"winged_mother_official"`）。
- `IsCustomOpeningBossActive` / `ActivePreset` / `ActiveEncounterId` / `IsManagedBossEntity(ulong entityRaw)`：判断当前是否处于第四试炼自定义场景 Boss 战中，从而自动屏蔽独立热键召唤或启用专属 AI/阶段/音效机制。
- 生命周期事件：`EncounterPrepared`、`BossesSpawned`、`BattleEnteredPending`、`BattleCleared`、`EncounterReset`。
