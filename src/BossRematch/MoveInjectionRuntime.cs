using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppQuantum;
using Il2CppQuantum.AiControl;

namespace BossRematch
{
    /// <summary>
    /// Module B & Module C: Injects audited deleted Boss moves (Module B) and 3 zero-ref enemy grabs (Module C)
    /// into AiControllerData / EnemyWeaponData before InitializeContentSystem.OnInit compiles behavior trees.
    /// Strictly deduplicates by ActionGuid so coexisting with CrucibleUnlock never inserts duplicates.
    /// </summary>
    internal static partial class MoveInjectionRuntime
    {
        private sealed record Edit(Il2CppReferenceArray<ActionSelectionGroup> Groups, int Index,
            Il2CppReferenceArray<ActionSelection> Before, ActionSelection[] Added);
        private static readonly List<Edit> Writes = new();

        internal static void ResetSession()
        {
            LastInjectedBossMoves = LastInjectedEnemyGrabs = 0;
            for (int i = Writes.Count - 1; i >= 0; i--)
            {
                var w = Writes[i];
                try
                {
                    var current = w.Groups[w.Index].Actions;
                    if (current != null)
                    {
                        // Another writer replaced the list. Remove only our appended instances.
                        var owned = new HashSet<IntPtr>();
                        foreach (var item in w.Added) owned.Add(item.Pointer);
                        var keep = new List<ActionSelection>();
                        for (int j = 0; j < current.Length; j++)
                            if (!owned.Contains(current[j]?.Pointer ?? IntPtr.Zero)) keep.Add(current[j]);
                        if (keep.Count != current.Length)
                        {
                            bool baseline = keep.Count == w.Before.Length;
                            for (int j = 0; baseline && j < keep.Count; j++) baseline = keep[j]?.Pointer == w.Before[j]?.Pointer;
                            SetGroupActions(w.Groups, w.Index, baseline ? w.Before :
                                AppendActions(new Il2CppReferenceArray<ActionSelection>(0), keep.ToArray()));
                        }
                    }
                    Writes.RemoveAt(i);
                }
                catch (Exception e) { Nrfw.HookFaults.Fail("moves-restore", e, BossRematchLog.Write); }
            }
        }

        private static void Publish(Il2CppReferenceArray<ActionSelectionGroup> groups, int index,
            Il2CppReferenceArray<ActionSelection> before, params ActionSelection[] additions)
        {
            var merged = AppendActions(before, additions);
            SetGroupActions(groups, index, merged);
            Writes.Add(new(groups, index, before, additions));
        }
        private static BossRematchConfig _config;
        private static bool _enabled;

        internal static int LastInjectedBossMoves { get; private set; }
        internal static int LastInjectedEnemyGrabs { get; private set; }

        internal static void Install(HarmonyLib.Harmony owner, BossRematchConfig config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            ResetSession();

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
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            try
            {
                if (!_enabled || Nrfw.HookFaults.Disabled(nameof(BeforeContentInit)) || __0?.Game?.IsOffline != true ||
                    !BossRematchPolicy.IsSinglePlayerAllowed(true, __0.PlayerConnectedCount)) return;
                var cfg = _config.Current;
                var rm = __0.Context?.ResourceManager;
                var serializer = __0.Context?.AssetSerializer;
                if (rm == null || serializer == null) return;

                var preflight = new MovePreflight(__0);
                int bossMovesAdded = ApplyDeletedBossMoves(__0, serializer, preflight, cfg.Groups);
                int grabsAdded = cfg.Grabs ? ApplyEnemyGrabs(__0, serializer, preflight) : 0;
                LastInjectedBossMoves += bossMovesAdded;
                LastInjectedEnemyGrabs += grabsAdded;
                Nrfw.HookFaults.Success(nameof(BeforeContentInit));
                BossRematchLog.Write($"moves APPLIED bossMoves={bossMovesAdded} skipped={preflight.Skipped} enemyGrabs={grabsAdded}");
            }
            catch (Exception error)
            {
                Nrfw.HookFaults.Fail(nameof(BeforeContentInit), error, BossRematchLog.Write);
            }
        }

        private static int ApplyDeletedBossMoves(Frame frame, IAssetSerializer serializer, MovePreflight preflight, int enabledGroups)
        {
            var rm = frame.Context.ResourceManager;
            // Group enabled move specs by target AiControllerData GUID so each controller is cloned at most once.
            var byController = new Dictionary<long, List<DeletedBossMoveSpec>>();
            foreach (var move in BossRematchPolicy.DeletedBossMoves)
            {
                if ((enabledGroups & (1 << (int)move.Group)) == 0) continue;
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
                if (controller == null) continue;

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

                        Publish(groups, groupIndex, existing, additions.ToArray());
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
                    if (controller == null) continue;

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

                    Publish(groups, grab.TargetGroupIndex, existing, template);
                    totalAdded++;
                }
                else if (grab.HostKind == HostAssetKind.EnemyWeapon)
                {
                    var weapon = rm.GetAsset(new AssetGuid { Value = grab.HostAssetGuid })?.TryCast<EnemyWeaponData>();
                    if (weapon == null) continue;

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

                    Publish(groups, grab.TargetGroupIndex, existing, template);
                    totalAdded++;
                }
            }

            return totalAdded;
        }

        private static bool ContainsAction(Il2CppReferenceArray<ActionSelection> actions, long guid)
        {
            for (int i = 0; i < actions.Length; i++)
                if (actions[i] != null && actions[i].Data.Id.Value == guid)
                    return true;
            return false;
        }

    }
}
