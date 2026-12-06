# NRFW Necromancy | Player guide

[简体中文](../src/Necromancy/README.md) · [Quick install](../INSTALL-QUICK.md)

`NRFWNecromancy.dll` is a standalone plugin and does not need the Crucible core. Only Steam public Build 22928553 is supported; MelonLoader 0.7.3 is the verified loader. The downloadable version on [GitHub Releases](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases) is **0.26.4** (`v0.11.0`). This guide also labels unreleased changes in **0.27.1** and **0.27.2**.

## Getting runes and the Codex

- **Basic Necromancy runes:** Raise Minion summons a wildling swordsman by default, Revive brings the original enemy back as an ally, and Heal Minions heals your minions. Summoning requires a corpse within 8 m. All three runes fit staves, wands and the Tome of Healing. For offline play, set `grant_character` to the name of the character who should receive the tome (case-insensitive). On entering a world, the plugin tries to add a gold Tome of Healing if that character doesn't have one in their bag, and writes the three runes into its slots. Starting in **0.27.2**, `grant_character` only writes the runes into the tome's slots and no longer tries to hand out loose copies. The downloadable **0.26.4** still attempts a preview award for missing loose copies, which may show a pickup prompt without adding them to your bag. The plugin tries once per character and grants nothing by default.
- **Boss summon runes:** The default list has 21 runes, including Warrick and both forms of the Echo Knight. These also require a corpse within 8 m. Eleanor sells one of each and can restock on re-entering an offline world. The plugin doesn't hand out loose Boss runes directly. By default they fit weapons other than shields, lanterns and torches, as well as the Tome of Healing and the Necromancy Codex.
- **Necromancy Codex:** A white off-hand item with Warrick and the Echo Knight on foot already socketed and two open slots. With the core installed, beat the Broken Vow in an offline Fourth Crucible run and open the large chest that normally drops the unique weapon. Each character can take one; it only counts when you take it. With Necromancy alone, set `codex_auto_grant = true` and choose a recipient with `boss_tome_character`. If the Codex can't be registered, the fallback is a Tome of Healing socketed with Boss runes. The Fourth Crucible chest route has not been play-tested.

## Before you play

Wait at least eight seconds on the main menu before entering a world. If you enter too soon, custom Boss names, Codex parries and tome/Codex socketing may not work until you restart the game.

