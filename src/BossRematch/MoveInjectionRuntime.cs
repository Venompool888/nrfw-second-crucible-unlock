using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;

namespace BossRematch
{
    /// <summary>
    /// Module B & Module C: Injects audited deleted Boss moves (Module B) and 3 zero-ref enemy grabs (Module C)
    /// into AiControllerData / EnemyWeaponData before InitializeContentSystem.OnInit compiles behavior trees.
    /// Strictly deduplicates by ActionGuid so coexisting with CrucibleUnlock never inserts duplicates.
    /// </summary>
    internal static class MoveInjectionRuntime
    {
        private static readonly HashSet<IntPtr> AppliedAssets = new();
        private static BossRematchConfig _config;
        private static bool _enabled;
        private static int _errors;

        internal static int LastInjectedBossMoves { get; private set; }
        internal static int LastInjectedEnemyGrabs { get; private set; }

        internal static void Install(HarmonyLib.Harmony owner, BossRematchConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _errors = 0;
            AppliedAssets.Clear();

            BossRematchLog.Patch(
                owner,
                typeof(InitializeContentSystem),
                "OnInit",
                new[] { typeof(Frame) },
                typeof(MoveInjectionRuntime),
                prefix: nameof(BeforeContentInit),
                expectedReturnType: typeof(void));

            _enabled = true;
            BossRematchLog.Write("[moves] installed InitializeContentSystem.OnInit prefix (Module B moves=" +
                BossRematchPolicy.DeletedBossMoves.Length + "; Module C grabs=" + BossRematchPolicy.EnemyGrabs.Length + ")");
        }

        private static void BeforeContentInit(Frame __0)
        {
            if (!_enabled || __0 == null || _config == null) return;
            try
            {
                var rm = __0.Context?.ResourceManager;
                var serializer = __0.Context?.AssetSerializer;
                if (rm == null || serializer == null) return;

                var preflight = new MovePreflight(__0);
                int bossMovesAdded = ApplyDeletedBossMoves(__0, serializer, preflight);
                int grabsAdded = _config.EnableEnemyGrabs.Value ? ApplyEnemyGrabs(__0, serializer, preflight) : 0;
                LastInjectedBossMoves += bossMovesAdded;
                LastInjectedEnemyGrabs += grabsAdded;
                BossRematchLog.Write($"moves APPLIED bossMoves={bossMovesAdded} skipped={preflight.Skipped} enemyGrabs={grabsAdded}");
            }
            catch (Exception error)
            {
                if (++_errors <= 3)
                    BossRematchLog.Write("[moves] ERROR " + error.GetType().Name + ": " + error.Message);
                if (_errors >= 3)
                {
                    _enabled = false;
                    BossRematchLog.Write("[moves] disabled after 3 errors; restart required");
                }
            }
        }

