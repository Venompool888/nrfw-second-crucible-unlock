using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using MelonLoader;
using Nrfw;

[assembly: MelonInfo(typeof(Spectre.SpectreMod), Spectre.SpectreMod.PluginName, NrfwPluginVersion.Value, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace Spectre
{
    // Ports the spectre (幽灵术) utility rune and persistent invisibility system from excavation to public:
    //   1. Registers missing InvisibilitySystem and unlocks spectre Action Layer-1 movement in offline sessions.
    //   2. Dynamically attaches InvisibilityVisualEffect to HeroView and syncs armor/body/weapon renderers.
    //   3. Guards empty InvisibilityActionView timelines against NullReferenceException.
    //   4. Stocks the spectre utility rune in Eleanor's enchanting shop (L1/L4/L5/L6 tables + L1-L6 live shelves).
    public sealed partial class SpectreMod : MelonMod
    {
        internal const string PluginName = "NRFW Spectre";
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static readonly List<string> FileLogBatch = new(); // main thread only
        private static long _nextLogFlushMs;
        private static string _logPath;
        private static HarmonyLib.Harmony _harmony;
        private static volatile bool _enabled;
        private static volatile bool _quitting;
        private static volatile bool _visualDisabled;
        private static int _errors;
        private static int _visualErrors;

        // Preferences
        private static bool _invisibilityEnabled = true;
        private static bool _spectreInShop = true;
        private static float _fadeInDuration = SpectrePolicy.DefaultSmoothFadeInDuration;
        private static bool _castAudioEnabled = true;
        private static bool _diagnosticsEnabled;
        private static bool _onlineHotSlim = true;
        private static volatile bool _hotSlimmedOnline;
        private static bool _hotSlimSystemDisabledLogged;
        private static SpectreCoopMode _coopMode = SpectreCoopMode.Auto;

        // Per-session state
        private static long _heroRaw;
        private static int _heroSettleFrames;
        private static int _shelfPollCountdown;
        private static volatile int _coopState; // 0 = undecided, 1 = offline/normal, 2 = safe
        private static bool _coopLocalSkipLogged;

        public override void OnInitializeMelon()
        {
            NrfwBuildInfo.LogStartup(PluginName, message => LoggerInstance.Msg(message), message => LoggerInstance.Warning(message));
            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWSpectre.log");

            var category = MelonPreferences.CreateCategory("NRFWSpectre", "NRFW Spectre");
            _invisibilityEnabled = category.CreateEntry("invisibility_enabled", true,
                description: "Register missing InvisibilitySystem, enable persistent invisibility movement handoff (offline), attach InvisibilityVisualEffect to HeroView, and guard empty InvisibilityActionView timelines.").Value;
            _spectreInShop = category.CreateEntry("spectre_in_shop", true,
                description: "Add the spectre utility rune to Eleanor's restock tables and top up her existing shelves in offline sessions.").Value;
            float rawFadeInDuration = category.CreateEntry("invis_fade_in_duration", SpectrePolicy.DefaultSmoothFadeInDuration,
                description: "Presentation only: smooth fade-in duration (seconds, 0.15-1.50) from opaque to translucent invisibility.").Value;
            _fadeInDuration = SpectrePolicy.ClampFadeInDuration(rawFadeInDuration);
            _castAudioEnabled = category.CreateEntry("invis_cast_audio_enabled", true,
                description: "Presentation only: play matched Wwise cast/whoosh/blink audio cues when casting spectre.").Value;
            string coopText = category.CreateEntry("coop_sync", SpectrePolicy.DefaultCoopMode,
                description: "Co-op safety mode: auto = skip shop restock/shelf top-up in online sessions; on = always safe; off = never safe.").Value;
            _coopMode = SpectrePolicy.ParseCoopMode(coopText);
            _onlineHotSlim = category.CreateEntry("online_hot_slim", true,
                description: "T-165 online hot-slimming: in online rooms, automatically disable Spectre when any active peer lacks or mismatches it.").Value;
            _diagnosticsEnabled = category.CreateEntry("diagnostics_enabled", false,
                description: "Diagnostic only: emit verbose per-cast, hero-binding, audio, and visual sync logs.").Value;

            Write("startup version=" + NrfwPluginVersion.Value + " branch=" + ReadAssemblyMeta("GitBranch") +
                  " commit=" + ReadAssemblyMeta("GitCommit") +
                  " modules=[invis=" + _invisibilityEnabled + " shop=" + _spectreInShop +
                  " fadeIn=" + _fadeInDuration.ToString("0.##", CultureInfo.InvariantCulture) + "s" +
                  " audio=" + _castAudioEnabled +
                  " coop=" + SpectrePolicy.CoopModeText(_coopMode) +
                  " hotSlim=" + _onlineHotSlim +
                  " diag=" + _diagnosticsEnabled + "]");

            try
            {
                SpectreBuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception e)
            {
                _enabled = false;
                LoggerInstance.Warning("NRFW Spectre disabled (game build mismatch / 已停用，游戏版本不匹配): " + e.Message);
                Write("DISABLED build guard failed: " + e.GetType().Name + ": " + e.Message);
                Flush(force: true);
                return;
            }

            var harmony = new HarmonyLib.Harmony("NRFW.Spectre");
            _harmony = harmony;
            try
            {
                // Core simulation lifecycle hooks
                PatchPostfix(harmony, typeof(SystemSetup), "CreateSystems",
                    new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                    nameof(AfterCreateSystems), typeof(Il2CppReferenceArray<SystemBase>));
                PatchPostfix(harmony, typeof(EndOfFrameSystem), "Update",
                    new[] { typeof(Frame) }, nameof(AfterEndOfFrame));
                PatchPostfix(harmony, typeof(InitializeContentSystem), "OnInit",
                    new[] { typeof(Frame) }, nameof(AfterInitializeContent));

                // Invisibility simulation handoff + Unity view presentation + empty-timeline guard
                if (_invisibilityEnabled)
                {
                    PatchPrefix(harmony, typeof(ActionData), "CanExecute",
                        new[] { typeof(Frame), typeof(EntityRef) }, nameof(BeforeActionDataCanExecute), typeof(bool));
                    PatchPrefix(harmony, typeof(InvisibilityActionData), "Execute",
                        new[] { typeof(Frame), typeof(EntityRef) }, nameof(BeforeInvisibilityActionExecute), typeof(bool));
                    PatchPostfix(harmony, typeof(InvisibilityActionData), "Execute",
                        new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterInvisibilityActionExecute), typeof(bool));
                    PatchPostfix(harmony, typeof(InvisibilityActionData), "Update",
                        new[] { typeof(Frame), typeof(EntityRef), typeof(FP) }, nameof(AfterInvisibilityActionUpdate));
                    PatchPostfix(harmony, typeof(InvisibilityActionData), "HasFinished",
                        new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterInvisibilityHasFinished), typeof(bool));
                    PatchPrefix(harmony, typeof(InvisibilityActionData), "PerformCleanup",
                        new[] { typeof(Frame), typeof(EntityRef), typeof(bool) }, nameof(BeforeInvisibilityPerformCleanup));
                    PatchPostfix(harmony, typeof(InvisibilitySystem), "OnDamageResolved",
                        new[] { typeof(Frame), typeof(Damage), typeof(DamageResponse) }, nameof(AfterInvisibilityDamageResolved));
                    PatchPostfix(harmony, typeof(InvisibilitySystem), "OnPlayerDied",
                        new[] { typeof(Frame), typeof(EntityRef), typeof(Damage), typeof(DamageResponse), typeof(int) }, nameof(AfterInvisibilityPlayerDied));
                    PatchPostfix(harmony, typeof(HeroView), "OnEnable", Type.EmptyTypes, nameof(AfterHeroViewOnEnable));
                    PatchPostfix(harmony, typeof(HeroView), "OnBoundToEntity",
                        new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterHeroViewBoundToEntity));
                    PatchPrefix(harmony, typeof(InvisibilityVisualEffect), "OnInvisibilityActivated",
                        new[] { typeof(EventInvisibilityActivated) }, nameof(BeforeInvisibilityActivated));
                    PatchPostfix(harmony, typeof(InvisibilityVisualEffect), "OnInvisibilityActivated",
                        new[] { typeof(EventInvisibilityActivated) }, nameof(AfterInvisibilityActivated));
                    PatchPostfix(harmony, typeof(InvisibilityVisualEffect), "OnInvisibilityDeactivated",
                        new[] { typeof(EventInvisibilityDeactivated) }, nameof(AfterInvisibilityDeactivated));
                    PatchPrefix(harmony, typeof(TimelineActionView), "OnStartView",
                        Type.EmptyTypes, nameof(BeforeTimelineStartView));
                    PatchPrefix(harmony, typeof(TimelineActionView), "OnUpdateView",
                        new[] { typeof(float) }, nameof(BeforeTimelineUpdateView));
                }

                _enabled = true;
                Write("installed all enabled hooks cleanly");
                string slimSig = (!_invisibilityEnabled && !_spectreInShop)
                    ? string.Empty
                    : OnlineSlimmingPolicy.ComputeSignature(
                        OnlineSlimmingPolicy.ModSpectre,
                        1,
                        $"ver={NrfwPluginVersion.Value}|invis={_invisibilityEnabled}|shop={_spectreInShop}");
                OnlineSlimmingCoordinator.RegisterMod(
                    OnlineSlimmingPolicy.ModSpectre,
                    "幽灵术",
                    slimSig,
                    _onlineHotSlim,
                    isOfflineOnly: false,
                    OnHotSlimVerdictChanged,
                    Write,
                    Write);
            }
            catch (Exception e)
            {
                try { harmony.UnpatchSelf(); }
                catch (Exception) { }
                _harmony = null;
                _enabled = false;
                LoggerInstance.Warning("NRFW Spectre hook install failed: " + e.GetType().Name + ": " + e.Message);
                Write("DISABLED hook install failed: " + e.GetType().Name + ": " + e.Message);
            }
            Flush(force: true);
        }

        public override void OnApplicationQuit()
        {
            _quitting = true;
            OnlineSlimmingCoordinator.UnregisterMod(OnlineSlimmingPolicy.ModSpectre, notifyRoom: false);
            Flush(force: true);
        }

        public override void OnDeinitializeMelon()
        {
            OnlineSlimmingCoordinator.UnregisterMod(OnlineSlimmingPolicy.ModSpectre, notifyRoom: false);
            if (_quitting)
            {
                Write("lifetime=process-exit cleanup=managed-only");
                Flush(force: true);
                return;
            }
            _enabled = false;
            try { _harmony?.UnpatchSelf(); }
            catch (Exception) { }
            _harmony = null;
            ResetSessionState();
            Write("lifetime=hot-unload cleanup=unpatched");
            Flush(force: true);
        }

        public override void OnUpdate()
        {
            if (_quitting)
            {
                Flush(force: true);
                return;
            }
            if (_enabled)
            {
                CaptureHero();
                if (_invisibilityEnabled && !_visualDisabled && !_hotSlimmedOnline)
                {
                    EnsureHeroVisualEffectFromTracker();
                    UpdateSpectreCastAudioAndFade();
                }
            }
            Flush();
        }

        // ---- Simulation lifecycle ---------------------------------------------------------------

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (_quitting || !_enabled || __result == null) return;
            ResetSessionState();
            if (!_invisibilityEnabled) return;
            if (!OnlineSlimmingCoordinator.IsModAllowedForSystemSetup(OnlineSlimmingPolicy.ModSpectre))
            {
                Write("[hot-slim] SKIPPED appending InvisibilitySystem");
                return;
            }
            RegisterMissingInvisibilitySystem(ref __result);
        }

        private static void AfterInitializeContent(Frame __0)
        {
            if (_quitting || !_enabled || __0 == null) return;
            if (!_invisibilityEnabled && !_spectreInShop) return;
            if (IsHotSlimmed(__0))
            {
                Write("[hot-slim] SKIPPED InitSpectreAndShop");
                return;
            }
            try
            {
                InitSpectreAndShop(__0);
            }
            catch (Exception e) { Error("content-init", e); }
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (_quitting || !_enabled || __0 == null || !__0.IsVerified) return;
            if (IsHotSlimmed(__0))
            {
                try
                {
                    if (_invisibilitySystem != null && _invisibilitySystem.IsEnabledInHierarchy(__0))
                    {
                        _invisibilitySystem.Disable(__0);
                        if (!_hotSlimSystemDisabledLogged)
                        {
                            _hotSlimSystemDisabledLogged = true;
                            Write("[hot-slim] disabled InvisibilitySystem in online world");
                        }
                    }
                    if (PersistentInvis.Count > 0) ClearPersistentInvisibility();
                }
                catch (Exception e) { Error("hot-slim-eof", e); }
                return;
            }
            try
            {
                bool confirmedOffline = IsConfirmedOffline(__0);
                if (_invisibilityEnabled)
                {
                    EnsureInvisibilitySystemEnabled(__0);
                    if (SpectrePolicy.AllowPersistentHandoff(confirmedOffline))
                        UpdatePersistentInvisibility(__0);
                    else if (PersistentInvis.Count > 0)
                        ClearPersistentInvisibility();
                }

                bool safe = IsSessionCoopSafe(__0);
                if (safe)
                {
                    if (!_coopLocalSkipLogged && _spectreInShop)
                    {
                        _coopLocalSkipLogged = true;
                        Write("coop-sync safe mode active: skipping Eleanor shelf top-up");
                    }
                    return;
                }

                if (!_spectreInShop || !confirmedOffline || !HasPendingEleanorShelves()) return;

                var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref _heroRaw)) };
                if (!hero.IsValid || !InventoryAPI.GetInventoryEntity(__0, hero).IsValid)
                {
                    _heroSettleFrames = 0;
                    _shelfPollCountdown = 0;
                    return;
                }
                if (_heroSettleFrames < SpectrePolicy.ShelfSettleFrames && ++_heroSettleFrames < SpectrePolicy.ShelfSettleFrames)
                    return;
                if (_shelfPollCountdown > 0)
                {
                    --_shelfPollCountdown;
                    return;
                }
                _shelfPollCountdown = SpectrePolicy.ShelfCheckIntervalFrames;
                TopUpEleanorSpectreShelves(__0);
            }
            catch (Exception e) { Error("end-of-frame", e); }
        }

        private static void ResetSessionState()
        {
            _coopState = 0;
            _coopLocalSkipLogged = false;
            _hotSlimSystemDisabledLogged = false;
            _heroSettleFrames = 0;
            _shelfPollCountdown = 0;
            Interlocked.Exchange(ref _heroRaw, 0L);
            ResetInvisibilitySession();
        }

        // ---- Co-op safety & online hot-slimming -------------------------------------------------

        private static void OnHotSlimVerdictChanged(bool allowed, string detail)
        {
            _hotSlimmedOnline = OnlineSlimmingCoordinator.IsInOnlineRoom() && !allowed;
            Write(detail);
        }

        private static bool IsHotSlimmed(Frame f)
        {
            if (f != null)
                return !OnlineSlimmingCoordinator.IsModAllowed(
                    OnlineSlimmingPolicy.ModSpectre,
                    OnlineSlimmingCoordinator.TryReadOffline(f));
            return _hotSlimmedOnline;
        }

        private static bool IsSessionCoopSafe(Frame f)
        {
            int state = _coopState;
            if (state != 0) return state == 2;
            bool verified = false;
            try { verified = f != null && f.IsVerified; }
            catch (Exception) { }
            return verified ? DecideCoopState(f) : SpectrePolicy.SafeWhileUndecided(_coopMode);
        }

        private static bool DecideCoopState(Frame f)
        {
            bool? offline = TryReadSessionOffline(f, out string source);
            bool safe = SpectrePolicy.IsCoopSafe(_coopMode, offline);
            _coopState = safe ? 2 : 1;
            Write("coop-sync session offline=" + (offline.HasValue ? offline.Value.ToString() : "?") + " (" + source + ")" +
                  " mode=" + SpectrePolicy.CoopModeText(_coopMode) + " safe=" + safe +
                  " config=" + ComputeConfigDigest().ToString("X16", CultureInfo.InvariantCulture));
            return safe;
        }

        private static bool AllowShopRowsNow(Frame f)
        {
            bool? offline = TryReadSessionOffline(f, out _);
            bool allowed = SpectrePolicy.AllowShopRows(_coopMode, offline);
            if (!allowed)
                Write("coop-sync SKIP Eleanor restock table write (offline=" + (offline.HasValue ? offline.Value.ToString() : "?") +
                      " mode=" + SpectrePolicy.CoopModeText(_coopMode) + ")");
            return allowed;
        }

        private static bool? TryReadSessionOffline(Frame f, out string source)
        {
            bool? offline = null;
            source = "none";
            try
            {
                var game = f?.Game;
                if (game != null)
                {
                    offline = game.IsOffline;
                    source = "game";
                    return offline;
                }
                source = "no-game";
            }
            catch (Exception e) { source = "game-" + e.GetType().Name; }

            try
            {
                if (f != null && f.IsVerified)
                {
                    offline = f.IsAuthoritativeVerified;
                    source += ",frame";
                }
            }
            catch (Exception e) { source += ",frame-" + e.GetType().Name; }
            return offline;
        }

        private static ulong ComputeConfigDigest()
        {
            var sb = new StringBuilder();
            sb.Append(NrfwPluginVersion.Value).Append('|')
              .Append(_invisibilityEnabled).Append('|')
              .Append(_spectreInShop);
            return SpectrePolicy.Digest(sb.ToString());
        }

        // ---- Shared helpers ---------------------------------------------------------------------

        private static T Asset<T>(Frame f, long guid) where T : AssetObject =>
            f?.Context?.ResourceManager?.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>();

        private static void CaptureHero()
        {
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
                long previous = Interlocked.Exchange(ref _heroRaw, unchecked((long)raw));
                if (unchecked((ulong)previous) != raw && raw != 0 && _diagnosticsEnabled)
                    Write("hero bound=" + raw);
            }
            catch (Exception e) { VisualError("capture-hero", e); }
        }

        private static void PatchPostfix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string postfix, Type returns = null)
        {
            var method = ResolveMethod(type, name, args, returns);
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(SpectreMod).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static void PatchPrefix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string prefix, Type returns = null)
        {
            var method = ResolveMethod(type, name, args, returns);
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(SpectreMod).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static MethodInfo ResolveMethod(Type type, string name, Type[] args, Type returns)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static, null, args, null);
            if (method == null || method.ReturnType != (returns ?? typeof(void)))
                throw new MissingMethodException(type.FullName, name + "(" + string.Join(", ", Array.ConvertAll(args, a => a.Name)) + ")");
            return method;
        }

        private static string ReadAssemblyMeta(string key)
        {
            try
            {
                foreach (var attr in typeof(SpectreMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
                    if (attr.Key == key && !string.IsNullOrEmpty(attr.Value)) return attr.Value;
            }
            catch (Exception) { }
            return "unknown";
        }

        private static void Error(string stage, Exception e)
        {
            int count = Interlocked.Increment(ref _errors);
            if (count <= 10) Write(stage + " ERROR " + e.GetType().Name + ": " + e.Message);
            if (count == 10) Write("error log capped at 10 entries; continuing safely");
        }

        private static void VisualError(string stage, Exception e)
        {
            int count = Interlocked.Increment(ref _visualErrors);
            if (count <= 10) Write("visual " + stage + " ERROR " + e.GetType().Name + ": " + e.Message);
            if (count == 10)
            {
                _visualDisabled = true;
                Write("visual presentation disabled after 10 errors; simulation unaffected");
            }
        }

        private static void WriteDiagnostic(string text)
        {
            if (_diagnosticsEnabled) Write(text);
        }

        private static void Write(string text)
        {
            if (PendingLogs.Count < 512)
                PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + text);
        }

        private static void Flush(bool force = false)
        {
            if (string.IsNullOrEmpty(_logPath)) return;
            int remaining = force ? PendingLogs.Count : 64;
            while (remaining-- > 0 && PendingLogs.TryDequeue(out string line))
                FileLogBatch.Add(line);
            long now = Environment.TickCount64;
            if (!SpectrePolicy.ShouldFlushLogBatch(FileLogBatch.Count, force, now, _nextLogFlushMs)) return;
            _nextLogFlushMs = now + SpectrePolicy.LogFlushIntervalMs;
            try { File.AppendAllLines(_logPath, FileLogBatch); }
            catch (Exception) { }
            finally { FileLogBatch.Clear(); }
        }
    }
}
