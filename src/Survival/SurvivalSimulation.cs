using System;
using System.Collections.Generic;
using System.Threading;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken.Survival;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Survival
{
    public sealed partial class SurvivalMod
    {
        private static void AppendSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            var present = new HashSet<string>(StringComparer.Ordinal);
            foreach (var system in __result)
                CollectSystems(system, present, 0);

            string[] missing = SurvivalPolicy.FindMissingSystems(present);
            Write("systems scan: total=" + present.Count +
                  " SurvivalHunger=" + present.Contains("SurvivalHungerSystem") +
                  " SurvivalFood=" + present.Contains("SurvivalFoodConsumptionSystem") +
                  " SurvivalSpawnFilter=" + present.Contains("SurvivalSpawnFilterSystem") +
                  " SurvivalProgression=" + present.Contains(SurvivalPolicy.SurvivalProgressionSystemName) +
                  " SurvivalQuestProgression=" + present.Contains(SurvivalPolicy.SurvivalQuestProgressionSystemName));

            if (missing.Length == 0) return;

            var grown = new Il2CppReferenceArray<SystemBase>(__result.Length + missing.Length);
            for (int i = 0; i < __result.Length; ++i)
                grown[i] = __result[i];

            for (int i = 0; i < missing.Length; ++i)
            {
                SystemBase created = missing[i] == SurvivalPolicy.SurvivalProgressionSystemName
                    ? (SystemBase)new SurvivalProgressionSystem()
                    : new SurvivalQuestProgressionSystem();
                grown[__result.Length + i] = created;
                TrackedSystems[missing[i]] = created;
            }

            __result = grown;
            Write("APPENDED missing survival systems: " + string.Join(", ", missing));
        }

        private static void ConfigurePrivateCopy(SurvivalModeConfig cfg, SurvivalSettings s)
        {
            cfg.m_activateHungerSystem = s.EnableHunger;
            cfg.m_hungerDecayRate = s.EffectiveHungerDecayPerSecond;
            cfg.m_maxHungerCapacity = s.MaxHunger;
            cfg.m_starvationThreshold = s.StarvationThreshold;
            cfg.m_starvationDamageRate = s.EffectiveStarvationDamagePerSecond;
            cfg.m_combatHungerMultiplier = s.CombatHungerMultiplier;
            cfg.m_movementHungerMultiplier = s.MovementHungerMultiplier;
            cfg.m_restingHungerMultiplier = s.RestingHungerMultiplier;
            cfg.m_respawnHungerRefillFraction = s.RespawnHungerRefillFraction;
            cfg.m_activateTimeOfDayImmediately = s.ActivateTimeOfDayImmediately;
            cfg.m_startTimeOfDay = s.StartTimeOfDay;
            cfg.m_enablePermadeath = s.EnablePermadeath;
            cfg.m_enableLimitedRespawn = s.EnableLimitedRespawn;
            cfg.m_maxRespawnAttempts = s.MaxRespawnAttempts;
            cfg.m_dropInventoryOnDeath = s.DropInventoryOnDeath;
            cfg.m_oneChanceDeathBag = s.OneChanceDeathBag;
            cfg.m_disableWhispers = s.DisableWhispers;
            cfg.m_disablePreplacedBonfires = s.DisablePreplacedBonfires;
            cfg.m_autoOpenStoryTimelines = s.AutoOpenStoryTimelines;
            cfg.m_survivalPlacementPrecision = s.PlacementPrecision;
            cfg.m_progressAdjustDanger = s.EnableDangerProgression;
            cfg.m_progressUpdateSeconds = s.DangerUpdateSeconds;
            cfg.m_progressFullRampMinutes = s.DangerFullRampMinutes;
            cfg.m_progressMaxDangerBump = s.DangerMaxBump;
            cfg.m_factionProgressionEnabled = s.EnableFactionProgression;
            cfg.m_factionRotationMinutes = s.FactionRotationMinutes;
            cfg.m_factionRotateOnlyWhenFogged = s.FactionRotateOnlyWhenFogged;
            cfg.m_disableSafeHavensInSurvival = s.DisableSafeHavens;
            cfg.m_enableQuestStateProgression = s.EnableQuestProgression;
            cfg.m_quantumDebugLogs = s.QuantumDebugLogs;
        }

        private static void ApplyRuntimeConfigUserData(RuntimeConfigUserData user, SurvivalSettings s)
        {
            user.SurvivalDropInventoryOnDeath = s.DropInventoryOnDeath;
            user.SurvivalOneChanceDeathBag = s.OneChanceDeathBag;
            user.SurvivalRespawnHungerRefillFraction = FP.FromFloat_UNSAFE(s.RespawnHungerRefillFraction);
            user.SurvivalHungerCapacity = FP.FromFloat_UNSAFE(s.MaxHunger);
            user.SurvivalHungerDecayPerSecond = FP.FromFloat_UNSAFE(s.EffectiveHungerDecayPerSecond);
            user.SurvivalCombatMultiplier = FP.FromFloat_UNSAFE(s.CombatHungerMultiplier);
            user.SurvivalMovementMultiplier = FP.FromFloat_UNSAFE(s.MovementHungerMultiplier);
            user.SurvivalRestingMultiplier = FP.FromFloat_UNSAFE(s.RestingHungerMultiplier);
            user.SurvivalStarvationThresholdPoints = FP.FromFloat_UNSAFE(s.StarvationThreshold);
            user.SurvivalStarvationDamagePerSecond = FP.FromFloat_UNSAFE(s.EffectiveStarvationDamagePerSecond);
            user.SurvivalPlacementPrecision = FP.FromFloat_UNSAFE(s.PlacementPrecision);
            user.SurvivalAutoOpenStoryTimelines = s.AutoOpenStoryTimelines;
            user.SurvivalProgressAdjustDanger = s.EnableDangerProgression;
            user.SurvivalProgressUpdateSeconds = s.DangerUpdateSeconds;
            user.SurvivalProgressFullRampMinutes = s.DangerFullRampMinutes;
            user.SurvivalProgressMaxDangerBump = s.DangerMaxBump;
            user.SurvivalFactionProgressionEnabled = s.EnableFactionProgression;
            user.SurvivalFactionRotationMinutes = s.FactionRotationMinutes;
            user.SurvivalFactionRotateOnlyWhenFogged = s.FactionRotateOnlyWhenFogged;
            user.SurvivalDisableSafeHavens = s.DisableSafeHavens;
            user.SurvivalQuestStateProgressionEnabled = s.EnableQuestProgression;
            user.SurvivalDebugLogs = s.QuantumDebugLogs;

            if (s.EnableQuestProgression)
            {
                var thresholds = new Il2CppReferenceArray<SurvivalQuestStateThresholdConfig>(SurvivalBaseline.QuestStateThresholds.Length);
                for (int i = 0; i < SurvivalBaseline.QuestStateThresholds.Length; ++i)
                {
                    var src = SurvivalBaseline.QuestStateThresholds[i];
                    var dst = new SurvivalQuestStateThresholdConfig
                    {
                        QuestAssetId = src.QuestAssetId,
                        MinAverageLevel = src.MinAverageLevel,
                        CompleteQuest = true,
                    };
                    thresholds[i] = dst;
                }
                user.SurvivalQuestStateThresholds = thresholds;
            }
            user.SurvivalEnabled = true;
        }

        private static void CollectSystems(SystemBase system, HashSet<string> present, int depth)
        {
            if (system == null || depth > 16) return;
            string name = system.GetIl2CppType().Name;
            present.Add(name);
            if (Array.IndexOf(SurvivalPolicy.RequiredMissingSystems, name) >= 0 && !TrackedSystems.ContainsKey(name))
                TrackedSystems[name] = system;
            var children = system._children;
            if (children != null)
            {
                foreach (var child in children)
                    CollectSystems(child, present, depth + 1);
            }
        }

        private static void EnsureTrackedSystemsEnabled(Frame f)
        {
            if (_enableChecks >= 3) return;
            ++_enableChecks;
            foreach (var pair in TrackedSystems)
            {
                bool on = pair.Value.IsEnabledInHierarchy(f);
                if (!on)
                {
                    pair.Value.Enable(f);
                    Write("ENABLED " + pair.Key + " (was off); now=" + pair.Value.IsEnabledInHierarchy(f));
                }
                else if (_enableChecks == 1)
                {
                    Write(pair.Key + " active in frame hierarchy");
                }
            }
        }

        private static unsafe void SampleHudTelemetry(Frame f)
        {
            long rawHero = Interlocked.Read(ref _boundHeroRaw);
            if (rawHero == 0) return;

            var hero = new EntityRef { Raw = unchecked((ulong)rawHero) };
            if (!hero.IsValid) return;

            bool hasHunger = false;
            bool hungerInit = false;
            float curHunger = 0f;
            float maxHunger = _settings.MaxHunger;

            if (!Disabled("sample-hunger")) try
            {
                if (_hungerCompIndex < 0)
                    _hungerCompIndex = ComponentTypeId.GetComponentIndex("SurvivalHungerComponent");

                if (_hungerCompIndex > 0 && f.Has(hero, _hungerCompIndex))
                {
                    var comp = (SurvivalHungerComponent*)f.GetPointer(hero, _hungerCompIndex);
                    if (comp != null)
                    {
                        hasHunger = true;
                        hungerInit = comp->IsInitialized.Value != 0;
                        curHunger = comp->SurvivalHunger.RawValue / 65536.0f;
                        float compMax = comp->MaxSurvivalHunger.RawValue / 65536.0f;
                        if (compMax > 0f) maxHunger = compMax;
                    }
                }
                Success("sample-hunger");
            }
            catch (Exception e)
            {
                hasHunger = false;
                LogError("sample-hunger", e);
            }

            bool hasDanger = false;
            int curDanger = 0;
            int baseDanger = 0;
            int maxDanger = 0;
            string regionName = string.Empty;

            if (!Disabled("sample-danger")) try
            {
                var node = StreamingAPI.GetNodeContainingEntity(f, hero, StreamingNodeKind.Chunk)
                           ?? StreamingAPI.GetNodeContainingEntity(f, hero, StreamingNodeKind.Area);
                if (node != null && f.PlagueSystem != null)
                {
                    hasDanger = true;
                    curDanger = f.PlagueSystem.GetDangerLevelForNode(f, node);
                    baseDanger = node.BaseDangerLevel;
                    maxDanger = node.MaxDangerLevel;
                    regionName = node.Name ?? string.Empty;
                }
                Success("sample-danger");
            }
            catch (Exception e)
            {
                hasDanger = false;
                LogError("sample-danger", e);
            }

            int deathsUsed = Volatile.Read(ref _sessionDeathCount);
            var snapshot = new SurvivalHudSnapshot(
                sessionActive: _sessionActive,
                hasBoundHero: true,
                hungerEnabled: _settings.EnableHunger,
                hasHungerComponent: hasHunger,
                hungerInitialized: hungerInit,
                currentHunger: curHunger,
                maxHunger: maxHunger,
                starvationThreshold: _settings.StarvationThreshold,
                permadeathEnabled: _settings.EnablePermadeath,
                limitedRespawnEnabled: _settings.EnableLimitedRespawn,
                maxRespawnAttempts: _settings.MaxRespawnAttempts,
                deathsUsed: deathsUsed,
                hasDangerInfo: hasDanger,
                currentDangerLevel: curDanger,
                baseDangerLevel: baseDanger,
                maxDangerLevel: maxDanger,
                regionName: regionName,
                realmName: _sessionRealmName);

            _hudSnapshot = snapshot;
            _hudRevision++;
        }

    }
}
