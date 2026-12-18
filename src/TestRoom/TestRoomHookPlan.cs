using System;
using System.Collections.Generic;

namespace TestRoom
{
    internal readonly struct TestRoomCallbackParamSpec
    {
        public string Name { get; }
        public string Type { get; }
        public bool IsByRef { get; }

        public TestRoomCallbackParamSpec(string name, string type, bool isByRef = false)
        {
            Name = name;
            Type = type;
            IsByRef = isByRef;
        }
    }

    internal sealed class TestRoomCallbackContract
    {
        public string OwnerType { get; }
        public string CallbackName { get; }
        public bool IsPrefix { get; }
        public string ReturnType { get; }
        public TestRoomCallbackParamSpec[] RequiredParams { get; }

        public TestRoomCallbackContract(
            string ownerType,
            string callbackName,
            bool isPrefix,
            string returnType,
            TestRoomCallbackParamSpec[] requiredParams)
        {
            OwnerType = ownerType;
            CallbackName = callbackName;
            IsPrefix = isPrefix;
            ReturnType = returnType;
            RequiredParams = requiredParams ?? Array.Empty<TestRoomCallbackParamSpec>();
        }
    }
    internal readonly struct TestRoomHookSpec
    {
        public string Assembly { get; }
        public string Type { get; }
        public string Method { get; }
        public string ReturnType { get; }
        public string[] Args { get; }
        public bool IsStatic { get; }
        public string OwnerType { get; }
        public string Prefix { get; }
        public string Postfix { get; }
        public bool Required { get; }

        public TestRoomHookSpec(
            string assembly,
            string type,
            string method,
            string returnType,
            string[] args,
            bool isStatic,
            string ownerType,
            string prefix,
            string postfix,
            bool required = true)
        {
            Assembly = assembly;
            Type = type;
            Method = method;
            ReturnType = returnType;
            Args = args ?? Array.Empty<string>();
            IsStatic = isStatic;
            OwnerType = ownerType;
            Prefix = prefix;
            Postfix = postfix;
            Required = required;
        }
    }

    internal readonly struct TestRoomApiDependencySpec
    {
        public string Assembly { get; }
        public string Type { get; }
        public string Method { get; }
        public string ReturnType { get; }
        public string[] Args { get; }
        public bool IsStatic { get; }

        public TestRoomApiDependencySpec(
            string assembly,
            string type,
            string method,
            string returnType,
            string[] args,
            bool isStatic)
        {
            Assembly = assembly;
            Type = type;
            Method = method;
            ReturnType = returnType;
            Args = args ?? Array.Empty<string>();
            IsStatic = isStatic;
        }
    }

    internal static class TestRoomHookPlan
    {
        // All hook targets verified UNIQUE RVAs in Build 22928553 MethodAddressToToken.db.
        public static readonly TestRoomHookSpec[] Hooks =
        {
            new TestRoomHookSpec(
                "Il2Cpp__forsaken",
                "Il2CppMoon.Forsaken.FastTravelMenuScreen",
                "SetupWhisperListCallback",
                "Void",
                new[]
                {
                    "Il2CppQuantum.PureId",
                    "Il2CppSystem.Collections.Generic.Dictionary<Il2CppQuantum.PureId, System.Boolean>",
                    "Il2CppSystem.Collections.Generic.List<Il2CppQuantum.AssetRefHouseData>",
                },
                isStatic: false,
                ownerType: "TestRoom.TestRoomMenuHook",
                prefix: "BeforeSetupWhisperListCallback",
                postfix: "AfterSetupWhisperListCallback"),

            new TestRoomHookSpec(
                "Il2Cpp__forsaken",
                "Il2CppMoon.Forsaken.FastTravelMenuScreen",
                "SetCategory",
                "Void",
                new[] { "System.Int64", "System.Boolean" },
                isStatic: false,
                ownerType: "TestRoom.TestRoomMenuHook",
                prefix: "BeforeSetCategory",
                postfix: "AfterSetCategory"),

            new TestRoomHookSpec(
                "Il2Cpp__forsaken",
                "Il2CppMoon.Forsaken.FastTravelMenuScreen",
                "UpdateWhisperPreview",
                "Void",
                new[] { "Il2CppMoon.Forsaken.FastTravelMenuScreen+FastTravelLocationInfo" },
                isStatic: false,
                ownerType: "TestRoom.TestRoomMenuHook",
                prefix: "BeforeUpdateWhisperPreview",
                postfix: null),

            new TestRoomHookSpec(
                "Il2Cpp__forsaken",
                "Il2CppMoon.Forsaken.FastTravelMenuScreen",
                "Teleport",
                "Void",
                new[] { "Il2CppMoon.Forsaken.FastTravelMenuScreen+FastTravelLocationButton" },
                isStatic: false,
                ownerType: "TestRoom.TestRoomMenuHook",
                prefix: "BeforeTeleport",
                postfix: null),

            new TestRoomHookSpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.SystemSetup",
                "CreateSystems",
                "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppQuantum.SystemBase>",
                new[] { "Il2CppQuantum.RuntimeConfig", "Il2CppQuantum.SimulationConfig" },
                isStatic: true,
                ownerType: "TestRoom.TestRoomSimulation",
                prefix: null,
                postfix: "AfterCreateSystems"),

