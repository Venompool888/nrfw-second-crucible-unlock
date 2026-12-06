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
using Il2CppMoon.Forsaken.Effects;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using MelonLoader;

[assembly: MelonInfo(typeof(NRFWExotics.ExoticsMod), NRFWExotics.ExoticsPolicy.PluginName, NRFWExotics.ExoticsPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace NRFWExotics
{
    // T-059: Restores exotic offhand/special weapons (Jaw Gutter, Frigid Skull, Plague Whip),
    // 4 practical offhand Pipes built from the 8 shipped 3D pipe models, Snap Trap, and 3 prototype spells.
    // Modules A & C use shipped QDB GUIDs (safe to uninstall). Module B (Pipes) uses custom DynamicExplicit GUIDs:
    // unequip/discard custom pipes or back up saves before uninstalling or disabling enable_offhand_pipes.
    public sealed partial class ExoticsMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static string _logPath;
        private static volatile bool _enabled;
        private static ExoticsConfig _config = new();

        private static HarmonyLib.Harmony _simHarmony;
        private static HarmonyLib.Harmony _textHarmony;
        private static volatile bool _worldSimSeen;
        private static bool _textHooksAttempted;
        private static bool _menuHookSkipLogged;
        private static int _tickFaults;
        private static int _errorCount;

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWExotics.log");

            var category = MelonPreferences.CreateCategory("NRFWExotics", "NRFW Exotics (Offhands / Pipes / Traps / Prototype Spells)");
            bool masterEnabled = category.CreateEntry("enabled", true,
                description: "Master switch for NRFWExotics.").Value;
            bool enableExoticWeapons = category.CreateEntry("enable_exotic_weapons", true,
                description: "Module A: Repair & stock Jaw Gutter (hook), Frigid Skull (orb), and Plague Whip (whip) using shipped QDB GUIDs.").Value;
            bool enableOffhandPipes = category.CreateEntry("enable_offhand_pipes", true,
                description: "Module B: Construct & stock 4 practical offhand Pipes (Stolen Wisdom, Calabash Vitality, Golden Ember, Ranger's Gale) with real 3D pipe models.").Value;
            bool enableSnapTrap = category.CreateEntry("enable_snap_trap", true,
                description: "Module C1: Repair Snap Trap placement animation (placeTrap.qanim), enable drops, and stock stacks of 5 at Markos.").Value;
            bool enablePrototypeSpells = category.CreateEntry("enable_prototype_spells", true,
                description: "Module C2: Repair 3 placeholder prototype spells (Delayed Flame Eruption, Flame Shockwave, Short-Range Flame Bolt) and stock them at Eleanor.").Value;
            bool enableVendorStocking = category.CreateEntry("enable_vendor_stocking", true,
                description: "Inject enabled items into Sacrament vendor root tables (Fillmore, Markos, Eleanor) and top up existing offline shelves.").Value;
            bool useCustomPipePrefabs = category.CreateEntry("use_custom_pipe_prefabs", true,
                description: "Bind real shipped 3D pipe view prefabs (stolenWisdom, calabashPipe, goldenEmber, rangersPipe). False falls back to Tome template visual.").Value;
            bool enablePlagueWhipSoftPhysics = category.CreateEntry("enable_plague_whip_soft_physics", true,
                description: "Drive Plague Whip's 32-bone GPU SkinnedMeshRenderer with flexible lash physics.").Value;
            bool enablePlagueWhipInnatePlagueVfx = category.CreateEntry("enable_plague_whip_innate_plague_vfx", true,
                description: "Render Plague Whip's innate plague aura/particles along the whip cord (overridden by elemental oils/enchants).").Value;
            bool enablePlagueWhipTipBonus = category.CreateEntry("enable_plague_whip_tip_bonus", true,
                description: "Scale Plague Whip melee damage higher toward the whip tip (0.90x close up to 1.55x at the distal tip).").Value;
            bool enablePlagueWhipTelemetry = category.CreateEntry("enable_plague_whip_telemetry", true,
                description: "Record bounded whip-tail motion & hero action-state diagnostics to UserData/NRFWExotics_WhipTrace.log.").Value;
            bool enableJawGutterRestoration = category.CreateEntry("enable_jaw_gutter_restoration", true,
                description: "Master toggle for Jaw Gutter (jawGutter) native-grade offhand hook restoration (block/parry, hookshot, 3D tentacle, reflect spin).").Value;
            bool enableJawGutterHookshot = category.CreateEntry("enable_jaw_gutter_hookshot", true,
                description: "Enable Jaw Gutter Hookshot Pull (pulls normal/elite enemies; grapples hero to Boss/Giant enemies).").Value;
            bool enableJawGutterTentacle = category.CreateEntry("enable_jaw_gutter_tentacle", true,
                description: "Enable Jaw Gutter repaired 3D Summon Tentacle & Slam special (replaces missing QDB entity with tentaclePopupEntityData).").Value;
            bool enableJawGutterReflect = category.CreateEntry("enable_jaw_gutter_reflect", true,
                description: "Enable Jaw Gutter Lasso Spin projectile reflection & knockback special.").Value;
            string language = category.CreateEntry("text_language", "zh",
                description: "Localized item name/description language: zh or en.").Value;
            bool useEnglish = string.Equals(language?.Trim(), "en", StringComparison.OrdinalIgnoreCase);

            _config = new ExoticsConfig(
                EnableExoticWeapons: masterEnabled && enableExoticWeapons,
                EnableOffhandPipes: masterEnabled && enableOffhandPipes,
                EnableSnapTrap: masterEnabled && enableSnapTrap,
                EnablePrototypeSpells: masterEnabled && enablePrototypeSpells,
                EnableVendorStocking: masterEnabled && enableVendorStocking,
                UseCustomPipePrefabs: useCustomPipePrefabs,
                UseEnglishText: useEnglish,
                EnablePlagueWhipSoftPhysics: masterEnabled && enableExoticWeapons && enablePlagueWhipSoftPhysics,
                EnablePlagueWhipInnatePlagueVfx: masterEnabled && enableExoticWeapons && enablePlagueWhipInnatePlagueVfx,
                EnablePlagueWhipTipBonus: masterEnabled && enableExoticWeapons && enablePlagueWhipTipBonus,
                EnablePlagueWhipTelemetry: masterEnabled && enableExoticWeapons && enablePlagueWhipTelemetry,
                EnableJawGutterRestoration: masterEnabled && enableExoticWeapons && enableJawGutterRestoration,
                EnableJawGutterHookshot: masterEnabled && enableExoticWeapons && enableJawGutterRestoration && enableJawGutterHookshot,
                EnableJawGutterTentacle: masterEnabled && enableExoticWeapons && enableJawGutterRestoration && enableJawGutterTentacle,
                EnableJawGutterReflect: masterEnabled && enableExoticWeapons && enableJawGutterRestoration && enableJawGutterReflect);
            _nameTargets = ExoticsPolicy.GetEnabledNameMsgTargets(_config);

            string branch = ReadAssemblyMeta("GitBranch");
            string commit = ReadAssemblyMeta("GitCommit");
            Write("startup version=" + ExoticsPolicy.Version + " branch=" + branch + " commit=" + commit +
                  " modules: exoticWeapons=" + _config.EnableExoticWeapons +
                  "(whipPhysics=" + _config.EnablePlagueWhipSoftPhysics +
                  ",whipPlagueVfx=" + _config.EnablePlagueWhipInnatePlagueVfx +
                  ",whipTipBonus=" + _config.EnablePlagueWhipTipBonus +
                  ",whipTrace=" + _config.EnablePlagueWhipTelemetry +
                  ",jawGutter=" + _config.EnableJawGutterRestoration +
                  "[hook=" + _config.EnableJawGutterHookshot +
                  ",tentacle=" + _config.EnableJawGutterTentacle +
                  ",reflect=" + _config.EnableJawGutterReflect + "])" +
                  " pipes=" + _config.EnableOffhandPipes + "(prefabs=" + _config.UseCustomPipePrefabs + ")" +
                  " snapTrap=" + _config.EnableSnapTrap +
                  " protoSpells=" + _config.EnablePrototypeSpells +
                  " shop=" + _config.EnableVendorStocking +
                  " lang=" + (useEnglish ? "en" : "zh"));
            Write("UNINSTALL NOTICE: Module A (Jaw Gutter/Frigid Skull/Plague Whip) & Module C (Snap Trap/3 Prototype Spells) use shipped QDB GUIDs (safe to uninstall). Module B (4 Offhand Pipes) uses custom DynamicExplicit GUIDs (0xC00054303539xxxx): stop vendor stocking but keep definitions enabled for existing saves. Back up character AND realm before disabling definitions or uninstalling; clearing the backpack does not clear shelves.");

            try
            {
                ExoticsBuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception e)
            {
                _enabled = false;
                Write("DISABLED build guard failed: " + e.GetType().Name + ": " + e.Message);
                Flush();
                return;
            }

            if (!_config.EnableExoticWeapons && !_config.EnableOffhandPipes &&
                !_config.EnableSnapTrap && !_config.EnablePrototypeSpells)
            {
                _enabled = false;
                Write("all modules disabled in [NRFWExotics]; plugin idle");
                Flush();
                return;
            }

            _simHarmony = new HarmonyLib.Harmony("NRFW.Exotics.Sim");
            try
            {
                PatchPostfix(_simHarmony, typeof(SystemSetup), "CreateSystems",
                    new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                    nameof(AfterCreateSystems), typeof(Il2CppReferenceArray<SystemBase>));
                PatchPrefix(_simHarmony, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) }, nameof(BeforeContentInit), typeof(void));
                PatchPostfix(_simHarmony, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) }, nameof(AfterContentInit), typeof(void));
                PatchPostfix(_simHarmony, typeof(ArmamentSystem), "OnInit",
                    new[] { typeof(Frame) }, nameof(AfterArmamentSystemInit), typeof(void));
                PatchPostfix(_simHarmony, typeof(EndOfFrameSystem), "Update",
                    new[] { typeof(Frame) }, nameof(AfterEndOfFrame), typeof(void));
                PatchPostfix(_simHarmony, typeof(HeroWeaponView), "OnEquip",
                    Type.EmptyTypes, nameof(AfterHeroWeaponViewEquip), typeof(void));
                PatchPostfix(_simHarmony, typeof(HeroWeaponView), "OnUpdate",
                    new[] { typeof(float) }, nameof(AfterHeroWeaponViewUpdate), typeof(void));
                PatchPrefix(_simHarmony, typeof(HeroWeaponView), "CleanUp",
                    Type.EmptyTypes, nameof(BeforeHeroWeaponViewCleanUp), typeof(void));
                PatchPostfix(_simHarmony, typeof(WeaponEnchantmentEffect), "LateUpdateTick",
                    Type.EmptyTypes, nameof(AfterWeaponEnchantmentLateUpdate), typeof(void));
                PatchPostfix(_simHarmony, typeof(WeaponEnchantments), "GetActiveDamageSchool",
                    new[] { typeof(Frame) }, nameof(AfterWeaponEnchantmentsGetActiveDamageSchool), typeof(DamageSchool));
                PatchPostfix(_simHarmony, typeof(HeroPlagueWhipView), "OnEquip",
                    Type.EmptyTypes, nameof(AfterHeroPlagueWhipViewEquip), typeof(void));
                PatchPostfix(_simHarmony, typeof(HeroPlagueWhipView), "OnUpdate",
                    new[] { typeof(float) }, nameof(AfterHeroPlagueWhipViewUpdate), typeof(void));
                PatchPrefix(_simHarmony, typeof(HeroPlagueWhipView), "OnUnequip",
                    Type.EmptyTypes, nameof(BeforeHeroPlagueWhipViewUnequip), typeof(void));

                if (_config.EnableExoticWeapons && _config.EnablePlagueWhipTipBonus)
                    InstallPlagueWhipDamageHook();

                Releases.Bind("Exotics", PumpExoticsViews, () => _session == _viewSession ? _session?.Storage ?? IntPtr.Zero : IntPtr.Zero, () => _viewContext,
                    visit => { foreach (var v in PipeViews.Values) if (v.Pipe.ViewReady) visit(v.Wrapper, v.Rows.Insert); });
                _enabled = true;
                Write("sim hooks installed (12 targets / 13 patches)");
            }
            catch (Exception e)
            {
                try { _simHarmony.UnpatchSelf(); } catch { }
                _simHarmony = null;
                _enabled = false;
                Write("DISABLED sim hooks install failed: " + e.GetType().Name + ": " + e.Message);
            }

            Flush();
        }

        public override void OnDeinitializeMelon()
        {
            _enabled = false;
            StopPlagueWhipDamageHook();
            ResetSession();
            ResetJawGutterSim();
            DisposeAllJawGutterRigs();
            RetirePipeViews();
            DisposeEmbeddedIcons();
            Releases.Finish();
            _textHooksAttempted = _worldSimSeen = _menuHookSkipLogged = false;
            try { _textHarmony?.UnpatchSelf(); } catch { }
            try { _simHarmony?.UnpatchSelf(); } catch { }
            Flush();
        }

        public override void OnUpdate()
        {
            try
            {
                if (!_enabled) return;
                CaptureHero();
                TryInstallDeferredTextHooks();
                PumpExoticsViews();
            }
            catch (Exception e) { ReportError("unity-update", e); }
            finally { Flush(); }
        }

        // Deferred main-menu UI/text hooks: installed on the very first OnUpdate frame (after all plugins'
        // OnLateInitializeMelon JIT preflights have finished, before any simulation world can start).
        private static void TryInstallDeferredTextHooks()
        {
            if (_textHooksAttempted) return;
            if (_worldSimSeen)
            {
                if (!_menuHookSkipLogged)
                {
                    _menuHookSkipLogged = true;
                    Write("deferred text hooks SKIPPED: world simulation started before first main-menu frame; ItemNameMsg patching still provides item titles");
                }
                return;
            }

            _textHooksAttempted = true;
            _textHarmony = new HarmonyLib.Harmony("NRFW.Exotics.Text");
            try
            {
                PatchPostfix(_textHarmony, typeof(HeroItemDataAsset), "GetName", Type.EmptyTypes,
                    nameof(AfterItemGetName), typeof(string));
                PatchPostfix(_textHarmony, typeof(HeroItemDataAsset), "GetDescription", Type.EmptyTypes,
                    nameof(AfterItemGetDescription), typeof(string));
                Write("deferred text hooks installed (2/2) at main menu");
            }
            catch (Exception e)
            {
                try { _textHarmony.UnpatchSelf(); } catch { }
                _textHarmony = null;
                Write("deferred text hooks FAILED: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (!_enabled || __result == null) return;
            _worldSimSeen = true;
            _tickFaults = _errorCount = 0;
            ResetSession();
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            try
            {
                if (!_enabled || _tickFaults >= 3 || __0 == null || !__0.IsVerified) return;
                TickVendorShelves(__0);
                _tickFaults = 0;
                TickJawGutterSim(__0);
            }
            catch (Exception e)
            {
                ++_tickFaults;
                ReportError("end-of-frame", e);
            }
        }

        private static void CaptureHero()
        {
            var session = _session;
            if (session == null || session.HeroFaults >= 3) return;
            try
            {
                var view = ViewFrame.Active;
                ulong raw = 0;
                if (view != null && !view.IsDisposed && Releases.LiveStorage() == session.Storage)
                {
                    var players = view.Players.Item2;
                    if (players != null && players.TryGetBoundHeroEntity(out EntityRef hero) && hero.IsValid)
                        raw = hero.Raw;
                }
                long prev = Interlocked.Exchange(ref session.HeroRaw, unchecked((long)raw));
                if (unchecked((ulong)prev) != raw && raw != 0) Write("hero bound=" + raw);
            }
            catch (Exception e) { Interlocked.Exchange(ref session.HeroRaw, 0); ++session.HeroFaults; ReportError("hero", e); }
        }

        private static bool IsOfflineFrame(Frame f)
        {
            try { return f?.Game?.IsOffline == true; }
            catch (Exception e) { ReportError("offline-read", e); return false; }
        }

        private static AssetGuid MakeGuid(long value) => new AssetGuid { Value = value };
        private static AssetRefHeroItemData ItemRef(long value) => new AssetRefHeroItemData { Id = MakeGuid(value) };
        private static T Asset<T>(Frame f, long guid) where T : AssetObject
        {
            var id = MakeGuid(guid);
            return f.Context.ResourceManager.GetAsset(id)?.TryCast<T>()
                ?? f.DynamicAssetDB?.FindAsset(id)?.TryCast<T>();
        }

        private static string HexId(long value) => "0x" + unchecked((ulong)value).ToString("X16");

        private static string ReadAssemblyMeta(string key)
        {
            try
            {
                foreach (var attr in typeof(ExoticsMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                    if (attr.Key == key && !string.IsNullOrEmpty(attr.Value)) return attr.Value;
            }
            catch { }
            return "unknown";
        }

        private static void PatchPrefix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string handler, Type returns)
        {
            var method = ResolveMethod(type, name, args, returns);
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(ExoticsMod).GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static void PatchPostfix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string handler, Type returns)
        {
            var method = ResolveMethod(type, name, args, returns);
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(ExoticsMod).GetMethod(handler, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static MethodInfo ResolveMethod(Type type, string name, Type[] args, Type returns)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, args, null);
            if (method == null || method.ReturnType != (returns ?? typeof(void)))
                throw new MissingMethodException(type.FullName, name);
            return method;
        }

        private static void ReportError(string stage, Exception e)
        {
            if (Interlocked.Increment(ref _errorCount) <= 25)
                Write("ERROR[" + stage + "] " + e.GetType().Name + ": " + e.Message);
        }

        private static void Write(string line) =>
            PendingLogs.Enqueue("[" + DateTime.UtcNow.ToString("HH:mm:ss.fff") + "] " + line);

        private static void Flush()
        {
            FlushWhipTrace();
            if (PendingLogs.IsEmpty || string.IsNullOrEmpty(_logPath)) return;
            try
            {
                var batch = new List<string>();
                while (PendingLogs.TryDequeue(out string line)) batch.Add(line);
                if (batch.Count > 0) File.AppendAllLines(_logPath, batch);
            }
            catch { }
        }
    }
}
