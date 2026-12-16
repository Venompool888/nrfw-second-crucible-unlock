using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;

namespace BossRematch
{
    internal static partial class MoveInjectionRuntime
    {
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
