using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;

namespace EnemyMoves
{
    /// <summary>
    /// Injects audited deleted Boss moves and 3 zero-ref enemy grabs into AiControllerData / EnemyWeaponData
    /// before InitializeContentSystem.OnInit compiles behavior trees.
    /// Reverts only its own previously injected ActionSelection pointers on every OnInit so transitioning
    /// from offline to online (or disabling toggles) cleanly restores vanilla and CrucibleUnlock state.
    /// </summary>
    internal static class EnemyMovesRuntime
    {
        private sealed class InjectedRecord
        {
            public long AssetGuid { get; }
            public HostAssetKind Kind { get; }
            public int GroupIndex { get; }
            public HashSet<IntPtr> Pointers { get; } = new();

            public InjectedRecord(long assetGuid, HostAssetKind kind, int groupIndex)
            {
                AssetGuid = assetGuid;
                Kind = kind;
                GroupIndex = groupIndex;
            }
        }

        private static readonly Dictionary<(long AssetGuid, HostAssetKind Kind, int GroupIndex), InjectedRecord> InjectedRecords = new();
        private static EnemyMovesConfig _config;
        private static Action<string> _log;
        private static string _version = "unknown";
        private static volatile bool _enabled;
        private static volatile bool _quitting;
        private static int _errors;

        internal static void Install(HarmonyLib.Harmony owner, EnemyMovesConfig config, string version, Action<string> log)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _version = string.IsNullOrEmpty(version) ? "unknown" : version;
            _log = log ?? throw new ArgumentNullException(nameof(log));
            _errors = 0;
            _quitting = false;
            InjectedRecords.Clear();

            var target = typeof(InitializeContentSystem).GetMethod(
                "OnInit",
                BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static,
                null,
                new[] { typeof(Frame) },
                null);
            if (target == null || target.ReturnType != typeof(void))
                throw new MissingMethodException(typeof(InitializeContentSystem).FullName, "OnInit(Frame)");

            var prefix = typeof(EnemyMovesRuntime).GetMethod(nameof(BeforeContentInit), BindingFlags.NonPublic | BindingFlags.Static)
                ?? throw new MissingMethodException(typeof(EnemyMovesRuntime).FullName, nameof(BeforeContentInit));

            owner.Patch(target, prefix: new HarmonyLib.HarmonyMethod(prefix));
            _enabled = true;
            _log("[moves] installed InitializeContentSystem.OnInit prefix (BossMoves=" +
                EnemyMovesPolicy.DeletedBossMoves.Length + "; EnemyGrabs=" + EnemyMovesPolicy.EnemyGrabs.Length + ")");
        }

        internal static void NotifyApplicationQuit() => _quitting = true;

        internal static void UninstallManagedOnly()
        {
            _enabled = false;
            InjectedRecords.Clear();
        }

        private static void BeforeContentInit(Frame __0)
        {
            if (_quitting || !_enabled || __0 == null || _config == null) return;
            try
            {
                var rm = __0.Context?.ResourceManager;
                var serializer = __0.Context?.AssetSerializer;
                if (rm == null || serializer == null) return;

                int reverted = RevertPreviousInjections(rm);
                if (reverted > 0)
                    _log("[moves] REVERTED previously injected actions=" + reverted);

                var coopMode = EnemyMovesPolicy.ParseCoopMode(_config.CoopSync.Value);
                bool? isOffline = TryReadIsOffline(__0, out string offlineSource);
                bool masterEnabled = _config.Enabled.Value;
                bool allowed = masterEnabled && EnemyMovesPolicy.AllowInjection(coopMode, isOffline);

                if (!allowed)
                {
                    _log("[moves] SKIPPED enabled=" + masterEnabled +
                        " offline=" + (isOffline.HasValue ? isOffline.Value.ToString() : "?") + " (" + offlineSource + ")" +
                        " coop=" + EnemyMovesPolicy.CoopModeText(coopMode));
                    return;
                }

                var (bossMovesAdded, bossSkippedExisting) = ApplyDeletedBossMoves(rm, serializer);
                var (grabsAdded, grabsSkippedExisting) = _config.EnableEnemyGrabs.Value
                    ? ApplyEnemyGrabs(rm, serializer)
                    : (0, 0);

                int skippedExisting = bossSkippedExisting + grabsSkippedExisting;
                ulong digest = EnemyMovesPolicy.ComputeConfigDigest(
                    _version,
                    masterEnabled,
                    _config.SnapshotGroups(),
                    _config.EnableEnemyGrabs.Value);

                _log("[moves] APPLIED before behavior-tree compilation: bossMoves=" + bossMovesAdded +
                    "; enemyGrabs=" + grabsAdded +
                    "; skippedExisting=" + skippedExisting +
                    "; offline=" + (isOffline.HasValue ? isOffline.Value.ToString() : "?") + " (" + offlineSource + ")" +
                    "; coop=" + EnemyMovesPolicy.CoopModeText(coopMode) +
                    "; config=" + digest.ToString("X16", CultureInfo.InvariantCulture));
            }
            catch (Exception error)
            {
                int count = ++_errors;
                if (count <= EnemyMovesPolicy.MaxRuntimeErrors)
                    _log("[moves] ERROR " + error.GetType().Name + ": " + error.Message);
                if (count >= EnemyMovesPolicy.MaxRuntimeErrors)
                {
                    _enabled = false;
                    _log("[moves] disabled after " + EnemyMovesPolicy.MaxRuntimeErrors + " errors; restart required");
                }
            }
        }