        private static int ApplyDeletedBossMoves(Frame frame, IAssetSerializer serializer, MovePreflight preflight)
        {
            var rm = frame.Context.ResourceManager;
            // Group enabled move specs by target AiControllerData GUID so each controller is cloned at most once.
            var byController = new Dictionary<long, List<DeletedBossMoveSpec>>();
            foreach (var move in BossRematchPolicy.DeletedBossMoves)
            {
                if (!_config.IsMoveGroupEnabled(move.Group)) continue;
                if (BossRematchPolicy.IsRejectedMove(move.ActionGuid)) continue;

                foreach (long controllerGuid in move.TargetControllerGuids)
                {
                    if (!byController.TryGetValue(controllerGuid, out var list))
                    {
                        list = new List<DeletedBossMoveSpec>();
                        byController[controllerGuid] = list;
                    }
                    list.Add(move);
                }
            }

            int totalAdded = 0;
            foreach (var kv in byController)
            {
                var controller = rm.GetAsset(new AssetGuid { Value = kv.Key })?.TryCast<AiControllerData>();
                if (controller == null || !AppliedAssets.Add(controller.Pointer)) continue;

                var groups = controller.ActionList?.ActionGroups;
                if (groups == null || groups.Length == 0) continue;

                // Clone once per move needed (or reuse pool from a scratch clone of this controller).
                var scratchPool = BuildScratchPool(serializer, controller, kv.Value.Count * 3);
                var usedScratch = new HashSet<IntPtr>();

                foreach (var move in kv.Value)
                {
                    foreach (int groupIndex in move.TargetGroupIndices)
                    {
                        if (groupIndex < 0 || groupIndex >= groups.Length) continue;
                        var existing = groups[groupIndex].Actions;
                        if (existing == null) continue;
                        if (ContainsAction(existing, move.ActionGuid)) continue;

                        bool wantsCombo = move.ComboFollowUpActionGuid > 0L;
                        if (!preflight.Allow(kv.Key, move.ActionGuid) ||
                            (wantsCombo && !preflight.Allow(kv.Key, move.ComboFollowUpActionGuid))) continue;
                        ActionSelection template = TakeTemplate(scratchPool, usedScratch, wantsCombo ? 1 : 0);
                        if (template == null && wantsCombo)
                            template = TakeTemplate(scratchPool, usedScratch, 0);
                        if (template == null) continue;

                        bool wiredCombo = ConfigureActionSelection(
                            template,
                            move.DebugName,
                            move.ActionGuid,
                            move.MinDistanceRaw,
                            move.MaxDistanceRaw,
                            move.MaxAngleDegRaw,
                            move.CooldownRaw,
                            move.WeightRaw,
                            move.ComboFollowUpActionGuid);

                        var additions = new List<ActionSelection> { template };

                        // If controller template had no ComboParams slot for ChickenBat follow-up, inject follow-up as sibling move.
                        if (wantsCombo && !wiredCombo && !ContainsAction(existing, move.ComboFollowUpActionGuid))
                        {
                            var followTemplate = TakeTemplate(scratchPool, usedScratch, 0);
                            if (followTemplate != null)
                            {
                                ConfigureActionSelection(
                                    followTemplate,
                                    move.DebugName + " FollowUp",
                                    move.ComboFollowUpActionGuid,
                                    move.MinDistanceRaw,
                                    move.MaxDistanceRaw,
                                    move.MaxAngleDegRaw,
                                    move.CooldownRaw,
                                    move.WeightRaw,
                                    0L);
                                additions.Add(followTemplate);
                            }
                        }

                        SetGroupActions(groups, groupIndex, AppendActions(existing, additions.ToArray()));
                        totalAdded += additions.Count;
                    }
                }
            }

            return totalAdded;
        }

        private static int ApplyEnemyGrabs(Frame frame, IAssetSerializer serializer, MovePreflight preflight)
        {
            var rm = frame.Context.ResourceManager;
            int totalAdded = 0;
            foreach (var grab in BossRematchPolicy.EnemyGrabs)
            {
                if (grab.HostKind == HostAssetKind.AiController)
                {
                    var controller = rm.GetAsset(new AssetGuid { Value = grab.HostAssetGuid })?.TryCast<AiControllerData>();
                    if (controller == null || !AppliedAssets.Add(controller.Pointer)) continue;

                    var groups = controller.ActionList?.ActionGroups;
                    if (groups == null || grab.TargetGroupIndex < 0 || grab.TargetGroupIndex >= groups.Length) continue;
                    var existing = groups[grab.TargetGroupIndex].Actions;
                    if (existing == null || ContainsAction(existing, grab.PairedActionGuid)) continue;

                    if (!preflight.Allow(grab.HostAssetGuid, grab.PairedActionGuid)) continue;
                    var scratchPool = BuildScratchPool(serializer, controller, 1);
                    var used = new HashSet<IntPtr>();
                    var template = TakeTemplate(scratchPool, used, 0);
                    if (template == null) continue;

                    ConfigureActionSelection(
                        template,
                        grab.DebugName,
                        grab.PairedActionGuid,
                        grab.MinDistanceRaw,
                        grab.MaxDistanceRaw,
                        grab.MaxAngleDegRaw,
                        grab.CooldownRaw,
                        grab.WeightRaw,
                        0L);

                    SetGroupActions(groups, grab.TargetGroupIndex, AppendActions(existing, template));
                    totalAdded++;
                }
                else if (grab.HostKind == HostAssetKind.EnemyWeapon)
                {
                    var weapon = rm.GetAsset(new AssetGuid { Value = grab.HostAssetGuid })?.TryCast<EnemyWeaponData>();
                    if (weapon == null || !AppliedAssets.Add(weapon.Pointer)) continue;

                    var groups = weapon.ActionList?.ActionGroups;
                    if (groups == null || grab.TargetGroupIndex < 0 || grab.TargetGroupIndex >= groups.Length) continue;
                    var existing = groups[grab.TargetGroupIndex].Actions;
                    if (existing == null || ContainsAction(existing, grab.PairedActionGuid)) continue;

                    if (!preflight.Allow(grab.HostAssetGuid, grab.PairedActionGuid, weapon)) continue;
                    var scratchPool = BuildWeaponScratchPool(serializer, weapon, 1);
                    var used = new HashSet<IntPtr>();
                    var template = TakeTemplate(scratchPool, used, 0);
                    if (template == null) continue;

                    ConfigureActionSelection(
                        template,
                        grab.DebugName,
                        grab.PairedActionGuid,
                        grab.MinDistanceRaw,
                        grab.MaxDistanceRaw,
                        grab.MaxAngleDegRaw,
                        grab.CooldownRaw,
                        grab.WeightRaw,
                        0L);

                    SetGroupActions(groups, grab.TargetGroupIndex, AppendActions(existing, template));
                    totalAdded++;
                }
            }

            return totalAdded;
        }

