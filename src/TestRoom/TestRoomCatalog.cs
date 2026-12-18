using System;

namespace TestRoom
{
    internal readonly struct HostChunkSpec
    {
        public string Id { get; }
        public string DisplayName { get; }
        public long ChunkGuid { get; }
        public long SpawnPointGuid { get; }
        public float AnchorX { get; }
        public float AnchorY { get; }
        public float AnchorZ { get; }
        public float DefaultYaw { get; }
        public float MinX { get; }
        public float MinY { get; }
        public float MinZ { get; }
        public float MaxX { get; }
        public float MaxY { get; }
        public float MaxZ { get; }

        public HostChunkSpec(
            string id,
            string displayName,
            long chunkGuid,
            long spawnPointGuid,
            float anchorX,
            float anchorY,
            float anchorZ,
            float defaultYaw,
            float minX,
            float minY,
            float minZ,
            float maxX,
            float maxY,
            float maxZ)
        {
            Id = id;
            DisplayName = displayName;
            ChunkGuid = chunkGuid;
            SpawnPointGuid = spawnPointGuid;
            AnchorX = anchorX;
            AnchorY = anchorY;
            AnchorZ = anchorZ;
            DefaultYaw = defaultYaw;
            MinX = minX;
            MinY = minY;
            MinZ = minZ;
            MaxX = maxX;
            MaxY = maxY;
            MaxZ = maxZ;
        }
    }

    internal enum NpcPresetRole
    {
        DummyUnarmed = 0,
        DummyArmed = 1,
        LightMelee = 2,
        Shield = 3,
        Duelist = 4,
        Polearm = 5,
        HeavyBruiser = 6,
        RangedHybrid = 7,
        EliteHammer = 8,
    }

    internal readonly struct TestRoomNpcPreset
    {
        public string Id { get; }
        public string DisplayName { get; }
        public string AssetName { get; }
        public long NpcGuid { get; }
        public NpcPresetRole Role { get; }

        public TestRoomNpcPreset(string id, string displayName, string assetName, long npcGuid, NpcPresetRole role)
        {
            Id = id;
            DisplayName = displayName;
            AssetName = assetName;
            NpcGuid = npcGuid;
            Role = role;
        }
    }

    internal static class TestRoomCatalog
    {
        public const string PluginName = "NRFW Test Room";
        public const string PluginVersion = "0.1.0-t209.1";
        public const string ExpectedSteamBuildId = "22928553";
        public const string MenuEntryDisplayName = "游戏测试房";
        public const string MenuPreviewDescription = "游戏测试房 · 升降梯出怪 / 坡度 / 攀爬 / 潜行 / 断崖测试场（仅单机离线）";

        // Virtual PureId sentinel for UI-only FastTravel entry (never submitted to CerimWhisperTeleportPlayerCommand).
        public const long VirtualWhisperPureId = 0x54524F4F4D000209L;

        // Established fallback Sacrament Whisper spawn point (sandbox verified).
        public const long FallbackSacramentWhisperGuid = 3692520088427717409L;
        public const string DefaultHostChunkId = "blockout_mp_cave_a";

        // Default vanilla enemy presets verified with zero stripped/crash actions in enemy-restoration bindings + SandboxTools.
        public const long NpcDummyUnarmedGuid = 3919907443379130908L;
        public const long NpcDummyBaseGuid = 981614317746264357L;

        // Resident Wwise event IDs verified in SoundbanksInfo.json (Props 968010305u, Combat 2764240573u, uiMenus 4077887897u).
        public const uint WwiseElevatorStartEventId = 769786689u;      // propCerimCryptsElevatorRootStart
        public const uint WwiseElevatorMoveEventId = 2747587324u;      // propCerimCryptsElevatorRootMovement
        public const uint WwiseElevatorStopEventId = 3221096699u;      // propCerimCryptsElevatorRootStop
        public const uint WwiseCruciblePoolActivateId = 3510496952u;   // propCruciblePoolActivate
        public const uint WwiseCruciblePoolPreId = 920076139u;         // propCruciblePoolActivatePre
        public const uint WwisePlatePressEventId = 2108977597u;        // armaSharedImpactBluntMedium
        public const uint WwisePlateHeavyEventId = 2230330877u;        // armaSharedImpactBluntLarge
        public const uint WwiseAssistCueEventId = 3735333713u;         // armaSharedChargeWindUpComplete
        public const uint WwiseWhisperOfferingEventId = 1289390153u;   // uiWhisperOffering

