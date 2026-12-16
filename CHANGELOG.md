# Version history

## Playtest installation tools — 2026-12-17

- **T-208** ([PR #387](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/387), merge `b670a12`) prepares Release plugins before playtest handoff on both lines. The installer reuses matching builds, supports pinning the requested commit and batches fresh builds. Plugin versions are unchanged.

## Knowledge base and wiki sync — 2026-12-16

- **T-204** ([PR #380](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/380), merge `cc87ca9`) added the cross-line engineering knowledge base (`docs/kb/`, 7 topics), refreshed `docs/wiki/` and `README*` against `main @ 1fe3dd0` and `excavation @ 2336fa9` (`NRFW Jade Staff 0.1.1`), and integrated `tests/NrfwKnowledgeBase.Tests.ps1` into `verify-local.ps1`. Plugin versions are unchanged.

## Verification tools — 2026-12-16

- **T-206** ([PR #382](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/382), merge `830a58b`) batches full builds, prefetches PE metadata and runs independent verification suites in parallel. Plugin versions are unchanged.
- **T-203** ([PR #378](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/378), merge `0173170`) selects daily tests and hook audits for isolated plugin changes. Shared or ambiguous changes run the full gate.

## NRFW Darak Dual Boss 0.1.0 — 2026-12-15

- **T-192** ([PR #356](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/356), merge `fa238ac`): Initial public-line release of standalone plugin `NRFWDarakDualBoss.dll` (`0.1.0`), ported from `excavation` `T-183`/`T-194` to restore the Darak Phase 2 severed-head (`npcDarakMutantHead`) dual-boss encounter across the Sewer, Crucible Floor 4, and World Plague Outbreak:
  - Registers 7 private `DynamicExplicit` cloned assets (`0xC000543138330001..0008`, verified-frame registration with predicted-frame bridging and zero stock QDB mutation), preserves the vanilla 296-frame `RmCurve` spawn flight (`ColliderType=None`, `darakMutantHeadCharCtrlData`) before deferred `[wake]` combat-physics promotion (`PhysicsComponent.Init` / `GetBroadRadius2D` / `CharacterControllerComponent.InitCachedValues`, zero ICF-folded `PhysicsFlagsComponent.set_Enabled` calls), and enables lock-on `DamageReceiversConfigs` plus `380°/s` zero-slide turning.
  - Restores the 9-move zero-dead-zone tactical AI, true dual-boss `IsMainBossProxy=true` progression with survivor enrage, dual Boss HUD (`MultipleHealthBarsForMultipleBossesStrategy` with deferred mount and 23 `NpcEntityData` subclass MethodTable preloads), `InfiniteDungeonDirector.GetAmountForEnemy` CrucibleTrace double-drop suppression, and 21 3D Wwise audio cues on a private child `SoundHost`.
  - Enforces a strict public-line offline gate (`Frame.Game?.IsOffline == true`, full online co-op bypass) with cross-session `TryCleanLeapPoisonPuddleIfInjected` cleanup on `InitializeContentSystem.OnInit` and non-offline `EndOfFrame`. Verified via L1 (`DarakDualBossTests` 441/441, `DarakDualBossHookAudit` 20 hooks / 90 APIs / 29 offsets / 334 interop / 0 stubs), L2 (`verify-local.ps1` 8 plugins / 1 tool / 16 test suites / 10 PS regressions / 8 audits), read-only `ExcavationIcfAudit` (`icfHooks=16`, `interopCalls=369`, `icfViol=0`, `stubs=0`, `bannedImgui=0`, `bannedGen=0`), and independent code review (0 high / 0 medium).

## Playtest tools — 2026-12-13

- **T-188** ([PR #348](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/348)) adds a local playtest queue for each line. The maintainer selects a batch and confirms installation in the desktop page. The installer checks revisions and dependencies, preserves unplayed work, runs verification, and reports the result. Developer sessions can queue requests without replacing the current build. Plugin versions are unchanged.

## Crucible Unlock 0.12.4 — 2026-12-13

- **T-187** ([PR #346](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/346)): Ported the Fourth Trial Floor 1 Keepers Council combat & presentation polish from `excavation` `T-186` onto the `public` line (while preserving `public` line isolation, `CoordinatorGuid = -611686018427287900L`, `ThirdTrialRuntime` restored-enemy lookups, and all 9 existing reaction-view weapon profiles + T-041/T-077 aliases):
  - Tuned Phase 2 greatsword grab initiation range/cone (`0.50–4.50 m`, `120°`), entry/cooldown timings (`2 s / 12 s`), `SwordShieldGrabOffsetZ` (`11.25 m`), and release window (`2.16–2.36 s`), with solo greatsword cleanup (`ContinueSoloGrab`) and strict verified-frame/serializer checks (`EnsureBlinkPatched`, `IAssetSerializerExtensions` round-trip, `CreatedAssets` ownership).
  - Added `BossRoomGround`, `FourthKeeperBlade`, `FourthKeeperCues`, `FourthKeeperEffects`, `FourthKeepersBlink`, `FourthKeepersCoordination`, `FourthKeepersPresentation`, `KeepersCharacterViews`, and `EnemyRestorationReactionViews.TryPrimeShieldBlink` / directional right-blink (`2303651043286609196`) cloning, plus `BossRoomEncounterRuntime` partial-spawn rollback and linked `FourthKeepersCombatTests` (263 checks) + updated `ThirdTrialHookAudit` `T-043` field lists.

## Tie Shan Kao 1.2.0 — 2026-12-13

- **T-172** ([PR #319](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/319)): Initial public-line release of `TieShanKao.dll` (`1.2.0`), replacing proxy-rig `DisplayRig` with native `MoonAnimator.OnAfterPlayableGraphEvaluated(float)` (`AnimatorHook.cs`) + `UpdateAnimations.Tick` fallback driving the hero's real `Skeleton_GRP/root_JNT/...` 21 joints (`NativeRig.cs`) so all stitched armor (`HeroArmourView` / `AttachableRigItem`) and cloth physics (`MoonMeshCloth` / `MoonClothComponent` / `ParentConstraintPostprocess`) follow the 12-second (1.25× pre-baked) performance natively.
- **T-172**: Added held-item visibility hiding & restoration across `HeroWeaponView`, `HeroShieldView`, and all 4 `HumanoidViewAvatar` hand sockets (`RightHandWeaponSocket`, `LeftHandWeaponSocket`, `LeftHandShieldSocket`, `LeftHandCrossbowSocket`) for re-parented two-handed weapons and shields, plus clock-synced 48 kHz stereo `winmm.dll` `waveOut` mixing (`Sound.cs`, `WinMmAudioOut.cs`) for 28 cues (CC0 1.0 embedded `ball1..4.wav` bounces + optional local voice WAVs in `UserData/TieShanKao/Audio/samples/`) with immediate `waveOutReset` cutoff on natural completion, `F8`, `Esc`, focus loss, or movement/action interruption, and integrated `TieShanKaoHookAudit` + tests into `verify-local.ps1` and `NRFWMods.sln`. Verified in L3 playtest (`1.1.1-t172.5 @ 4a4addb`: 5 consecutive full 12s runs, `28/28` cues, `28/28` held renderers restored, `0` errors).

## NRFW Arsenal 0.1.0 — 2026-12-12

- **T-163** ([PR #299](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/299)): Initial public release of standalone plugin `NRFWArsenal.dll` for Steam build `22928553`, porting 82 unreleased Arsenal items (11 shield-exclusive runes with strict Light/Medium/Great tier matching, 9 plug-and-play runes with bow/Focus fixes, 7 shields, 4 gauntlets, 1 greataxe, 6 bows, 4 elemental quivers, 3 offhand lights, 26 armor pieces, 2 bombs, 7 clear gems, and 2 bleed spikes + 3 bleed enchantments) plus the 83rd item `Plague Whip` (Wakizashis combos, 3 plague specials, 32-bone GPU soft-body physics, innate plague VFX, and `0.90x–1.55x` tip-distance damage scaling), 15 embedded rune icons + combat HUD action icons, full 11-rune shield polish + 7-bounce light-shield boomerang ricochet, and Sacrament L1/L4/L5/L6 vendor stocking + L1–L6 live shelf top-up across Eleanor, Fillmore, Mira & Meri, and Markos.
- **T-163**: Includes public v1 fail-closed online safety gate (`allow_online_coop = false` disables `NRFWArsenal` in online rooms by default; opt-in co-op requires all active peers to match the `nrfw_arsenal` simulation signature with `ArsenalQdbSnapshot` rollback/re-apply), CoreCLR virtual-hook subclass metadata preload (`PreloadVirtualHookMetadata`) before Harmony patching, `HeroItemData.UniqueItemConfig`-aware `PersistentItemInstance.Rarity` stocking, and `BeforeContentInit` dangling dynamic `WeaponCollider` / static QDB restoration for clean exit-to-main-menu re-entry. Requires pairing with `NRFWNecromancy.dll` `0.27.7+` (`Shared/NativeDetourCoordinator.cs`).

## NRFW Necromancy 0.27.7 — 2026-12-12

- **T-163** ([PR #299](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/299)): Routed `MinionDamage.cs` native detours (`DamageResolverSystem.ResolveDamage` and `OnCollisionWithDamageReceiver`) through `Shared/NativeDetourCoordinator.cs` so `NRFWNecromancy` and `NRFWArsenal` coexist safely without Dobby stack overflow.
- **T-163**: Ported `Shared/ResolverViews.cs` + `Shared/ViewOwnership.cs` into `BossRuneViews.cs`, `BossCodex.cs`, and `NecromancyMod.cs` to remove all dynamic-asset writes to `ctx.m_allAssets` (eliminating Session-2 `SelectionSystem.GetLootSelectionPool` NRE on exit-to-main-menu re-entry while preserving `CoopSync` and T-169 embedded icons), and added `RetireBossShopStock` / `BeforeBossContentInit` cleanup for Eleanor's static `VendorTableData` before `ValidateAssets`.

## Crucible Unlock 0.12.3 — 2026-12-12

- **T-163** ([PR #299](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/299)): Removed `ctx.m_allAssets` writes and fragile `ListIndex` tracking from `EnemyRestorationViews.cs`, `EnemyRestorationWeaponViews.cs`, and `EnemyRestorationActionViews.cs` (resolving dynamic views/weapons/actions strictly via `m_assetByGuid` and `m_loadedWrappers`), and updated `EnemyRestorationRuntime` to replace disjoint Session-2 view snapshots on reused `ResourceManager` and cleanly retire prior-session wrappers before rebinding on main-menu re-entry.

## NRFW Necromancy 0.27.6 — 2026-12-07

- **T-169** ([PR #311](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/311)): Embedded all 21 Boss summon rune icons and the `Necromancy Codex` icon (`512×512` RGBA PNGs under `src/Necromancy/Icons/`, including 13 freshly redrawn icons referenced against enhanced-lighting 3D Archive model captures: `darak`, `darak_mutant`, `ex_guard_mutant`, `plagued_leader`, `plagued_warrick`, `riven_twins`, `spider_bat`, `swamp_giant`, `winged_brood_big`, `winged_brood_small`, `winged_brood_chicken`, `balak_taw_champion`, and `lumberjack_giant`) directly into `NRFWNecromancy.dll`, keeping `UserData/NRFWNecromancyBossRunes/` as an optional disk override before falling back to embedded manifest resources (`Necromancy.Icons.<file>`).

## NRFW Necromancy 0.27.5 — 2026-12-06

- **T-145** ([PR #297](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/297), follow-up to [PR #293](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/293)): Default `minion_follow_diagnostics` to `false` for new/unset configurations (preserving existing `true` values and keeping `minion_sink_correction` unaffected), and document the co-op Broken Vow target-cache rollback check.

## NRFW Necromancy 0.27.4 — 2026-12-06

- **T-139** ([PR #298](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/298), follow-up to [PR #258](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/258)): Replaced the inlined `ExecutionerData.AttachShield` hook with `ActionData.UpdateCustomEvents` (`ActionEventId.ExecutionerAttachShield = 667`) pre-attach cleanup (`EntityInstanceData16Component.ShieldMinion` + `MinionComponent.Parent`) and narrowed `NpcSpawnerData.DestroyAllSpawnedMinions` guard to `!IsValid || !Has(NpcSpawnerComponent)` (preventing 60 Hz watchdog crashes without skipping streaming-out real spawners). Switched child capture to `SpawningAPI.SpawnMinion` (plus `OnMinionSpawnedByAction` fallback) covering Broken Vow shields, multi-gen Siren splits, and Plagued Boomer's 4 exploding worms, copying `RaisedMinionComponent` (preserving green Boss Rune/Raise vs blue Revive tint), `EnsureNavDynamic`, and `TeleportMinions`/`PendingMinionProfiles` tracking while overwriting stale `navIndex` values (`PlanSpawnedMinion(..., navDiffers)`). Added `ExecutionerInstanceData.ShieldDetached` `Salute` detach/attach toggling and a global 5-minion cap for new active summons (`EffectiveBossCount`) without blocking split/child overflow. Verified in `0.27.2-t139.2` (`26-12-6_14-48-17.log`, `0` errors, clean exit).

## Crucible Unlock 0.12.2 — 2026-12-06

- **T-143** ([PR #274](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/274)): Skip redundant `EnemyRestoration*` `Ensure` passes via per-context/manager/pool readiness signatures with a 5 s deep-check cadence, reset `_viewFailures` on `BeforeResourceManagerReset`, prune retired resolver contexts (`KeepContext`), and isolate `FireVfx.Reset()` in `try/catch`.
- **T-144** ([PR #275](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/275)): Route `KeepersBossConfigRepair` `view-hud`/`overhead-health` errors to the shared `Interlocked.Increment`-guarded `ViewError` budget without disabling simulation, add `ObserversExhausted` short-circuiting to bowgun observer hooks, limit `EchoCapRepair` restoration to `Frame.IsVerified`, and install each module in `ModMain.OnLateInitializeMelon` independently.
- **T-145** ([PR #293](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/293)): Gate 8 logging-only bowgun hooks behind `NRFW_BOWGUN_DIAGNOSTICS`, and add per-`(Frame.Pointer, Frame.Number)` target caches to `BrokenVowBossRepair` and `KeepersBossConfigRepair`.

## NRFW Necromancy 0.27.3 — 2026-12-06

- **T-139** ([PR #258](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/258)): Assign spawned minion entities (Broken Vow shield) to the creator minion's team and copy `UseNavDataComponent` (or `DamageAPI.Kill` if unresolvable) on `OnMinionSpawnedByAction`, add `BeforeExecutionerAttachShield` orphan-shield cleanup, and add `Salute` shield detach/attach toggling with `WithMissingDefaults` in-memory completion.
- **T-142** ([PR #272](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/272)): Restore active Boss entrance overrides when simulation disables, isolate minion damage hooks to their own 5-strike `DamageError` budget, reset error counters and visual stop latches on world resets with main-thread cleanup (`visual restore source=world-reset/visual-cutoff`), and clear session/entrance state cleanly in `AfterCreateSystems` / `MinionGroundRise`.
- **T-145** ([PR #293](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/293)): Fast-exit Necromancy frame/damage hooks via `FrameBase.ComponentCount` when zero raised minions exist, gate `ResolveNavDataAttachment` diagnostics behind `minion_nav_diagnostics`, throttle `FindObjectsOfType<EntityView>()` fallback scans (`1500 ms` visual / `1000 ms` rise), relax `MinionLook` polling with `ShaderNameCache` and cached property IDs, and guard `BossRunes`/`BossRuneViews` early exits.

## Bowgun Audio Sync 0.3.6 — 2026-12-06

- **T-145** ([PR #293](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/293)): Replace `FieldInfo.GetValue` boxing in `BlockInputRouting` with compiled field getters and check cheap toggles/hero/online skips before `EquipmentAPI`/`ArmamentAPI` queries.

## NRFW Spectre 0.1.2 — 2026-12-06

- **T-145** ([PR #293](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/293)): Compare native `Il2CppClass` pointers before managed `TryCast` in `SpectreInvisibility`, batch log writes (`500 ms` / `64` lines), and gate verbose runtime logging behind `diagnostics_enabled` (default `false`).

## NRFW Echo Combo 0.1.1 — 2026-12-06

- **T-146** ([PR #273](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/273)): Use `EntityViewTracker` + 30-frame throttled rescan in `SyncHiddenViews`, key `Restores` by native `IntPtr` with world-reset cleanup and `RestoreOwned` ownership checks, harden `positionMode` parsing and `ActionLayer` bounds checks, reset `Exhausted` VFX retries per world (cap 3), rotate `NRFWEchoCombo.log` at `2 MiB`, and default `log_all_echo_actions` to `false`.

## NRFW Echo Combo 0.1.0 — 2026-12-05

- **T-026** ([PR #214](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/214)): Initial public release of standalone offline plugin `NRFWEchoCombo.dll` adding studio-exported (`schemaVersion: 1`) custom AI blink combos for hostile Echo Knight encounters (`npcEchoKnightBoss` / `npcEchoKnightBossPlagueSystem`), with strict `Frame.Game.IsOffline == true` / `MinionExclusion` / per-entity error isolation / queued field-restoration guards and `teleportSourceView` / `teleportTargetView` Addressables blink VFX.
- **T-026**: Play-tested on `0.1.0-combo.20261205-2` (`UserData/NRFWEchoCombo.log`, offline Echo Knight combat 23:29–23:41): 4 triggers (3 complete `START -> BLINK_OUT (aiPaused=True ai=pawn.controller=9223372127049091286) -> BLINK_IN (hasTarget=True navSnapped=True) -> FOLLOWUP (executingNow=True) -> END reason=done` cycles with `blink-vfx` OUT/IN and AI recovery + 1 clean `opener interrupted`), 0 errors.

## Crucible Unlock 0.12.1 — 2026-12-05

- **T-063** ([PR #171](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/171)): Deduplicate cloned `ActionView` instances by `AssetGuid` in `EnemyRestorationKeeperWeaponViews.TryEquip` (preferring `thrust`, removing duplicates like `scissorAttack`) before native pool instantiation without touching shared prefabs.
- **T-108** ([PR #196](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/196)): Harden Third Trial spawning (`IntegrationGroup` non-arena passthrough), view failure world-reset recovery (`3`-error cap), old snapshot/`RootLoads` cleanup, fire-VFX active clone cleanup, 3-attempt weapon audio repair tracking, and transactional `BrokenVowCompleteRepair` rollback (plus removing legacy SHA-256 checks in `check_t038_bindings.py`).
- **T-115** ([PR #213](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/213)): Improve co-op mid-join determinism (`2000 -> 16` echo cap restoration on frame start, separated Broken Vow HUD/sim error counters, offering trigger retry on world init, and clearing stale fourth-trial handles).
- **T-112** ([PR #206](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/206)): Bind strengthened bowgun `LB`/keyboard block routes to verified offline frame/hero/weapon/offhand state (`+0..+30` frame query window), self-heal skipped `PlayerEquipmentHUD` suppression state, isolate observer error counters, and log `[bowgun-lb] ONLINE_SKIP_INPUT` once per session online.
- **T-118** ([PR #217](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/217)): Re-lookup `EnemyRestorationViews` native asset pointers when `NRFWNecromancy` retires entries from shared `m_allAssets` across world switches.
- **T-120** ([PR #223](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/223)): Cache canonical `EnemyRestorationActionViews`/`EnemyRestorationWeaponViews` checks per resolver and resource snapshot generation while preserving live native ownership checks.

## NRFW Necromancy 0.27.2 — 2026-12-05

- **T-064** ([PR #169](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/169)): Skip duplicate `raiseMinion` `RegisterActionView` calls in `EntityView` and `HeroItemView` when multiple Boss summon runes are slotted in the Codex.
- **T-106** ([PR #204](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/204)): Harden co-op determinism and runtime isolation (`Frame.Game.IsOffline` gates for ground-rise sim & safe-mode reactions, separated `VisualError` budget with main-thread cleanup, AI restoration on recorded controller entities, safe `GibSystem` cleanup deactivation, world-switch state reset, Codex-slot-only `grant_character`, and updated docs).
- **T-118** ([PR #217](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/217)): Round-2 runtime hardening (cache only successful `minion_npc` swaps + online safe-mode skip, reset per-world feature/sort latches on world switch, preserve safe `m_allAssets` retirement, and clear `BossTargetSuppressed` on disable).
- **T-120** ([PR #223](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/223)): Hot-path optimization (`EntityViewTracker.TryGetByEntityRef` with throttled 5-frame / 2.5s forced fallback scans, 500ms batched file logging, pre-budgeted roster formatting, preserving deterministic `Raw`-sorted safe-mode iteration).
- **T-022** ([PR #215](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/215)): Derive Boss minion `IDLE-FOLLOW` trigger/end bounds from `RestDistance` (`FormationRadius`/spacing ring + `FollowStopDistance`) `+ 1m` with `IsFollowing` tracking, and add `pathStatus`/`pathPoints` to `FOLLOW-TELEPORT` logs.

## Bowgun Audio Sync 0.3.5 — 2026-12-05

- **T-112** ([PR #206](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/206)): Align keyboard block input routing (`BlockInputRouting`) with offline frame gating and one-time `[bowgun-lb] ONLINE_SKIP_INPUT` logging.
- **T-120** ([PR #223](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/223)): Reuse per-frame local hero lookup, format `STARTUP_STATE` only on state changes, and cap per-shot `ARMED`/`FIRED` diagnostics at 256 shots.

## NRFW Spectre 0.1.1 — 2026-12-05

- **T-137** ([PR #253](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/253)): Port `T-134` spectre cast polish to the public line: switch active `spectreAction` to `specialBuff` animation with `1.05s` `ActivationDelay`, play `Combat` bank Wwise audio cues (`3929189440u`, `4212704829u`, `1918038552u`) with cleanup cancellation, and drive a `0.38s` smooth ease-out fade-in with online-safe `m_fadeSpeed` restoration.

## Crucible Unlock 0.12.0 — 2026-12-05

- T-089: Adds the Keepers council three-Boss fight (`BossBattleType = 110`, 2 sword-shield + 1 greatsword) as Floor 1 of the Fourth Crucible in **offline worlds** (`Keepers council boss room -> Broken Vow -> native reward`, PR #149), while keeping online worlds on the classic single-floor `Broken Vow -> reward` route (`route=classic`). Introduces the general `BossRoomEncounterPolicy` / `BossRoomEncounterRuntime` replacement layer on `infiniteDungeonBossC` (`BossEnemySpawnerOverride.OnUpdateEntityInstance` + `NpcSpawnerData` fallback with two-stage sloped-floor ground snap, `AfterAllAssociatedEnemiesDied` `KEEP_BATTLE_ALIVE`, and same-room reuse into Floor 2 Broken Vow).
- T-089: Rebalances the Keepers council as true trial Bosses (`KeepersBossConfigRepair` / `KeepersBossConfigPolicy`: Boss stats, `IsBoss = true`, finisher immunity, dynamic `MultipleHealthBarsForMultipleBossesStrategy` bottom HUD bars with 12-language titles, Phase-1 standby statue Animator freeze, single deferred Boss trace drop), restores dual-blink/dual-dash/greatsword-grab combo animations (`FourthKeepersMoves` + `EnemyRestorationReactionViews`), and updates `PairedActionComponent.InstanceData.ShouldLockVictim` per frame during the 1.1s grab windup so rolls and spacing dodge the grab cleanly.
- T-089: Play-tested across `0.11.9-t089.11`–`t089.18` (`7e2c7c7`, offline): confirmed `BossC` sloped ground snap (`Y=55.52..55.62`), zero-flicker `1->2->1->0` multi-Boss HUD bars, 30 dual-blink/dual-dash cycles, `KEEP_BATTLE_ALIVE`, single 300-trace drop, Floor 1 clear into Floor 2, and 0 errors; `verify-local.ps1` and `verify-third-trial.ps1` (28/28) passed. Greatsword grab live trigger, Floor 2 clear into Floor 3 reward chest, death/re-entry, Trial 2/3 regression, and online `route=classic` remain tracked under `待试玩验证`.

## NRFW Spectre 0.1.0 — 2026-12-05

- T-132: Ports the shipped-but-unreleased `spectre` utility rune (`3603178977604993781` / action `669495641523879933`) from the excavation line as standalone plugin `NRFWSpectre.dll` (PR #242). Registers and enables missing `InvisibilitySystem`, adds an offline-only (`Frame.Game.IsOffline == true`) persistent invisibility handoff freeing Action Layer 1 movement/sprint with fixed-point focus drain (`5/s`) and toggle-off/attack/damage/depletion/death breaks, dynamically attaches `InvisibilityVisualEffect` with `DitheredAlpha` renderer sync and empty `InvisibilityActionView` timeline guards, and stocks `spectre` in Eleanor's L1/L4/L5/L6 restock tables and offline L1–L6 shelves alongside `NRFWNecromancy`'s 21 Boss runes. Co-op note: online sessions require matching plugin versions; persistent handoff and live shelf top-ups run offline only (`coop_sync` default `auto`).
- T-132: `SpectreTests` 6/6, `SpectreHookAudit` 116/116 (0 unstripping stubs), and `verify-local.ps1` passed. Play-tested on `0.1.0-combo.20261205-1` (`1873713`, offline): build guard passed, `InvisibilitySystem` registered/enabled, Eleanor L1/L4/L5/L6 tables (`preserved=21 spectre=1`) and L1–L6 shelves (`added spectre count=1`) stocked without conflicting with Necromancy Boss runes, and casting/empty-timeline guard/handoff/`InvisibilityVisualEffect`/manual `toggle-off` (`1.17s`) completed with 0 errors and clean exit; attack/damage/depletion break and online `coop=auto` remain to be covered in follow-up playtesting.

## Crucible Unlock 0.11.10 — 2026-12-05

- T-119: When the read-only build guard rejects an unsupported game installation (wrong Steam Build ID, missing `appmanifest_1371980.acf`, or mismatched `GameAssembly.dll` / `global-metadata.dat` size), `ModMain` now logs a single bilingual notice explaining the required build, detected state, disabled mod status, and README reference instead of dumping an exception stack trace, and turns the enabled corner version label red (`NRFW 公开版 <version> · 版本不符，已停用`). Guard criteria and constants are unchanged. `PlayerConfigurationTests` 37/37 passed; not play-tested yet.

## Crucible Unlock 0.11.9 — 2026-12-03

- T-086: The public-line version badge (bottom left) is drawn with a persistent uGUI overlay instead of IMGUI `OnGUI`, which threw `NotSupportedException` on the first frame in this game build and never showed. A failure at any step is logged once (`[version-label] failed step=…`) and the badge is removed instead of retrying every frame. Play-tested 2026-12-03 (`[version-label] shown`, no badge errors).

## Crucible Unlock 0.11.8 — 2026-12-03

- T-107: Online worlds no longer let local settings or the local wall clock change the deterministic simulation. The boss trace drop amount (`boss_trace_drop_amount`) is applied offline only; online games keep the native amount (`[boss-traces] ONLINE_SKIP`). The reinforced bowgun LB special-combo override only applies offline and only to the locally bound hero; online games keep the native combo list (`[bowgun-lb] ONLINE_SKIP`), so the LB special shot behaves as in the unmodded game online. Offline behaviour is unchanged. Not play-tested yet.

## Necromancy 0.27.1 — 2026-12-03

- T-065: Teleport landings are checked for solid ground even when the native target is level with the owner; a landing that hangs over a ledge is re-picked (both sides at the same distance, in front of the owner, half distance, then the owner's feet; logs `ledge-reposition` / `owner-floor`). A minion standing on a real floor at least 8 m below its owner and within 20 m horizontally is pulled back to the owner's floor (`minion SINK deep-rescue`). Offline games only, like the T-035/T-037 landing writes. Skipped while a T-076 ground rise is pending or running. Not play-tested yet.

## Crucible Unlock 0.11.7 — 2026-12-02

- T-041: Fixes the Third Crucible floor-1 Dual-Dagger Inquisitor (`inquisitor_double_daggers`) 0-damage bug and action-level parry/blocked reaction view misses (PR #156). Preflights and idempotently repairs all 12 exclusive `inquisitorDoubleDaggersData` actions (`EnemyRestorationActionRepair` + `EnemyRestorationActionRepairPolicy`, verified 0 vanilla/player users in public QDB 22928553): resets `DamageCompoundingPercentageModifier` from `-100%` (`-65536`) to `0` and `DamageSchool` from `None` to `Physical (9)`, and updates `ParriedHitReaction` / `RecoilReaction` to canonical 13-track sword reactions with strict readback checks.
- T-041: Resolves action-level knife/rapier/halberd parry and blocked reaction GUIDs to canonical 13-track sword reaction views for authenticated restored enemies (`EnemyRestorationActionRepairPolicy.TryResolveReactionTemplate` in `EnemyRestorationActionHooks.AfterGetActionView` and `EnemyRestorationReactionViews`, coexisting with T-077 negative-GUID `EnemyRestorationActionViewBridge`), adds `EffectiveMainWeaponGuid` recognition and `inquisitor_halberd` / `dead_tide_crossbow` scoped coverage. (T-041's earlier Staff Inquisitor workaround was dropped because T-077 in `0.11.6` superseded it with full 10/10 cloned spell restoration.)

## Crucible Unlock 0.11.6 — 2026-12-02

- T-077: Fixes the Third Crucible floor-2 Staff Inquisitor (`inquisitor_staff`) spell freeze/crash and restores all 10/10 moves and spells (PR #150). Clones the 5 spells whose entity spawn prototypes are stripped in public build 22928553 under deterministic dynamic GUIDs (`LocalGuidBase + 200000 + k`), converts `MagicProjectile` (1x) and unlocked `MagicMultipleProjectiles` (5x) to `ActionProjectileEvent` firing `fireballMageGirlProjectileData`, and retargets `BackstabProtection` (`bountyHuntsmenAoESlam`), `MagicBoom` (`executionerAOESmallData`), and unlocked `MagicAOE` (`echoKnightAOEBigData`) with Quantum `AssetSerializer` round-trip checks. Unmutes the 4-hit melee combo (`enemyStaffAttackMultiHitData`) and configures caster AI spacing (`UnlockActionsFromSlot = 1`, `Strafe = 3/6/9m`, `BackAwaySpeed = 3.0`, `EnableChase = false`).
- T-077: Registers the 5 cloned `ActionData` wrappers into Unity `Core.AssetCtx` using concrete non-abstract IL2CPP `ActionDataAsset` subclasses (`MeleeAttackDataAsset`, `RangedAttackDataAsset`, `AnimatedActionDataAsset`, `EnemyRestorationActionViews`) and bridges cloned negative action GUIDs back to the weapon prefab's native `ActionView` (`EnemyRestorationActionViewBridge` + `AfterGetActionView`), preserving cast animations, VFX, audio, and Third/Fourth Trial ritual blood sacrifice animations.
- T-077: Added `EnemyRestorationActionViewsTests` and whole-assembly PE guard in `ThirdTrialHookAudit` forbidding `ScriptableObject.CreateInstance` on abstract `ActionDataAsset`/`AssetBase`. Play-tested on `0.11.5-t077.4` (`b67de1c`): `VIEWS READY` 27/27, ritual `clip=sacrifice` intact, 4/5 distinct spells `ACTION VIEW BRIDGED` with 0 misses, 0 `Unable to resolve action`, 0 `SpawnEntity`/`UpdateProjectiles` NREs, 0 watchdog exits.

## Necromancy 0.27.0 — 2026-12-02

- T-076: Raised minions now emerge from underground instead of popping in out of thin air. A view-only `OnLateUpdate` offset reverses the Crucible entry descent curve (fast rise from `-depth` easing smoothly to `0`, default `1.2s`, dynamic depth from renderer bounds clamped to `1.8..4.2m`, fallback `2.4m`) while simulation pauses minion AI via `FindEntranceAi` (`AiControllerComponent.IsDisabled`) and sets `DamageResolverComponent.IgnoreDamage` for the fixed simulation duration (`DurationRaw`) so co-op clients stay deterministic.
- T-076: Clones `enterCrucibleMelt` decals, mist/mud/flesh particles and Wwise audio with timeline/animator components stripped and materials privatized, defaulting to a spectral purple-blue tint (`ghost`; configurable `ghost` / `original` / `off`). Skips minions with a dedicated Boss entrance (foot Echo Knight) and never re-triggers on minion teleports. New `NRFWNecromancy` preferences: `minion_rise_enabled`, `minion_rise_duration_seconds` (`0.3..4.0`), `minion_rise_pause_ai`, `minion_rise_vfx`.
- T-076: `NecromancyBossRuneTests` 168/168; `NecromancyLookTests` 115/115; `NecromancyHookAudit` passes with 35 hooks unchanged and zero unstripping stubs. Play-tested on `0.26.6-t076.1` (`66f9be2`): paired `rise sim`/`rise visual` cycles (`vfx=ghost sound=True`), Echo Knight `rise SKIP reason=boss-entrance`, no teleport re-triggers, zero `rise` errors.

## Crucible Unlock 0.11.5 — 2026-12-02

- T-070: A small corner label shows which build is running: `NRFW 公开版 <version> · <commit>` (plus `· dirty` / `· 测试版`; red with `[混装]` when excavation-line plugins are mixed in). Turn it off with `show_version_label` in MelonPreferences. Logs `[version-label] enabled|shown`. No gameplay change. Not play-tested yet.

## Crucible Unlock 0.11.4 · Necromancy 0.26.6 · Bowgun Audio Sync 0.3.4 — 2026-12-02

- T-067: Every core plugin prints one `[nrfw-build] plugin=… version=… line=… branch=… commit=… dirty=… built=…` line at the very start of `OnInitializeMelon`, so a log always shows which build was loaded. The build injects `GitDirty`, `BuildTimeUtc` and `NrfwLine` (public or excavation, from an explicit override, the branch name or Git ancestry) next to `GitBranch`/`GitCommit`, and the version now comes from the csproj `Version` only (one generated constant feeds `MelonInfo` and all log lines). A read-only metadata scan of `Mods\` warns when public-line and excavation-line plugins are mixed; it never changes behaviour. No gameplay change.
- T-067: `tools/playtest-ticket-check.ps1` decides per plugin from the banner commit (a ticket counts when its merge commit or the merged branch tip is an ancestor of the build), keeps the version logic for plugins without a banner, adds `-Ref`, runs under Windows PowerShell 5.1, and treats startup-only sessions as not verifiable. `NrfwBuildInfoTests` and a 10-case checker regression run in `verify-local.ps1` and CI.
- T-066: New test-install tooling (no plugin change): `tools/nrfw-install.ps1` (whole-set install per game copy with backup, slot guard, state file and rollback), `tools/nrfw-status.ps1` (both copies side by side) and `tools/nrfw-excavation-copy.ps1` (excavation copy in a Steam-library layout). See BUILD.md. Not play-tested yet.
## Crucible Unlock 0.11.3 — 2026-12-02

- T-043: The Third and Fourth Crucible statues can be offered in online worlds again. Readiness used to require that the Frame's private playlist (and, for the Third Crucible, the 14 restored enemies' NPC assets) be the very objects the plugin added at `InitializeContentSystem.OnInit`, plus local Unity views being ready. Online, native `Frame.Serialize` → `MoonOverrideSerialize` and snapshot `Frame.Deserialize` rebuild the Frame's dynamic assets as equal copies, so the pointer checks never passed and the entries waited forever (`WAIT current Frame …`). Readiness is now decided from the current Frame's content only, by GUID and field values (`TrialFrameReadinessPolicy`, `TrialFrameContent`): absent or mismatching content still fails closed, the vanilla Third/Fourth playlists are never let through, and simulation code no longer reads view readiness or object pointers. Restored-enemy view repairs match their owners by GUID and content as well.
- T-043: OnInit adopts an existing private playlist with equal content, and runs an `ONLINE-COPY CHECK` that round-trips the private assets through the game's own asset serializer; a failure other than the `Path` field closes that trial for the game on every Frame. Errors fail only the current call (no latches); OnInit state is re-decided every game; view failures stop only view code. Log `[third-entry]/[fourth-entry] READY (content) … digest=…` (both players' digests must match), `WAIT (absent)`, `FOREIGN …`.
- T-043: `RuntimePolicyTests` 86 Frame-content readiness checks and 17 restored-enemy owner checks; the third/fourth entry, runtime, spawning and `EnemyRestorationRuntime` actual-source suites updated; `ThirdTrialHookAudit` walks the simulation call graph and fails on view readiness, pointer identity, process collections or latch writes. All online players need the same Crucible Unlock and Necromancy versions; a guest without the mod is not supported. Not play-tested yet.

## Crucible Unlock 0.11.2 — 2026-12-02

- T-042: Fixes the "Impossible shuffle, index out of range. 0, 0" exception storm that quit the game right after a statue offering. The run's `FloorTypeShuffler` tables are shared by the whole session, and for every specific playlist entry native `FinishGenerating` calls `TryRemoveChunk` on the shared table without refilling it. Offering Second → First → Second therefore emptied the Reward table, the next random read threw on every verified frame, and the game's exception watchdog quit (solo as well; nothing is saved, a restart clears it). A postfix on `InfiniteDungeonDirector.SelectNextPlaylist` (`Priority.Last`, after the Third/Fourth Crucible playlist swaps) now heals the table before each generation: empty tables and tables of floor types the coming playlist names specifically are compacted out of the shuffler (native rebuilds them from the floor pool on the next random read), and out-of-range read indices are reset. It only reads and writes Frame memory, never latches off, and skips a single generation on any error. Log `[floor-shuffler] HEALED …` / `SKIPPED …`.
- T-042: Player limit for statue offerings (maintainer request). A prefix on `MakeCrucibleOfferingActionData.Execute` refuses the offering while the run director is generating or resetting, while another player is in an active run, or while another player stands inside the Crucible area and the offerer does not. The altar prompt is hidden and the game's own "run already in progress" hint is shown. Log `[offer-gate] REFUSED …` / `ALLOWED …` (with `offererArea`, which play-testing must check).
- T-042: `RuntimePolicyTests` gains 42 floor-shuffler policy checks, 35 native shuffler model checks (the Second → First → Second `0, 0` and First → Third → First `8, 3` crashes reproduce without the heal; 600 alternating generations stay crash-free and bounded with it) and 26 offering-gate checks; `PlayerConfigurationTests` 27/27; `ThirdTrialHookAudit` covers the three new hooks and 18 native APIs. All online players need the same Crucible Unlock version. Not play-tested yet.

## Crucible Unlock 0.11.1 — 2026-12-02

- T-048: In the Second Crucible, floor 6 (behind the checkpoint) is the Riven Twins again instead of a second plagued Darak. All seven Boss floors share one arena chunk, and native `InfiniteDungeonDirector.UpdateStreaming` gives that chunk's bucket to the first entry using it from `CompletedFloors - 1` on. In an online run the floor just cleared was not yet counted when the next floor streamed in, so floor 6's window started at floor 4. The room-reuse repair now keeps the current entry's content whenever any earlier entry uses the same chunk (before, only the directly previous entry was compared, and the checkpoint broke that).
- T-048: `RuntimePolicyTests` room-reuse cases follow the shipped playlist layout (52 checks); with the old rule restored the floor-6 case fails. Not play-tested yet.

## Necromancy 0.26.5 — 2026-12-02

- T-048: Fixes the "Unstable environment, too many exceptions, terminating build" quit after Boss fights with raised minions. The minion ghost effects are parented under minion bones; once a minion has been hit, native `GibSystem` keeps every bone transform in `m_allBones`, and destroying the effects left dead transforms there, so every later melee hit on that minion threw a `NullReferenceException` in `GibSystem.MarkWound`. A long fight produced enough of them per second for the game's problem watchdog to quit after 15 s. The plugin now removes the effect transforms (and any already dead entries) from every `GibSystem` that holds them before destroying the effects. Log line `look vfx GIB-FORGET … removed= alreadyDead=`.
- T-048: `NecromancyLookTests` 6 new cases (115 total). Not play-tested yet.

## Crucible Unlock 0.11.0 — 2026-12-01

- T-040: Reworked the Third Crucible from 10 single-enemy rooms into **7 dual-enemy combat rooms + 1 native reward room** (8 playlist entries, 81 spawners) without stacking extra floors. Each room deterministically pairs two complementary enemies across `SpawnerGuids` (even/odd index split).
- T-040: Restored **4 additional unreleased enemies** alongside the 10 existing restored enemies (= **14 restored profiles** total): `inquisitor_staff` (staff ranged/blink inquisitor in official `inquisitorViewData` robes, bandit-5 voice pool fallback), `duelist_rapier` (`npcDuelist` + `risenRapierData` + exclusive duelist armor set), `cave_greathammer` (`npcTempEnemyCaves` + `enemyGreatHammerDData` + exclusive `brokenVows` armor set), and non-humanoid `brute_female` (`DONT_USE_npcBruteFemale`, `GenericNpcEntityData` / `GenericBossAiControllerData` / `NpcGenericData` / `GenericNpcEntityView`, native `femaleBrute` 568-WEM voice pool).
- T-040: Added `is_generic` non-humanoid support across `EnemyRestorationCatalog`, `EnemyRestorationNativeBackend`, `EnemyRestorationViews` (`GenericNpcEntityView` root + empty/null `ViewConfigs` guard), `EnemyRestorationOwnerScope`, `EnemyRestorationAudioDiagnostics`, and `ThirdTrialStorageBackend` (`AiControllerData.CreateBehaviorTree`), plus 64-bit spawn logging masks in `ThirdTrialSpawning`.
- T-040: Documented the 7-room dual-enemy table in `README.md` and `README.zh-CN.md`. Offline builds, all managed regression suites, `ThirdTrialHookAudit`, `RitualViewJitAudit`, and the 14-profile/7-room binding validator passed (`verify-local.ps1` and `verify-third-trial.ps1`); not yet play-tested.

## Necromancy 0.26.4 — 2026-12-01

- T-037: A raised minion that has sunk into the ground is lifted back onto the floor. A minion more than 1 m below its owner, with no floor under its feet but a floor a little above it (looked for from at most 1 m above the owner), is moved onto that floor; a minion standing on a real lower floor (stairs, a slope, under a bridge) is left alone. The check reads only simulation state and is stateless, and like the T-035 landing it runs only in a local (offline) game. Setting `minion_sink_correction` (default on; `false` = vanilla). Log line `minion SINK lifted … rise= dyBefore=`.
- T-037: Diagnostic `minion SINK` lines (gated by `minion_follow_diagnostics`, at most 400 per session): floor probes above and at a minion more than 1 m below its owner, and the navmesh tracker's first / last on-navmesh heights.
- T-037: `NecromancyBossRuneTests` 3 new cases; `NecromancyHookAudit` checks `RaisedMinionComponent.LastCheckedPosition` and the tracker's `FirstPosOnNavmesh` / `LastPosOnNavmesh` offsets. Why the False Ones greatsword minion sank is not known yet, and the correction has not fired in play: the minion did not sink again in the playtest of `0.25.0-combo.t035-t036-t037.2`, and no wrong lift was logged.
## Necromancy 0.26.3 — 2026-12-01

- T-036: Every raised minion re-picks its navmesh after changing area (into or out of a trial, through a portal), so it walks after its owner again instead of only catching up by stuck / far teleports. Before, only Boss rune minions did (T-016); the native world enemies that Raise Minion now brings back keep `NavMeshDynamicSearch=false` from their AI asset and stayed bound to the old area's navmesh. New setting `minion_nav_dynamic_search` (default on; `false` = the raised enemy's vanilla AI setting); `boss_minion_nav_dynamic_search` still covers Boss rune minions only. Co-op safe mode does the same (frame data and configuration only), and the new setting is part of the `coop-sync config` digest.
- T-036: Log lines `minion NAV dynamic-search ON` / `minion NAV rebind … navIndex=old->new` (the `boss-minion NAV` prefix is now `minion NAV`); `minion FOLLOW` adds `nav=` / `ownerNav=`.
- T-036: `NecromancyBossRuneTests` 5 new cases. Play-tested on `0.25.0-combo.t035-t036-t037.2`: after a ~1950 m area change all three raised minions rebound within 0.15 s and walked again.
## Necromancy 0.26.0 — 2026-12-01

- T-032: Co-op sync safe mode, round 1. In an online session (`coop_sync`, default `auto`; `on` forces it, `off` keeps the old logic) the plugin writes to the simulation only what follows from frame data, assets and configuration, so that two players with the same plugin version and settings compute the same frames. Offline worlds behave as in 0.25.0.
- T-032: In safe mode gesture reactions and the Boss entrance apply to any player's minions instead of only the local hero's; the stuck-teleport hold uses a per-frame rule; `pick: cycle` is treated as `random`. Minion lifetime, spacing rings, assist teleport, Boss follow teleport and idle follow, per-profile values, Eleanor's shelf top-up and restock rows, the Gold-to-White Codex change, grants and the fourth-trial chest Codex are off; each logs one `coop-sync SKIP` line.
- T-032: Log lines for comparing two players' logs: `coop-sync session`, `coop-sync config` (digests of the settings, the rune table and the reaction table), `coop-sync FP` (a fingerprint of minion and hero state every 300 verified frames), `coop-sync DESYNC counter` and `coop-sync assets`.
- T-032: Not play-tested, alone or with two players. Whether the game's servers run a simulation of their own is unknown; if they do, two modded players cannot stay in sync.
- T-032: `NecromancyReactionTests` 58 cases; `NecromancyHookAudit` checks the session and frame getters the safe mode reads.

## Necromancy 0.25.0 — 2026-12-01

- T-030: The Necromancy Codex is found in the fourth trial's final reward chest (the special chest of the reward room after the Broken Vow), White, with Warrick and the Echo Knight socketed, once per character. The plugin adds it to the chest's own inventory right after the native `LinkedContainerData.Interact` has generated the chest loot, only when the run's source playlist is CrucibleUnlock's private fourth-trial playlist; the shared loot source asset is not edited, so the second trial's reward room is unchanged. `granted_boss_runes` records `character:@codex-chest` once the Codex has left the chest; a Codex left behind is offered again on the next clear. Setting `codex_in_fourth_trial_chest` (default on).
- T-030: The straight-to-bag Codex grant on entering the world is off by default (`codex_auto_grant`, default off; `boss_tome_character` only matters with it on). A Codex already in a bag is kept.
- T-030: `NecromancyBossRuneTests` 152 cases; `NecromancyHookAudit` checks the new hook and callback, `LootContainerComponent.Roll` and the container / dungeon calls.

## Necromancy 0.24.1 — 2026-12-01

- T-029 restores the original left-hand `castWall` animation for Raise Minion, Revive, and standard Boss summon runes. The Echo Knight rune keeps its dedicated entrance.
- The offline input metadata audit reports its PE checks without computing DLL hashes.

## Build infrastructure — 2026-12-01

- T-019: `NRFWMods.sln` builds all 32 projects; `Directory.Build.props` holds the shared compile settings and stamps `GitBranch` / `GitCommit` assembly metadata. `verify-local.ps1` finds `./.dotnet/dotnet.exe` by itself and no longer runs the release-package hash gate. `.github/workflows/ci.yml` runs the 24 vendor-free test suites on pushes to `main` and on pull requests. `RitualTemplateDiscoveryTests` and `ThirdTrialPresentationTests` compile again (they lacked `FourthTrialPolicy.cs` since T-027).

## Necromancy 0.24.0 — 2026-12-01

- T-013: Per-summon minion behavior profiles. A profile (by rank or NPC GUID override) sets follow, teleport and stuck-hold behavior per summon; `stuck=` modes `offfollow` (default), `never` and `vanilla`. Reaction rules can match `profile:` names.
- T-013: Spacing rings (`minion_spacing`, default on): each minion of one owner gets its own formation ring from its personal `spacing` radius (default Boss 1.5, giant 1.2, elite 0.8, others 0.5 m); rings only pull inward, never push a minion into a wall.
- T-013: Assist teleport (`minion_assist_teleport`, default on): when the owner enters combat with no minion within `minion_assist_radius` (6 m), the nearest idle minion is pulled over through the native far-teleport branch; if all minions are fighting, one is pulled only when the owner's health is below `minion_assist_health_ratio` (0.5). Cooldown `minion_assist_cooldown_seconds` (6 s).
- T-013: `NecromancyProfileTests` 29 cases; `NecromancyHookAudit` checks the new callback signatures, `HeroComponent.get_IsSelfInCombat` and `HealthComponent` amount getters.
## Necromancy 0.23.0 — 2026-12-01

- T-025: Boss summon runes are sold by Eleanor instead of being granted loose (the old loose grant only raised pickup notices and never reached the bag). Her restock tables carry one of each rune, and her existing shelves are topped up when the hero enters the world; a bought rune is restocked on the next entry.
- T-025: `boss_runes_any_weapon` (default on) makes Boss runes fit every real weapon class (shields, lanterns and torches stay out). In Eleanor's rune screen the Tome of Healing and the Necromancy Codex also accept Boss runes and the three necromancy runes: the unique-weapon lock and the weapon-class list filter are lifted for these two items only.
- T-025: The Necromancy Codex and the Boss tome are granted as White items; an older Gold Codex in the bag is turned White with the native `EnchantmentsAPI.TryChangeItemRarity`.
- T-025: Late view hooks (Boss names, Codex parry, rune screen) are installed once at the main menu and never during a world load. Installing them about one second into a world load crashed the game (`0xc000001d` at `StatsComponent.GetStat+5`) while the simulation thread sat in another plugin's detour trampoline. Entering a world within 8 seconds of start skips them for that run (`late hooks SKIPPED`).
- T-025: Registered Boss runes and the Codex are entered in `InventoryHelper.s_hierarchicalItemTypeMap`; without an entry the vendor, bag and compendium sorters threw `KeyNotFoundException` and Eleanor's buy page stayed empty once a Boss rune was on her shelf.
- T-025: Every Boss rune wrapper gets its own `ItemNameMsg` (tooltips showed `RAISEMINION(CLONE)`), and the 21 runes carry the maintainer's Chinese names and two-line descriptions (flavor line + effect line). `NecromancyBossRuneTests` 140 cases; `NecromancyHookAudit` adds checks for the shelf top-up, main-menu hook install, item order map, rarity change and name messages.
- Known: unsold Boss runes are saved on Eleanor's shelves in the world save. A build without this change (or with a rune disabled) shows her buy page empty until the runes are sold or the build is restored.
## Necromancy 0.22.1 — 2026-12-01

- T-028: The Boss-summon entrance (T-018) now really pauses the minion's AI. Boss `AiControllerComponent` lives on the controller entity referenced by `PawnComponent.ControllerRef` (offset 0x0), not on the pawn, so the old pawn-only lookup never found it (`aiPaused=False` on every entrance). The lookup now tries the controller first, falls back to the pawn, logs the reason on a miss, and restores the exact entity it paused.
- T-028: Component access uses the non-generic `ComponentTypeId` index + `FrameBase.Has/GetPointer` path, self-checked against `Has<AiControllerComponent>`. `NecromancyBossRuneTests` adds 9 lookup cases (132 total); `NecromancyHookAudit` checks `PawnComponent.ControllerRef @0x0` and bans generic instantiations over `PawnComponent`.
## Crucible Unlock 0.10.0 — 2026-11-30

- T-027: Broken Vow (`executioner`) completeness: `IsBoss` set before content init (fixes camera distance, soft-lock weight, parry presentation, line-of-sight and damage resolution), Boss name bar shows the Broken Vow localized name instead of Falstead Darak, HP ×1.75, damage +15%, buildup threshold ×2, poise defense +1.0, poise damage +0.5, Warrick-style safe arena bounds and the `ExecutionerDefeated` world event flag.
- T-027: Broken Vow AI restoration: ranged retaliation (5 ranged hits within 15 m), punishes healing, third Shield Bash B segment can fire, 3 unmounted body attacks and 2 unmounted Bulwark Shield attacks wired in, shieldless phase-2 teleport/combos restored, re-shield requires a living detached shield, one-time 60% HP taunt.
- T-027: Fourth Crucible direct entry: runtime-only remap (no save or game file changes) of the fourth statue to a private one-floor BossRush route (Broken Vow fight + native reward room), reusing BossRush progression, trace drop and echo cap repairs, with ritual offering animation and teleport at the fourth bowl. Not yet play-tested.

## Necromancy 0.22.0 — 2026-11-29

- T-023: Added the off-hand weapon **死灵法典 / Necromancy Codex** (`necromancyCodex`), cloned from `tomeOfHealing` (`WeaponStaticData` + 5 `InstanceDataStorage` tables + `RuntimeArmament` with slot 0 Heal removed so slots 1/4 are open and slots 2/3 carry pre-socketed Warrick and Echo Knight summon runes).
- T-023: Added custom `512x512` PNG icon loading (`UserData/NRFWNecromancyBossRunes/necromancy_codex.png`), deep-cloned `HeroItemDataAsset.ItemNameMsg` localized title, and `ViewsLookup` prefab/audio mapping.
- T-023: Added deferred `ParryActionView.OnStartView` repair for `tomeOfHealingView.prefab`'s broken `FieldID=0` `MoonReference<MoonAnimator>` links on `actions/parry`, restoring right-hand codex parry swing animation.
- T-023: Added `@codex` grant support (retaining `@tome` compatibility) and updated `NecromancyBossRuneTests` (123 cases) + `NecromancyHookAudit` (30 hooks).

## Necromancy 0.21.0 — 2026-11-29

- T-017: Reworked raised minion appearance to restrained ghostly-green / dark-ash corpse materials paired with skeletal black-green smoke, sparse ghostly-green wisp embers, and upward-drifting fine dust motes cloned from `PlaguePlasmaBoneParticles.prefab` (revived corpses use muted dark slate-teal; all 21 T-024 Boss runes use the dedicated `boss` profile with scaled VFX).
- T-017: Stopped minion blood buildup (`CharacterBloodAmount.AddBlood`) and disabled static `forsaken/baseDecalDeferredBloodExperimental` blood decals when `blood = off`, restoring all modified materials, property blocks, decals, and VFX clones cleanly on `RemoveTintEffect`, minion death, view recycling, or hot reload.
- T-017: Cleared stock `RaisedMinionVisualEffect` whole-renderer purple `MaterialPropertyBlock` before applying ghost materials and on restore; scanned all active child renderers (`GetComponentsInChildren<Renderer>(false)`) alongside `m_renderers` to cover humanoid dynamic equipment and Boss weapons while preserving unrelated trail/VFX property blocks; pre-filled `m_renderers` when `CharacterAvatarView.ModelGroup == null` to eliminate `CollectRenderers` NRE; tracked native `RaisedMinionVisualEffect` components without premature 5 s eviction.
- T-017: Added hot-reloadable configuration in `UserData/NRFWNecromancyLook.cfg` (`look = ghost|stock`, `blood = off|on`, `vfx = on|off`, `refresh_seconds`, per-profile `raise`/`revive`/`boss` material and particle parameters) and an automatic IL unstripping-stub scanner in `NecromancyHookAudit`.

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