        private static List<ActionSelection> BuildScratchPool(IAssetSerializer serializer, AiControllerData source, int minNeeded)
        {
            var pool = new List<ActionSelection>();
            var bytes = IAssetSerializerExtensions.AssetToByteArray(serializer, source);
            int clonesNeeded = 0;
            while (pool.Count < Math.Max(1, minNeeded) && clonesNeeded < 6)
            {
                clonesNeeded++;
                var clones = IAssetSerializerExtensions.AssetsFromByteArray(serializer, bytes);
                var copy = clones != null && clones.Length == 1 ? clones[0]?.TryCast<AiControllerData>() : null;
                if (copy == null || copy.Pointer == source.Pointer)
                    throw new InvalidOperationException("AiControllerData scratch clone failed: " + source.Guid.Value);
                CollectActions(copy.ActionList?.ActionGroups, pool);
                if (pool.Count == 0) break;
            }
            return pool;
        }

        private static List<ActionSelection> BuildWeaponScratchPool(IAssetSerializer serializer, EnemyWeaponData source, int minNeeded)
        {
            var pool = new List<ActionSelection>();
            var bytes = IAssetSerializerExtensions.AssetToByteArray(serializer, source);
            int clonesNeeded = 0;
            while (pool.Count < Math.Max(1, minNeeded) && clonesNeeded < 4)
            {
                clonesNeeded++;
                var clones = IAssetSerializerExtensions.AssetsFromByteArray(serializer, bytes);
                var copy = clones != null && clones.Length == 1 ? clones[0]?.TryCast<EnemyWeaponData>() : null;
                if (copy == null || copy.Pointer == source.Pointer)
                    throw new InvalidOperationException("EnemyWeaponData scratch clone failed: " + source.Guid.Value);
                CollectActions(copy.ActionList?.ActionGroups, pool);
                if (pool.Count == 0) break;
            }
            return pool;
        }

        private static void CollectActions(Il2CppReferenceArray<ActionSelectionGroup> groups, List<ActionSelection> dst)
        {
            if (groups == null) return;
            for (int g = 0; g < groups.Length; g++)
            {
                var actions = groups[g].Actions;
                if (actions == null) continue;
                for (int i = 0; i < actions.Length; i++)
                    if (actions[i] != null) dst.Add(actions[i]);
            }
        }

        private static ActionSelection TakeTemplate(List<ActionSelection> pool, HashSet<IntPtr> used, int minCombos)
        {
            for (int i = 0; i < pool.Count; i++)
            {
                var cand = pool[i];
                if (cand == null || used.Contains(cand.Pointer)) continue;
                int combos = cand.ComboParams?.Length ?? 0;
                if (combos >= minCombos)
                {
                    used.Add(cand.Pointer);
                    return cand;
                }
            }
            return null;
        }

