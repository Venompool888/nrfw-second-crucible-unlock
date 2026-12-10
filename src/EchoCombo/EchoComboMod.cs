using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using HarmonyLib;
using Il2CppMoon.Forsaken;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using MelonLoader;
using Nrfw;
using UnityEngine;

[assembly: MelonInfo(typeof(EchoCombo.EchoComboMod), EchoCombo.EchoComboMod.PluginName, NrfwPluginVersion.Value, "NRFW research")]
[assembly: MelonGame("Moon Studios", "NoRestForTheWicked")]
[assembly: MelonAdditionalDependencies("0Harmony")]

namespace EchoCombo
{
    public sealed class EchoComboMod : MelonMod
    {
        internal const string PluginName = "NRFW Echo Combo";

        private sealed class ActiveComboState
        {
            internal EntityRef Entity;
            internal ComboRule Rule;
            internal EchoComboRun Run;
            internal long VanishXRaw, VanishYRaw, VanishZRaw;
            internal double VanishYawRad;
            internal EntityRef SavedTarget;
            internal QBoolean? SavedAiDisabled;
            internal string AiPath = "";
            internal EntityRef AiHost;
            internal int ConsecutiveErrors;
            internal QBoolean? SavedBlockActions;
            internal QBoolean? SavedIgnoreDamage;
            internal bool? SavedCcEnabled;
            internal long ActiveActionGuid;
            internal int? ActionRequest;
            internal bool NeedsHiddenRestore => SavedBlockActions.HasValue || SavedIgnoreDamage.HasValue || SavedCcEnabled.HasValue;
            internal bool NeedsRestore => NeedsHiddenRestore || SavedAiDisabled.HasValue;
        }

        private sealed class HiddenViewState
        {
            internal IntPtr ViewPtr;
            internal readonly List<Renderer> Renderers = new();
        }

        private static readonly ConcurrentQueue<string> PendingLogs = new();
        private static readonly ConcurrentDictionary<ulong, byte> HiddenEntities = new();
        private static readonly Dictionary<ulong, ActiveComboState> ActiveRuns = new();
        private static readonly Dictionary<(ulong Entity, int RuleIdx), long> CooldownEnds = new();
        private static readonly Dictionary<ulong, HiddenViewState> HiddenViews = new();

        private static EchoComboVfx _vfx;

        private static MelonPreferences_Entry<bool> _enabledEntry;
        // Serialize unload with the simulation hooks. Never retain a Frame or component pointer.
        private static readonly object SimLock = new();
        // Keyed by the native game pointer: f.Game hands out a fresh wrapper each call, so wrapper keys never match again.
        private static IntPtr _sessionPtr;
        private static readonly Dictionary<IntPtr, PendingRestores<ActiveComboState>> Restores = new();
        private static readonly object LogLock = new();
        private static int _backgroundFlushQueued;
        private static int _vfxRetryRequested;
        private static bool _layerGuardLogged;
        private static int _viewRescanCountdown;
        private static readonly HashSet<ulong> UnresolvedHiddenViews = new();
        private const int RuntimeErrorLimit = 10;
        private static bool _onlineSkipLogged;
        private static MelonPreferences_Entry<bool> _logActionsEntry;
        private static MelonPreferences_Entry<bool> _blinkVfxEnabledEntry;
        private static MelonPreferences_Entry<float> _blinkVfxScaleEntry;
        private static MelonPreferences_Entry<bool> _onlineHotSlimEntry;

        private static ComboTable _table = new(Array.Empty<ComboRule>(), Array.Empty<string>());
        private static readonly Dictionary<long, List<ComboRule>> RulesByOpener = new();

        private static volatile bool _enabled = true;
        private static volatile bool _logActions;
        private static volatile bool _blinkVfxEnabled = true;
        private static float _blinkVfxScale = EchoComboPolicy.DefaultBlinkVfxScale;
        private static string _configPath;
        private static string _logPath;
        private static long _lastSimRaw;
        private static int _actionLogCount;
        private static int _runtimeErrorCount;

        public override void OnInitializeMelon()
        {
            NrfwBuildInfo.LogStartup(PluginName, message => LoggerInstance.Msg(message), message => LoggerInstance.Warning(message));
            var category = MelonPreferences.CreateCategory("NRFWEchoCombo", PluginName);
            _enabledEntry = category.CreateEntry("enabled", true, "Enable custom Echo Knight AI combos");
            _logActionsEntry = category.CreateEntry("log_all_echo_actions", false, "Log observed Echo Knight actions for playtest verification");
            _blinkVfxEnabledEntry = category.CreateEntry("blink_vfx_enabled", true, "Spawn Blink smoke, flash, and audio VFX on vanish/reappear");
            _blinkVfxScaleEntry = category.CreateEntry("blink_vfx_scale", EchoComboPolicy.DefaultBlinkVfxScale, "Scale multiplier for Echo Knight Blink smoke VFX");
            _onlineHotSlimEntry = category.CreateEntry("online_hot_slim", true, "Automatically report Echo Combo as disabled in online rooms");

            _enabled = _enabledEntry.Value;
            _runtimeErrorCount = 0;
            _onlineSkipLogged = false;
            _logActions = _logActionsEntry.Value;
            _blinkVfxEnabled = _blinkVfxEnabledEntry.Value;
            _blinkVfxScale = _blinkVfxScaleEntry.Value;

            _configPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, EchoComboPolicy.ConfigFileName);
            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, EchoComboPolicy.LogFileName);
            RotateLogIfLarge();
            _vfx = new EchoComboVfx(Write);

            LoadConfig();

