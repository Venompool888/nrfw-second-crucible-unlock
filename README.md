# Second Crucible for No Rest for the Wicked

[![阅读简体中文说明](media/language-zh-CN.svg)](README.zh-CN.md)

[![简体中文快速安装](media/install-quick-zh-CN.svg)](INSTALL-QUICK.zh-CN.md)
[![English Quick Install](media/install-quick-en.svg)](INSTALL-QUICK.md)

Unlock the **Second Crucible**, with encounter fixes and multiplayer support, plus a Third Crucible and a Broken Vow fourth-Crucible fight. A standalone **Necromancer** plugin restores the game's unreleased raise-the-dead kit.

![Second Crucible: unlock and encounter fixes, Build 22928553](media/header.png)

**[Download 0.11.0 core](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases/download/v0.11.0/CrucibleUnlock.dll)** · **[Download bowgun audio/input 0.3.3](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases/download/v0.11.0/NRFWBowgunAudioSync.dll)** · **[Download Necromancer 0.26.4](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases/download/v0.11.0/NRFWNecromancy.dll)** · [0.11.0 quick install](INSTALL-QUICK.md) · [Nexus Mods](https://www.nexusmods.com/norestforthewicked/mods/108)

Latest stable release: core **`0.11.0`** and Necromancer **`0.26.4`** ([release notes](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases/tag/v0.11.0)) · Supported game: **Steam public Build 22928553** · Unofficial community mod

**The Necromancer is here.** Raise, revive and heal minions, 21 Boss summon runes, the Necromancy Codex, and minions that fight alongside you. See [Necromancer](#necromancer).

## Contents

- [Features](#features)
- [Multiplayer and revival](#multiplayer-and-revival)
- [Necromancer](#necromancer)
- [Gameplay demonstration](#gameplay-demonstration)
- [Download and installation](#download-and-installation)
- [Compatibility and safety](#compatibility-and-safety)
- [Technical details and building](#technical-details-and-building)
- [License](#license)

## Features

- **Access the second Crucible.** The unlock is active only while the mod is loaded. It does not permanently complete a quest or directly edit a save.
- **Play the existing encounter sequence.** The mod reuses the game's encounters and repairs the second offering bowl, floor blood route, room progression, Boss content selection, and Warrick's second phase.
- **Play in multiplayer.** When the surviving team members defeat a floor's Boss, teammates who died during that Boss fight can revive and rejoin.
- **Collect Boss traces and choose more echoes.** Eligible Second Crucible Bosses award 300 traces by default, and the mod raises the active hero's echo limit to 2000.
- **See corrected Boss presentation.** The Broken Vow and Wallowing Husk encounters receive scoped HUD fixes, including the Husk name in the game's 12 supported languages.
- **Third Crucible (since 0.10.0; reworked in 0.11.0 into 7 dual-enemy rooms, 14 restored enemies).** Uses first-Crucible arenas and second-Crucible progression and rewards across 7 dual-enemy combat rooms + 1 native reward room. Fixes costumes (strips misapplied `FactionRisen` / fire-infusion affixes), parry/block reactions, null `MoonSoundHost` weapon audio hosts, and room 3's flamethrower fire VFX, and restores 4 new unreleased enemies (**Inquisitor Staff**, **Rapier Duelist**, **Cave Greathammer**, and the non-humanoid **Female Brute**):

| Room | Dual-Enemy Pairing | Combat Role Pairing |
|---|---|---|
| Room 1 | Inquisitor Halberd + Inquisitor Double Daggers | Inquisitor vanguard: mid-range sweeps + fast close-range blades |
| Room 2 | Inquisitor Greatsword + **Inquisitor Staff** (New) | Inquisitor elite: black-cloaked greatsword pressure + blinking caster barrages |
| Room 3 | Inquisitor Bruiser + Sword-and-Shield Keeper | Sanctum heavies: flamethrower greathammer + shield parry/counter keeper |
| Room 4 | Greatsword Keeper + **Rapier Duelist** (New) | Knightly bladework: golden greatsword + agile rapier thrusts |
| Room 5 | Dead Tide Curved Sword + Dead Tide Knife & Crossbow | Dead Tide skirmishers: melee curved-sword pressure + repeating crossbow fire |
| Room 6 | Dead Tide Great Curved Sword + **Cave Greathammer** (New) | Heavy weapons: great curved-sword chains + whirlwind two-handed greathammer slams |
| Room 7 | Dead Tide Bruiser + **Female Brute** (New) | Finale giants: berserk whirlwind greataxe + spitting & boulder-throwing brute |
- **Broken Vow completed (since 0.10.0).** Proper Boss setup (camera distance, lock-on, parry and damage handling) and its own localized name; HP ×1.75, damage +15%; ranged retaliation, healing punishment and the shieldless phase-2 teleport and combos are back.
- **Fourth Crucible entry (since 0.10.0).** At runtime the fourth statue becomes a one-floor Broken Vow fight followed by the shipped reward room, without changing saves or game files. Not play-tested yet.

- **Use an equipped Reinforced Bowgun.** Fire with the game's current block action: Xbox LB or your keyboard/mouse block binding. The extra audio/input DLL supplies keyboard routing and synchronizes crossbow audio with projectile release. This release does not grant the weapon.

## Multiplayer and revival

Supports multiplayer. When the surviving team members defeat a floor's Boss, teammates who died during that Boss fight revive with **50% of their own maximum HP**. The Necromancer plugin is single-player only; see below.

## Necromancer

`NRFWNecromancy.dll` (0.26.4) is a standalone plugin; it does not need the Crucible core. The game data still holds an unreleased necromancy kit: Raise Minion, Revive and Heal Minions runes plus the minion system itself. The shipped game never registers that system, so the kit could not work. This plugin restores it and builds a full summoner playstyle on top.

- **Raise, revive, heal.** Raise a minion from a corpse within 8 m, bring the corpse's own enemy back to fight for you, and heal your minions. These three runes fit staves, wands and the Tome of Healing.
- **21 Boss summon runes.** Summon a Boss from a corpse within 8 m: Warrick, the Echo Knight (on foot and mounted), Broken Vow, the Golden Titan, the Caretaker, Tusk, the Lost Huntress and more, each with its own name, description and icon. Eleanor's enchantment shop sells one of each and restocks a bought rune the next time you enter the world. Boss runes fit every weapon except shields, lanterns and torches, and they also fit the Tome of Healing and the Necromancy Codex.
- **Necromancy Codex.** A new off-hand item with its own icon and name, pre-socketed with the Warrick and Echo Knight runes and two open slots. The right-hand parry swing works.
- **Minions fight with you.** They never hurt you or each other, do not heal to full after a fight, and stay 600 seconds by default. They only snap back to you beyond 60 m, and follow and stuck handling is tuned per rank (Boss, giant, elite, normal). Each minion keeps its own spacing instead of piling up. When you enter combat with no minion nearby, the nearest idle one teleports to you; if all are busy and you drop below 50% health, one is pulled over anyway.
- **Entrance.** Summoning the Echo Knight plays your Bestial Power wind-up, then it drops from the sky, slams down and taunts before joining the fight. It is invulnerable and its AI is paused during the entrance.
- **Gesture commands.** Doing the Bestial Power gesture makes your Warrick cast its delayed area attack. Edit `UserData/NRFWNecromancyReactions.json` to change the reactions.
- **Ghost look.** Minions turn pale ash-grey with black-green smoke and sparse green wisps, and no longer collect blood. Tune it or return to the stock look in `UserData/NRFWNecromancyLook.cfg`.

**Getting the runes and the Codex.** Start the game once and quit, then set character names (case-insensitive) in the `[NRFWNecromancy]` section of `UserData/MelonPreferences.cfg`: `grant_character = "name"` gives a Tome of Healing and the three raise runes once per character; it is empty by default, so nothing is granted. The **Necromancy Codex** (since 0.25.0) is in the Fourth Crucible reward chest: offer at the fourth statue, defeat the Broken Vow and open the large chest that holds the unique weapon, once per character; this route needs the core installed as well. With the Necromancer alone, set `codex_auto_grant = true` and `boss_tome_character = "name"` to get one on entering the world. Buy the other Boss runes from Eleanor. The custom icons are in [`NRFWNecromancyBossRunes-icons.zip`](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases/download/v0.11.0/NRFWNecromancyBossRunes-icons.zip); extract it into `UserData`. Without it the runes use stock icons. Full settings are in the [plugin notes](src/Necromancy/README.md) (Chinese).

**Before you play.** Single-player only; multiplayer may desync. Back up your saves before uninstalling: the custom Boss runes and the Codex are only known while the plugin is loaded, socketed Boss runes become empty slots without it, and unsold Boss runes on Eleanor's shelf are stored in the world save (loading without the plugin may fail; not verified). If you enter a world within 8 seconds of starting the game, Boss names, Codex parry and tome/codex socketing are off for that run; restart the game.

## Gameplay demonstration

See the mod in action:

**[▶ Watch on YouTube](https://www.youtube.com/watch?v=Rw-hCcjvWss)** · **[▶ Watch on Bilibili](https://www.bilibili.com/video/BV1zbHH6EEGx)**

## Download and installation

**Local test builds:** use [`tools/nrfw-install.ps1`](BUILD.md#local-test-installation), not the manual release steps below. The build guide covers creating, launching and refreshing the separate excavation copy.

**Published release:** Download MelonLoader 0.7.3, then place `CrucibleUnlock.dll` and `NRFWBowgunAudioSync.dll` in `Mods`; add `NRFWNecromancy.dll` for the Necromancer. The core enables the accepted runtime behavior by default; no preference-file setup is needed. To change Boss trace quantity, edit only `boss_trace_drop_amount` in the existing `[CrucibleUnlock]` section. The setting accepts 0–1000, defaults to 300, and 0 means no target Boss traces drop.

[![简体中文快速安装](media/install-quick-zh-CN.svg)](INSTALL-QUICK.zh-CN.md)
[![English Quick Install](media/install-quick-en.svg)](INSTALL-QUICK.md)

**[Screenshot guide (0.9.17, same steps)](https://venompool888.github.io/nrfw-second-crucible-unlock/en.html)** · [中文截图教程（0.9.17，安装步骤相同）](https://venompool888.github.io/nrfw-second-crucible-unlock/)

## Compatibility and safety

- **0.11.0 release (core 0.11.0, Necromancer 0.26.4):** offline builds, managed tests and PE metadata audits passed. Not play-tested yet: the 7-room Third Crucible with the 4 newly restored enemies (0.11.0), the co-op safe mode (Necromancer 0.26.0; the Necromancer is still single-player only) and lifting a minion that sank into the ground (0.26.4). Confirmed in play on test builds: raised minions re-pick the navmesh and walk again after an area change (0.26.3), and teleported minions land on the owner's floor (0.26.2).
- **Necromancer 0.25.0:** the Codex in the Fourth Crucible reward chest and the left-hand raise cast passed offline builds, tests and metadata audits only; neither has been play-tested.
- **0.10.0 release:** offline builds, managed tests and PE metadata audits passed for all three plugins. The Necromancer's main features were confirmed in play and logs on their own test builds; the combined 0.24.0 build, and minion spacing and assist teleport, have not been played yet. The Fourth Crucible entry has not been play-tested.
- **Earlier baseline test:** one full nine-floor Second Crucible run on 2026-10-05 on Steam public **Build 22928553** showed the seven expected Boss encounters, checkpoint, reward room, and return to the second bowl. On 2026-10-10 the user tried 0.9.17 in-game and reported no issues. Neither establishes coverage of every encounter, controller, multiplayer path or other game builds. See the [version history](CHANGELOG.md).
- **0.9.16 bowgun validation:** 24 bowgun shots were recorded in a local test (18 during keyboard/mouse input and 6 during Gamepad input), with no input-thread errors. Sixteen shots had independent audio/playback IDs matching the projectile-release frame. PS controller models and audible onset remain unverified.
- **Save behavior:** the Crucible unlocks exist only while the mod runs. Normal play can still save progress; the mod does not write permanent quest completion. The Necromancer's custom items are saved; back up before uninstalling (see above).
- **Updates and removal:** never replace a DLL while the game is running. To uninstall, close the game and remove `Mods/CrucibleUnlock.dll`, `Mods/NRFWBowgunAudioSync.dll` and `Mods/NRFWNecromancy.dll`; remove MelonLoader separately if desired.
- **Old builds:** do not use the old `0.4.0` archive or its persistent-unlock instructions from the research workspace.

## Technical details and building

The source under [`src/`](src/) holds the Second/Third/Fourth Crucible core **`CrucibleUnlock` 0.11.3** (mainline source including the 7-room dual-enemy 14-profile Third Crucible rework and T-038/T-039/T-040/T-048/T-042/T-043 fixes; latest tagged release is `0.11.0`), the audio/input component **`NRFWBowgunAudioSync` 0.3.3**, and the standalone single-player Necromancer plugin **`NRFWNecromancy` 0.26.5**.

- The Crucible core checks the **exact supported game build** (`22928553`) before installing runtime hooks.
- Building requires MelonLoader references and game-specific generated IL2CPP interop assemblies from the supported game; `NRFWMods.sln` and `Directory.Build.props` unify solution builds across `src/`, `tests/`, and `tools/`.
- `verify-local.ps1` builds all three plugins, runs eight managed suites including a build-identity PE audit, runs the PowerShell playtest checker regression, and runs three hook/IL metadata audits. `.github/workflows/ci.yml` runs all 25 pure-managed suites and the PowerShell playtest checker regression under `tests/` (zero `vendor/` dependencies).
- The game, MelonLoader binaries, and generated interop assemblies are **not included**.

See **[BUILD.md](BUILD.md)** for local requirements, build commands, tests, and packaging.

## License

The code is available under **[MIT](LICENSE-CODE.md)**. Image data files under `src/CrucibleUnlock/Assets/SecondBowlBlood/` and `src/CrucibleUnlock/Assets/ThirdBowlBlood/` are outside that code license; see the license file for its full scope.

This is an **unofficial community project**.
