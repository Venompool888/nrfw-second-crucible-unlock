namespace Survival
{
    public sealed class SurvivalHookSpec
    {
        public readonly string Assembly;
        public readonly string Type;
        public readonly string Method;
        public readonly string ReturnType;
        public readonly string[] Parameters;
        public readonly bool IsStatic;
        public readonly string Prefix;
        public readonly string Postfix;

        public SurvivalHookSpec(
            string assembly,
            string type,
            string method,
            string returnType,
            string[] parameters,
            bool isStatic,
            string prefix,
            string postfix)
        {
            Assembly = assembly;
            Type = type;
            Method = method;
            ReturnType = returnType;
            Parameters = parameters;
            IsStatic = isStatic;
            Prefix = prefix;
            Postfix = postfix;
        }
    }

    public readonly struct SurvivalFieldLayoutSpec
    {
        public readonly string Assembly;
        public readonly string Type;
        public readonly string Field;
        public readonly string FieldType;
        public readonly int Offset;

        public SurvivalFieldLayoutSpec(string assembly, string type, string field, string fieldType, int offset)
        {
            Assembly = assembly;
            Type = type;
            Field = field;
            FieldType = fieldType;
            Offset = offset;
        }
    }

    public readonly struct SurvivalApiMethodSpec
    {
        public readonly string Assembly;
        public readonly string Type;
        public readonly string Method;
        public readonly string ReturnType;
        public readonly string[] Parameters;
        public readonly bool IsStatic;

        public SurvivalApiMethodSpec(string assembly, string type, string method, string returnType, string[] parameters, bool isStatic)
        {
            Assembly = assembly;
            Type = type;
            Method = method;
            ReturnType = returnType;
            Parameters = parameters;
            IsStatic = isStatic;
        }
    }

    // Shared declarative plan consumed by both SurvivalMod and tools/SurvivalHookAudit.
    public static class SurvivalHookPlan
    {
        public const string QuantumAssembly = "Il2Cppmoon.quantum.forsaken";
        public const string QuantumEngineAssembly = "Il2CppQuantum.Engine";
        public const string QuantumDeterministicAssembly = "Il2CppQuantum.Deterministic";
        public const string ForsakenAssembly = "Il2Cpp__forsaken";

        public static readonly SurvivalHookSpec[] Hooks =
        {
            new SurvivalHookSpec(ForsakenAssembly, "Il2Cppframeworks.session.Session", "DestroyAsync", "Void", new[] { "System.Boolean" }, false, null, "AfterSessionDestroy"),
            new SurvivalHookSpec(
                ForsakenAssembly,
                "Il2Cppframeworks.session.Session",
                "CreateRuntimeConfig",
                "Il2CppQuantum.RuntimeConfig",
                new[] { "Il2CppQuantum.RealmContents" },
                isStatic: false,
                prefix: null,
                postfix: "AfterCreateRuntimeConfig"),
            new SurvivalHookSpec(
                QuantumAssembly,
                "Il2CppQuantum.SystemSetup",
                "CreateSystems",
                "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>",
                new[] { "Il2CppQuantum.RuntimeConfig", "Il2CppQuantum.SimulationConfig" },
                isStatic: true,
                prefix: null,
                postfix: "AfterCreateSystems"),
            new SurvivalHookSpec(
                ForsakenAssembly,
                "Il2CppMoon.Forsaken.Survival.SurvivalModeAPI",
                "IsSurvivalModeActive",
                "System.Boolean",
                System.Array.Empty<string>(),
                isStatic: true,
                prefix: null,
                postfix: "AfterIsSurvivalModeActiveNoArg"),
            new SurvivalHookSpec(
                ForsakenAssembly,
                "Il2CppMoon.Forsaken.Survival.SurvivalModeAPI",
                "IsSurvivalModeActive",
                "System.Boolean",
                new[] { "Il2CppQuantum.Frame" },
                isStatic: true,
                prefix: null,
                postfix: "AfterIsSurvivalModeActiveFrame"),
            new SurvivalHookSpec(ForsakenAssembly, "Il2CppMoon.Forsaken.Survival.SurvivalModeConfig", "get_Instance",
                "Il2CppMoon.Forsaken.Survival.SurvivalModeConfig", System.Array.Empty<string>(), true, null, "AfterGetSurvivalConfig"),
            new SurvivalHookSpec(
                QuantumAssembly,
                "Il2CppQuantum.EndOfFrameSystem",
                "Update",
                "Void",
                new[] { "Il2CppQuantum.Frame" },
                isStatic: false,
                prefix: null,
                postfix: "AfterEndOfFrame"),
            new SurvivalHookSpec(
                QuantumAssembly,
                "Il2CppQuantum.SurvivalHungerSystem",
                "Quantum_ISignalOnPlayerDied_OnPlayerDied",
                "Void",
                new[]
                {
                    "Il2CppQuantum.Frame",
                    "Il2CppQuantum.EntityRef",
                    "Il2CppQuantum.Damage",
                    "Il2CppQuantum.DamageResponse",
                    "System.Int32",
                },
                isStatic: false,
                prefix: null,
                postfix: "AfterSurvivalPlayerDied"),
        };

        public static readonly SurvivalFieldLayoutSpec[] NativeLayouts =
        {
            new SurvivalFieldLayoutSpec(QuantumAssembly, "Il2CppQuantum.SurvivalHungerComponent", "IsInitialized", "Il2CppQuantum.QBoolean", 0x00),
            new SurvivalFieldLayoutSpec(QuantumAssembly, "Il2CppQuantum.SurvivalHungerComponent", "ActivityMultiplier", "Il2CppPhoton.Deterministic.FP", 0x08),
            new SurvivalFieldLayoutSpec(QuantumAssembly, "Il2CppQuantum.SurvivalHungerComponent", "LastUpdateTime", "Il2CppPhoton.Deterministic.FP", 0x10),
            new SurvivalFieldLayoutSpec(QuantumAssembly, "Il2CppQuantum.SurvivalHungerComponent", "MaxSurvivalHunger", "Il2CppPhoton.Deterministic.FP", 0x18),
            new SurvivalFieldLayoutSpec(QuantumAssembly, "Il2CppQuantum.SurvivalHungerComponent", "SurvivalHunger", "Il2CppPhoton.Deterministic.FP", 0x20),
            new SurvivalFieldLayoutSpec(QuantumDeterministicAssembly, "Il2CppPhoton.Deterministic.FP", "RawValue", "System.Int64", 0x00),
            new SurvivalFieldLayoutSpec(QuantumEngineAssembly, "Il2CppQuantum.QBoolean", "Value", "System.Int32", 0x00),
            new SurvivalFieldLayoutSpec(QuantumEngineAssembly, "Il2CppQuantum.EntityRef", "Raw", "System.UInt64", 0x00),
        };

        public static readonly SurvivalApiMethodSpec[] RequiredApiMethods =
        {
            new SurvivalApiMethodSpec(ForsakenAssembly, "Il2Cppframeworks.session.Session", "get_Game", "Il2CppQuantum.MoonQuantumGame", System.Array.Empty<string>(), false),
            new SurvivalApiMethodSpec(ForsakenAssembly, "Il2CppMoon.TheLoop.ViewFrame", "GetQtn", "Il2CppQuantum.Frame", System.Array.Empty<string>(), false),
            new SurvivalApiMethodSpec(QuantumEngineAssembly, "Il2CppQuantum.Core.FrameBase", "Exists", "System.Boolean", new[]{"Il2CppQuantum.EntityRef"}, false),
            new SurvivalApiMethodSpec("UnityEngine.CoreModule", "UnityEngine.Object", "Instantiate", "UnityEngine.Object", new[]{"UnityEngine.Object"}, true),
            new SurvivalApiMethodSpec(
                ForsakenAssembly,
                "Il2CppMoon.Forsaken.Survival.SurvivalModeAPI",
                "InitializeSurvivalMode",
                "Void",
                new[] { "Il2CppQuantum.Frame" },
                isStatic: true),
            new SurvivalApiMethodSpec(
                ForsakenAssembly,
                "Il2CppMoon.Forsaken.Survival.SurvivalModeConfig",
                "get_Instance",
                "Il2CppMoon.Forsaken.Survival.SurvivalModeConfig",
                System.Array.Empty<string>(),
                isStatic: true),
            new SurvivalApiMethodSpec(
                ForsakenAssembly,
                "Il2Cpp.MenuSelector",
                "TryPatchSurvivalCraftingEntry",
                "Void",
                System.Array.Empty<string>(),
                isStatic: false),
            new SurvivalApiMethodSpec(
                ForsakenAssembly,
                "Il2Cpp.MenuSelector",
                "ShowSurvivalCrafting",
                "Void",
                System.Array.Empty<string>(),
                isStatic: false),
            new SurvivalApiMethodSpec(
                QuantumAssembly,
                "Il2CppQuantum.StreamingAPI",
                "GetNodeContainingEntity",
                "Il2CppQuantum.StreamingGraph.RuntimeStreamingNode",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.StreamingNodeKind" },
                isStatic: true),
            new SurvivalApiMethodSpec(
                QuantumAssembly,
                "Il2CppQuantum.PlagueSystem",
                "GetDangerLevelForNode",
                "System.Int32",
                new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.StreamingGraph.RuntimeStreamingNode" },
                isStatic: false),
            new SurvivalApiMethodSpec(
                QuantumEngineAssembly,
                "Il2CppQuantum.ComponentTypeId",
                "GetComponentIndex",
                "System.Int32",
                new[] { "System.String" },
                isStatic: true),
            new SurvivalApiMethodSpec(
                QuantumAssembly,
                "Il2CppQuantum.SurvivalProgressionSystem",
                "Update",
                "Void",
                new[] { "Il2CppQuantum.Frame" },
                isStatic: false),
            new SurvivalApiMethodSpec(
                QuantumAssembly,
                "Il2CppQuantum.SurvivalQuestProgressionSystem",
                "Update",
                "Void",
                new[] { "Il2CppQuantum.Frame" },
                isStatic: false),
            new SurvivalApiMethodSpec(
                QuantumAssembly,
                "Il2CppQuantum.SurvivalFoodConsumptionSystem",
                "Update",
                "Void",
                new[] { "Il2CppQuantum.Frame" },
                isStatic: false),
            new SurvivalApiMethodSpec(
                QuantumAssembly,
                "Il2CppQuantum.SurvivalSpawnFilterSystem",
                "Update",
                "Void",
                new[] { "Il2CppQuantum.Frame" },
                isStatic: false),
        };

        public static readonly string[] RequiredRuntimeConfigUserProperties =
        {
            "SurvivalEnabled",
            "SurvivalDropInventoryOnDeath",
            "SurvivalOneChanceDeathBag",
            "SurvivalRespawnHungerRefillFraction",
            "SurvivalHungerCapacity",
            "SurvivalHungerDecayPerSecond",
            "SurvivalCombatMultiplier",
            "SurvivalMovementMultiplier",
            "SurvivalRestingMultiplier",
            "SurvivalStarvationThresholdPoints",
            "SurvivalStarvationDamagePerSecond",
            "SurvivalPlacementPrecision",
            "SurvivalAutoOpenStoryTimelines",
            "SurvivalAmbienceStarterFirstVisit",
            "SurvivalProgressAdjustDanger",
            "SurvivalProgressUpdateSeconds",
            "SurvivalProgressFullRampMinutes",
            "SurvivalProgressMaxDangerBump",
            "SurvivalFactionProgressionEnabled",
            "SurvivalFactionRotationMinutes",
            "SurvivalFactionRotateOnlyWhenFogged",
            "SurvivalDisableSafeHavens",
            "SurvivalFirstVisitMaxFactionFlags",
            "SurvivalQuestBasedProgressionEnabled",
            "SurvivalQuestThresholds",
            "SurvivalQuestStateProgressionEnabled",
            "SurvivalQuestStateThresholds",
            "SurvivalDebugLogs",
        };
    }
}