        private static bool? TryReadIsOffline(Frame frame, out string source)
        {
            source = "none";
            try
            {
                var game = frame.Game;
                if (game != null)
                {
                    source = "game";
                    return game.IsOffline;
                }
                source = "no-game";
            }
            catch (Exception e)
            {
                source = "game-" + e.GetType().Name;
            }
            return null;
        }

        private static int RevertPreviousInjections(IResourceManager rm)
        {
            if (InjectedRecords.Count == 0) return 0;
            int totalRemoved = 0;
            var edits = new List<(Action Apply, Action Undo)>();

            foreach (var record in InjectedRecords.Values)
            {
                if (record.Pointers.Count == 0) continue;
                var groups = ResolveActionGroups(rm, record.AssetGuid, record.Kind);
                if (groups == null || record.GroupIndex < 0 || record.GroupIndex >= groups.Length) continue;
                var existing = groups[record.GroupIndex].Actions;
                if (existing == null || existing.Length == 0) continue;

                int removeCount = 0;
                for (int i = 0; i < existing.Length; i++)
                {
                    if (existing[i] != null && record.Pointers.Contains(existing[i].Pointer))
                        removeCount++;
                }
                if (removeCount == 0) continue;

                var filtered = FilterActionsExcluding(existing, record.Pointers, existing.Length - removeCount);
                int idx = record.GroupIndex;
                var capturedGroups = groups;
                var capturedExisting = existing;
                edits.Add((
                    () => SetGroupActions(capturedGroups, idx, filtered),
                    () => SetGroupActions(capturedGroups, idx, capturedExisting)));
                totalRemoved += removeCount;
            }

            if (edits.Count > 0)
                EnemyMovesPolicy.Commit(edits);

            InjectedRecords.Clear();
            return totalRemoved;
        }

