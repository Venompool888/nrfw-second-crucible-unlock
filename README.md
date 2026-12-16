# NRFW restoration mods for No Rest for the Wicked: Second Crucible, Necromancy and the excavation line

[简体中文](README.zh-CN.md) · [Quick install](INSTALL-QUICK.md) · [Downloads (Releases)](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases) · [Nexus Mods](https://www.nexusmods.com/norestforthewicked/mods/108) · [Version history](CHANGELOG.md)

Unofficial MelonLoader mods for No Rest for the Wicked. Unlock the Second Crucible and repair its encounters, play the Third and Fourth Crucibles, and use cut content such as the Necromancer, an Echo Knight blink combo and the Spectre invisibility rune. A separate maintainer-only "excavation" line digs out even more unreleased weapons, items and systems.

![Second Crucible: unlock and encounter fixes, Build 22928553](media/header.png)

> Only **Steam public Build 22928553** is supported, and **MelonLoader 0.7.3** is the verified loader. "The official build" on this page means that build with no mods installed.

## Contents

The repository doesn't use a GitHub Wiki, so this page works as the wiki's front page. Each item links to the details. The detailed pages are written in Chinese for now.

1. [Download and install](#download-and-install)
2. [Two lines: public and excavation](#two-lines-public-and-excavation)
3. [What the public line changes](#what-the-public-line-changes) → [details](docs/wiki/public-line.md)
4. [What the excavation line changes](#what-the-excavation-line-changes) → [details](docs/wiki/excavation-line.md)
5. [Plugin versions](#plugin-versions)
6. [Multiplayer](#multiplayer)
7. [Settings](#settings)
8. [Remove, roll back and save risks](#remove-roll-back-and-save-risks)
9. [Documentation index](#documentation-index)
10. [License](#license)

## Download and install

**[GitHub Releases](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases)** · **[Step-by-step install guide](INSTALL-QUICK.md)**

The latest download is **[`v0.11.0`](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases/tag/v0.11.0)**: Crucible Unlock 0.11.0, Necromancy 0.26.4 and Bowgun Audio Sync 0.3.3. The quick install guide shows how to check your Build ID, install MelonLoader, choose the DLLs and put them in `Mods`. You don't need to edit any settings to get started.

Newer builds on `main` (Crucible Unlock 0.12.4, Necromancy 0.27.7 and so on) and the newer plugins (Echo Combo, Spectre, Arsenal, Tie Shan Kao and Darak Dual Boss) are **not packaged in the release download yet**. See [Plugin versions](#plugin-versions). The excavation line has no download.

## Two lines: public and excavation

| | Public line | Excavation line |
|---|---|---|
| What it is | The playable release: co-op capable, polished, then released | The maintainer's sandbox for restoring and testing cut content |
| Trunk | [`main`](https://github.com/Venompool888/nrfw-second-crucible-unlock/tree/main) | [`excavation`](https://github.com/Venompool888/nrfw-second-crucible-unlock/tree/excavation) |
| How to get it | Download from [Releases](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases) | No download; built from source into a separate game copy with the repo's tools |
| Multiplayer | Yes (same versions) | Forced offline |
| Save | The game's normal save (Steam Cloud) | A separate save, copied once from the public save, never synced after that |
| Plugins | 8 | 22 |

The two lines are **fully independent**. Their trunks never merge, and each line keeps and versions its own copy of the three core plugins (Crucible Unlock, Necromancy, Bowgun Audio Sync), so only compare version numbers within one line. A fix that should reach the other line gets its own "port" ticket. See the [development process](docs/DEVELOPMENT-PROCESS.md) (Chinese).

## What the public line changes

Full details, status and settings: **[public line details](docs/wiki/public-line.md)**. "Unreleased" means it is on `main` but not in the download yet.

- **Second Crucible:** unlocked only while the mod is loaded, with no save changes. Fixes the offering bowl, blood route, room progression and Boss fights such as Warrick's second phase. Echo limit 16 → 2000 inside the Second and Fourth Crucibles. Boss trace drops base 300. Unreleased: a crash fix for offering at different statues, an offering lock while a trial is running, floor 6 restored to the Riven Twins online, and trace drops and the bowgun combo falling back to vanilla online.
- **Broken Vow overhaul:** treated as a true Boss with more health and damage, plus restored unused moves (ranged retaliation, potion punish, unarmed and shield attacks).
- **Third Crucible:** seven two-enemy rooms and a reward room with 14 restored enemies, including the never-released Staff Inquisitor, Rapier Duelist, Cave Greathammer and Female Brute.
- **Fourth Crucible:** offer at the fourth statue. From unreleased 0.12.0, offline runs are "Keepers council → Broken Vow → reward room"; online keeps "Broken Vow → reward room".
- **Reinforced Bowgun:** restores firing and the block-button shot (Xbox LB or your keyboard/mouse block binding), with shot-synced audio from Bowgun Audio Sync. The mod does not grant the weapon.
- **Version badge:** unreleased. Shows the version in the corner and turns red when the core disables itself on the wrong game build (that part isn't play-tested yet).
- **Necromancer:** restores the cut Raise, Revive and Heal Minions runes and the minion system, 21 Boss summon runes sold by Eleanor, the Necromancy Codex, a ghost look, ground rises (unreleased) and the Echo Knight entrance. Guide: [English](docs/necromancy.md) · [中文](src/Necromancy/README.md).
- **Echo Combo:** unreleased new plugin. Offline, hostile Echo Knights blink behind you into a triple sweep; the combo table is editable.
- **Spectre:** unreleased new plugin. The invisibility rune that ships in the game but was never released, sold by Eleanor. Offline it gives lasting invisibility that drains Focus and lets you move.
- **Arsenal & Plague Whip (`NRFWArsenal.dll`):** unreleased new plugin (pending L3 playtest). Ports 82 unreleased items (11 shield-exclusive runes with custom icons & combat HUD icons, 9 plug-and-play runes, 7 shields, 4 gauntlets, 1 greataxe, 6 bows, 4 elemental quivers, 3 offhand lights, 6 armor sets + 2 headpieces, 2 bombs, 7 Lv41 clear gems, and the Bleed system), buckler boomerang ricochet, and the **Plague Whip** (83rd item, 32-bone GPU soft physics, innate plague VFX, tip-distance scaling, 4 plague runes & riposte support). Disabled in online rooms by default (`allow_online_coop = false`).
- **Tie Shan Kao (`TieShanKao.dll`):** unreleased new emote plugin (**verified**). Drives the hero's real rig and cloth physics natively on `F8` or an empty emote wheel slot with synced stereo ball-bounce audio; purely local visual/audio presentation.
- **Darak Dual Boss (`NRFWDarakDualBoss.dll`):** unreleased new plugin (pending playtest). Offline-only restoration of Darak Phase 2's severed head 9-move AI, dual Boss HUD and 3D audio across Sewer, Crucible Floor 4 and World Plague Outbreak; bypassed online.

## What the excavation line changes

Full details: **[excavation line details](docs/wiki/excavation-line.md)** (a snapshot of `excavation` at `2336fa9`). The line isn't released; this is a list of what it digs out.

- **Excavation mode:** the game copy is forced offline with its own save; if the self-check fails, every overlay plugin turns itself off.
- **Crucible expansion:** a hidden arena room, 13 hidden echoes plus 5 floor-skip echoes, and a **Fifth Crucible** seven-Boss gauntlet.
- **Arsenal:** 82 unreleased items in shops (also ported to public trunk as `NRFWArsenal.dll`): 11 shield runes, 9 more runes, full armor sets, bows, shields, gauntlets, bombs, gems and a bleed system.
- **Weapons:** three unimplemented weapon classes (nunchaku, two-handed heavy crossbow, katana), six weapons.
- **Exotics:** Jaw Gutter, Frigid Skull, Plague Whip (also ported to public trunk in `NRFWArsenal.dll`), four pipes, a snap trap and three prototype fire spells.
- **Stealth:** Spectre invisibility, wall sneaking with a knock-to-lure, group alerts and ripostes for every melee weapon.
- **Town economy:** vendor level 4, 17 unused enchantments, 8 unreleased rings and medallions, icons for restored runes.
- **Bonfires and compendium:** whisper bonfire tiers 2–4 and the hidden Items compendium tab.
- **Farming:** hoe, watering can, 11 seeds, `F9` to place a plot.
- **Survival mode:** the game's built-in but locked hardcore survival mode, off by default.
- **Boss rematches, Darak Dual Boss & Winged Mother:** repeatable overworld Bosses (off by default), 12 restored Boss moves and 3 enemy grabs, Darak Phase 2 severed-head dual-boss fight, and the Winged Mother encounter (also default Fourth Trial Floor 1 opener).
- **Jade Staff:** custom staff weapon (`NRFWJadeStaff.dll` 0.1.1: 3-stage default normal combo, light-to-charge grip handoff, slope-following Razor-Rang throws, and bible-aligned feel/parry polish).
- **World settings, arena and photo mode:** difficulty, XP, weather and time multipliers; duel settings and the Arena Master armor; `F11` clean photo mode.

> Ally summons, bounties and Willem, class selection, scenic teleports and the enemy spawner still have code but **no way to trigger them** since the panels were removed on 2026-12-05. See [installed but unreachable](docs/wiki/excavation-line.md#已装但目前没有入口的功能).

## Plugin versions

| Plugin | DLL | Download `v0.11.0` | Public trunk | Excavation trunk |
|---|---|---|---|---|
| Crucible Unlock | `CrucibleUnlock.dll` | 0.11.0 | 0.12.4 | 0.11.6 |
| Necromancy | `NRFWNecromancy.dll` | 0.26.4 | 0.27.7 | 0.26.8 |
| Bowgun Audio Sync (needs Crucible Unlock) | `NRFWBowgunAudioSync.dll` | 0.3.3 | 0.3.6 | 0.3.3 |
| Echo Combo | `NRFWEchoCombo.dll` | — | 0.1.1 | — |
| Spectre | `NRFWSpectre.dll` | — | 0.1.2 | — |
| Arsenal & Plague Whip | `NRFWArsenal.dll` | — | 0.1.0 (T-163) | `NRFWArsenal` 0.1.5 + `NRFWExotics` 0.1.3 |
| Tie Shan Kao | `TieShanKao.dll` | — | 1.2.0 | — |
| Darak Dual Boss | `NRFWDarakDualBoss.dll` | — | 0.1.0 | 0.1.1 |
| Excavation mode and remaining overlays | see [excavation details](docs/wiki/excavation-line.md#插件与版本) | — | — | own versions (22 DLLs total) |

## Multiplayer

Everyone must install the **same mod versions**; players without the mod aren't supported. In the `v0.11.0` download, **the Third and Fourth statues can't be offered online**; the fix is in the unreleased core (from 0.11.3). The Third and Fourth Crucibles and the Necromancy safe mode have **not been play-tested in multiplayer**. Echo Combo doesn't run online, and Spectre's lasting invisibility is offline only. No teammate revival or revival health is guaranteed. See the [multiplayer table](docs/wiki/public-line.md#联机总表).

With the downloadable Necromancy 0.26.4, set `roar_enabled = false` for a co-op trial. The excavation line is forced offline.

## Settings

Launch once, quit and edit the existing section in `UserData/MelonPreferences.cfg`. Changes take effect on restart.

- Crucible Unlock `[CrucibleUnlock]`: [core settings](docs/wiki/public-line.md#核心设置)
- Necromancy `[NRFWNecromancy]`: [Necromancy guide](docs/necromancy.md)
- Echo Combo `[NRFWEchoCombo]` and Spectre `[NRFWSpectre]`: in their sections ([Echo Combo](docs/wiki/public-line.md#回声骑士连招-echocombo) · [Spectre](docs/wiki/public-line.md#幽灵术-spectre))
- Arsenal `[NRFWArsenal]`: offline-enabled; disabled in online rooms by default (`allow_online_coop = false`). See [Arsenal details](docs/wiki/public-line.md#军械库与瘟疫之鞭-arsenal).
- Bowgun Audio Sync has no settings.

## Remove, roll back and save risks

**Exit the game and back up your saves first.** If Eleanor has stocked the custom Boss runes, loading without a compatible Necromancy plugin may fail; whether the entire save becomes unreadable is unverified. See the [backup, removal and rollback steps](INSTALL-QUICK.md#remove-or-roll-back). Excavation uninstall notes are [here](docs/wiki/excavation-line.md#卸载注意).

## Documentation index

**Players**

| Document | What it covers |
|---|---|
| [Quick install](INSTALL-QUICK.md) ([中文](INSTALL-QUICK.zh-CN.md)) | Build ID check, MelonLoader, choosing DLLs, removal and rollback |
| [Public line details](docs/wiki/public-line.md) (Chinese) | Every public plugin's changes versus the official build, status, settings, multiplayer |
| [Excavation line details](docs/wiki/excavation-line.md) (Chinese) | What the 22 excavation plugins restore and which have no trigger right now |
| [Necromancy guide](docs/necromancy.md) ([中文](src/Necromancy/README.md)) | How to get the runes and Codex, all settings, safe mode, advanced files |
| [Version history](CHANGELOG.md) | Every public-line release |
| [Excavation overview](https://github.com/Venompool888/nrfw-second-crucible-unlock/blob/excavation/docs/EXCAVATION-BRANCH.md) · [excavation version history](https://github.com/Venompool888/nrfw-second-crucible-unlock/blob/excavation/CHANGELOG.md) | On the `excavation` trunk |
| Gameplay videos | [YouTube](https://www.youtube.com/watch?v=Rw-hCcjvWss) · [Bilibili](https://www.bilibili.com/video/BV1zbHH6EEGx) |

**Developers**

| Document | What it covers |
|---|---|
| [Development process](docs/DEVELOPMENT-PROCESS.md) (Chinese) | Two-line rules, tickets, branches and versions, test layers, merging, playtest checks |
| [AGENTS.md](AGENTS.md) (Chinese) | Summary for AI agents working in this repo |
| [Tickets](docs/tickets/README.md) · [board](docs/tickets/BOARD.md) | How tickets are written and the live GitHub filters |
| [Build guide](BUILD.md) | Building, local test installs, the excavation copy, rollback |
| [Technical knowledge base](docs/kb/README.md) (Chinese) | Cross-line engineering KB: IL2CPP/hooks, Quantum/assets, co-op/saves, Boss/trials, weapons/projectiles and drift checks |
| [Player action handbook (`excavation`)](https://github.com/Venompool888/nrfw-second-crucible-unlock/blob/excavation/docs/actions/README.md) (Chinese) | Native player actions, input queueing, charge/grip feel, verification matrix |
| [Workflow tools](docs/WORKFLOW-TOOLS.md) (Chinese) | Coordinator tools and the review red-flag checklist |

## License

This is an **unofficial community project**, not affiliated with the game's developer. The code is [MIT licensed](LICENSE-CODE.md); the image data under `src/CrucibleUnlock/Assets/SecondBowlBlood/` and `src/CrucibleUnlock/Assets/ThirdBowlBlood/` is outside that code license.
