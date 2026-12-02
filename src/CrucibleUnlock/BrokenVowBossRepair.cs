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
        private static int _errors;
        private static string _lastNameApplied;
        private static ulong _lastLoggedHpEntity;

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
                _errors = 0;
                _lastNameApplied = null;
                _lastLoggedHpEntity = 0;
                _enabled = true;
                TrialRepairLog.Write("[broken-vow] installed director HUD, name mapping, overhead visibility, boss identity and boss stat/resistance scaling (HP x1.75, Dmg +15%, StatusResist x2, PoiseDef +1.0, PoiseDmg +0.5)");
            }
            catch { _enabled = false; owner.UnpatchSelf(); throw; }
        }

        private static bool InTrial(Frame frame)
        {
            if (frame == null || !InfiniteDungeonAPI.IsCrucibleRunInProgress(frame)) return false;
            long source = InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value;
            return BrokenVowBossPolicy.IsBrokenVowTrialPlaylist(source) &&
                (source != FifthTrialPolicy.FifthPlaylistGuid || FifthTrialEntry.Enabled);
        }

        private static long ExpectedInstanceGuid(Frame frame) =>
            BrokenVowBossPolicy.ResolveInstanceGuid(InfiniteDungeonAPI.GetSourcePlaylist(frame).Id.Value);

        private static EntityRef Target(Frame frame) => frame.GetNpcEntity(new PureId(ExpectedInstanceGuid(frame)));

        private static bool IsTargetEntity(Frame frame, EntityRef entity)
        {
            if (entity.Raw == 0) return false;
            if (Target(frame).Raw == entity.Raw) return true;
            long expectedGuid = ExpectedInstanceGuid(frame);
            EntityRef spawner = frame.GetNpcSpawnerForEntityInstance(entity);
            if (spawner.Raw == 0 || !frame.Has<NpcSpawnerComponent>(spawner)) return false;
            // Native struct emitted as a class: TryGet's output slot is too small.
            var data = frame.Get<NpcSpawnerComponent>(spawner);
            return data != null && data.NpcGuid == expectedGuid &&
                   data.MainNpc.EntityInstanceRef.Raw == entity.Raw;
        }

        // BossBattleType.None can select the explicit NoBoss strategy from the
        // serialized view map. The native UpdateHud inlines that lookup, so
        // patching GetHealthBarStrategy alone does not intercept the selection.
        private static void ViewHud(BossStatsView __instance, Frame __0)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __instance == null || __0 == null) return;
            try
            {
                var strategy = __instance.m_currentViewStrategy;
                if (strategy == null || !BrokenVowBossPolicy.IsBrokenVowZone(strategy.BossBattleZoneId) ||
                    !InTrial(__0)) return;
                int zoneId = strategy.BossBattleZoneId;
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
                    replacement.Initialize(__instance, zoneId, coordinator);
                    TrialRepairLog.Write("[broken-vow] HUD_STRATEGY NoBoss->SingleBoss; zone=" +
                        zoneId + "; entity=" + entity.Raw);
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
            catch (Exception e) { Error("view-hud", e); }
        }

        // SingleBossHealthBarStrategy queries this API, independently of the
        // director's aggregate health data. Pin it to the main NPC, never its shield.
        private static void HudEntity(Frame __0, int __1, ref EntityRef __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __0 == null || !BrokenVowBossPolicy.IsBrokenVowZone(__1)) return;
            try
            {
                if (!InTrial(__0)) return;
                __result = default;
                var entity = Target(__0);
                if (entity.Raw == 0 || !__0.Has<HealthComponent>(entity)) return;
                var health = __0.Get<HealthComponent>(entity);
                if (health != null && health.Amount.RawValue > 0) __result = entity;
            }
            catch (Exception e) { Error("hud-entity", e); }
        }

        private static void IsBoss(Frame __0, EntityRef __1, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __result || __0 == null) return;
            try
            {
                if (InTrial(__0) && IsTargetEntity(__0, __1))
                    __result = true;
            }
            catch (Exception e) { Error("boss-identity", e); }
        }

        private static void OverheadHealth(Frame __0, EntityRef __1, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || !__result || __0 == null) return;
            try
            {
                if (InTrial(__0) && IsTargetEntity(__0, __1)) __result = false;
            }
            catch (Exception e) { Error("overhead-health", e); }
        }

        private static void BattleHealth(BossBattleDirector __instance, Frame __0,
            ref BossBattleHealthData __1, ref bool __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __result || __instance == null || __0 == null) return;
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
            catch (Exception e) { Error("hud", e); }
        }

        // Adjusts computed stat outputs without mutating underlying components so repeated evaluations never compound.
        private static void AdjustStats(Frame __0, EntityRef __1, StatType __2, ref FP __result)
        {
            if (Nrfw.ProcessLifetime.IsQuitting) return;
            if (!_enabled || __0 == null) return;
            try
            {
                int stat = (int)__2;
                if (stat != BrokenVowBossPolicy.StatMaxHealth &&
                    stat != BrokenVowBossPolicy.StatDamage &&
                    stat != BrokenVowBossPolicy.StatPoiseDamage &&
                    stat != BrokenVowBossPolicy.StatBuildupThresholdCoefficient &&
                    stat != BrokenVowBossPolicy.StatPoiseDefense) return;
                if (!InTrial(__0) || !IsTargetEntity(__0, __1)) return;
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
            catch (Exception e) { Error("stats", e); }
        }

        private static void Error(string stage, Exception error)
        {
            if (++_errors <= 3)
                TrialRepairLog.Write("[broken-vow] ERROR " + stage + ": " + error.GetType().Name + ": " + error.Message);
            if (_errors >= 3)
            {
                _enabled = false;
                TrialRepairLog.Write("[broken-vow] disabled after errors; restart required");
            }
        }
    }
}
