using System;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2CppMoon.Forsaken;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Generic Fourth Trial opening-boss upgrades for custom/cross-plugin encounters
    // (excludes Keepers council which is handled by KeepersBossConfigRepair):
    // - Per-member stat scaling (MaxHealth, Damage, PoiseDamage, PoiseDefense, BuildupThreshold)
    // - Boss identity (IsBoss, finisher immunity, backstab stagger, overhead bar suppression)
    // - BossStatsView HUD strategy (CustomSingleBar, CustomMultiBar, SuppressToNoBoss, Native) & localized name
    internal static class FourthTrialCustomBossRepair
    {
        private const string OwnerId = "NRFW.CrucibleUnlock.FourthTrialCustomBoss";
        private const int MaxErrors = 3;
        private const int MaxLogs = 40;

        private const int StatMaxHealth = 0;
        private const int StatDamage = 11;
        private const int StatPoiseDamage = 12;
        private const int StatBuildupThresholdCoefficient = 50;
        private const int StatPoiseDefense = 55;

        private static PatchOwner _harmony;
        private static volatile bool _enabled;
        private static int _simErrors;
        private static int _viewErrors;
        private static int _hudLogs;
        private static int _statLogs;
        private static ulong _lastLoggedHpEntity;

        internal static void Install()
        {
            if (_harmony != null) throw new InvalidOperationException("FourthTrialCustomBossRepair hooks are already installed.");

            Prepare(nameof(HandleAdjustStats));
            Prepare(nameof(HandleIsBoss));
            Prepare(nameof(HandleCharacterAllowsFinisher));
            Prepare(nameof(HandleRequiresStaggerForBackstab));
            Prepare(nameof(HandleOverheadHealth));
            Prepare(nameof(HandleValidBosses));
            Prepare(nameof(HandleFirstValidBoss));
            Prepare(nameof(HandleViewHud));
            Prepare(nameof(TryGetActiveCustomSpec));
            Prepare(nameof(TryMatchActiveMember));

            var owner = new PatchOwner(OwnerId);
            try
            {
                TrialRepairLog.Patch(owner, typeof(StatsComponent), "GetStat",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(StatType), typeof(StatModification) },
                    typeof(FourthTrialCustomBossRepair), postfix: nameof(AfterGetStat), returnType: typeof(FP));
                TrialRepairLog.Patch(owner, typeof(NpcAPI), "IsBoss",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(FourthTrialCustomBossRepair), postfix: nameof(AfterIsBoss), returnType: typeof(bool));
                TrialRepairLog.Patch(owner, typeof(FinisherPairedActionData), "CharacterAllowsFinisher",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(FourthTrialCustomBossRepair), postfix: nameof(AfterCharacterAllowsFinisher), returnType: typeof(bool));
                TrialRepairLog.Patch(owner, typeof(FinisherPairedActionData), "RequiresStaggerForBackstab",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(FourthTrialCustomBossRepair), postfix: nameof(AfterRequiresStaggerForBackstab), returnType: typeof(bool));
                foreach (var type in new[] { typeof(NpcEntityData), typeof(GenericNpcEntityData) })
                    TrialRepairLog.Patch(owner, type, "ShouldShowHealthBar",
                        new[] { typeof(Frame), typeof(EntityRef) },
                        typeof(FourthTrialCustomBossRepair), postfix: nameof(AfterOverheadHealth), returnType: typeof(bool));
                TrialRepairLog.Patch(owner, typeof(BossBattleAPI), "GetValidBossesInZone",
                    new[] { typeof(Frame), typeof(int), typeof(Il2CppSystem.Collections.Generic.List<EntityRef>) },
                    typeof(FourthTrialCustomBossRepair), postfix: nameof(AfterGetValidBossesInZone));
                TrialRepairLog.Patch(owner, typeof(BossBattleAPI), "GetFirstValidBossInZone",
                    new[] { typeof(Frame), typeof(int) },
                    typeof(FourthTrialCustomBossRepair), postfix: nameof(AfterGetFirstValidBossInZone), returnType: typeof(EntityRef));
                TrialRepairLog.Patch(owner, typeof(BossStatsView), "UpdateHud",
                    new[] { typeof(Frame), typeof(float), typeof(EntityRef) },
                    typeof(FourthTrialCustomBossRepair), postfix: nameof(AfterUpdateHud));

                _harmony = owner;
                _simErrors = 0;
                _viewErrors = 0;
                _hudLogs = 0;
                _statLogs = 0;
                _lastLoggedHpEntity = 0;
                _enabled = true;
                TrialRepairLog.Write("[fourth-custom-boss] installed scoped custom boss stats, identity, and HUD hooks");
            }
            catch
            {
                _enabled = false;
                owner.UnpatchSelf();
                throw;
            }
        }

        private static void Prepare(string name)
        {
            var method = typeof(FourthTrialCustomBossRepair).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
            if (method == null) throw new InvalidOperationException("FourthTrialCustomBossRepair helper missing: " + name);
            RuntimeHelpers.PrepareMethod(method.MethodHandle);
        }

        internal static void ResetGame()
        {
            Volatile.Write(ref _hudLogs, 0);
            Volatile.Write(ref _statLogs, 0);
            _lastLoggedHpEntity = 0;
        }

        internal static void StopWithoutNativeReads() => _enabled = false;

        private static bool ViewBudgetExhausted => Volatile.Read(ref _viewErrors) >= MaxErrors;
        private static bool SimBudgetExhausted => Volatile.Read(ref _simErrors) >= MaxErrors;

        private static bool TryGetActiveCustomSpec(Frame frame, out BossRoomEncounterSpec spec)
        {
            spec = null;
            if (!_enabled || frame == null || !BossRoomEncounterRuntime.RouteActive || FourthKeepersRuntime.RouteActive)
                return false;
            var specs = BossRoomEncounterRuntime.ActiveSpecs;
            if (specs == null || specs.Length == 0) return false;
            spec = specs[0];
            if (spec == null || spec.HudMode == BossRoomHudMode.KeepersDynamicMultiBar) return false;
            if (!InfiniteDungeonAPI.IsCrucibleRunInProgress(frame)) return false;
            return InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value == spec.SourcePlaylistGuid;
        }

        private static bool TryMatchActiveMember(Frame frame, EntityRef entity, out BossRoomEncounterSpec spec, out BossRoomMemberPlacement member)
        {
            spec = null;
            member = null;
            if (!_enabled || frame == null || entity.Raw == 0 || !BossRoomEncounterRuntime.RouteActive || FourthKeepersRuntime.RouteActive)
                return false;
            if (!BossRoomEncounterRuntime.TryLookupSpawnedMember(entity.Raw, out spec, out member, out _))
                return false;
            if (spec == null || spec.HudMode == BossRoomHudMode.KeepersDynamicMultiBar) return false;
            return InfiniteDungeonAPI.IsCrucibleRunInProgress(frame) &&
                   InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value == spec.SourcePlaylistGuid;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetStat(Frame __0, EntityRef __1, StatType __2, ref FP __result) =>
            HandleAdjustStats(__0, __1, __2, ref __result);

        private static void HandleAdjustStats(Frame frame, EntityRef entity, StatType statType, ref FP result)
        {
            if (!_enabled || SimBudgetExhausted || frame == null || entity.Raw == 0) return;
            if (!BossRoomEncounterRuntime.RouteActive || FourthKeepersRuntime.RouteActive) return;
            try
            {
                int stat = (int)statType;
                if (stat != StatMaxHealth && stat != StatDamage && stat != StatPoiseDamage &&
                    stat != StatBuildupThresholdCoefficient && stat != StatPoiseDefense)
                    return;

                if (!TryMatchActiveMember(frame, entity, out _, out var member) || !member.HasStatOverrides)
                    return;

                long original = result.RawValue;
                long scaled = BossRoomEncounterPolicy.ScaleCustomStatRaw(member, stat, original);
                if (scaled == original) return;
                result.RawValue = scaled;

                if (stat == StatMaxHealth && frame.IsVerified && _lastLoggedHpEntity != entity.Raw &&
                    Volatile.Read(ref _statLogs) < MaxLogs && Interlocked.Increment(ref _statLogs) <= MaxLogs)
                {
                    _lastLoggedHpEntity = entity.Raw;
                    TrialRepairLog.Write("[fourth-custom-boss] STATS_APPLIED entity=" + entity.Raw +
                        "; hpOriginalRaw=" + original + "; hpScaledRaw=" + scaled);
                }
            }
            catch (Exception e) { SimError("stats", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterIsBoss(Frame __0, EntityRef __1, ref bool __result) =>
            HandleIsBoss(__0, __1, ref __result);

        private static void HandleIsBoss(Frame frame, EntityRef entity, ref bool result)
        {
            if (!_enabled || result || SimBudgetExhausted || frame == null) return;
            if (!BossRoomEncounterRuntime.RouteActive || FourthKeepersRuntime.RouteActive) return;
            try
            {
                if (TryMatchActiveMember(frame, entity, out var spec, out _) && spec.ForceIsBoss)
                    result = true;
            }
            catch (Exception e) { SimError("is-boss", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterCharacterAllowsFinisher(Frame __0, EntityRef __1, ref bool __result) =>
            HandleCharacterAllowsFinisher(__0, __1, ref __result);

        private static void HandleCharacterAllowsFinisher(Frame frame, EntityRef entity, ref bool result)
        {
            if (!_enabled || !result || SimBudgetExhausted || frame == null) return;
            if (!BossRoomEncounterRuntime.RouteActive || FourthKeepersRuntime.RouteActive) return;
            try
            {
                if (TryMatchActiveMember(frame, entity, out var spec, out _) && spec.ForceIsBoss)
                    result = false;
            }
            catch (Exception e) { SimError("finisher", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterRequiresStaggerForBackstab(Frame __0, EntityRef __1, ref bool __result) =>
            HandleRequiresStaggerForBackstab(__0, __1, ref __result);

        private static void HandleRequiresStaggerForBackstab(Frame frame, EntityRef entity, ref bool result)
        {
            if (!_enabled || result || SimBudgetExhausted || frame == null) return;
            if (!BossRoomEncounterRuntime.RouteActive || FourthKeepersRuntime.RouteActive) return;
            try
            {
                if (TryMatchActiveMember(frame, entity, out var spec, out _) && spec.ForceIsBoss)
                    result = true;
            }
            catch (Exception e) { SimError("backstab-stagger", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterOverheadHealth(Frame __0, EntityRef __1, ref bool __result) =>
            HandleOverheadHealth(__0, __1, ref __result);

        private static void HandleOverheadHealth(Frame frame, EntityRef entity, ref bool result)
        {
            if (!_enabled || !result || ViewBudgetExhausted || frame == null) return;
            if (!BossRoomEncounterRuntime.RouteActive || FourthKeepersRuntime.RouteActive) return;
            try
            {
                if (TryMatchActiveMember(frame, entity, out var spec, out _) &&
                    spec.ForceIsBoss && spec.HudMode != BossRoomHudMode.Native)
                    result = false;
            }
            catch (Exception e) { ViewError("overhead-health", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetValidBossesInZone(Frame __0, int __1, Il2CppSystem.Collections.Generic.List<EntityRef> __2) =>
            HandleValidBosses(__0, __1, __2);

        private static void HandleValidBosses(Frame frame, int zone, Il2CppSystem.Collections.Generic.List<EntityRef> validBosses)
        {
            if (!_enabled || SimBudgetExhausted || frame == null || validBosses == null) return;
            if (!TryGetActiveCustomSpec(frame, out var spec) || zone != spec.DonorZoneGuid) return;
            if (spec.HudMode != BossRoomHudMode.CustomSingleBar && spec.HudMode != BossRoomHudMode.CustomMultiBar) return;
            try
            {
                if (!BossBattleAPI.TryGetBossBattle(frame, zone, out var director) || director == null ||
                    (int)director.GetBattleState(frame) != BossRoomEncounterPolicy.BossBattleStatePending)
                    return;

                if (!BossRoomEncounterRuntime.CollectLivingPresentMembers(frame, out var a0, out var a1, out var a2, out var a3, out int count))
                    return;

                validBosses.Clear();
                if (spec.HudMode == BossRoomHudMode.CustomSingleBar)
                {
                    if (count >= 1) validBosses.Add(a0);
                    return;
                }

                if (count >= 1) validBosses.Add(a0);
                if (count >= 2) validBosses.Add(a1);
                if (count >= 3) validBosses.Add(a2);
                if (count >= 4) validBosses.Add(a3);
            }
            catch (Exception e) { SimError("valid-bosses", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetFirstValidBossInZone(Frame __0, int __1, ref EntityRef __result) =>
            HandleFirstValidBoss(__0, __1, ref __result);

        private static void HandleFirstValidBoss(Frame frame, int zone, ref EntityRef result)
        {
            if (!_enabled || SimBudgetExhausted || frame == null) return;
            if (!TryGetActiveCustomSpec(frame, out var spec) || zone != spec.DonorZoneGuid) return;
            if (spec.HudMode != BossRoomHudMode.CustomSingleBar && spec.HudMode != BossRoomHudMode.CustomMultiBar) return;
            try
            {
                if (!BossBattleAPI.TryGetBossBattle(frame, zone, out var director) || director == null ||
                    (int)director.GetBattleState(frame) != BossRoomEncounterPolicy.BossBattleStatePending)
                    return;
                if (BossRoomEncounterRuntime.CollectLivingPresentMembers(frame, out var a0, out _, out _, out _, out int count) &&
                    count >= 1)
                {
                    result = a0;
                }
            }
            catch (Exception e) { SimError("first-valid-boss", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterUpdateHud(BossStatsView __instance, Frame __0) =>
            HandleViewHud(__instance, __0);

        private static void HandleViewHud(BossStatsView view, Frame frame)
        {
            if (!_enabled || ViewBudgetExhausted || view == null || frame == null) return;
            if (!TryGetActiveCustomSpec(frame, out var spec)) return;
            try
            {
                var strategy = view.m_currentViewStrategy;
                if (strategy == null || strategy.BossBattleZoneId != spec.DonorZoneGuid) return;

                if (spec.HudMode == BossRoomHudMode.SuppressToNoBoss)
                {
                    if (strategy.TryCast<NoBossHealthBarStrategy>() == null)
                    {
                        var nb = new NoBossHealthBarStrategy();
                        view.ReleaseViewStrategy();
                        view.m_currentViewStrategy = nb;
                        nb.Initialize(view, spec.DonorZoneGuid, default);
                        LogHud("[fourth-custom-boss] HUD_STRATEGY -> NoBossHealthBarStrategy; id=" + spec.Id);
                    }
                    return;
                }

                if (spec.HudMode == BossRoomHudMode.CustomSingleBar)
                {
                    if (strategy.TryCast<SingleBossHealthBarStrategy>() == null)
                    {
                        var single = new SingleBossHealthBarStrategy();
                        var coordinator = strategy.AiCoordinatorRef;
                        view.ReleaseViewStrategy();
                        view.m_currentViewStrategy = single;
                        single.Initialize(view, spec.DonorZoneGuid, coordinator);
                        LogHud("[fourth-custom-boss] HUD_STRATEGY -> SingleBossHealthBarStrategy; id=" + spec.Id);
                    }
                }
                else if (spec.HudMode == BossRoomHudMode.CustomMultiBar)
                {
                    if (strategy.TryCast<MultipleHealthBarsForMultipleBossesStrategy>() == null)
                    {
                        var multi = new MultipleHealthBarsForMultipleBossesStrategy
                        {
                            CountAliveOnly = true,
                            IgnoreDisabled = false
                        };
                        view.ReleaseViewStrategy();
                        view.m_currentViewStrategy = multi;
                        multi.Initialize(view, spec.DonorZoneGuid, default);
                        LogHud("[fourth-custom-boss] HUD_STRATEGY -> MultipleHealthBarsForMultipleBossesStrategy; id=" + spec.Id);
                    }
                }

                var groups = view.ViewElementGroups;
                if (groups == null || groups.Count == 0) return;
                if (!BossRoomEncounterRuntime.CollectLivingPresentMembers(frame, out var a0, out var a1, out var a2, out var a3, out int activeCount))
                    return;

                string cultureName = CultureInfo.CurrentUICulture?.Name;
                int limit = spec.HudMode == BossRoomHudMode.CustomMultiBar
                    ? (activeCount < groups.Count ? activeCount : groups.Count)
                    : (activeCount > 0 ? 1 : 0);

                for (int i = 0; i < limit; ++i)
                {
                    EntityRef entity = i == 0 ? a0 : (i == 1 ? a1 : (i == 2 ? a2 : a3));
                    var group = groups[i];
                    if (group == null) continue;
                    if (spec.HudMode == BossRoomHudMode.CustomMultiBar)
                    {
                        var go = group.gameObject;
                        if (go != null && !go.activeSelf) go.SetActive(true);
                    }
                    if (!BossRoomEncounterRuntime.TryLookupSpawnedMember(entity.Raw, out _, out var member, out _)) continue;
                    var label = group.BossName;
                    if (label == null) continue;
                    string original = label.text;
                    string resolved = BossRoomEncounterPolicy.ResolveMemberDisplayName(member, original, cultureName);
                    if (!string.IsNullOrEmpty(resolved) && !string.Equals(original, resolved, StringComparison.Ordinal))
                        label.text = resolved;
                }
            }
            catch (Exception e) { ViewError("view-hud", e); }
        }

        private static void LogHud(string message)
        {
            if (Volatile.Read(ref _hudLogs) < MaxLogs && Interlocked.Increment(ref _hudLogs) <= MaxLogs)
                TrialRepairLog.Write(message);
        }

        private static void SimError(string stage, Exception error)
        {
            int count = Interlocked.Increment(ref _simErrors);
            if (count <= MaxErrors)
                TrialRepairLog.Write("[fourth-custom-boss] ERROR " + stage + ": " + error.GetType().Name + ": " + error.Message);
        }

        private static void ViewError(string stage, Exception error)
        {
            int count = Interlocked.Increment(ref _viewErrors);
            if (count <= MaxErrors)
                TrialRepairLog.Write("[fourth-custom-boss] VIEW ERROR " + stage + ": " + error.GetType().Name + ": " + error.Message);
        }
    }
}
