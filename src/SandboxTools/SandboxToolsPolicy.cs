using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace SandboxTools
{
    public enum ScenicSpotCategory
    {
        SafeReturn = 0,
        Unreleased = 1,
        Cutscene = 2,
        Blockout = 3,
        Trailer = 4,
    }

    public enum FootageQualityPresetKind
    {
        Original = 0,
        Medium1080p = 1,
        UltraQuality1080p = 2,
        UltraQuality4k = 3,
    }

    public enum SandboxTab
    {
        CinemaAndCamera = 0,
        ScenicTeleport = 1,
        DummiesAndSpawner = 2,
    }

    public readonly struct ScenicSpotDefinition
    {
        public string Id { get; }
        public string DisplayName { get; }
        public string AssetName { get; }
        public ScenicSpotCategory Category { get; }
        public long SpawnPointGuid { get; }
        public long ChunkGuid { get; }
        public float X { get; }
        public float Y { get; }
        public float Z { get; }
        public float Rotation { get; }
        public bool HasChunkBounds { get; }
        public float MinX { get; }
        public float MinY { get; }
        public float MinZ { get; }
        public float MaxX { get; }
        public float MaxY { get; }
        public float MaxZ { get; }

        public ScenicSpotDefinition(
            string id,
            string displayName,
            string assetName,
            ScenicSpotCategory category,
            long spawnPointGuid,
            long chunkGuid,
            float x,
            float y,
            float z,
            float rotation,
            bool hasChunkBounds = false,
            float minX = 0f,
            float minY = 0f,
            float minZ = 0f,
            float maxX = 0f,
            float maxY = 0f,
            float maxZ = 0f)
        {
            Id = id;
            DisplayName = displayName;
            AssetName = assetName;
            Category = category;
            SpawnPointGuid = spawnPointGuid;
            ChunkGuid = chunkGuid;
            X = x;
            Y = y;
            Z = z;
            Rotation = rotation;
            HasChunkBounds = hasChunkBounds;
            MinX = minX;
            MinY = minY;
            MinZ = minZ;
            MaxX = maxX;
            MaxY = maxY;
            MaxZ = maxZ;
        }
    }

    public readonly struct SandboxNpcPreset
    {
        public string Id { get; }
        public string DisplayName { get; }
        public string AssetName { get; }
        public long NpcGuid { get; }
        public bool IsFriendly { get; }

        public SandboxNpcPreset(string id, string displayName, string assetName, long npcGuid, bool isFriendly)
        {
            Id = id;
            DisplayName = displayName;
            AssetName = assetName;
            NpcGuid = npcGuid;
            IsFriendly = isFriendly;
        }
    }

    public readonly struct OriginAnchor
    {
        public bool HasValue { get; }
        public long RawX { get; }
        public long RawY { get; }
        public long RawZ { get; }
        public long RawRotation { get; }
        public string SourceSpotId { get; }

        public OriginAnchor(long rawX, long rawY, long rawZ, long rawRotation, string sourceSpotId)
        {
            HasValue = true;
            RawX = rawX;
            RawY = rawY;
            RawZ = rawZ;
            RawRotation = rawRotation;
            SourceSpotId = sourceSpotId ?? "";
        }

        public float X => RawX / 65536f;
        public float Y => RawY / 65536f;
        public float Z => RawZ / 65536f;
    }

    public readonly struct SandboxSettings
    {
        public bool Enabled { get; }
        public bool EnableSandboxSpawner { get; }
        public string PanelKeyName { get; }
        public int PanelVirtualKey { get; }
        public bool PanelKeyUsedFallback { get; }
        public string PhotoKeyName { get; }
        public int PhotoVirtualKey { get; }
        public bool PhotoKeyUsedFallback { get; }
        public int MaxActiveSpawns { get; }
        public float SpawnForwardDistance { get; }
        public int SanitizedFieldCount { get; }

        public SandboxSettings(
            bool enabled,
            bool enableSandboxSpawner,
            string panelKeyName,
            int panelVirtualKey,
            bool panelKeyUsedFallback,
            string photoKeyName,
            int photoVirtualKey,
            bool photoKeyUsedFallback,
            int maxActiveSpawns,
            float spawnForwardDistance,
            int sanitizedFieldCount)
        {
            Enabled = enabled;
            EnableSandboxSpawner = enableSandboxSpawner;
            PanelKeyName = panelKeyName;
            PanelVirtualKey = panelVirtualKey;
            PanelKeyUsedFallback = panelKeyUsedFallback;
            PhotoKeyName = photoKeyName;
            PhotoVirtualKey = photoVirtualKey;
            PhotoKeyUsedFallback = photoKeyUsedFallback;
            MaxActiveSpawns = maxActiveSpawns;
            SpawnForwardDistance = spawnForwardDistance;
            SanitizedFieldCount = sanitizedFieldCount;
        }
    }

    public readonly struct TimeScaleEvaluation
    {
        public float EffectiveScale { get; }
        public bool AutoReset { get; }
        public string Reason { get; }

        public TimeScaleEvaluation(float effectiveScale, bool autoReset, string reason)
        {
            EffectiveScale = effectiveScale;
            AutoReset = autoReset;
            Reason = reason;
        }
    }

    public enum CheatRouteAction
    {
        Ignore = 0,
        SpawnEnemy = 1,
        DespawnTracked = 2,
        DestroyTrackedEntity = 3,
    }

    public readonly struct CheatRouteDecision
    {
        public bool Allowed { get; }
        public CheatRouteAction Action { get; }
        public string Reason { get; }

        public CheatRouteDecision(bool allowed, CheatRouteAction action, string reason)
        {
            Allowed = allowed;
            Action = action;
            Reason = reason;
        }
    }

    public static class SandboxToolsPolicy
    {
        public const string Version = "0.1.0-t073.1";
        public const string CategoryId = "NRFWSandboxTools";
        public const string ExpectedSteamBuildId = "22928553";
        public const long ExpectedGameAssemblySize = 217805824L;
        public const long ExpectedMetadataSize = 31206504L;

        public const string DefaultPanelKeyName = "F10";
        public const int DefaultPanelVirtualKey = 0x79;
        public const string DefaultPhotoKeyName = "F11";
        public const int DefaultPhotoVirtualKey = 0x7A;
        public const long DefaultHotkeyCooldownMs = 250L;

        public const float MinTimeScale = 0.05f;
        public const float MaxTimeScale = 2.0f;
        public const float DefaultTimeScale = 1.0f;

        public const int MinActiveSpawns = 1;
        public const int MaxActiveSpawnsLimit = 64;
        public const int DefaultMaxActiveSpawns = 16;

        public const float MinSpawnDistance = 1.5f;
        public const float MaxSpawnDistance = 12.0f;
        public const float DefaultSpawnDistance = 3.2f;

        public const ushort PlayerCommandIdCheat = 17;
        public const int PlayerCheatSpawnEnemy = 32;
        public const int PlayerCheatDestroyEntity = 33;
        public const int PlayerCheatDespawnEnemies = 96;

        public const int CameraModeDefault = 0;
        public const int CameraModeGameplay = 1;
        public const int CameraModeDebug = 3;
        public const int CameraModeThirdPerson = 4;

        public const long NpcDummyBaseGuid = 981614317746264357L;
        public const long NpcDummyUnarmedGuid = 3919907443379130908L;
        public const long NpcSantaGuid = 1319142097715390244L;

        public const long SafeSacramentWhisperGuid = 3692520088427717409L;

        private static readonly Dictionary<string, (string CanonicalName, int VirtualKey)> NamedVirtualKeys =
            new Dictionary<string, (string, int)>(StringComparer.OrdinalIgnoreCase)
            {
                ["F1"] = ("F1", 0x70),
                ["F2"] = ("F2", 0x71),
                ["F3"] = ("F3", 0x72),
                ["F4"] = ("F4", 0x73),
                ["F5"] = ("F5", 0x74),
                ["F6"] = ("F6", 0x75),
                ["F7"] = ("F7", 0x76),
                ["F8"] = ("F8", 0x77),
                ["F9"] = ("F9", 0x78),
                ["F10"] = ("F10", 0x79),
                ["F11"] = ("F11", 0x7A),
                ["F12"] = ("F12", 0x7B),
                ["INSERT"] = ("Insert", 0x2D),
                ["INS"] = ("Insert", 0x2D),
                ["HOME"] = ("Home", 0x24),
                ["END"] = ("End", 0x23),
                ["PAGEUP"] = ("PageUp", 0x21),
                ["PAGEDOWN"] = ("PageDown", 0x22),
                ["PAUSE"] = ("Pause", 0x13),
                ["SCROLLLOCK"] = ("ScrollLock", 0x91),
                ["BACKQUOTE"] = ("Backquote", 0xC0),
                ["TILDE"] = ("Backquote", 0xC0),
                ["OEM3"] = ("Backquote", 0xC0),
                ["NUMPAD0"] = ("Numpad0", 0x60),
                ["NUMPAD1"] = ("Numpad1", 0x61),
                ["NUMPAD2"] = ("Numpad2", 0x62),
                ["NUMPAD3"] = ("Numpad3", 0x63),
                ["NUMPAD4"] = ("Numpad4", 0x64),
                ["NUMPAD5"] = ("Numpad5", 0x65),
                ["NUMPAD6"] = ("Numpad6", 0x66),
                ["NUMPAD7"] = ("Numpad7", 0x67),
                ["NUMPAD8"] = ("Numpad8", 0x68),
                ["NUMPAD9"] = ("Numpad9", 0x69),
            };

        // Verified against public 22928553 quantumDatabase.bin (WorldSpawnPointDataAsset & WorldChunkDataAsset).
        public static readonly ScenicSpotDefinition[] ScenicSpots =
        {
            new ScenicSpotDefinition(
                id: "sacrament_main_whisper",
                displayName: "圣礼城·主低语台（安全回城）",
                assetName: "launcherSacramentMainWhisper",
                category: ScenicSpotCategory.SafeReturn,
                spawnPointGuid: 3692520088427717409L,
                chunkGuid: 0L,
                x: 230.000f, y: 48.000f, z: 155.000f, rotation: 1.5762f),

            new ScenicSpotDefinition(
                id: "sacrament_main_square",
                displayName: "圣礼城·主广场（安全回城）",
                assetName: "sacramentMainSquareSpawn",
                category: ScenicSpotCategory.SafeReturn,
                spawnPointGuid: 3779926633253807560L,
                chunkGuid: 0L,
                x: 224.000f, y: 56.000f, z: 192.000f, rotation: 1.5762f),

            new ScenicSpotDefinition(
                id: "caylen_mountain_gate",
                displayName: "凯伦山门·通道出口",
                assetName: "mountainPassPostQuestTunnelReturn",
                category: ScenicSpotCategory.Unreleased,
                spawnPointGuid: 1930613613577075987L,
                chunkGuid: 3622033114013279124L,
                x: 575.990f, y: 90.800f, z: 571.130f, rotation: 180.0000f,
                hasChunkBounds: true,
                minX: 497.0f, minY: 29.4f, minZ: 458.0f,
                maxX: 621.0f, maxY: 185.0f, maxZ: 601.0f),

            new ScenicSpotDefinition(
                id: "caylen_seline_ledge",
                displayName: "凯伦山门·赛琳崖台",
                assetName: "launcherCaylenSelineOnLedge",
                category: ScenicSpotCategory.Unreleased,
                spawnPointGuid: 4075129788266650040L,
                chunkGuid: 3622033114013279124L,
                x: 523.000f, y: 108.500f, z: 480.000f, rotation: 0.0000f,
                hasChunkBounds: true,
                minX: 497.0f, minY: 29.4f, minZ: 458.0f,
                maxX: 621.0f, maxY: 185.0f, maxZ: 601.0f),

            new ScenicSpotDefinition(
                id: "sacrament_builder_interior",
                displayName: "圣礼城·建造师室内（成品未开放）",
                assetName: "sacramentBuilderInteriorEntranceATeleport",
                category: ScenicSpotCategory.Unreleased,
                spawnPointGuid: 1787915878912904302L,
                chunkGuid: 342449299659623489L,
                x: 1584.000f, y: 52.860f, z: 1074.000f, rotation: 0.4894f,
                hasChunkBounds: true,
                minX: 1562.0f, minY: 43.59f, minZ: 1058.0f,
                maxX: 1605.0f, maxY: 85.09f, maxZ: 1097.0f),

            new ScenicSpotDefinition(
                id: "hills_cave_c",
                displayName: "丘陵旧洞穴 C（成品未开放·坐标传送）",
                assetName: "hillsCaveC",
                category: ScenicSpotCategory.Unreleased,
                spawnPointGuid: 0L,
                chunkGuid: 2491240079019513527L,
                x: 2045.660f, y: 11.130f, z: -1299.060f, rotation: 0.0000f,
                hasChunkBounds: true,
                minX: 1974.0f, minY: 3.70f, minZ: -1368.0f,
                maxX: 2164.0f, maxY: 80.86f, maxZ: -1234.0f),

            new ScenicSpotDefinition(
                id: "phalen_church",
                displayName: "法伦教堂（序章过场实景）",
                assetName: "phalenChurch",
                category: ScenicSpotCategory.Cutscene,
                spawnPointGuid: 3178293497964778988L,
                chunkGuid: 1215342544754766171L,
                x: 1705.173f, y: -1.100f, z: 793.058f, rotation: 0.0000f,
                hasChunkBounds: true,
                minX: 1664.0f, minY: -95.1f, minZ: 720.0f,
                maxX: 1904.0f, maxY: 86.9f, maxZ: 948.0f),

            new ScenicSpotDefinition(
                id: "blockout_irmgard_house",
                displayName: "白模·伊姆加德小屋室内",
                assetName: "willsFarmIrmgardHouseInteriorEntranceATeleport",
                category: ScenicSpotCategory.Blockout,
                spawnPointGuid: 2370129916723192083L,
                chunkGuid: 3685151228789987385L,
                x: 1571.064f, y: 53.412f, z: 1309.152f, rotation: -0.3507f,
                hasChunkBounds: true,
                minX: 1531.9f, minY: -9.5f, minZ: 1300.2f,
                maxX: 1600.9f, maxY: 430.4f, maxZ: 1380.2f),

            new ScenicSpotDefinition(
                id: "blockout_sacrament_cook",
                displayName: "白模·圣城厨师室内",
                assetName: "sacramentCookInteriorEntrance",
                category: ScenicSpotCategory.Blockout,
                spawnPointGuid: 2518576539275281869L,
                chunkGuid: 2921131529570341426L,
                x: 1587.549f, y: 27.764f, z: 1012.424f, rotation: 0.6500f,
                hasChunkBounds: true,
                minX: 1558.0f, minY: 23.0f, minZ: 995.0f,
                maxX: 1613.0f, maxY: 44.1f, maxZ: 1050.0f),

            new ScenicSpotDefinition(
                id: "blockout_sacrament_tailor",
                displayName: "白模·圣城裁缝室内",
                assetName: "sacramentTailorsInteriorEntrance",
                category: ScenicSpotCategory.Blockout,
                spawnPointGuid: 2637532019597306964L,
                chunkGuid: 2316629899455397705L,
                x: 1711.009f, y: 27.764f, z: 1025.212f, rotation: 5.8820f,
                hasChunkBounds: true,
                minX: 1688.0f, minY: 17.5f, minZ: 1012.0f,
                maxX: 1726.0f, maxY: 47.6f, maxZ: 1049.0f),

            new ScenicSpotDefinition(
                id: "blockout_mp_cave_a",
                displayName: "白模·无名山口山洞 A",
                assetName: "mountainPassCaveAEntrance",
                category: ScenicSpotCategory.Blockout,
                spawnPointGuid: 1956985339593387907L,
                chunkGuid: 3034720511440297667L,
                x: 1722.550f, y: 10.469f, z: -1471.175f, rotation: 0.4150f,
                hasChunkBounds: true,
                minX: 1633.0f, minY: -7.9f, minZ: -1521.0f,
                maxX: 1788.0f, maxY: 95.8f, maxZ: -1376.0f),

            new ScenicSpotDefinition(
                id: "blockout_mp_cave_b",
                displayName: "白模·无名山口山洞 B",
                assetName: "mountainPassACaveBEntrance",
                category: ScenicSpotCategory.Blockout,
                spawnPointGuid: 834020466691828584L,
                chunkGuid: 571003039562410059L,
                x: 1347.575f, y: 25.748f, z: -1256.797f, rotation: -0.0689f,
                hasChunkBounds: true,
                minX: 1326.7f, minY: 12.2f, minZ: -1282.9f,
                maxX: 1430.7f, maxY: 44.7f, maxZ: -1186.9f),

            // ---- 12 curated official trailer / launcher / showcase camera viewpoints (QDB WorldSpawnPointDataAsset) ----
            new ScenicSpotDefinition(
                id: "trailer_ign_demo",
                displayName: "官方演示·IGN 实机开场机位",
                assetName: "ignDemoStart",
                category: ScenicSpotCategory.Trailer,
                spawnPointGuid: 1589395639991175053L,
                chunkGuid: 0L,
                x: 67.0f, y: 41.0f, z: 108.0f, rotation: -0.9100f),

            new ScenicSpotDefinition(
                id: "trailer_outskirts_sacrament",
                displayName: "预告片·圣礼城外郊引入",
                assetName: "launcherOutskirtsSacramentIntro",
                category: ScenicSpotCategory.Trailer,
                spawnPointGuid: 4229567424162776867L,
                chunkGuid: 0L,
                x: 146.900f, y: 41.770f, z: 102.000f, rotation: -0.4455f),

            new ScenicSpotDefinition(
                id: "trailer_darak_bridge",
                displayName: "预告片·奥尔班荒野桥上达拉克",
                assetName: "launcherOrbanGladesDarakAtTheBridge",
                category: ScenicSpotCategory.Trailer,
                spawnPointGuid: 4467406325998732980L,
                chunkGuid: 0L,
                x: 33.0f, y: 21.0f, z: 136.0f, rotation: 0.0f),

            new ScenicSpotDefinition(
                id: "trailer_coast_sewers",
                displayName: "预告片·海岸下水道过场机位",
                assetName: "launcherCoastSewersIntroCinematic",
                category: ScenicSpotCategory.Trailer,
                spawnPointGuid: 3413702403141518873L,
                chunkGuid: 0L,
                x: 45.0f, y: 12.0f, z: 66.0f, rotation: 0.0f),

            new ScenicSpotDefinition(
                id: "trailer_hills_hunting_party",
                displayName: "预告片·丘陵遇袭狩猎小队",
                assetName: "launcherHillsDestroyedHuntingPartyVignette",
                category: ScenicSpotCategory.Trailer,
                spawnPointGuid: 2811615022041736266L,
                chunkGuid: 0L,
                x: 169.500f, y: 65.680f, z: -91.150f, rotation: 0.0f),

            new ScenicSpotDefinition(
                id: "trailer_hills_plague_bear",
                displayName: "预告片·丘陵瘟疫巨熊前瞻",
                assetName: "launcherHillsPlagueBearTeaser",
                category: ScenicSpotCategory.Trailer,
                spawnPointGuid: 3931710176422559174L,
                chunkGuid: 0L,
                x: 218.0f, y: 64.0f, z: -109.0f, rotation: 0.0f),

            new ScenicSpotDefinition(
                id: "trailer_hills_secret_meeting",
                displayName: "预告片·丘陵秘密集会点",
                assetName: "launcherHillsSecretMeeting",
                category: ScenicSpotCategory.Trailer,
                spawnPointGuid: 3774676235089011795L,
                chunkGuid: 0L,
                x: 230.0f, y: 24.0f, z: -6.0f, rotation: 2.2060f),

            new ScenicSpotDefinition(
                id: "trailer_marin_egg",
                displayName: "预告片·马林林地不灭之卵",
                assetName: "launcherMarinWoodsTheUnbreakableEgg",
                category: ScenicSpotCategory.Trailer,
                spawnPointGuid: 1525179920614626733L,
                chunkGuid: 0L,
                x: 232.0f, y: 85.0f, z: 372.0f, rotation: 0.0f),

            new ScenicSpotDefinition(
                id: "trailer_sovann_circle",
                displayName: "预告片·马林村索万石环",
                assetName: "launcherMarinVillageSovannCircleCinematic",
                category: ScenicSpotCategory.Trailer,
                spawnPointGuid: 3270579968660242689L,
                chunkGuid: 0L,
                x: 255.0f, y: 58.0f, z: 541.0f, rotation: 0.0f),

            new ScenicSpotDefinition(
                id: "trailer_mp_primus_fire",
                displayName: "预告片·山口普里穆斯篝火坑",
                assetName: "launcherMountainPassPrimusFirePit",
                category: ScenicSpotCategory.Trailer,
                spawnPointGuid: 2348571840568582533L,
                chunkGuid: 0L,
                x: 434.0f, y: 89.0f, z: 294.0f, rotation: 0.0f),

            new ScenicSpotDefinition(
                id: "trailer_mp_breach",
                displayName: "预告片·山口突破口过场",
                assetName: "launcherMountainPassBreachCinematic",
                category: ScenicSpotCategory.Trailer,
                spawnPointGuid: 1602078263715651808L,
                chunkGuid: 0L,
                x: 519.0f, y: 117.0f, z: 425.0f, rotation: 0.7000f),

            new ScenicSpotDefinition(
                id: "trailer_sacrament_ellsworth",
                displayName: "预告片·圣礼城艾尔斯沃思演讲",
                assetName: "launcherSacramentEllsworthSpeechCinematic",
                category: ScenicSpotCategory.Trailer,
                spawnPointGuid: 4365539105954170327L,
                chunkGuid: 0L,
                x: 234.0f, y: 62.0f, z: 215.0f, rotation: 0.0f),
        };

        public static readonly SandboxNpcPreset[] NpcPresets =
        {
            new SandboxNpcPreset("dummy_base", "训练木桩（标准）", "npcDummyBase", NpcDummyBaseGuid, isFriendly: false),
            new SandboxNpcPreset("dummy_unarmed", "训练木桩（空手）", "npcDummyUnarmed", NpcDummyUnarmedGuid, isFriendly: false),
            new SandboxNpcPreset("npc_santa", "隐藏调试商人（Santa）", "npcSanta", NpcSantaGuid, isFriendly: true),
        };

        public static ScenicSpotDefinition GetSafeReturnSpot() => ScenicSpots[0];

        public static bool TryFindSpot(string id, out ScenicSpotDefinition spot)
        {
            if (!string.IsNullOrEmpty(id))
            {
                for (int i = 0; i < ScenicSpots.Length; i++)
                {
                    if (string.Equals(ScenicSpots[i].Id, id, StringComparison.Ordinal))
                    {
                        spot = ScenicSpots[i];
                        return true;
                    }
                }
            }
            spot = default;
            return false;
        }

        public static bool ValidateScenicSpot(ScenicSpotDefinition spot, out string error)
        {
            if (string.IsNullOrWhiteSpace(spot.Id))
            {
                error = "Scenic spot id is empty.";
                return false;
            }
            if (string.IsNullOrWhiteSpace(spot.DisplayName))
            {
                error = "Scenic spot display name is empty for " + spot.Id;
                return false;
            }
            if (spot.SpawnPointGuid < 0)
            {
                error = "Scenic spot SpawnPointGuid cannot be negative for " + spot.Id;
                return false;
            }
            if (spot.SpawnPointGuid == 0 && (!spot.HasChunkBounds || spot.ChunkGuid <= 0))
            {
                error = "Scenic spot without SpawnPointGuid must declare verified positive ChunkGuid + chunk bounds for " + spot.Id;
                return false;
            }
            if (!float.IsFinite(spot.X) || !float.IsFinite(spot.Y) || !float.IsFinite(spot.Z) || !float.IsFinite(spot.Rotation))
            {
                error = "Scenic spot coordinates must be finite for " + spot.Id;
                return false;
            }
            if (MathF.Abs(spot.X) > 10000f || MathF.Abs(spot.Y) > 5000f || MathF.Abs(spot.Z) > 10000f)
            {
                error = "Scenic spot coordinates out of plausible world bounds for " + spot.Id;
                return false;
            }
            if (spot.HasChunkBounds)
            {
                if (spot.ChunkGuid <= 0)
                {
                    error = "Scenic spot ChunkGuid must be positive when chunk bounds are declared for " + spot.Id;
                    return false;
                }
                if (spot.X < spot.MinX || spot.X > spot.MaxX ||
                    spot.Y < spot.MinY || spot.Y > spot.MaxY ||
                    spot.Z < spot.MinZ || spot.Z > spot.MaxZ)
                {
                    error = "Scenic spot position lies outside its target chunk bounds for " + spot.Id;
                    return false;
                }
            }
            error = "";
            return true;
        }

        public static bool TryParseVirtualKey(string raw, out string canonicalName, out int virtualKey)
        {
            canonicalName = "";
            virtualKey = 0;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            string token = raw.Trim();
            if (NamedVirtualKeys.TryGetValue(token, out var named))
            {
                canonicalName = named.CanonicalName;
                virtualKey = named.VirtualKey;
                return true;
            }

            if (token.Length == 1)
            {
                char ch = char.ToUpperInvariant(token[0]);
                if ((ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9'))
                {
                    canonicalName = ch.ToString();
                    virtualKey = ch;
                    return true;
                }
            }

            if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                if (int.TryParse(token.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hexVk) &&
                    hexVk >= 0x08 && hexVk <= 0xFE)
                {
                    canonicalName = "0x" + hexVk.ToString("X2", CultureInfo.InvariantCulture);
                    virtualKey = hexVk;
                    return true;
                }
            }

            return false;
        }

        public static SandboxSettings NormalizeSettings(
            bool enabled,
            bool enableSandboxSpawner,
            string panelKeyRaw,
            string photoKeyRaw,
            int maxActiveSpawnsRaw,
            float spawnForwardDistanceRaw)
        {
            int sanitized = 0;

            bool panelFallback = false;
            if (!TryParseVirtualKey(panelKeyRaw, out string panelKeyName, out int panelVk))
            {
                panelKeyName = DefaultPanelKeyName;
                panelVk = DefaultPanelVirtualKey;
                panelFallback = true;
                sanitized++;
            }

            bool photoFallback = false;
            if (!TryParseVirtualKey(photoKeyRaw, out string photoKeyName, out int photoVk))
            {
                photoKeyName = DefaultPhotoKeyName;
                photoVk = DefaultPhotoVirtualKey;
                photoFallback = true;
                sanitized++;
            }

            // Prevent panel hotkey and photo hotkey from colliding.
            if (photoVk == panelVk)
            {
                photoVk = panelVk == DefaultPhotoVirtualKey ? DefaultPanelVirtualKey : DefaultPhotoVirtualKey;
                photoKeyName = photoVk == DefaultPhotoVirtualKey ? DefaultPhotoKeyName : DefaultPanelKeyName;
                photoFallback = true;
                sanitized++;
            }

            int maxSpawns = maxActiveSpawnsRaw;
            if (maxSpawns < MinActiveSpawns || maxSpawns > MaxActiveSpawnsLimit)
            {
                maxSpawns = Math.Clamp(maxSpawns, MinActiveSpawns, MaxActiveSpawnsLimit);
                sanitized++;
            }

            float spawnDist = spawnForwardDistanceRaw;
            if (!float.IsFinite(spawnDist))
            {
                spawnDist = DefaultSpawnDistance;
                sanitized++;
            }
            else if (spawnDist < MinSpawnDistance || spawnDist > MaxSpawnDistance)
            {
                spawnDist = Math.Clamp(spawnDist, MinSpawnDistance, MaxSpawnDistance);
                sanitized++;
            }

            return new SandboxSettings(
                enabled,
                enableSandboxSpawner,
                panelKeyName,
                panelVk,
                panelFallback,
                photoKeyName,
                photoVk,
                photoFallback,
                maxSpawns,
                spawnDist,
                sanitized);
        }

        public static float ClampTimeScale(float value)
        {
            if (!float.IsFinite(value)) return DefaultTimeScale;
            return Math.Clamp(value, MinTimeScale, MaxTimeScale);
        }

        public static TimeScaleEvaluation EvaluateTimeScale(
            float requestedScale,
            bool panelOpen,
            bool menuOpen,
            bool overlayBlocking,
            bool inCinematic)
        {
            if (!panelOpen)
                return new TimeScaleEvaluation(DefaultTimeScale, true, "panel-closed");
            if (menuOpen)
                return new TimeScaleEvaluation(DefaultTimeScale, true, "menu-open");
            if (overlayBlocking)
                return new TimeScaleEvaluation(DefaultTimeScale, true, "overlay-blocking");
            if (inCinematic)
                return new TimeScaleEvaluation(DefaultTimeScale, true, "in-cinematic");

            float clamped = ClampTimeScale(requestedScale);
            return new TimeScaleEvaluation(clamped, false, "active");
        }

        public static CheatRouteDecision EvaluateCheatRoute(
            bool pluginEnabled,
            bool spawnerEnabled,
            bool isOfflineSinglePlayer,
            bool isVerifiedFrame,
            int cheatEnumValue,
            long npcGuid,
            int currentActiveCount,
            int maxActiveCount)
        {
            if (!pluginEnabled)
                return new CheatRouteDecision(false, CheatRouteAction.Ignore, "plugin-disabled");
            if (!spawnerEnabled)
                return new CheatRouteDecision(false, CheatRouteAction.Ignore, "spawner-disabled");
            if (!isOfflineSinglePlayer)
                return new CheatRouteDecision(false, CheatRouteAction.Ignore, "multiplayer-blocked");
            if (!isVerifiedFrame)
                return new CheatRouteDecision(false, CheatRouteAction.Ignore, "unverified-frame");

            if (cheatEnumValue == PlayerCheatSpawnEnemy)
            {
                if (npcGuid <= 0)
                    return new CheatRouteDecision(false, CheatRouteAction.Ignore, "invalid-npc-guid");
                if (maxActiveCount <= 0 || currentActiveCount >= maxActiveCount)
                    return new CheatRouteDecision(false, CheatRouteAction.Ignore, "active-spawn-cap-reached");
                return new CheatRouteDecision(true, CheatRouteAction.SpawnEnemy, "spawn-enemy");
            }

            if (cheatEnumValue == PlayerCheatDespawnEnemies)
            {
                return new CheatRouteDecision(true, CheatRouteAction.DespawnTracked, "despawn-tracked");
            }

            if (cheatEnumValue == PlayerCheatDestroyEntity)
            {
                return new CheatRouteDecision(true, CheatRouteAction.DestroyTrackedEntity, "destroy-tracked-entity");
            }

            return new CheatRouteDecision(false, CheatRouteAction.Ignore, "cheat-not-whitelisted");
        }

        public static bool CanSpawnSandboxPreset(
            bool pluginEnabled,
            bool isOfflineSinglePlayer,
            long npcGuid,
            int currentActiveCount,
            int maxActiveCount,
            out string reason)
        {
            if (!pluginEnabled)
            {
                reason = "plugin-disabled";
                return false;
            }
            if (!isOfflineSinglePlayer)
            {
                reason = "multiplayer-blocked";
                return false;
            }
            if (npcGuid <= 0)
            {
                reason = "invalid-npc-guid";
                return false;
            }
            if (maxActiveCount <= 0 || currentActiveCount >= maxActiveCount)
            {
                reason = "active-spawn-cap-reached";
                return false;
            }
            reason = "ok";
            return true;
        }

        public static (float X, float Y, float Z) ComputeForwardSpawnPosition(
            float heroX,
            float heroY,
            float heroZ,
            float forwardX,
            float forwardZ,
            float distance,
            int spreadIndex)
        {
            float dist = float.IsFinite(distance) ? Math.Clamp(distance, MinSpawnDistance, MaxSpawnDistance) : DefaultSpawnDistance;
            float fx = float.IsFinite(forwardX) ? forwardX : 0f;
            float fz = float.IsFinite(forwardZ) ? forwardZ : 1f;
            float lenSq = fx * fx + fz * fz;
            if (lenSq < 1e-6f)
            {
                fx = 0f;
                fz = 1f;
            }
            else
            {
                float inv = 1f / MathF.Sqrt(lenSq);
                fx *= inv;
                fz *= inv;
            }

            // Slight lateral fan for repeated spawns so dummies do not stack on top of each other.
            float rx = fz;
            float rz = -fx;
            int lane = spreadIndex <= 0 ? 0 : ((spreadIndex % 2 == 1 ? 1 : -1) * ((spreadIndex + 1) / 2));
            float lateral = Math.Clamp(lane * 1.15f, -4.6f, 4.6f);

            return (
                heroX + fx * dist + rx * lateral,
                heroY + 0.15f,
                heroZ + fz * dist + rz * lateral);
        }
    }

    public sealed class KeyEdgeDetector
    {
        private readonly long _cooldownMs;
        private bool _wasDown;
        private long _lastTriggerTickMs = long.MinValue;

        public KeyEdgeDetector(long cooldownMs)
        {
            _cooldownMs = cooldownMs < 0 ? 0 : cooldownMs;
        }

        public bool Update(bool keyDown, bool isFocused, long nowTickMs)
        {
            if (!isFocused)
            {
                _wasDown = keyDown;
                return false;
            }

            bool risingEdge = keyDown && !_wasDown;
            _wasDown = keyDown;
            if (!risingEdge) return false;

            if (_lastTriggerTickMs != long.MinValue && nowTickMs - _lastTriggerTickMs < _cooldownMs)
            {
                return false;
            }

            _lastTriggerTickMs = nowTickMs;
            return true;
        }

        public void Reset()
        {
            _wasDown = false;
            _lastTriggerTickMs = long.MinValue;
        }
    }

    public static class SandboxBuildGuardPolicy
    {
        private static readonly Regex BuildIdPattern = new Regex("\"buildid\"\\s+\"([0-9]+)\"", RegexOptions.CultureInvariant);

        public static string ParseSteamBuildId(string manifestText)
        {
            if (string.IsNullOrEmpty(manifestText)) return "";
            Match match = BuildIdPattern.Match(manifestText);
            return match.Success ? match.Groups[1].Value : "";
        }

        public static bool Validate(string buildId, long gameAssemblySize, long metadataSize, out string error)
        {
            if (!string.Equals(buildId, SandboxToolsPolicy.ExpectedSteamBuildId, StringComparison.Ordinal))
            {
                error = "Steam build mismatch: expected " + SandboxToolsPolicy.ExpectedSteamBuildId + ", got '" + (buildId ?? "") + "'.";
                return false;
            }

            if (gameAssemblySize != SandboxToolsPolicy.ExpectedGameAssemblySize)
            {
                error = "Unexpected GameAssembly.dll size for build " + SandboxToolsPolicy.ExpectedSteamBuildId + ": " + gameAssemblySize + ".";
                return false;
            }

            if (metadataSize != SandboxToolsPolicy.ExpectedMetadataSize)
            {
                error = "Unexpected global-metadata.dat size for build " + SandboxToolsPolicy.ExpectedSteamBuildId + ": " + metadataSize + ".";
                return false;
            }

            error = "";
            return true;
        }
    }
}
