using System;

namespace Allies
{
    public readonly struct AllyDefinition
    {
        public string Key { get; }
        public string DisplayName { get; }
        public string AssetName { get; }
        public long NpcGuid { get; }
        public long OriginalTeamGuid { get; }
        public bool IsPrimaryPanelSlot { get; }
        public bool IsVip { get; }

        public AllyDefinition(string key, string displayName, string assetName, long npcGuid, long originalTeamGuid, bool isPrimaryPanelSlot, bool isVip = false)
        {
            Key = key;
            DisplayName = displayName;
            AssetName = assetName;
            NpcGuid = npcGuid;
            OriginalTeamGuid = originalTeamGuid;
            IsPrimaryPanelSlot = isPrimaryPanelSlot;
            IsVip = isVip;
        }
    }

    public readonly struct PetDefinition
    {
        public string Key { get; }
        public string DisplayName { get; }
        public string AssetName { get; }
        public long NpcGuid { get; }

        public PetDefinition(string key, string displayName, string assetName, long npcGuid)
        {
            Key = key;
            DisplayName = displayName;
            AssetName = assetName;
            NpcGuid = npcGuid;
        }
    }

    public enum PetInteractionKind
    {
        KennelIn = 0,
        KennelLoop = 1,
        GrabPlayer = 2,
        AttentionSeeking = 3,
    }

    public readonly struct PetInteractionSpec
    {
        public PetInteractionKind Kind { get; }
        public string Key { get; }
        public string DisplayName { get; }
        public long ActionGuid { get; }

        public PetInteractionSpec(PetInteractionKind kind, string key, string displayName, long actionGuid)
        {
            Kind = kind;
            Key = key;
            DisplayName = displayName;
            ActionGuid = actionGuid;
        }
    }

    public readonly struct AlliesHookTarget
    {
        public string Type { get; }
        public string Method { get; }
        public string Return { get; }
        public string[] Args { get; }
        public bool IsStatic { get; }

        public AlliesHookTarget(string type, string method, string returnType, string[] args, bool isStatic)
        {
            Type = type;
            Method = method;
            Return = returnType;
            Args = args;
            IsStatic = isStatic;
        }
    }

    public struct ComboKeyEdgeDetector
    {
        private bool _wasTriggerDown;

        // Rising edge on trigger key while modifier is held. Holding both keys across frames fires once;
        // pressing trigger before modifier does not fire when modifier is pressed afterward.
        public bool Update(bool modifierDown, bool triggerDown)
        {
            bool fired = modifierDown && triggerDown && !_wasTriggerDown;
            _wasTriggerDown = triggerDown;
            return fired;
        }

        public void Reset() => _wasTriggerDown = false;
    }

    // Pure managed policy and verified public 22928553 QDB constants.
    // No MelonLoader, Unity, or IL2CPP dependencies so tests and hook audits can compile directly.
    public static class AlliesPolicy
    {
        public const string Version = "0.1.0-t073.3";
        public const string ExpectedSteamBuildId = "22928553";
        public const long GameAssemblyExpectedSize = 217805824L;
        public const long GlobalMetadataExpectedSize = 31206504L;
        public const long QuantumDatabaseExpectedSize = 553621468L;

        // Native RVAs in public 22928553 GameAssembly.dll (Windows x64).
        public const int ResolveDamageRva = 0x5C0C170;
        public const int ProjectileImpactRva = 0x5B522A0;
        public const int TryGetProxyOfTypeRva = 0x5DCB8C0;

        // Verified TeamData GUIDs (quantumDatabase.bin, public 22928553).
        public const long TeamDataPlayers = 3356349825642775935L;
        public const long TeamDataPlayersNoFF = 1448319240138723968L;
        public const long TeamDataEnemies = 370725232116713263L;
        public const long TeamDataEnemiesFriendlyFire = 3827070530303171926L;
        public const long TeamDataPets = 3854117583988179113L;
        public const long TeamDataPlague = 876084463915761627L;

        // Verified Combat Allies (9 total: 6 in teamDataPlayers + 3 in teamDataPlayersNoFF).
        public const long NpcAlliedSoldierHammer = 4498834536184864268L;
        public const long NpcAlliedSoldierSwordCrossbow = 2195488727204950116L;
        public const long NpcAlliedSoldierSwordShield = 4512373364070647381L;
        public const long NpcTutorialHelmsmanFight = 2223537795121037831L;
        public const long NpcTutorialRiggerFight = 2636385683666281675L;
        public const long NpcTutorialWatchmanFight = 4452320723386994517L;
        public const long NpcAlliedVip = 906541487132634291L;
        public const long NpcHunterSwordCrossbow = 2852007446438900740L;
        public const long NpcReedEnemyData = 1488137972118131319L;