            var harmony = new HarmonyLib.Harmony("NRFW.EchoCombo");
            try
            {
                PatchPostfix(harmony, typeof(MeleeAttackDataBase), "Execute",
                    new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterMeleeExecute), typeof(bool));
                PatchPostfix(harmony, typeof(AnimatedActionData), "Execute",
                    new[] { typeof(Frame), typeof(EntityRef) }, nameof(AfterAnimatedExecute), typeof(bool));
                PatchPostfix(harmony, typeof(EndOfFrameSystem), "Update",
                    new[] { typeof(Frame) }, nameof(AfterEndOfFrame), typeof(void));
                Write("installed " + NrfwPluginVersion.Value + "; enabled=" + _enabled +
                    " minions=excluded blink_vfx=" + _blinkVfxEnabled +
                    " log_all_echo_actions=" + _logActions +
                    " online_hot_slim=" + _onlineHotSlimEntry.Value +
                    " rules=" + _table.Rules.Length);
                string slimSig = (_enabled && _table.Rules.Length > 0)
                    ? OnlineSlimmingPolicy.ComputeSignature(
                        OnlineSlimmingPolicy.ModEchoCombo,
                        1,
                        $"ver={NrfwPluginVersion.Value}|rules={_table.Rules.Length}")
                    : string.Empty;
                OnlineSlimmingCoordinator.RegisterMod(
                    OnlineSlimmingPolicy.ModEchoCombo,
                    "回声连招",
                    slimSig,
                    _onlineHotSlimEntry.Value,
                    isOfflineOnly: true,
                    (_, detail) => Write(detail),
                    Write,
                    Write);
            }
            catch (Exception ex)
            {
                harmony.UnpatchSelf();
                _enabled = false;
                Write("DISABLED install failed: " + ex.GetType().Name + ": " + ex.Message);
            }
            FlushLogs();
        }

        public override void OnDeinitializeMelon()
        {
            OnlineSlimmingCoordinator.UnregisterMod(OnlineSlimmingPolicy.ModEchoCombo, notifyRoom: false);
            lock (SimLock)
            {
                QueueSessionCleanup("unload", worldGone: false);
                _enabled = false;
            }
            RestoreAllHiddenViews();
            _vfx?.CleanupAll();
            FlushLogs();
        }

        private static void PatchPostfix(HarmonyLib.Harmony harmony, Type type, string methodName, Type[] args, string postfix, Type returns)
        {
            var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            var target = type.GetMethod(methodName, flags, null, args, null);
            if (target == null)
                throw new InvalidOperationException("Target method missing: " + type.FullName + "." + methodName);
            if (target.ReturnType != returns)
                throw new InvalidOperationException("Unexpected return type on " + type.FullName + "." + methodName + ": " + target.ReturnType.FullName);
            var hook = typeof(EchoComboMod).GetMethod(postfix, BindingFlags.NonPublic | BindingFlags.Static);
            if (hook == null)
                throw new InvalidOperationException("Postfix missing: " + postfix);
            harmony.Patch(target, postfix: new HarmonyMethod(hook));
        }

        private static void LoadConfig()
        {
            try
            {
                if (!File.Exists(_configPath))
                {
                    File.WriteAllText(_configPath, EchoComboPolicy.DefaultConfigJson, Encoding.UTF8);
                    Write("created default config at " + EchoComboPolicy.ConfigFileName);
                }
                string json = File.ReadAllText(_configPath, Encoding.UTF8);
                _table = EchoComboPolicy.ParseConfig(json);
                RulesByOpener.Clear();
                foreach (var rule in _table.Rules)
                {
                    if (!RulesByOpener.TryGetValue(rule.OpenerGuid, out var list))
                        RulesByOpener[rule.OpenerGuid] = list = new List<ComboRule>();
                    list.Add(rule);
                    Write("loaded combo " + rule.Label + " opener=" + rule.OpenerGuid + " steps=" + rule.Steps.Length +
                        " chance=" + rule.Chance.ToString("0.##", CultureInfo.InvariantCulture) +
                        " cooldown=" + rule.CooldownSeconds.ToString("0.#", CultureInfo.InvariantCulture) + "s");
                }
                foreach (string err in _table.Errors)
                    Write("config warning: " + err);
            }
            catch (Exception ex)
            {
                // Safe default is "no custom combos", never the built-in 100% test combo.
                _table = new ComboTable(Array.Empty<ComboRule>(), Array.Empty<string>());
                RulesByOpener.Clear();
                Write("config load failed (" + ex.GetType().Name + ": " + ex.Message + "); custom combos OFF until the config is fixed");
            }
        }

        public override void OnUpdate()
        {
            try
            {
                SyncHiddenViews();
                if (System.Threading.Interlocked.Exchange(ref _vfxRetryRequested, 0) != 0) _vfx?.RetryExhausted();
                _vfx?.Pump(_enabled && _blinkVfxEnabled, _blinkVfxScale);
            }
            catch (Exception ex)
            {
                RecordRuntimeError("update-sync", ex);
            }
            FlushLogs();
        }

        private static void AfterMeleeExecute(MeleeAttackDataBase __instance, Frame __0, EntityRef __1, bool __result) =>
            OnActionExecuted(__instance, __0, __1, __result);

        private static void AfterAnimatedExecute(AnimatedActionData __instance, Frame __0, EntityRef __1, bool __result) =>
            OnActionExecuted(__instance, __0, __1, __result);

        private static unsafe void OnActionExecuted(ActionData action, Frame f, EntityRef entity, bool executed)
        {
            lock (SimLock)
            try
            {
                // Cheap managed checks first; PrepareFrame touches f.Game and the session state.
                if (!_enabled || !executed || action == null || f == null || _runtimeErrorCount >= RuntimeErrorLimit ||
                    !entity.IsValid || !PrepareFrame(f, out long nowRaw) || !IsEligibleEchoKnight(f, entity, out long npcGuid)) return;

                long actionGuid = action.Guid.Value;
                if (_logActions && ++_actionLogCount <= 200)
                {
                    Write("echo action entity=" + entity.Raw + " npc=" + npcGuid +
                        " action=" + actionGuid + " time=" + SecondsText(f.TimeSinceStart.RawValue));
                }

                if (ActiveRuns.ContainsKey(entity.Raw) ||
                    (Restores.TryGetValue(_sessionPtr, out var pending) && pending.Contains(entity.Raw))) return;
                if (!RulesByOpener.TryGetValue(actionGuid, out var candidates) || candidates.Count == 0) return;

                foreach (var rule in candidates)
                {
                    if (CooldownEnds.TryGetValue((entity.Raw, rule.Index), out long lastEnd) &&
                        !EchoComboPolicy.CooldownElapsed(lastEnd, nowRaw, rule.CooldownSeconds))
                        continue;

                    if (!EchoComboPolicy.ShouldTrigger(entity.Raw, nowRaw, rule.Chance))
                    {
                        Write("combo skip (chance) entity=" + entity.Raw + " rule=" + rule.Label);
                        continue;
                    }

                    var run = new EchoComboRun(rule, nowRaw);
                    var state = new ActiveComboState
                    {
                        Entity = entity,
                        Rule = rule,
                        Run = run,
                        ActiveActionGuid = actionGuid,
                    };
                    var ac = GetActions(f, entity);
                    if (ac != null && ac->ActionLayerData.Id.Value == actionGuid)
                        state.ActionRequest = LayerRequest(ac);
                    // Capture target early while AI is active.
                    if (TryResolveTargetEntity(f, entity, state, out var initialTarget))
                        state.SavedTarget = initialTarget;

                    ActiveRuns[entity.Raw] = state;
                    Write("combo START entity=" + entity.Raw + " npc=" + npcGuid + " rule=" + rule.Label +
                        " opener=" + actionGuid + " target=" + state.SavedTarget.Raw + " at=" + SecondsText(nowRaw));
                    break;
                }
            }
            catch (Exception ex)
            {
                RecordRuntimeError("execute-hook", ex);
            }
        }

        private static unsafe void AfterEndOfFrame(Frame __0)
        {
            lock (SimLock) TickVerifiedFrame(__0);
        }

        private static void TickVerifiedFrame(Frame __0)
        {
            if (!_enabled && Restores.Count == 0) return;
            try
            {
                if (__0 == null || !PrepareFrame(__0, out long nowRaw)) return;
                DrainRestores(__0);
                if (!_enabled || ActiveRuns.Count == 0 || _runtimeErrorCount >= RuntimeErrorLimit) return;

                var keys = new List<ulong>(ActiveRuns.Keys);
                foreach (ulong raw in keys)
                {
                    if (!ActiveRuns.TryGetValue(raw, out var state)) continue;
                    try
                    {
                        TickState(__0, state, nowRaw);
                        state.ConsecutiveErrors = 0;
                    }
                    catch (Exception ex)
                    {
                        RecordRuntimeError("tick entity=" + raw, ex);
                        if (++state.ConsecutiveErrors >= 3)
                            FinishState(state, "repeated tick failure", nowRaw);
                    }
                    if (_runtimeErrorCount >= RuntimeErrorLimit) break;
                }
            }
            catch (Exception ex)
            {
                RecordRuntimeError("end-of-frame", ex);
            }
            finally
            {
                // Also handles failures in frame getters and the Unity update hook.
                if (_enabled && _runtimeErrorCount >= RuntimeErrorLimit)
                {
                    QueueSessionCleanup("runtime error limit", worldGone: false);
                    _enabled = false;
                    Write("DISABLED runtime error limit");
                }
            }
        }

        private static void RecordRuntimeError(string where, Exception ex)
        {
            if (System.Threading.Interlocked.Increment(ref _runtimeErrorCount) <= RuntimeErrorLimit)
                Write(where + " ERROR " + ex.GetType().Name + ": " + ex.Message);
        }

        private static bool PrepareFrame(Frame f, out long nowRaw)
        {
            nowRaw = 0;
            var game = f.Game;
            if (!EchoComboPolicy.AllowsSimulation(game?.IsOffline))
            {
                if (!_onlineSkipLogged) { Write("[echo-combo] ONLINE_SKIP"); _onlineSkipLogged = true; }
                if (_sessionPtr != IntPtr.Zero) QueueSessionCleanup("offline session ended", worldGone: true);
                return false;
            }
            if (!f.IsVerified) return false;
            nowRaw = f.TimeSinceStart.RawValue;
            IntPtr gamePtr = game.Pointer;
            if (_sessionPtr != IntPtr.Zero && _sessionPtr != gamePtr) QueueSessionCleanup("session changed", worldGone: true);
            else if (nowRaw < _lastSimRaw) QueueSessionCleanup("clock went backwards", worldGone: true);
            _sessionPtr = gamePtr;
            _lastSimRaw = nowRaw;
            return true;
        }

        // worldGone: the frames the saved flags belong to no longer exist (new game, reloaded world, went online).
        // Writing old values into the new world could hit a different entity, so pending restores are dropped instead.
        private static void QueueSessionCleanup(string reason, bool worldGone)
        {
            if (worldGone)
            {
                int dropped = ActiveRuns.Count;
                foreach (var pending in Restores.Values) dropped += pending.Count;
                Restores.Clear();
                if (dropped != 0) Write("dropped combo state on world reset: " + reason + " entries=" + dropped);
                // Let the main thread give exhausted Blink VFX loading a bounded fresh attempt.
                System.Threading.Interlocked.Exchange(ref _vfxRetryRequested, 1);
            }
            else
            {
                foreach (var state in ActiveRuns.Values) QueueRestore(state);
                if (ActiveRuns.Count != 0) Write("queued combo cleanup: " + reason);
            }
            ActiveRuns.Clear();
            CooldownEnds.Clear();
            HiddenEntities.Clear();
            _sessionPtr = IntPtr.Zero;
            _lastSimRaw = 0;
        }

        private static void QueueRestore(ActiveComboState state)
        {
            if (state == null || !state.NeedsRestore) return;
            if (_sessionPtr == IntPtr.Zero)
            {
                Write("restore dropped (no session) entity=" + state.Entity.Raw);
                return;
            }
            if (!Restores.TryGetValue(_sessionPtr, out var pending))
                Restores.Add(_sessionPtr, pending = new PendingRestores<ActiveComboState>());
            pending.Add(state.Entity.Raw, state);
        }

        private static void DrainRestores(Frame f)
        {
            if (_sessionPtr == IntPtr.Zero) return;
            // Frames of an ended session are gone; their pending restores can never apply (a lone stale entry included).
            EchoComboPolicy.RemoveOtherKeys(Restores, _sessionPtr);
            if (!Restores.TryGetValue(_sessionPtr, out var pending)) return;
            pending.Drain(state =>
            {
                RestoreHiddenFlags(f, state);
                RestoreAiDisabled(f, state);
                return !state.NeedsRestore;
            }, state => Write("restore ERROR entity=" + state.Entity.Raw + " giving up after " + PendingRestores<ActiveComboState>.MaxAttempts + " verified frames"));
            if (pending.Count == 0) Restores.Remove(_sessionPtr);
            // OnUpdate may no longer run after unload; write off the simulation thread, one flush in flight at a time.
            if (!_enabled && !PendingLogs.IsEmpty &&
                System.Threading.Interlocked.CompareExchange(ref _backgroundFlushQueued, 1, 0) == 0)
            {
                System.Threading.ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { FlushLogs(); }
                    finally { System.Threading.Interlocked.Exchange(ref _backgroundFlushQueued, 0); }
                });
            }
        }

        // null when the layer index is outside the audited request slots (see EchoComboPolicy.RequestLayerSlots).
        private static unsafe int? LayerRequest(ActionComponent* ac)
        {
            int layer = ActionComponent.ActionLayer;
            if (!EchoComboPolicy.IsValidRequestLayer(layer))
            {
                if (!_layerGuardLogged) { _layerGuardLogged = true; Write("action-layer guard: layer=" + layer + " outside audited request slots; opener/follow-up cuts disabled"); }
                return null;
            }
            return ((int*)&ac->CurrentExecutionRequestId)[layer];
        }

        private static unsafe void TickState(Frame f, ActiveComboState state, long nowRaw)
        {
            var entity = state.Entity;
            bool alive = entity.IsValid && AiUtils.ExistsAlive(f, entity);
            bool executingCurrent = false;
            ActionComponent* ac = null;
            if (alive && state.ActiveActionGuid != 0)
            {
                ac = GetActions(f, entity);
                var data = Asset<ActionData>(f, state.ActiveActionGuid);
                if (ac != null && data != null)
                    executingCurrent = ac->IsExecutingAction(f, data);
            }

            var cmd = state.Run.Tick(nowRaw, alive, executingCurrent);
            try
            {
                if (cmd.AbortCurrent && EchoComboPolicy.SameExecution(state.ActiveActionGuid, ac->ActionLayerData.Id.Value,
                    state.ActionRequest, LayerRequest(ac))) ac->Abort(f, ActionComponent.ActionLayer);
                ApplyCommand(f, state, cmd, nowRaw);
            }
            catch
            {
                // Tick already advanced. Never replay a half-applied hide, teleport or attack.
                FinishState(state, "command failed", nowRaw);
                throw;
            }
        }

        private static void ApplyCommand(Frame f, ActiveComboState state, RunAction cmd, long nowRaw)
        {
            switch (cmd.Command)
            {
                case RunCommandKind.Wait:
                    break;

                case RunCommandKind.AbortAndEnterHidden:
                    EnterHidden(f, state, nowRaw);
                    break;

                case RunCommandKind.HoldHidden:
                    HoldHidden(f, state);
                    break;

                case RunCommandKind.ExitHiddenTeleportAndAdvance:
                    ExitHiddenAndTeleport(f, state, cmd.BlinkInStep, nowRaw);
                    if (!ActiveRuns.ContainsKey(state.Entity.Raw)) break;
                    if (cmd.ActionGuid != 0)
                    {
                        ExecuteFollowUpMove(f, state, cmd.ActionGuid, cmd.StartRaw, nowRaw);
                        if (ActiveRuns.ContainsKey(state.Entity.Raw))
                        {
                            RestoreAiDisabled(f, state);
                            if (state.NeedsRestore) FinishState(state, "AI restore pending", nowRaw);
                        }
                    }
                    else if (cmd.Reason != null)
                    {
                        FinishState(state, cmd.Reason, nowRaw);
                    }
                    break;

                case RunCommandKind.ExecuteMove:
                    ExecuteFollowUpMove(f, state, cmd.ActionGuid, cmd.StartRaw, nowRaw);
                    break;

                case RunCommandKind.Finish:
                    FinishState(state, cmd.Reason ?? "done", nowRaw);
                    break;
            }
        }

        private static unsafe void EnterHidden(Frame f, ActiveComboState state, long nowRaw)
        {
            var entity = state.Entity;

            // Refresh target right before pausing AI so BlinkIn knows exactly where the player was/is.
            if (TryResolveTargetEntity(f, entity, state, out var latestTarget))
                state.SavedTarget = latestTarget;

            var ac = GetActions(f, entity);
            if (ac != null && ac->BlockActionExecution.Value == 0)
            {
                state.SavedBlockActions = ac->BlockActionExecution;
                ac->BlockActionExecution = new QBoolean { Value = 1 };
            }
            state.ActiveActionGuid = 0;

            var enabled = new QBoolean { Value = 1 };
            bool aiPaused = false;
            try
            {
                var ai = GetAiController(f, entity, out var host, out var aiPath);
                if (ai != null && host.IsValid)
                {
                    if (ai->IsDisabled.Value == 0)
                    {
                        state.AiHost = host;
                        state.SavedAiDisabled = ai->IsDisabled;
                        ai->IsDisabled = enabled;
                    }
                    aiPaused = true;
                }
                else Write("ai-pause unavailable entity=" + entity.Raw + " why=" + aiPath);
                state.AiPath = aiPath;
            }
            catch (Exception ex) { Write("ai-pause warning entity=" + entity.Raw + " " + ex.GetType().Name); }

            try
            {
                if (EntityRefExtensions.Has<DamageResolverComponent>(entity, f))
                {
                    var dmg = EntityRefExtensions.Get<DamageResolverComponent>(entity, f);
                    if (dmg != null && dmg->IgnoreDamage.Value == 0) { state.SavedIgnoreDamage = dmg->IgnoreDamage; dmg->IgnoreDamage = enabled; }
                }
            }
            catch (Exception ex) { Write("immunity warning entity=" + entity.Raw + " " + ex.GetType().Name); }

            // Disable character controller collision while hidden at ground level (no sky-park -> no camera pull-up!).
            try
            {
                if (EntityRefExtensions.Has<CharacterControllerComponent>(entity, f))
                {
                    var cc = EntityRefExtensions.Get<CharacterControllerComponent>(entity, f);
                    if (cc != null && cc->Enabled) { cc->Enabled = false; state.SavedCcEnabled = true; }
                }
            }
            catch (Exception ex) { Write("cc-disable warning entity=" + entity.Raw + " " + ex.GetType().Name); }

            var tf = GetTransform(f, entity);
            if (tf != null)
            {
                state.VanishXRaw = tf->RawPosition.X.RawValue;
                state.VanishYRaw = tf->RawPosition.Y.RawValue;
                state.VanishZRaw = tf->RawPosition.Z.RawValue;
                var fwd = tf->GetForward2D();
                double fx = fwd.X.RawValue / 65536.0;
                double fz = fwd.Y.RawValue / 65536.0;
                state.VanishYawRad = (fx * fx + fz * fz) > 1e-6 ? System.Math.Atan2(fx, fz) : 0.0;

                if (_blinkVfxEnabled)
                {
                    _vfx?.Enqueue(
                        isAppear: false,
                        (float)(state.VanishXRaw / 65536.0),
                        (float)(state.VanishYRaw / 65536.0),
                        (float)(state.VanishZRaw / 65536.0));
                }
            }

            HiddenEntities[entity.Raw] = 1;
            Write("combo BLINK_OUT entity=" + entity.Raw + " rule=" + state.Rule.Label +
                " target=" + state.SavedTarget.Raw + " aiPaused=" + aiPaused + " ai=" + state.AiPath +
                " vanish=(" + MetersText(state.VanishXRaw) + "," + MetersText(state.VanishYRaw) + "," + MetersText(state.VanishZRaw) +
                ") at=" + SecondsText(nowRaw));
        }

        private static unsafe void HoldHidden(Frame f, ActiveComboState state)
        {
            // Pin at ground vanish position (no +18m sky jump so Boss camera never pulls upward).
            var tf = GetTransform(f, state.Entity);
            if (tf != null)
            {
                tf->RawPosition = MakeVec3Raw(state.VanishXRaw, state.VanishYRaw, state.VanishZRaw);
                tf->SetHasDiscontinuousMovement();
            }
            if (state.SavedBlockActions.HasValue)
            {
                var ac = GetActions(f, state.Entity);
                if (ac != null) ac->BlockActionExecution = new QBoolean { Value = 1 };
            }
        }

        private static unsafe void ExitHiddenAndTeleport(Frame f, ActiveComboState state, ComboStep step, long nowRaw)
        {
            var entity = state.Entity;
            HiddenEntities.TryRemove(entity.Raw, out _);
            RestoreHiddenFlags(f, state);
            if (state.NeedsHiddenRestore)
            {
                FinishState(state, "hidden flags restore pending", nowRaw);
                return;
            }

            var tf = GetTransform(f, entity);
            if (tf == null || step == null) return;

            double vanishX = state.VanishXRaw / 65536.0;
            double vanishY = state.VanishYRaw / 65536.0;
            double vanishZ = state.VanishZRaw / 65536.0;

            double targetX = vanishX, targetY = vanishY, targetZ = vanishZ;
            double targetFwdX = 0, targetFwdZ = -1;
            bool hasTarget = TryGetTargetTransform(f, entity, state, out var targetTf);
            if (hasTarget && targetTf != null)
            {
                targetX = targetTf->RawPosition.X.RawValue / 65536.0;
                targetY = targetTf->RawPosition.Y.RawValue / 65536.0;
                targetZ = targetTf->RawPosition.Z.RawValue / 65536.0;
                var tfwd = targetTf->GetForward2D();
                targetFwdX = tfwd.X.RawValue / 65536.0;
                targetFwdZ = tfwd.Y.RawValue / 65536.0;
            }

            var (landX, landZ, landYawRad) = EchoComboPolicy.ComputeBlinkLanding(
                step, vanishX, vanishZ, state.VanishYawRad, targetX, targetZ, targetFwdX, targetFwdZ);

            var desiredPos = MakeVec3(landX, targetY, landZ);
            FPVector3 finalPos;
            bool navSnapped = TrySnapToNavMesh(f, desiredPos, 3.0, out finalPos);
            if (!navSnapped && hasTarget)
                navSnapped = TrySnapToNavMesh(f, MakeVec3(targetX, targetY, targetZ), 3.0, out finalPos);
            if (!navSnapped)
                finalPos = MakeVec3Raw(state.VanishXRaw, state.VanishYRaw, state.VanishZRaw);

            if (step.FaceTarget && hasTarget)
            {
                double fx = finalPos.X.RawValue / 65536.0;
                double fz = finalPos.Z.RawValue / 65536.0;
                double dx = targetX - fx;
                double dz = targetZ - fz;
                if (dx * dx + dz * dz > 1e-6)
                    landYawRad = System.Math.Atan2(dx, dz);
            }

            var qRaw = EchoComboPolicy.YawToQuaternionRaw(landYawRad);
            tf->RawPosition = finalPos;
            tf->RawRotation = new FPQuaternion
            {
                X = new FP { RawValue = qRaw.X },
                Y = new FP { RawValue = qRaw.Y },
                Z = new FP { RawValue = qRaw.Z },
                W = new FP { RawValue = qRaw.W },
            };
            tf->SetHasDiscontinuousMovement();

            if (_blinkVfxEnabled)
            {
                _vfx?.Enqueue(
                    isAppear: true,
                    (float)(finalPos.X.RawValue / 65536.0),
                    (float)(finalPos.Y.RawValue / 65536.0),
                    (float)(finalPos.Z.RawValue / 65536.0));
            }

            Write("combo BLINK_IN entity=" + entity.Raw + " rule=" + state.Rule.Label +
                " hasTarget=" + hasTarget + " navSnapped=" + navSnapped +
                " target=(" + targetX.ToString("0.##", CultureInfo.InvariantCulture) + "," + targetY.ToString("0.##", CultureInfo.InvariantCulture) + "," + targetZ.ToString("0.##", CultureInfo.InvariantCulture) + ")" +
                " land=(" + MetersText(finalPos.X.RawValue) + "," + MetersText(finalPos.Y.RawValue) + "," + MetersText(finalPos.Z.RawValue) + ")" +
                " at=" + SecondsText(nowRaw));
        }

        private static unsafe void ExecuteFollowUpMove(Frame f, ActiveComboState state, long actionGuid, long startRaw, long nowRaw)
        {
            var entity = state.Entity;
            var ac = GetActions(f, entity);
            var action = Asset<ActionData>(f, actionGuid);
            if (ac == null || action == null)
            {
                FinishState(state, "missing followup action " + actionGuid, nowRaw);
                return;
            }

            var startTime = new FP { RawValue = startRaw };
            int? previousRequest = LayerRequest(ac);
            int result = ac->Execute(f, action, null, false, startTime, ActionComponent.ActionLayer, false, true, default);
            bool running = ac->IsExecutingAction(f, action);
            int? request = LayerRequest(ac);
            state.ActionRequest = running && result >= 0 && request.HasValue && previousRequest.HasValue &&
                result == request.Value && previousRequest.Value != request.Value && ac->ActionLayerData.Id.Value == actionGuid
                ? request : null;
            state.ActiveActionGuid = actionGuid;
            Write("combo FOLLOWUP entity=" + entity.Raw + " rule=" + state.Rule.Label +
                " action=" + actionGuid + " start=" + SecondsText(startRaw) + "s -> " + result + " executingNow=" + running);
            if (!running)
                FinishState(state, "followup did not start", nowRaw);
        }

        private static void FinishState(ActiveComboState state, string reason, long nowRaw)
        {
            var entity = state.Entity;
            HiddenEntities.TryRemove(entity.Raw, out _);
            QueueRestore(state);

            CooldownEnds[(entity.Raw, state.Rule.Index)] = nowRaw;
            ActiveRuns.Remove(entity.Raw);
            Write("combo END entity=" + entity.Raw + " rule=" + state.Rule.Label + " reason=" + reason + " at=" + SecondsText(nowRaw));
        }

        // Each flag is written back only while it still holds the value EnterHidden wrote (blocked / disabled / immune);
        // if the game changed it meanwhile, its value wins and we just drop ownership.
        private static unsafe void RestoreHiddenFlags(Frame f, ActiveComboState state)
        {
            var entity = state.Entity;
            Restore("block", entity, ref state.SavedBlockActions, value =>
            {
                var ac = GetActions(f, entity);
                if (ac == null) throw new InvalidOperationException("action component unavailable");
                if (ac->BlockActionExecution.Value == 0) return false;
                ac->BlockActionExecution = value;
                return true;
            });
            Restore("cc", entity, ref state.SavedCcEnabled, value =>
            {
                var cc = EntityRefExtensions.Has<CharacterControllerComponent>(entity, f) ? EntityRefExtensions.Get<CharacterControllerComponent>(entity, f) : null;
                if (cc == null) throw new InvalidOperationException("character controller unavailable");
                if (cc->Enabled) return false;
                cc->Enabled = value;
                return true;
            });
            Restore("immunity", entity, ref state.SavedIgnoreDamage, value =>
            {
                var dmg = EntityRefExtensions.Has<DamageResolverComponent>(entity, f) ? EntityRefExtensions.Get<DamageResolverComponent>(entity, f) : null;
                if (dmg == null) throw new InvalidOperationException("damage resolver unavailable");
                if (dmg->IgnoreDamage.Value == 0) return false;
                dmg->IgnoreDamage = value;
                return true;
            });
        }

        private static void Restore<T>(string flag, EntityRef entity, ref T? saved, Func<T, bool> restoreIfOwned) where T : struct
        {
            if (!saved.HasValue) return;
            try
            {
                if (!EchoComboPolicy.RestoreOwned(ref saved, restoreIfOwned))
                    Write("cleanup-" + flag + " skipped entity=" + entity.Raw + " (game changed it meanwhile)");
            }
            catch (Exception ex) { Write("cleanup-" + flag + " warning entity=" + entity.Raw + " " + ex.Message); }
        }

        private static unsafe void RestoreAiDisabled(Frame f, ActiveComboState state)
        {
            var host = state.AiHost;
            Restore("ai", host, ref state.SavedAiDisabled, value =>
            {
                var ai = EntityRefExtensions.Has<AiControllerComponent>(host, f) ? EntityRefExtensions.Get<AiControllerComponent>(host, f) : null;
                if (ai == null) throw new InvalidOperationException("AI controller unavailable");
                if (ai->IsDisabled.Value == 0) return false;
                ai->IsDisabled = value;
                return true;
            });
        }

        private static unsafe bool IsEligibleEchoKnight(Frame f, EntityRef entity, out long npcGuid)
        {
            npcGuid = 0;
            if (!EntityRefExtensions.Has<NpcAttachmentComponent>(entity, f)) return false;
            var npc = EntityRefExtensions.Get<NpcAttachmentComponent>(entity, f);
            if (npc == null || npc->NpcData.IsDefault) return false;
            npcGuid = npc->NpcData.Get(f)?.Guid.Value ?? 0;
            if (!EchoComboPolicy.IsEchoKnightNpc(npcGuid)) return false;

            return !EntityRefExtensions.Has<RaisedMinionComponent>(entity, f);
        }

        // Bosses keep AiControllerComponent on a separate controller entity; the pawn only holds
        // PawnComponent.ControllerRef (this is what AiUtils.TryGetAiControllerComponentFromPawn reads natively).
        private static unsafe AiControllerComponent* GetAiController(Frame f, EntityRef entity, out EntityRef host, out string path)
        {
            host = default;
            var notes = new List<string>(3);
            try
            {
                if (EntityRefExtensions.Has<PawnComponent>(entity, f))
                {
                    var pawn = EntityRefExtensions.Get<PawnComponent>(entity, f);
                    var controller = pawn != null ? pawn->ControllerRef : default;
                    if (!controller.IsValid) notes.Add("pawn.controller=invalid");
                    else if (!EntityRefExtensions.Has<AiControllerComponent>(controller, f)) notes.Add("controller=" + controller.Raw + " noAi");
                    else
                    {
                        var ai = EntityRefExtensions.Get<AiControllerComponent>(controller, f);
                        if (ai != null)
                        {
                            host = controller;
                            path = "pawn.controller=" + controller.Raw;
                            return ai;
                        }
                        notes.Add("controller=" + controller.Raw + " aiNull");
                    }
                }
                else notes.Add("noPawn");
            }
            catch (Exception ex) { notes.Add("pawn:" + ex.GetType().Name); }

            try
            {
                if (EntityRefExtensions.Has<AiControllerComponent>(entity, f))
                {
                    var ai = EntityRefExtensions.Get<AiControllerComponent>(entity, f);
                    if (ai != null)
                    {
                        host = entity;
                        path = "self";
                        return ai;
                    }
                }
                notes.Add("selfNoAi");
            }
            catch (Exception ex) { notes.Add("self:" + ex.GetType().Name); }

            try
            {
                if (AiUtils.TryGetAiControllerComponentFromPawn(f, entity, out var pawnAi) && pawnAi != null)
                {
                    // Safe to read for targeting, but not to pause without a known restore host.
                    path = "aiutils (unknown host)";
                    return pawnAi;
                }
                notes.Add("aiutilsFalse");
            }
            catch (Exception ex) { notes.Add("aiutils:" + ex.GetType().Name); }

            path = string.Join(",", notes);
            return null;
        }

        private static unsafe bool TryResolveTargetEntity(Frame f, EntityRef entity, ActiveComboState state, out EntityRef target)
        {
            target = default;
            try
            {
                if (AiUtils.TryGetTarget(f, entity, out target) && target.IsValid)
                    return true;
            }
            catch { }

            try
            {
                var ai = GetAiController(f, entity, out _, out _);
                if (ai != null && ai->AttackTargetRef.IsValid)
                {
                    target = ai->AttackTargetRef;
                    return true;
                }
            }
            catch { }

            try
            {
                if (AiUtils.TryGetNearestValidTarget(f, entity, out target) && target.IsValid)
                    return true;
            }
            catch { }

            if (state != null && state.SavedTarget.IsValid && AiUtils.ExistsAlive(f, state.SavedTarget))
            {
                target = state.SavedTarget;
                return true;
            }

            return false;
        }

        private static unsafe bool TryGetTargetTransform(Frame f, EntityRef entity, ActiveComboState state, out TransformComponent* targetTf)
        {
            targetTf = null;
            if (TryResolveTargetEntity(f, entity, state, out var target) && target.IsValid)
            {
                targetTf = GetTransform(f, target);
                if (targetTf != null) return true;
            }
            return false;
        }

        private static bool TrySnapToNavMesh(Frame f, FPVector3 desired, double maxOffsetMeters, out FPVector3 snapped)
        {
            snapped = desired;
            try
            {
                var maxOffset = new FP { RawValue = EchoComboPolicy.SecondsRaw(maxOffsetMeters) };
                return NavMeshAPI.TryGetNavMeshPosition(f, desired, out snapped, new Il2CppSystem.Nullable<FP>(maxOffset));
            }
            catch
            {
                return false;
            }
        }

        private static unsafe ActionComponent* GetActions(Frame f, EntityRef entity) =>
            entity.IsValid && EntityRefExtensions.Has<ActionComponent>(entity, f)
                ? EntityRefExtensions.Get<ActionComponent>(entity, f)
                : null;

        private static unsafe TransformComponent* GetTransform(Frame f, EntityRef entity) =>
            entity.IsValid && EntityRefExtensions.Has<TransformComponent>(entity, f)
                ? EntityRefExtensions.Get<TransformComponent>(entity, f)
                : null;

        private static T Asset<T>(Frame f, long guid) where T : AssetObject =>
            f.Context.ResourceManager.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>();

        private static FPVector3 MakeVec3(double x, double y, double z) =>
            MakeVec3Raw(EchoComboPolicy.SecondsRaw(x), EchoComboPolicy.SecondsRaw(y), EchoComboPolicy.SecondsRaw(z));

        private static FPVector3 MakeVec3Raw(long xRaw, long yRaw, long zRaw) => new()
        {
            X = new FP { RawValue = xRaw },
            Y = new FP { RawValue = yRaw },
            Z = new FP { RawValue = zRaw },
        };

        // Unity main thread visibility sync (zero cost when nothing is hidden).
        // Hidden entities are resolved through EntityViewTracker; the scene-wide scan is only a throttled fallback.
        private static void SyncHiddenViews()
        {
            if (HiddenEntities.IsEmpty)
            {
                _viewRescanCountdown = 0;
                if (HiddenViews.Count == 0) return;
            }

            if (!HiddenEntities.IsEmpty)
            {
                UnresolvedHiddenViews.Clear();
                foreach (var kv in HiddenEntities)
                {
                    ulong raw = kv.Key;
                    if (Il2CppMoon.Forsaken.EntityViewTracker.TryGetByEntityRef(new EntityRef { Raw = raw }, out Il2CppMoon.Forsaken.EntityView ev) &&
                        ev != null && ev.IsBoundToEntity && ev.EntityRef.Raw == raw)
                        HideView(raw, ev.Pointer, ev.gameObject);
                    else
                        UnresolvedHiddenViews.Add(raw);
                }

                if (UnresolvedHiddenViews.Count > 0 && EchoComboPolicy.TakeViewRescan(ref _viewRescanCountdown))
                {
                    var views = UnityEngine.Object.FindObjectsOfType<CharacterView>();
                    if (views != null)
                    {
                        foreach (var view in views)
                        {
                            if (view == null || !view.IsBoundToEntity) continue;
                            ulong raw = view.EntityRef.Raw;
                            if (!UnresolvedHiddenViews.Contains(raw) || !HiddenEntities.ContainsKey(raw)) continue;
                            HideView(raw, view.Pointer, view.gameObject);
                        }
                    }
                }
            }

            if (HiddenViews.Count > 0)
            {
                var toRestore = new List<ulong>();
                foreach (var kv in HiddenViews)
                {
                    if (!HiddenEntities.ContainsKey(kv.Key))
                        toRestore.Add(kv.Key);
                }
                foreach (ulong raw in toRestore)
                {
                    if (HiddenViews.TryGetValue(raw, out var hv))
                    {
                        RestoreViewState(hv);
                        HiddenViews.Remove(raw);
                    }
                }
            }
        }

        private static void HideView(ulong raw, IntPtr viewPtr, GameObject go)
        {
            if (HiddenViews.TryGetValue(raw, out var existing) && existing.ViewPtr == viewPtr) return;

            if (existing != null) RestoreViewState(existing);
            var hv = new HiddenViewState { ViewPtr = viewPtr };
            HiddenViews[raw] = hv;
            try
            {
                var renderers = go.GetComponentsInChildren<Renderer>(true);
                if (renderers != null)
                    EchoComboPolicy.HideEnabled(renderers, hv.Renderers, r => r != null && r.enabled, r => r.enabled = false);
            }
            catch
            {
                RestoreViewState(hv);
                HiddenViews.Remove(raw);
                throw;
            }
        }

        private static void RestoreAllHiddenViews()
        {
            foreach (var hv in HiddenViews.Values)
                RestoreViewState(hv);
            HiddenViews.Clear();
        }

        private static void RestoreViewState(HiddenViewState hv)
        {
            foreach (var r in hv.Renderers)
            {
                try
                {
                    if (r != null) r.enabled = true;
                }
                catch { /* destroyed object */ }
            }
            hv.Renderers.Clear();
        }

        private static string SecondsText(long raw) => (raw / 65536.0).ToString("0.###", CultureInfo.InvariantCulture);
        private static string MetersText(long raw) => (raw / 65536.0).ToString("0.##", CultureInfo.InvariantCulture);

        private static void Write(string line) =>
            PendingLogs.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + line);

        // OnUpdate and the post-unload ThreadPool flush may overlap; serialize so lines keep their order
        // and two appends never race for the file.
        private static void FlushLogs()
        {
            if (PendingLogs.IsEmpty || string.IsNullOrEmpty(_logPath)) return;
            lock (LogLock)
            {
                try
                {
                    var sb = new StringBuilder();
                    while (PendingLogs.TryDequeue(out string line))
                        sb.AppendLine(line);
                    if (sb.Length > 0)
                        File.AppendAllText(_logPath, sb.ToString(), Encoding.UTF8);
                }
                catch { /* log write best effort */ }
            }
        }

        // Keep one previous run's log as <name>.old once the live log passes EchoComboPolicy.MaxLogBytes.
        private static void RotateLogIfLarge()
        {
            try
            {
                var info = new FileInfo(_logPath);
                if (!info.Exists || !EchoComboPolicy.ShouldRotateLog(info.Length)) return;
                File.Move(_logPath, _logPath + ".old", true);
                Write("rotated previous log to " + EchoComboPolicy.LogFileName + ".old (" + info.Length + " bytes)");
            }
            catch (Exception ex) { Write("log rotation skipped: " + ex.GetType().Name); }
        }
    }
}
