using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

// Pure PE metadata audit: NEVER loads inspected game or plugin assemblies.
// Usage: DarakDualBossHookAudit <vendor/generated dir> <built NRFWDarakDualBoss.dll> [expectedVersion]
if (args.Length < 2)
    throw new ArgumentException("Usage: DarakDualBossHookAudit <vendor/generated dir> <built NRFWDarakDualBoss.dll> [expectedVersion]");

string generatedDir = args[0];
string pluginDll = args[1];
string expectedVersion = args.Length >= 3 ? args[2] : null;

var provider = new SignatureNames();
var methods = new List<(string Assembly, string Type, string Method, string Return, string[] Args, bool Static)>();
var types = new HashSet<string>();
var baseTypes = new Dictionary<string, string>();
var valueTypes = new HashSet<string>();
var explicitLayouts = new HashSet<string>();
var fieldLayouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var enumValues = new Dictionary<(string Type, string Field), int>();

string[] inspectedAssemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cpp__forsaken",
    "Il2Cpp__wwise",
    "Il2CppAK.Wwise.Unity.API",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
    "UnityEngine.UI",
    "Unity.TextMeshPro",
};

foreach (string asm in inspectedAssemblies)
{
    string path = Path.Combine(generatedDir, asm + ".dll");
    using var stream = File.OpenRead(path);
    using var pe = new PEReader(stream);
    var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        var td = r.GetTypeDefinition(th);
        string tn = provider.GetTypeFromDefinition(r, th, 0);
        types.Add(tn);
        if ((td.Attributes & System.Reflection.TypeAttributes.LayoutMask) == System.Reflection.TypeAttributes.ExplicitLayout)
            explicitLayouts.Add(tn);
        if (!td.BaseType.IsNil)
        {
            string bt = td.BaseType.Kind == HandleKind.TypeDefinition
                ? provider.GetTypeFromDefinition(r, (TypeDefinitionHandle)td.BaseType, 0)
                : td.BaseType.Kind == HandleKind.TypeReference
                    ? provider.GetTypeFromReference(r, (TypeReferenceHandle)td.BaseType, 0)
                    : "?";
            baseTypes[tn] = bt;
            if (bt == "System.ValueType" || bt == "Il2CppSystem.ValueType")
                valueTypes.Add(tn);
        }

        foreach (var mh in td.GetMethods())
        {
            var m = r.GetMethodDefinition(mh);
            var sig = m.DecodeSignature(provider, null);
            methods.Add((asm, tn, r.GetString(m.Name), sig.ReturnType, sig.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(System.Reflection.MethodAttributes.Static)));
        }

        foreach (var fh in td.GetFields())
        {
            var f = r.GetFieldDefinition(fh);
            string fn = r.GetString(f.Name);
            string ft = f.DecodeSignature(provider, null);
            fieldLayouts.Add((tn, fn, ft, f.GetOffset()));

            var dv = f.GetDefaultValue();
            if (!dv.IsNil && tn is "Il2CppQuantum.StatType" or "Il2CppQuantum.BossBattleState"
                or "Il2CppQuantum.AiControl.ConditionType" or "Il2CppQuantum.AiControl.CooldownFlags"
                or "Il2CppQuantum.SpawnPositioningType"
                or "Il2CppQuantum.SpawnOrientationType" or "Il2CppQuantum.AssetGuidType"
                or "Il2CppQuantum.PhysicsColliderType" or "Il2CppQuantum.ViewSidePickupIntegerContentsType"
                or "Il2CppQuantum.DamageSchool" or "Il2CppQuantum.MeleeAttackTaskBase+RootMotionStretchModes"
                or "Il2CppQuantum.ProjectileMode" or "Il2CppQuantum.ProjectileData+ExplodeOnHitFlags"
                or "Il2CppQuantum.DamageTargetGroup" or "Il2CppQuantum.PredictedSpawnSource"
                or "Il2Cpp.AkCurveInterpolation" or "Il2CppMoon.Forsaken.Language")
            {
                var blob = r.GetBlobReader(r.GetConstant(dv).Value);
                if (blob.Length == 4)
                    enumValues[(tn, fn)] = blob.ReadInt32();
                else if (blob.Length == 2)
                    enumValues[(tn, fn)] = blob.ReadUInt16();
                else if (blob.Length == 1)
                    enumValues[(tn, fn)] = blob.ReadByte();
            }
        }
    }
}

int CountMethod(string asm, string type, string method, string ret, string[] pArgs) =>
    methods.Count(m => m.Assembly == asm && m.Type == type && m.Method == method && m.Return == ret && m.Args.SequenceEqual(pArgs));

// 1. Negative regression check: verify metadata gate rejects wrong parameter types.
if (CountMethod("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.AiCoordinatorSystem",
    "UpdateDarakMutant", "Void", new[] { "System.Int32" }) != 0)
    throw new Exception("FAIL: metadata gate failed negative regression check.");
Console.WriteLine("PASS: metadata gate rejects mismatched parameter signature.");