        public static readonly HostChunkSpec[] HostChunks =
        {
            new HostChunkSpec(
                id: "blockout_mp_cave_a",
                displayName: "白模·无名山口山洞 A（默认）",
                chunkGuid: 3034720511440297667L,
                spawnPointGuid: 1956985339593387907L,
                anchorX: 1722.550f,
                anchorY: 10.469f,
                anchorZ: -1471.175f,
                defaultYaw: 0.4150f,
                minX: 1633.0f,
                minY: -7.9f,
                minZ: -1521.0f,
                maxX: 1788.0f,
                maxY: 95.8f,
                maxZ: -1376.0f),

            new HostChunkSpec(
                id: "hills_cave_c",
                displayName: "丘陵旧洞穴 C（坐标传送备选）",
                chunkGuid: 2491240079019513527L,
                spawnPointGuid: 0L,
                anchorX: 2045.660f,
                anchorY: 11.130f,
                anchorZ: -1299.060f,
                defaultYaw: 0.0f,
                minX: 1974.0f,
                minY: 3.70f,
                minZ: -1368.0f,
                maxX: 2164.0f,
                maxY: 80.86f,
                maxZ: -1234.0f),

            new HostChunkSpec(
                id: "phalen_church",
                displayName: "法伦教堂（高空大跨度备选）",
                chunkGuid: 1215342544754766171L,
                spawnPointGuid: 3178293497964778988L,
                anchorX: 1705.173f,
                anchorY: -1.100f,
                anchorZ: 793.058f,
                defaultYaw: 0.0f,
                minX: 1664.0f,
                minY: -95.1f,
                minZ: 720.0f,
                maxX: 1904.0f,
                maxY: 86.9f,
                maxZ: 948.0f),

            new HostChunkSpec(
                id: "blockout_irmgard_house",
                displayName: "白模·伊姆加德小屋（紧凑实验备选）",
                chunkGuid: 3685151228789987385L,
                spawnPointGuid: 2370129916723192083L,
                anchorX: 1571.064f,
                anchorY: 53.412f,
                anchorZ: 1309.152f,
                defaultYaw: -0.3507f,
                minX: 1531.9f,
                minY: -9.5f,
                minZ: 1300.2f,
                maxX: 1600.9f,
                maxY: 430.4f,
                maxZ: 1380.2f),
        };

        public static readonly TestRoomNpcPreset[] EnemyPresets =
        {
            new TestRoomNpcPreset("dummy_unarmed", "训练木桩（空手/连招DPS）", "npcDummyUnarmed", NpcDummyUnarmedGuid, NpcPresetRole.DummyUnarmed),
            new TestRoomNpcPreset("dummy_armed", "训练木桩（持械/招架练习）", "npcDummyBase", NpcDummyBaseGuid, NpcPresetRole.DummyArmed),
            new TestRoomNpcPreset("wildling_sword", "荒野剑兵（轻甲单手剑）", "npcRisenFortressWildlingSwordA", 2685015411955791552L, NpcPresetRole.LightMelee),
            new TestRoomNpcPreset("knave_knife", "贼寇匕首兵（高频快攻）", "npcRisenFortressKnaveKnife", 1566415545170177120L, NpcPresetRole.LightMelee),
            new TestRoomNpcPreset("blackmouth_shield", "黑口剑盾兵（格挡反击）", "npcRisenFortressBlackmouthSwordShield", 864870403553114849L, NpcPresetRole.Shield),
            new TestRoomNpcPreset("bruiser_hammer", "巨锤暴徒（高韧性重击）", "npcRisenBruiserGoliathGreatHammer", 1476551916947896192L, NpcPresetRole.HeavyBruiser),
            new TestRoomNpcPreset("hunter_crossbow", "猎手（长剑+弩箭混合）", "npcHunterSwordCrossbow", 2852007446438900740L, NpcPresetRole.RangedHybrid),
            new TestRoomNpcPreset("reed_fighter", "里德模板（全套近战节奏）", "npcReedEnemyData", 1488137972118131319L, NpcPresetRole.Duelist),
        };

        public static HostChunkSpec ResolveHostChunk(string id)
        {
            if (!string.IsNullOrWhiteSpace(id))
            {
                string trimmed = id.Trim();
                for (int i = 0; i < HostChunks.Length; i++)
                {
                    if (string.Equals(HostChunks[i].Id, trimmed, StringComparison.OrdinalIgnoreCase))
                        return HostChunks[i];
                }
            }
            return HostChunks[0];
        }

        public static TestRoomNpcPreset GetPresetByIndex(int index)
        {
            if (EnemyPresets.Length == 0) return default;
            int wrapped = ((index % EnemyPresets.Length) + EnemyPresets.Length) % EnemyPresets.Length;
            return EnemyPresets[wrapped];
        }

        public static int FindPresetIndex(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return 0;
            for (int i = 0; i < EnemyPresets.Length; i++)
            {
                if (string.Equals(EnemyPresets[i].Id, id.Trim(), StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return 0;
        }
    }
}
