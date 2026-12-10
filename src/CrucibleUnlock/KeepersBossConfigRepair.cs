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
        private static int _lastLoggedHudCount = -1;
        private static int _lastLoggedViewCount = -1;
        private static readonly HashSet<ulong> LoggedStatEntities = new HashSet<ulong>();
        private static KeepersBossConfigPolicy.KeepersTargetCache _statTargetCache;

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
                _lastLoggedHudCount = -1;
                _lastLoggedViewCount = -1;
                LoggedStatEntities.Clear();
                _statTargetCache = default;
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

            return false;
        }

        internal static bool HasOtherLivingCouncilMember(Frame frame, EntityRef victim) =>
            frame != null && victim.Raw != 0 && IsKeepersBossEntity(frame, victim) &&
            FourthKeepersRuntime.HasOtherLivingCouncilMember(frame, victim);

        // ---- Simulation & HUD detours (short NoInlining trampolines + prepared handlers) ----

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetStat(Frame __0, EntityRef __1, StatType __2, ref FP __result) =>
            HandleAdjustStats(__0, __1, __2, ref __result);

        private static void HandleAdjustStats(Frame frame, EntityRef entity, StatType statType, ref FP result)
        {
            if (!_enabled || !FourthKeepersRuntime.RouteActive || frame == null || !CrucibleOnlineGate.IsAllowed(frame)) return;
            try
            {
                int stat = (int)statType;
                if (stat != KeepersBossConfigPolicy.StatMaxHealth &&
                    stat != KeepersBossConfigPolicy.StatDamage &&
                    stat != KeepersBossConfigPolicy.StatPoiseDamage &&
                    stat != KeepersBossConfigPolicy.StatBuildupThresholdCoefficient &&
                    stat != KeepersBossConfigPolicy.StatPoiseDefense)
                    return;

                if (entity.Raw == 0) return;
                IntPtr framePtr = frame.Pointer;
                int frameNumber = frame.Number;
                if (!_statTargetCache.TryLookupFrame(framePtr, frameNumber, out bool inFourthTrial))
                {
                    inFourthTrial = InfiniteDungeonAPI.IsCrucibleRunInProgress(frame) &&
                        InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value == FourthTrialPolicy.PrivatePlaylistGuid;
                    _statTargetCache.RecordFrame(framePtr, frameNumber, inFourthTrial);
                }
                if (!inFourthTrial) return;

                IntPtr gamePtr = frame.Game?.Pointer ?? IntPtr.Zero;
                long spawnerHint = BossRoomEncounterRuntime.ActiveSpawnerHint;
                if (!_statTargetCache.TryLookupEntity(gamePtr, spawnerHint, entity.Raw, out bool isGreatSword, out bool fastMiss))
                {
                    if (fastMiss) return;
                    if (_statTargetCache.NeedsPresenceCheck(gamePtr, spawnerHint, out ulong e0, out ulong e1, out ulong e2) &&
                        FourthKeepersRuntime.TryReadPresentCouncil(frame, out var m0, out var m1, out var m2, out var m3, out int count))
                    {
                        bool has0 = false, has1 = false, has2 = false;
                        for (int i = 0; i < count; ++i)
                        {
                            ulong raw = (i == 0 ? m0 : (i == 1 ? m1 : (i == 2 ? m2 : m3))).Raw;
                            if (raw == e0) has0 = true;
                            else if (raw == e1) has1 = true;
                            else if (raw == e2) has2 = true;
                        }
                        if (has0 && has1 && has2)
                        {
                            _statTargetCache.MarkAllThreeVerified();
                            return;
                        }
                    }
                    if (!TryIdentifyKeepersBoss(frame, entity, out isGreatSword)) return;
                    _statTargetCache.RecordKeeper(gamePtr, spawnerHint, entity.Raw, isGreatSword);
                }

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
            if (!_enabled || result || !FourthKeepersRuntime.RouteActive || frame == null || !CrucibleOnlineGate.IsAllowed(frame)) return;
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
            if (!_enabled || !result || !FourthKeepersRuntime.RouteActive || frame == null || !CrucibleOnlineGate.IsAllowed(frame)) return;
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
            if (!_enabled || result || !FourthKeepersRuntime.RouteActive || frame == null || !CrucibleOnlineGate.IsAllowed(frame)) return;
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
            if (!_enabled || !result || !FourthKeepersRuntime.RouteActive || frame == null || ViewBudgetExhausted || !CrucibleOnlineGate.IsAllowed(frame)) return;
            try
            {
                if (IsKeepersBossEntity(frame, entity)) result = false;
            }
            catch (Exception e) { ViewError("overhead-health", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterGetValidBossesInZone(Frame __0, int __1, Il2CppSystem.Collections.Generic.List<EntityRef> __2) =>
            HandleValidBosses(__0, __1, __2);

        private static void HandleValidBosses(Frame frame, int zone, Il2CppSystem.Collections.Generic.List<EntityRef> validBosses)
        {
            if (!_enabled || !FourthKeepersRuntime.RouteActive || frame == null || validBosses == null ||
                zone != FourthKeepersPolicy.BossRoomZoneGuid || !CrucibleOnlineGate.IsAllowed(frame))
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

                if (!FourthKeepersRuntime.CollectActiveFightingKeepers(frame, out var a0, out var a1, out var a2, out int activeCount))
                    return;

                if (activeCount >= 1) validBosses.Add(a0);
                if (activeCount >= 2) validBosses.Add(a1);
                if (activeCount >= 3) validBosses.Add(a2);

                if (activeCount != Volatile.Read(ref _lastLoggedHudCount) &&
                    Volatile.Read(ref _hudLogs) < MaxLogs && Interlocked.Increment(ref _hudLogs) <= MaxLogs)
                {
                    Volatile.Write(ref _lastLoggedHudCount, activeCount);
                    TrialRepairLog.Write("[keepers-boss] HUD_BOSSES count=" + activeCount +
                        "; entities=[" + a0.Raw + "," + a1.Raw + "," + a2.Raw + "]" +
                        "; frame=" + frame.Number);
                }
            }
            catch (Exception e) { SimError("valid-bosses", e); }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void AfterUpdateHud(BossStatsView __instance, Frame __0) =>
            HandleViewHud(__instance, __0);

        private static void HandleViewHud(BossStatsView view, Frame frame)
        {
            if (!_enabled || !FourthKeepersRuntime.RouteActive || view == null || frame == null || ViewBudgetExhausted || !CrucibleOnlineGate.IsAllowed(frame)) return;
            try
            {
                var strategy = view.m_currentViewStrategy;
                if (strategy == null || strategy.BossBattleZoneId != FourthKeepersPolicy.BossRoomZoneGuid) return;
                if (!InfiniteDungeonAPI.IsCrucibleRunInProgress(frame) ||
                    InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value != FourthTrialPolicy.PrivatePlaylistGuid)
                    return;

                var multi = strategy.TryCast<MultipleHealthBarsForMultipleBossesStrategy>();
                if (multi == null)
                {
                    multi = new MultipleHealthBarsForMultipleBossesStrategy
                    {
                        CountAliveOnly = true,
                        IgnoreDisabled = false
                    };
                    view.ReleaseViewStrategy();
                    view.m_currentViewStrategy = multi;
                    Volatile.Write(ref _lastLoggedHudCount, -1);
                    Volatile.Write(ref _lastLoggedViewCount, -1);
                    multi.Initialize(view, FourthKeepersPolicy.BossRoomZoneGuid, default);
                    if (Volatile.Read(ref _hudLogs) < MaxLogs && Interlocked.Increment(ref _hudLogs) <= MaxLogs)
                        TrialRepairLog.Write("[keepers-boss] HUD_STRATEGY -> MultipleHealthBarsForMultipleBossesStrategy; zone=" +
                            FourthKeepersPolicy.BossRoomZoneGuid);
                }

                var groups = view.ViewElementGroups;
                if (groups == null || groups.Count == 0) return;
                if (!FourthKeepersRuntime.CollectActiveFightingKeepers(frame, out var a0, out var a1, out var a2, out int activeCount))
                    return;

                string cultureName = CultureInfo.CurrentUICulture?.Name;
                int count = activeCount < groups.Count ? activeCount : groups.Count;
                for (int i = 0; i < count; ++i)
                {
                    EntityRef activeEntity = i == 0 ? a0 : (i == 1 ? a1 : a2);
                    var group = groups[i];
                    if (group == null) continue;
                    var go = group.gameObject;
                    if (go != null && !go.activeSelf) go.SetActive(true);
                    if (!TryIdentifyKeepersBoss(frame, activeEntity, out bool isGreatSword)) continue;
                    var label = group.BossName;
                    if (label == null) continue;
                    string original = label.text;
                    string resolved = KeepersBossConfigPolicy.ResolveKeeperBossName(isGreatSword, original, cultureName);
                    if (!string.Equals(original, resolved, StringComparison.Ordinal))
                        label.text = resolved;
                }

                if (activeCount != Volatile.Read(ref _lastLoggedViewCount) &&
                    Volatile.Read(ref _hudLogs) < MaxLogs && Interlocked.Increment(ref _hudLogs) <= MaxLogs)
                {
                    Volatile.Write(ref _lastLoggedViewCount, activeCount);
                    int tracked = multi.m_entityMaxHps != null ? multi.m_entityMaxHps.Count : -1;
                    bool g0 = groups.Count > 0 && groups[0] != null && groups[0].gameObject != null && groups[0].gameObject.activeSelf;
                    bool g1 = groups.Count > 1 && groups[1] != null && groups[1].gameObject != null && groups[1].gameObject.activeSelf;
                    TrialRepairLog.Write("[keepers-boss] HUD_VIEW active=" + activeCount +
                        "; groups=" + groups.Count + "; tracked=" + tracked +
                        "; groupActive=[" + g0 + "," + g1 + "]");
                }
            }
            catch (Exception e) { ViewError("view-hud", e); }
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

        // T-144: view-side budget shared by the standby pose hooks and the HUD/overhead bar hooks.
        // These hooks only change what this machine shows, so exhausting it never touches _enabled
        // (the simulation side: stats, IsBoss, finisher immunity, valid bosses).
        private static bool ViewBudgetExhausted => Volatile.Read(ref _viewErrors) >= 3;

        private static void ViewError(string stage, Exception error)
        {
            int count = Interlocked.Increment(ref _viewErrors);
            if (count <= 3)
                TrialRepairLog.Write("[keepers-boss] ERROR " + stage + ": " + error.GetType().Name + ": " + error.Message);
            if (count == 3)
            {
                _viewHooksEnabled = false;
                TrialRepairLog.Write("[keepers-boss] disabled standby pose, HUD bar and overhead bar view repairs after repeated view errors; simulation repair unaffected");
            }
        }
    }
}