// 2. Verify all Harmony hook target signatures uniquely exist (prefixes, postfixes, and finalizers).
const string QAsm = "Il2Cppmoon.quantum.forsaken";
const string FAsm = "Il2Cpp__forsaken";
const string WAsm = "Il2Cpp__wwise";
const string AkAsm = "Il2CppAK.Wwise.Unity.API";
const string Q = "Il2CppQuantum.";
const string MF = "Il2CppMoon.Forsaken.";
const string MW = "Il2CppMoon.Wwise.";
var hooks = new[]
{
    (Holder: "DarakDualBoss.DarakHeadAiSetup", Callback: "AfterContentInit", Kind: "postfix",
        Asm: QAsm, Type: Q + "InitializeContentSystem", Method: "OnInit", Ret: "Void",
        Args: new[] { Q + "Frame" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "AfterEndOfFrame", Kind: "postfix",
        Asm: QAsm, Type: Q + "EndOfFrameSystem", Method: "Update", Ret: "Void",
        Args: new[] { Q + "Frame" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "BeforeSpawnMinion", Kind: "prefix",
        Asm: QAsm, Type: Q + "SpawningAPI", Method: "SpawnMinion", Ret: Q + "EntityRef",
        Args: new[] { Q + "Frame", Q + "EntityRef", Q + "AssetRefNpcData", "System.Boolean" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "AfterSpawnMinion", Kind: "postfix",
        Asm: QAsm, Type: Q + "SpawningAPI", Method: "SpawnMinion", Ret: Q + "EntityRef",
        Args: new[] { Q + "Frame", Q + "EntityRef", Q + "AssetRefNpcData", "System.Boolean" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "FinalizeSpawnMinion", Kind: "finalizer",
        Asm: QAsm, Type: Q + "SpawningAPI", Method: "SpawnMinion", Ret: Q + "EntityRef",
        Args: new[] { Q + "Frame", Q + "EntityRef", Q + "AssetRefNpcData", "System.Boolean" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "BeforeUpdateDarakMutant", Kind: "prefix",
        Asm: QAsm, Type: Q + "AiCoordinatorSystem", Method: "UpdateDarakMutant", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "AiCoordinatorComponent*" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "AfterUpdateDarakMutant", Kind: "postfix",
        Asm: QAsm, Type: Q + "AiCoordinatorSystem", Method: "UpdateDarakMutant", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "AiCoordinatorComponent*" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "FinalizeUpdateDarakMutant", Kind: "finalizer",
        Asm: QAsm, Type: Q + "AiCoordinatorSystem", Method: "UpdateDarakMutant", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "AiCoordinatorComponent*" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "AfterGetStat", Kind: "postfix",
        Asm: QAsm, Type: Q + "StatsComponent", Method: "GetStat", Ret: "Il2CppPhoton.Deterministic.FP",
        Args: new[] { Q + "Frame", Q + "EntityRef", Q + "StatType", Q + "StatModification" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "AfterIsBoss", Kind: "postfix",
        Asm: QAsm, Type: Q + "NpcAPI", Method: "IsBoss", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "AfterCharacterAllowsFinisher", Kind: "postfix",
        Asm: QAsm, Type: Q + "FinisherPairedActionData", Method: "CharacterAllowsFinisher", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "AfterRequiresStaggerForBackstab", Kind: "postfix",
        Asm: QAsm, Type: Q + "FinisherPairedActionData", Method: "RequiresStaggerForBackstab", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "AfterOverheadHealth", Kind: "postfix",
        Asm: QAsm, Type: Q + "NpcEntityData", Method: "ShouldShowHealthBar", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "AfterOverheadHealth", Kind: "postfix",
        Asm: QAsm, Type: Q + "GenericNpcEntityData", Method: "ShouldShowHealthBar", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "AfterGetValidBossesInZone", Kind: "postfix",
        Asm: QAsm, Type: Q + "BossBattleAPI", Method: "GetValidBossesInZone", Ret: "Void",
        Args: new[] { Q + "Frame", "System.Int32", "Il2CppSystem.Collections.Generic.List`1<" + Q + "EntityRef>" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "AfterGetAmountForEnemy", Kind: "postfix",
        Asm: QAsm, Type: Q + "InfiniteDungeonDirector", Method: "GetAmountForEnemy", Ret: "Il2CppPhoton.Deterministic.FP",
        Args: new[] { Q + "Frame", Q + "EntityRef", Q + "ViewSidePickupIntegerContentsType", Q + "InfiniteDungeonBalanceData" }),
    (Holder: "DarakDualBoss.DarakDualBossRuntime", Callback: "AfterUpdateHud", Kind: "postfix",
        Asm: FAsm, Type: MF + "BossStatsView", Method: "UpdateHud", Ret: "Void",
        Args: new[] { Q + "Frame", "System.Single", Q + "EntityRef" }),
    (Holder: "DarakDualBoss.DarakHeadAudio", Callback: "AfterBoundToEntity", Kind: "postfix",
        Asm: FAsm, Type: MF + "CharacterView", Method: "OnBoundToEntity", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Holder: "DarakDualBoss.DarakHeadAudio", Callback: "BeforeReturnedToPool", Kind: "prefix",
        Asm: FAsm, Type: MF + "CharacterView", Method: "OnReturnedToPool", Ret: "Void",
        Args: Array.Empty<string>()),
    (Holder: "DarakDualBoss.DarakHeadAudio", Callback: "BeforeEntityViewDestroy", Kind: "prefix",
        Asm: FAsm, Type: MF + "EntityView", Method: "OnDestroy", Ret: "Void",
        Args: Array.Empty<string>()),
};

foreach (var h in hooks)
{
    int matches = CountMethod(h.Asm, h.Type, h.Method, h.Ret, h.Args);
    if (matches != 1)
        throw new Exception($"FAIL: hook target did not uniquely match ({matches}): {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Ret}");
    Console.WriteLine($"PASS: hook target {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Ret}");
}

// 3. Verify critical native APIs, inheritance, enum constants, and explicit struct offsets.
var requiredApis = new[]
{
    (QAsm, Q + "AiControllerData", "get_ActionList", Q + "AiControl.ActionListContainer", Array.Empty<string>()),
    (QAsm, Q + "AiControllerData", "CreateBehaviorTree", Q + "Tree", new[] { Q + "IAssetResolutionContext" }),
    (QAsm, Q + "NpcGenericData", "ExportNpcBlock", "Void", new[] { Q + "Frame", Q + "SerializedNpcAttachments" }),
    (QAsm, Q + "RuntimeNpcAttachments", "FromSerializedNpcBlock", Q + "RuntimeNpcAttachments", new[] { Q + "Frame", Q + "SerializedNpcAttachments" }),
    (QAsm, Q + "InfiniteDungeonAPI", "IsCrucibleRunInProgress", "System.Boolean", new[] { Q + "Frame" }),
    (QAsm, Q + "DamageAPI", "Kill", "Void", new[] { Q + "Frame", Q + "EntityRef", Q + "AnonymousProxyTypeFlags", Q + "DamageTransform", Q + "PoiseLevel", "System.Boolean", Q + "DamageFlags", Q + "DamageVisualType" }),
    ("Il2CppQuantum.Engine", Q + "ComponentTypeId", "GetComponentIndex", "System.Int32", new[] { "System.String" }),
    ("Il2CppQuantum.Engine", Q + "Core.FrameBase", "Has", "System.Boolean", new[] { Q + "EntityRef", "System.Int32" }),
    ("Il2CppQuantum.Engine", Q + "Core.FrameBase", "GetPointer", "Void*", new[] { Q + "EntityRef", "System.Int32" }),
    ("Il2CppQuantum.Engine", Q + "Core.FrameBase", "AddAsset", "Void", new[] { Q + "AssetObject", Q + "AssetGuid" }),
    ("Il2CppQuantum.Engine", Q + "IAssetSerializerExtensions", "AssetToByteArray", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray`1<System.Byte>", new[] { Q + "IAssetSerializer", Q + "AssetObject" }),
    ("Il2CppQuantum.Engine", Q + "IAssetSerializerExtensions", "AssetsFromByteArray", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.AssetObject>", new[] { Q + "IAssetSerializer", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray`1<System.Byte>" }),
    (QAsm, Q + "AiControllerComponent", "SetAttackTarget", "Void", new[] { Q + "Frame", Q + "EntityRef" }),
    (QAsm, Q + "CharacterData", "set_Immovable", "Void", new[] { "System.Boolean" }),
    (QAsm, Q + "CharacterData", "set_CullingBoundsExtents", "Void", new[] { "Il2CppPhoton.Deterministic.FPVector3" }),
    (QAsm, Q + "CharacterData", "get_DamageReceiversConfigs", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<" + Q + "CharacterData+DamageReceiverConfig>", Array.Empty<string>()),
    (QAsm, Q + "CharacterData", "set_DamageReceiversConfigs", "Void", new[] { "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<" + Q + "CharacterData+DamageReceiverConfig>" }),
    (QAsm, Q + "PhysicsComponent", "Init", "Void", new[] { Q + "Frame", Q + "PhysicsShapeConfig&", "System.Int32", "Il2CppPhoton.Deterministic.FP", "System.Boolean", "System.Boolean" }),
    (QAsm, Q + "PhysicsComponent", "GetBroadRadius2D", "Il2CppPhoton.Deterministic.FP", new[] { Q + "Frame" }),
    (QAsm, Q + "CharacterControllerComponent", "InitCachedValues", "Void", new[] { Q + "CharacterControllerData" }),
    (QAsm, Q + "EntityHelper", "GetEntityScale", "Il2CppPhoton.Deterministic.FP", new[] { Q + "EntityRef", Q + "Frame" }),
    (QAsm, Q + "NpcEntityData", "set_IsBoss", "Void", new[] { "System.Boolean" }),
    (QAsm, Q + "NpcGenericData", "set_EntityData", "Void", new[] { Q + "AssetRefEntityData" }),
    (QAsm, Q + "NpcGenericData", "set_EntityDataAssetRef", "Void", new[] { Q + "AssetRefEntityData" }),
    (QAsm, Q + "QuantumGame", "get_Frames", Q + "QuantumGame+FramesContainer", Array.Empty<string>()),
    (QAsm, Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", Array.Empty<string>()),
    (QAsm, Q + "QuantumGame+FramesContainer", "get_Verified", Q + "Frame", Array.Empty<string>()),
    (QAsm, Q + "ContinuousAreaDamageData", "set_ApplyDamageOnce", "Void", new[] { "System.Boolean" }),
    (QAsm, Q + "ContinuousAreaDamageData", "set_DamageRadius", "Void", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "ContinuousAreaDamageData", "get_StrikeData", Q + "DamageBalanceData", Array.Empty<string>()),
    (QAsm, Q + "ContinuousAreaDamageData", "set_StrikeData", "Void", new[] { Q + "DamageBalanceData" }),
    (QAsm, Q + "GenericEntityData", "get_ViewData", Q + "AssetRefEntityViewData", Array.Empty<string>()),
    (QAsm, Q + "GenericEntityData", "set_ViewData", "Void", new[] { Q + "AssetRefEntityViewData" }),
    (QAsm, Q + "AiControllerData+CombatSettings", "set_OrientBypassAngle", "Void", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "AiControllerData+CombatSettings", "set_OrientAcceptanceAngle", "Void", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "AiControllerData+CombatSettings", "set_ForceOrientToVelocity", "Void", new[] { "System.Boolean" }),
    (QAsm, Q + "Tree", "get_m_nodes", "Il2CppSystem.Collections.Generic.List`1<" + Q + "Node>", Array.Empty<string>()),
    (QAsm, Q + "MeleeAttackTask", "get_MeleeAttack", Q + "ActionData", Array.Empty<string>()),
    (QAsm, Q + "MeleeAttackTaskBase", "set_RootMotionStretchMode", "Void", new[] { Q + "MeleeAttackTaskBase+RootMotionStretchModes" }),
    (FAsm, MF + "BossStatsView", "ReleaseViewStrategy", "Void", Array.Empty<string>()),
    (FAsm, MF + "BossStatsView", "SetElementsCount", "Void", new[] { "System.Int32" }),
    (FAsm, MF + "BossStatsView", "get_m_bossBattleZoneId", "System.Int32", Array.Empty<string>()),
    (FAsm, MF + "MultipleHealthBarsForMultipleBossesStrategy", "UpdateHud", "Void", new[] { "System.Single" }),
    (FAsm, MF + "SingleBossHealthBarStrategy", "UpdateHud", "Void", new[] { "System.Single" }),
    (FAsm, MF + "SettingsData", "get_Account", MF + "SettingsData+AccountSettings", Array.Empty<string>()),
    (FAsm, MF + "SettingsData+AccountSettings", "get_Language", MF + "Language", Array.Empty<string>()),
    (FAsm, MF + "SettingsData+AccountSettings", "get_LastKnownSteamLanguage", "System.String", Array.Empty<string>()),
    (QAsm, Q + "ProjectileUtils", "Spawn", Q + "EntityRef", new[] { Q + "Frame", Q + "SpawnProjectileParameters", Q + "PredictedSpawnId" }),
    (QAsm, Q + "ProjectileUtils", "Release", "Void", new[] { Q + "Frame", Q + "ReleaseProjectileParameters" }),
    (QAsm, Q + "InstantiationAPI", "Create", Q + "EntityRef", new[] { Q + "Frame", Q + "EntityRef", Q + "EntityData", "Il2CppPhoton.Deterministic.FPVector3", "Il2CppPhoton.Deterministic.FP", "Il2CppSystem.Nullable`1<System.Int64>", "System.Boolean", Q + "PredictedSpawnId" }),
    (QAsm, Q + "PredictedSpawnId", "New", Q + "PredictedSpawnId", new[] { Q + "Frame", Q + "PredictedSpawnSource" }),
    (QAsm, Q + "MovementData", "set_RotationChangeSpeed", "Void", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "MovementData", "set_MaxPlanarSpeed", "Void", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "CharacterData", "set_MovementData", "Void", new[] { Q + "AssetRefMovementData" }),
    (QAsm, Q + "AiControllerData", "set_TargetPredictionLookaheadTime", "Void", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "AiControllerData+CombatSettings", "set_AggroAction", "Void", new[] { Q + "AssetRefAnimatedActionData" }),
    (QAsm, Q + "AiControllerData+CombatSettings", "set_OrientAnglesMulByDist", "Void", new[] { Q + "FPCurve" }),
    (QAsm, Q + "BalanceCurve", "CreateSingleValueCurve", Q + "BalanceCurve", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "AiControllerData+CombatSettings", "set_FirstCombatActionDelay", "Void", new[] { "Il2CppPhoton.Deterministic.FPVector2" }),
    (QAsm, Q + "AiControllerData+RangedRetaliationSettings", "set_MinRangedHits", "Void", new[] { "System.Int32" }),
    (QAsm, Q + "AiControllerData+RangedRetaliationSettings", "set_MaxDistance", "Void", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "AiControllerData+RangedRetaliationSettings", "set_RaycastCheck", "Void", new[] { "System.Boolean" }),
    (QAsm, Q + "ActionTask", "set_SpeedScale", "Void", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "ProjectileData", "set_ExplodeOnHit", "Void", new[] { Q + "ProjectileData+ExplodeOnHitFlags" }),
    (QAsm, Q + "ProjectileData", "set_ExplodeOnExpiration", "Void", new[] { "System.Boolean" }),
    (QAsm, Q + "ProjectileData", "set_OnStopInstantiation", "Void", new[] { Q + "AssetRefEntityData" }),
    (QAsm, Q + "ProjectileData", "set_Mode", "Void", new[] { Q + "ProjectileMode" }),
    (QAsm, Q + "ProjectileData", "set_Speed", "Void", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "ProjectileData", "set_Gravity", "Void", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "ProjectileData", "set_Lifetime", "Void", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "ContinuousAreaDamageData", "set_AnticipationDuration", "Void", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "ContinuousAreaDamageData", "set_ActiveDuration", "Void", new[] { "Il2CppPhoton.Deterministic.FP" }),
    (QAsm, Q + "ContinuousAreaDamageData", "set_DisableFriendlyFire", "Void", new[] { "System.Boolean" }),
    (QAsm, Q + "ContinuousAreaDamageData", "OnPlace", "Void", new[] { Q + "Frame", Q + "EntityRef", Q + "EntityRef", Q + "EntityRef" }),
    (QAsm, Q + "TimelineColliderData", "OnPlace", "Void", new[] { Q + "Frame", Q + "EntityRef", Q + "EntityRef", Q + "EntityRef" }),
    (QAsm, Q + "TrapData", "OnPlace", "Void", new[] { Q + "Frame", Q + "EntityRef", Q + "EntityRef", Q + "EntityRef" }),
    (QAsm, Q + "IEntityPlaceable", "OnPlace", "Void", new[] { Q + "Frame", Q + "EntityRef", Q + "EntityRef", Q + "EntityRef" }),
    (AkAsm, "Il2Cpp.AkSoundEngine", "IsInitialized", "System.Boolean", Array.Empty<string>()),
    (AkAsm, "Il2Cpp.AkSoundEngine", "PostEvent", "System.UInt32", new[] { "System.UInt32", "System.UInt64" }),
    (AkAsm, "Il2Cpp.AkSoundEngine", "StopAll", "Void", new[] { "System.UInt64" }),
    (WAsm, MW + "SoundHost", "set_SyncPosition", "Void", new[] { "System.Boolean" }),
    (WAsm, MW + "SoundHost", "set_StartEvents", "Void", new[] { "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<" + MW + "MoonWwiseTypes.EventReference>" }),
    (WAsm, MW + "SoundHost", "set_StopFadeCurve", "Void", new[] { "Il2Cpp.AkCurveInterpolation" }),
    (WAsm, MW + "SoundHost", "set_StopFadeTime", "Void", new[] { "System.Single" }),
    (WAsm, MW + "SoundHost", "set_Offset", "Void", new[] { "UnityEngine.Vector3" }),
    (WAsm, MW + "SoundHost", "set_UseSpatialRoomReverb", "Void", new[] { "System.Boolean" }),
    (WAsm, MW + "SoundHost", "get_IsActive", "System.Boolean", Array.Empty<string>()),
    (WAsm, MW + "SoundHost", "get_Id", "System.UInt64", Array.Empty<string>()),
    (WAsm, MW + "SoundHost", "get_GameObject", "System.UInt64", Array.Empty<string>()),
    ("UnityEngine.CoreModule", "UnityEngine.Transform", "SetParent", "Void", new[] { "UnityEngine.Transform", "System.Boolean", "System.Boolean" }),
};

foreach (var api in requiredApis)
{
    int c = CountMethod(api.Item1, api.Item2, api.Item3, api.Item4, api.Item5);
    if (c != 1)
        throw new Exception($"FAIL: required API missing ({c}): {api.Item2}.{api.Item3}");
}
foreach (string storageArg in new[] { Q + "Tree", Q + "RuntimeNpcAttachments" })
{
    int c = methods.Count(m => m.Assembly == QAsm && m.Type == Q + "InstanceDataStorageSystem" && m.Method == "Add" && m.Args.SequenceEqual(new[] { storageArg }));
    if (c != 1)
        throw new Exception($"FAIL: InstanceDataStorageSystem.Add({storageArg}) missing ({c}).");
}
Console.WriteLine($"PASS: all {requiredApis.Length + 2} required native APIs verified.");

if (baseTypes.GetValueOrDefault(Q + "GenericBossAiControllerData") != Q + "AiControllerData")
    throw new Exception("FAIL: GenericBossAiControllerData no longer inherits AiControllerData.");
if (!valueTypes.Contains(Q + "AiControl.ActionSelectionGroup") &&
    baseTypes.GetValueOrDefault(Q + "AiControl.ActionSelectionGroup") != "Il2CppSystem.ValueType")
    throw new Exception("FAIL: ActionSelectionGroup is not a ValueType.");

var expectedEnums = new[]
{
    (Q + "StatType", "MaxHealth", 0),
    (Q + "StatType", "Damage", 11),
    (Q + "StatType", "PoiseDamage", 12),
    (Q + "StatType", "BuildupThresholdCoefficient", 50),
    (Q + "StatType", "PoiseDefense", 55),
    (Q + "BossBattleState", "Pending", 2),
    (Q + "AiControl.ConditionType", "Angle", 100),
    (Q + "AiControl.ConditionType", "Distance", 200),
    (Q + "AiControl.ConditionType", "TargetHealthFrac", 410),
    (Q + "AiControl.ConditionType", "TimeKited", 505),
    (Q + "AiControl.ConditionType", "TimeSinceLastActionEnded", 510),
    (Q + "AiControl.ConditionType", "TimeSinceHitTakenFromEnemy", 520),
    (Q + "AiControl.ConditionType", "TargetPlayerIsHealing", 710),
    (Q + "AiControl.CooldownFlags", "RangedRetaliation", 4),
    (Q + "SpawnPositioningType", "ExplicitPivot", 0),
    (Q + "SpawnOrientationType", "PlayerOrientation", 0),
    (Q + "AssetGuidType", "DynamicExplicit", 3),
    (Q + "PhysicsColliderType", "Cylinder", 3),
    (Q + "PhysicsColliderType", "None", 6),
    (Q + "ViewSidePickupIntegerContentsType", "CrucibleTrace", 0),
    (Q + "DamageSchool", "Plague", 7),
    (Q + "ProjectileMode", "Linear", 1),
    (Q + "ProjectileData+ExplodeOnHitFlags", "None", 0),
    (Q + "DamageTargetGroup", "Enemies", 0),
    (Q + "PredictedSpawnSource", "Projectile", 2),
    (Q + "PredictedSpawnSource", "SpawnFromAction", 3),
    ("Il2Cpp.AkCurveInterpolation", "AkCurveInterpolation_Linear", 4),
    (Q + "MeleeAttackTaskBase+RootMotionStretchModes", "None", 0),
    (MF + "Language", "English", 0),
    (MF + "Language", "TraditionalChinese", 6),
    (MF + "Language", "SimplifiedChinese", 7),
    (MF + "Language", "Polish", 11),
};
foreach (var e in expectedEnums)
{
    if (!enumValues.TryGetValue((e.Item1, e.Item2), out int actual) || actual != e.Item3)
        throw new Exception($"FAIL: enum mismatch {e.Item1}.{e.Item2}: expected {e.Item3}, got {(enumValues.ContainsKey((e.Item1, e.Item2)) ? actual.ToString() : "missing")}");
}
Console.WriteLine($"PASS: inheritance and {expectedEnums.Length} enum constants verified.");

var expectedOffsets = new[]
{
    (Q + "AiCoordinatorComponent", "Phase", "System.Int32", 0x0C),
    (Q + "AiCoordinatorComponent", "ZoneGuid", "System.Int32", 0x10),
    (Q + "AiCoordinatorComponent", "StaticData", Q + "AssetRefAiCoordinatorData", 0x18),
    (Q + "AiCoordinatorComponent", "_Agents_", Q + "AiCoordinatorComponent+__Agents__e__FixedBuffer", 0x20),
    (Q + "AiCoordinatorComponent", "Owner", Q + "EntityRef", 0x40),
    (Q + "AiControllerComponent", "IsDisabled", "Il2CppQuantum.QBoolean", 0x14),
    (Q + "AiControllerComponent", "IsPerceptionDisabled", "Il2CppQuantum.QBoolean", 0x18),
    (Q + "AiControllerComponent", "TreeRef", Q + "TreeRef", 0x20),
    (Q + "AiControllerComponent", "Data", Q + "AssetRefAiControllerData", 0x28),
    (Q + "AiControllerComponent", "AttackTargetRef", Q + "EntityRef", 0x30),
    (Q + "AiControllerComponent", "CombatActionAllowedTimestamp", "Il2CppPhoton.Deterministic.FP", 0x58),
    (Q + "TreeRef", "m_index", "System.Int32", 0x0),
    (Q + "ActionComponent", "CurrentExecutionRequestId", Q + "ActionComponent+_CurrentExecutionRequestId_e__FixedBuffer", 0x14),
    (Q + "ActionComponent", "_Data_", Q + "ActionComponent+__Data__e__FixedBuffer", 0x30),
    (Q + "ActionComponent", "ActionCtx", Q + "ActionRuntime", 0x70),
    (Q + "ActionRuntime", "SpeedScalar", "Il2CppPhoton.Deterministic.FP", 0x50),
    (Q + "ActionRuntime", "Time", "Il2CppPhoton.Deterministic.FP", 0x68),
    (Q + "TransformComponent", "RawPosition", "Il2CppPhoton.Deterministic.FPVector3", 0x08),
    (Q + "CharacterControllerComponent", "CollidersMask", "System.Int32", 0x00),
    (Q + "CharacterControllerComponent", "Flags", "System.Int32", 0x0C),
    (Q + "CharacterControllerComponent", "Data", Q + "AssetRefCharacterControllerData", 0x20),
    (Q + "CharacterControllerComponent", "Radius", "Il2CppPhoton.Deterministic.FP", 0x40),
    (Q + "PhysicsComponent", "Layer", "System.Int32", 0x00),
    (Q + "PhysicsComponent", "ColliderType", Q + "PhysicsColliderType", 0x04),
    (Q + "RuntimeDamageBalanceData", "KickbackMulti", "Il2CppPhoton.Deterministic.FP", 0x40),
    (Q + "AssetRefCommonActionData", "Id", Q + "AssetGuid", 0x0),
    (Q + "AssetGuid", "Value", "System.Int64", 0x0),
    (Q + "EntityRef", "Raw", "System.UInt64", 0x0),
    ("Il2CppPhoton.Deterministic.FP", "RawValue", "System.Int64", 0x0),
};
foreach (var off in expectedOffsets)
{
    if (!explicitLayouts.Contains(off.Item1))
        throw new Exception($"FAIL: expected ExplicitLayout on {off.Item1}");
    if (!fieldLayouts.Contains(off))
        throw new Exception($"FAIL: field layout mismatch on {off.Item1}.{off.Item2} ({off.Item3} @ 0x{off.Item4:X})");
}
Console.WriteLine($"PASS: all {expectedOffsets.Length} explicit struct field offsets verified.");

// 4. Inspect compiled NRFWDarakDualBoss.dll: save-safety, public offline gate, build metadata, and callbacks.
using var pluginStream = File.OpenRead(pluginDll);
using var pluginPe = new PEReader(pluginStream);
var pr = pluginPe.GetMetadataReader();

string builtAsmName = pr.GetString(pr.GetAssemblyDefinition().Name);
if (builtAsmName != "NRFWDarakDualBoss")
    throw new Exception($"FAIL: built assembly name '{builtAsmName}' != 'NRFWDarakDualBoss'.");

foreach (var arh in pr.AssemblyReferences)
{
    string refName = pr.GetString(pr.GetAssemblyReference(arh).Name);
    if (refName is "UnityEngine.IMGUIModule" or "NRFWExcavationMode")
        throw new Exception($"FAIL: compiled plugin references banned assembly '{refName}'.");
}

foreach (var th in pr.TypeDefinitions)
{
    string tn = provider.GetTypeFromDefinition(pr, th, 0);
    if (tn.Contains("ExcavationModeGate", StringComparison.Ordinal) ||
        tn.Contains("NRFWExcavationMode", StringComparison.Ordinal))
        throw new Exception($"FAIL: compiled plugin defines excavation-only type '{tn}'.");
}

string[] forbiddenWriteMembers = { "RemoveWorldEventFlags", "SetWorldEventFlags", "AddWorldEventFlags", "CompleteQuest", "ResetState" };
bool hasBuildLogStartup = false;
bool hasIsConfirmedOffline = false;
bool callsGameIsOffline = false;
bool hasLateInit = false;
bool callsSetAttackTarget = false;
bool callsSetElementsCount = false;
bool callsSettingsAccount = false;
bool callsAccountLanguage = false;
bool callsPhysicsInit = false;
bool callsGetBroadRadius2D = false;
bool callsInitCachedValues = false;
bool callsGetEntityScale = false;
bool callsSetApplyDamageOnce = false;
bool callsSetDamageRadius = false;
bool callsSetStrikeData = false;
bool callsSetViewData = false;
bool callsSetOrientBypass = false;
bool callsSetOrientAccept = false;
bool callsSetForceOrient = false;
bool callsGetTreeNodes = false;
bool callsSetRootMotionStretch = false;
bool callsGetVerified = false;
bool callsProjectileSpawn = false;
bool callsProjectileRelease = false;
bool callsInstantiationCreate = false;
bool callsOnPlace = false;
bool callsPredictedSpawnNew = false;
bool callsPostEvent = false;
bool callsStopAll = false;
bool callsIsInitialized = false;
bool callsSetParent = false;
bool callsSetRotationChangeSpeed = false;
bool callsSetOrientAnglesMul = false;
bool callsCreateSingleValueCurve = false;
bool callsSetSpeedScale = false;
bool callsNullableLongCtor = false;
foreach (var mh in pr.MemberReferences)
{
    var mref = pr.GetMemberReference(mh);
    string memberName = pr.GetString(mref.Name);
    string ownerName = mref.Parent.Kind == HandleKind.TypeReference
        ? provider.GetTypeFromReference(pr, (TypeReferenceHandle)mref.Parent, 0)
        : mref.Parent.Kind == HandleKind.TypeSpecification
            ? provider.GetTypeFromSpecification(pr, null, (TypeSpecificationHandle)mref.Parent, 0)
            : null;
    if (forbiddenWriteMembers.Contains(memberName))
        throw new Exception($"FAIL: compiled plugin references forbidden persistent-progress mutation API: {memberName}");
    if (memberName == "TryGetAiControllerComponentFromPawn")
        throw new Exception("FAIL: compiled plugin calls AiUtils.TryGetAiControllerComponentFromPawn (UIntPtr..ctor MissingMethodException in .NET 6.0.36).");
    if (memberName == "GetIntValue")
        throw new Exception("FAIL: compiled plugin calls broken private generic PlayerSettingOptions<T>.GetIntValue() instead of non-generic SettingsData.Account.Language.");
    if (ownerName == Q + "CharacterData" && memberName == "set_CollisionShapeConfig")
        throw new Exception("FAIL: compiled plugin must NOT overwrite CharacterData.CollisionShapeConfig at spawn (breaks 296-frame RmCurve throw flight; promote via PhysicsComponent.Init on wake).");
    if (ownerName == Q + "CharacterData" && memberName == "set_CharacterControllerData")
        throw new Exception("FAIL: compiled plugin must NOT overwrite CharacterData.CharacterControllerData at spawn (breaks vanilla 0x00400800 CollidersMask; promote on wake).");
    if (ownerName == Q + "PhysicsFlagsComponent" && memberName == "set_Enabled")
        throw new Exception("FAIL: compiled plugin references ICF-folded PhysicsFlagsComponent.set_Enabled (use PhysicsComponent.Init instead).");
    if (memberName == "SetAttackTarget") callsSetAttackTarget = true;
    if (memberName == "SetElementsCount") callsSetElementsCount = true;
    if (memberName.Contains("ExcavationModeGate", StringComparison.Ordinal) ||
        memberName.Contains("NRFWExcavationMode", StringComparison.Ordinal))
        throw new Exception($"FAIL: compiled plugin references excavation-only member '{memberName}'.");
    if (memberName == "get_IsOffline" && ownerName == Q + "MoonQuantumGame")
        callsGameIsOffline = true;
    if (ownerName == Q + "PhysicsComponent" && memberName == "Init") callsPhysicsInit = true;
    if (ownerName == Q + "PhysicsComponent" && memberName == "GetBroadRadius2D") callsGetBroadRadius2D = true;
    if (ownerName == Q + "CharacterControllerComponent" && memberName == "InitCachedValues") callsInitCachedValues = true;
    if (ownerName == Q + "EntityHelper" && memberName == "GetEntityScale") callsGetEntityScale = true;
    if (memberName == "get_Account") callsSettingsAccount = true;
    if (memberName == "get_Language") callsAccountLanguage = true;
    if (memberName == "set_ApplyDamageOnce") callsSetApplyDamageOnce = true;
    if (memberName == "set_DamageRadius") callsSetDamageRadius = true;
    if (memberName == "set_StrikeData") callsSetStrikeData = true;
    if (memberName == "set_ViewData") callsSetViewData = true;
    if (memberName == "set_OrientBypassAngle") callsSetOrientBypass = true;
    if (memberName == "set_OrientAcceptanceAngle") callsSetOrientAccept = true;
    if (memberName == "set_ForceOrientToVelocity") callsSetForceOrient = true;
    if (memberName == "get_m_nodes") callsGetTreeNodes = true;
    if (memberName == "set_RootMotionStretchMode") callsSetRootMotionStretch = true;
    if (memberName == "get_Verified") callsGetVerified = true;
    if (memberName == "Spawn") callsProjectileSpawn = true;
    if (memberName == "Release") callsProjectileRelease = true;
    if (memberName == "Create") callsInstantiationCreate = true;
    if (memberName == "OnPlace") callsOnPlace = true;
    if (memberName == "New") callsPredictedSpawnNew = true;
    if (memberName == "PostEvent") callsPostEvent = true;
    if (memberName == "StopAll") callsStopAll = true;
    if (memberName == "IsInitialized") callsIsInitialized = true;
    if (memberName == "SetParent") callsSetParent = true;
    if (memberName == "set_RotationChangeSpeed") callsSetRotationChangeSpeed = true;
    if (memberName == "set_OrientAnglesMulByDist") callsSetOrientAnglesMul = true;
    if (memberName == "CreateSingleValueCurve") callsCreateSingleValueCurve = true;
    if (memberName == "set_SpeedScale") callsSetSpeedScale = true;
    if (memberName == ".ctor" && mref.Parent.Kind == HandleKind.TypeSpecification)
    {
        string ts = provider.GetTypeFromSpecification(pr, null, (TypeSpecificationHandle)mref.Parent, 0);
        if (ts == "Il2CppSystem.Nullable`1<System.Int64>")
            callsNullableLongCtor = true;
    }
}
foreach (var mh in pr.MethodDefinitions)
{
    var md = pr.GetMethodDefinition(mh);
    string name = pr.GetString(md.Name);
    if (name == "LogStartup" &&
        !md.GetDeclaringType().IsNil &&
        pr.GetString(pr.GetTypeDefinition(md.GetDeclaringType()).Name) == "NrfwBuildInfo")
    {
        hasBuildLogStartup = true;
    }
    if (name == "IsConfirmedOffline" &&
        !md.GetDeclaringType().IsNil &&
        pr.GetString(pr.GetTypeDefinition(md.GetDeclaringType()).Name) == "DarakDualBossRuntime")
    {
        hasIsConfirmedOffline = true;
    }
    if (name == "OnLateInitializeMelon" &&
        !md.GetDeclaringType().IsNil &&
        pr.GetString(pr.GetTypeDefinition(md.GetDeclaringType()).Name) == "DarakDualBossMod")
    {
        hasLateInit = true;
    }
}
if (!hasBuildLogStartup)
    throw new Exception("FAIL: compiled plugin missing NrfwBuildInfo.LogStartup.");
if (!hasIsConfirmedOffline)
    throw new Exception("FAIL: compiled plugin missing DarakDualBossRuntime.IsConfirmedOffline.");
if (!callsGameIsOffline)
    throw new Exception("FAIL: compiled plugin does not read MoonQuantumGame.get_IsOffline.");
if (!hasLateInit)
    throw new Exception("FAIL: DarakDualBossMod missing OnLateInitializeMelon (virtual view hooks must be deferred).");

var peMeta = Nrfw.NrfwBuildInfo.ReadPluginMetadata(pluginDll);
if (peMeta.Name != "NRFW Darak Dual Boss")
    throw new Exception($"FAIL: MelonInfo plugin name '{peMeta.Name}' != 'NRFW Darak Dual Boss'.");
if (!peMeta.Metadata.TryGetValue("NrfwLine", out string nrfwLine) || nrfwLine != "public")
    throw new Exception($"FAIL: AssemblyMetadata NrfwLine '{nrfwLine}' != 'public'.");
if (!string.IsNullOrEmpty(expectedVersion) &&
    peMeta.Version != expectedVersion &&
    !(peMeta.Version?.StartsWith(expectedVersion + "-", StringComparison.Ordinal) ?? false))
    throw new Exception($"FAIL: InformationalVersion '{peMeta.Version}' does not match expected '{expectedVersion}'.");
if (!callsSetAttackTarget)
    throw new Exception("FAIL: compiled plugin does not call AiControllerComponent.SetAttackTarget.");
if (!callsSetElementsCount)
    throw new Exception("FAIL: compiled plugin does not call BossStatsView.SetElementsCount (World Plague Outbreak ghost bar trim).");
if (!callsSettingsAccount || !callsAccountLanguage)
    throw new Exception("FAIL: compiled plugin does not use non-generic SettingsData.Account.Language.");
if (!callsPhysicsInit || !callsGetBroadRadius2D || !callsInitCachedValues || !callsGetEntityScale)
    throw new Exception("FAIL: compiled plugin missing deferred wake-time combat physics promotion APIs (PhysicsComponent.Init / GetBroadRadius2D / CharacterControllerComponent.InitCachedValues / EntityHelper.GetEntityScale).");
if (!callsSetApplyDamageOnce || !callsSetDamageRadius || !callsSetStrikeData || !callsSetViewData)
    throw new Exception("FAIL: compiled plugin does not configure cloned ContinuousAreaDamageData (ApplyDamageOnce / DamageRadius / StrikeData / ViewData).");
if (!callsSetOrientBypass || !callsSetOrientAccept || !callsSetForceOrient || !callsGetTreeNodes || !callsSetRootMotionStretch)
    throw new Exception("FAIL: compiled plugin missing zero-skating locomotion / BT RootMotionStretchMode.None configuration.");
if (!callsGetVerified)
    throw new Exception("FAIL: compiled plugin does not access QuantumGame.Frames.Verified.");
if (!callsProjectileSpawn || !callsProjectileRelease || !callsInstantiationCreate || !callsOnPlace || !callsPredictedSpawnNew)
    throw new Exception("FAIL: compiled plugin missing expanded-kit ProjectileUtils/InstantiationAPI/OnPlace/PredictedSpawnId calls.");
if (!callsPostEvent || !callsStopAll || !callsIsInitialized || !callsSetParent)
    throw new Exception("FAIL: compiled plugin missing 3D Wwise SoundHost/AkSoundEngine/3-arg SetParent calls.");
if (!callsSetRotationChangeSpeed || !callsSetOrientAnglesMul || !callsCreateSingleValueCurve || !callsSetSpeedScale)
    throw new Exception("FAIL: compiled plugin missing MovementData.RotationChangeSpeed / non-null BalanceCurve.CreateSingleValueCurve OrientAnglesMulByDist / ActionTask.SpeedScale configuration.");
if (!callsNullableLongCtor)
    throw new Exception("FAIL: compiled plugin must construct non-null Il2CppSystem.Nullable<long>() for InstantiationAPI.Create (passing C# default/null throws NRE in Il2CppInterop unbox).");
Console.WriteLine("PASS: compiled plugin verifies public NrfwBuildInfo/NrfwLine, MoonQuantumGame.IsOffline gate, zero ExcavationModeGate/IMGUI refs, deferred view/audio hooks, FrameVerified, deferred wake-time combat physics promotion (zero spawn-time CollisionShapeConfig/CharacterControllerData overrides, zero ICF PhysicsFlagsComponent.set_Enabled), 7 private assets, non-null BalanceCurve OrientAnglesMulByDist, non-null Nullable<long> InstantiationAPI.Create, 3D Wwise SoundHost, ProjectileUtils/InstantiationAPI, zero-skating + SpeedScale, SetElementsCount, SettingsData.Account.Language, and zero WorldEvent/Quest writes.");

foreach (var h in hooks)
{
    var holderTh = pr.TypeDefinitions.Single(t => provider.GetTypeFromDefinition(pr, t, 0) == h.Holder);
    var cbHandle = pr.GetTypeDefinition(holderTh).GetMethods()
        .Single(m => pr.GetString(pr.GetMethodDefinition(m).Name) == h.Callback);
    var cbMethod = pr.GetMethodDefinition(cbHandle);
    var cbSig = cbMethod.DecodeSignature(provider, null);
    bool isPrefix = h.Kind == "prefix";
    bool isFinalizer = h.Kind == "finalizer";

    foreach (var ph in cbMethod.GetParameters())
    {
        var param = pr.GetParameter(ph);
        if (param.SequenceNumber == 0) continue;
        string pname = pr.GetString(param.Name);
        string actualType = cbSig.ParameterTypes[param.SequenceNumber - 1];
        string expectedType = pname == "__instance"
            ? h.Type
            : pname == "__result"
                ? h.Ret + (actualType.EndsWith("&") ? "&" : "")
                : pname == "__exception" && isFinalizer
                    ? "System.Exception"
                    : pname.StartsWith("__") && int.TryParse(pname.Substring(2), out int idx)
                        ? h.Args[idx] + (isPrefix && actualType.EndsWith("&") ? "&" : "")
                        : throw new Exception("Unexpected Harmony parameter name: " + pname);
        if (actualType != expectedType)
            throw new Exception($"FAIL: callback {h.Callback} param {pname} has {actualType}; expected {expectedType}");
    }

    bool validRet = isFinalizer
        ? (cbSig.ReturnType == "Void" || cbSig.ReturnType == "System.Exception")
        : (cbSig.ReturnType == "Void" || (isPrefix && cbSig.ReturnType == "System.Boolean"));
    if (!validRet)
        throw new Exception($"FAIL: invalid Harmony callback return type on {h.Callback}: {cbSig.ReturnType}");

    Console.WriteLine($"PASS: compiled {h.Kind} callback {h.Holder}.{h.Callback} matches target signature.");
}

// 5. IL unstripping-stub scanner: verify zero referenced UnityEngine.*/Il2Cpp* methods are unstripping stubs!
var interopStubs = new Dictionary<(string Type, string Method, string Return, string Args), bool>();
var interopBases = new Dictionary<string, string>();
foreach (string dllPath in Directory.GetFiles(generatedDir, "*.dll"))
{
    string asmName = Path.GetFileNameWithoutExtension(dllPath);
    if (!asmName.StartsWith("UnityEngine", StringComparison.Ordinal) &&
        !asmName.StartsWith("Unity.", StringComparison.Ordinal) &&
        !asmName.StartsWith("Il2Cpp", StringComparison.Ordinal)) continue;
    using var ds = File.OpenRead(dllPath);
    using var dpe = new PEReader(ds);
    if (!dpe.HasMetadata) continue;
    var dr = dpe.GetMetadataReader();
    foreach (var th in dr.TypeDefinitions)
    {
        string tn = provider.GetTypeFromDefinition(dr, th, 0);
        var td = dr.GetTypeDefinition(th);
        if (!td.BaseType.IsNil)
        {
            interopBases[tn] = td.BaseType.Kind == HandleKind.TypeDefinition
                ? provider.GetTypeFromDefinition(dr, (TypeDefinitionHandle)td.BaseType, 0)
                : td.BaseType.Kind == HandleKind.TypeReference
                    ? provider.GetTypeFromReference(dr, (TypeReferenceHandle)td.BaseType, 0)
                    : "";
        }
        foreach (var mh in td.GetMethods())
        {
            var md = dr.GetMethodDefinition(mh);
            var sg = md.DecodeSignature(provider, null);
            interopStubs[(tn, dr.GetString(md.Name), sg.ReturnType, string.Join(",", sg.ParameterTypes))] =
                HasUnstrippingFailedStub(dpe, dr, md);
        }
    }
}

if (!interopStubs.TryGetValue(("UnityEngine.Transform", "SetParent", "Void", "UnityEngine.Transform,System.Boolean"), out bool knownStub) || !knownStub)
    throw new Exception("FAIL: unstripping-stub scanner self-check failed.");
Console.WriteLine("PASS: IL unstripping-stub scanner self-check detects known stub.");

int scannedInteropCalls = 0;
var foundStubs = new List<string>();
foreach (var mrh in pr.MemberReferences)
{
    var mr = pr.GetMemberReference(mrh);
    if (mr.GetKind() != MemberReferenceKind.Method) continue;
    string ownerType = mr.Parent.Kind == HandleKind.TypeReference
        ? provider.GetTypeFromReference(pr, (TypeReferenceHandle)mr.Parent, 0)
        : mr.Parent.Kind == HandleKind.TypeSpecification
            ? provider.GetTypeFromSpecification(pr, null, (TypeSpecificationHandle)mr.Parent, 0)
            : null;
    if (string.IsNullOrEmpty(ownerType)) continue;
    string rawOwner = StripGenericArgs(ownerType);
    if (!rawOwner.StartsWith("UnityEngine.", StringComparison.Ordinal) &&
        !rawOwner.StartsWith("Unity.", StringComparison.Ordinal) &&
        !rawOwner.StartsWith("Il2Cpp", StringComparison.Ordinal)) continue;
    if (rawOwner.StartsWith("Il2CppInterop.", StringComparison.Ordinal)) continue;

    string mname = pr.GetString(mr.Name);
    var msig = mr.DecodeMethodSignature(provider, null);
    string margs = string.Join(",", msig.ParameterTypes);
    scannedInteropCalls++;

    string cur = rawOwner;
    bool resolved = false;
    while (!string.IsNullOrEmpty(cur))
    {
        if (interopStubs.TryGetValue((cur, mname, msig.ReturnType, margs), out bool isStub))
        {
            resolved = true;
            if (isStub) foundStubs.Add($"{ownerType}.{mname}({margs})");
            break;
        }
        if (!interopBases.TryGetValue(cur, out cur)) break;
        cur = StripGenericArgs(cur);
    }
    if (!resolved && !ownerType.Contains('<'))
    {
        foreach (var kv in interopStubs)
        {
            if (kv.Key.Type == rawOwner && kv.Key.Method == mname && kv.Value && kv.Key.Args == margs)
                foundStubs.Add($"{ownerType}.{mname}({margs})");
        }
    }
}
if (foundStubs.Count > 0)
    throw new Exception("FAIL: compiled plugin calls 'Method unstripping failed' stub(s): " + string.Join("; ", foundStubs));
Console.WriteLine($"PASS: IL unstripping-stub scanner checked {scannedInteropCalls} Unity/IL2CPP calls -> 0 stubs.");

Console.WriteLine($"PASS: DarakDualBossHookAudit complete ({hooks.Length} hook targets, {requiredApis.Length} APIs, {expectedOffsets.Length} offsets, {scannedInteropCalls} interop calls, save-safety verified; metadata-only).");

static string StripGenericArgs(string typeName)
{
    int lt = typeName.IndexOf('<');
    return lt < 0 ? typeName : typeName[..lt];
}

static bool HasUnstrippingFailedStub(PEReader pe, MetadataReader r, MethodDefinition md)
{
    if (md.RelativeVirtualAddress == 0) return false;
    var il = pe.GetMethodBody(md.RelativeVirtualAddress).GetILBytes();
    for (int i = 0; i + 4 < il.Length; i++)
    {
        if (il[i] == 0x72 && il[i + 4] == 0x70)
        {
            int token = BitConverter.ToInt32(il, i + 1);
            try
            {
                if (r.GetUserString(MetadataTokens.UserStringHandle(token & 0x00FFFFFF))
                    .Contains("Method unstripping failed", StringComparison.Ordinal))
                    return true;
            }
            catch { }
        }
    }
    return false;
}

sealed class SignatureNames : ISignatureTypeProvider<string, object>
{
    public string GetArrayType(string t, ArrayShape s) => t + "[" + new string(',', s.Rank - 1) + "]";
    public string GetByReferenceType(string t) => t + "&";
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
    public string GetGenericInstantiation(string t, ImmutableArray<string> a) => t + "<" + string.Join(",", a) + ">";
    public string GetGenericMethodParameter(object c, int i) => "!!" + i;
    public string GetGenericTypeParameter(object c, int i) => "!" + i;
    public string GetModifiedType(string m, string t, bool r) => t;
    public string GetPinnedType(string t) => t;
    public string GetPointerType(string t) => t + "*";
    public string GetPrimitiveType(PrimitiveTypeCode c) => c == PrimitiveTypeCode.Void ? "Void" : "System." + c;
    public string GetSZArrayType(string t) => t + "[]";
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k)
    {
        var t = r.GetTypeDefinition(h);
        var parent = t.GetDeclaringType();
        return parent.IsNil
            ? (string.IsNullOrEmpty(r.GetString(t.Namespace)) ? r.GetString(t.Name) : r.GetString(t.Namespace) + "." + r.GetString(t.Name))
            : GetTypeFromDefinition(r, parent, 0) + "+" + r.GetString(t.Name);
    }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k)
    {
        var t = r.GetTypeReference(h);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference)
            return GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + r.GetString(t.Name);
        string ns = r.GetString(t.Namespace);
        string nm = r.GetString(t.Name);
        return string.IsNullOrEmpty(ns) ? nm : ns + "." + nm;
    }
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) => r.GetTypeSpecification(h).DecodeSignature(this, c);
}
