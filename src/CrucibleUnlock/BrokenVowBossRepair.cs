using System;
using HarmonyLib;
using PatchOwner = HarmonyLib.Harmony;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Il2CppMoon.Forsaken;

namespace CrucibleUnlock
{
    // Supplies Broken Vow's HUD/healthbar strategy, boss stat/resistance scaling,
    // HUD localized name fix, and installs BrokenVowCompleteRepair for native assets.
    // Supports both Second Trial and Fourth Trial direct portal.
    internal static class BrokenVowBossRepair
    {
        private static bool _enabled;
        private static BrokenVowBossPolicy.ErrorBudget _simulationErrors, _viewErrors;
        private static string _lastNameApplied;
        private static ulong _lastLoggedHpEntity;
        private static BrokenVowBossPolicy.TargetFrameCache _statTargetCache;

        internal static void Install()
        {
            var owner = new PatchOwner("NRFW.CrucibleUnlock.BrokenVowBoss");
            try
            {
                BrokenVowCompleteRepair.Install(owner);
                TrialRepairLog.Patch(owner, typeof(BossBattleDirector), "TryGetBattleHealthData",
                    new[] { typeof(Frame), typeof(BossBattleHealthData).MakeByRefType() },
                    typeof(BrokenVowBossRepair), postfix: nameof(BattleHealth), returnType: typeof(bool));
                TrialRepairLog.Patch(owner, typeof(StatsComponent), "GetStat",
                    new[] { typeof(Frame), typeof(EntityRef), typeof(StatType), typeof(StatModification) },
                    typeof(BrokenVowBossRepair), postfix: nameof(AdjustStats), returnType: typeof(FP));
                TrialRepairLog.Patch(owner, typeof(NpcAPI), "IsBoss",
                    new[] { typeof(Frame), typeof(EntityRef) },
                    typeof(BrokenVowBossRepair), postfix: nameof(IsBoss), returnType: typeof(bool));
                foreach (var type in new[] { typeof(NpcEntityData), typeof(GenericNpcEntityData) })
                    TrialRepairLog.Patch(owner, type, "ShouldShowHealthBar",
                        new[] { typeof(Frame), typeof(EntityRef) },
                        typeof(BrokenVowBossRepair), postfix: nameof(OverheadHealth), returnType: typeof(bool));
                TrialRepairLog.Patch(owner, typeof(BossStatsView), "UpdateHud",
                    new[] { typeof(Frame), typeof(float), typeof(EntityRef) },
                    typeof(BrokenVowBossRepair), postfix: nameof(ViewHud));
                TrialRepairLog.Patch(owner, typeof(BossBattleAPI), "GetFirstValidBossInZone",
                    new[] { typeof(Frame), typeof(int) },
                    typeof(BrokenVowBossRepair), postfix: nameof(HudEntity), returnType: typeof(EntityRef));
                _simulationErrors = _viewErrors = default;
                _statTargetCache = default;
                _lastNameApplied = null;
                _lastLoggedHpEntity = 0;
                _enabled = true;
                TrialRepairLog.Write("[broken-vow] installed director HUD, name mapping, overhead visibility, boss identity and boss stat/resistance scaling (HP x1.75, Dmg +15%, StatusResist x2, PoiseDef +1.0, PoiseDmg +0.5)");
            }
            catch { _enabled = false; owner.UnpatchSelf(); throw; }
        }

        private static bool InTrial(Frame frame)
        {
            return frame != null && CrucibleOnlineGate.IsAllowed(frame) && InfiniteDungeonAPI.IsCrucibleRunInProgress(frame) &&
                   FourthTrialPolicy.IsBossRushPlaylist(InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value);
        }

        private static EntityRef Target(Frame frame) => frame.GetNpcEntity(new PureId(BrokenVowBossPolicy.InstanceGuid));

        private static bool IsTargetEntity(Frame frame, EntityRef entity)
        {
            if (entity.Raw == 0) return false;
            ulong targetRaw = Target(frame).Raw;
            if (targetRaw != 0) return targetRaw == entity.Raw;
            EntityRef spawner = frame.GetNpcSpawnerForEntityInstance(entity);
            if (spawner.Raw == 0 || !frame.Has<NpcSpawnerComponent>(spawner)) return false;
            // Native struct emitted as a class: TryGet's output slot is too small.
            var data = frame.Get<NpcSpawnerComponent>(spawner);
            return data != null && data.NpcGuid == BrokenVowBossPolicy.InstanceGuid &&
                   data.MainNpc.EntityInstanceRef.Raw == entity.Raw;
        }