            new TestRoomHookSpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.EndOfFrameSystem",
                "Update",
                "Void",
                new[] { "Il2CppQuantum.Frame" },
                isStatic: false,
                ownerType: "TestRoom.TestRoomSimulation",
                prefix: null,
                postfix: "AfterEndOfFrame"),

            new TestRoomHookSpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.GameSaveData",
                "StoreEntitySaveData",
                "Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.AssetGuid" },
                isStatic: false,
                ownerType: "TestRoom.TestRoomSimulation",
                prefix: "BeforeStoreEntitySaveData",
                postfix: null),
        };

        public static readonly TestRoomApiDependencySpec[] ApiDependencies =
        {
            new TestRoomApiDependencySpec(
                "Il2Cpp__forsaken",
                "Il2CppMoon.Forsaken.FastTravelMenuScreen",
                "CloseCompletely",
                "Void",
                Array.Empty<string>(),
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2Cpp__forsaken",
                "Il2CppMoon.Forsaken.FastTravelMenuScreen",
                "ForceLayoutRebuild",
                "Void",
                Array.Empty<string>(),
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.TeleportAPI",
                "TeleportToSpawnPoint",
                "Void",
                new[]
                {
                    "Il2CppQuantum.Frame",
                    "Il2CppQuantum.PlayerRef",
                    "Il2CppQuantum.AssetRefWorldSpawnPointData",
                    "System.String",
                    "Il2CppQuantum.HeroResetFlags",
                    "System.Boolean",
                    "System.Int32",
                    "System.Boolean",
                },
                isStatic: true),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.TeleportAPI",
                "TeleportToPosition",
                "Void",
                new[]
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
                },
                isStatic: true),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.SpawningAPI",
                "SpawnEntity",
                "Il2CppQuantum.EntityRef",
                new[]
                {
                    "Il2CppQuantum.Frame",
                    "Il2CppQuantum.AssetRefNpcData",
                    "Il2CppPhoton.Deterministic.FPVector3",
                    "Il2CppPhoton.Deterministic.FP",
                    "Il2CppQuantum.EntityRef",
                    "Il2CppQuantum.EnemyDifficulty",
                },
                isStatic: true),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.NavMeshAPI",
                "GetActiveNavMeshFor",
                "Il2CppQuantum.RuntimeNavigationData",
                new[] { "Il2CppQuantum.Frame", "Il2CppPhoton.Deterministic.FPVector3", "System.Boolean" },
                isStatic: true),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.AttachmentAPI",
                "TryResolveNavDataAttachment",
                "Il2CppQuantum.RuntimeNavigationData",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" },
                isStatic: true),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.PhysicsFlagsComponent",
                "SetEnable",
                "Void",
                new[] { "Il2CppQuantum.Frame", "System.Boolean" },
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.PhysicsComponent",
                "Init",
                "Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.PhysicsShapeConfig&", "System.Int32", "System.Boolean", "System.Boolean" },
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.PhysicsComponent",
                "UpdateInStaticBroadphase",
                "Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "System.Boolean" },
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.PhysicsComponent",
                "RemoveFromStaticBP",
                "Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" },
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.PhysicsComponent",
                "IsCorrectlyInitialized",
                "System.Boolean",
                new[] { "Il2CppQuantum.Frame" },
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.AiUtils",
                "ExistsAlive",
                "System.Boolean",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" },
                isStatic: true),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.EntityRefExtensions",
                "ExistsAndNotPendingDestruction",
                "System.Boolean",
                new[] { "Il2CppQuantum.EntityRef", "Il2CppQuantum.Frame" },
                isStatic: true),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.PhysicsFlagsComponent",
                "Disable",
                "Void",
                new[] { "Il2CppQuantum.Frame" },
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.StreamingAPI",
                "FindStreamingNode",
                "Il2CppQuantum.StreamingGraph.RuntimeStreamingNode",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.AssetGuid" },
                isStatic: true),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.StreamingAPI",
                "FindStreamingNodeScopeEntity",
                "Il2CppQuantum.EntityRef",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.StreamingGraph.RuntimeStreamingNode" },
                isStatic: true),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.SpawningAPI",
                "SnapPositionToGround",
                "Il2CppPhoton.Deterministic.FPVector3",
                new[] { "Il2CppQuantum.Frame", "Il2CppPhoton.Deterministic.FPVector3" },
                isStatic: true),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.SpawningAPI",
                "AddDespawnOnCulledComponent",
                "Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" },
                isStatic: true),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.TeleportAPI",
                "IsTeleporting",
                "System.Boolean",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.PlayerRef" },
                isStatic: true),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.StreamingAPI",
                "FindScopeEntityForChunkContainingEntity",
                "Il2CppQuantum.EntityRef",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" },
                isStatic: true),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.Frame",
                "TryGetPlayerRef",
                "System.Boolean",
                new[] { "Il2CppQuantum.EntityRef", "Il2CppQuantum.PlayerRef&" },
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2CppQuantum.Engine",
                "Il2CppQuantum.Core.FrameBase",
                "Create",
                "Il2CppQuantum.EntityRef",
                Array.Empty<string>(),
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2CppQuantum.Engine",
                "Il2CppQuantum.Core.FrameBase",
                "Exists",
                "System.Boolean",
                new[] { "Il2CppQuantum.EntityRef" },
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.Frame",
                "Destroy",
                "Il2CppQuantum.DestroyResult",
                new[] { "Il2CppQuantum.EntityRef" },
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.RuntimeConfigUserData",
                "get_SurvivalEnabled",
                "Il2CppQuantum.QBoolean",
                Array.Empty<string>(),
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2Cppmoon.quantum.forsaken",
                "Il2CppQuantum.FocusComponent",
                "RestoreFull",
                "Void",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef" },
                isStatic: false),

            new TestRoomApiDependencySpec(
                "UnityEngine.CoreModule",
                "UnityEngine.Texture2D",
                "SetPixels32",
                "Void",
                new[] { "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<UnityEngine.Color32>" },
                isStatic: false),

            new TestRoomApiDependencySpec(
                "Il2CppQuantum.Engine",
                "Il2CppQuantum.Core.FrameBase",
                "GetAllEntityRefs",
                "Void",
                new[] { "Il2CppSystem.Collections.Generic.List<Il2CppQuantum.EntityRef>" },
                isStatic: false),
        };

        // R21-P2-04: Explicit required callback contracts separating Harmony interceptor signatures from native targets.
        public static readonly TestRoomCallbackContract[] CallbackContracts =
        {
            new TestRoomCallbackContract(
                "TestRoom.TestRoomMenuHook",
                "BeforeSetupWhisperListCallback",
                isPrefix: true,
                returnType: "Void",
                new[]
                {
                    new TestRoomCallbackParamSpec("__instance", "Il2CppMoon.Forsaken.FastTravelMenuScreen"),
                    new TestRoomCallbackParamSpec("__0", "Il2CppQuantum.PureId"),
                    new TestRoomCallbackParamSpec("__1", "Il2CppSystem.Collections.Generic.Dictionary<Il2CppQuantum.PureId, System.Boolean>"),
                    new TestRoomCallbackParamSpec("__2", "Il2CppSystem.Collections.Generic.List<Il2CppQuantum.AssetRefHouseData>"),
                }),
            new TestRoomCallbackContract(
                "TestRoom.TestRoomMenuHook",
                "AfterSetupWhisperListCallback",
                isPrefix: false,
                returnType: "Void",
                new[]
                {
                    new TestRoomCallbackParamSpec("__instance", "Il2CppMoon.Forsaken.FastTravelMenuScreen"),
                    new TestRoomCallbackParamSpec("__0", "Il2CppQuantum.PureId"),
                    new TestRoomCallbackParamSpec("__1", "Il2CppSystem.Collections.Generic.Dictionary<Il2CppQuantum.PureId, System.Boolean>"),
                    new TestRoomCallbackParamSpec("__2", "Il2CppSystem.Collections.Generic.List<Il2CppQuantum.AssetRefHouseData>"),
                }),
            new TestRoomCallbackContract(
                "TestRoom.TestRoomMenuHook",
                "BeforeSetCategory",
                isPrefix: true,
                returnType: "Void",
                new[]
                {
                    new TestRoomCallbackParamSpec("__instance", "Il2CppMoon.Forsaken.FastTravelMenuScreen"),
                    new TestRoomCallbackParamSpec("__0", "System.Int64"),
                    new TestRoomCallbackParamSpec("__1", "System.Boolean"),
                }),
            new TestRoomCallbackContract(
                "TestRoom.TestRoomMenuHook",
                "AfterSetCategory",
                isPrefix: false,
                returnType: "Void",
                new[]
                {
                    new TestRoomCallbackParamSpec("__instance", "Il2CppMoon.Forsaken.FastTravelMenuScreen"),
                    new TestRoomCallbackParamSpec("__0", "System.Int64"),
                    new TestRoomCallbackParamSpec("__1", "System.Boolean"),
                }),
            new TestRoomCallbackContract(
                "TestRoom.TestRoomMenuHook",
                "BeforeUpdateWhisperPreview",
                isPrefix: true,
                returnType: "System.Boolean",
                new[]
                {
                    new TestRoomCallbackParamSpec("__instance", "Il2CppMoon.Forsaken.FastTravelMenuScreen"),
                    new TestRoomCallbackParamSpec("__0", "Il2CppMoon.Forsaken.FastTravelMenuScreen+FastTravelLocationInfo"),
                }),
            new TestRoomCallbackContract(
                "TestRoom.TestRoomMenuHook",
                "BeforeTeleport",
                isPrefix: true,
                returnType: "System.Boolean",
                new[]
                {
                    new TestRoomCallbackParamSpec("__instance", "Il2CppMoon.Forsaken.FastTravelMenuScreen"),
                    new TestRoomCallbackParamSpec("__0", "Il2CppMoon.Forsaken.FastTravelMenuScreen+FastTravelLocationButton"),
                }),
            new TestRoomCallbackContract(
                "TestRoom.TestRoomSimulation",
                "AfterCreateSystems",
                isPrefix: false,
                returnType: "Void",
                new[]
                {
                    new TestRoomCallbackParamSpec("__result", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppQuantum.SystemBase>", isByRef: true),
                }),
            new TestRoomCallbackContract(
                "TestRoom.TestRoomSimulation",
                "AfterEndOfFrame",
                isPrefix: false,
                returnType: "Void",
                new[]
                {
                    new TestRoomCallbackParamSpec("__0", "Il2CppQuantum.Frame"),
                }),
            new TestRoomCallbackContract(
                "TestRoom.TestRoomSimulation",
                "BeforeStoreEntitySaveData",
                isPrefix: true,
                returnType: "System.Boolean",
                new[]
                {
                    new TestRoomCallbackParamSpec("__0", "Il2CppQuantum.Frame"),
                    new TestRoomCallbackParamSpec("__1", "Il2CppQuantum.EntityRef"),
                    new TestRoomCallbackParamSpec("__2", "Il2CppQuantum.AssetGuid"),
                }),
        };

        public static bool ValidateCallbackContract(
            TestRoomCallbackContract contract,
            string actualReturnType,
            IReadOnlyList<(string Name, string Type)> actualParams,
            out string failureReason)
        {
            if (contract == null)
            {
                failureReason = "null-contract";
                return false;
            }
            if (!string.Equals(actualReturnType, contract.ReturnType, StringComparison.Ordinal))
            {
                failureReason = $"return-type-mismatch(actual={actualReturnType}, expected={contract.ReturnType})";
                return false;
            }

            var actualList = actualParams ?? Array.Empty<(string Name, string Type)>();
            var seenNames = new HashSet<string>(StringComparer.Ordinal);
            var actualByName = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < actualList.Count; i++)
            {
                string name = actualList[i].Name ?? "";
                if (!seenNames.Add(name))
                {
                    failureReason = $"duplicate-param-name({name})";
                    return false;
                }
                actualByName[name] = actualList[i].Type ?? "";
            }

            for (int i = 0; i < contract.RequiredParams.Length; i++)
            {
                TestRoomCallbackParamSpec req = contract.RequiredParams[i];
                if (!actualByName.TryGetValue(req.Name, out string actualType))
                {
                    failureReason = $"missing-required-param({req.Name})";
                    return false;
                }
                string expectedType = req.IsByRef ? req.Type + "&" : req.Type;
                if (!string.Equals(actualType, expectedType, StringComparison.Ordinal))
                {
                    failureReason = $"param-type-mismatch({req.Name}: actual={actualType}, expected={expectedType})";
                    return false;
                }
            }

            if (actualList.Count != contract.RequiredParams.Length)
            {
                failureReason = $"unexpected-param-count(actual={actualList.Count}, expected={contract.RequiredParams.Length})";
                return false;
            }

            failureReason = "";
            return true;
        }

        // R22-P2-05: Enforce a strict 1-to-1 bijection between declared Harmony hooks (prefix/postfix) and CallbackContracts.
        public static bool ValidateHookContractCompleteness(
            IReadOnlyList<TestRoomHookSpec> hooks,
            IReadOnlyList<TestRoomCallbackContract> contracts,
            out string failureReason)
        {
            if (hooks == null || contracts == null || hooks.Count == 0 || contracts.Count == 0)
            {
                failureReason = "null-or-empty-hooks-or-contracts";
                return false;
            }

            var contractsByKey = new Dictionary<(string Owner, string Name, bool IsPrefix), bool>();
            for (int i = 0; i < contracts.Count; i++)
            {
                TestRoomCallbackContract c = contracts[i];
                if (c == null || string.IsNullOrEmpty(c.OwnerType) || string.IsNullOrEmpty(c.CallbackName))
                {
                    failureReason = "invalid-contract-entry";
                    return false;
                }
                var key = (c.OwnerType, c.CallbackName, c.IsPrefix);
                if (contractsByKey.ContainsKey(key))
                {
                    failureReason = $"duplicate-contract({c.OwnerType}.{c.CallbackName}, prefix={c.IsPrefix})";
                    return false;
                }
                contractsByKey[key] = false;
            }

            for (int i = 0; i < hooks.Count; i++)
            {
                TestRoomHookSpec h = hooks[i];
                if (string.IsNullOrEmpty(h.OwnerType))
                {
                    failureReason = "invalid-hook-spec";
                    return false;
                }
                bool hasPrefix = !string.IsNullOrEmpty(h.Prefix);
                bool hasPostfix = !string.IsNullOrEmpty(h.Postfix);
                if (!hasPrefix && !hasPostfix)
                {
                    failureReason = $"hook-without-callback({h.Type}.{h.Method})";
                    return false;
                }
                if (hasPrefix)
                {
                    var key = (h.OwnerType, h.Prefix, true);
                    if (!contractsByKey.TryGetValue(key, out bool alreadyUsed))
                    {
                        failureReason = $"missing-prefix-contract({h.OwnerType}.{h.Prefix})";
                        return false;
                    }
                    if (alreadyUsed)
                    {
                        failureReason = $"duplicate-hook-consumer({h.OwnerType}.{h.Prefix}, prefix=True)";
                        return false;
                    }
                    contractsByKey[key] = true;
                }
                if (hasPostfix)
                {
                    var key = (h.OwnerType, h.Postfix, false);
                    if (!contractsByKey.TryGetValue(key, out bool alreadyUsed))
                    {
                        failureReason = $"missing-postfix-contract({h.OwnerType}.{h.Postfix})";
                        return false;
                    }
                    if (alreadyUsed)
                    {
                        failureReason = $"duplicate-hook-consumer({h.OwnerType}.{h.Postfix}, prefix=False)";
                        return false;
                    }
                    contractsByKey[key] = true;
                }
            }

            foreach (var kv in contractsByKey)
            {
                if (!kv.Value)
                {
                    failureReason = $"orphan-contract({kv.Key.Owner}.{kv.Key.Name}, prefix={kv.Key.IsPrefix})";
                    return false;
                }
            }

            failureReason = "";
            return true;
        }
    }
}
