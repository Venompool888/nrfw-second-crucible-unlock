# Version history

## 0.9.18-boss-order-r1 — configurable Second Crucible boss order (test build), 2026-11-22

- New player preference `boss_order` in the existing `[CrucibleUnlock]` section: seven bosses for floors 1–7 of the Second Crucible, comma separated. Accepted names: `warrick`, `bloated_warrick`, `darak`, `plagued_darak`, `riven_twins`, `spider_horse`, `executioner` (aliases `husk`, `twins`, `echo_knight`, `broken_vow`, the Chinese names, or the native position 1–7). Default is the native order; an invalid value logs a warning and keeps the native order. Takes effect after restarting the game.
- Implementation: after `InitializeContentSystem.OnInit`, the shipped playlist `1509816363606571268` is accepted only in its verified shape (seven fixed BossC entries `402881206395237272`, one known nugget each, then the randomized reward). Bosses are identified by nugget GUID. Only each slot's nugget changes; every slot keeps its own FloorType, SpecificFloor and other fields, the reward entry is untouched, and the native generator still inserts the checkpoint. A readback mismatch restores the native nuggets and disables the module.
- Per-boss repairs (Broken Vow HUD/health, Wallowing Husk name and traces, Warrick phase two and music guard) match boss instance or scene identity, not floor number, so they follow the boss to its new floor.
- Repeating a boss is accepted but logged as unverified. A boss whose static instance already died earlier in the run may not respawn; adjacent repeats share the same reused BossC content. All players in a co-op session must use the same order, because the playlist is simulation data.
- Built from the r17 main source. Changes made after r17 in the lost local r18–r25 source (new dagger/staff/nunchaku weapons, weapon registry, extra restored-enemy diagnostics, third-trial spawn override) are **not** included.
- Offline gates: both plugins build with 0 warnings; runtime policy suite incl. 30 boss-order checks against the static playlist extraction; 26/26 entry-point configuration tests; 42 BossOrderRepair checks on managed fakes; 423 third-trial runtime checks; bowgun 77 + hook audit 15 + input metadata 12. Not yet verified in play.
## Main source — Third Crucible R17 integration, 2026-10-11

- Integrated the user-approved R17 Third Crucible on the 0.9.17 main baseline: ten ordinary-enemy combat rooms, first-Crucible arenas, and second-Crucible progression/rewards. Rooms 5 and 6 share a sword/shield configuration; the route has nine distinct combinations. The six additional R16 combinations are excluded.
- Retained the tested R17 runtime source and internal version label. Room 7 uses the shipped curved sword and seven profiles use existing NPC voice fallbacks; these do not restore dedicated recordings or story dialogue. Second-Crucible player defaults and bowgun audio/input 0.3.3 remain intact.
- The R17 play session recorded verified spawn, equipment and voice assignment for all ten profiles. Audio diagnostics were presence-only. Weapon audio in rooms 5, 6, 8 and 10 and the room 3 charge flame remain unresolved; view-loading, duplicate action-key and buildup exceptions also remain documented.
- Added a local copy of the read-only curved-sword auditor and selectable verification output directory. These tooling changes do not alter the runtime plugin. See [integration and validation](research/third-trial/r17-main-integration.md).
- This source integration does not publish a new GitHub Release or replace existing 0.9.17 downloads.

## 0.9.17 + Bowgun Audio Sync 0.3.3 — 2026-10-10

- Simplified first-run setup: the core runtime mode and accepted repairs are enabled by default; players do not need to create a preferences file or set repair switches.
- Exposes only the optional `boss_trace_drop_amount` setting (0–1000, default 300; 0 disables the target Boss trace quantity). Legacy preference keys remain in existing shared files but are ignored.
- Sets bowgun weapon class 30 internally. The separate bowgun audio/input dependency remains 0.3.3.
- Managed player-entry tests and release build/hash checks passed. The user tried 0.9.17 in-game on 2026-10-10 and reported no issues; that feedback does not establish full encounter, controller, or multiplayer coverage.
- Version 0.9.17 is the latest stable GitHub release. The 0.9.16 bowgun observations below remain historical evidence for that version.

## 0.9.16 + Bowgun Audio Sync 0.3.3 — 2026-10-10

- Restored the equipped Reinforced Bowgun's firing action, animation dependencies and scoped block-action input.
- Added the separate 0.3.3 audio/input component: keyboard/mouse uses the game's current block mapping, existing Gamepad routing is retained, and native crossbow fire audio follows projectile release.
- Reused the core's main-thread hero snapshot in input callbacks; equipment identity and UI/cinematic gates remain scoped.
- Added view/equipment rebind, pool-return and field-restoration safeguards to the audio component.
- Local test recorded 24 releases, including keyboard/mouse and Gamepad periods, with no input-extension errors. Sixteen had independent same-frame audio-ID evidence. PS hardware, audible onset and explicit pre-release interruption remain unverified; two cleanup paths lack individual CLEANED events.
- Both public builds reproduce the tested DLL hashes. Retains all previously merged Second Crucible functionality and the exact Build 22928553 guard.
- Download both CrucibleUnlock.dll and NRFWBowgunAudioSync.dll. The core retains internal label 0.9.16-bowgun-view-repair-r2; the companion is 0.3.3.

## 0.9.5 — 2026-10-06

- Added configurable Second Crucible Boss trace rewards, defaulting to 300 for eligible Bosses.
- Raised the active hero's echo limit to 2000 in the Second Crucible shop flow.
- Corrected Broken Vow Boss HUD and health handling, and Wallowing Husk name, trace identity, and overhead health-bar handling.
- Included 12 game-language mappings for the Wallowing Husk name.
- Offline verification passed on the development source. The final overhead health-bar change remains unconfirmed in play.
- Supported game version: Steam public Build 22928553 only. The DLL's internal MelonLoader label retains `0.9.5-husk-hud-candidate` from the verified build.

## 0.8.6-boss-order — 2026-10-05

- Installation guide correction: explicitly enable the two Warrick repair options, which otherwise default to off. The DLL is unchanged.
- Corrected IL2CPP nullable payload marshalling and verified the selected Boss content after room reintegration.
- Preserved the already tested second-bowl blood route and Warrick phase-two repair.
- One complete local run matched the original encounter order: Warrick, bloated Warrick, Darak, plagued Darak, checkpoint, Riven Twins, Spider Horse, Executioner, reward room.
- Supported game version: Steam public Build 22928553 only.

## 0.8.5-warrick-test — 2026-10-05

- Repaired Warrick's phase-two target across four observed instances.
- Superseded: a later test exposed an empty fourth floor.

## 0.8.4-blood-r2 — 2026-10-05

- Adapted the offering blood route to the second bowl. The player confirmed the cut, blood drop, and floor route alignment in one run.
- Superseded by the combined 0.8.6 build.

Earlier development builds were test candidates and are not distribution releases.