        // Verified Pet Dogs & Official 180s Pet Buff Assets.
        public const long NpcDogPetA = 14703113214825643L;
        public const long NpcDogPetB = 2825907451353976048L;
        public const long NpcDogPetC = 4154371963475580456L;
        public const long NpcDogPetD = 636491136194169549L;
        public const long NpcDogPetCasper = 3952578427584111927L;
        public const long DogPetFollowingController = 1609711919497565821L;
        public const long LaraFollowingController = 2501908740418253029L;
        public const long PetDogStatusModifierA = 174921762868256452L;
        public const long PetDogInteractionData = 880835929567032534L;
        public const int PetDogBuffDurationSeconds = 180;

        // Verified T-073 Casper/Pet interaction ActionData & unused Santa easter-egg NPC (public 22928553, stripped=False).
        public const long ActionPetKennelIn = 1742406893802305024L;          // KennelIn_PetAActionData
        public const long ActionPetKennelLoop = 163167433081725797L;         // KennelLoop_PetAActionData
        public const long ActionPetGrabPlayer = 2043186905576293308L;        // dogPetAActionData_GrabsPlayerInteraction
        public const long ActionPetAttentionSeeking = 1226439831564804602L; // dogPetAActionData_AttentionSeeking
        public const long NpcSantaGuid = 1319142097715390244L;               // npcSanta

        // Squad, pet, formation, and follow bounds.
        public const int DefaultMaxAllies = 3;
        public const int MinMaxAllies = 1;
        public const int MaxMaxAllies = 8;
        public const int DefaultMaxPets = 1;
        public const int MinMaxPets = 1;
        public const int MaxMaxPets = 2;

        public const float DefaultFormationRadius = 2.6f;
        public const float MinFormationRadius = 1.5f;
        public const float MaxFormationRadius = 6.0f;

        public const float DefaultFollowStartDistance = 4.5f;
        public const float DefaultFollowStopDistance = 2.2f;
        public const float DefaultTeleportDistance = 22.0f;
        public const float MinTeleportDistance = 10.0f;
        public const float MaxTeleportDistance = 45.0f;
        public const float DefaultPetFormationRadius = 1.8f;

        public const float DefaultEnemyBrawlRadius = 26.0f;
        public const float DefaultEnemyBrawlAggroRange = 16.0f;

        // Floor projection bands (FP raw values: 1.0 = 65536).
        public const long FpOne = 65536L;
        public const long FloorProbeAboveHeroRaw = 196608L; // 3.0m
        public const long FloorProbeDistanceRaw = 524288L;  // 8.0m
        public const long MaxLandingHeightDeltaRaw = 163840L; // 2.5m

        public static readonly long[] TeamGuids =
        {
            TeamDataPlayers,
            TeamDataPlayersNoFF,
            TeamDataEnemies,
            TeamDataEnemiesFriendlyFire,
            TeamDataPets,
            TeamDataPlague,
        };

        public static readonly AllyDefinition[] CombatAllies =
        {
            new AllyDefinition("hammer", "重锤兵", "npcAlliedSoldierHammer", NpcAlliedSoldierHammer, TeamDataPlayers, true),
            new AllyDefinition("crossbow", "剑弩兵", "npcAlliedSoldierSwordCrossbow", NpcAlliedSoldierSwordCrossbow, TeamDataPlayers, true),
            new AllyDefinition("shield", "剑盾兵", "npcAlliedSoldierSwordShield", NpcAlliedSoldierSwordShield, TeamDataPlayers, true),
            new AllyDefinition("hunter", "猎手", "npcHunterSwordCrossbow", NpcHunterSwordCrossbow, TeamDataPlayersNoFF, true),
            new AllyDefinition("reed", "里德", "npcReedEnemyData", NpcReedEnemyData, TeamDataPlayersNoFF, true),
            new AllyDefinition("vip", "护送 VIP [非战斗]", "npcAlliedVip", NpcAlliedVip, TeamDataPlayersNoFF, true, isVip: true),
            new AllyDefinition("crew_helmsman", "序章舵手", "npcTutorialHelmsmanFightData", NpcTutorialHelmsmanFight, TeamDataPlayers, false),
            new AllyDefinition("crew_rigger", "序章帆索手", "npcTutorialRiggerFightData", NpcTutorialRiggerFight, TeamDataPlayers, false),
            new AllyDefinition("crew_watchman", "序章瞭望手", "npcTutorialWatchmanFightData", NpcTutorialWatchmanFight, TeamDataPlayers, false),
        };