        private static bool ConfigureActionSelection(
            ActionSelection template,
            string name,
            long actionGuid,
            long minDistanceRaw,
            long maxDistanceRaw,
            long maxAngleDegRaw,
            long cooldownRaw,
            long weightRaw,
            long comboFollowUpGuid)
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
            if (sp != null)
            {
                sp.SelectionChance = FP.FromRaw(BossRematchPolicy.FpOne);
                sp.BaseWeight = FP.FromRaw(weightRaw);
                sp.Additives = new Il2CppStructArray<WeightData>(0);
                sp.Multipliers = new Il2CppStructArray<WeightData>(0);

                var distCond = minDistanceRaw > 0L
                    ? Cond(BossRematchPolicy.CondDistance, BossRematchPolicy.CmpInRange, minDistanceRaw, maxDistanceRaw)
                    : Cond(BossRematchPolicy.CondDistance, BossRematchPolicy.CmpLessOrEqual, 0L, maxDistanceRaw);

                sp.Conditions = MakeConditions(
                    Cond(BossRematchPolicy.CondAngle, 0, maxAngleDegRaw, 0L),
                    distCond);

                if (sp.Cooldown != null)
                {
                    sp.Cooldown.Flags = CooldownFlags.None;
                    sp.Cooldown.ReceiveChannels = CooldownChannel.None;
                    sp.Cooldown.CooldownEvents = new Il2CppStructArray<CooldownEventData>(0);
                    sp.Cooldown.BaseCooldown = new VariableCooldown
                    {
                        BaseValue = FP.FromRaw(cooldownRaw),
                        VariationFrac = FP.FromRaw(13107L), // 0.2
                    };
                }
            }

            if (comboFollowUpGuid > 0L && template.ComboParams != null && template.ComboParams.Length > 0 && template.ComboParams[0] != null)
            {
                var follow = template.ComboParams[0];
                follow.Action = new AssetRefCommonActionData { Id = new AssetGuid { Value = comboFollowUpGuid } };
                follow.Probability = FP.FromRaw(BossRematchPolicy.FpOne);
                follow.IgnoreTarget = false;
                follow.Skippable = false;
                follow.Timeout = default;
                follow.Conditions = MakeConditions(
                    Cond(BossRematchPolicy.CondDistance, BossRematchPolicy.CmpLessOrEqual, 0L, maxDistanceRaw));
                template.ComboParams = BuildComboArray(follow);
                return true;
            }

            template.ComboParams = new Il2CppReferenceArray<ComboParams>(0);
            return false;
        }

        private static bool ContainsAction(Il2CppReferenceArray<ActionSelection> actions, long guid)
        {
            for (int i = 0; i < actions.Length; i++)
                if (actions[i] != null && actions[i].Data.Id.Value == guid)
                    return true;
            return false;
        }

        private static ConditionData Cond(int param, int packedBits, long fp0Raw, long fp1Raw) => new ConditionData
        {
            Parameter = (ConditionType)param,
            Flags = 0,
            PackedBits = packedBits,
            Fp0 = FP.FromRaw(fp0Raw),
            Fp1 = FP.FromRaw(fp1Raw),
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

        private static Il2CppReferenceArray<ActionSelection> AppendActions(
            Il2CppReferenceArray<ActionSelection> existing,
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

        private static void SetGroupActions(
            Il2CppReferenceArray<ActionSelectionGroup> groups,
            int index,
            Il2CppReferenceArray<ActionSelection> actions)
        {
            var groupClass = Il2CppClassPointerStore<ActionSelectionGroup>.NativeClassPtr;
            uint alignment = 0;
            var valueSize = IL2CPP.il2cpp_class_value_size(groupClass, ref alignment);
            var arrayClass = IL2CPP.il2cpp_object_get_class(groups.Pointer);
            var elementSize = IL2CPP.il2cpp_array_element_size(arrayClass);
            var field = IL2CPP.il2cpp_class_get_field_from_name(groupClass, "Actions");
            if (field == IntPtr.Zero || valueSize <= 0 || valueSize != elementSize ||
                !IL2CPP.il2cpp_class_is_valuetype(groupClass))
                throw new InvalidOperationException("ActionSelectionGroup array ABI is incompatible.");
            var offset = checked((int)IL2CPP.il2cpp_field_get_offset(field)) - 2 * IntPtr.Size;
            if (offset < 0 || offset + IntPtr.Size > elementSize || index < 0 || index >= groups.Length)
                throw new InvalidOperationException("ActionSelectionGroup Actions field offset is invalid.");
            var target = IntPtr.Add(groups.Pointer, checked(4 * IntPtr.Size + index * elementSize + offset));
            IL2CPP.il2cpp_gc_wbarrier_set_field(groups.Pointer, target, actions.Pointer);
        }
    }
}
