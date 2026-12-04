using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using UnityEngine;
using EntityView = Il2CppMoon.Forsaken.EntityView;
using PatchOwner = HarmonyLib.Harmony;

namespace CrucibleUnlock
{
    // Upgrades Fourth Trial Floor 1 Keepers Council members into full Crucible Bosses strictly at runtime
    // (leaving shared Third Trial restored-mob assets untouched), drives the dynamic multi-bar Boss HUD
    // (1 bar in Phase 1, 2 bars in Phase 2) with localized names, and freezes the standby pair's Unity
    // Animators into a motionless statue stance during Phase 1 once their weapons are equipped.
    internal static class KeepersBossConfigRepair
    {
        private const string SimOwnerId = "NRFW.CrucibleUnlock.KeepersBossConfig";
        private const string ViewOwnerId = "NRFW.CrucibleUnlock.KeepersStandbyPose";
        private const int MaxLogs = 40;

        private static PatchOwner _simHarmony;
        private static PatchOwner _viewHarmony;
        private static volatile bool _enabled;
        private static volatile bool _viewHooksEnabled;

        private static int _simErrors;
        private static int _viewErrors;
        private static int _statLogs;
        private static int _hudLogs;
        private static readonly HashSet<ulong> LoggedStatEntities = new HashSet<ulong>();

        // View-thread state only (standby animator freeze/restore). Never read by simulation decisions.
        private static readonly Dictionary<IntPtr, MoonAnimator> FrozenAnimators = new Dictionary<IntPtr, MoonAnimator>();
        private static readonly Dictionary<IntPtr, int> WarmupFrames = new Dictionary<IntPtr, int>();

        internal static void InstallSimulationAndHud()
        {
            if (_simHarmony != null) throw new InvalidOperationException("KeepersBossConfig simulation hooks are already installed.");

            Prepare(typeof(KeepersBossConfigRepair), nameof(HandleAdjustStats));
            Prepare(typeof(KeepersBossConfigRepair), nameof(HandleIsBoss));
            Prepare(typeof(KeepersBossConfigRepair), nameof(HandleCharacterAllowsFinisher));
            Prepare(typeof(KeepersBossConfigRepair), nameof(HandleRequiresStaggerForBackstab));
            Prepare(typeof(KeepersBossConfigRepair), nameof(HandleOverheadHealth));
            Prepare(typeof(KeepersBossConfigRepair), nameof(HandleValidBosses));
            Prepare(typeof(KeepersBossConfigRepair), nameof(HandleViewHud));
            Prepare(typeof(KeepersBossConfigRepair), nameof(TryIdentifyKeepersBoss));
            Prepare(typeof(KeepersBossConfigRepair), nameof(IsKeepersBossEntity));

            var owner = new PatchOwner(SimOwnerId);
            try
            {
                TrialRepairLog.Patch(owner, typeof(StatsComponent), "GetStat",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(StatType), typeof(StatModification) },
                    typeof(KeepersBossConfigRepair), postfix: nameof(AfterGetStat), returnType: typeof(FP));
                TrialRepairLog.Patch(owner, typeof(NpcAPI), "IsBoss",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(KeepersBossConfigRepair), postfix: nameof(AfterIsBoss), returnType: typeof(bool));
                TrialRepairLog.Patch(owner, typeof(FinisherPairedActionData), "CharacterAllowsFinisher",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(KeepersBossConfigRepair), postfix: nameof(AfterCharacterAllowsFinisher), returnType: typeof(bool));
                TrialRepairLog.Patch(owner, typeof(FinisherPairedActionData), "RequiresStaggerForBackstab",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(KeepersBossConfigRepair), postfix: nameof(AfterRequiresStaggerForBackstab), returnType: typeof(bool));
                foreach (var type in new[] { typeof(NpcEntityData), typeof(GenericNpcEntityData) })
                    TrialRepairLog.Patch(owner, type, "ShouldShowHealthBar",
                        new[] { typeof(Frame), typeof(EntityRef) },
                        typeof(KeepersBossConfigRepair), postfix: nameof(AfterOverheadHealth), returnType: typeof(bool));
                TrialRepairLog.Patch(owner, typeof(BossBattleAPI), "GetValidBossesInZone",
                    new[] { typeof(Frame), typeof(int), typeof(Il2CppSystem.Collections.Generic.List<EntityRef>) },
                    typeof(KeepersBossConfigRepair), postfix: nameof(AfterGetValidBossesInZone));
                TrialRepairLog.Patch(owner, typeof(BossStatsView), "UpdateHud",
                    new[] { typeof(Frame), typeof(float), typeof(EntityRef) },
                    typeof(KeepersBossConfigRepair), postfix: nameof(AfterUpdateHud));

                _simHarmony = owner;
                _simErrors = 0;
                _statLogs = 0;
                _hudLogs = 0;
                LoggedStatEntities.Clear();
                _enabled = true;
                TrialRepairLog.Write("[keepers-boss] installed scoped Boss stats, IsBoss, finisher immunity, overhead bar suppression and dynamic multi-bar HUD hooks");
            }
            catch
            {
                _enabled = false;
                owner.UnpatchSelf();
                throw;
            }
        }

