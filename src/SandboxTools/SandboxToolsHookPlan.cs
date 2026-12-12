using System;

namespace SandboxTools
{
    public readonly struct SandboxHookSpec
    {
        public string Assembly { get; }
        public string Type { get; }
        public string Method { get; }
        public string ReturnType { get; }
        public string[] Parameters { get; }
        public bool IsStatic { get; }
        public string Prefix { get; }
        public string Postfix { get; }
        public string NativeRvaNote { get; }

        public SandboxHookSpec(
            string assembly,
            string type,
            string method,
            string returnType,
            string[] parameters,
            bool isStatic,
            string prefix,
            string postfix,
            string nativeRvaNote)
        {
            Assembly = assembly;
            Type = type;
            Method = method;
            ReturnType = returnType;
            Parameters = parameters;
            IsStatic = isStatic;
            Prefix = prefix;
            Postfix = postfix;
            NativeRvaNote = nativeRvaNote;
        }
    }

    public readonly struct SandboxMethodDependencySpec
    {
        public string Assembly { get; }
        public string Type { get; }
        public string Method { get; }
        public string ReturnType { get; }
        public string[] Parameters { get; }
        public bool IsStatic { get; }

        public SandboxMethodDependencySpec(
            string assembly,
            string type,
            string method,
            string returnType,
            string[] parameters,
            bool isStatic)
        {
            Assembly = assembly;
            Type = type;
            Method = method;
            ReturnType = returnType;
            Parameters = parameters;
            IsStatic = isStatic;
        }
    }

    public readonly struct SandboxEnumExpectation
    {
        public string Assembly { get; }
        public string EnumType { get; }
        public string FieldName { get; }
        public int ExpectedValue { get; }

        public SandboxEnumExpectation(string assembly, string enumType, string fieldName, int expectedValue)
        {
            Assembly = assembly;
            EnumType = enumType;
            FieldName = fieldName;
            ExpectedValue = expectedValue;
        }
    }

    public static class SandboxToolsHookPlan
    {
        // Native ExecuteCheatPlayerCommand (0x009D7000) is a 3-byte folded `ret 0` stub that was inlined away inside
        // CommandProcessingSystem.DispatchPlayerCommand (0x06041CB0). We MUST NOT Harmony-patch 0x009D7000 directly;
        // instead we prefix-hook live DispatchPlayerCommand (0x06041CB0) to intercept PlayerCommandIdentifier.CheatPlayerCommand (17).
        public static readonly SandboxHookSpec[] Hooks =
        {
            new SandboxHookSpec(
                assembly: "Il2Cppmoon.quantum.forsaken",
                type: "Il2CppQuantum.CommandProcessingSystem",
                method: "DispatchPlayerCommand",
                returnType: "Void",
                parameters: new[]
                {
                    "Il2CppQuantum.Frame",
                    "System.Int32",
                    "Il2CppPhoton.Deterministic.BitStream",
                    "Il2CppQuantum.FrameSerializer",
                },
                isStatic: false,
                prefix: "BeforeDispatchPlayerCommand",
                postfix: null,
                nativeRvaNote: "0x06041CB0 (live dispatcher; intercepts inlined CheatPlayerCommand 0x009D7000)"),

            new SandboxHookSpec(
                assembly: "Il2Cppmoon.quantum.forsaken",
                type: "Il2CppQuantum.EndOfFrameSystem",
                method: "Update",
                returnType: "Void",
                parameters: new[] { "Il2CppQuantum.Frame" },
                isStatic: false,
                prefix: null,
                postfix: "AfterEndOfFrame",
                nativeRvaNote: "verified simulation-thread queue drain"),

            new SandboxHookSpec(
                assembly: "Il2Cppmoon.quantum.forsaken",
                type: "Il2CppQuantum.SystemSetup",
                method: "CreateSystems",
                returnType: "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppQuantum.SystemBase>",
                parameters: new[]
                {
                    "Il2CppQuantum.RuntimeConfig",
                    "Il2CppQuantum.SimulationConfig",
                },
                isStatic: true,
                prefix: null,
                postfix: "AfterCreateSystems",
                nativeRvaNote: "0x05991000 (resets per-session sandbox tracking state)"),

            new SandboxHookSpec(
                assembly: "Il2Cpp__forsaken",
                type: "Il2CppMoon.Forsaken.PlayerCamera",
                method: "SetCameraMode",
                returnType: "Void",
                parameters: new[] { "Il2CppMoon.Forsaken.PlayerCameraMode" },
                isStatic: false,
                prefix: null,
                postfix: "AfterSetCameraMode",
                nativeRvaNote: "0x08B4C410 (tracks Gameplay <-> Debug camera transitions)"),
        };

