using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using MelonLoader;

[assembly: MelonInfo(typeof(TownEconomy.TownEconomyMod), "NRFW Town Economy", TownEconomy.TownEconomyPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace TownEconomy
{
    // T-057: Independent plugin restoring:
    //  A) Sacrament 10-vendor Tier 4 upgrades & L4-L6 restock tables with empty-shelf safety guards;
    //  B) 17 verified unreferenced unique/event enchantments & 8 vanilla real-GUID high-tier rings (stocked at Eleanor);
    //  C) Experimental native ORCA/RVO LocalAvoidanceSystem (default OFF).
    public sealed partial class TownEconomyMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static string _logPath;
        private static volatile bool _enabled;
        private static HarmonyLib.Harmony _owner;
        private static Nrfw.ShopDelivery _delivery = new();
        private static int _tickFaults, _tableDelay;
        private static IntPtr _worldStorage;

        // Feature toggles & settings
        private static bool _enableVendorTier4 = true;
        private static bool _enableUnreferencedEnchants = true;
        private static float _enchantWeightScale = 1.0f;
        private static bool _enableUnreleasedRings = true;
        private static bool _stockRingsAtEleanor = true;
        private static bool _enableRuneIcons = true;
        private static bool _soloOnlyGuard = true;
        private static bool _useEnglishText;
        private static MelonPreferences_Entry<bool> _avoidanceEnabledEntry;
        private static AvoidanceSettings _avoidance = new(
            TownEconomyPolicy.DefaultAvoidanceEnabled,
            TownEconomyPolicy.DefaultMaxAgents,
            TownEconomyPolicy.DefaultMaxObstacles,
            TownEconomyPolicy.DefaultUpdateInterval,
            TownEconomyPolicy.DefaultTimeHorizon,
            TownEconomyPolicy.DefaultBoundRadiusScale);

        // Per-session state (reset on CreateSystems)
        private static volatile int _sessionSoloState; // 0 = undecided, 1 = allowed, 2 = blocked (online)
        private static volatile int _sessionContentApplied;
        private static volatile int _sessionSelectionApplied;
        private static volatile int _sessionTableStocked;
        private static volatile int _sessionShelfTopupDone;
        private static volatile int _tier4AppliedCount;
        private static volatile int _enchantsAppliedCount;
        private static volatile int _ringsAppliedCount;
        private static int _sessionVerifiedFrames;
        private static int _runtimeErrors;

        public override void OnApplicationQuit()
        {
            Nrfw.ProcessLifetime.BeginQuit();
            _enabled = false;
            Flush();
        }

        public override void OnInitializeMelon()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWTownEconomy.log");
            Write("starting " + TownEconomyPolicy.Version + " (T-057)");

            var category = MelonPreferences.CreateCategory("NRFWTownEconomy", "NRFW Town Economy");
            _enableVendorTier4 = category.CreateEntry("enable_vendor_tier4", true,
                description: "Restore Sacrament vendor Level 4 upgrades and safe Level 4-6 restock tables (skips empty Groups=[] shelves).").Value;
            _enableUnreferencedEnchants = category.CreateEntry("enable_unreferenced_enchants", true,
                description: "Add 17 verified non-empty unreferenced unique/event enchantments into the random enchantment pool.").Value;
            _enchantWeightScale = TownEconomyPolicy.ClampEnchantWeightScale(category.CreateEntry("unreferenced_enchant_weight_scale", 1.0f,
                description: "Drop weight scale (0.05..5.0) for restored unreferenced enchantments.").Value);
            _enableUnreleasedRings = category.CreateEntry("enable_unreleased_rings", true,
                description: "Restore 8 vanilla real-GUID high-tier rings/medallions with lore-matched real QDB enchantments.").Value;
            _stockRingsAtEleanor = category.CreateEntry("stock_rings_at_eleanor", true,
                description: "Stock all 8 restored rings in Eleanor's L1-L4 tables and top up her existing solo shelves.").Value;
            _enableRuneIcons = category.CreateEntry("enable_rune_icons", true,
                description: "Replace shared placeholder icons on restored/unreleased shop runes with custom crisp rune icons.").Value;
            _soloOnlyGuard = category.CreateEntry("solo_only_guard", true,
                description: "Only run live shelf mutations and experimental avoidance in offline/solo sessions (prevents co-op desync).").Value;
            string textLang = category.CreateEntry("text_language", "zh",
                description: "Override text language for unnamed/placeholder rings and medallions: zh or en.").Value;
            _useEnglishText = string.Equals(textLang?.Trim(), "en", StringComparison.OrdinalIgnoreCase);

            _avoidanceEnabledEntry = category.CreateEntry("enable_local_avoidance", TownEconomyPolicy.DefaultAvoidanceEnabled,
                description: "Experimental: register native ORCA/RVO Avoidance.LocalAvoidanceSystem and set SimulationConfig.Ai.AvoidanceEnabled=true.");
            bool avoidOn = _avoidanceEnabledEntry.Value;
            int maxAgents = category.CreateEntry("avoidance_max_agents", TownEconomyPolicy.DefaultMaxAgents,
                description: "ORCA MaxAgents (clamped 4..128).").Value;
            int maxObstacles = category.CreateEntry("avoidance_max_obstacles", TownEconomyPolicy.DefaultMaxObstacles,
                description: "ORCA MaxObstacles (clamped 4..128).").Value;
            int updateInterval = category.CreateEntry("avoidance_update_interval", TownEconomyPolicy.DefaultUpdateInterval,
                description: "ORCA UpdateInterval in frames (clamped 1..10).").Value;
            float timeHorizon = category.CreateEntry("avoidance_time_horizon", TownEconomyPolicy.DefaultTimeHorizon,
                description: "ORCA TimeHorizon in seconds (clamped 0.1..3.0).").Value;
            float boundScale = category.CreateEntry("avoidance_bound_radius_scale", TownEconomyPolicy.DefaultBoundRadiusScale,
                description: "ORCA BoundRadiusScale (clamped 0.5..2.0).").Value;
            _avoidance = TownEconomyPolicy.SanitizeAvoidance(avoidOn, maxAgents, maxObstacles, updateInterval, timeHorizon, boundScale);

            if (!BuildGuard.TryVerify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write, out string guardReason))
            {
                _enabled = false;
                Write("DISABLED by build guard: " + guardReason);
                Flush();
                return;
            }

            var harmony = _owner = new HarmonyLib.Harmony("NRFW.TownEconomy");
            try
            {
                Patch(harmony, typeof(SystemSetup), "CreateSystems",
                    new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                    postfix: nameof(AfterCreateSystems),
                    returns: typeof(Il2CppReferenceArray<SystemBase>));

                Patch(harmony, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) },
                    prefix: nameof(BeforeContentInit),
                    postfix: nameof(AfterContentInit));

                Patch(harmony, typeof(SelectionSystem), "OnInit",
                    new[] { typeof(Frame) },
                    prefix: nameof(BeforeSelectionInit));

                Patch(harmony, typeof(VendorUpgradeActivityDirectorStrategyData), "CreateDirector",
                    new[] { typeof(Frame), typeof(RuntimeActivityRef) },
                    prefix: nameof(BeforeCreateVendorUpgradeDirector),
                    returns: typeof(RuntimeDirector));

                Patch(harmony, typeof(VendorInventoryRestockDirector), "TryRestockVendor", new[] { typeof(Frame) },
                    prefix: nameof(BeforeRestock), finalizer: nameof(AfterRestock));

                Patch(harmony, typeof(EndOfFrameSystem), "Update",
                    new[] { typeof(Frame) },
                    postfix: nameof(AfterEndOfFrame));

                _enabled = true;
                Write("installed " + TownEconomyPolicy.Version
                    + "; vendor_tier4=" + _enableVendorTier4
                    + "; enchants=" + _enableUnreferencedEnchants + " (x" + _enchantWeightScale.ToString("0.##", CultureInfo.InvariantCulture) + ")"
                    + "; rings=" + _enableUnreleasedRings + " (shop=" + _stockRingsAtEleanor + ")"
                    + "; rune_icons=" + _enableRuneIcons + " (" + RuneIconCatalog.AllSpecs.Length + ")"
                    + "; avoidance=" + _avoidance.Enabled + " (agents=" + _avoidance.MaxAgents + ", horizon=" + _avoidance.TimeHorizon.ToString("0.##", CultureInfo.InvariantCulture) + ")"
                    + "; solo_only=" + _soloOnlyGuard
                    + "; lang=" + (_useEnglishText ? "en" : "zh"));
            }
            catch (Exception e)
            {
                harmony.UnpatchSelf();
                _enabled = false;
                Write("DISABLED hook install failed: " + e.GetType().Name + ": " + e.Message);
            }
            Flush();
        }

        public override void OnUpdate()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (_enabled)
            {
                EnsureRingAndEnchantLocalization();
                EnsureRuneIconOverrides();
            }
            Flush();
        }

        public override void OnDeinitializeMelon()
        {
            _enabled = false;
            if (Nrfw.ProcessLifetime.IsQuitting)
            {
                Nrfw.FrameWriteGate.RetireStock(Write);
                Flush();
                return;
            }
            try { _owner?.UnpatchSelf(); }
            finally { _owner = null; ResetSessionState(); Flush(); }
        }

        private static void Patch(
            HarmonyLib.Harmony harmony,
            Type type,
            string methodName,
            Type[] parameterTypes,
            string prefix = null,
            string postfix = null,
            Type returns = null, string finalizer = null)
        {
            const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var method = type.GetMethod(methodName, Flags, null, parameterTypes, null);
            if (method == null || method.ReturnType != (returns ?? typeof(void)))
                throw new MissingMethodException(type.FullName, methodName);
            HarmonyMethod pre = prefix == null ? null : new HarmonyMethod(typeof(TownEconomyMod).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static));
            HarmonyMethod post = postfix == null ? null : new HarmonyMethod(typeof(TownEconomyMod).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static));
            if (finalizer != null) pre.priority = HarmonyLib.Priority.Last;
            harmony.Patch(method, prefix: pre, postfix: post, finalizer: finalizer == null ? null :
                new HarmonyMethod(typeof(TownEconomyMod).GetMethod(finalizer, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static void ResetSessionState()
        {
            Nrfw.FrameWriteGate.RetireStock(Write);
            DefinedRings.Clear();
            ConfirmedRingTables.Clear();
            _worldStorage = IntPtr.Zero;
            _tableDelay = 0;
            _delivery = new();
            _tickFaults = _runtimeErrors = 0;
            _localSystem = null;
            _avoidanceActive = _avoidanceFault = false;
            _sessionSoloState = 0;
            _sessionContentApplied = 0;
            _sessionSelectionApplied = 0;
            _sessionTableStocked = 0;
            _sessionShelfTopupDone = 0;
            _tier4AppliedCount = 0;
            _enchantsAppliedCount = 0;
            _ringsAppliedCount = 0;
            _sessionVerifiedFrames = 0;
        }

        private static bool IsSessionAllowed(Frame f, string context)
        {
            if (_worldStorage == IntPtr.Zero || f?.InstanceDataStorage?.Pointer != _worldStorage || !Nrfw.FrameWriteGate.Allows(f)) return false;
            if (!_soloOnlyGuard) return true;
            int state = _sessionSoloState;

            bool? offline = null;
            try
            {
                var game = f?.Game;
                if (game != null) offline = game.IsOffline;
            }
            catch (Exception e) { LogError("offline-read", e); }

            if (offline == null) return false;
            bool allowed = TownEconomyPolicy.AllowsSoloSessionMutation(offline, !_soloOnlyGuard);
            _sessionSoloState = allowed ? 1 : 2;
            if (state != _sessionSoloState) Write("session gate (" + context + "): offline=" + offline.Value + " allowed=" + allowed);
            return allowed;
        }

        // Non-generic asset lookup (avoids unspecialized IL2CPP Frame.FindAsset<T>).
        private static T FindAsset<T>(Frame f, long guid) where T : AssetObject
        {
            if (f == null || guid == 0) return null;
            var ag = new AssetGuid { Value = guid };
            var dyn = f.DynamicAssetDB?.FindAsset(ag);
            if (dyn != null)
            {
                var castDyn = dyn.TryCast<T>();
                if (castDyn != null) return castDyn;
            }
            return f.Context?.ResourceManager?.GetAsset(ag)?.TryCast<T>();
        }

        private static void LogError(string stage, Exception e)
        {
            if (Interlocked.Increment(ref _runtimeErrors) <= 15)
                Write("ERROR [" + stage + "] " + e.GetType().Name + ": " + e.Message);
        }

        private static void Write(string line)
        {
            string stamped = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " [TownEconomy] " + line;
            PendingLogs.Enqueue(stamped);
        }

        private static void Flush()
        {
            if (PendingLogs.IsEmpty || string.IsNullOrEmpty(_logPath)) return;
            try
            {
                using var writer = new StreamWriter(_logPath, append: true);
                while (PendingLogs.TryDequeue(out string line))
                    writer.WriteLine(line);
            }
            catch (Exception) { }
        }

        // ---- Harmony callbacks ----

        private static void AfterCreateSystems(RuntimeConfig __0, SimulationConfig __1, ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __result == null) return;
            try
            {
                ResetSessionState();
                SnapshotAvoidance(__result);
            }
            catch (Exception e)
            {
                LogError("CreateSystems", e);
            }
        }

        private static void BeforeSelectionInit(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __0 == null || _sessionSelectionApplied != 0) return;
            try
            {
                if (_worldStorage == IntPtr.Zero) _worldStorage = __0.InstanceDataStorage?.Pointer ?? IntPtr.Zero;
                if (!IsSessionAllowed(__0, "SelectionSystem.OnInit"))
                    return; // Do NOT latch while offline state is still undecided; fallback runs on first verified frame.
                if (Interlocked.Exchange(ref _sessionSelectionApplied, 1) != 0) return;
                if (_enableUnreferencedEnchants) ApplyUnreferencedEnchantments(__0);
                if (_enableUnreleasedRings) ApplyUnreleasedRingsDefinitions(__0);
            }
            catch (Exception e)
            {
                LogError("SelectionSystem.OnInit", e);
            }
        }

        private static void BeforeContentInit(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __0 == null || _sessionContentApplied != 0) return;
            try
            {
                if (_worldStorage == IntPtr.Zero) _worldStorage = __0.InstanceDataStorage?.Pointer ?? IntPtr.Zero;
                if (!IsSessionAllowed(__0, "InitializeContentSystem.OnInit"))
                {
                    return; // Do NOT latch if session solo state is still undecided (0).
                }
                if (_enableVendorTier4) ApplyVendorTier4All(__0);
                if (_enableUnreferencedEnchants) ApplyUnreferencedEnchantments(__0);
                if (_enableUnreleasedRings) ApplyUnreleasedRingsDefinitions(__0);
                _sessionContentApplied = 1;
            }
            catch (Exception e)
            {
                LogError("InitializeContentSystem.OnInit(pre)", e);
            }
        }

        private static void AfterContentInit(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __0 == null || _sessionTableStocked != 0) return;
            try
            {
                if (!IsSessionAllowed(__0, "InitializeContentSystem.OnInit(post)")) return;
                if ((!_enableUnreleasedRings || !_stockRingsAtEleanor) || (_sessionContentApplied != 0 && StockRingsInEleanorTables(__0))) _sessionTableStocked = 1;
            }
            catch (Exception e)
            {
                LogError("InitializeContentSystem.OnInit(post)", e);
            }
        }

        private static void BeforeCreateVendorUpgradeDirector(VendorUpgradeActivityDirectorStrategyData __instance, Frame __0, RuntimeActivityRef __1)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || !_enableVendorTier4 || __instance == null || __0 == null) return;
            try
            {
                if (!IsSessionAllowed(__0, "VendorUpgradeDirector.CreateDirector")) return;
                EnsureVendorDirectorTier4(__instance);
            }
            catch (Exception e)
            {
                LogError("CreateVendorUpgradeDirector", e);
            }
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (!_enabled || _tickFaults >= 3 || __0 == null || !__0.IsVerified) return;
                if (_worldStorage == IntPtr.Zero || __0.InstanceDataStorage?.Pointer != _worldStorage) return;
                TickAvoidance(__0);

                // Safe fallback if OnInit ran before f.Game was populated (undecided offline state).
                if (_sessionContentApplied == 0 || _sessionTableStocked == 0)
                {
                    if (!IsSessionAllowed(__0, "EndOfFrame.LateInit"))
                    {
                        return;
                    }
                    if (_sessionContentApplied == 0)
                    {
                        Write("late-applying TownEconomy assets on verified frame=" + __0.Number);
                        if (_enableVendorTier4) ApplyVendorTier4All(__0);
                        if (_enableUnreferencedEnchants) ApplyUnreferencedEnchantments(__0);
                        if (_enableUnreleasedRings) ApplyUnreleasedRingsDefinitions(__0);
                        _sessionContentApplied = 1;
                    }
                    if (_sessionTableStocked == 0 && _tableDelay-- <= 0)
                    {
                        _tableDelay = 59;
                        if (!_enableUnreleasedRings || !_stockRingsAtEleanor || StockRingsInEleanorTables(__0)) _sessionTableStocked = 1;
                    }
                }

                if (_sessionShelfTopupDone != 0) return;
                if (!_enableUnreleasedRings || !_stockRingsAtEleanor) { _sessionShelfTopupDone = 1; return; }
                if (++_sessionVerifiedFrames < 30) return;
                _sessionVerifiedFrames = -30;
                if (!IsSessionAllowed(__0, "EndOfFrame.ShelfTopup")) return;
                if (TopUpEleanorRingShelves(__0)) _sessionShelfTopupDone = 1;
            }
            catch (Exception e)
            {
                ++_tickFaults;
                LogError("EndOfFrame", e);
            }
        }

        // ---- Hub Bridge Helpers ----

        internal static bool IsEnabled => _enabled;
        internal static bool EnableVendorTier4 => _enableVendorTier4;
        internal static bool EnableUnreferencedEnchants => _enableUnreferencedEnchants;
        internal static float EnchantWeightScale => _enchantWeightScale;
        internal static bool EnableUnreleasedRings => _enableUnreleasedRings;
        internal static bool StockRingsAtEleanor => _stockRingsAtEleanor;
        internal static int Tier4AppliedCount => _tier4AppliedCount;
        internal static int EnchantsAppliedCount => _enchantsAppliedCount;
        internal static int RingsAppliedCount => _ringsAppliedCount;
        internal static int RuneIconsAppliedCount => _runeIconsAppliedCount;
        internal static bool AvoidancePrefEnabled => _avoidanceEnabledEntry?.Value ?? _avoidance.Enabled;
        internal static bool AvoidanceActiveThisSession => _avoidanceActive;
        internal static int SessionSoloState => _sessionSoloState;

        internal static bool SetAvoidancePrefNextSession(bool enabled)
        {
            if (!_enabled || _avoidanceEnabledEntry == null) return false;
            bool previous = _avoidanceEnabledEntry.Value;
            try { _avoidanceEnabledEntry.Value = enabled; MelonPreferences.Save(); }
            catch (Exception e) { _avoidanceEnabledEntry.Value = previous; LogError("ORCA pref-save", e); return false; }
            Write("enable_local_avoidance updated to " + enabled + " (takes effect on next realm load)");
            return true;
        }
    }
}