        internal static void InstallStandbyViewHooks()
        {
            if (_viewHarmony != null) throw new InvalidOperationException("KeepersBossConfig standby view hooks are already installed.");

            Prepare(typeof(KeepersBossConfigRepair), nameof(HandleCharacterViewUpdate));
            Prepare(typeof(KeepersBossConfigRepair), nameof(RestoreViewAnimator));

            var owner = new PatchOwner(ViewOwnerId);
            try
            {
                TrialRepairLog.Patch(owner, typeof(HumanoidEnemyView), "OnUpdateCharacterView",
                    new[] { typeof(ViewFrame), typeof(Frame), typeof(EntityRef), typeof(float) },
                    typeof(KeepersBossConfigRepair), postfix: nameof(AfterUpdateCharacterView));
                TrialRepairLog.Patch(owner, typeof(HumanoidEnemyView), "OnReturnedToPool", Type.EmptyTypes,
                    typeof(KeepersBossConfigRepair), prefix: nameof(BeforeHumanoidReturned));
                TrialRepairLog.Patch(owner, typeof(CharacterView), "OnUnboundFromEntity", Type.EmptyTypes,
                    typeof(KeepersBossConfigRepair), prefix: nameof(BeforeCharacterUnbound));
                TrialRepairLog.Patch(owner, typeof(EntityView), "OnDestroy", Type.EmptyTypes,
                    typeof(KeepersBossConfigRepair), prefix: nameof(BeforeEntityDestroyed));

                _viewHarmony = owner;
                _viewErrors = 0;
                FrozenAnimators.Clear();
                WarmupFrames.Clear();
                _viewHooksEnabled = true;
                TrialRepairLog.Write("[keepers-boss] installed Phase-1 standby statue Animator freeze/restore view hooks");
            }
            catch
            {
                _viewHooksEnabled = false;
                owner.UnpatchSelf();
                throw;
            }
        }