        private static (int Added, int Skipped) ApplyDeletedBossMoves(IResourceManager rm, IAssetSerializer serializer)
        {
            var byController = new Dictionary<long, List<DeletedBossMoveSpec>>();
            foreach (var move in EnemyMovesPolicy.DeletedBossMoves)
            {
                if (!_config.IsMoveGroupEnabled(move.Group)) continue;
                if (EnemyMovesPolicy.IsRejectedMove(move.ActionGuid)) continue;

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
            int totalSkipped = 0;

            foreach (var kv in byController)
            {
                long controllerGuid = kv.Key;
                var controller = rm.GetAsset(new AssetGuid { Value = controllerGuid })?.TryCast<AiControllerData>();
                if (controller == null) continue;

                var groups = controller.ActionList?.ActionGroups;
                if (groups == null || groups.Length == 0) continue;

                int maxNeeded = 0;
                foreach (var move in kv.Value)
                    maxNeeded += move.TargetGroupIndices.Length * (move.ComboFollowUpActionGuid > 0L ? 2 : 1);

                var scratchPool = BuildScratchPool(serializer, controller, maxNeeded);
                var usedScratch = new HashSet<IntPtr>();
                var stagedPerGroup = new Dictionary<int, List<ActionSelection>>();

                foreach (var move in kv.Value)
                {
                    foreach (int groupIndex in move.TargetGroupIndices)
                    {
                        if (groupIndex < 0 || groupIndex >= groups.Length) continue;
                        var existing = groups[groupIndex].Actions;
                        if (existing == null) continue;

                        if (!stagedPerGroup.TryGetValue(groupIndex, out var stagedList))
                        {
                            stagedList = new List<ActionSelection>();
                            stagedPerGroup[groupIndex] = stagedList;
                        }

                        if (ContainsAction(existing, move.ActionGuid) || ContainsAction(stagedList, move.ActionGuid))
                        {
                            totalSkipped++;
                            continue;
                        }

                        bool wantsCombo = move.ComboFollowUpActionGuid > 0L;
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

                        stagedList.Add(template);

                        if (wantsCombo && !wiredCombo &&
                            !ContainsAction(existing, move.ComboFollowUpActionGuid) &&
                            !ContainsAction(stagedList, move.ComboFollowUpActionGuid))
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
                                stagedList.Add(followTemplate);
                            }
                        }
                    }
                }

                if (stagedPerGroup.Count == 0) continue;

                var edits = new List<(Action Apply, Action Undo)>();
                var addedPointers = new List<(int GroupIndex, List<ActionSelection> Additions)>();
                foreach (var groupEntry in stagedPerGroup)
                {
                    if (groupEntry.Value.Count == 0) continue;
                    int idx = groupEntry.Key;
                    var existing = groups[idx].Actions;
                    var additions = groupEntry.Value.ToArray();
                    var merged = AppendActions(existing, additions);
                    edits.Add((
                        () => SetGroupActions(groups, idx, merged),
                        () => SetGroupActions(groups, idx, existing)));
                    addedPointers.Add((idx, groupEntry.Value));
                }

                if (edits.Count == 0) continue;
                EnemyMovesPolicy.Commit(edits);

                foreach (var entry in addedPointers)
                {
                    RecordInjections(controllerGuid, HostAssetKind.AiController, entry.GroupIndex, entry.Additions);
                    totalAdded += entry.Additions.Count;
                }
            }

