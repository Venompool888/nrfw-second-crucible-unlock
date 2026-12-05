# Second Crucible for No Rest for the Wicked

[简体中文](README.zh-CN.md) · [Quick install](INSTALL-QUICK.md) · [Nexus Mods](https://www.nexusmods.com/norestforthewicked/mods/108)

Unlock the Second Crucible and repair its encounters, take on the Third Crucible and the Fourth Crucible's Broken Vow fight, or try the standalone Necromancer plugin.

![Second Crucible: unlock and encounter fixes, Build 22928553](media/header.png)

## Download and install

**[GitHub Releases](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases)** · **[Step-by-step install guide](INSTALL-QUICK.md)**

| Version | Crucible Unlock | Necromancy | Bowgun Audio Sync |
|---|---|---|---|
| Latest download (`v0.11.0`) | 0.11.0 | 0.26.4 | 0.3.3 |
| Mainline development (not yet released) | 0.11.8 | 0.27.1 | 0.3.4 |

Only **Steam public Build 22928553** is supported. Check your Build ID before downloading. **MelonLoader 0.7.3** is the verified loader version. The quick install guide shows how to check the build, choose the DLLs and install them. You don't need to edit any settings to get started.

## What you can play

- **Second Crucible:** the unlock works while the mod is loaded and does not mark the quest complete. The mod fixes the offering bowl, blood route, room progression and Boss encounters, including Warrick's second phase. The active hero's echo limit is raised to 2000.
- **Third Crucible:** seven rooms with two enemies each, followed by a reward room. Face restored enemies such as the Staff Inquisitor, Rapier Duelist, Cave Greathammer and Female Brute.
- **Fourth Crucible:** offer at the fourth statue to fight the Broken Vow in a one-floor trial followed by a reward room. This route hasn't been play-tested.
- **Reinforced Bowgun:** equip the weapon and use the block binding (Xbox LB or your keyboard/mouse binding). Add Bowgun Audio Sync for full input and projectile-timed audio. The mod does not grant the weapon. In the unreleased core **0.11.8**, the LB special-combo override is offline-only and applies only to your local hero; online uses the original combo.

## Multiplayer

Everyone must install the **same mod versions**. The Third and Fourth Crucibles have **not been play-tested in multiplayer**. The fixes for online trial entry and for preserving the native Boss trace drops and bowgun special combo online are in the unreleased core, not the `v0.11.0` download. No teammate revival or revival health amount is guaranteed.

## Necromancer

`NRFWNecromancy.dll` works without the Crucible core. Raise minions from nearby corpses, revive the original enemy as an ally, heal minions or summon a Boss with one of 21 custom runes. The Necromancy Codex comes with Warrick and the Echo Knight socketed. See the [Necromancy guide](docs/necromancy.md) for how to get the runes and Codex, and the full list of settings.

**Solo play is recommended.** The `coop_sync` safe mode is available but has **not been play-tested**. Everyone must use the same version and configuration. The [safe-mode guide](docs/necromancy.md#multiplayer) lists what stays on and what is disabled, including shelf top-ups and Codex grants. Starting with the unreleased Necromancy **0.27.2**, safe mode disables gesture reactions, and ground rises in online worlds automatically play only visuals and sound, without pausing AI or granting damage immunity. No manual settings changes are needed for either safeguard. The downloadable **0.26.4** still uses the old behavior: turn off `roar_enabled` for a co-op trial; ground rises are not available in that release.

In the unreleased Necromancy build, minions without a dedicated Boss entrance can rise from the ground. The four `minion_rise_*` settings control the effect. `minion_sink_correction` is offline-only; in **0.27.1** it also rescues minions on a floor at least 8 m below their owner and within 20 m horizontally, unless they are about to rise or already rising.

## Core settings

Launch once, quit and edit the existing `[CrucibleUnlock]` section in `UserData/MelonPreferences.cfg`. Changes take effect on restart.

| Key | Default | Allowed values | What it does |
|---|---|---|---|
| `boss_trace_drop_amount` | `300` | Integer `0`–`1000` | Base drop amount for eligible Second Crucible Bosses; `0` turns those drops off. On mainline **0.11.8**, the override is offline-only; online uses the original drop amount. |
| `show_version_label` | `true` | `true` / `false` | Shows the version in a corner of the screen. Mainline only; not in the `v0.11.0` download. |

## Remove or roll back

**Exit the game and back up your saves first.** If Eleanor has stocked the custom Boss runes, loading without a compatible Necromancy plugin may fail; whether the entire save becomes unreadable is unverified. See the [backup, removal and rollback steps](INSTALL-QUICK.md#remove-or-roll-back).

## More

[Gameplay on YouTube](https://www.youtube.com/watch?v=Rw-hCcjvWss) · [Gameplay on Bilibili](https://www.bilibili.com/video/BV1zbHH6EEGx) · [Version history](CHANGELOG.md) · [Build guide](BUILD.md)

This is an **unofficial community project**. The code is [MIT licensed](LICENSE-CODE.md); the image data under `src/CrucibleUnlock/Assets/SecondBowlBlood/` and `src/CrucibleUnlock/Assets/ThirdBowlBlood/` is outside that code license.