        private static void Prepare(Type type, string name)
        {
            var method = type.GetMethod(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            if (method == null) throw new InvalidOperationException("KeepersBossConfig helper missing: " + type.Name + "." + name);
            RuntimeHelpers.PrepareMethod(method.MethodHandle);
        }

        internal static void StopWithoutNativeReads()
        {
            _enabled = false;
            _viewHooksEnabled = false;
        }

        internal static void StopStandbyViewHooksWithoutUnityReads()
        {
            _viewHooksEnabled = false;
        }

        internal static bool IsKeepersBossEntity(Frame frame, EntityRef entity) =>
            TryIdentifyKeepersBoss(frame, entity, out _);

        internal static bool TryIdentifyKeepersBoss(Frame frame, EntityRef entity, out bool isGreatSword)
        {
            isGreatSword = false;
            if (!_enabled || !FourthKeepersRuntime.RouteActive || frame == null || entity.Raw == 0) return false;
            bool inProgress = InfiniteDungeonAPI.IsCrucibleRunInProgress(frame);
            if (!inProgress) return false;
            long sourcePlaylist = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
            if (sourcePlaylist != FourthTrialPolicy.PrivatePlaylistGuid) return false;

            EntityRef spawner = frame.GetNpcSpawnerForEntityInstance(entity);
            if (spawner.Raw == 0) return false;

            long spawnerNpcGuid = 0;
            var instance = AttachmentAPI.NpcData.GetNpcInstanceData(frame, spawner);
            if (instance != null)
            {
                spawnerNpcGuid = instance.Guid;
            }
            else if (frame.Has<NpcSpawnerComponent>(spawner))
            {
                // NpcSpawnerComponent is a wrapper class; use boxed Get, never TryGet.
                var data = frame.Get<NpcSpawnerComponent>(spawner);
                if (data != null) spawnerNpcGuid = data.NpcGuid;
            }

            if (!KeepersBossConfigPolicy.MatchesKeepersBossSpawner(true, true, sourcePlaylist, spawnerNpcGuid))
                return false;

            long gsGuid = FourthKeepersRuntime.GreatSwordNpcGuid;
            long ssGuid = FourthKeepersRuntime.SwordShieldNpcGuid;
            var npcData = AttachmentAPI.NpcData.TryResolveDataForNpc(frame, entity);
            if (npcData != null)
            {
                long guid = npcData.Guid.Value;
                if (guid == gsGuid) { isGreatSword = true; return true; }
                if (guid == ssGuid) { isGreatSword = false; return true; }
            }

            // Fallback match against active council members if asset lookup returned null.
            if (FourthKeepersRuntime.TryGetActiveCouncil(frame, out var ss1, out var ss2, out var gs))
            {
                if (entity.Raw == gs.Raw) { isGreatSword = true; return true; }
                if (entity.Raw == ss1.Raw || entity.Raw == ss2.Raw) { isGreatSword = false; return true; }
            }

            return false;
        }

        internal static bool HasOtherLivingCouncilMember(Frame frame, EntityRef victim)
        {
            if (frame == null || victim.Raw == 0 || !IsKeepersBossEntity(frame, victim)) return false;
            if (!FourthKeepersRuntime.TryGetActiveCouncil(frame, out var ss1, out var ss2, out var gs)) return false;
            return (ss1.Raw != victim.Raw && FourthKeepersRuntime.IsCouncilMemberAlive(frame, ss1)) ||
                   (ss2.Raw != victim.Raw && FourthKeepersRuntime.IsCouncilMemberAlive(frame, ss2)) ||
                   (gs.Raw != victim.Raw && FourthKeepersRuntime.IsCouncilMemberAlive(frame, gs));
        }

        // ---- Simulation & HUD detours (short NoInlining trampolines + prepared handlers) ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetStat(Frame __0, EntityRef __1, StatType __2, ref FP __result) =>
            HandleAdjustStats(__0, __1, __2, ref __result);

        private static void HandleAdjustStats(Frame frame, EntityRef entity, StatType statType, ref FP result)
        {
            if (!_enabled || !FourthKeepersRuntime.RouteActive || frame == null) return;
            try
            {
                int stat = (int)statType;
                if (stat != KeepersBossConfigPolicy.StatMaxHealth &&
                    stat != KeepersBossConfigPolicy.StatDamage &&
                    stat != KeepersBossConfigPolicy.StatPoiseDamage &&
                    stat != KeepersBossConfigPolicy.StatBuildupThresholdCoefficient &&
                    stat != KeepersBossConfigPolicy.StatPoiseDefense)
                    return;

                if (!TryIdentifyKeepersBoss(frame, entity, out bool isGreatSword)) return;
                long original = result.RawValue;
                long scaled = KeepersBossConfigPolicy.ScaleStatRaw(isGreatSword, stat, original);
                if (scaled == original) return;
                result.RawValue = scaled;

                if (stat == KeepersBossConfigPolicy.StatMaxHealth && frame.IsVerified &&
                    LoggedStatEntities.Add(entity.Raw) &&
                    Volatile.Read(ref _statLogs) < MaxLogs && Interlocked.Increment(ref _statLogs) <= MaxLogs)
                {
                    TrialRepairLog.Write("[keepers-boss] STATS_APPLIED entity=" + entity.Raw +
                        "; role=" + (isGreatSword ? "greatsword" : "sword-shield") +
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
            if (!_enabled || result || !FourthKeepersRuntime.RouteActive || frame == null) return;
            try
            {
                if (IsKeepersBossEntity(frame, entity)) result = true;
            }
            catch (Exception e) { SimError("is-boss", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterCharacterAllowsFinisher(Frame __0, EntityRef __1, ref bool __result) =>
            HandleCharacterAllowsFinisher(__0, __1, ref __result);

        private static void HandleCharacterAllowsFinisher(Frame frame, EntityRef entity, ref bool result)
        {
            if (!_enabled || !result || !FourthKeepersRuntime.RouteActive || frame == null) return;
            try
            {
                if (IsKeepersBossEntity(frame, entity)) result = false;
            }
            catch (Exception e) { SimError("finisher", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterRequiresStaggerForBackstab(Frame __0, EntityRef __1, ref bool __result) =>
            HandleRequiresStaggerForBackstab(__0, __1, ref __result);

        private static void HandleRequiresStaggerForBackstab(Frame frame, EntityRef entity, ref bool result)
        {
            if (!_enabled || result || !FourthKeepersRuntime.RouteActive || frame == null) return;
            try
            {
                if (IsKeepersBossEntity(frame, entity)) result = true;
            }
            catch (Exception e) { SimError("backstab-stagger", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterOverheadHealth(Frame __0, EntityRef __1, ref bool __result) =>
            HandleOverheadHealth(__0, __1, ref __result);

        private static void HandleOverheadHealth(Frame frame, EntityRef entity, ref bool result)
        {
            if (!_enabled || !result || !FourthKeepersRuntime.RouteActive || frame == null) return;
            try
            {
                if (IsKeepersBossEntity(frame, entity)) result = false;
            }
            catch (Exception e) { SimError("overhead-health", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetValidBossesInZone(Frame __0, int __1, Il2CppSystem.Collections.Generic.List<EntityRef> __2) =>
            HandleValidBosses(__0, __1, __2);

        private static void HandleValidBosses(Frame frame, int zone, Il2CppSystem.Collections.Generic.List<EntityRef> validBosses)
        {
            if (!_enabled || !FourthKeepersRuntime.RouteActive || frame == null || validBosses == null ||
                zone != FourthKeepersPolicy.BossRoomZoneGuid)
                return;
            try
            {
                if (!InfiniteDungeonAPI.IsCrucibleRunInProgress(frame) ||
                    InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value != FourthTrialPolicy.PrivatePlaylistGuid)
                    return;

                validBosses.Clear();
                if (!BossBattleAPI.TryGetBossBattle(frame, zone, out var director) || director == null ||
                    (int)director.GetBattleState(frame) != FourthKeepersPolicy.BossBattleStatePending)
                    return;

                if (!FourthKeepersRuntime.TryGetActiveCouncil(frame, out var ss1, out var ss2, out var gs))
                    return;

                if (FourthKeepersRuntime.IsCouncilMemberAlive(frame, ss1) && !FourthKeepersRuntime.IsKeeperStandingBy(frame, ss1))
                    validBosses.Add(ss1);
                if (FourthKeepersRuntime.IsCouncilMemberAlive(frame, ss2) && !FourthKeepersRuntime.IsKeeperStandingBy(frame, ss2))
                    validBosses.Add(ss2);
                if (FourthKeepersRuntime.IsCouncilMemberAlive(frame, gs) && !FourthKeepersRuntime.IsKeeperStandingBy(frame, gs))
                    validBosses.Add(gs);
            }
            catch (Exception e) { SimError("valid-bosses", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterUpdateHud(BossStatsView __instance, Frame __0) =>
            HandleViewHud(__instance, __0);

        private static void HandleViewHud(BossStatsView view, Frame frame)
        {
            if (!_enabled || !FourthKeepersRuntime.RouteActive || view == null || frame == null) return;
            try
            {
                var strategy = view.m_currentViewStrategy;
                if (strategy == null || strategy.BossBattleZoneId != FourthKeepersPolicy.BossRoomZoneGuid) return;
                if (!InfiniteDungeonAPI.IsCrucibleRunInProgress(frame) ||
                    InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value != FourthTrialPolicy.PrivatePlaylistGuid)
                    return;

                if (strategy.TryCast<MultipleHealthBarsForMultipleBossesStrategy>() == null)
                {
                    var multi = view.GetHealthBarStrategy((BossBattleType)FourthKeepersPolicy.BossBattleTypeKeepers)
                                    ?.TryCast<MultipleHealthBarsForMultipleBossesStrategy>()
                                ?? new MultipleHealthBarsForMultipleBossesStrategy();
                    view.ReleaseViewStrategy();
                    view.m_currentViewStrategy = multi;
                    multi.Initialize(view, FourthKeepersPolicy.BossRoomZoneGuid, default);
                    if (Volatile.Read(ref _hudLogs) < MaxLogs && Interlocked.Increment(ref _hudLogs) <= MaxLogs)
                        TrialRepairLog.Write("[keepers-boss] HUD_STRATEGY -> MultipleHealthBarsForMultipleBossesStrategy; zone=" +
                            FourthKeepersPolicy.BossRoomZoneGuid);
                }

                var groups = view.ViewElementGroups;
                if (groups == null || groups.Count == 0) return;
                if (!FourthKeepersRuntime.TryGetActiveCouncil(frame, out var ss1, out var ss2, out var gs)) return;

                EntityRef a0 = default, a1 = default, a2 = default;
                int activeCount = 0;
                void PushActive(EntityRef m)
                {
                    if (!FourthKeepersRuntime.IsCouncilMemberAlive(frame, m) || FourthKeepersRuntime.IsKeeperStandingBy(frame, m))
                        return;
                    if (activeCount == 0) a0 = m;
                    else if (activeCount == 1) a1 = m;
                    else if (activeCount == 2) a2 = m;
                    activeCount++;
                }
                PushActive(ss1);
                PushActive(ss2);
                PushActive(gs);

                string cultureName = CultureInfo.CurrentUICulture?.Name;
                int count = activeCount < groups.Count ? activeCount : groups.Count;
                for (int i = 0; i < count; ++i)
                {
                    EntityRef activeEntity = i == 0 ? a0 : (i == 1 ? a1 : a2);
                    if (!TryIdentifyKeepersBoss(frame, activeEntity, out bool isGreatSword)) continue;
                    var label = groups[i]?.BossName;
                    if (label == null) continue;
                    string original = label.text;
                    string resolved = KeepersBossConfigPolicy.ResolveKeeperBossName(isGreatSword, original, cultureName);
                    if (!string.Equals(original, resolved, StringComparison.Ordinal))
                        label.text = resolved;
                }
            }
            catch (Exception e) { SimError("view-hud", e); }
        }

        // ---- View-side standby statue pose hooks (short NoInlining trampolines + prepared handlers) ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterUpdateCharacterView(HumanoidEnemyView __instance, ViewFrame __0, Frame __1, EntityRef __2, float __3)
        {
            if (!_viewHooksEnabled || __instance == null) return;
            if (!FourthKeepersRuntime.RouteActive && FrozenAnimators.Count == 0 && WarmupFrames.Count == 0) return;
            HandleCharacterViewUpdate(__instance, __1, __2);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeHumanoidReturned(HumanoidEnemyView __instance)
        {
            if (__instance == null || (FrozenAnimators.Count == 0 && WarmupFrames.Count == 0)) return;
            RestoreViewAnimator(__instance.Pointer, __instance);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeCharacterUnbound(CharacterView __instance)
        {
            if (__instance == null || (FrozenAnimators.Count == 0 && WarmupFrames.Count == 0)) return;
            RestoreViewAnimator(__instance.Pointer, __instance);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void BeforeEntityDestroyed(EntityView __instance)
        {
            if (__instance == null || (FrozenAnimators.Count == 0 && WarmupFrames.Count == 0)) return;
            RestoreViewAnimator(__instance.Pointer, __instance.TryCast<CharacterView>());
        }

        private static void HandleCharacterViewUpdate(HumanoidEnemyView view, Frame frame, EntityRef entity)
        {
            try
            {
                IntPtr key = view.Pointer;
                if (key == IntPtr.Zero) return;

                bool shouldStandby = _enabled && FourthKeepersRuntime.RouteActive && frame != null && entity.Raw != 0 &&
                    IsKeepersBossEntity(frame, entity) && FourthKeepersRuntime.IsKeeperStandingBy(frame, entity);

                if (shouldStandby)
                {
                    bool hasWeapon = view.MainWeaponView != null || view.WeaponViewRight != null;
                    if (!hasWeapon)
                    {
                        WarmupFrames[key] = 0;
                        return;
                    }
                    int frames = WarmupFrames.TryGetValue(key, out int prev) ? prev + 1 : 1;
                    WarmupFrames[key] = frames;

                    if (KeepersBossConfigPolicy.ShouldFreezeStandbyAnimator(true, true, frames))
                    {
                        var moonAnim = view.CharacterAnimator;
                        if (moonAnim != null && moonAnim.Pointer != IntPtr.Zero)
                        {
                            if (!moonAnim.IsSuspended) moonAnim.IsSuspended = true;
                            var unityAnim = moonAnim.UnityAnimator;
                            if (unityAnim != null && unityAnim.Pointer != IntPtr.Zero && unityAnim.speed != 0f)
                                unityAnim.speed = 0f;
                            FrozenAnimators[key] = moonAnim;
                        }
                    }
                }
                else if (FrozenAnimators.ContainsKey(key) || WarmupFrames.ContainsKey(key))
                {
                    RestoreViewAnimator(key, view);
                }
            }
            catch (Exception e) { ViewError("standby-update", e); }
        }

        private static void RestoreViewAnimator(IntPtr key, CharacterView view)
        {
            try
            {
                WarmupFrames.Remove(key);
                MoonAnimator moonAnim = null;
                if (FrozenAnimators.TryGetValue(key, out var tracked))
                {
                    FrozenAnimators.Remove(key);
                    moonAnim = tracked;
                }
                else if (view != null)
                {
                    moonAnim = view.CharacterAnimator;
                }
                if (moonAnim != null && moonAnim.Pointer != IntPtr.Zero)
                {
                    if (moonAnim.IsSuspended) moonAnim.IsSuspended = false;
                    var unityAnim = moonAnim.UnityAnimator;
                    if (unityAnim != null && unityAnim.Pointer != IntPtr.Zero && unityAnim.speed == 0f)
                        unityAnim.speed = 1f;
                }
            }
            catch (Exception e) { ViewError("standby-restore", e); }
        }

        private static void SimError(string stage, Exception error)
        {
            if (++_simErrors <= 3)
                TrialRepairLog.Write("[keepers-boss] ERROR " + stage + ": " + error.GetType().Name + ": " + error.Message);
            if (_simErrors >= 3)
            {
                _enabled = false;
                TrialRepairLog.Write("[keepers-boss] disabled simulation/HUD repair after repeated errors; restart required");
            }
        }

        private static void ViewError(string stage, Exception error)
        {
            if (++_viewErrors <= 3)
                TrialRepairLog.Write("[keepers-boss] ERROR " + stage + ": " + error.GetType().Name + ": " + error.Message);
            if (_viewErrors >= 3)
            {
                _viewHooksEnabled = false;
                TrialRepairLog.Write("[keepers-boss] disabled standby pose view hooks after repeated errors");
            }
        }
    }
}