**Solo play is recommended.** [Back up your saves](../INSTALL-QUICK.md#remove-or-roll-back) before first use and before removing the plugin. Eleanor's unsold custom Boss runes are stored in the world save. Removing the plugin, downgrading to an incompatible version or disabling a rune in stock may cause load errors; whether the entire save becomes unreadable is unverified. Without the plugin, the custom Codex may be missing and slots that held custom runes may be empty. Don't overwrite your only save in that state.

## Multiplayer

`coop_sync` safe mode is available but **has not been play-tested**. Everyone must use **the same version and configuration**, including the Boss rune and gesture reaction JSON files. The default `auto` enables safe mode online (or if it can't tell whether you're offline); `on` lets you try its restrictions solo. Don't use `off` online.

- **Stays on:** raising, reviving and healing minions, Boss summoning and socketing, dedicated Boss entrances, minion appearance, friendly-fire protection for active minions, no automatic full healing after combat, pull-back distance scaling and navigation refresh after area changes. Boss runes are matched by asset ID rather than object identity. Dedicated Boss entrances aren't limited to the local summoner.
- **Uses a simpler rule:** if stuck-teleport protection is enabled, it only checks the current state. It holds the teleport when the minion is near its owner, or is within pull-back range and not following. Timers, recent hits and profile `stuck` settings are ignored.
- **Disabled:** minion lifetime, spacing, assist teleports, Boss follow teleport and idle follow fallbacks, profile values, damage-source caching for minions that no longer exist, shelf top-ups, conversion of old gold Codices to white, character grants and the Fourth Crucible chest Codex. Custom runes aren't added to Eleanor's restock tables online.
- **Starting in 0.27.2 (unreleased):** safe mode disables minion gesture reactions and `minion_npc` summon replacement. In online worlds, ground rises automatically play only visuals and sound, without pausing AI or granting damage immunity, regardless of the `coop_sync` setting. Neither safeguard needs a manual settings change. If visual errors hit their limit, minion visuals can shut down independently without disabling simulation or formation logic.
- **Older builds:** on the downloadable 0.26.4, safe mode does not disable gesture reactions; set `roar_enabled = false` for a co-op trial. Ground rises first appear in the unreleased 0.27.1 build, where `minion_rise_pause_ai = false` is still needed for a presentation-only rise.
- **Offline only:** sink correction and deep-drop rescue.

## Settings

Launch once, quit, then edit the existing `[NRFWNecromancy]` section in `UserData/MelonPreferences.cfg`. Save it and restart. Leave other mods' sections intact. Online means safe mode here; “Yes” means the code leaves the option active, not that it has been play-tested.

| Key | Default | Range or choices | What it does | Online |
|---|---|---|---|---|
| `coop_sync` | `"auto"` | `auto` / `on` / `off` | Enables safe mode automatically, always or never. | Yes |
| `grant_character` | `""` | Character name or blank | Selects who gets the Tome of Healing socketed with the three basic runes. | No |
| `granted_characters` | `""` | Comma-separated character names | Records basic tome grants; remove an entry to retry. | No |
| `boss_runes_enabled` | `true` | `true` / `false` | Registers custom Boss runes. | Yes |
| `boss_runes_any_weapon` | `true` | `true` / `false` | Turn off to limit Boss runes to staves, wands and the two books. | Yes |
| `boss_runes_in_shop` | `true` | `true` / `false` | Adds Boss runes to Eleanor's restock tables and tops up her shelves. | No |
| `text_language` | `"zh"` | `zh` / `en` | Sets the language of Boss rune text. | Yes, display only |
| `boss_entrance_enabled` | `true` | `true` / `false` | Plays configured Boss entrances. | Yes |
| `codex_in_fourth_trial_chest` | `true` | `true` / `false` | Adds a Codex to the Fourth Crucible reward chest, once per character. | No |
| `codex_auto_grant` | `false` | `true` / `false` | Enables direct Codex grants on entering a world. | No |
| `boss_tome_character` | `""` | Character name or blank | Selects who gets the grant; requires `codex_auto_grant`. | No |
| `granted_boss_runes` | `""` | Comma-separated `character:@codex-chest`, `character:@codex` or `character:@tome` entries | Records Codex and Boss tome grants; remove an entry to retry. Old loose-rune entries are ignored. | No |
| `minion_lifetime_seconds` | `600` | Integer, ≥0 seconds | Sets when minions expire; `0` means no time limit. | No |
| `minion_team` | `"players_noff"` | `players_noff` / `native` | Moves minions on the player team to its no-friendly-fire counterpart, or leaves their team unchanged. | Yes |
| `minion_spawned_allies` | `true` | `true` / `false` | Entities a raised minion's own attacks spawn (Broken Vow's shield) join the minion's team. Missing nav data on them is repaired either way, and one with no nav source is removed instead of crashing the game; re-attaching a live shield cleans up child minions safely. | Yes |
| `minion_teleport_distance_multiplier` | `3` | Positive number, capped at 50; ≤0 keeps stock | Multiplies the stock 20 m pull-back distance; the default gives 60 m. | Yes |
| `minion_npc` | `"native"` | `native` / `warrick_boss` / `warrick_enemy` / `wildling` / positive NPC asset GUID | Changes the Raise Minion summon, not Revive or Boss runes. | No (since 0.27.2) |
| `minion_max_active` | `1` | Integer `0`–`5` | Limits active Raise Minion summons only when the summon is replaced; `0` keeps the stock limit of 5. | No (since 0.27.2) |
| `minion_follow_diagnostics` | `false` | `true` / `false` | Logs movement and follow state when minions are away from their owner (including sink diagnostics). A saved value is kept. | Yes, log only |
| `minion_sink_correction` | `true` | `true` / `false` | Lifts minions that sank into the floor; 0.27.1 adds deep-drop rescue, below. | No, offline only |
| `minion_stuck_teleport_in_combat` | `false` | `true` / `false` | `true` uses stock stuck teleports; `false` enables stuck-teleport protection. | Yes, simpler rule |
| `minion_stuck_hold_max_seconds` | `10` | Integer, ≥0 seconds | Caps the stuck hold outside the near radius; `0` removes the cap while not following but uses 10 seconds while following. | No |
| `minion_stuck_hold_near_radius` | `10` | ≥0 m | Sets the 3D protection radius around the owner; `0` disables the near-radius rule. | Yes |
| `minion_height_hold_max_dy` | `8` | ≥0 m | Sets the maximum height difference for holding teleports within horizontal pull-back range; `0` removes the height limit. | Yes |
| `minion_height_teleport_in_range` | `false` | `true` / `false` | `true` keeps stock height teleports; `false` holds them within range. | Yes |
| `minion_spacing` | `true` | `true` / `false` | Spreads minions by size; turn off for the stock formation. | No |
| `minion_assist_teleport` | `true` | `true` / `false` | Brings a minion over when its owner is fighting with none nearby. | No |
| `minion_assist_radius` | `6` | `2`–`30` m | Sets how close a minion must be horizontally to count as nearby. | No |
| `minion_assist_health_ratio` | `0.5` | `0`–`1` | If all minions are busy, pulls one over when the owner's health falls below this fraction; `0` never pulls a busy minion. | No |
| `minion_assist_cooldown_seconds` | `6` | `1`–`120` seconds | Sets the minimum time between assist teleports for one owner. | No |
| `boss_minion_follow_teleport_seconds` | `1.5` | `0`–`10` seconds | Sets how long a following Boss minion can be stuck before it teleports; `0` disables the fallback. | No |
| `boss_minion_idle_follow_seconds` | `3` | `0`–`30` seconds | Sets how long an idle Boss minion waits before dropping its target to follow; doubles during an action, `0` disables it. | No |
| `boss_minion_nav_dynamic_search` | `true` | `true` / `false` | Lets Boss rune minions find new navigation meshes after changing areas. | Yes |
| `minion_nav_dynamic_search` | `true` | `true` / `false` | Lets other minions find new navigation meshes after changing areas. | Yes |
| `minion_profile_boss` | `"stuck=offfollow"` | See below | Sets the Boss follow profile. | Values and `stuck` ignored |
| `minion_profile_giant` | `"stuck=offfollow"` | See below | Sets the giant follow profile. | Values and `stuck` ignored |
| `minion_profile_elite` | `"stuck=offfollow"` | See below | Sets the elite follow profile. | Values and `stuck` ignored |
| `minion_profile_normal` | `"stuck=offfollow"` | See below | Sets the normal follow profile. | Values and `stuck` ignored |
| `minion_profile_overrides` | `""` | `GUID:key=value,key=value;GUID:key=value` | Replaces a tier profile for a particular NPC asset GUID. | Values and `stuck` ignored |
| `roar_enabled` | `true` | `true` / `false` | Lets minions respond to matching gestures (Warrick responds to Bestial Power, Broken Vow toggles shield detach/attach on Salute, etc.; spawned shield/Siren split/Boomer worm children also inherit raised status and green/blue tint under the 5-minion new-summon cap). | Disabled in safe mode from 0.27.2; turn off manually on older versions |
| `roar_gesture` | `"2126111680215882670"` | Decimal gesture asset GUID string | Used only to create the default reaction file. | See `roar_enabled` |
| `roar_action` | `"4386907888524794362"` | Decimal action asset GUID string | Used only to create the default reaction file. | See `roar_enabled` |
| `minion_rise_enabled` | `true` | `true` / `false` | Makes minions rise from the ground; skips Bosses with a dedicated entrance. Development only. | Yes; visuals and sound only from 0.27.2 |
| `minion_rise_duration_seconds` | `1.2` | `0.3`–`4.0` seconds | Sets ground-rise duration. Development only. | Yes |
| `minion_rise_pause_ai` | `true` | `true` / `false` | Pauses AI and grants damage immunity during the rise. Development only. | Offline only from 0.27.2; turn off manually for co-op on 0.27.1 |
| `minion_rise_vfx` | `"ghost"` | `ghost` / `original` / `off` | Uses spectral purple-blue or stock Crucible red-black effects, or disables the ground effects and sound. Development only. | Yes, presentation only |

