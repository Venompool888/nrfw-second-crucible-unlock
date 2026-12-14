# Version history

## Crucible Unlock 0.11.5 — 2026-12-15 (excavation line)

- **T-185** ([PR #343](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/343), merge `bf88434`): Added external Fourth Trial opening Boss configuration (`UserData/NRFWFourthTrial.json`, `schema_version = 2`), generic encounter base (`BossRoomEncounterPolicy` / `BossRoomEncounterRuntime`, `FourthTrialCustomBossRepair`, same-arena `BossC` `RoomReusePolicy`, multi-member `BossTraceDropRepair`), and cross-plugin `CrucibleUnlock.FourthTrialBossApi` v1 in `CrucibleUnlock` (`0.11.5`) on the `excavation` line:
  - Defaults `enable_fourth_keepers = true` on excavation to `preset = "winged_mother"` + `include_broken_vow = true` (Floor 1 Winged Mother -> Floor 2 Broken Vow -> Reward Room) with safe one-time migration of untouched legacy v1 `"keepers"` defaults, while preserving full `T-186` Keepers council coexistence (`preset = "keepers"`), `broken_vow`, 6 native BossRush presets (`warrick`, `bloated_warrick`, `darak`, `plagued_darak`, `riven_twins`, `echo_knight`), and `custom` 1–4 member encounters.
  - Verified with full 20-plugin `verify-excavation.ps1` + `ExcavationIcfAudit` (`plugins=20 passed=24 failures=0`), `RuntimePolicyTests` (36 config/API + 32 encounter checks), `PlayerConfigurationTests` (28/28), `ThirdTrialRuntimeTests` (466), `FourthKeepersCombatTests` (263), `ThirdTrialHookAudit`, privacy scan (0 hits), and live `combo/excavation-20261215-2` playtest confirmation.

## NRFW Darak Dual Boss 0.1.0 — 2026-12-15 (excavation line)

- **T-183** ([PR #338](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/338), merge `65b5379`): Added standalone offline overlay plugin `NRFWDarakDualBoss.dll` (`0.1.0`) on the `excavation` line restoring Falstead Darak Phase-2's severed head (`npcDarakMutantHead`, `3446874345664778689`) as an active dual-boss combatant across Sewer, Crucible Floor 4, and World Plague Outbreak encounters:
  - Clones shipped QDB donor assets cleanly into 7 private `AssetGuidType.DynamicExplicit` assets (`0xC000543138330001..0006, 0008`) registered in `FrameVerified.DynamicAssetDB` (proactively warmed via verified-only `EndOfFrameSystem.Update` + in-flight predicted bridge) and `InstanceDataStorageSystem`: restores `CollisionShapeConfig` + target-lockable `DamageReceiversConfigs` (`IsBoss = true`, `Immovable = false`, `60m` bounds/vision, `darakMutantCharCtrlData`), `380°/s` zero-skating turning (`MainCombatSpeed = 0`, `AcceptanceDist = 100m`, `RootMotionStretchMode.None`, `BalanceCurve.CreateSingleValueCurve(FP._1)`), and replaces the untextured placeholder puddle VFX with `plagueBearLaserPoisonPuddleViewData` (`1585211975892662442`) + `ExplicitPivot` `TerrainCheckHeight = (-2.0, +1.0)`.
  - Restores an expanded zero-dead-zone 9-move tactical moveset (double-swipe combo, 3/5-orb predictive `PrivateHeadSludgeOrbGuid` Plague spit volley, heal-punish, anti-kite, hit retaliation, execute leap, pressure/pursuit leaps up to `60m`, `PrivateHeadEruptionRingGuid` slam shockwave, `tentaclePopupEntityData` ambush, and `RangedRetaliationConfig`), dual Boss HUD (`MultipleHealthBarsForMultipleBossesStrategy`, localized ZH-Hans/ZH-Hant/EN severed-head name, `SetElementsCount` ghost-bar trim, single-bar reset restoration), `IsMainBossProxy = true` true dual-boss completion + survivor `+15%` enrage (`1.28x` head / `1.10x` mutant action speed-up), `CrucibleTrace` duplicate suppression, and 21 curated `Character`-bank 3D Wwise audio cues via private child `SoundHost`.
  - Verified with `DarakDualBossTests` (427/427), `DarakDualBossHookAudit` (20 hook targets, 88 APIs, 23 offsets, 331 interop calls, 0 stubs), `ExcavationIcfAudit` (`icfHooks=16 icfViol=0 stubs=0`), full `verify-excavation.ps1`, privacy scan (0 hits), and Crucible Floor 4 live playtest on `combo/excavation-20261215-1` (`26-12-15_2-5-28.log`: 0 errors, normal exit, full dual HUD + 3D audio + multi-pattern combat + floor clear verified).

## Crucible Unlock 0.11.4 — 2026-12-14 (excavation line)

- **T-181** ([PR #334](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/334), merge `d1d50a5`): Restored the original fisherman body (`bruiserDeadTideVariantBase` / `fishermanBruiserAvatar` / `fishermanBruiser_Material`) for Third Trial Room 7-1 `dead_tide_bruiser` in `CrucibleUnlock` (`0.11.4`) on the `excavation` line:
  - Added read-only preview extraction (`EnemyRestorationDeadTideBruiserPolicy`, `EnemyRestorationDeadTideBruiserRepair`, `restore_dead_tide_bruiser_body` config toggle defaulting to `true`) with 36 secondary bag/tube/hat/string proxy bones while preserving GreatAxe, `69/69` `MoonSoundHost` repair, disabled crab spawn, and instance-level local fallback (never calling `EnemyRestorationRuntime.Fail()`).
  - Swaps single-mesh bodies in-place onto the active host `heavyBruiserBandit_MDL` `SkinnedMeshRenderer` (skipping inactive `heavyBruiserBandit_DMS`), promotes `UnityEngine.Animator.cullingMode` to `AlwaysAnimate` while invalidating `MoonAnimator` visibility cache to prevent T-pose culling freeze, keeps dying/dead corpses restored while `activeInHierarchy`, and sanitizes child `GibSystem` (`ResetAndClear()` + null `m_skin` prune) strictly before restoring host mesh/bones and destroying proxy bones on pool return/revert.
  - Verified with `EnemyRestorationDeadTideBruiserTests` (77/77), `EnemyRestorationBruiserBodyTests` (79/79), full 19-plugin `verify-excavation.ps1` + `ExcavationIcfAudit` (`plugins=19 passed=23 failures=0`), independent `@verifier` review PASS, privacy scan (0 hits), and `combo/excavation-20261214-4` playtest confirmation (`result=restored; reason=rig_remapped_ok(proxy=36)`, 0 `GibSystem`/bruiser errors).

## Crucible Unlock 0.11.3 — 2026-12-14 (excavation line)

- **T-180** ([PR #333](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/333), merge `ff83061`): Restored the original red-robe body (`bruiserInquisitorVariantViewBase` / `inquisitorBruiserAvatar` / `inquisitorBruiser_Material`) for Third Trial Room 3-1 `inquisitor_bruiser` in `CrucibleUnlock` (`0.11.3`) on the `excavation` line:
  - Added read-only preview extraction (`EnemyRestorationBruiserBodyPolicy`, `EnemyRestorationBruiserBodyRepair`, `restore_inquisitor_bruiser_body` config toggle defaulting to `true`) with 33 secondary cloth/tentacle proxy bones and instance-level local fallback (never calling `EnemyRestorationRuntime.Fail()`).
  - Swaps single-mesh bodies in-place onto the active host `body_MDL` `SkinnedMeshRenderer` (skipping inactive `body_DMS`), promotes `UnityEngine.Animator.cullingMode` to `AlwaysAnimate` while invalidating `MoonAnimator` visibility cache to prevent T-pose culling freeze, keeps dying/dead corpses restored while `activeInHierarchy`, and sanitizes child `GibSystem` (`ResetAndClear()` + null `m_skin` prune) strictly before restoring host mesh/bones and destroying proxy bones on pool return/revert.
  - Verified with `EnemyRestorationBruiserBodyTests` (79/79), full 19-plugin `verify-excavation.ps1` + `ExcavationIcfAudit` (`plugins=19 passed=23 failures=0`), independent `@verifier` review PASS, privacy scan (0 hits), and `combo/excavation-20261214-4` playtest confirmation (`result=restored; reason=rig_remapped_ok(proxy=33)`, 0 `GibSystem`/bruiser errors).

## Crucible Unlock 0.11.2 — 2026-12-13 (excavation line)

- **T-186** ([PR #344](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/344), merge `15f0ca2`): Integrated and polished the offline Fourth Trial Keepers council encounter (`BossRoomEncounterRuntime`, `FourthKeepersRuntime`, `KeepersBossConfigRepair`, `KeepersCharacterViews`) in `CrucibleUnlock` (`0.11.2`) on the `excavation` line:
  - Added Phase-2 greatsword grab opening and paired sword-shield throw-relay handoff (`FourthKeepersCoordination`, `FourthKeepersMoves`, `BossRoomGround`) with safe solo-keeper fallback when landing geometry is unsafe or the partner falls.
  - Restored directional paired blink animation (`FourthKeepersBlink`, `EnemyRestorationReactionViews` right-blink clip preload/clone fallback), sword-shield 11-attack Wwise audio cues & straight-sword impact switch (`FourthKeeperCues`, `FourthKeeperBlade`), portal/grab VFX (`FourthKeeperEffects`), and dash afterimages (`FourthKeepersPresentation`), plus `FourthKeepersCombatTests` and expanded `RuntimePolicyTests` / `ThirdTrialRuntimeTests` / `EnemyRestorationReactionViewsTests` / `PlayerConfigurationTests`.
  - Verified with full `verify-excavation.ps1` + `ExcavationIcfAudit` (`plugins=19 passed=23 failures=0`), independent code review (0 High), and privacy scan (0 hits).

## Crucible Unlock 0.11.1 — 2026-12-13 (excavation line)

- **T-090** ([PR #157](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/157), merge `5a4bd5f`): Ported `T-077` Round 1 (`498900f`) to the `excavation` line: added the 5 `inquisitor_staff` spell actions whose `SpawnEntityEvents.entityToSpawn` prototypes were stripped from build `22928553` (`3356984145834573191`, `1551878732143769872`, `276077059702575896`, `1980494871944493826`, `231513580776679527`) to `blocked_actions` in `research/enemy-restoration/bindings.json`, preventing the `ActionData.SpawnEntity` `NullReferenceException` watchdog crash in Third Trial Room 2 (`inquisitor_staff`). Verified with `CrucibleUnlock` Release build, `EnemyRestorationTests`, `TownEconomyTests`, and `verify-excavation.ps1`.

## NRFW Town Economy 0.1.4 — 2026-12-13 (excavation line)

- **T-182** ([PR #336](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/336), merge `10907ed`): Fixed the Sacrament world-entry `VendorUpgradeActivityDirector.Update` `NullReferenceException` storm (`0xc0000409` watchdog crash ~18 s after load) caused by `PatchVendorUpgradeDirector` setting `CachedActivityIdx = null` during `EndOfFrame.LateInit` (after `FrameWriteGate` waited for `NRFWExcavationMode` ready). Replaced nulling with eager `ActivityAPI.GetActivityIdx(f, actRef)` resolution (validating index `0`, `-1` fallback on miss/exception), writing `CachedActivityIdx` before `UpgradeLevels`, and refreshing/repairing `CachedActivityIdx` on idempotent reloads. Playtest-verified on `combo/excavation-20261213-2` (`26-12-13_16-15-19.log`: 10/10 Sacrament vendors resolved valid non-negative `cachedIdx`, 0 `VendorUpgradeActivityDirector.Update` NREs).

## NRFW Necromancy 0.26.8 — 2026-12-07 (excavation line)

- **T-170** ([PR #313](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/313), merge `13cb8285`): Ported `T-169` to the `excavation` line: embedded all 21 Boss summon rune icons and the `Necromancy Codex` icon (`512×512` RGBA PNGs under `src/Necromancy/Icons/`, including 13 freshly redrawn icons referenced against enhanced-lighting 3D Archive model captures) directly into `NRFWNecromancy.dll`, keeping `UserData/NRFWNecromancyBossRunes/` as an optional disk override before falling back to `Necromancy.Icons.<file>` while preserving `ResolverViews` view retirement. Verified with `nrfw-verify-plugin.ps1 -Plugin Necromancy`, PE manifest resource check (22/22 embedded), and full 19-plugin `verify-excavation.ps1` + `ExcavationIcfAudit` (`plugins=19 passed=23 failures=0`).

## NRFW Exotics 0.1.2 — 2026-12-06 (excavation line)

- **T-153** ([PR #282](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/282), merge `8fb04600`): Restored the offhand grappling hook **Jaw Gutter** (`jawGutter`, QDB `991199166842806880`, `offHanded/hooks` / `HeroPlagueWhipView`) in `NRFWExotics` (`0.1.2`) on the `excavation` line:
  - Implemented bidirectional **Jaw Hookshot** (`HookshotActionGuid`, 20 Focus): 12m forward cone targeting via `AiUtils.ExistsAlive` + `AiUtils.AreEnemies`, pulling normal/elite/critter enemies to `EnemyStopDistanceMeters` and grappling the hero to Boss/Giant/PlotEnemy targets at `BossStopDistanceMeters`, clamped with `NavMeshAPI.TryGetNavMeshPosition` / `Physics.TryProjectToFloor` and paired with `DamageAPI.RequestDamage` + `HeroPlagueWhipView` 3D `hookWeaponRig` / `ropeRibbon` animation (`castLasso` / `pullBackLasso`).
  - Repaired shipped **3D Tentacle & Slam** (`832943044956910865` / `1066877901297556599`, 35 Focus) by redirecting missing spawn prototype `3335164190140140999 -> 1999764700697118155` (`tentaclePopupEntityData`), restoring animation segments/timings, and binding **Lasso Block & Parry** (`lightShieldBlockData` `3789562506794011799` + `SmallShieldParry` `2429117898545971080`).
  - Implemented **Lasso Spin** (`ReflectActionGuid`, 25 Focus): deflects hostile `ProjectileComponent.State == Released` projectiles toward their instigators at `1.25x` velocity (`f.Exists(inst)` guarded) with periodic close-range spin strikes and orbital chain visuals; synced static rune slot flags (`WeaponComponent._RuneSlots_`, `RuneWeaponModificationEvent`) for pre-existing saves, embedded `256×256` carved rune-stone icons (`jaw_gutter_hookshot.png`, `jaw_gutter_spin.png`), added 4 `MelonPreferences` toggles (`enable_jaw_gutter_*`), and applied R6 independent code review hardening (circuit breaker `resetBreaker: false`, active-session `EnsureJawGutterActionViews` retirement & kept-alive `LocalizedMessage`, `IsDrivingRig` idle/block preservation, and `SelectionBlockedItems`/shop gating when disabled).
  - Verified on `0.1.1-t153.6` with `nrfw-verify-plugin.ps1 -Plugin Exotics` (`ExoticsTests: 560/560`, `ExoticsHookAudit: passed=221 failures=0`, 0 stubs), full 19-plugin `nrfw-verify-full.ps1` + `ExcavationIcfAudit` (`plugins=19 passed=23 failures=0`), independent code re-review PASS (0 High / 0 Medium), privacy scan 0 hits, and L3 playtest `26-12-6_15-2-6.log` (0 Melon errors, Focus `20/35/25`, maintainer-approved trunk merge; 2 shipped-prefab `Player.log` notes recorded).

## NRFW Necromancy 0.26.7 — 2026-12-06 (excavation line)

- **T-161** ([PR #291](https://github.com/Venompool888/nrfw-second-crucible-unlock/pull/291), merge `836a4ec2`): Ported `T-139` spawned-minion ally, navigation, attach-shield cleanup, Salute shield toggle, tint inheritance, split overflow, and cross-zone follow fixes to `NRFWNecromancy` (`0.26.7`) on the `excavation` line:
  - Unified child capture via `SpawningAPI.SpawnMinion` postfix (with `AiControllerSystem.OnMinionSpawnedByAction` fallback) covering Broken Vow's detached shield (`executionerShieldView`), multi-generation Siren splits, and Plagued Boomer's 4 exploding worms: switches team (`minion_spawned_allies`), overwrites missing or stale `UseNavDataComponent.navIndex` values (`PlanSpawnedMinion(..., navDiffers)`), copies `RaisedMinionComponent` (preserving green Boss Rune/Raise vs blue Revive tint), enables `EnsureNavDynamic`, and registers `TeleportMinions` / `PendingMinionProfiles`.
  - Replaced the MSVC-inlined `ExecutionerData.AttachShield` hook with `ActionData.UpdateCustomEvents` (`ActionEventId.ExecutionerAttachShield = 667`) pre-attach cleanup (`EntityInstanceData16Component.ShieldMinion` + `MinionComponent.Parent`) and guarded `NpcSpawnerData.DestroyAllSpawnedMinions` solely on `!IsValid || !Has(NpcSpawnerComponent)` so streaming-out real spawners are unaffected.
  - Bound `Salute` (`1098964258206622719`) on Broken Vow (`1859337488004007071`) with `WithMissingDefaults` in-memory supplementation and `ExecutionerInstanceData.ShieldDetached` attach/detach toggling, and enforced a global 5-minion summon cap (`EffectiveBossCount`) without blocking split/child overflow beyond 5.
  - Verified on `0.26.6-t161.3` with `nrfw-verify-plugin.ps1 -Plugin Necromancy` (`Reaction` 59/59, `BossRune` 161/161, `Look` 109/109, `Profile` 32/32, `NecromancyHookAudit` 39 hooks / 565 calls / 0 stubs), full 19-plugin `verify-excavation.ps1` + `ExcavationIcfAudit` (`plugins=19 passed=23 failures=0`), cross-line public `0.27.2-t139.2` playtest (`26-12-6_14-48-17.log`, 0 errors, clean exit), and maintainer-approved trunk merge.

## NRFW Sandbox & Cinema Tools 0.1.1 — 2026-12-06 (excavation line)

- T-162 (PR #294, merge `a510f600`): Fixed the excavation cold/first-launch crash at `coreclr.dll+0x9685a` (`0xc0000005` reading `0x3`, occurring ~7–8 s into startup on MelonLoader frame 1 since T-135 removed `NRFWExcavationHub`):
  - Preloaded `Il2CppMoon.Forsaken.PlayerControllerView` metadata (`PreloadPlayerControllerViewMetadata` via `typeof(PlayerControllerView).GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)`) inside `SandboxToolsMod.OnInitializeMelon()` before `CrucibleUnlock.OnLateInitializeMelon()` installs Harmony detours on parent `EntityView` virtual slots, preventing CoreCLR `GetMethodDescForSlot(0x11)` null dereference during late `MethodTable` loading.
  - Guarded `SandboxToolsMod.OnUpdate()` behind `if (_timeScaleOverrideActive) { UpdateTimeScaleSafety(); }` and marked `UpdateTimeScaleSafety()` with `[MethodImpl(MethodImplOptions.NoInlining)]` so inactive startups do not JIT-compile `UpdateTimeScaleSafety` on frame 1.
  - Added pure PE/IL regression & negative checks in `SandboxToolsHookAudit`.
  - Verified on `0.1.0-t162.1`: `SandboxToolsTests` (`111/111`), `SandboxToolsHookAudit` (`116/116`), `ExcavationIcfAudit` (`plugins=19 passed=23 failures=0`), full 19-plugin `nrfw-verify-full.ps1`, and clean first-launch L3 playtest `26-12-6_13-55-38.log` (`metadata preload: PlayerControllerView ready (methods=304)`, 0 errors, normal exit, maintainer-approved trunk merge).

## NRFW Arsenal 0.1.4 — 2026-12-06 (excavation line)

- T-131 (PR #281, merge `b55d6e8`): Removed temporary buckler live-tuning and per-hit damage telemetry scaffolding from `NRFWArsenal` (`0.1.4`) now that R8–R9 balance defaults are finalized:
  - Deleted `ArsenalBucklerTuning.cs`, `UserData/NRFWBucklerTuning.json` 250ms file creation/polling (`InitLiveTuning`, `PollLiveTuning`), and `OnUiTickTelemetry` frame-loop calls, replacing them with pure compile-time constants in `ArsenalBucklerCatalog` (`RicochetMaxBounces = 7`, `RicochetMaxHitsPerEntity = 3`, Fire-Throw-tier opener/decay/boss/return scales, and `25.0` unarmed fallback).
  - Removed Hook `#15` (`CharacterViewEffects.OnDamageResolved`), `ResolveProxyLayout`, `BoomerangHitContext`/`RecentHitContexts`, and `UserData/NRFWBucklerHits.jsonl` telemetry buffering (`BucklerHooks` returns to `14` contracts; zero per-hit logging overhead or `UserData` tuning files generated at runtime).
  - Verified on `0.1.4`: `ArsenalRuntimeHarnessTests` (`27/27`), `ArsenalTests`, `ArsenalHookAudit` (`402` interop calls, `0` stubs), `ExcavationIcfAudit` (`icfHooks=22 failures=0`), and full 19-plugin `nrfw-verify-full.ps1`.

## NRFW Arsenal 0.1.3 — 2026-12-06 (excavation line)

- T-131 (PR #277, merge `92e5a99`): Aligned `shield_throw` (buckler boomerang throw) damage pipeline and ricochet balance with Fire-Throw-tier scaling and added live JSON tuning hot-reload in `NRFWArsenal` (`0.1.3`) on the `excavation` line:
  - Mainhand weapon damage binding (R8): Rebound `ProjectileComponent.FiringWeaponData` (`+0x28`) via `EquipmentAPI.GetEquippedMainhand(f, proj->InstigatorRef)`, cleared `DamageFlags.IgnoreEntityBaseDamage`, and provided a `25.0` unarmed `BaseDamage` fallback so buckler throws scale cleanly with equipped mainhand weapon stats, hero physical modifiers, and critical multipliers instead of dealing pure poise damage.
  - Fire-Throw-tier ricochet balance & maintainer-confirmed tuning (R9 + `0.1.3` defaults): Upgraded defaults to `RicochetMaxBounces = 7`, `RicochetMaxHitsPerEntity = 3`, `openerScale = 1.20`, `bounceDecayBase = 0.82`, `bounceDecayFloor = 0.24`, `distanceFalloffStart = 2.5m`, `initialDistanceSlope = 0.085`, `ricochetDistanceSlope = 0.045`, `bossScale = 1.00`, `bossReturnScale = 0.60`, `returnSoloScale = 0.75`, `returnPackScale = 0.55`, bounded multiplier `[0.25, 1.35]`, and `basePoiseOffset = 12.0`.
  - Live tuning & optional damage telemetry (`ArsenalBucklerTuning` / `ArsenalBucklerRepair`): Added 250ms JSON hot-reload (`UserData/NRFWBucklerTuning.json`) and Hook `#15` (`CharacterViewEffects.OnDamageResolved`) with per-hit JSONL telemetry (`UserData/NRFWBucklerHits.jsonl`, `LogDamageHits = false` and `LogAllHeroHits = false` by default in release, live-toggleable via `NRFWBucklerTuning.json`).
  - Verified on `0.1.3`: `ArsenalRuntimeHarnessTests` (`28/28`), `ArsenalTests`, `ArsenalHookAudit` (`406` interop calls, `0` stubs), `ExcavationIcfAudit` (`icfHooks=23 failures=0`), R9 playtest `26-12-6_11-28-11.log` (`0` MelonLoader errors, normal exit, `NRFWArsenal.log` verified live config), and maintainer-approved trunk merge.

## NRFW Exotics 0.1.1 — 2026-12-06 (excavation line)

- T-138 (PR #254, merge `0dd06c4`): Restored native-grade unreleased weapon `plagueWhip` (`2232192930848503959`, 「瘟疫之鞭」) in `NRFWExotics` (`0.1.1`) on the `excavation` line:
  - Visuals, mesh & icon: switched view prefab to native readable skinned asset `whipAView.prefab` (`c1aeb66e0db27cf41904f2f7d43647e5` / `whipA_MDL`: 1,724 vertices, 2,494 tris, 32 bind-pose bones), repaired stale `WeaponData` & `Moveset=Katana (6)`, embedded `256×256` transparent coiled-whip icon (`Exotics.Icons.plague_whip.png`), and added complete ZH/EN localization.
  - GPU-skinned Verlet whip physics, floor grounding & action-state gating (`PlagueWhipPhysicsPolicy` / `PlagueWhipSoftRig`): anchored ground height to smoothed hero-foot `Transform3D` (fallback `HeroPelvisJoint`), classified `WhipActionState` (`Sheathed`/`Idle`/`Walking`/`Running`/`Attacking`) gating `lashDrive` and air bend stiffness exclusively to attacks, weighted gravity (`-22.0`), damped upward walk arm-bob velocity without slowing gravity, prevented `IsSheated` nullable circuit-breaker crashes (`TryReadIsSheathed`), and added bounded whip telemetry (`UserData/NRFWExotics_WhipTrace.log` via `enable_plague_whip_telemetry` + 10s summaries in `UserData/NRFWExotics.log`).
  - Innate plague VFX & whip-tip sweet-spot bonus: added `WeaponEnchantments.GetActiveDamageSchool` postfix + `DamageSchool.Plague (7)` prism emitter (`Bone_17`, yieldingly overridden by elemental oils/traits), and coordinated `DamageResolverSystem.ResolveDamage` (`0x5C0C170`) / `PayloadProxyGroup.TryGetProxyOfType` (`0x5DCB8C0`) detour in `PlagueWhipDamage.cs` scaling direct melee damage from `0.90x` (`<= 0.90m`) to `1.55x` (`2.30m`).
  - Armament, collider & compatibility: registered dedicated `plagueWhip` Armament (`plagueSweep` Focus=25, `plagueWhirl`, `plagueStrike`), `weaponColliderBlade` reach box, 4 plague runes & humanoid/bruiser riposte finishers for `WeaponClass.Whip (33)`.
  - Verified on `0.1.1`: `ExoticsTests` (`540/540`), `ExoticsHookAudit` (`passed=201 failures=0`), `ExcavationIcfAudit` (`plugins=19 passed=23 failures=0`), and L3 playtest (`26-12-6_1-47-3.log`, `0` MelonLoader errors, `0` Exotics runtime errors, maintainer-approved merge).

## NRFW Town Economy 0.1.3 — 2026-12-06 (excavation line)

- T-140 (PR #257): Fixed equipped custom rune icons reverting to vanilla placeholders (`skyfallShot`, `*TEMP`, `evade`) on the combat HUD rune wheel in `NRFWTownEconomy` (`0.1.3`). Extended `RuneIconCatalog` with verified `ActionGuid` mappings and `IsOverrideComplete` completion gating across all 18 restored/unreleased runes (11 ShieldRunes, 4 `*TEMP` two-handed runes, 3 prototype spells), and updated `RuneIconOverrideModule` to decouple item vs action tracking and override `Icon` (`IHeroSkillAsset.get_SkillIcon`) across all 9 `ActionDataAsset` subclasses (`MeleeAttackDataBaseAsset`, `RangedAttackDataAsset`, `ChargedMagicActionDataAsset`, `AnimatedActionDataCommonAsset`, `StartLoopEndActionDataAsset`, `BowAttackDataAsset`, `BowMultishotAttackDataAsset`, `ParryActionDataAsset`, `ReturnSpellActionDataAsset`) with hot-unload / `AssetCtx` restore. Verified with `TownEconomyTests` (`906` assertions), `TownEconomyHookAudit` (`117` PE checks, `176` IL2CPP refs, `0` stubs), `ExcavationIcfAudit` (`plugins=19 passed=23 failures=0`), and clean L3 playtest (`26-12-6_0-52-56.log`, `items 18/18, actions 18/18`, 0 errors).

## NRFW Stealth 0.1.3 — 2026-12-05 (excavation line)

- T-136 (PR #251): Fixed the 8x lateral movement slowdown (`~0.1875 m/s` vs native `1.5 m/s`) and 8-frame stutter during auto-sticky wall-sneaking (`AutoSneaking = 0x01`) in `NRFWStealth` (`0.1.3`). While `MovingLeft (2)` / `MovingRight (3)` is active with `SneakSurface.valid` and `AutoSneaking`, `AfterSneakingOnPlayerControllerUpdate` now invokes `StealthPolicy.TryProjectHeroOntoSneakSurface` (after preserving `X` wall-tap handling) to re-project `TransformComponent.RawPosition.XZ` onto the cached wall plane and update `SneakSurface.point.XZ` (guarded by unit-length normal and `<= 1.5 m` drift bounds, zero new Harmony hooks, zero extra raycasts). Verified with `StealthTests` (`17/17`), `StealthHookAudit` (`212/212`), `ExcavationIcfAudit` (`failures=0`), and clean L3 playtest (`26-12-5_22-46-27.log`, 0 errors).

## NRFW Excavation Mode 0.1.3 — 2026-12-05 (excavation line)

- T-127 (PR #232): Permanently removed `NRFWThirdPerson` (`src/ThirdPerson`, `tests/ThirdPersonTests`, `tools/ThirdPersonHookAudit`, `docs/tickets/T-044.md`, and `PlayerCameraMode.ThirdPerson` references in `SandboxTools`), removed `"NRFW Third Person Camera"` from `NRFWExcavationMode` (`0.1.3`) overlay gating, and updated `verify-excavation.ps1`, `.github/workflows/ci.yml`, `NRFWMods.sln`, and `docs/EXCAVATION-BRANCH.md` to 19 plugins (3 core + mode + 15 overlays) while keeping free camera (`F8` reserved), `Farming` (`F9`), and `SandboxTools` clean photo (`F11`).

## NRFW Arsenal 0.1.2 — 2026-12-05 (excavation line)

- T-131 (PR #240): Polished all 11 shield runes in `NRFWArsenal` (`0.1.2`). Unified `BoneId=1006` (`LeftHandShieldSocket`), removed `ActionSegment.DurationTime` truncation, trimmed `shield_charge` dead frames (`220f`), rebuilt `TimeScaleRegions` and `RotateToTargetMultiplier` tracking curves across Greatshield (4), Medium Shield (5), and Light Shield (2) runes, fixed `DamageSchool.Physical (9)` / `CrushHeavy` / `CrushLight`, `HasBlock` / `PowerArmour` / `Invincibility` / `InAir` flags, replaced invalid `WeaponColliderImpact2m` with player-supported `WeaponColliderImpactGuid`, patched `WeaponStaticData.WeaponCollider` across all 35 shields, added `seismicCrushCascadeData` shockwaves + bounded `0.14s` `PlayerCameraShake` / Wwise impact feedback, and upgraded `shield_throw` with smooth boomerang curves (`180°` face-up spin) and multi-target ricochet (`enable_buckler_ricochet`, pass-through guard, dynamic multipliers). Verified with `ArsenalTests`, `ArsenalRuntimeHarnessTests` (`26/26`), `ArsenalHookAudit`, and `ExcavationIcfAudit`.

## NRFW World Extras 0.1.0 — 2026-12-05 (excavation line)

- T-093 (PR #158): Fixed `UtilityRune` (`CustomItemType=9`) missing collection view error (`33` startup errors) in `NRFWWorldExtras` (`0.1.0`) by copying the boxed `CompendiumCollectionViewData` value payload via `IL2CPP.il2cpp_object_unbox` and direct native `Dictionary.Add` invocation (`CopyViewDataUnboxed`, guarded by `WorldExtrasHookAudit` IL ban on `Dictionary`2.Add`/`set_Item` and verified against 72-byte value-type layout corruption with rollback). Hardened `WhisperUpgradesModule` with `MoonQuantumGame.OnGameStart` session ownership, single-publish `SimulationConfig.WhisperUpgrades` with identity-safe `OnDestroy` rollback, `AddContributedItem` Level/Exp write safety, `IsCurrentOfflineSession` read-only UI check (`ViewFrame.Active`), per-site `FailureBudget` circuit-breakers, and `WorldExtrasRuntimeTests` coverage.

## NRFW Town Economy 0.1.2 — 2026-12-05 (excavation line)

- T-088 (PR #146): Replaced shared placeholder icons (`skyfallShot`, `*TEMP` purple swirl, `evade`) across all 18 restored/unreleased shoppable runes in `NRFWTownEconomy` (`0.1.2`) with embedded `256×256` transparent RGBA PNGs (`TownEconomy.Icons.Runes.<key>.png`) driven by `RuneIconCatalog` and `RuneIconOverrideModule` (`enable_rune_icons`, default `true`), including 11 bespoke dark-fantasy physical stone shield rune emblems generated via Codex `image_gen` from each rune's name and `T-131` action mechanics (4 Greatshield, 5 Medium Shield, 2 Light Shield) and 7 distinct emblems for `*TEMP` two-handed and prototype spell runes. Added `OwnedRuneIconBinding` tracking with `RestoreAppliedRuneIcons()` on `AssetCtx` transitions and `ResetRuneIconOverrides()` in `OnDeinitializeMelon()` to restore original sprites and `Destroy` owned textures/sprites on hot-unload. Verified with `TownEconomyTests` (`874` assertions), `TownEconomyHookAudit` (`108` PE checks, `157` IL2CPP refs, `0` stubs), and `ExcavationIcfAudit` (`plugins=20 passed=24 failures=0`, `NRFWTownEconomy.dll`: `icfHooks=5 interopCalls=186 icfViol=0 stubs=0 bannedImgui=0 bannedGen=0`).

## NRFW Excavation Mode 0.1.2 — 2026-12-05 (excavation line)

- T-135 (PR #248): Migrated `NRFWExcavationMode` (`0.1.2`) bottom-left isolation status badge and top-left failure warning banner to a non-interactive Unity uGUI `ScreenSpaceOverlay` Canvas (`sortingOrder = 29000`, `interactive = false`) using `UguiReflectionGuard` and trimmed `UguiCanvasHelper` with `_overlayInitFailed` single-shot circuit-breaker and `DestroyOverlayUi()` cleanup, preserving all `T-074` runtime checks and permission publishing. Removed `NRFWExcavationHub` (`src/ExcavationHub`, `tests/ExcavationHubTests`, `tools/ExcavationHubHookAudit`), all 17 `*HubBridge.cs`, standalone F-key IMGUI panels (`OnGUI()` / `AlliesPanel`, `RematchUi`, `ClassesGui`, `PvpArenaOverlay`, `SandboxToolsUi`, `SurvivalHud`, `WorldEventsPanel`, `BountiesWillemMod` panel), and all `UnityEngine.IMGUIModule` references across the 20 remaining excavation plugins while keeping non-panel gameplay hotkeys (`ThirdPerson` `F7`, `Farming` `F9`, `SandboxTools` `F11` clean photo).

## NRFW Stealth 0.1.2 — 2026-12-05 (excavation line)

- T-134 (PR #245): Restored native `specialBuff` (`3110381568903567716`) cast animation with weapon-class overrides (including Staff / 2H / wand variants, without heal overhead VFX) for `spectre` (`669495641523879933`) by narrowing `ShouldGuardEmptyTimeline` to only guard `!UseAsQAction` views and raising `ActivationDelay` from `0.5s` (`32768`) to `1.05s` (`68813`, frame 63). Added Combat-bank Wwise cast/sweep/activation audio cues (`magicHealStart` at `0.000s`, `armaSharedPunchWhoosh` at `0.683s` with interrupt cancellation, `magicBlink` on activation deduplicated per cast; toggleable via `invis_cast_audio_enabled`) and a smooth quadratic ease-out invisibility fade-in (`1.0 -> 0.3`, configurable `invis_fade_in_duration` default `0.38s`) while preserving the original smoke VFX (`ActivateEffectPrefab`). Play-tested clean in `combo/excavation-20261205-6` (`26-12-5_16-42-53.log`, `5/5` casts/deactivations across weapon swaps, `105–193` renderers, zero errors).

## NRFW Stealth 0.1.1 / NRFW Weapons 0.1.1 — 2026-12-05 (excavation line)

- T-130 (PR #238): Restored native-feeling undetected auto wall-sneak and 100%-responsive `X` wall-tap in `NRFWStealth`. Added `wall_sneak_mode` (`undetected` default / `always` / `manual`) gating `PluginInstanceDebugFlags.AutoSneaking (0x01)` against `HeroComponent.Flags.SelfInCombat`, `AttackersCount`, `IsInvisible`, and `HasLockedTarget`; captured `Input.Attack` every simulation tick in `SneakingData.OnPlayerControllerUpdate` directly driving `SneakingInstanceData` (`StartTapNow` / `QueueTap`); and added `wall_sneak_relaxed_walls` (`0.85m` height, `0.35m` width, `0.75m` distance, `0.12s` enter delay, `70deg` angle, `cos 0.15`, plus `MeshTriangleFlags.NotSneakable (0x20)` clearing while preserving `WallClimbable`, ladders, and `DamageSurface`) with Hub live toggles. Play-tested clean (`26-12-5_3-48-23.log` and `26-12-5_11-28-1.log`, 0 errors).
- T-129 (PR #236): Restored native nunchaku parity in `NRFWWeapons` (`Weapons.csproj` `0.1.1`). Raised `nunchaku_ironwhip.DropLevel` to `4` for elemental override traits (`fire`/`ice`/`lightning`/`plagueDamageOverride`), added soft-chain vertex colors (`colors32`) + `MaterialPropertyBlock` mirroring + `ElementsRootFollow` / `IsMeshParticles` `FarHandleTransform` binding + `MeleeEffects.IsBlunt`, applied `DamageVisualType.CrushLight (4)`, registered `WeaponClass.Nunchaku (32)` in `humanoidRiposteFinisherConfig` & `bruiserRiposteFinisherConfig`, copied `UpgradesData`, fixed `HeroWeaponView.WeaponData`, and bound native `nunchucks` `RuntimeArmamentFilter` / `WorldLUT` view filter. Play-tested in `combo/excavation-20261205-2` (`26-12-5_11-28-1.log`, clean exit, 0 errors).

## NRFW Stealth 0.1.0 — 2026-12-05 (excavation line)

- T-128 (PR #234): Fixed `spectre` (`669495641523879933`) invisibility movement lock and missing transparency visuals. Decoupled persistent stealth from Action Layer 1 (`InvisibilityActionData.Update` handoff, `HasFinished` completion to release `MovementSystem`/`GroundMovementData`, `PerformCleanup` handoff bypass, `EndOfFrameSystem.Update` verified Focus drain + `HeroComponentFlags` attack break + damage/death break + `ActionData.CanExecute` / `InvisibilityActionData.Execute` toggle-off even below 50 Focus), added `EntityViewTracker.TryGetByEntityRef` fallback + unconditional `DitheredAlpha` child renderer refresh & swap sync on `HeroView`, and fixed `_visualFallbackActive` throttling leak with an 8-frame native-event grace window. Verified in `0.1.0-t128.1` playtest (`7/7` casts/deactivations, `105–117` faded renderers, zero errors).

## NRFW Arsenal 0.1.1 / Town Economy 0.1.1 / PvP Arena 0.1.0-t053.3 — 2026-12-05 (excavation line)

- `NRFWPvpArena` (`0.1.0-t053.3`): Replaced IL2CPP-unsafe `Frame._globals` / `Frame._simulationConfig` field reads in `PvpArenaFfaModule.TickFfaModule` and `PvpArenaRoundModule.ApplySimulationArenaConfig` with `Frame.GameComponent` and `Frame.SimulationConfig`, eliminating the 8x startup `sim-tick ERROR NullReferenceException` burst on verified simulation frames.
- `NRFWArsenal` (`0.1.1`) & `NRFWTownEconomy` (`0.1.1`): Clamped restored `HeroItemData.DropLevel` to the maximum supported vanilla Tier-3 upgrade cap (`21`, matching public `22928553`'s 16-entry `ItemUpgradeTemplateData.UpgradeLevels`) during initialization so restored high-tier equipment and rings do not spawn at Level 17–30 and trigger Fillmore upgrade-cost errors or `VendorItemUpgradeScreenV2` `ArgumentOutOfRangeException`.

## NRFW Allies 0.1.0 / Necromancy 0.26.6 — 2026-12-04 (excavation line)

- T-080 (PR #142): Fixed `STATUS_STACK_OVERFLOW` (`0xc00000fd`) crash on dummy/enemy combat hits caused by `NRFWAllies` and `NRFWNecromancy` independently installing Dobby `NativeHook<T>` trampolines on identical RVAs (`DamageResolverSystem.ResolveDamage` `0x5C0C170` and `ProjectileData.OnCollisionWithDamageReceiver` `0x5B522A0`). Added `src/Shared/NativeDetourCoordinator.cs` to install one shared primary Dobby detour per RVA and multiplex managed filter pointers with keep-alive on primary plugin detach.

## NRFW Weapons 0.1.0 — 2026-12-04 (excavation line)

- T-074 (PR #159): Switched action selection map writes to `SelectionMapWriter` / `SelectionSlotPolicy` (eliminating `EnumMap.set_Item` boxing overflow), adopted shared `ViewOwnership` / `ResolverViews` / `Releases` / `ArmamentPublication` / `FrameWriteGate` lifecycle guards cleanly without mutating `m_allAssets`, and deferred Fillmore offline stocking until confirmed offline play.
- T-083 (PR #140): Fixed nunchaku palm grip offset (`+0.49m`), wrist whip baseline, 4-hit combos and dual-hand collider windows (`NunchakuColliderGuid`), fixed crossbow rune compatibility storage iteration while excluding 11 mis-tagged shield runes, repaired `BackstabClass` assignment, and embedded custom 256x256 folded nunchaku and crossbow PNG icons rendered from public `22928553` models (`tools/WeaponIcons/render_nunchaku_icons.py`).
- T-123 (PR #231): Added runtime nunchaku mesh splitting (`nunchuckA_MDL` into grip + 9 chain links + far handle) and 11-node Verlet soft-chain bending (`NunchakuChainPolicy`, `NunchakuSoftChain`, `enable_nunchaku_soft_chain`), time-coherent incremental parallel transport, segment-to-segment grip-capsule anti-clipping, `HeroWeaponView.IsSheated` calm hang handling, `LinksRoot` non-unit/mirrored scale compensation, `IsNunchakuViewWeapon` matching native `ironwhipChainsView` (`4186359201360208948`), and in-place native `MeleeAttackData` timeline/section/`RmCurve`/left-hand collider repair.

## NRFW Excavation Mode 0.1.1 / Necromancy 0.26.5 / Exotics 0.1.0 / Farming 0.1.0 / Town Economy 0.1.0 — 2026-12-04 (excavation line)

- T-074 (PR #159): Shared `SelectionMapWriter` / `ViewOwnership` / `ResolverViews` / `ArmamentPublication` / `FrameWriteGate` runtime hardening across `Exotics`, `Farming`, `Necromancy`, and `TownEconomy` (zero `m_allAssets` borrowing across world transitions, Death Defiance rebirth+healing ring validation, and offline write gating); `ExcavationMode` resolution-scaled version strip, `ViewConsumers` codex/research view population, and continuous store/offline health monitoring.

## NRFW Arsenal 0.1.0 — 2026-12-03 (excavation line)

- T-084 (PR #139): Repaired unbaked 100-frame stub timelines, interrupt/recovery gates, `RootMotion` (`RmCurve`), and multi-segment left-hand shield weapon colliders (`LeftHandWeaponSocket` + `weaponColliderImpact`) for all 4 Greatshield runes (`shield_pushBack`, `shield_shieldRush`, `shield_specialMultiHit`, `shield_specialMultiHitThreeHit`); review fix removed `ActionSegment.DurationTime` truncation (preventing 1-frame shortening on 9/10 segments) and added per-action error isolation and null guards.
- T-087 (PR #148): Added real boomerang projectile flight for `shield_throw` (deep-cloned from `throwAxeThrowableData` into `DynamicAssetDB`, registered in native `InstanceDataStorageSystem` with 3-step readback and fail-closed `AfterGetProjectileData` fallback, deterministic offline-verified boomerang return & wall bounce, spinning equipped shield visual with hand-shield hide/restore, bounded 8-key / 600-frame quarantine, and session-scoped `CreateSystems` init), plus rebuilt timelines and shield colliders for `shield_shieldSmash` (148f) and `shield_shieldThrow` (344f). Animation smoothness tuning (turning curves, retiming, boomerang arc) and the remaining 4 medium shield runes will be tracked in follow-up tickets.

## NRFW Excavation Mode 0.1.0 — 2026-12-02 (excavation line)

- T-068: New `NRFWExcavationMode.dll`. The excavation copy runs offline on its own save: the installer writes `config_overrides.csv` (`ForceOfflineMode`, `DataStorePath`) into the copy's own `StreamingAssets`; the plugin validates that file at startup, patches `ConfigurationOverrides.GetStringOverride` as a fallback, and keeps checking `OfflineSaveDataAPI.DataStoreDirectory` (inside the excavation save root, no junctions) and `MoonQuantumGame.IsOffline`. Any failure unregisters and unpatches all 17 excavation overlays (including ExcavationHub) and shows a red warning; the three core plugins are untouched. Overlays check the shared gate at the top of `OnInitializeMelon`. A corner label shows `NRFW 挖掘版 <version> · <commit> · 离线 ✓/?/✗ · 独立存档 ✓/?/✗` (`show_version_label`). Log `EXCAVATION MODE state=… offline=… datastore=… gameRoot=… reason=…`. Known limits in docs/EXCAVATION-BRANCH.md. Not play-tested yet.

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