        public static readonly PetDefinition[] PetDogs =
        {
            new PetDefinition("dog_a", "宠物狗 A", "npcDogPetA", NpcDogPetA),
            new PetDefinition("dog_b", "宠物狗 B", "npcDogPetB", NpcDogPetB),
            new PetDefinition("dog_c", "宠物狗 C", "npcDogPetC", NpcDogPetC),
            new PetDefinition("dog_d", "宠物狗 D", "npcDogPetD", NpcDogPetD),
            new PetDefinition("dog_casper", "卡斯帕", "npcDogPetC_Casper", NpcDogPetCasper),
        };

        public static readonly PetInteractionSpec[] PetInteractions =
        {
            new PetInteractionSpec(PetInteractionKind.KennelIn, "kennel_in", "进狗窝", ActionPetKennelIn),
            new PetInteractionSpec(PetInteractionKind.KennelLoop, "kennel_loop", "狗窝休憩", ActionPetKennelLoop),
            new PetInteractionSpec(PetInteractionKind.GrabPlayer, "grab_player", "拉扯互动", ActionPetGrabPlayer),
            new PetInteractionSpec(PetInteractionKind.AttentionSeeking, "attention", "求关注", ActionPetAttentionSeeking),
        };

        public static long ResolvePetInteractionActionGuid(PetInteractionKind kind) => kind switch
        {
            PetInteractionKind.KennelIn => ActionPetKennelIn,
            PetInteractionKind.KennelLoop => ActionPetKennelLoop,
            PetInteractionKind.GrabPlayer => ActionPetGrabPlayer,
            PetInteractionKind.AttentionSeeking => ActionPetAttentionSeeking,
            _ => 0L,
        };

        public static bool TryFindPetInteractionByKey(string key, out PetInteractionSpec spec)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                string trimmed = key.Trim();
                foreach (var entry in PetInteractions)
                {
                    if (string.Equals(entry.Key, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        spec = entry;
                        return true;
                    }
                }
            }
            spec = default;
            return false;
        }