            return (totalAdded, totalSkipped);
        }

        private static (int Added, int Skipped) ApplyEnemyGrabs(IResourceManager rm, IAssetSerializer serializer)
        {
            int totalAdded = 0;
            int totalSkipped = 0;

            foreach (var grab in EnemyMovesPolicy.EnemyGrabs)
            {
                if (EnemyMovesPolicy.IsRejectedMove(grab.PairedActionGuid)) continue;

                var groups = ResolveActionGroups(rm, grab.HostAssetGuid, grab.HostKind);
                if (groups == null || grab.TargetGroupIndex < 0 || grab.TargetGroupIndex >= groups.Length) continue;

                var existing = groups[grab.TargetGroupIndex].Actions;
                if (existing == null) continue;
                if (ContainsAction(existing, grab.PairedActionGuid))
                {
                    totalSkipped++;
                    continue;
                }

                List<ActionSelection> scratchPool = grab.HostKind == HostAssetKind.AiController
                    ? BuildScratchPool(serializer, rm.GetAsset(new AssetGuid { Value = grab.HostAssetGuid })?.TryCast<AiControllerData>(), 1)
                    : BuildWeaponScratchPool(serializer, rm.GetAsset(new AssetGuid { Value = grab.HostAssetGuid })?.TryCast<EnemyWeaponData>(), 1);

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

                var merged = AppendActions(existing, template);
                int idx = grab.TargetGroupIndex;
                EnemyMovesPolicy.Commit(new (Action Apply, Action Undo)[]
                {
                    (() => SetGroupActions(groups, idx, merged), () => SetGroupActions(groups, idx, existing)),
                });

                RecordInjections(grab.HostAssetGuid, grab.HostKind, idx, new[] { template });
                totalAdded++;
            }

            return (totalAdded, totalSkipped);
        }

        private static Il2CppReferenceArray<ActionSelectionGroup> ResolveActionGroups(
            IResourceManager rm,
            long assetGuid,
            HostAssetKind kind)
        {
            var asset = rm.GetAsset(new AssetGuid { Value = assetGuid });
            if (asset == null) return null;
            return kind == HostAssetKind.AiController
                ? asset.TryCast<AiControllerData>()?.ActionList?.ActionGroups
                : asset.TryCast<EnemyWeaponData>()?.ActionList?.ActionGroups;
        }

        private static void RecordInjections(
            long assetGuid,
            HostAssetKind kind,
            int groupIndex,
            IEnumerable<ActionSelection> additions)
        {
            var key = (assetGuid, kind, groupIndex);
            if (!InjectedRecords.TryGetValue(key, out var record))
            {
                record = new InjectedRecord(assetGuid, kind, groupIndex);
                InjectedRecords[key] = record;
            }
            foreach (var a in additions)
            {
                if (a != null)
                    record.Pointers.Add(a.Pointer);
            }
        }

        private static List<ActionSelection> BuildScratchPool(IAssetSerializer serializer, AiControllerData source, int minNeeded)
        {
            var pool = new List<ActionSelection>();
            if (source == null) return pool;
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
            if (source == null) return pool;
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
                sp.SelectionChance = FP.FromRaw(EnemyMovesPolicy.FpOne);
                sp.BaseWeight = FP.FromRaw(weightRaw);
                sp.Additives = new Il2CppStructArray<WeightData>(0);
                sp.Multipliers = new Il2CppStructArray<WeightData>(0);

                var distCond = minDistanceRaw > 0L
                    ? Cond(EnemyMovesPolicy.CondDistance, EnemyMovesPolicy.CmpInRange, minDistanceRaw, maxDistanceRaw)
                    : Cond(EnemyMovesPolicy.CondDistance, EnemyMovesPolicy.CmpLessOrEqual, 0L, maxDistanceRaw);

                sp.Conditions = MakeConditions(
                    Cond(EnemyMovesPolicy.CondAngle, 0, maxAngleDegRaw, 0L),
                    distCond);

                if (sp.Cooldown != null)
                {
                    sp.Cooldown.Flags = CooldownFlags.None;
                    sp.Cooldown.ReceiveChannels = CooldownChannel.None;
                    sp.Cooldown.CooldownEvents = new Il2CppStructArray<CooldownEventData>(0);
                    sp.Cooldown.BaseCooldown = new VariableCooldown
                    {
                        BaseValue = FP.FromRaw(cooldownRaw),
                        VariationFrac = FP.FromRaw(EnemyMovesPolicy.CooldownVariationRaw),
                    };
                }
            }

            if (comboFollowUpGuid > 0L && template.ComboParams != null && template.ComboParams.Length > 0 && template.ComboParams[0] != null)
            {
                var follow = template.ComboParams[0];
                follow.Action = new AssetRefCommonActionData { Id = new AssetGuid { Value = comboFollowUpGuid } };
                follow.Probability = FP.FromRaw(EnemyMovesPolicy.FpOne);
                follow.IgnoreTarget = false;
                follow.Skippable = false;
                follow.Timeout = default;
                follow.Conditions = MakeConditions(
                    Cond(EnemyMovesPolicy.CondDistance, EnemyMovesPolicy.CmpLessOrEqual, 0L, maxDistanceRaw));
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

        private static bool ContainsAction(List<ActionSelection> actions, long guid)
        {
            for (int i = 0; i < actions.Count; i++)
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

        private static Il2CppReferenceArray<ActionSelection> FilterActionsExcluding(
            Il2CppReferenceArray<ActionSelection> existing,
            HashSet<IntPtr> excludedPointers,
            int keptCount)
        {
            var filtered = new Il2CppReferenceArray<ActionSelection>(keptCount);
            var elementSize = IL2CPP.il2cpp_array_element_size(IL2CPP.il2cpp_object_get_class(filtered.Pointer));
            if (elementSize != IntPtr.Size)
                throw new InvalidOperationException("ActionSelection reference array ABI is incompatible.");

            int dstIdx = 0;
            for (int i = 0; i < existing.Length; i++)
            {
                var item = existing[i];
                if (item != null && excludedPointers.Contains(item.Pointer))
                    continue;
                if (dstIdx >= keptCount)
                    throw new InvalidOperationException("Filtered action count overflow.");
                var target = IntPtr.Add(filtered.Pointer, checked(4 * IntPtr.Size + dstIdx * elementSize));
                IL2CPP.il2cpp_gc_wbarrier_set_field(filtered.Pointer, target, item != null ? item.Pointer : IntPtr.Zero);
                dstIdx++;
            }
            return filtered;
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
