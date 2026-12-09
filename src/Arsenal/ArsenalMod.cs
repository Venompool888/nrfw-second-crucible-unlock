using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(Arsenal.ArsenalMod), Arsenal.ArsenalCatalog.PluginName, Nrfw.NrfwPluginVersion.Value, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace Arsenal
{
    // Ports all 82 unreleased Arsenal items + Plague Whip + 15 rune icons + buckler/shield polish +
    // online all-peers capability gate to public Steam build 22928553.
    public sealed partial class ArsenalMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static string _logPath;
        private static volatile bool _enabled;
        private static volatile bool _quitting;
        private static ArsenalConfig _config = new();
        private static int _compatLogs, _runeScreenLogs, _pendingCount;
        private static int _itemCompIdx = -1;
        private static int _weaponCompIdx = -1;
        private static int _transformCompIdx = -1;

        // Main-menu deferred hooks: installed on the first OnUpdate frame (after all plugins'
        // OnLateInitializeMelon JIT preflights finish, before any world simulation exists).
        private static volatile bool _worldSimSeen;
        private static bool _menuHooksInstalled, _menuHookSkipLogged;
        private static HarmonyLib.Harmony _simHarmony, _menuHarmony;

        public override void OnInitializeMelon()
        {
            Nrfw.NrfwBuildInfo.LogStartup(ArsenalCatalog.PluginName, message => LoggerInstance.Msg(message), message => LoggerInstance.Warning(message));

            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWArsenal.log");
            var category = MelonPreferences.CreateCategory("NRFWArsenal", "NRFW Arsenal");
            bool enableShieldRunes = category.CreateEntry("enable_shield_runes", true,
                description: "Enable 11 shield-exclusive runes on matching shields (blocks bows) and stock them at Eleanor.").Value;
            bool enableBucklerBoomerang = category.CreateEntry("enable_buckler_boomerang", true,
                description: "Light-shield throw launches the spinning boomerang projectile (T-087). False: the throw plays as animation only.").Value;
            ArsenalBucklerRepair.BoomerangEnabled = enableBucklerBoomerang;
            bool enableBucklerRicochet = category.CreateEntry("enable_buckler_ricochet", true,
                description: "Enable Captain America multi-enemy ricochet chain on light-shield throw (T-131).").Value;
            ArsenalBucklerRepair.RicochetEnabled = enableBucklerRicochet;
            bool shieldRunesAnyShield = category.CreateEntry("shield_runes_any_shield", false,
                description: "False: match Light/Medium/Great shield tier strictly. True: allow any shield rune on any shield.").Value;
            bool enableShieldRuneRebalance = category.CreateEntry("enable_shield_rune_rebalance", true,
                description: "Apply tiered Focus cost (25-100) and balanced per-hit damage/poise/knockdown tuning across all 11 shield runes (T-131).").Value;
            bool enableShieldShockwave = category.CreateEntry("enable_shield_shockwave", true,
                description: "Spawn native seismic shockwaves on heavy shield slams (specialSlam, specialMultiHit hit 2, specialMultiHitThreeHit hit 3) (T-131).").Value;
            bool enableShieldViewFeedback = category.CreateEntry("enable_shield_view_feedback", true,
                description: "Trigger camera shake and shield impact audio cues across all segments of the 11 shield runes (T-131).").Value;
            ArsenalShieldFeedback.Enabled = enableShieldViewFeedback;
            bool enablePlugRunes = category.CreateEntry("enable_plug_and_play_runes", true,
                description: "Enable 9 unreleased plug-and-play runes (fixes arrow compatibility and frostBlade/curse Focus cost).").Value;
            bool enableWeaponsAndQuivers = category.CreateEntry("enable_weapons_and_quivers", true,
                description: "Enable 4 elemental quivers, 7 high-tier shields, 4 gauntlets, 1 greataxe, 6 bows, and 3 offhand lights at Fillmore.").Value;
            bool enableArmor = category.CreateEntry("enable_armor", true,
                description: "Enable 6 complete 4-piece unreleased armor sets (24 pieces) and 2 loose headpieces at Mira & Meri.").Value;
            bool enableClearGems = category.CreateEntry("enable_clear_gems", true,
                description: "Enable 7 Lv41 clear gems with real enchantments at Eleanor.").Value;
            bool enableBleedSystem = category.CreateEntry("enable_bleed_system", true,
                description: "Enable Chipped/Mottled Spikes at Eleanor and unlock bleed enchantments into the enchantment roll pool.").Value;
            bool enableBombs = category.CreateEntry("enable_bombs", true,
                description: "Enable Blood Bomb and Poison Bomb at Markos.").Value;
            bool enableVendorStocking = category.CreateEntry("enable_vendor_stocking", true,
                description: "Inject enabled items into Sacrament vendor restock tables and top up existing live shelves.").Value;
            bool enableRuneIcons = category.CreateEntry("enable_rune_icons", true,
                description: "Override 15 rune icons (11 shield runes + 4 two-handed plug-and-play runes) and combat HUD action icons.").Value;
            bool enablePlagueWhip = category.CreateEntry("enable_plague_whip", true,
                description: "Enable Plague Whip (Wakizashis combo + 3 plague skills, collider repair, and Fillmore stocking).").Value;
            bool enablePlagueWhipSoftPhysics = category.CreateEntry("enable_plague_whip_soft_physics", true,
                description: "Presentation only: enable 32-bone GPU skinned soft-body cloth simulation for Plague Whip.").Value;
            bool enablePlagueWhipInnatePlagueVfx = category.CreateEntry("enable_plague_whip_innate_plague_vfx", true,
                description: "Presentation only: attach innate plague visual ribbon when Plague Whip has no elemental infusion.").Value;
            bool enablePlagueWhipTipBonus = category.CreateEntry("enable_plague_whip_tip_bonus", true,
                description: "Enable tip-distance sweet-spot damage scaling (0.90x-1.55x) on Plague Whip melee hits.").Value;
            bool enablePlagueWhipTelemetry = category.CreateEntry("enable_plague_whip_telemetry", false,
                description: "Diagnostic only: write Plague Whip soft-physics solver telemetry to NRFWArsenal_WhipTrace.log.").Value;
            bool allowOnlineCoop = category.CreateEntry("allow_online_coop", false,
                description: "Public v1 disables NRFWArsenal in all online rooms by default to prevent cross-frame desync. Set true only for experimental co-op when every peer uses the exact same mod and config.").Value;
            bool onlinePeerGate = category.CreateEntry("online_peer_gate", true,
                description: "Co-op safety gate: when allow_online_coop is true, online rooms remain fail-closed and require every active peer to match NRFWArsenal (setting false cannot bypass unmodded peers).").Value;
            string language = category.CreateEntry("text_language", "zh",
                description: "Override text language for unnamed/placeholder runes and Plague Whip: zh or en.").Value;
            bool useEnglish = string.Equals(language?.Trim(), "en", StringComparison.OrdinalIgnoreCase);

            _config = new ArsenalConfig(
                EnableShieldRunes: enableShieldRunes,
                EnableBucklerBoomerang: enableBucklerBoomerang,
                ShieldRunesAnyShield: shieldRunesAnyShield,
                EnableBucklerRicochet: enableBucklerRicochet,
                EnableShieldRuneRebalance: enableShieldRuneRebalance,
                EnableShieldShockwave: enableShieldShockwave,
                EnableShieldViewFeedback: enableShieldViewFeedback,
                EnablePlugAndPlayRunes: enablePlugRunes,
                EnableWeaponsAndQuivers: enableWeaponsAndQuivers,
                EnableArmor: enableArmor,
                EnableClearGems: enableClearGems,
                EnableBleedSystem: enableBleedSystem,
                EnableBombs: enableBombs,
                EnableVendorStocking: enableVendorStocking,
                EnableRuneIcons: enableRuneIcons,
                EnablePlagueWhip: enablePlagueWhip,
                EnablePlagueWhipSoftPhysics: enablePlagueWhipSoftPhysics,
                EnablePlagueWhipInnatePlagueVfx: enablePlagueWhipInnatePlagueVfx,
                EnablePlagueWhipTipBonus: enablePlagueWhipTipBonus,
                EnablePlagueWhipTelemetry: enablePlagueWhipTelemetry,
                AllowOnlineCoop: allowOnlineCoop,
                OnlinePeerGate: onlinePeerGate,
                UseEnglishText: useEnglish);

            ArsenalOnlinePeerGate.Configure(_config);

            try
            {
                ArsenalBuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception e)
            {
                _enabled = false;
                LoggerInstance.Warning("NRFW Arsenal disabled (game build mismatch / 已停用，游戏版本不匹配): " + e.Message);
                Write("DISABLED build guard failed: " + e.GetType().Name + ": " + e.Message);
                Flush();
                return;
            }

            _nameTargets = ArsenalPolicy.GetAllNameMsgTargets(_config);
            PreloadVirtualHookMetadata();
            _simHarmony = new HarmonyLib.Harmony("NRFW.Arsenal.Sim");
            try
            {
                PatchPostfix(_simHarmony, typeof(SystemSetup), "CreateSystems", new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                    nameof(AfterCreateSystems), typeof(Il2CppReferenceArray<SystemBase>));
                PatchPrefix(_simHarmony, typeof(InitializeContentSystem), "OnInit", new[] { typeof(Frame) }, nameof(BeforeContentInit), typeof(void));
                PatchPostfix(_simHarmony, typeof(InitializeContentSystem), "OnInit", new[] { typeof(Frame) }, nameof(AfterContentInit), typeof(void));
                PatchPostfix(_simHarmony, typeof(ArmamentSystem), "OnInit", new[] { typeof(Frame) }, nameof(AfterArmamentSystemInit), typeof(void));
                PatchPostfix(_simHarmony, typeof(EndOfFrameSystem), "Update", new[] { typeof(Frame) }, nameof(AfterEndOfFrame), typeof(void));
                PatchPostfix(_simHarmony, typeof(RunesAPI.Weapon), "IsRuneCompatible",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(RuneData) }, nameof(AfterCompatibleByEntity), typeof(bool));
                PatchPostfix(_simHarmony, typeof(RunesAPI.Weapon), "IsRuneCompatible",
                    new[] { typeof(Frame), typeof(WeaponComponent).MakePointerType(), typeof(HeroRuneData) }, nameof(AfterCompatibleByComponent), typeof(bool));
                if (_config.EnableShieldRunes)
                    ArsenalBucklerRepair.InstallHooks(_simHarmony, Write, _config.EnableShieldRunes, _config.EnableBucklerBoomerang);
                if (_config.EnablePlagueWhip)
                {
                    PatchPostfix(_simHarmony, typeof(HeroWeaponView), "OnEquip", Type.EmptyTypes, nameof(AfterHeroWeaponViewEquip), typeof(void));
                    PatchPostfix(_simHarmony, typeof(HeroWeaponView), "OnUpdate", new[] { typeof(float) }, nameof(AfterHeroWeaponViewUpdate), typeof(void));
                    PatchPrefix(_simHarmony, typeof(HeroWeaponView), "CleanUp", Type.EmptyTypes, nameof(BeforeHeroWeaponViewCleanUp), typeof(void));
                    PatchPostfix(_simHarmony, typeof(Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect), "LateUpdateTick", Type.EmptyTypes, nameof(AfterWeaponEnchantmentLateUpdate), typeof(void));
                    PatchPostfix(_simHarmony, typeof(WeaponEnchantments), "GetActiveDamageSchool", new[] { typeof(Frame) }, nameof(AfterWeaponEnchantmentsGetActiveDamageSchool), typeof(DamageSchool));
                    if (_config.EnablePlagueWhipTipBonus)
                        InstallPlagueWhipDamageHook();
                }
                if (_config.EnablePlagueWhip || (_config.EnableShieldRunes && _config.EnableBucklerBoomerang))
                    InitViewsPipeline();
                ArsenalOnlinePeerGate.InstallHooks(_simHarmony);
                _enabled = true;
                Write("installed " + Nrfw.NrfwPluginVersion.Value + "; modules: shieldRunes=" + _config.EnableShieldRunes +
                      "(anyShield=" + _config.ShieldRunesAnyShield + " boomerang=" + _config.EnableBucklerBoomerang +
                      " ricochet=" + _config.EnableBucklerRicochet + ") plugRunes=" + _config.EnablePlugAndPlayRunes +
                      " weaponsQuivers=" + _config.EnableWeaponsAndQuivers + " armor=" + _config.EnableArmor +
                      " clearGems=" + _config.EnableClearGems + " bleed=" + _config.EnableBleedSystem +
                      " bombs=" + _config.EnableBombs + " shop=" + _config.EnableVendorStocking +
                      " icons=" + _config.EnableRuneIcons + " plagueWhip=" + _config.EnablePlagueWhip +
                      " onlinePeerGate=" + _config.OnlinePeerGate + " lang=" + (useEnglish ? "en" : "zh"));
            }
            catch (Exception e)
            {
                try { _simHarmony.UnpatchSelf(); } catch { }
                StopPlagueWhipDamageHook();
                _enabled = false;
                Write("DISABLED sim hook install failed: " + e.GetType().Name + ": " + e.Message);
            }
            Flush();
        }

        // Preload CLR MethodTables for subclasses of virtual-hooked base types (TimelineActionView,
        // HeroShieldView, ProjectileData) and Arsenal-referenced EntityView subclasses before any Harmony
        // patch runs. Avoids .NET 6 CoreCLR 0xc0000005 at coreclr.dll+0x9685a when another plugin or
        // later frame loads a derived type after parent vtable slots are detoured.
        private static void PreloadVirtualHookMetadata()
        {
            Type[] preloadTypes =
            {
                // 26 recursive subclasses of Il2CppMoon.Forsaken.TimelineActionView
                typeof(BurnEffigyActionView),
                typeof(ContributeWhisperUpgradeItemActionView),
                typeof(DeathReactionActionView),
                typeof(DodgeRollView),
                typeof(HitReactionActionView),
                typeof(InteractionView),
                typeof(InvisibilityActionView),
                typeof(LeapAttackView),
                typeof(LootContainerActionView),
                typeof(MeleeAttackView),
                typeof(MultiTimelineActionView),
                typeof(ParryActionView),
                typeof(PlayerTurnActionView),
                typeof(PurchaseActionView),
                typeof(QuickStepActionView),
                typeof(RagdollDeathReactionActionView),
                typeof(RangedAttackView),
                typeof(SimpleRigidbodyDeathReactionActionView),
                typeof(TeleportActionView),
                typeof(WallClimbingJumpView),
                typeof(BanditPulledMovementActionView),
                typeof(AimedTentacleAttackView),
                typeof(BrokenLeverInteractionView),
                typeof(ChargerAttackView),
                typeof(FarmToolInteractionView),
                typeof(GrabAndThrowBarrelView),
                // Subclass of Il2CppMoon.Forsaken.HeroShieldView
                typeof(HeroSecondaryItemView),
                // Subclass of Il2CppQuantum.ProjectileData
                typeof(StingerProjectileData),
                // EntityView subclasses referenced by Arsenal (before CrucibleUnlock patches EntityView)
                typeof(HeroView),
                typeof(ProjectileView),
            };

            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            int loaded = 0;
            int totalMethods = 0;
            for (int i = 0; i < preloadTypes.Length; ++i)
            {
                Type t = preloadTypes[i];
                try
                {
                    MethodInfo[] methods = t.GetMethods(flags);
                    totalMethods += methods.Length;
                    ++loaded;
                }
                catch (Exception e)
                {
                    Write("WARN metadata preload (" + t.Name + "): " + e.GetType().Name + ": " + e.Message);
                }
            }
            Write($"metadata preload: ready types={loaded}/{preloadTypes.Length} methods={totalMethods}");
        }

        // ---- Deferred main-menu UI/text hooks -----------------------------------------------

        private static void TryInstallMenuHooks()
        {
            if (_menuHooksInstalled) return;
            if (_worldSimSeen)
            {
                if (!_menuHookSkipLogged)
                {
                    _menuHookSkipLogged = true;
                    Write("late menu hooks SKIPPED: world simulation started before first main-menu frame; ItemNameMsg patching still runs on main thread");
                }
                return;
            }

            _menuHooksInstalled = true;
            _menuHarmony = new HarmonyLib.Harmony("NRFW.Arsenal.Menu");
            int ok = 0;
            try
            {
                PatchPostfix(_menuHarmony, typeof(HeroItemDataAsset), "GetName", Type.EmptyTypes, nameof(AfterItemGetName), typeof(string));
                PatchPostfix(_menuHarmony, typeof(HeroItemDataAsset), "GetDescription", Type.EmptyTypes, nameof(AfterItemGetDescription), typeof(string));
                ok += 2;
                Write("menu text hooks installed (deferred)");
            }
            catch (Exception e) { Write("menu text hooks FAILED " + e.GetType().Name + ": " + e.Message); }

            if (_config.EnableShieldRunes)
            {
                try
                {
                    PatchPostfix(_menuHarmony, typeof(RuneScreen.__c__DisplayClass160_0), "_OnAsyncRequestsAreCompleted_b__0",
                        new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterRuneScreenFilter), typeof(bool));
                    ++ok;
                    Write("rune screen shield filter hook installed (deferred)");
                }
                catch (Exception e) { Write("rune screen shield filter hook FAILED " + e.GetType().Name + ": " + e.Message); }
            }
            Write("deferred menu hooks active=" + ok);
        }

        // ---- Simulation content init (Prefix: before ExportRandomAssets; Postfix: tables & RuneData) ----

        private static void PatchShieldRuneTemplates(Frame f)
        {
            int ok = 0;
            var emptyClasses = new Il2CppStructArray<WeaponClass>(0);
            foreach (var spec in ArsenalCatalog.ShieldRunes)
            {
                var rune = Asset<HeroRuneData>(f, spec.ItemGuid);
                if (rune == null) { Write("WARN missing shield rune HeroRuneData: " + spec.Key + " " + spec.ItemGuid); continue; }
                ArsenalQdbSnapshot.CaptureHeroItem(rune);
                ArsenalQdbSnapshot.CaptureHeroRune(rune);
                rune.ThomasApproved = true;
                rune.CanBeDropped = true;
                rune.CanBeSold = true;
                // Clear shipped Bow/Greatbow [20,21] classes so bows never accept shield runes anywhere.
                rune.CompatibleClasses = emptyClasses;
                ++ok;
            }
            Write("shield-runes prefix patched=" + ok + "/" + ArsenalCatalog.ShieldRunes.Length);
            ArsenalActionRepair.PatchAllShieldRunes(f, _config);
            ArsenalBucklerRepair.PrepareBoomerangClone(f);
            RequireComplete("shield templates", ok, ArsenalCatalog.ShieldRunes.Length);
        }

        private static void SyncShieldRuneData(Frame f)
        {
            int synced = 0;
            var emptyClasses = new Il2CppStructArray<WeaponClass>(0);
            foreach (var spec in ArsenalCatalog.ShieldRunes)
            {
                var runeRef = RunesAPI.GetRune(f, ItemRef(spec.ItemGuid));
                if (runeRef.IsDefault) continue;
                var runeData = runeRef.Get(f);
                if (runeData == null) continue;
                runeData.CompatibleClasses = emptyClasses;
                ++synced;
            }
            RequireComplete("shield sync", synced, ArsenalCatalog.ShieldRunes.Length);
            Write("shield-runes RuneData synced=" + synced + "/" + ArsenalCatalog.ShieldRunes.Length);
        }

        private static void PatchPlugAndPlayRuneTemplates(Frame f)
        {
            int ok = 0, costFixed = 0, classFixed = 0;
            foreach (var spec in ArsenalCatalog.PlugAndPlayRunes)
            {
                var rune = Asset<HeroRuneData>(f, spec.ItemGuid);
                if (rune == null) { Write("WARN missing plug-and-play rune: " + spec.Key + " " + spec.ItemGuid); continue; }
                ArsenalQdbSnapshot.CaptureHeroItem(rune);
                ArsenalQdbSnapshot.CaptureHeroRune(rune);
                rune.ThomasApproved = true;
                rune.CanBeDropped = true;
                rune.CanBeSold = true;
                if (spec.CompatibleClassesOverride != null)
                {
                    var arr = new Il2CppStructArray<WeaponClass>(spec.CompatibleClassesOverride.Length);
                    for (int i = 0; i < spec.CompatibleClassesOverride.Length; ++i)
                        arr[i] = (WeaponClass)spec.CompatibleClassesOverride[i];
                    rune.CompatibleClasses = arr;
                    ++classFixed;
                }
                if (spec.FocusCostOverride > 0 && PatchActionFocusCost(f, spec.ActionGuid, spec.FocusCostOverride, spec.Key))
                    ++costFixed;
                ++ok;
            }
            RequireComplete("plug templates", ok, ArsenalCatalog.PlugAndPlayRunes.Length);
            Write("plug-and-play runes prefix patched=" + ok + "/" + ArsenalCatalog.PlugAndPlayRunes.Length +
                  " classFixed=" + classFixed + " costFixed=" + costFixed);
        }

        private static void SyncPlugAndPlayRuneData(Frame f)
        {
            int synced = 0, expected = 0;
            foreach (var spec in ArsenalCatalog.PlugAndPlayRunes)
            {
                if (spec.CompatibleClassesOverride == null) continue;
                ++expected;
                var runeRef = RunesAPI.GetRune(f, ItemRef(spec.ItemGuid));
                if (runeRef.IsDefault) continue;
                var runeData = runeRef.Get(f);
                if (runeData == null) continue;
                var arr = new Il2CppStructArray<WeaponClass>(spec.CompatibleClassesOverride.Length);
                for (int i = 0; i < spec.CompatibleClassesOverride.Length; ++i)
                    arr[i] = (WeaponClass)spec.CompatibleClassesOverride[i];
                runeData.CompatibleClasses = arr;
                ++synced;
            }
            RequireComplete("plug sync", synced, expected);
            Write("plug-and-play RuneData class overrides synced=" + synced);
        }

        // frostBlade (1102237979709974304) and curse (2463194052022102660) shipped with Cost.Costs=[] and their Focus cost
        // inside AdditionalCost. Move AdditionalCost into Cost with the desired Focus amount and clear AdditionalCost.
        private static bool PatchActionFocusCost(Frame f, long actionGuid, int focusAmount, string label)
        {
            var action = Asset<ActionData>(f, actionGuid);
            if (action == null) throw new InvalidOperationException("missing focus cost action=" + actionGuid);
            ArsenalQdbSnapshot.CaptureActionFocusCost(action);
            var currentCost = action.Cost;
            if (currentCost?.Costs != null && currentCost.Costs.Length > 0)
            {
                Write("focus-cost " + label + " already has Cost.Costs=" + currentCost.Costs.Length + " (kept)");
                return false;
            }
            var source = action.AdditionalCost;
            var helpers = source?.Costs;
            if (helpers == null || helpers.Length == 0 || helpers[0]?.Entries == null || helpers[0].Entries.Count == 0)
            {
                throw new InvalidOperationException("focus-cost " + label + " AdditionalCost empty");
            }
            var helper = helpers[0];
            helper.Resource = Il2Cpp.ResourceType.Focus;
            var entry = helper.Entries[0];
            entry.Mode = CostMode.Flat;
            entry.Amount = new FP { RawValue = (long)focusAmount << 16 };
            helper.Entries[0] = entry;
            action.Cost = source;
            action.AdditionalCost = new MultiHeroActionCostHelper { Costs = new Il2CppReferenceArray<HeroActionCostHelper>(0) };
            Write("focus-cost " + label + " action=" + actionGuid + " moved AdditionalCost -> Cost Focus=" + focusAmount);
            return true;
        }

        private static void PatchEquipmentAndConsumableTemplates(Frame f)
        {
            int enabledCount = 0, patched = 0, dropLevelClamped = 0;
            foreach (var item in ArsenalCatalog.EquipmentAndConsumables)
            {
                if (!ArsenalPolicy.IsModuleEnabled(item.Module, _config)) continue;
                ++enabledCount;
                var data = Asset<HeroItemData>(f, item.ItemGuid);
                if (data == null) { Write("WARN missing HeroItemData: " + item.Key + " " + item.ItemGuid); continue; }
                ArsenalQdbSnapshot.CaptureHeroItem(data);
                data.ThomasApproved = true;
                data.CanBeDropped = true;
                data.CanBeSold = true;
                int clampedDropLevel = ArsenalPolicy.ClampSupportedDropLevel(data.DropLevel);
                if (clampedDropLevel != data.DropLevel)
                {
                    data.DropLevel = clampedDropLevel;
                    ++dropLevelClamped;
                }
                ++patched;
            }
            RequireComplete("equipment", patched, enabledCount);
            Write("equipment/consumables prefix patched=" + patched + "/" + enabledCount + " dropLevelClamped=" + dropLevelClamped);
        }

        private static void PatchBleedEnchantments(Frame f)
        {
            int ok = 0;
            foreach (var spec in ArsenalCatalog.BleedEnchantments)
            {
                var ench = Asset<EnchantmentData>(f, spec.EnchantmentGuid);
                if (ench == null) { Write("WARN missing EnchantmentData: " + spec.Key + " " + spec.EnchantmentGuid); continue; }
                ArsenalQdbSnapshot.CaptureEnchantment(ench);
                ench.ItemType = (EnchantableItemType)spec.TargetItemTypeMask;
                ench.DropLevel = spec.DropLevel;
                ench.DropFrequency = new FP { RawValue = 1L << 16 };
                ++ok;
            }
            RequireComplete("bleed", ok, ArsenalCatalog.BleedEnchantments.Length);
            Write("bleed enchantments unlocked=" + ok + "/" + ArsenalCatalog.BleedEnchantments.Length);
        }

        private static void RequireComplete(string stage, int actual, int expected)
        {
            if (actual != expected) throw new InvalidOperationException(stage + " incomplete=" + actual + "/" + expected);
        }

        // ---- Non-generic IL2CPP-safe component pointer lookup -------------------------------

        private static int ResolveCompIdx(ref int cached, string name)
        {
            if (cached > 0) return cached;
            int idx = ComponentTypeId.GetComponentIndex(name);
            if (idx > 0) cached = idx;
            return idx;
        }

        private static unsafe T* TryGetCompPtr<T>(Frame f, EntityRef entity, ref int cachedIdx, string name) where T : unmanaged
        {
            if (f == null || !entity.IsValid) return null;
            int idx = ResolveCompIdx(ref cachedIdx, name);
            if (idx <= 0 || !f.Has(entity, idx)) return null;
            return (T*)f.GetPointer(entity, idx);
        }

        // ---- Shield Rune Compatibility (RunesAPI.Weapon.IsRuneCompatible + RuneScreen filter) ----

        private static unsafe int ResolveShieldTypeFromEntity(Frame f, EntityRef weaponEntity)
        {
            var itemComp = TryGetCompPtr<ItemComponent>(f, weaponEntity, ref _itemCompIdx, "ItemComponent");
            if (itemComp == null) return ArsenalCatalog.ShieldTypeNone;
            var data = Asset<HeroItemData>(f, itemComp->Data.Id.Value);
            return data == null ? ArsenalCatalog.ShieldTypeNone : (int)data.ItemType.ShieldType;
        }

        private static unsafe int ResolveShieldTypeFromComponent(Frame f, WeaponComponent* wc)
        {
            if (f == null || wc == null || wc->ArmamentIdx.IsDefault) return ArsenalCatalog.ShieldTypeNone;
            var armament = wc->ArmamentIdx.Get(f);
            var weapons = armament?.Weapons;
            if (weapons == null || weapons.Count == 0) return ArsenalCatalog.ShieldTypeNone;
            var data = Asset<HeroItemData>(f, weapons[0].Id.Value);
            return data == null ? ArsenalCatalog.ShieldTypeNone : (int)data.ItemType.ShieldType;
        }

        private static unsafe void AfterCompatibleByEntity(Frame __0, EntityRef __1, RuneData __2, ref bool __result)
        {
            if (!IsSimulationActiveForFrame(__0) || !_config.EnableShieldRunes) return;
            try
            {
                if (__0 == null || __2 == null) return;
                long runeGuid = __2.Guid.Value;
                if (!ArsenalPolicy.IsShieldRune(runeGuid)) return;
                var wc = TryGetCompPtr<WeaponComponent>(__0, __1, ref _weaponCompIdx, "WeaponComponent");
                int weaponClass = wc != null
                    ? (int)wc->Class
                    : ArsenalCatalog.WeaponClassNone;
                int shieldType = ResolveShieldTypeFromEntity(__0, __1);
                if (ArsenalPolicy.TryEvaluateRuneCompatibility(runeGuid, weaponClass, shieldType,
                        _config.EnableShieldRunes, _config.ShieldRunesAnyShield, out bool compatible))
                {
                    __result = compatible;
                    if (compatible && Interlocked.Increment(ref _compatLogs) <= 16)
                        Write("shield-rune ALLOW entity=" + __1.Raw + " shieldType=" + shieldType + " rune=" + runeGuid);
                }
            }
            catch (Exception e) { Error("compat-entity", e); }
        }

        private static unsafe void AfterCompatibleByComponent(Frame __0, WeaponComponent* __1, HeroRuneData __2, ref bool __result)
        {
            if (!IsSimulationActiveForFrame(__0) || !_config.EnableShieldRunes) return;
            try
            {
                if (__0 == null || __1 == null || __2 == null) return;
                long runeGuid = __2.Guid.Value;
                if (!ArsenalPolicy.IsShieldRune(runeGuid)) return;
                int weaponClass = (int)__1->Class;
                int shieldType = weaponClass == ArsenalCatalog.WeaponClassNone
                    ? ResolveShieldTypeFromComponent(__0, __1)
                    : ArsenalCatalog.ShieldTypeNone;
                if (ArsenalPolicy.TryEvaluateRuneCompatibility(runeGuid, weaponClass, shieldType,
                        _config.EnableShieldRunes, _config.ShieldRunesAnyShield, out bool compatible))
                {
                    __result = compatible;
                    if (compatible && Interlocked.Increment(ref _compatLogs) <= 16)
                        Write("shield-rune ALLOW component shieldType=" + shieldType + " rune=" + runeGuid);
                }
            }
            catch (Exception e) { Error("compat-component", e); }
        }

        private static long ResolveItemGuidSafe(Frame f, EntityRef item)
        {
            if (!item.IsValid || !EntityRefExtensions.ExistsAndNotPendingDestruction(item, f)) return 0;
            var attachments = ItemsAPI.GetAttachments(f, item);
            return attachments == null ? 0 : attachments.OldItemId.Id.Value;
        }

        private static void AfterRuneScreenFilter(RuneScreen.__c__DisplayClass160_0 __instance, Frame __0, EntityRef __1, ref bool __result)
        {
            if (!IsViewActive() || !IsSimulationActiveForFrame(__0) || !_config.EnableShieldRunes) return;
            try
            {
                if (__instance == null || __0 == null) return;
                var screen = __instance.__4__this;
                if (screen == null || screen.InspectingUtility) return;
                var slot = screen.SelectedWeapon;
                if (slot == null) return;
                var weapon = slot.Item.Entity;
                if (!weapon.IsValid) return;

                long runeGuid = ResolveItemGuidSafe(__0, __1);
                if (runeGuid == 0 || !ArsenalPolicy.IsShieldRune(runeGuid)) return;

                int shieldType = ResolveShieldTypeFromEntity(__0, weapon);
                if (!ArsenalPolicy.IsShieldRuneCompatible(runeGuid, shieldType, _config.ShieldRunesAnyShield))
                {
                    __result = false;
                    return;
                }
                var runeRef = RunesAPI.GetRune(__0, ItemRef(runeGuid));
                if (runeRef.IsDefault || RunesAPI.Weapon.TryFindRune(__0, weapon, runeRef, out _))
                {
                    __result = false;
                    return;
                }
                __result = true;
                if (Interlocked.Increment(ref _runeScreenLogs) <= 16)
                    Write("rune-screen ALLOW shield rune=" + runeGuid + " on shieldType=" + shieldType);
            }
            catch (Exception e) { Error("rune-screen", e); }
        }

        // ---- Infrastructure helpers ---------------------------------------------------------

        private static void CaptureHero()
        {
            var session = _session;
            if (session == null) return;
            try
            {
                var view = ViewFrame.Active;
                ulong raw = 0;
                if (view != null && !view.IsDisposed)
                {
                    var players = view.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid)
                        raw = hero.Raw;
                }
                long previous = Interlocked.Exchange(ref session.HeroRaw, unchecked((long)raw));
                if (unchecked((ulong)previous) != raw && raw != 0) Write("hero bound=" + raw);
            }
            catch (Exception e) { Interlocked.Exchange(ref session.HeroRaw, 0); Error("hero", e); }
        }

        private static AssetGuid Guid(long value) => new AssetGuid { Value = value };
        private static AssetGuid MakeGuid(long value) => Guid(value);
        private static AssetRefHeroItemData ItemRef(long value) => new AssetRefHeroItemData { Id = Guid(value) };
        private static T Asset<T>(Frame f, long guid) where T : AssetObject =>
            f.Context.ResourceManager.GetAsset(Guid(guid))?.TryCast<T>();

        private static void PatchPrefix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string prefix, Type returns)
        {
            var method = FindMethod(type, name, args, returns);
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(ArsenalMod).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static void PatchPostfix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string postfix, Type returns)
        {
            var method = FindMethod(type, name, args, returns);
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(ArsenalMod).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static MethodInfo FindMethod(Type type, string name, Type[] args, Type returns)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, args, null);
            if (method == null || method.ReturnType != (returns ?? typeof(void)))
                throw new MissingMethodException(type.FullName, name);
            return method;
        }

        internal static void WriteLog(string line) => Write(line);
        internal static void Error(string context, Exception ex)
        {
            if (!ArsenalErrors.TryConsumeErrorBudget(context)) return;
            ArsenalErrors.LogErrorUnchecked(context, ex);
            Write("ERROR[" + context + "] " + ex.GetType().Name + ": " + ex.Message);
        }
        internal static void ReportError(string context, Exception ex) => Error(context, ex);
        internal static void ResetErrorBudget() => ArsenalErrors.ResetErrorBudget();

        private static void Write(string line)
        {
            if (Interlocked.Increment(ref _pendingCount) > 512) { Interlocked.Decrement(ref _pendingCount); return; }
            PendingLogs.Enqueue("[" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] " + line);
        }

        private static void Flush(int limit = 64)
        {
            if (PendingLogs.IsEmpty || string.IsNullOrEmpty(_logPath)) return;
            try
            {
                var batch = new List<string>();
                while (batch.Count < limit && PendingLogs.TryDequeue(out string line)) { Interlocked.Decrement(ref _pendingCount); batch.Add(line); }
                if (batch.Count > 0) File.AppendAllLines(_logPath, batch);
            }
            catch { }
        }
    }
}
