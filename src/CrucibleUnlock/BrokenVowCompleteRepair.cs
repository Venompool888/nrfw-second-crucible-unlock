using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Completes Broken Vow's static simulation assets before InitializeContentSystem compiles
    // behavior trees: sets ExecutionerData.IsBoss=true, widens the arena disengage polygon,
    // attaches ExecutionerDefeated world event flag, restores unwired sword/AOE/shield moves,
    // fixes broken AI conditions/weights, adds Phase 2 roar, and enforces shield-kill permanence.
    internal static class BrokenVowCompleteRepair
    {
        private static readonly object RevertLock = new object();
        private static readonly HashSet<IntPtr> AppliedPointers = new HashSet<IntPtr>();
        private static readonly List<Action> AppliedUndos = new List<Action>();
        private static bool _enabled;
        private static int _errors;

        internal static void Install(PatchOwner owner)
        {
            TrialRepairLog.Patch(owner, typeof(InitializeContentSystem), "OnInit",
                new[] { typeof(Frame) }, typeof(BrokenVowCompleteRepair), prefix: nameof(BeforeInit));
            _errors = 0;
            _enabled = true;
            TrialRepairLog.Write("[broken-vow-complete] installed InitializeContentSystem.OnInit prefix for native boss/AI/director completion");
        }

        internal static void RevertIfApplied()
        {
            lock (RevertLock)
            {
                if (AppliedUndos.Count == 0 && AppliedPointers.Count == 0) return;
                int reverted = 0;
                for (int i = AppliedUndos.Count - 1; i >= 0; --i)
                {
                    try { AppliedUndos[i]?.Invoke(); ++reverted; }
                    catch (Exception e)
                    {
                        TrialRepairLog.Write("[broken-vow-complete] revert warning: " + e.GetType().Name + ": " + e.Message);
                    }
                }
                AppliedUndos.Clear();
                AppliedPointers.Clear();
                TrialRepairLog.Write("[broken-vow-complete] REVERTED static QDB edits (" + reverted + ") for online hot-slim");
            }
        }

        private static void BeforeInit(Frame __0)
        {
            if (!_enabled || __0 == null) return;
            if (!CrucibleOnlineGate.IsAllowed(__0))
            {
                RevertIfApplied();
                return;
            }
            try
            {
                var rm = __0.Context?.ResourceManager;
                var serializer = __0.Context?.AssetSerializer;
                if (rm == null || serializer == null) return;

                lock (RevertLock)
                {
                    if (!CrucibleOnlineGate.IsAllowed(__0))
                    {
                        RevertIfApplied();
                        return;
                    }
                    bool bossSet = ApplyEntityBossFlag(__0);
                    bool dirSet = ApplyDirectorPolygonAndEvent(__0);
                    bool execAiSet = ApplyExecutionerAi(__0, serializer);
                    bool shieldAiSet = ApplyShieldAi(__0, serializer);

                    if (bossSet || dirSet || execAiSet || shieldAiSet)
                    {
                        TrialRepairLog.Write("[broken-vow-complete] APPLIED: IsBoss=" + bossSet +
                            "; directorArenaAndEvent=" + dirSet +
                            "; execAI=" + execAiSet +
                            "; shieldAI=" + shieldAiSet);
                    }
                }
            }
            catch (Exception error)
            {
                if (++_errors <= 3)
                    TrialRepairLog.Write("[broken-vow-complete] ERROR " + error.GetType().Name + ": " + error.Message);
                if (_errors >= 3)
                {
                    _enabled = false;
                    TrialRepairLog.Write("[broken-vow-complete] disabled after errors; restart required");
                }
            }
        }

        private static bool ApplyEntityBossFlag(Frame frame)
        {
            var data = frame.Context.ResourceManager.GetAsset(new AssetGuid { Value = BrokenVowBossPolicy.EntityDataGuid })?.TryCast<NpcEntityData>();
            if (data == null || AppliedPointers.Contains(data.Pointer)) return false;
            bool originalIsBoss = data.IsBoss;
            data.IsBoss = true;
            AppliedUndos.Add(() => data.IsBoss = originalIsBoss);
            AppliedPointers.Add(data.Pointer);
            return true;
        }

        private static bool ApplyDirectorPolygonAndEvent(Frame frame)
        {
            var rm = frame.Context.ResourceManager;
            var exec = rm.GetAsset(new AssetGuid { Value = BrokenVowBossPolicy.DirectorStrategyGuid })?.TryCast<BossBattleDirectorStrategyData>();
            if (exec == null || AppliedPointers.Contains(exec.Pointer)) return false;

            var warrick = rm.GetAsset(new AssetGuid { Value = BrokenVowBossPolicy.WarrickDirectorStrategyGuid })?.TryCast<BossBattleDirectorStrategyData>();
            var pts = warrick?.EmbeddedShape?.PolygonPoints;
            var shape = exec.EmbeddedShape;
            var originalPoints = shape?.PolygonPoints;
            Il2CppStructArray<FPVector2> copy = null;
            if (shape != null && pts != null && pts.Length > 0)
            {
                copy = new Il2CppStructArray<FPVector2>(pts.Length);
                for (int i = 0; i < pts.Length; i++) copy[i] = pts[i];
            }

            var bossRush = rm.GetAsset(new AssetGuid { Value = BrokenVowBossPolicy.BossRushExecutionerDirectorStrategyGuid })?.TryCast<BossBattleDirectorStrategyData>();
            var links = bossRush?.OnKilledWorldEventFlagDataLinks;
            var originalLinks = exec.OnKilledWorldEventFlagDataLinks;
            Il2CppSystem.Collections.Generic.List<QuantumConditionIsWorldEventSet> target = null;
            if ((originalLinks == null || originalLinks.Count == 0) && links != null && links.Count > 0)
            {
                target = new Il2CppSystem.Collections.Generic.List<QuantumConditionIsWorldEventSet>();
                for (int i = 0; i < links.Count; i++) target.Add(links[i]);
            }
            if (copy == null && target == null) return false;
            var edits = new List<(Action Apply, Action Undo)>();
            if (copy != null) edits.Add((() => shape.PolygonPoints = copy, () => shape.PolygonPoints = originalPoints));
            if (target != null) edits.Add((() => exec.OnKilledWorldEventFlagDataLinks = target,
                () => exec.OnKilledWorldEventFlagDataLinks = originalLinks));
            BrokenVowCompletePolicy.Commit(edits);
            for (int i = 0; i < edits.Count; ++i) AppliedUndos.Add(edits[i].Undo);
            AppliedPointers.Add(exec.Pointer);
            return true;
        }

        private static bool ApplyExecutionerAi(Frame frame, IAssetSerializer serializer)
        {
            var ai = frame.Context.ResourceManager.GetAsset(new AssetGuid { Value = BrokenVowBossPolicy.ControllerGuid })?.TryCast<GenericBossAiControllerData>();
            if (ai == null || AppliedPointers.Contains(ai.Pointer)) return false;

            var groups = ai.ActionList?.ActionGroups;
            if (groups == null || groups.Length < 4) return false;
            var edits = new List<(Action Apply, Action Undo)>();
            var scratch = CloneController(serializer, ai);
            var scratchPool = CollectScratchActions(scratch);
            var usedScratch = new HashSet<IntPtr>();

            ActionSelection NextTemplate(int minCombos)
            {
                for (int idx = 0; idx < scratchPool.Count; idx++)
                {
                    var candidate = scratchPool[idx];
                    if (candidate == null || usedScratch.Contains(candidate.Pointer)) continue;
                    int combos = candidate.ComboParams?.Length ?? 0;
                    if (combos >= minCombos)
                    {
                        usedScratch.Add(candidate.Pointer);
                        return candidate;
                    }
                }
                throw new InvalidOperationException("Exhausted Executioner scratch action templates (minCombos=" + minCombos + ").");
            }

            // 1. Enable RangedRetaliationConfig.
            var config = ai.RangedRetaliationConfig;
            if (config != null)
            {
                bool enabled = config.Enabled;
                int minHits = config.MinRangedHits;
                var distance = config.MaxDistance;
                var newDistance = FP.FromRaw(BrokenVowCompletePolicy.RangedRetaliationMaxDistRaw);
                edits.Add((() => config.Enabled = true, () => config.Enabled = enabled));
                edits.Add((() => config.MinRangedHits = BrokenVowCompletePolicy.RangedRetaliationMinHits, () => config.MinRangedHits = minHits));
                edits.Add((() => config.MaxDistance = newDistance, () => config.MaxDistance = distance));
            }

            // 2. Group 0 (Teleport Attacks): tag If player far for RangedRetaliation & fix healing punish weight.
            var g0 = groups[0].Actions;
            if (g0 != null)
            {
                for (int i = 0; i < g0.Length; i++)
                {
                    var act = g0[i];
                    if (act == null) continue;
                    string name = act.DebugParams?.Name;
                    var selection = act.SelectionParams;
                    var cooldown = selection?.Cooldown;
                    if (name == "If player far" && cooldown != null)
                    {
                        var flags = cooldown.Flags;
                        edits.Add((() => cooldown.Flags = flags | (CooldownFlags)BrokenVowCompletePolicy.CooldownFlagRangedRetaliation,
                            () => cooldown.Flags = flags));
                    }
                    else if (HasCondition(selection?.Conditions, BrokenVowCompletePolicy.CondTargetPlayerIsHealing))
                    {
                        var weight = selection.BaseWeight;
                        var newWeight = FP.FromRaw(BrokenVowCompletePolicy.HealingPunishWeightRaw);
                        edits.Add((() => selection.BaseWeight = newWeight, () => selection.BaseWeight = weight));
                    }
                }
            }

            // 3. Group 1 (Main Combat): fix contradictory Phase 1 Shield Bash B combo condition + add 3 unwired attacks.
            var g1 = groups[1].Actions;
            if (g1 != null)
            {
                for (int i = 0; i < g1.Length; i++)
                {
                    var act = g1[i];
                    if (act == null || act.Data.Id.Value != BrokenVowCompletePolicy.RetimedShieldAttackGuid) continue;
                    var combos = act.ComboParams;
                    if (combos == null || combos.Length < 2) continue;
                    var fastBash = combos[1];
                    if (fastBash != null && fastBash.Action.Id.Value == BrokenVowCompletePolicy.RetimedShieldAttackBFastGuid)
                    {
                        var conditions = fastBash.Conditions;
                        var filtered = RemoveCondition(conditions, BrokenVowCompletePolicy.CondHealthFrac);
                        edits.Add((() => fastBash.Conditions = filtered, () => fastBash.Conditions = conditions));
                    }
                }

                var longRun = BuildLongRunAttack(NextTemplate(0));
                var delayedAoe = BuildDelayedAoeAttack(NextTemplate(1));
                var spinForward = BuildSpinForwardAttack(NextTemplate(0));
                StageGroupActions(edits, groups, 1, g1, AppendActions(g1, longRun, delayedAoe, spinForward));
            }

            // 4. Group 2 (Without Shield Combat): fix Phase 2 collapse + enforce ShieldAlive on Shield Attach + add gap closers.
            var g2 = groups[2].Actions;
            if (g2 != null)
            {
                for (int i = 0; i < g2.Length; i++)
                {
                    var act = g2[i];
                    if (act == null) continue;
                    var selection = act.SelectionParams;
                    if (selection == null) continue;
                    var conditions = selection.Conditions;
                    if (act.Data.Id.Value == BrokenVowCompletePolicy.RetimedSwordComboAttackGuid)
                    {
                        var filtered = RemoveCondition(conditions, BrokenVowCompletePolicy.CondHealthFrac);
                        edits.Add((() => selection.Conditions = filtered, () => selection.Conditions = conditions));
                    }
                    else if (act.Data.Id.Value == BrokenVowCompletePolicy.ShieldAttachGuid && conditions != null)
                    {
                        var copy = new Il2CppStructArray<ConditionData>(conditions.Length);
                        for (int j = 0; j < conditions.Length; j++) copy[j] = conditions[j];
                        UpdateShieldStateCondition(copy, BrokenVowCompletePolicy.PackShieldState(BrokenVowCompletePolicy.ShieldStateDetachedAlive));
                        edits.Add((() => selection.Conditions = copy, () => selection.Conditions = conditions));
                    }
                }

                var phase2TwoHand = CloneActionFromScratch(scratch, BrokenVowCompletePolicy.TwoHandSwordComboGuid, usedScratch);
                var wsTeleportClose = BuildWithoutShieldTeleportClose(NextTemplate(0));
                var wsLongRun = BuildLongRunAttack(NextTemplate(0));
                var wsSpinForward = BuildSpinForwardAttack(NextTemplate(0));
                var wsDelayedAoe = BuildDelayedAoeAttack(NextTemplate(1));
                StageGroupActions(edits, groups, 2, g2, AppendActions(g2, phase2TwoHand, wsTeleportClose, wsLongRun, wsSpinForward, wsDelayedAoe));
            }

            // 5. Group 3 (Dodge Teleport - active with or without shield): add one-time Phase 2 Transition Roar.
            var g3 = groups[3].Actions;
            if (g3 != null)
            {
                var phase2Roar = BuildPhase2TransitionRoar(NextTemplate(0));
                StageGroupActions(edits, groups, 3, g3, AppendActions(g3, phase2Roar));
            }

            BrokenVowCompletePolicy.Commit(edits);
            for (int i = 0; i < edits.Count; ++i) AppliedUndos.Add(edits[i].Undo);
            AppliedPointers.Add(ai.Pointer);
            return true;
        }

        private static bool ApplyShieldAi(Frame frame, IAssetSerializer serializer)
        {
            var shieldAi = frame.Context.ResourceManager.GetAsset(new AssetGuid { Value = BrokenVowBossPolicy.ShieldControllerGuid })?.TryCast<GenericBossAiControllerData>();
            if (shieldAi == null || AppliedPointers.Contains(shieldAi.Pointer)) return false;

            var groups = shieldAi.ActionList?.ActionGroups;
            if (groups == null || groups.Length < 1 || groups[0].Actions == null) return false;

            var scratch = CloneController(serializer, shieldAi);
            var scratchActions = scratch.ActionList?.ActionGroups?[0].Actions;
            if (scratchActions == null || scratchActions.Length < 2)
                throw new InvalidOperationException("Unexpected Executioner Shield scratch action count.");

            var leftSwipe = BuildShieldSwipe(scratchActions[0], "Shield Left Swipe", BrokenVowCompletePolicy.ShieldLeftAttackGuid);
            var rightSwipe = BuildShieldSwipe(scratchActions[1], "Shield Right Swipe", BrokenVowCompletePolicy.ShieldRightAttackGuid);
            var originalActions = groups[0].Actions;
            SetGroupActions(groups, 0, AppendActions(originalActions, leftSwipe, rightSwipe));
            AppliedUndos.Add(() => SetGroupActions(groups, 0, originalActions));
            AppliedPointers.Add(shieldAi.Pointer);
            return true;
        }

        private static GenericBossAiControllerData CloneController(IAssetSerializer serializer, GenericBossAiControllerData source)
        {
            var bytes = IAssetSerializerExtensions.AssetToByteArray(serializer, source);
            var clones = IAssetSerializerExtensions.AssetsFromByteArray(serializer, bytes);
            var copy = clones != null && clones.Length == 1 ? clones[0]?.TryCast<GenericBossAiControllerData>() : null;
            if (copy == null || copy.Pointer == source.Pointer)
                throw new InvalidOperationException("AI controller scratch clone failed: " + source.Guid.Value);
            return copy;
        }

        private static List<ActionSelection> CollectScratchActions(GenericBossAiControllerData scratch)
        {
            var list = new List<ActionSelection>();
            var groups = scratch.ActionList?.ActionGroups;
            if (groups == null) return list;
            // Prefer muted test group (index 4) first, then other groups so we have plenty of distinct objects.
            for (int g = groups.Length - 1; g >= 0; g--)
            {
                var actions = groups[g].Actions;
                if (actions == null) continue;
                for (int i = 0; i < actions.Length; i++)
                    if (actions[i] != null) list.Add(actions[i]);
            }
            return list;
        }

        private static ActionSelection CloneActionFromScratch(GenericBossAiControllerData scratch, long actionGuid, HashSet<IntPtr> usedScratch)
        {
            var groups = scratch.ActionList?.ActionGroups;
            if (groups != null)
            {
                for (int g = 0; g < groups.Length; g++)
                {
                    var actions = groups[g].Actions;
                    if (actions == null) continue;
                    for (int i = 0; i < actions.Length; i++)
                    {
                        var act = actions[i];
                        if (act != null && act.Data.Id.Value == actionGuid && usedScratch.Add(act.Pointer))
                            return act;
                    }
                }
            }
            throw new InvalidOperationException("Scratch action not found: " + actionGuid);
        }

        private static ActionSelection BuildLongRunAttack(ActionSelection template)
        {
            ConfigureCommon(template, "Long Run Attack", BrokenVowCompletePolicy.LongRunAttackGuid,
                cooldownRaw: 458752L, variationRaw: 13107L, weightRaw: 196608L,
                flags: (CooldownFlags)BrokenVowCompletePolicy.CooldownFlagRangedRetaliation);
            template.SelectionParams.Conditions = MakeConditions(
                Cond(BrokenVowCompletePolicy.CondAngle, 0, 9175040L, 0L),
                Cond(BrokenVowCompletePolicy.CondDistance, 7, 327680L, 983040L));
            template.ComboParams = new Il2CppReferenceArray<ComboParams>(0);
            return template;
        }

        private static ActionSelection BuildDelayedAoeAttack(ActionSelection template)
        {
            ConfigureCommon(template, "Phase 2 Delayed AOE", BrokenVowCompletePolicy.DelayedAttackGuid,
                cooldownRaw: 1048576L, variationRaw: 13107L, weightRaw: 163840L, flags: CooldownFlags.None);
            template.SelectionParams.Conditions = MakeConditions(
                Cond(BrokenVowCompletePolicy.CondHealthFrac, 2, 0L, BrokenVowCompletePolicy.Phase2HealthThresholdRaw),
                Cond(BrokenVowCompletePolicy.CondAngle, 0, 10485760L, 0L),
                Cond(BrokenVowCompletePolicy.CondDistance, 2, 0L, 524288L));
            var follow = template.ComboParams[0];
            follow.Action = new AssetRefCommonActionData { Id = new AssetGuid { Value = BrokenVowCompletePolicy.DelayedAttackFollowUpGuid } };
            follow.Probability = FP.FromRaw(65536L);
            follow.IgnoreTarget = false;
            follow.Skippable = false;
            follow.Timeout = default;
            follow.Conditions = MakeConditions(Cond(BrokenVowCompletePolicy.CondDistance, 2, 0L, 524288L));
            template.ComboParams = BuildComboArray(follow);
            return template;
        }

        private static ActionSelection BuildSpinForwardAttack(ActionSelection template)
        {
            ConfigureCommon(template, "Spin Forward", BrokenVowCompletePolicy.SpinAttackForwardGuid,
                cooldownRaw: 786432L, variationRaw: 13107L, weightRaw: 131072L, flags: CooldownFlags.None);
            template.SelectionParams.Conditions = MakeConditions(
                Cond(BrokenVowCompletePolicy.CondAngle, 0, 10485760L, 0L),
                Cond(BrokenVowCompletePolicy.CondDistance, 7, 196608L, 589824L));
            template.ComboParams = new Il2CppReferenceArray<ComboParams>(0);
            return template;
        }

        private static ActionSelection BuildWithoutShieldTeleportClose(ActionSelection template)
        {
            ConfigureCommon(template, "Without Shield Teleport Close", BrokenVowCompletePolicy.TeleportCloseGuid,
                cooldownRaw: 458752L, variationRaw: 0L, weightRaw: 196608L,
                flags: (CooldownFlags)BrokenVowCompletePolicy.CooldownFlagRangedRetaliation);
            template.SelectionParams.Conditions = MakeConditions(
                Cond(BrokenVowCompletePolicy.CondDistance, 1, 458752L, 0L));
            template.ComboParams = new Il2CppReferenceArray<ComboParams>(0);
            return template;
        }

        private static ActionSelection BuildPhase2TransitionRoar(ActionSelection template)
        {
            ConfigureCommon(template, "Phase 2 Transition Roar", BrokenVowCompletePolicy.Phase2TauntGuid,
                cooldownRaw: BrokenVowCompletePolicy.Phase2TauntCooldownRaw, variationRaw: 0L,
                weightRaw: BrokenVowCompletePolicy.Phase2TauntWeightRaw, flags: CooldownFlags.None);
            template.SelectionParams.Conditions = MakeConditions(
                Cond(BrokenVowCompletePolicy.CondHealthFrac, 2, 0L, BrokenVowCompletePolicy.Phase2HealthThresholdRaw));
            template.ComboParams = new Il2CppReferenceArray<ComboParams>(0);
            return template;
        }

        private static ActionSelection BuildShieldSwipe(ActionSelection template, string name, long guid)
        {
            if (template.DebugParams != null)
            {
                template.DebugParams.Name = name;
                template.DebugParams.Mute = false;
                template.DebugParams.Solo = false;
            }
            template.Data = new AssetRefCommonActionData { Id = new AssetGuid { Value = guid } };
            template.ActionId = ActionId.Default;
            var sp = template.SelectionParams;
            if (sp != null)
            {
                sp.SelectionChance = FP.FromRaw(65536L);
                sp.BaseWeight = FP.FromRaw(98304L); // 1.5
                sp.Additives = new Il2CppStructArray<WeightData>(0);
                sp.Multipliers = new Il2CppStructArray<WeightData>(0);
                sp.Conditions = MakeConditions(
                    Cond(BrokenVowCompletePolicy.CondAngle, 0, 10485760L, 0L),
                    Cond(BrokenVowCompletePolicy.CondDistance, 2, 0L, 294912L)); // 4.5m
                if (sp.Cooldown != null)
                {
                    sp.Cooldown.BaseCooldown = new VariableCooldown
                    {
                        BaseValue = FP.FromRaw(229376L),     // 3.5s
                        VariationFrac = FP.FromRaw(13107L)   // 0.2
                    };
                }
            }
            template.ComboParams = new Il2CppReferenceArray<ComboParams>(0);
            return template;
        }

        private static void ConfigureCommon(ActionSelection template, string name, long actionGuid,
            long cooldownRaw, long variationRaw, long weightRaw, CooldownFlags flags)
        {
            if (template.DebugParams != null)
            {
                template.DebugParams.Name = name;
                template.DebugParams.Mute = false;
                template.DebugParams.Solo = false;
            }
            template.Data = new AssetRefCommonActionData { Id = new AssetGuid { Value = actionGuid } };
            template.ActionId = ActionId.Default;
            var sp = template.SelectionParams;
            if (sp == null) throw new InvalidOperationException("Template SelectionParams missing.");
            sp.SelectionChance = FP.FromRaw(65536L);
            sp.BaseWeight = FP.FromRaw(weightRaw);
            sp.Additives = new Il2CppStructArray<WeightData>(0);
            sp.Multipliers = new Il2CppStructArray<WeightData>(0);
            if (sp.Cooldown != null)
            {
                sp.Cooldown.Flags = flags;
                sp.Cooldown.ReceiveChannels = CooldownChannel.None;
                sp.Cooldown.CooldownEvents = new Il2CppStructArray<CooldownEventData>(0);
                sp.Cooldown.BaseCooldown = new VariableCooldown
                {
                    BaseValue = FP.FromRaw(cooldownRaw),
                    VariationFrac = FP.FromRaw(variationRaw)
                };
            }
        }

        private static ConditionData Cond(int param, int packedBits, long fp0Raw, long fp1Raw) => new ConditionData
        {
            Parameter = (ConditionType)param,
            Flags = 0,
            PackedBits = packedBits,
            Fp0 = FP.FromRaw(fp0Raw),
            Fp1 = FP.FromRaw(fp1Raw)
        };

        private static Il2CppStructArray<ConditionData> MakeConditions(params ConditionData[] items)
        {
            var arr = new Il2CppStructArray<ConditionData>(items.Length);
            for (int i = 0; i < items.Length; i++) arr[i] = items[i];
            return arr;
        }

        private static Il2CppReferenceArray<ComboParams> BuildComboArray(params ComboParams[] items)
        {
            var arr = new Il2CppReferenceArray<ComboParams>(items.Length);
            var elementSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(arr.Pointer));
            if (elementSize != IntPtr.Size)
                throw new InvalidOperationException("ComboParams reference array ABI is incompatible.");
            for (int i = 0; i < items.Length; i++)
            {
                var target = IntPtr.Add(arr.Pointer, checked(4 * IntPtr.Size + i * elementSize));
                IL2CPP.il2cpp_gc_wbarrier_set_field(arr.Pointer, target, items[i].Pointer);
            }
            return arr;
        }

        private static ActionSelection FindAction(Il2CppReferenceArray<ActionSelection> actions, long guid)
        {
            for (int i = 0; i < actions.Length; i++)
                if (actions[i] != null && actions[i].Data.Id.Value == guid) return actions[i];
            return null;
        }

        private static bool HasCondition(Il2CppStructArray<ConditionData> conds, int parameter)
        {
            if (conds == null) return false;
            for (int i = 0; i < conds.Length; i++)
                if ((int)conds[i].Parameter == parameter) return true;
            return false;
        }

        private static Il2CppStructArray<ConditionData> RemoveCondition(Il2CppStructArray<ConditionData> conds, int parameter)
        {
            if (conds == null) return new Il2CppStructArray<ConditionData>(0);
            var kept = new List<ConditionData>(conds.Length);
            for (int i = 0; i < conds.Length; i++)
                if ((int)conds[i].Parameter != parameter) kept.Add(conds[i]);
            return MakeConditions(kept.ToArray());
        }

        private static void UpdateShieldStateCondition(Il2CppStructArray<ConditionData> conds, int packedBits)
        {
            if (conds == null) return;
            for (int i = 0; i < conds.Length; i++)
            {
                if ((int)conds[i].Parameter != BrokenVowCompletePolicy.CondExecutionerShieldState) continue;
                var c = conds[i];
                c.PackedBits = packedBits;
                conds[i] = c;
            }
        }

        private static Il2CppReferenceArray<ActionSelection> AppendActions(Il2CppReferenceArray<ActionSelection> existing,
            params ActionSelection[] additions)
        {
            var merged = new Il2CppReferenceArray<ActionSelection>(existing.Length + additions.Length);
            var elementSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(merged.Pointer));
            if (elementSize != IntPtr.Size)
                throw new InvalidOperationException("ActionSelection reference array ABI is incompatible.");
            for (int i = 0; i < existing.Length; i++)
            {
                if (existing[i] == null) throw new InvalidOperationException("Null existing AI ActionSelection.");
                var target = IntPtr.Add(merged.Pointer, checked(4 * IntPtr.Size + i * elementSize));
                IL2CPP.il2cpp_gc_wbarrier_set_field(merged.Pointer, target, existing[i].Pointer);
            }
            for (int j = 0; j < additions.Length; j++)
            {
                if (additions[j] == null) throw new InvalidOperationException("Null appended AI ActionSelection.");
                var target = IntPtr.Add(merged.Pointer, checked(4 * IntPtr.Size + (existing.Length + j) * elementSize));
                IL2CPP.il2cpp_gc_wbarrier_set_field(merged.Pointer, target, additions[j].Pointer);
            }
            return merged;
        }

        private static void StageGroupActions(List<(Action Apply, Action Undo)> edits,
            Il2CppReferenceArray<ActionSelectionGroup> groups, int index,
            Il2CppReferenceArray<ActionSelection> original, Il2CppReferenceArray<ActionSelection> replacement)
        {
            edits.Add((() => SetGroupActions(groups, index, replacement), () => SetGroupActions(groups, index, original)));
        }

        private static void SetGroupActions(Il2CppReferenceArray<ActionSelectionGroup> groups,
            int index, Il2CppReferenceArray<ActionSelection> actions)
        {
            var groupClass = Il2CppClassPointerStore<ActionSelectionGroup>.NativeClassPtr;
            uint alignment = 0;
            var valueSize = IL2CPP.il2cpp_class_value_size(groupClass, ref alignment);
            var arrayClass = IL2CPP.il2cpp_object_get_class(groups.Pointer);
            var elementSize = IL2CPP.il2cpp_array_element_size(arrayClass);
            var field = IL2CPP.il2cpp_class_get_field_from_name(groupClass, "Actions");
            if (field == IntPtr.Zero || valueSize <= 0 || valueSize != elementSize ||
                !IL2CPP.il2cpp_class_is_valuetype(groupClass))
                throw new InvalidOperationException("Action group array ABI is incompatible.");
            var offset = checked((int)IL2CPP.il2cpp_field_get_offset(field)) - 2 * IntPtr.Size;
            if (offset < 0 || offset + IntPtr.Size > elementSize || index < 0 || index >= groups.Length)
                throw new InvalidOperationException("Action group field offset is invalid.");
            var target = IntPtr.Add(groups.Pointer, checked(4 * IntPtr.Size + index * elementSize + offset));
            IL2CPP.il2cpp_gc_wbarrier_set_field(groups.Pointer, target, actions.Pointer);
        }
    }
}