        public static readonly SandboxMethodDependencySpec[] Dependencies =
        {
            // Module A: FootageRecordingAPI (all live methods called by clean photo & preset controls)
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.FootageRecordingAPI", "GetCurrentPreset", "Il2CppMoon.Forsaken.FootagePreset", Array.Empty<string>(), true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.FootageRecordingAPI", "SetPreset", "Il2CppMoon.Forsaken.FootagePreset", new[] { "Il2CppMoon.Forsaken.FootagePreset" }, true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.FootageRecordingAPI", "SetGameUI", "Void", new[] { "Il2CppMoon.Forsaken.FootagePreset" }, true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.FootageRecordingAPI", "SetDebugUI", "Void", new[] { "Il2CppMoon.Forsaken.FootagePreset&" }, true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.FootageRecordingAPI", "SetWatermarkEnabled", "Void", new[] { "System.Boolean" }, true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.FootageRecordingAPI", "SetShowRevision", "Void", new[] { "System.Boolean" }, true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.FootageRecordingAPI", "SetShowServerRegion", "Void", new[] { "System.Boolean" }, true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.FootageRecordingAPI", "get_Medium1080pPreset", "Il2CppMoon.Forsaken.FootagePreset", Array.Empty<string>(), true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.FootageRecordingAPI", "get_UltraQuality1080pPreset", "Il2CppMoon.Forsaken.FootagePreset", Array.Empty<string>(), true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.FootageRecordingAPI", "get_UltraQuality4kPreset", "Il2CppMoon.Forsaken.FootagePreset", Array.Empty<string>(), true),

            // Module A: PlayerCamera & Time
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerCamera", "get_All", "Il2CppSystem.Collections.Generic.List<Il2CppMoon.Forsaken.PlayerCamera>", Array.Empty<string>(), true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerCamera", "get_IsLocalPlayerCamera", "System.Boolean", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerCamera", "get_Mode", "Il2CppMoon.Forsaken.PlayerCameraMode", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerCamera", "get_Camera", "UnityEngine.Camera", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerCamera", "get_CinematicWeight", "System.Single", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerCamera", "get_m_playerControllerView", "Il2CppMoon.Forsaken.PlayerControllerView", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("UnityEngine.CoreModule", "UnityEngine.Time", "get_timeScale", "System.Single", Array.Empty<string>(), true),
            new SandboxMethodDependencySpec("UnityEngine.CoreModule", "UnityEngine.Time", "set_timeScale", "Void", new[] { "System.Single" }, true),
            new SandboxMethodDependencySpec("UnityEngine.CoreModule", "UnityEngine.Application", "get_isFocused", "System.Boolean", Array.Empty<string>(), true),

