using System;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Upgrades = Il2CppQuantum.SimulationConfig.WhisperUpgradesConfig;
using TierList = Il2CppSystem.Collections.Generic.List<Il2CppQuantum.SimulationConfig.WhisperUpgradesConfig.WhisperFeatureTier>;

namespace WorldExtras
{
    internal static unsafe class WhisperUpgradesModule
    {
        private sealed record Publication(long Generation, MoonQuantumGame Game, SimulationConfig Config,
            Upgrades Original, Upgrades Ready);
        private static readonly object Owner = new();
        private static Publication _published;
        private static Publication _owned;
        private static MoonQuantumGame _expected;
        private static long _generation;
        private static Action<string> _log;
        private static int _loadSyncLogs, _contributeLogs;
        private static bool _loggedUi, _loggedReject;
        private static FailureBudget _init = new(), _load = new(), _contribute = new(), _ui = new(), _reset = new();

        internal static bool ConfigPatched => Volatile.Read(ref _published)?.Generation == Interlocked.Read(ref _generation);
        internal static int LoadSyncedCount => Volatile.Read(ref _loadSyncLogs);
        internal static int ContributedCount => Volatile.Read(ref _contributeLogs);

        internal static void InstallLifecycle(HarmonyLib.Harmony harmony, Action<string> log)
        {
            _log = log;
            Patch(harmony, typeof(MoonQuantumGame), "OnGameStart", new[] { typeof(DeterministicFrame) }, nameof(BeforeGameStart));
            Patch(harmony, typeof(MoonQuantumGame), "OnDestroy", Type.EmptyTypes, nameof(AfterDestroy), true);
        }

        internal static void Install(HarmonyLib.Harmony harmony, Action<string> log)
        {
            _log = log;
            Patch(harmony, typeof(InitializeContentSystem), "OnInit", new[] {typeof(Frame)}, nameof(AfterContentInit), true);
            Patch(harmony, typeof(CerimWhisperData), "LoadPersistentData", new[] {typeof(Frame), typeof(IContentIntegrationContext),
                typeof(EntityRef), typeof(BaseEcsPersistentData)}, nameof(BeforeLoadPersistentData));
            Patch(harmony, typeof(CerimWhisperAPI), "AddContributedItem", new[] {typeof(Frame), typeof(EntityRef),
                typeof(CerimWhisperInstanceData).MakePointerType(), typeof(WhisperUpgradeContributedItem)}, nameof(BeforeAddContributedItem));
            Patch(harmony, typeof(WhisperUpgradeScreen), "OnEnable", Type.EmptyTypes, nameof(BeforeWhisperUpgradeScreenOnEnable));
            log("[whisper] hooks installed (4/4 + session lifecycle)");
        }

        private static void Patch(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string callback,
            bool postfix = false, Type returns = null)
        {
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var method = type.GetMethod(name, flags, null, args, null);
            if (method == null || method.ReturnType != (returns ?? typeof(void))) throw new MissingMethodException(type.FullName, name);
            var hook = new HarmonyMethod(typeof(WhisperUpgradesModule).GetMethod(callback, flags));
            harmony.Patch(method, prefix: postfix ? null : hook, postfix: postfix ? hook : null);
        }

        internal static void BeforeGameStart(MoonQuantumGame __instance) => Reset(__instance, "OnGameStart");

