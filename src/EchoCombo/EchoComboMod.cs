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
            internal QBoolean? SavedBlockActions;
            internal QBoolean? SavedIgnoreDamage;
            internal bool? SavedCcEnabled;
            internal long ActiveActionGuid;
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
        private static MelonPreferences_Entry<bool> _allowMinionsEntry;
        private static MelonPreferences_Entry<bool> _logActionsEntry;
        private static MelonPreferences_Entry<bool> _blinkVfxEnabledEntry;
        private static MelonPreferences_Entry<float> _blinkVfxScaleEntry;

        private static ComboTable _table = new(Array.Empty<ComboRule>(), Array.Empty<string>());
        private static readonly Dictionary<long, List<ComboRule>> RulesByOpener = new();

        private static volatile bool _enabled = true;
        private static volatile bool _allowMinions;
        private static volatile bool _logActions = true;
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
            _allowMinionsEntry = category.CreateEntry("allow_minions", false, "Allow Necromancy Echo Knight minions to also run combos");
            _logActionsEntry = category.CreateEntry("log_all_echo_actions", true, "Log observed Echo Knight actions for playtest verification");
            _blinkVfxEnabledEntry = category.CreateEntry("blink_vfx_enabled", true, "Spawn Blink smoke, flash, and audio VFX on vanish/reappear");
            _blinkVfxScaleEntry = category.CreateEntry("blink_vfx_scale", EchoComboPolicy.DefaultBlinkVfxScale, "Scale multiplier for Echo Knight Blink smoke VFX");

            _enabled = _enabledEntry.Value;
            _allowMinions = _allowMinionsEntry.Value;
            _logActions = _logActionsEntry.Value;
            _blinkVfxEnabled = _blinkVfxEnabledEntry.Value;
            _blinkVfxScale = _blinkVfxScaleEntry.Value;

            _configPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, EchoComboPolicy.ConfigFileName);
            _logPath = Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, EchoComboPolicy.LogFileName);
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
                    " allow_minions=" + _allowMinions + " blink_vfx=" + _blinkVfxEnabled +
                    " rules=" + _table.Rules.Length);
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
            HiddenEntities.Clear();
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
                _table = EchoComboPolicy.ParseConfig(EchoComboPolicy.DefaultConfigJson);
                RulesByOpener.Clear();
                foreach (var rule in _table.Rules)
                {
                    if (!RulesByOpener.TryGetValue(rule.OpenerGuid, out var list))
                        RulesByOpener[rule.OpenerGuid] = list = new List<ComboRule>();
                    list.Add(rule);
                }
                Write("config load failed (" + ex.GetType().Name + ": " + ex.Message + "); fell back to built-in default");
            }
        }

        public override void OnUpdate()
        {
            try
            {
                SyncHiddenViews();
                _vfx?.Pump(_enabled && _blinkVfxEnabled, _blinkVfxScale);
            }
            catch (Exception ex)
            {
                if (++_runtimeErrorCount <= 10)
                    Write("update-sync ERROR " + ex.GetType().Name + ": " + ex.Message);
            }
            FlushLogs();
        }

        private static void AfterMeleeExecute(MeleeAttackDataBase __instance, Frame __0, EntityRef __1, bool __result) =>
            OnActionExecuted(__instance, __0, __1, __result);

        private static void AfterAnimatedExecute(AnimatedActionData __instance, Frame __0, EntityRef __1, bool __result) =>
            OnActionExecuted(__instance, __0, __1, __result);

        private static unsafe void OnActionExecuted(ActionData action, Frame f, EntityRef entity, bool executed)
        {
            if (!_enabled || !executed || action == null || f == null || !f.IsVerified || !entity.IsValid) return;
            try
            {
                if (!IsEligibleEchoKnight(f, entity, out long npcGuid, out bool isMinion)) return;

                long actionGuid = action.Guid.Value;
                if (_logActions && ++_actionLogCount <= 200)
                {
                    Write("echo action entity=" + entity.Raw + " npc=" + npcGuid + " minion=" + isMinion +
                        " action=" + actionGuid + " time=" + SecondsText(f.TimeSinceStart.RawValue));
                }

                if (ActiveRuns.ContainsKey(entity.Raw)) return;
                if (!RulesByOpener.TryGetValue(actionGuid, out var candidates) || candidates.Count == 0) return;

                long nowRaw = f.TimeSinceStart.RawValue;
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
                if (++_runtimeErrorCount <= 10)
                    Write("execute-hook ERROR " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static unsafe void AfterEndOfFrame(Frame __0)
        {
            if (!_enabled || __0 == null || !__0.IsVerified) return;
            try
            {
                long nowRaw = __0.TimeSinceStart.RawValue;
                if (nowRaw < _lastSimRaw)
                {
                    if (ActiveRuns.Count > 0 || HiddenEntities.Count > 0)
                    {
                        ActiveRuns.Clear();
                        CooldownEnds.Clear();
                        HiddenEntities.Clear();
                        Write("session reset detected; cleared active combo state");
                    }
                }
                _lastSimRaw = nowRaw;

                if (ActiveRuns.Count == 0) return;

                var keys = new List<ulong>(ActiveRuns.Keys);
                foreach (ulong raw in keys)
                {
                    if (!ActiveRuns.TryGetValue(raw, out var state)) continue;
                    TickState(__0, state, nowRaw);
                }
            }
            catch (Exception ex)
            {
                if (++_runtimeErrorCount <= 10)
                    Write("end-of-frame ERROR " + ex.GetType().Name + ": " + ex.Message);
            }
        }

        private static unsafe void TickState(Frame f, ActiveComboState state, long nowRaw)
        {
            var entity = state.Entity;
            bool alive = entity.IsValid && AiUtils.ExistsAlive(f, entity);
            bool executingCurrent = false;
            if (alive && state.ActiveActionGuid != 0)
            {
                var ac = GetActions(f, entity);
                var data = Asset<ActionData>(f, state.ActiveActionGuid);
                if (ac != null && data != null)
                    executingCurrent = ac->IsExecutingAction(f, data);
            }

            var cmd = state.Run.Tick(nowRaw, alive, executingCurrent);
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
                    if (cmd.ActionGuid != 0)
                    {
                        ExecuteFollowUpMove(f, state, cmd.ActionGuid, cmd.StartRaw, nowRaw);
                        if (ActiveRuns.ContainsKey(entity.Raw))
                            RestoreAiDisabled(f, state);
                    }
                    else if (cmd.Reason != null)
                    {
                        FinishState(f, state, cmd.Reason, nowRaw);
                    }
                    break;

                case RunCommandKind.ExecuteMove:
                    ExecuteFollowUpMove(f, state, cmd.ActionGuid, cmd.StartRaw, nowRaw);
                    break;

                case RunCommandKind.Finish:
                    FinishState(f, state, cmd.Reason ?? "done", nowRaw);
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
            if (ac != null)
            {
                try { ac->Abort(f, ActionComponent.ActionLayer); }
                catch (Exception ex) { Write("abort warning entity=" + entity.Raw + " " + ex.GetType().Name + ": " + ex.Message); }
                state.SavedBlockActions = ac->BlockActionExecution;
                ac->BlockActionExecution = new QBoolean { Value = 1 };
            }
            state.ActiveActionGuid = 0;

            var enabled = new QBoolean { Value = 1 };
            bool aiPaused = false;
            try
            {
                var ai = GetAiController(f, entity, state, out var aiPath);
                if (ai != null)
                {
                    state.SavedAiDisabled = ai->IsDisabled;
                    ai->IsDisabled = enabled;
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
                    if (dmg != null) { state.SavedIgnoreDamage = dmg->IgnoreDamage; dmg->IgnoreDamage = enabled; }
                }
            }
            catch (Exception ex) { Write("immunity warning entity=" + entity.Raw + " " + ex.GetType().Name); }

            // Disable character controller collision while hidden at ground level (no sky-park -> no camera pull-up!).
            try
            {
                if (EntityRefExtensions.Has<CharacterControllerComponent>(entity, f))
                {
                    var cc = EntityRefExtensions.Get<CharacterControllerComponent>(entity, f);
                    if (cc != null) { state.SavedCcEnabled = cc->Enabled; cc->Enabled = false; }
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
            var ac = GetActions(f, state.Entity);
            if (ac != null)
                ac->BlockActionExecution = new QBoolean { Value = 1 };
        }

        private static unsafe void ExitHiddenAndTeleport(Frame f, ActiveComboState state, ComboStep step, long nowRaw)
        {
            var entity = state.Entity;
            HiddenEntities.TryRemove(entity.Raw, out _);
            RestoreBlockActions(f, state);

            if (state.SavedCcEnabled.HasValue)
            {
                try
                {
                    if (EntityRefExtensions.Has<CharacterControllerComponent>(entity, f))
                    {
                        var cc = EntityRefExtensions.Get<CharacterControllerComponent>(entity, f);
                        if (cc != null) cc->Enabled = state.SavedCcEnabled.Value;
                    }
                    state.SavedCcEnabled = null;
                }
                catch (Exception ex) { Write("restore-cc warning entity=" + entity.Raw + " " + ex.GetType().Name); }
            }

            if (state.SavedIgnoreDamage.HasValue)
            {
                try
                {
                    if (EntityRefExtensions.Has<DamageResolverComponent>(entity, f))
                    {
                        var dmg = EntityRefExtensions.Get<DamageResolverComponent>(entity, f);
                        if (dmg != null) dmg->IgnoreDamage = state.SavedIgnoreDamage.Value;
                    }
                    state.SavedIgnoreDamage = null;
                }
                catch (Exception ex) { Write("restore-immunity warning entity=" + entity.Raw + " " + ex.GetType().Name); }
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
                FinishState(f, state, "missing followup action " + actionGuid, nowRaw);
                return;
            }

            ac->BlockActionExecution = new QBoolean { Value = 0 };
            var startTime = new FP { RawValue = startRaw };
            int result = ac->Execute(f, action, null, false, startTime, ActionComponent.ActionLayer, false, true, default);
            bool running = ac->IsExecutingAction(f, action);
            state.ActiveActionGuid = actionGuid;
            Write("combo FOLLOWUP entity=" + entity.Raw + " rule=" + state.Rule.Label +
                " action=" + actionGuid + " start=" + SecondsText(startRaw) + "s -> " + result + " executingNow=" + running);
            if (!running)
                FinishState(f, state, "followup did not start", nowRaw);
        }

        private static unsafe void FinishState(Frame f, ActiveComboState state, string reason, long nowRaw)
        {
            var entity = state.Entity;
            HiddenEntities.TryRemove(entity.Raw, out _);
            RestoreBlockActions(f, state);

            if (state.SavedCcEnabled.HasValue)
            {
                try
                {
                    if (entity.IsValid && EntityRefExtensions.Has<CharacterControllerComponent>(entity, f))
                    {
                        var cc = EntityRefExtensions.Get<CharacterControllerComponent>(entity, f);
                        if (cc != null) cc->Enabled = state.SavedCcEnabled.Value;
                    }
                }
                catch (Exception ex) { Write("cleanup-cc warning entity=" + entity.Raw + " " + ex.GetType().Name); }
                state.SavedCcEnabled = null;
            }

            if (state.SavedIgnoreDamage.HasValue)
            {
                try
                {
                    if (entity.IsValid && EntityRefExtensions.Has<DamageResolverComponent>(entity, f))
                    {
                        var dmg = EntityRefExtensions.Get<DamageResolverComponent>(entity, f);
                        if (dmg != null) dmg->IgnoreDamage = state.SavedIgnoreDamage.Value;
                    }
                }
                catch (Exception ex) { Write("cleanup-immunity warning entity=" + entity.Raw + " " + ex.GetType().Name); }
                state.SavedIgnoreDamage = null;
            }

            RestoreAiDisabled(f, state);

            CooldownEnds[(entity.Raw, state.Rule.Index)] = nowRaw;
            ActiveRuns.Remove(entity.Raw);
            Write("combo END entity=" + entity.Raw + " rule=" + state.Rule.Label + " reason=" + reason + " at=" + SecondsText(nowRaw));
        }

        private static unsafe void RestoreBlockActions(Frame f, ActiveComboState state)
        {
            if (!state.SavedBlockActions.HasValue) return;
            try
            {
                var ac = GetActions(f, state.Entity);
                if (ac != null) ac->BlockActionExecution = state.SavedBlockActions.Value;
            }
            catch (Exception ex) { Write("cleanup-block warning entity=" + state.Entity.Raw + " " + ex.GetType().Name); }
            state.SavedBlockActions = null;
        }

        private static unsafe void RestoreAiDisabled(Frame f, ActiveComboState state)
        {
            if (!state.SavedAiDisabled.HasValue) return;
            try
            {
                var ai = GetAiController(f, state.Entity, state, out var aiPath);
                if (ai != null) ai->IsDisabled = state.SavedAiDisabled.Value;
                else Write("cleanup-ai warning entity=" + state.Entity.Raw + " controller lost why=" + aiPath);
            }
            catch (Exception ex) { Write("cleanup-ai warning entity=" + state.Entity.Raw + " " + ex.GetType().Name); }
            state.SavedAiDisabled = null;
        }

        private static unsafe bool IsEligibleEchoKnight(Frame f, EntityRef entity, out long npcGuid, out bool isMinion)
        {
            npcGuid = 0;
            isMinion = false;
            if (!EntityRefExtensions.Has<NpcAttachmentComponent>(entity, f)) return false;
            var npc = EntityRefExtensions.Get<NpcAttachmentComponent>(entity, f);
            if (npc == null || npc->NpcData.IsDefault) return false;
            npcGuid = npc->NpcData.Get(f)?.Guid.Value ?? 0;
            if (!EchoComboPolicy.IsEchoKnightNpc(npcGuid)) return false;

            isMinion = EntityRefExtensions.Has<RaisedMinionComponent>(entity, f);
            if (isMinion && !_allowMinions) return false;
            return true;
        }

        // Bosses keep AiControllerComponent on a separate controller entity; the pawn only holds
        // PawnComponent.ControllerRef (this is what AiUtils.TryGetAiControllerComponentFromPawn reads natively).
        private static unsafe AiControllerComponent* GetAiController(Frame f, EntityRef entity, ActiveComboState state)
            => GetAiController(f, entity, state, out _);

        private static unsafe AiControllerComponent* GetAiController(Frame f, EntityRef entity, ActiveComboState state, out string path)
        {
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
                    path = "aiutils";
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
                var ai = GetAiController(f, entity, state);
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
        private static void SyncHiddenViews()
        {
            if (HiddenEntities.IsEmpty && HiddenViews.Count == 0) return;

            if (!HiddenEntities.IsEmpty)
            {
                var views = UnityEngine.Object.FindObjectsOfType<CharacterView>();
                if (views != null)
                {
                    foreach (var view in views)
                    {
                        if (view == null || !view.IsBoundToEntity) continue;
                        ulong raw = view.EntityRef.Raw;
                        if (!HiddenEntities.ContainsKey(raw)) continue;
                        if (HiddenViews.TryGetValue(raw, out var existing) && existing.ViewPtr == view.Pointer) continue;

                        if (existing != null) RestoreViewState(existing);
                        var hv = new HiddenViewState { ViewPtr = view.Pointer };
                        var renderers = view.gameObject.GetComponentsInChildren<Renderer>(true);
                        if (renderers != null)
                        {
                            foreach (var r in renderers)
                            {
                                if (r == null || !r.enabled) continue;
                                r.enabled = false;
                                hv.Renderers.Add(r);
                            }
                        }
                        HiddenViews[raw] = hv;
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

        private static void FlushLogs()
        {
            if (PendingLogs.IsEmpty || string.IsNullOrEmpty(_logPath)) return;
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
}