        // BossBattleType.None can select the explicit NoBoss strategy from the
        // serialized view map. The native UpdateHud inlines that lookup, so
        // patching GetHealthBarStrategy alone does not intercept the selection.
        private static void ViewHud(BossStatsView __instance, Frame __0)
        {
            if (!_enabled || _viewErrors.Exhausted || __instance == null || __0 == null) return;
            try
            {
                var strategy = __instance.m_currentViewStrategy;
                if (strategy == null || strategy.BossBattleZoneId != BrokenVowBossPolicy.DirectorZoneGuid ||
                    !InTrial(__0)) return;
                if (strategy.TryCast<NoBossHealthBarStrategy>() != null)
                {
                    var entity = Target(__0);
                    if (entity.Raw == 0 || !__0.Has<HealthComponent>(entity)) return;
                    var health = __0.Get<HealthComponent>(entity);
                    if (health == null || health.Amount.RawValue <= 0) return;
                    var coordinator = strategy.AiCoordinatorRef;
                    var replacement = new SingleBossHealthBarStrategy();
                    __instance.ReleaseViewStrategy();
                    __instance.m_currentViewStrategy = replacement;
                    replacement.Initialize(__instance, BrokenVowBossPolicy.DirectorZoneGuid, coordinator);
                    TrialRepairLog.Write("[broken-vow] HUD_STRATEGY NoBoss->SingleBoss; zone=" +
                        BrokenVowBossPolicy.DirectorZoneGuid + "; entity=" + entity.Raw);
                }

                var groups = __instance.ViewElementGroups;
                if (groups == null) return;
                for (int i = 0; i < groups.Count; i++)
                {
                    var label = groups[i]?.BossName;
                    if (label == null) continue;
                    string original = label.text;
                    string corrected = BrokenVowBossPolicy.ResolveName(strategy.BossBattleZoneId, true, original);
                    if (corrected == original) continue;
                    label.text = corrected;
                    string applied = strategy.BossBattleZoneId + ":" + corrected;
                    if (applied != _lastNameApplied)
                    {
                        _lastNameApplied = applied;
                        TrialRepairLog.Write("[broken-vow] NAME_APPLIED zone=" + strategy.BossBattleZoneId +
                            "; original=" + original + "; name=" + corrected);
                    }
                }
            }
            catch (Exception e) { Error(ref _viewErrors, "view-hud", e); }
        }

        // SingleBossHealthBarStrategy queries this API, independently of the
        // director's aggregate health data. Pin it to the main NPC, never its shield.
        private static void HudEntity(Frame __0, int __1, ref EntityRef __result)
        {
            if (!_enabled || __0 == null || __1 != BrokenVowBossPolicy.DirectorZoneGuid ||
                (_viewErrors.Exhausted && __0.Game?.IsOffline == true)) return;
            try
            {
                if (!InTrial(__0)) return;
                __result = default;
                var entity = Target(__0);
                if (entity.Raw == 0 || !__0.Has<HealthComponent>(entity)) return;
                var health = __0.Get<HealthComponent>(entity);
                if (health != null && health.Amount.RawValue > 0) __result = entity;
            }
            catch (Exception e) { Error(ref _viewErrors, "hud-entity", e); }
        }

        private static void IsBoss(Frame __0, EntityRef __1, ref bool __result)
        {
            if (!_enabled || __result || __0 == null || (_simulationErrors.Exhausted && __0.Game?.IsOffline == true)) return;
            try
            {
                if (InTrial(__0) && IsTargetEntity(__0, __1))
                    __result = true;
            }
            catch (Exception e) { Error(ref _simulationErrors, "boss-identity", e); }
        }

        private static void OverheadHealth(Frame __0, EntityRef __1, ref bool __result)
        {
            if (!_enabled || _viewErrors.Exhausted || !__result || __0 == null) return;
            try
            {
                if (InTrial(__0) && IsTargetEntity(__0, __1)) __result = false;
            }
            catch (Exception e) { Error(ref _viewErrors, "overhead-health", e); }
        }