        public static readonly AlliesHookTarget[] Hooks =
        {
            new AlliesHookTarget("Il2CppQuantum.SystemSetup", "CreateSystems",
                "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>",
                new[] { "Il2CppQuantum.RuntimeConfig", "Il2CppQuantum.SimulationConfig" }, true),
            new AlliesHookTarget("Il2CppQuantum.EndOfFrameSystem", "Update", "Void",
                new[] { "Il2CppQuantum.Frame" }, false),
            new AlliesHookTarget("Il2CppQuantum.TeamUtils", "AreAllies", "System.Boolean",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.EntityRef" }, true),
            new AlliesHookTarget("Il2CppQuantum.EntitySerialization", "DoesSupportSerialization", "System.Boolean",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, true),
            new AlliesHookTarget("Il2CppQuantum.EntitySerialization", "PreSerialize", "System.Boolean",
                new[] { "Il2CppQuantum.Frame", "System.Int64", "Il2CppQuantum.EntityRef", "Il2CppQuantum.EntityData", "Il2CppQuantum.BaseEcsPersistentData&" }, true),
            new AlliesHookTarget("Il2CppQuantum.DamageResolverSystem", "ResolveDamage", "Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.Damage&", "Il2CppQuantum.DamageResponse&" }, true),
            new AlliesHookTarget("Il2CppQuantum.ProjectileData", "OnCollisionWithDamageReceiver", "Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.EntityRef", "Il2CppPhoton.Deterministic.FPVector3", "Il2CppPhoton.Deterministic.FPVector3" }, false),
            new AlliesHookTarget("Il2CppQuantum.PayloadProxyGroup", "TryGetProxyOfType", "System.Boolean",
                new[] { "Il2CppQuantum.ProxyTypeFlags", "Il2CppQuantum.EntityRef&" }, false),
        };

        public static int ClampMaxAllies(int requested)
        {
            if (requested < MinMaxAllies) return MinMaxAllies;
            if (requested > MaxMaxAllies) return MaxMaxAllies;
            return requested;
        }

        public static int ClampMaxPets(int requested)
        {
            if (requested < MinMaxPets) return MinMaxPets;
            if (requested > MaxMaxPets) return MaxMaxPets;
            return requested;
        }

        public static float ClampFormationRadius(float radius)
        {
            if (float.IsNaN(radius) || float.IsInfinity(radius)) return DefaultFormationRadius;
            if (radius < MinFormationRadius) return MinFormationRadius;
            if (radius > MaxFormationRadius) return MaxFormationRadius;
            return radius;
        }

        public static float ClampTeleportDistance(float distance)
        {
            if (float.IsNaN(distance) || float.IsInfinity(distance)) return DefaultTeleportDistance;
            if (distance < MinTeleportDistance) return MinTeleportDistance;
            if (distance > MaxTeleportDistance) return MaxTeleportDistance;
            return distance;
        }

        public static bool CanSpawnMore(int currentActiveCount, int configuredMax)
        {
            int limit = ClampMaxAllies(configuredMax);
            return currentActiveCount >= 0 && currentActiveCount < limit;
        }

        public static bool CanSpawnMorePets(int currentPetCount, int configuredMax)
        {
            int limit = ClampMaxPets(configuredMax);
            return currentPetCount >= 0 && currentPetCount < limit;
        }

        public static bool ShouldAllowWriteOperations(bool buildGuardPassed, bool? isOfflineSession)
            => buildGuardPassed && isOfflineSession == true;

        // Blocks player <-> ally/pet and ally/pet <-> ally/pet damage.
        // Never blocks player <-> player, enemy <-> player, ally <-> enemy, or enemy <-> enemy.
        public static bool ShouldBlockFriendlyDamage(bool sourceIsPlayer, bool sourceIsTrackedCompanion, bool targetIsPlayer, bool targetIsTrackedCompanion)
        {
            if (sourceIsTrackedCompanion && (targetIsPlayer || targetIsTrackedCompanion)) return true;
            if (sourceIsPlayer && targetIsTrackedCompanion) return true;
            return false;
        }

        public static bool ShouldForceAlliedTeamCheck(bool entityAIsPlayer, bool entityAIsTrackedCompanion, bool entityBIsPlayer, bool entityBIsTrackedCompanion)
        {
            if (entityAIsTrackedCompanion && (entityBIsPlayer || entityBIsTrackedCompanion)) return true;
            if (entityAIsPlayer && entityBIsTrackedCompanion) return true;
            return false;
        }

        public static bool ShouldConvertEnemyToFriendlyFire(bool brawlEnabled, bool isOffline, bool isHero, bool isTrackedCompanion, long currentTeamGuid)
            => brawlEnabled && isOffline && !isHero && !isTrackedCompanion && currentTeamGuid == TeamDataEnemies;

        public static bool ShouldRestoreEnemyFromFriendlyFire(bool brawlEnabled, bool convertedByPlugin, long currentTeamGuid)
            => !brawlEnabled && convertedByPlugin && currentTeamGuid == TeamDataEnemiesFriendlyFire;

        // Evenly spaced formation ring starting behind the hero (heroYawRad + PI).
        public static (double OffsetX, double OffsetZ) ComputeFormationOffset(int slotIndex, int totalSlots, double radius, double heroYawRad)
        {
            if (totalSlots <= 0 || radius <= 0.0 || double.IsNaN(radius) || double.IsInfinity(radius))
                return (0.0, 0.0);
            if (double.IsNaN(heroYawRad) || double.IsInfinity(heroYawRad))
                heroYawRad = 0.0;
            int normalizedSlot = ((slotIndex % totalSlots) + totalSlots) % totalSlots;
            double angle = heroYawRad + Math.PI + (2.0 * Math.PI * normalizedSlot) / totalSlots;
            return (Math.Cos(angle) * radius, Math.Sin(angle) * radius);
        }

        public static (double OffsetX, double OffsetZ) ComputePetOffset(double radius, double heroYawRad)
        {
            if (radius <= 0.0 || double.IsNaN(radius) || double.IsInfinity(radius))
                return (0.0, 0.0);
            if (double.IsNaN(heroYawRad) || double.IsInfinity(heroYawRad))
                heroYawRad = 0.0;
            double angle = heroYawRad + Math.PI * 0.55;
            return (Math.Cos(angle) * radius, Math.Sin(angle) * radius);
        }

        public static bool TryFindAllyByKey(string key, out AllyDefinition ally)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                foreach (var entry in CombatAllies)
                {
                    if (string.Equals(entry.Key, key.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        ally = entry;
                        return true;
                    }
                }
            }
            ally = default;
            return false;
        }

        public static bool TryFindPetByKey(string key, out PetDefinition pet)
        {
            if (!string.IsNullOrWhiteSpace(key))
            {
                foreach (var entry in PetDogs)
                {
                    if (string.Equals(entry.Key, key.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        pet = entry;
                        return true;
                    }
                }
            }
            pet = default;
            return false;
        }

        public static bool IsSafeLandingHeight(long landingYRaw, long heroYRaw)
            => Math.Abs(landingYRaw - heroYRaw) <= MaxLandingHeightDeltaRaw;
    }
}