        internal static void AfterDestroy(MoonQuantumGame __instance)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                lock (Owner)
                {
                    if (_expected?.Pointer != __instance.Pointer && _owned?.Game.Pointer != __instance.Pointer) return;
                    Reset(null, "OnDestroy");
                }
            }
            catch (Exception e) { _reset.Fail(_log, "[whisper] destroy", e); }
        }

        private static bool RestoreOwned()
        {
            var p = _owned;
            if (p == null) return false;
            bool restore = p.Config.WhisperUpgrades?.Pointer == p.Ready.Pointer;
            if (restore) p.Config.WhisperUpgrades = p.Original;
            _owned = null;
            return restore;
        }

        internal static void Reset(MoonQuantumGame expected, string reason)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                lock (Owner)
                {
                    Interlocked.Increment(ref _generation);
                    _expected = null;
                    _loggedUi = _loggedReject = false;
                    _init = new(); _load = new(); _contribute = new(); _ui = new();
                    _loadSyncLogs = _contributeLogs = 0;
                    ItemCompendiumModule.ResetSession();
                    WorldExtrasMod.ResetUpdateBudget();
                    var p = Interlocked.Exchange(ref _published, null) ?? _owned;
                    bool restored = RestoreOwned();
                    if (p != null) Log($"[whisper] session={p.Generation} end={reason} restored={restored}");
                    _expected = expected;
                    _reset = new();
                }
            }
            catch (Exception e) { _reset.Fail(_log, "[whisper] reset " + reason, e); }
        }

        internal static void AfterContentInit(Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                lock (Owner)
                {
                    if (_init.Disabled || _expected == null || _published != null || __0 == null) return;
                    var game = __0.Game;
                    if (!WorldExtrasPolicy.CanWrite(__0.IsVerified, game?.IsOffline) || game.Pointer != _expected.Pointer)
                    {
                        Log($"[whisper] session={_generation} init skipped: not current verified offline frame");
                        return;
                    }
                    var config = __0.SimulationConfig;
                    if (config == null || _owned != null) return;
                    var original = config.WhisperUpgrades ?? throw new InvalidOperationException("missing WhisperUpgrades");
                    var ready = BuildReplacement(original);
                    var publication = new Publication(_generation, game, config, ready == original ? null : original, ready);
                    if (publication.Original != null)
                    {
                        _owned = publication;
                        try { config.WhisperUpgrades = ready; }
                        catch { RestoreOwned(); throw; }
                    }
                    Volatile.Write(ref _published, publication);
                    _init.Success();
                    Log($"[whisper] session={_generation} verified offline READY tiers={ready.FeatureTiers.Count} xpLevels={ready.ItemValueExpPerLevel.Length}");
                }
            }
            catch (Exception e) { _init.Fail(_log, "[whisper] init", e); }
        }

        private static bool IsCurrentOfflineFrame(Frame frame, Publication p)
        {
            if (p == null || p.Generation != _generation || frame == null) return false;
            var game = frame.Game;
            if (!WorldExtrasPolicy.CanWrite(frame.IsVerified, game?.IsOffline) || game.Pointer != p.Game.Pointer) return false;
            var config = frame.SimulationConfig;
            return config?.Pointer == p.Config.Pointer && config.WhisperUpgrades?.Pointer == p.Ready.Pointer;
        }

        // Read-only Unity ViewFrame.Active.GetQtn() is a predicted frame (IsVerified == false).
        private static bool IsCurrentOfflineSession(Frame frame, Publication p)
        {
            if (p == null || p.Generation != _generation || frame == null) return false;
            var game = frame.Game;
            if (game == null || !game.IsOffline || game.Pointer != p.Game.Pointer) return false;
            var config = frame.SimulationConfig;
            return config?.Pointer == p.Config.Pointer && config.WhisperUpgrades?.Pointer == p.Ready.Pointer;
        }

        internal static void BeforeLoadPersistentData(Frame __0, EntityRef __2, BaseEcsPersistentData __3)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                lock (Owner)
                {
                    var p = _published;
                    if (_load.Disabled || !IsCurrentOfflineFrame(__0, p)) return;
                    var data = __3?.TryCast<CerimWhisperData.EcsPersistentData>();
                    if (data == null) return;
                    int min = WorldExtrasPolicy.ComputeMinimumLevelForUnlockedFeatures((int)data.UnlockedFeatures,
                        CerimWhisperAPI.IsPrimaryWhisper(__0, __2), p.Ready.ItemValueExpPerLevel.Length);
                    if (data.Level < min)
                    {
                        data.Level = min;
                        if (++_loadSyncLogs <= 32) Log($"[whisper] session={p.Generation} synced entity={__2.Raw} level={min}");
                    }
                    _load.Success();
                }
            }
            catch (Exception e) { _load.Fail(_log, "[whisper] load", e); }
        }

        internal static bool BeforeAddContributedItem(Frame __0, EntityRef __1, CerimWhisperInstanceData* __2, WhisperUpgradeContributedItem __3)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return true;
            bool committed = false;
            try
            {
                lock (Owner)
                {
                    var p = _published;
                    if (_contribute.Disabled || __2 == null) return true;
                    if (!IsCurrentOfflineFrame(__0, p))
                    {
                        if (!_loggedReject) Log($"[whisper] session={_generation} contribution dropped: no matching verified offline publication; vanilla fallback");
                        _loggedReject = true;
                        return true;
                    }
                    var item = __0.Context?.ResourceManager?.GetAsset(__3.Item.Id)?.TryCast<HeroItemData>()
                        ?? throw new InvalidOperationException($"unresolved contribution item={__3.Item.Id.Value}; vanilla fallback");
                    long unit = CerimWhisperAPI.GetExpValueForItem(__0, item).RawValue;
                    int count = System.Math.Max(1, __3.Count);
                    long xp = unit > long.MaxValue / count ? long.MaxValue : checked(unit * count);
                    var next = WorldExtrasPolicy.AdvanceLevelAndExp(__2->Level, __2->CurrentLevelExp.RawValue, xp,
                        ReadExp(p.Ready.ItemValueExpPerLevel));
                    var exp = new FP { RawValue = next.ExpRaw };
                    __2->Level = next.Level;
                    __2->CurrentLevelExp = exp;
                    committed = true;
                    if (++_contributeLogs <= 64) Log($"[whisper] session={p.Generation} contributed whisper={__1.Raw} item={__3.Item.Id.Value} count={count} level={next.Level} expRaw={next.ExpRaw}");
                    _contribute.Success();
                    return false;
                }
            }
            catch (Exception e) { _contribute.Fail(_log, "[whisper] contribute", e); return !committed; }
        }

        internal static void BeforeWhisperUpgradeScreenOnEnable(WhisperUpgradeScreen __instance)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                lock (Owner)
                {
                    if (_ui.Disabled || _loggedUi || __instance == null) return;
                    var view = ViewFrame.Active;
                    var frame = view != null && !view.IsDisposed ? view.GetQtn() : null;
                    bool ready = IsCurrentOfflineSession(frame, _published);
                    Log($"[whisper] session={_generation} UI readOnly=True ready={ready}; {(ready ? "extended" : "vanilla fallback")}");
                    _loggedUi = true;
                    _ui.Success();
                }
            }
            catch (Exception e) { _ui.Fail(_log, "[whisper] UI", e); }
        }

        private static Upgrades BuildReplacement(Upgrades original)
        {
            var oldTiers = ReadTiers(original.FeatureTiers);
            var oldExp = ReadExp(original.ItemValueExpPerLevel);
            var tiers = WorldExtrasPolicy.BuildTargetTiers(oldTiers);
            int features = 0;
            foreach (var tier in tiers) features += tier.Features.Length;
            var exp = WorldExtrasPolicy.BuildTargetExpPerLevel(oldExp, features);
            string error = WorldExtrasPolicy.ValidateTierPlan(tiers, exp);
            if (error != null) throw new InvalidOperationException(error);
            if (Matches(oldTiers, oldExp, tiers, exp)) return original;

            var list = new TierList();
            foreach (var spec in tiers)
            {
                var flags = new Il2CppStructArray<WhisperFeatureUpgrades>(spec.Features.Length);
                for (int i = 0; i < spec.Features.Length; ++i) flags[i] = (WhisperFeatureUpgrades)spec.Features[i];
                list.Add(new Upgrades.WhisperFeatureTier { AvailableAtWhisperLevel = spec.AvailableAtWhisperLevel, FeaturesAvailableInTier = flags });
            }
            var curve = new Il2CppStructArray<FP>(exp.Length);
            for (int i = 0; i < exp.Length; ++i) curve[i] = new FP { RawValue = exp[i] };
            var ready = new Upgrades { FeatureTiers = list, ItemValueExpPerLevel = curve, RestEffects = original.RestEffects,
                GlobalItemValueMultiplier = original.GlobalItemValueMultiplier };
            if (!Matches(ReadTiers(ready.FeatureTiers), ReadExp(ready.ItemValueExpPerLevel), tiers, exp))
                throw new InvalidOperationException("detached tier/XP readback mismatch");
            return ready;
        }

        private static bool Matches(WhisperTierSpec[] a, long[] x, WhisperTierSpec[] b, long[] y)
        {
            if (!x.AsSpan().SequenceEqual(y) || a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; ++i)
                if (a[i].AvailableAtWhisperLevel != b[i].AvailableAtWhisperLevel || !a[i].Features.AsSpan().SequenceEqual(b[i].Features)) return false;
            return true;
        }

        private static WhisperTierSpec[] ReadTiers(TierList list)
        {
            var result = new WhisperTierSpec[list?.Count ?? 0];
            for (int i = 0; i < result.Length; ++i)
            {
                var tier = list[i];
                var arr = tier?.FeaturesAvailableInTier;
                var flags = new int[arr?.Length ?? 0];
                for (int j = 0; j < flags.Length; ++j) flags[j] = (int)arr[j];
                result[i] = new WhisperTierSpec(tier?.AvailableAtWhisperLevel ?? 0, flags);
            }
            return result;
        }

        private static long[] ReadExp(Il2CppStructArray<FP> arr)
        {
            var result = new long[arr?.Length ?? 0];
            for (int i = 0; i < result.Length; ++i) result[i] = arr[i].RawValue;
            return result;
        }

        private static void Log(string line) { try { _log?.Invoke(line); } catch { /* Best effort only. */ } }
    }
}
