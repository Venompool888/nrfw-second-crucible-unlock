using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using MelonLoader;
using MelonLoader.Utils;

[assembly: MelonInfo(typeof(PvpArena.PvpArenaMod), "NRFW PvP Arena", PvpArena.PvpArenaPolicy.Version, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace PvpArena
{
    public sealed partial class PvpArenaMod : MelonMod
    {
        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static readonly object RecentLogLock = new();
        private static readonly Queue<string> RecentLogs = new();
        private const int MaxRecentLogs = 18;

        private static HarmonyLib.Harmony _harmony;
        private static bool _enabled;
        private static string _logPath;
        private static long _heroRaw;
        private static readonly SimFailurePolicy DuelTick = new(), FfaTick = new(), ArenaTick = new();
        private static readonly ConcurrentDictionary<string, SimFailurePolicy> HookErrors = new();
        private static int _verifiedFrames;

        // Shared MelonPreferences category & entries.
        internal static MelonPreferences_Category PrefCategory;

        // Module A preferences (Free Duel).
        internal static MelonPreferences_Entry<bool> PrefDuelOverrideEnabled;
        internal static MelonPreferences_Entry<bool> PrefDuelsEnabled;
        internal static MelonPreferences_Entry<bool> PrefAutoAcceptDuels;
        internal static MelonPreferences_Entry<float> PrefDuelRadius;
        internal static MelonPreferences_Entry<float> PrefCountdownDuration;
        internal static MelonPreferences_Entry<float> PrefDuelParryCooldown;
        internal static MelonPreferences_Entry<int> PrefStartingFocusValue;
        internal static MelonPreferences_Entry<string> PrefDuelModePreset;
        internal static MelonPreferences_Entry<float> PrefPvpDamageScalar;
        internal static MelonPreferences_Entry<bool> PrefDuelHudDiagnostics;

        // Module B preferences (Sacrament Gallows FFA).
        internal static MelonPreferences_Entry<bool> PrefFfaEnabled;
        internal static MelonPreferences_Entry<bool> PrefFfaEnablePvpFlag;
        internal static MelonPreferences_Entry<bool> PrefFfaEnableFriendlyFireFlag;
        internal static MelonPreferences_Entry<bool> PrefFfaAllowGallowsZone;

        // Module C preferences (Round-Based Arena & Arena Master Assets).
        internal static MelonPreferences_Entry<bool> PrefArenaOverrideEnabled;
        internal static MelonPreferences_Entry<bool> PrefBypassMatchmakingCheck;
        internal static MelonPreferences_Entry<bool> PrefOnlyRequireOneReadyRematch;
        internal static MelonPreferences_Entry<float> PrefArenaFirstRoundSeconds;
        internal static MelonPreferences_Entry<float> PrefArenaSubsequentRoundSeconds;
        internal static MelonPreferences_Entry<float> PrefArenaRestartSeconds;
        internal static MelonPreferences_Entry<float> PrefArenaEndSeconds;
        internal static MelonPreferences_Entry<float> PrefArenaAutoLeaveSeconds;
        internal static MelonPreferences_Entry<int> PrefArenaRoundWinsNeeded;
        internal static MelonPreferences_Entry<int> PrefArenaMinPlayers;
        internal static MelonPreferences_Entry<bool> PrefArenaTeamDeathmatch;
        internal static MelonPreferences_Entry<bool> PrefUnlockArenaMasterArmor;
        internal static MelonPreferences_Entry<string> PrefArmorVendorTarget;
        internal static MelonPreferences_Entry<float> PrefNpcSummonDistance;

        internal static bool IsModEnabled => _enabled;

        public override void OnInitializeMelon()
        {
            if (!Nrfw.ExcavationModeGate.Check(message => LoggerInstance.Warning(message)))
            {
                HarmonyInstance.UnpatchSelf();
                Unregister("excavation mode not ready", silent: true);
                return;
            }

            _logPath = Path.Combine(MelonEnvironment.UserDataDirectory, "NRFWPvpArena.log");
            InitPreferences();

            string branch = ReadAssemblyMetadata("GitBranch");
            string commit = ReadAssemblyMetadata("GitCommit");
            Write("init NRFWPvpArena " + PvpArenaPolicy.Version + " (branch=" + branch + ", commit=" + commit + ")");

            if (!PvpArenaBuildGuard.TryVerify(MelonEnvironment.ModsDirectory, out string guardDetail))
            {
                _enabled = false;
                Write("DISABLED build guard failed: " + guardDetail);
                LoggerInstance.Warning("[NRFWPvpArena] Disabled by build guard: " + guardDetail);
                FlushLogs();
                return;
            }
            Write("build guard passed: " + guardDetail);

            _harmony = new HarmonyLib.Harmony("NRFW.PvpArena");
            try
            {
                InstallHooks(_harmony);
                _enabled = true;
                Write("installed " + PvpArenaPolicy.Hooks.Length + " hooks; press Ctrl+F10 to toggle overlay");
                LoggerInstance.Msg("[NRFWPvpArena] v" + PvpArenaPolicy.Version + " ready (" + branch + "@" + commit + "). Press Ctrl+F10 for panel.");
            }
            catch (Exception ex)
            {
                _harmony.UnpatchSelf();
                _harmony = null;
                _enabled = false;
                Write("DISABLED hook install failed: " + ex.GetType().Name + ": " + ex.Message);
                LoggerInstance.Error("[NRFWPvpArena] Hook install failed: " + ex);
            }

            FlushLogs();
        }

        public override void OnDeinitializeMelon()
        {
            _overlayVisible = false;
            ResetFfaStateOnShutdown();
            if (_harmony != null)
            {
                try { _harmony.UnpatchSelf(); } catch { }
                _harmony = null;
            }
            _enabled = false;
            Write("deinitialized");
            FlushLogs();
        }

        public override void OnUpdate()
        {
            if (!_enabled) return;
            CaptureLocalHero();
            if (!ExcavationHubBridge.HubControlled)
                PollOverlayHotkey();
            FlushLogs();
        }

        public override void OnGUI()
        {
            if (!_enabled || ExcavationHubBridge.HubControlled) return;
            DrawOverlay();
        }

        private static void InitPreferences()
        {
            PrefCategory = MelonPreferences.CreateCategory(PvpArenaPolicy.PreferencesCategory, "NRFW PvP & Arena Restoration");

            // Module A: Free Duel
            PrefDuelOverrideEnabled = PrefCategory.CreateEntry("duel_override_enabled", true,
                description: "Apply custom runtime parameters to duelArenaDirectorStrategy (4581900943963594870).");
            PrefDuelsEnabled = PrefCategory.CreateEntry("duels_enabled", true,
                description: "DuelArenaDirectorStrategyData.DuelsEnabled.");
            PrefAutoAcceptDuels = PrefCategory.CreateEntry("auto_accept_duels", true,
                description: "DuelArenaDirectorStrategyData.AutoAcceptDuels.");
            PrefDuelRadius = PrefCategory.CreateEntry("duel_radius", PvpArenaPolicy.DefaultDuelRadius,
                description: "Duel arena radius in meters [5..60]. Vanilla = 15.");
            PrefCountdownDuration = PrefCategory.CreateEntry("countdown_duration", PvpArenaPolicy.DefaultCountdownDuration,
                description: "Duel countdown duration in seconds [1..30]. Vanilla = 7.3.");
            PrefDuelParryCooldown = PrefCategory.CreateEntry("duel_parry_cooldown", PvpArenaPolicy.DefaultDuelParryCooldown,
                description: "Duel parry cooldown in seconds [0..10]. Vanilla = 1.0.");
            PrefStartingFocusValue = PrefCategory.CreateEntry("starting_focus_value", PvpArenaPolicy.DefaultStartingFocus,
                description: "Duel starting focus percent [0..100]. Vanilla = 50.");
            PrefDuelModePreset = PrefCategory.CreateEntry("duel_mode_preset", "Vanilla",
                description: "Duel balance/HUD preset: Vanilla, 1v1, or 2v2.");
            PrefPvpDamageScalar = PrefCategory.CreateEntry("pvp_damage_scalar", PvpArenaPolicy.DefaultPvpDamageScalar,
                description: "PvP damage scalar [0.1..3.0] applied when duel_mode_preset is 1v1 or 2v2.");
            PrefDuelHudDiagnostics = PrefCategory.CreateEntry("duel_hud_diagnostics", true,
                description: "Log DuelArenaDirector, ExecuteDuelPlayerCommand, and DuelUIHUD events.");

            // Module B: Sacrament Gallows FFA (conservative defaults: off so single-player campaign is untouched)
            PrefFfaEnabled = PrefCategory.CreateEntry("ffa_zone_enabled", false,
                description: "Master switch for Sacrament Gallows FFA mode (conservative default: false).");
            PrefFfaEnablePvpFlag = PrefCategory.CreateEntry("ffa_enable_pvp_flag", true,
                description: "Set MoonGameFlags.Pvp (1) while FFA mode is active.");
            PrefFfaEnableFriendlyFireFlag = PrefCategory.CreateEntry("ffa_enable_friendly_fire_flag", true,
                description: "Set MoonGameFlags.FriendlyFire (4) while FFA mode is active.");
            PrefFfaAllowGallowsZone = PrefCategory.CreateEntry("ffa_allow_gallows_zone", true,
                description: "Allow FreeForAllPVPDirector engagement in Sacrament Gallows zone when FFA mode is active.");

            // Module C: Round-Based Arena & Arena Master Assets
            PrefArenaOverrideEnabled = PrefCategory.CreateEntry("arena_override_enabled", true,
                description: "Apply BypassMatchmakingCheck and SimulationConfig.Arena round timing overrides.");
            PrefBypassMatchmakingCheck = PrefCategory.CreateEntry("bypass_matchmaking_check", true,
                description: "Unlock MatchmakingPVPDirectorStrategyData.BypassMatchmakingCheck.");
            PrefOnlyRequireOneReadyRematch = PrefCategory.CreateEntry("only_require_one_ready_rematch", true,
                description: "Set MatchmakingPVPDirectorStrategyData.OnlyRequireOneReadyRematch.");
            PrefArenaFirstRoundSeconds = PrefCategory.CreateEntry("arena_first_round_seconds", PvpArenaPolicy.DefaultArenaFirstRoundSeconds,
                description: "SimulationConfig.Arena.TimeToStartFirstRound [1..30]. Vanilla = 10.");
            PrefArenaSubsequentRoundSeconds = PrefCategory.CreateEntry("arena_subsequent_round_seconds", PvpArenaPolicy.DefaultArenaSubsequentRoundSeconds,
                description: "SimulationConfig.Arena.TimeToStartSubsequentRound [0.5..20]. Vanilla = 4.");
            PrefArenaRestartSeconds = PrefCategory.CreateEntry("arena_restart_seconds", PvpArenaPolicy.DefaultArenaRestartSeconds,
                description: "SimulationConfig.Arena.TimeToStartRestart [0.5..20]. Vanilla = 6.");
            PrefArenaEndSeconds = PrefCategory.CreateEntry("arena_end_seconds", PvpArenaPolicy.DefaultArenaEndSeconds,
                description: "SimulationConfig.Arena.TimeToStartEnd [0.5..20]. Vanilla = 5.");
            PrefArenaAutoLeaveSeconds = PrefCategory.CreateEntry("arena_auto_leave_seconds", PvpArenaPolicy.DefaultArenaAutoLeaveSeconds,
                description: "SimulationConfig.Arena.TimeToAutoLeave [2..60]. Vanilla = 7.");
            PrefArenaRoundWinsNeeded = PrefCategory.CreateEntry("arena_round_wins_needed", PvpArenaPolicy.DefaultRoundWinsNeeded,
                description: "Rounds required to win a local test arena match [1..5].");
            PrefArenaMinPlayers = PrefCategory.CreateEntry("arena_min_players", PvpArenaPolicy.DefaultMinPlayers,
                description: "Minimum players required for local test arena match [1..4]. Use 1 for solo local testing.");
            PrefArenaTeamDeathmatch = PrefCategory.CreateEntry("arena_team_deathmatch", false,
                description: "Local test arena mode: false = Deathmatch (FFA), true = TeamDeathmatch.");
            PrefUnlockArenaMasterArmor = PrefCategory.CreateEntry("unlock_arena_master_armor", true,
                description: "Stock unreleased Arena Master armor (Body 1590565894226228649, Pants 161134237623219289) at Sacrament vendors.");
            PrefArmorVendorTarget = PrefCategory.CreateEntry("armor_vendor_target", "Both",
                description: "Target Sacrament vendor for Arena Master armor: Armorer (Mira & Meri), Eleanor, or Both.");
            PrefNpcSummonDistance = PrefCategory.CreateEntry("npc_summon_distance", PvpArenaPolicy.DefaultNpcSummonDistance,
                description: "Distance in meters in front of local hero to summon npcArenaMasterSacrament [1..8].");

            SyncDuelConfigFromPrefs();
            SyncFfaConfigFromPrefs();
            SyncArenaConfigFromPrefs();
        }

        private static void InstallHooks(HarmonyLib.Harmony harmony)
        {
            Patch(harmony, typeof(SystemSetup), "CreateSystems",
                new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                postfix: nameof(AfterCreateSystems),
                returns: typeof(Il2CppReferenceArray<SystemBase>));

            Patch(harmony, typeof(EndOfFrameSystem), "Update",
                new[] { typeof(Frame) }, postfix: nameof(AfterEndOfFrame));

            Patch(harmony, typeof(CommandProcessingSystem), "ExecuteDuelPlayerCommand",
                new[] { typeof(Frame), typeof(int), typeof(DuelPlayerCommand) }, postfix: nameof(AfterExecuteDuelCommand));

            Patch(harmony, typeof(DuelArenaDirector), "StartDuelMatch",
                new[] { typeof(Frame), typeof(int) }, postfix: nameof(AfterStartDuelMatch));

            Patch(harmony, typeof(DuelArenaDirector), "EndDuelWithWinner",
                new[] { typeof(Frame), typeof(int), typeof(EntityRef), typeof(EntityRef), typeof(DuelEndReason), typeof(bool) },
                postfix: nameof(AfterEndDuelWithWinner));

            Patch(harmony, typeof(DuelBalanceRuntimeAPI), "TryGetPvpDamageScalarOverride",
                new[] { typeof(Frame), typeof(FP).MakeByRefType() },
                postfix: nameof(AfterTryGetPvpDamageScalarOverride), returns: typeof(bool));

            // NOTE: Do NOT patch DuelBalanceRuntimeAPI.GetEffectiveDuelParryCooldown (RVA 0x09DD2D0):
            // MSVC /OPT:ICF folds it with 81 unrelated methods (including UnityConverterInitializer).
            // Parry cooldown is applied directly to DuelArenaDirectorStrategyData.DuelParryCooldown.

            Patch(harmony, typeof(DuelUIHUD), "SetVisible",
                new[] { typeof(bool) }, postfix: nameof(AfterDuelHudSetVisible));

            Patch(harmony, typeof(DuelUIHUD), "SetTwoVTwoUiActive",
                new[] { typeof(bool) }, prefix: nameof(BeforeDuelHudSetTwoVTwo), postfix: nameof(AfterDuelHudSetTwoVTwo));

            Patch(harmony, typeof(FreeForAllPVPDirector), "OnCharacterEngaged",
                new[] { typeof(Frame), typeof(RuntimeCharacterReference) },
                prefix: nameof(BeforeFfaCharacterEngaged), postfix: nameof(AfterFfaCharacterEngaged));

            Patch(harmony, typeof(FreeForAllPVPDirector), "OnCharacterDisengaged",
                new[] { typeof(Frame), typeof(RuntimeCharacterReference) },
                postfix: nameof(AfterFfaCharacterDisengaged));

            Patch(harmony, typeof(VendorInventoryRestockDirector), "TryRestockVendor",
                new[] { typeof(Frame) }, prefix: nameof(BeforeTryRestockVendor));

            Patch(harmony, typeof(MatchmakingPVPDirector), "UpdateNoActiveMatch",
                new[] { typeof(Frame) }, prefix: nameof(BeforeMatchmakingUpdateNoActiveMatch));

            Patch(harmony, typeof(MatchmakingArenaResultsScreen), "OnEnterState",
                Type.EmptyTypes, postfix: nameof(AfterMatchmakingResultsEnter));
        }

        private static void Patch(
            HarmonyLib.Harmony harmony,
            Type targetType,
            string methodName,
            Type[] argTypes,
            string prefix = null,
            string postfix = null,
            Type returns = null)
        {
            var method = targetType.GetMethod(
                methodName,
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static,
                null,
                argTypes,
                null);
            if (method == null || method.ReturnType != (returns ?? typeof(void)))
                throw new MissingMethodException(targetType.FullName, methodName);

            HarmonyMethod pre = prefix != null
                ? new HarmonyMethod(typeof(PvpArenaMod).GetMethod(prefix, BindingFlags.NonPublic | BindingFlags.Static))
                : null;
            HarmonyMethod post = postfix != null
                ? new HarmonyMethod(typeof(PvpArenaMod).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static))
                : null;
            harmony.Patch(method, prefix: pre, postfix: post);
        }

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            try
            {
                if (!_enabled || __result == null) return;
                Interlocked.Exchange(ref _heroRaw, 0L);
                _verifiedFrames = 0;
                HookErrors.Clear();
                DuelTick.Reset(); FfaTick.Reset(); ArenaTick.Reset();
                ResetDuelStateOnReload();
                ResetFfaStateOnShutdown();
                ResetArenaStateOnReload();
                Write("new Quantum simulation session detected; PvP/FFA/Arena session state reset");
            }
            catch (Exception ex) { HookFailed(nameof(AfterCreateSystems), ex); }
        }

        private static void AfterEndOfFrame(Frame __0)
        {
            try
            {
                if (!_enabled || __0 == null || !__0.IsVerified) return;
                ++_verifiedFrames;
                RunTick("duel", DuelTick, TickDuelModule, __0);
                RunTick("ffa", FfaTick, TickFfaModule, __0);
                RunTick("arena", ArenaTick, TickArenaModule, __0);
            }
            catch (Exception ex) { HookFailed(nameof(AfterEndOfFrame), ex); }
        }

        private static void RunTick(string module, SimFailurePolicy policy, Action<Frame> tick, Frame f)
        {
            if (policy.Disabled) return;
            try { tick(f); policy.Success(); }
            catch (Exception ex) { ReportFailure(module, ex, policy); }
        }

        private static void HookFailed(string hook, Exception ex) => ReportFailure(hook, ex, null);

        private static void ReportFailure(string site, Exception ex, SimFailurePolicy tick)
        {
            try
            {
                var policy = tick ?? HookErrors.GetOrAdd(site, static _ => new SimFailurePolicy());
                var decision = policy.Failure(Environment.TickCount64, allowDisable: tick != null);
                if (!decision.Log) return;
                string suppressed = $"; suppressed {decision.Suppressed}";
                if (policy.Disabled)
                    Write($"DISABLED {site} after {SimFailurePolicy.Threshold} failures: {ex.GetType().Name}{suppressed}");
                else
                    Write($"{site} ERROR frame={_verifiedFrames}{suppressed}: " + (decision.Full ? ex.ToString() : ex.GetType().Name + ": " + ex.Message));
            }
            catch { /* Diagnostics must not throw back into Quantum. */ }
        }

        private static void CaptureLocalHero()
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
                    Write("local hero bound=" + raw);
            }
            catch (Exception ex)
            {
                HookFailed(nameof(CaptureLocalHero), ex);
            }
        }

        internal static EntityRef GetLocalHeroRef() => new EntityRef { Raw = unchecked((ulong)Interlocked.Read(ref _heroRaw)) };

        internal static FP SecondsToFp(float seconds) => new FP { RawValue = (long)System.Math.Round(seconds * 65536.0) };

        internal static float FpToFloat(FP value) => value.RawValue / 65536f;

        internal static T FindAsset<T>(Frame f, long guid) where T : AssetObject
        {
            if (f == null || !PvpArenaPolicy.IsValidPositiveGuid(guid)) return null;
            var ag = new AssetGuid { Value = guid };
            var dyn = f.DynamicAssetDB?.FindAsset(ag);
            if (dyn != null)
            {
                var castDyn = dyn.TryCast<T>();
                if (castDyn != null) return castDyn;
            }
            var res = f.Context?.ResourceManager?.GetAsset(ag);
            return res != null ? res.TryCast<T>() : null;
        }

        internal static void Write(string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " [NRFWPvpArena] " + message;
            PendingLogs.Enqueue(line);
            lock (RecentLogLock)
            {
                RecentLogs.Enqueue(line);
                while (RecentLogs.Count > MaxRecentLogs) RecentLogs.Dequeue();
            }
        }

        internal static string[] SnapshotRecentLogs()
        {
            lock (RecentLogLock)
                return RecentLogs.ToArray();
        }

        private static void FlushLogs()
        {
            if (PendingLogs.IsEmpty || string.IsNullOrEmpty(_logPath)) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_logPath));
                using var writer = new StreamWriter(_logPath, append: true);
                while (PendingLogs.TryDequeue(out string line))
                    writer.WriteLine(line);
            }
            catch { }
        }

        private static string ReadAssemblyMetadata(string key)
        {
            try
            {
                var attrs = typeof(PvpArenaMod).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>();
                foreach (var attr in attrs)
                    if (attr.Key == key && !string.IsNullOrEmpty(attr.Value))
                        return attr.Value;
            }
            catch { }
            return "unknown";
        }
    }
}