            // Module B: TeleportAPI & ViewFrame
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.TeleportAPI", "IsTeleporting", "System.Boolean", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.PlayerRef" }, true),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.TeleportAPI", "TeleportToSpawnPoint", "Void", new[]
            {
                "Il2CppQuantum.Frame",
                "Il2CppQuantum.PlayerRef",
                "Il2CppQuantum.AssetRefWorldSpawnPointData",
                "System.String",
                "Il2CppQuantum.HeroResetFlags",
                "System.Boolean",
                "System.Int32",
                "System.Boolean",
            }, true),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.TeleportAPI", "TeleportToPosition", "Void", new[]
            {
                "Il2CppQuantum.Frame",
                "Il2CppQuantum.PlayerRef",
                "Il2CppPhoton.Deterministic.FPVector3",
                "Il2CppPhoton.Deterministic.FP",
                "System.String",
                "System.Boolean",
                "System.Boolean",
                "Il2CppQuantum.HeroResetFlags",
                "Il2CppQuantum.AssetRefActionData",
                "System.Int32",
            }, true),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.TeleportAPI", "get_BaseHeroTpResetFlags", "Il2CppQuantum.HeroResetFlags", Array.Empty<string>(), true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.TheLoop.ViewFrame", "get_Active", "Il2CppMoon.TheLoop.ViewFrame", Array.Empty<string>(), true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.TheLoop.ViewFrame", "get_IsDisposed", "System.Boolean", Array.Empty<string>(), false),

            // Module C: Official Menus, EnemySelectionScreen, CheatPlayerCommand, SpawningAPI, StreamingAPI
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerUIService", "get_Instance", "Il2CppMoon.Forsaken.PlayerUIService", Array.Empty<string>(), true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerUIService", "get_PlayerMenu", "Il2Cpp.PlayerMenu", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2Cpp.PlayerMenu", "get_IsOpen", "System.Boolean", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2Cpp.PlayerMenu", "OpenEnemySelectionMenu", "Void", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2Cpp.PlayerMenu", "OpenDebugMenu", "Void", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2Cpp.PlayerMenu", "OpenQuickPlayList", "Void", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.EnemySelectionScreen", "Spawn", "Void", new[] { "Il2CppQuantum.AssetGuid", "Il2CppPhoton.Deterministic.FPVector3" }, true),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.CommandProcessingSystem", "ExecuteCheatPlayerCommand", "Void", new[] { "Il2CppQuantum.Frame", "System.Int32", "Il2CppQuantum.CheatPlayerCommand" }, false),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.CheatPlayerCommand", "SerializeCommand", "Void", new[] { "Il2CppPhoton.Deterministic.BitStream", "Il2CppQuantum.FrameSerializer" }, false),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.CheatPlayerCommand", "get_Cheat", "Il2CppQuantum.PlayerCheat", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.CheatPlayerCommand", "get_Data", "Il2CppQuantum.PlayerCheatData", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.PlayerCheatData", "get_SpawnEnemyData", "Il2CppQuantum.SpawnEnemyCheatData", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.PlayerCheatData", "get_DestroyEntityData", "Il2CppQuantum.DestroyEntityCheatData", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2CppQuantum.Deterministic", "Il2CppPhoton.Deterministic.BitStream", "get_Position", "System.Int32", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2CppQuantum.Deterministic", "Il2CppPhoton.Deterministic.BitStream", "set_Position", "Void", new[] { "System.Int32" }, false),
            new SandboxMethodDependencySpec("Il2CppQuantum.Deterministic", "Il2CppPhoton.Deterministic.BitStream", "ReadUShort", "System.UInt16", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.SpawningAPI", "SpawnEntity", "Il2CppQuantum.EntityRef", new[]
            {
                "Il2CppQuantum.Frame",
                "Il2CppQuantum.AssetRefNpcData",
                "Il2CppPhoton.Deterministic.FPVector3",
                "Il2CppPhoton.Deterministic.FP",
                "Il2CppQuantum.EntityRef",
                "Il2CppQuantum.EnemyDifficulty",
            }, true),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.SpawningAPI", "AddDespawnOnCulledComponent", "Void", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, true),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.SpawningAPI", "SnapPositionToGround", "Il2CppPhoton.Deterministic.FPVector3", new[] { "Il2CppQuantum.Frame", "Il2CppPhoton.Deterministic.FPVector3" }, true),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.StreamingAPI", "FindScopeEntityForChunkContainingEntity", "Il2CppQuantum.EntityRef", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, true),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.Frame", "TryGetPlayerRef", "System.Boolean", new[] { "Il2CppQuantum.EntityRef", "Il2CppQuantum.PlayerRef&" }, false),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.Frame", "GetPlayerHero", "Il2CppQuantum.EntityRef", new[] { "Il2CppQuantum.PlayerRef" }, false),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.Frame", "Destroy", "Il2CppQuantum.DestroyResult", new[] { "Il2CppQuantum.EntityRef" }, false),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.MoonQuantumGame", "get_IsOffline", "System.Boolean", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.TransformComponent", "get_Rotation", "Il2CppPhoton.Deterministic.FP", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.TransformComponent", "get_Forward", "Il2CppPhoton.Deterministic.FPVector3", Array.Empty<string>(), false),

            // Candidate Preflight & Solo Tracking (T-177)
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.AiUtils", "ExistsAlive", "System.Boolean", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" }, true),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.Frame", "get_InstanceDataStorage", "Il2CppQuantum.InstanceDataStorageSystem", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.Frame", "get_Context", "Il2CppQuantum.FrameContextUser", Array.Empty<string>(), false),
            new SandboxMethodDependencySpec("Il2CppQuantum.Engine", "Il2CppQuantum.DynamicAssetDB", "FindAsset", "Il2CppQuantum.AssetObject", new[] { "Il2CppQuantum.AssetGuid" }, false),
            new SandboxMethodDependencySpec("Il2CppQuantum.Engine", "Il2CppQuantum.IResourceManager", "GetAsset", "Il2CppQuantum.AssetObject", new[] { "Il2CppQuantum.AssetGuid" }, false),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.Core", "get_ResourceManager", "Il2CppQuantum.IResourceManager", Array.Empty<string>(), true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.Core", "get_AssetCtx", "Il2Cpp.IAssetWrapperResolver", Array.Empty<string>(), true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Pooling.PoolingSystem", "get_Active", "Il2CppMoon.Pooling.PoolingSystem", Array.Empty<string>(), true),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2CppMoon.Pooling.PoolingSystem", "TryResolvePrefab", "System.Boolean", new[] { "Il2CppMoon.Pooling.PooledPrefabRef", "System.Int32&" }, false),
            new SandboxMethodDependencySpec("Il2Cpp__forsaken", "Il2Cpp.RuntimeAssetResolutionContext", "TryFindWrapperImpl", "System.Boolean", new[] { "Il2CppQuantum.AssetGuid", "Il2Cpp.AssetBase&", "System.Boolean" }, false),
        };

        public static readonly SandboxEnumExpectation[] EnumExpectations =
        {
            new SandboxEnumExpectation("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerCameraMode", "Default", SandboxToolsPolicy.CameraModeDefault),
            new SandboxEnumExpectation("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerCameraMode", "Gameplay", SandboxToolsPolicy.CameraModeGameplay),
            new SandboxEnumExpectation("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerCameraMode", "Debug", SandboxToolsPolicy.CameraModeDebug),
            new SandboxEnumExpectation("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.PlayerCommandIdentifier", "CheatPlayerCommand", SandboxToolsPolicy.PlayerCommandIdCheat),
            new SandboxEnumExpectation("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.PlayerCheat", "SpawnEnemy", SandboxToolsPolicy.PlayerCheatSpawnEnemy),
            new SandboxEnumExpectation("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.PlayerCheat", "DestroyEntity", SandboxToolsPolicy.PlayerCheatDestroyEntity),
            new SandboxEnumExpectation("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.PlayerCheat", "DespawnEnemies", SandboxToolsPolicy.PlayerCheatDespawnEnemies),
            new SandboxEnumExpectation("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.EnemyDifficulty", "Normal", 2),
            new SandboxEnumExpectation("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.HeroResetFlags", "None", 0),
        };
    }
}