        private static void BattleHealth(BossBattleDirector __instance, Frame __0,
            ref BossBattleHealthData __1, ref bool __result)
        {
            if (!_enabled || __result || __instance == null || __0 == null ||
                (_viewErrors.Exhausted && __0.Game?.IsOffline == true)) return;
            try
            {
                if (!InTrial(__0)) return;
                long sourcePlaylist = InfiniteDungeonAPI.GetSourcePlaylist(__0).Id.Value;
                if (!BrokenVowBossPolicy.MatchesDirector(true, sourcePlaylist, __instance.StrategyData.Id.Value) ||
                    __instance.GetBattleState(__0) != BossBattleState.Pending) return;
                EntityRef entity = Target(__0);
                if (entity.Raw == 0 || !__0.Has<HealthComponent>(entity)) return;
                var health = __0.Get<HealthComponent>(entity);
                if (health == null || health.MaxAmount.RawValue <= 0 || health.Amount.RawValue <= 0) return;
                __1.Representative = entity;
                __1.TotalHealthRatio = health.Ratio;
                __1.Stage = 0;
                __result = true;
            }
            catch (Exception e) { Error(ref _viewErrors, "hud", e); }
        }

        // Adjusts computed stat outputs without mutating underlying components so repeated evaluations never compound.
        private static void AdjustStats(Frame __0, EntityRef __1, StatType __2, ref FP __result)
        {
            if (!_enabled || __0 == null || (_simulationErrors.Exhausted && __0.Game?.IsOffline == true)) return;
            try
            {
                int stat = (int)__2;
                if (stat != BrokenVowBossPolicy.StatMaxHealth &&
                    stat != BrokenVowBossPolicy.StatDamage &&
                    stat != BrokenVowBossPolicy.StatPoiseDamage &&
                    stat != BrokenVowBossPolicy.StatBuildupThresholdCoefficient &&
                    stat != BrokenVowBossPolicy.StatPoiseDefense) return;
                if (__1.Raw == 0) return;
                IntPtr framePtr = __0.Pointer;
                int frameNumber = __0.Number;
                if (_statTargetCache.TryLookup(framePtr, frameNumber, __1.Raw, out bool knownInTrial, out bool? cachedMatch))
                {
                    if (cachedMatch == false) return;
                }
                else
                {
                    bool inTrial = knownInTrial || InTrial(__0);
                    if (!inTrial)
                    {
                        _statTargetCache.Record(framePtr, frameNumber, false, 0);
                        return;
                    }
                    ulong resolvedTarget = Target(__0).Raw;
                    if (resolvedTarget != 0)
                    {
                        _statTargetCache.Record(framePtr, frameNumber, true, resolvedTarget);
                        if (resolvedTarget != __1.Raw) return;
                    }
                    else
                    {
                        bool fallbackMatch = IsTargetEntity(__0, __1);
                        _statTargetCache.Record(framePtr, frameNumber, true, fallbackMatch ? __1.Raw : 0);
                        if (!fallbackMatch) return;
                    }
                }
                long original = __result.RawValue;
                long scaled = BrokenVowBossPolicy.ScaleStatRaw(stat, original);
                if (scaled == original) return;
                __result.RawValue = scaled;
                if (stat == BrokenVowBossPolicy.StatMaxHealth && __0.IsVerified && _lastLoggedHpEntity != __1.Raw)
                {
                    _lastLoggedHpEntity = __1.Raw;
                    TrialRepairLog.Write("[broken-vow] STATS_APPLIED entity=" + __1.Raw +
                        "; hpOriginalRaw=" + original + "; hpScaledRaw=" + scaled);
                }
            }
            catch (Exception e) { Error(ref _simulationErrors, "stats", e); }
        }

        // An exhausted budget skips the hook body. Hooks the simulation can reach (IsBoss, GetStat,
        // TryGetBattleHealthData, GetFirstValidBossInZone) skip it only offline: the count includes
        // predicted frames and local failures, so it differs per peer, and online they keep the
        // repaired result every peer computes (T-115, T-144). ViewHud and ShouldShowHealthBar always skip.
        private static void Error(ref BrokenVowBossPolicy.ErrorBudget budget, string stage, Exception error)
        {
            if (budget.Exhausted) return;
            budget.Record();
            TrialRepairLog.Write("[broken-vow] ERROR " + stage + ": " + error.GetType().Name + ": " + error.Message);
        }
    }
}
