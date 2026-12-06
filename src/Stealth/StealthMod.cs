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

[assembly: MelonInfo(typeof(Stealth.StealthMod), "NRFW Stealth", Stealth.StealthPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace Stealth
{
    // T-046: Restores the shipped-but-dormant stealth assassin loop on public build 22928553:
    //   Module A: InvisibilitySystem + HeroView InvisibilityVisualEffect + empty-timeline guard + spectre rune acquisition
    //   Module B: Sidling (wall sneak) & wall-tap via PluginInstanceDebugFlags + combat AI GroupAlertRadius
    //   Module C: Full 29-class melee Riposte finisher coverage for humanoid & bruiser configs
    public sealed partial class StealthMod : MelonMod
    {
        private static readonly Nrfw.PendingFileLog PendingLogs = new();
        private static string _logPath;
        private static bool _installed;
        private static bool _enabled => _installed && !Nrfw.ProcessLifetime.IsQuitting;
        private static int _errors;

        // Preferences
        private static bool _invisibilityEnabled = true;
        private static bool _spectreInShop = true;
        private static float _fadeInDuration = StealthPolicy.DefaultSmoothFadeInDuration;
        private static bool _castAudioEnabled = true;
        private static bool _sidlingEnabled = true;
        private static bool _autoSneakingEnabled;
        private static WallSneakMode _wallSneakMode = WallSneakMode.Undetected;
        private static bool _relaxedWallSneakEnabled = true;
        private static float _groupAlertRadiusMeters = StealthPolicy.DefaultGroupAlertRadiusMeters;
        private static bool _riposteAllMeleeEnabled = true;
        private static StealthCoopMode _coopMode = StealthCoopMode.Auto;

        private static MelonPreferences_Entry<string> _grantCharacterEntry;
        private static MelonPreferences_Entry<string> _grantedCharactersEntry;
        private static string _targetCharacter = "";
        private static volatile bool _grantRequested;
        private static volatile bool _grantDone;
        private static volatile bool _hubSpectreGrantQueued;
        private static volatile string _grantedName = "";
        private static ulong _lastRejectedHero;

        // Per-session state
        private static long _heroRaw;
        private static int _heroSettleFrames;
        private static volatile int _coopState; // 0 = undecided, 1 = offline/normal, 2 = safe
        private static bool _coopLocalSkipLogged;

        public override void OnApplicationQuit()
        {
            Nrfw.ProcessLifetime.BeginQuit();
            _installed = false;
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

            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "NRFWStealth.log");

            var category = MelonPreferences.CreateCategory("NRFWStealth", "NRFW Stealth");
            _invisibilityEnabled = category.CreateEntry("invisibility_enabled", true,
                description: "Module A: register missing InvisibilitySystem, attach InvisibilityVisualEffect to HeroView, and guard empty InvisibilityActionView timelines.").Value;
            _spectreInShop = category.CreateEntry("spectre_in_shop", true,
                description: "Module A: add the spectre utility rune to Eleanor's restock tables and top up her existing shelves in offline sessions.").Value;
            float rawFadeInDuration = category.CreateEntry("invis_fade_in_duration", StealthPolicy.DefaultSmoothFadeInDuration,
                description: "Module A: smooth fade-in duration (seconds, 0.15-1.50) from opaque to translucent invisibility.").Value;
            _fadeInDuration = StealthPolicy.ClampFadeInDuration(rawFadeInDuration);
            _castAudioEnabled = category.CreateEntry("invis_cast_audio_enabled", true,
                description: "Module A: play matched Wwise cast/whoosh/blink audio cues when casting spectre.").Value;
            _grantCharacterEntry = category.CreateEntry("grant_character", StealthPolicy.DefaultGrantCharacter,
                description: "Module A: optional character name (case-insensitive) to grant 1 spectre utility rune once in offline sessions. Empty = disabled.");
            _grantedCharactersEntry = category.CreateEntry("granted_characters", "",
                description: "Characters already granted the spectre utility rune (comma-separated). Remove a name to grant again.");
            _sidlingEnabled = category.CreateEntry("sidling_enabled", true,
                description: "Module B: set PluginInstanceDebugFlags.Sidling (0x40) on PlayerControllerComponent to enable wall-sneak and wall-tap.").Value;
            _autoSneakingEnabled = category.CreateEntry("auto_sneaking_enabled", false,
                description: "Module B (legacy override): force PluginInstanceDebugFlags.AutoSneaking (0x01) when wall_sneak_mode is unset. Prefer wall_sneak_mode.").Value;
            string wallSneakModeText = category.CreateEntry("wall_sneak_mode", StealthPolicy.DefaultWallSneakMode,
                description: "Module B: wall sneak auto-stick mode: undetected = auto-stick when undetected/invisible and not target-locked (native default); always = always auto-stick; manual = require Interact while pushing into a wall.").Value;
            _wallSneakMode = StealthPolicy.ParseWallSneakMode(wallSneakModeText, _autoSneakingEnabled);
            _relaxedWallSneakEnabled = category.CreateEntry("wall_sneak_relaxed_walls", true,
                description: "Module B: relax wall-sneak geometry & sticky thresholds (height 0.85m, width 0.35m, dist 0.75m, delay 0.12s, angle 70deg) and clear MeshTriangleFlags.NotSneakable (0x20) while still excluding WallClimbable/ladders/DamageSurface.").Value;
            float rawAlertRadius = category.CreateEntry("group_alert_radius_meters", StealthPolicy.DefaultGroupAlertRadiusMeters,
                description: "Module B: GroupAlertRadius (meters, 0-30) applied to combat AI whose shipped value is 0. Set to 0 for vanilla.").Value;
            _groupAlertRadiusMeters = StealthPolicy.ClampGroupAlertRadius(rawAlertRadius);
            _riposteAllMeleeEnabled = category.CreateEntry("riposte_all_melee_enabled", true,
                description: "Module C: expand humanoid and bruiser Riposte FinisherWeaponConfig from 8 classes to all 29 melee weapon classes.").Value;
            string coopText = category.CreateEntry("coop_sync", StealthPolicy.DefaultCoopMode,
                description: "Co-op safety mode: auto = skip local-only writes (shop restock/shelf top-up/grant) in online sessions; on = always safe; off = never safe.").Value;
            _coopMode = StealthPolicy.ParseCoopMode(coopText);

            _targetCharacter = (_grantCharacterEntry.Value ?? "").Trim();
            _grantRequested = StealthPolicy.ShouldGrantCharacter(_targetCharacter, _grantedCharactersEntry.Value);

            Write("startup version=" + StealthPolicy.Version + " branch=" + ReadAssemblyMeta("GitBranch") +
                  " commit=" + ReadAssemblyMeta("GitCommit") +
                  " modules=[invis=" + _invisibilityEnabled + " shop=" + _spectreInShop +
                  " fadeIn=" + _fadeInDuration.ToString("0.##", CultureInfo.InvariantCulture) + "s" +
                  " audio=" + _castAudioEnabled +
                  " sidling=" + _sidlingEnabled + " wallSneakMode=" + StealthPolicy.WallSneakModeText(_wallSneakMode) +
                  " relaxedWalls=" + _relaxedWallSneakEnabled +
                  " alertR=" + _groupAlertRadiusMeters.ToString("0.##", CultureInfo.InvariantCulture) + "m" +
                  " riposte=" + _riposteAllMeleeEnabled + " coop=" + StealthPolicy.CoopModeText(_coopMode) + "]" +
                  " grantRequested=" + _grantRequested);

            try
            {
                StealthBuildGuard.Verify(MelonLoader.Utils.MelonEnvironment.ModsDirectory, Write);
            }
            catch (Exception e)
            {
                _installed = false;
                Write("DISABLED build guard failed: " + e.GetType().Name + ": " + e.Message);
                Flush();
                return;
            }

            var harmony = new HarmonyLib.Harmony("NRFW.Stealth");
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

                // Module A: Invisibility simulation handoff + diagnostics + Unity view presentation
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

                // Module B: Sidling flags + wall-tap (100% X responsiveness) + AI GroupAlertRadius
                if (_sidlingEnabled || _autoSneakingEnabled || _wallSneakMode != WallSneakMode.Manual)
                {
                    PatchPrefix(harmony, typeof(PlayerControllerData), "OnUpdateEntityInstance",
                        new[] { typeof(Frame), typeof(FP), typeof(EntityRef) }, nameof(BeforePlayerControllerUpdate));
                    PatchPostfix(harmony, typeof(SneakingData), "Execute",
                        new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterSneakingExecute), typeof(bool));
                    PatchPostfix(harmony, typeof(SneakingData), "OnPlayerControllerUpdate",
                        new[] { typeof(Frame), typeof(EntityRef), typeof(EntityRef), typeof(Il2CppQuantum.Input).MakePointerType(), typeof(FP) },
                        nameof(AfterSneakingOnPlayerControllerUpdate));
                    PatchPostfix(harmony, typeof(AINoiseSystem), "OnSneakingWallTapPerformed",
                        new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterWallTapPerformed));
                }
                if (_groupAlertRadiusMeters > 0f)
                {
                    PatchPrefix(harmony, typeof(AiControllerData), "CreateBehaviorTree",
                        new[] { typeof(IAssetResolutionContext) }, nameof(BeforeAiCreateBehaviorTree), typeof(Tree));
                }

                // Module C: Riposte lazy expansion fallback
                if (_riposteAllMeleeEnabled)
                {
                    PatchPrefix(harmony, typeof(FinisherWeaponConfig), "GetAction",
                        new[] { typeof(WeaponClass) }, nameof(BeforeFinisherGetAction), typeof(AssetRefFinisherPairedActionData));
                }

                _installed = true;
                Write("installed all enabled hooks cleanly");
            }
            catch (Exception e)
            {
                harmony.UnpatchSelf();
                _installed = false;
                Write("DISABLED hook install failed: " + e.GetType().Name + ": " + e.Message);
            }
            Flush();
        }

        public override void OnUpdate()
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (_enabled)
            {
                CaptureHero();
                if (_invisibilityEnabled)
                {
                    EnsureHeroVisualEffectFromTracker();
                    UpdateSpectreCastAudioAndFade();
                }
            }
            if (_grantDone && _grantedCharactersEntry != null && _grantRequested)
            {
                _grantRequested = false;
                _grantedCharactersEntry.Value = StealthPolicy.AddCharacter(_grantedCharactersEntry.Value, _grantedName);
                MelonPreferences.Save();
                Write("spectre grant recorded in preferences");
            }
            Flush();
        }

        // ---- Simulation lifecycle ---------------------------------------------------------------

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (!_enabled || __result == null) return;
            ResetSessionState();
            if (!_invisibilityEnabled) return;
            RegisterMissingInvisibilitySystem(ref __result);
        }

        private static void AfterInitializeContent(Frame __0)
        {
            if (!_enabled || __0 == null) return;
            try
            {
                if (_invisibilityEnabled) InitSpectreAndShop(__0);
                if (_sidlingEnabled || _autoSneakingEnabled || _wallSneakMode != WallSneakMode.Manual)
                    ApplyWallSneakSurfaceTuning(__0);
                if (_groupAlertRadiusMeters > 0f) ScanLoadedAiPerception();
                if (_riposteAllMeleeEnabled) ExpandAllRiposteConfigs(__0);
            }
            catch (Exception e) { Error("content-init", e); }
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            if (!_enabled || __0 == null || !__0.IsVerified) return;
            try
            {
                if (_invisibilityEnabled)
                {
                    EnsureInvisibilitySystemEnabled(__0);
                    UpdatePersistentInvisibility(__0);
                }
                bool safe = IsSessionCoopSafe(__0);
                if (safe)
                {
                    if (!_coopLocalSkipLogged && (_spectreInShop || _grantRequested))
                    {
                        _coopLocalSkipLogged = true;
                        Write("coop-sync safe mode active: skipping Eleanor shelf top-up and local grant_character");
                    }
                    return;
                }

                bool needShelf = _invisibilityEnabled && _spectreInShop && !_shelfTopUpDone;
                bool needGrant = _invisibilityEnabled && _grantRequested && !_grantDone;
                bool needHubGrant = _invisibilityEnabled && _hubSpectreGrantQueued;
                if (!needShelf && !needGrant && !needHubGrant) return;

                var hero = new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref _heroRaw)) };
                if (!hero.IsValid || !InventoryAPI.GetInventoryEntity(__0, hero).IsValid)
                {
                    _heroSettleFrames = 0;
                    return;
                }
                if (!needHubGrant && _heroSettleFrames < StealthPolicy.GrantSettleFrames && ++_heroSettleFrames < StealthPolicy.GrantSettleFrames)
                    return;

                if (needShelf) TopUpEleanorSpectreShelves(__0);
                if (needGrant) TryGrantSpectre(__0, hero);
                if (needHubGrant)
                {
                    _hubSpectreGrantQueued = false;
                    TryGrantSpectreDirect(__0, hero);
                }
            }
            catch (Exception e) { Error("end-of-frame", e); }
        }

        private static void ResetSessionState()
        {
            _coopState = 0;
            _coopLocalSkipLogged = false;
            _heroSettleFrames = 0;
            _lastRejectedHero = 0;
            ResetInvisibilitySession();
            ResetSneakingAndAiSession();
            ResetRiposteSession();
        }

        // ---- Co-op safety detection -------------------------------------------------------------

        private static bool IsSessionCoopSafe(Frame f)
        {
            int state = _coopState;
            if (state != 0) return state == 2;
            bool verified = false;
            try { verified = f != null && f.IsVerified; }
            catch (Exception) { }
            return verified ? DecideCoopState(f) : StealthPolicy.SafeWhileUndecided(_coopMode);
        }

        private static bool DecideCoopState(Frame f)
        {
            bool? offline = TryReadSessionOffline(f, out string source);
            bool safe = StealthPolicy.IsCoopSafe(_coopMode, offline);
            _coopState = safe ? 2 : 1;
            Write("coop-sync session offline=" + (offline.HasValue ? offline.Value.ToString() : "?") + " (" + source + ")" +
                  " mode=" + StealthPolicy.CoopModeText(_coopMode) + " safe=" + safe +
                  " config=" + ComputeConfigDigest().ToString("X16", CultureInfo.InvariantCulture));
            return safe;
        }

        private static bool AllowShopRowsNow(Frame f)
        {
            bool? offline = TryReadSessionOffline(f, out _);
            bool allowed = StealthPolicy.AllowShopRows(_coopMode, offline);
            if (!allowed)
                Write("coop-sync SKIP Eleanor restock table write (offline=" + (offline.HasValue ? offline.Value.ToString() : "?") +
                      " mode=" + StealthPolicy.CoopModeText(_coopMode) + ")");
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
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append(StealthPolicy.Version).Append('|')
              .Append(_invisibilityEnabled).Append('|')
              .Append(_sidlingEnabled).Append('|')
              .Append(StealthPolicy.WallSneakModeText(_wallSneakMode)).Append('|')
              .Append(_relaxedWallSneakEnabled).Append('|')
              .Append(_groupAlertRadiusMeters.ToString("R", inv)).Append('|')
              .Append(_riposteAllMeleeEnabled);
            return StealthPolicy.Digest(sb.ToString());
        }

        // ---- Shared helpers ---------------------------------------------------------------------

        private static T Asset<T>(Frame f, long guid) where T : AssetObject =>
            f?.Context?.ResourceManager?.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>();

        private static string HeroName(Frame f, EntityRef hero)
        {
            try
            {
                if (RuntimeCharacterDataAPI.TryGetCharacterRef(f, hero, out RuntimeCharacterReference character))
                    return SavesAPIReferenceExtensions.GetName(character, f) ?? "";
            }
            catch (Exception e) { Error("hero-name", e); }
            return "";
        }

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
                if (unchecked((ulong)previous) != raw && raw != 0)
                    Write("hero bound=" + raw);
            }
            catch (Exception e) { Error("capture-hero", e); }
        }

        private static void PatchPostfix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string postfix, Type returns = null)
        {
            var method = ResolveMethod(type, name, args, returns);
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(StealthMod).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static)));
        }

        private static void PatchPrefix(HarmonyLib.Harmony harmony, Type type, string name, Type[] args, string prefix, Type returns = null)
        {
            var method = ResolveMethod(type, name, args, returns);
            harmony.Patch(method, prefix: new HarmonyMethod(typeof(StealthMod).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static)));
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
                foreach (var attr in typeof(StealthMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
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

        private static void Write(string text)
        {
            PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + text);
        }

        private static void Flush() => PendingLogs.Flush(_logPath);
    }
}