**Follow profiles:** Use comma-separated `key=value` pairs. `stuck` takes `offfollow` (default hold rule), `never` (also treat following minions as not following for the hold rule) or `vanilla` (stock). `teleport`, `follow_start`, `follow_stop`, `formation_radius`, `enemy_search_radius`, `avoid_radius` and `spacing` use meters; `follow_speed` and `avoid_speed` are multipliers. Numbers must be nonnegative and fit the game's fixed-point range. Omitted values remain unchanged. Example override: `"123:teleport=50,stuck=vanilla;456:follow_start=6"` (placeholder GUIDs). In safe mode, overrides do not change follow values. Before 0.27.2 they could still affect `profile:` matching for gesture reactions in safe mode.

**Deep-drop rescue (development only):** With `minion_sink_correction` enabled offline, a minion standing at least 8 m below its owner and no more than 20 m away horizontally is brought back if the owner's floor can be found. This skips minions about to rise or already rising. Deep-drop rescue has not been play-tested.

## Advanced files

- `UserData/NRFWNecromancyBossRunes.json` is the full Boss rune list, generated on first launch. The stock list has 21 runes, each allowing one active summon by default (`max_active`: `1`–`5`). Restart after editing. **Do not change or reuse a rune `slot` already present in a save.** All 21 Boss rune icons and the Codex icon (`512×512` RGBA PNGs) are embedded in `NRFWNecromancy.dll` by default; placing matching PNGs under `UserData/NRFWNecromancyBossRunes/` remains supported to override any embedded icon.
- `UserData/NRFWNecromancyReactions.json` is the gesture reaction table. `roar_gesture` and `roar_action` don't overwrite an existing file. Back it up and move it aside to regenerate it with the current settings. Non-empty existing files still receive missing built-in default rules in memory (such as Broken Vow's Salute shield-detach/re-attach binding) unless you set `"rules": []` or override the same NPC and gesture.
- `UserData/NRFWNecromancyLook.cfg` controls minion appearance: `look = ghost` (default) or `stock`, `blood = off` (default) or `on`, `vfx = on` (default) or `off`, and `refresh_seconds = 5` (default; `0` disables periodic refresh).
