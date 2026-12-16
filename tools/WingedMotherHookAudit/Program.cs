using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

// Pure PE metadata audit: NEVER loads inspected game or plugin assemblies, NEVER computes file hashes.
// Usage: WingedMotherHookAudit <vendor/generated dir> <built NRFWWingedMother.dll>
if (args.Length < 2)
    throw new ArgumentException("Usage: WingedMotherHookAudit <vendor/generated dir> <built NRFWWingedMother.dll>");

string generatedDir = args[0];
string pluginDll = args[1];

if (!Directory.Exists(generatedDir))
    throw new DirectoryNotFoundException("vendor/generated dir not found: " + generatedDir);
if (!File.Exists(pluginDll))
    throw new FileNotFoundException("Plugin DLL not found: " + pluginDll);

var provider = new SignatureNames();
var methods = new List<(string Assembly, string Type, string Method, string Return, string[] Args, bool Static)>();
var explicitLayouts = new HashSet<string>(StringComparer.Ordinal);
var fieldLayouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var valueTypeMeta = new Dictionary<string, (bool IsExplicitLayout, int ClassSize, List<string> InstanceFieldTypes)>(StringComparer.Ordinal);

string[] inspectedAssemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cpp__forsaken",
    "Il2Cpp__timeline",
    "Il2Cpp__wwise",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "Il2CppAK.Wwise.Unity.API",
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
        bool isExplicit = (td.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.ExplicitLayout;
        if (isExplicit)
            explicitLayouts.Add(tn);

        string baseTypeName = td.BaseType.IsNil ? "" :
            td.BaseType.Kind == HandleKind.TypeDefinition
                ? provider.GetTypeFromDefinition(r, (TypeDefinitionHandle)td.BaseType, 0)
                : td.BaseType.Kind == HandleKind.TypeReference
                    ? provider.GetTypeFromReference(r, (TypeReferenceHandle)td.BaseType, 0)
                    : "";
        bool isValueType = baseTypeName == "System.ValueType";
        var tl = td.GetLayout();
        int classSize = tl.IsDefault ? -1 : tl.Size;
        var instFieldTypes = isValueType ? new List<string>() : null;

        foreach (var mh in td.GetMethods())
        {
            var m = r.GetMethodDefinition(mh);
            var sig = m.DecodeSignature(provider, null);
            methods.Add((asm, tn, r.GetString(m.Name), sig.ReturnType, sig.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(MethodAttributes.Static)));
        }

        foreach (var fh in td.GetFields())
        {
            var f = r.GetFieldDefinition(fh);
            string fn = r.GetString(f.Name);
            string ft = f.DecodeSignature(provider, null);
            fieldLayouts.Add((tn, fn, ft, f.GetOffset()));
            if (instFieldTypes != null && !f.Attributes.HasFlag(FieldAttributes.Static))
                instFieldTypes.Add(ft);
        }

        if (isValueType)
            valueTypeMeta[tn] = (isExplicit, classSize, instFieldTypes);
    }
}

int CountMethod(string asm, string type, string method, string ret, string[] pArgs) =>
    methods.Count(m => m.Assembly == asm && m.Type == type && m.Method == method && m.Return == ret && m.Args.SequenceEqual(pArgs));

(string Assembly, string Type, string Method, string Return, string[] Args, bool Static) FindUniqueMethod(
    string asm, string type, string method, string ret, string[] pArgs) =>
    methods.Single(m => m.Assembly == asm && m.Type == type && m.Method == method && m.Return == ret && m.Args.SequenceEqual(pArgs));

const string QAsm = "Il2Cppmoon.quantum.forsaken";
const string QEng = "Il2CppQuantum.Engine";
const string QDet = "Il2CppQuantum.Deterministic";
const string FAsm = "Il2Cpp__forsaken";
const string TAsm = "Il2Cpp__timeline";
const string WAsm = "Il2CppAK.Wwise.Unity.API";
const string UCore = "UnityEngine.CoreModule";
const string Q = "Il2CppQuantum.";
const string F = "Il2CppMoon.Forsaken.";
const string T = "Il2CppMoon.Timeline.";
const string FP = "Il2CppPhoton.Deterministic.FP";
const string FP3 = "Il2CppPhoton.Deterministic.FPVector3";

// 1. Negative regression check: verify signature gate rejects mismatched parameters.
if (CountMethod(QAsm, Q + "BossBattleAPI", "GetFirstValidBossInZone", Q + "EntityRef", new[] { "System.Int32" }) != 0)
    throw new Exception("FAIL: metadata gate failed negative regression check.");
Console.WriteLine("PASS: metadata gate rejects mismatched parameter signature.");

// 2. Verify all 18 Harmony hook target signatures uniquely exist in vendor/generated/.
var hooks = new[]
{
    (Asm: QAsm, Type: Q + "InitializeContentSystem", Method: "OnInit", Ret: "Void",
        Args: new[] { Q + "Frame" }),
    (Asm: QAsm, Type: Q + "EndOfFrameSystem", Method: "Update", Ret: "Void",
        Args: new[] { Q + "Frame" }),
    (Asm: QAsm, Type: Q + "SystemSetup", Method: "CreateSystems",
        Ret: "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>",
        Args: new[] { Q + "RuntimeConfig", Q + "SimulationConfig" }),
    (Asm: QAsm, Type: Q + "GameSaveData", Method: "StoreEntitySaveData", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "EntityRef", Q + "AssetGuid" }),
    (Asm: QAsm, Type: Q + "ActionData", Method: "UpdateMinionSpawns", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "EntityRef", FP, FP }),
    (Asm: QAsm, Type: Q + "SpiderBatBossScreamAttackData", Method: "Spawn", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Asm: QAsm, Type: Q + "PhaseTransitioningProjectileAttackData", Method: "LaunchProjectile", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "EntityRef", FP3, Q + "PredictedSpawnId" }),
    (Asm: FAsm, Type: F + "EntityView", Method: "GetActionView", Ret: F + "ActionView",
        Args: new[] { Q + "ActionData", "System.Boolean&" }),
    (Asm: FAsm, Type: F + "CharacterView", Method: "OnBoundToEntity", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Asm: FAsm, Type: F + "CharacterView", Method: "OnUnboundFromEntity", Ret: "Void",
        Args: Array.Empty<string>()),
    (Asm: FAsm, Type: F + "CharacterView", Method: "OnReturnedToPool", Ret: "Void",
        Args: Array.Empty<string>()),
    (Asm: FAsm, Type: F + "EntityView", Method: "OnDestroy", Ret: "Void",
        Args: Array.Empty<string>()),
    (Asm: FAsm, Type: "Il2Cpp.PairedActionView", Method: "OnBoundToEntity", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Asm: FAsm, Type: F + "BossStatsView", Method: "UpdateHud", Ret: "Void",
        Args: new[] { Q + "Frame", "System.Single", Q + "EntityRef" }),
    (Asm: QAsm, Type: Q + "BossBattleAPI", Method: "GetFirstValidBossInZone", Ret: Q + "EntityRef",
        Args: new[] { Q + "Frame", "System.Int32" }),
    (Asm: QAsm, Type: Q + "NpcAPI", Method: "IsBoss", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Asm: QAsm, Type: Q + "NpcEntityData", Method: "ShouldShowHealthBar", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Asm: QAsm, Type: Q + "GenericNpcEntityData", Method: "ShouldShowHealthBar", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
};

foreach (var h in hooks)
{
    int matches = CountMethod(h.Asm, h.Type, h.Method, h.Ret, h.Args);
    if (matches != 1)
        throw new Exception($"FAIL: hook target did not uniquely match ({matches}): {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Ret}");
    Console.WriteLine($"PASS: hook target {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Ret}");
}

// 2b. Permanent ValueType ABI regression gate (R10-CRITICAL-1):
//     Reject any Harmony-hooked target whose parameter or return System.ValueType (or any nested
//     instance field type) is ExplicitLayout with 0 instance fields and ClassSize <= 0 (e.g. RealmEventData+Raw),
//     which truncates struct size in HarmonyX Reverse P/Invoke and corrupts native x64 stack/registers.
void AssertNoTruncatedValueTypeAbi(string rawTypeName, string context, HashSet<string> visiting)
{
    if (string.IsNullOrEmpty(rawTypeName) || rawTypeName == "Void") return;
    string clean = StripGenericArgs(rawTypeName.TrimEnd('&', '*'));
    if (clean.EndsWith("[]", StringComparison.Ordinal)) return;
    if (!valueTypeMeta.TryGetValue(clean, out var vt)) return;
    if (!visiting.Add(clean)) return;

    if (vt.IsExplicitLayout && vt.InstanceFieldTypes.Count == 0 && vt.ClassSize <= 0)
        throw new Exception($"FAIL: Harmony ValueType ABI trap on {context}: {clean} is ExplicitLayout with 0 instance fields and ClassSize={vt.ClassSize} (use NativeHook instead).");

    foreach (string fieldType in vt.InstanceFieldTypes)
        AssertNoTruncatedValueTypeAbi(fieldType, $"{context} -> {clean}", visiting);

    visiting.Remove(clean);
}

// Negative self-check: prove the ABI gate rejects Il2CppQuantum.RealmEventData (via RealmEventData+Raw).
bool caughtKnownTrap = false;
try
{
    AssertNoTruncatedValueTypeAbi(Q + "RealmEventData", "self-check", new HashSet<string>(StringComparer.Ordinal));
}
catch (Exception)
{
    caughtKnownTrap = true;
}
if (!caughtKnownTrap)
    throw new Exception("FAIL: ValueType ABI gate self-check failed to reject truncated Il2CppQuantum.RealmEventData.");
Console.WriteLine("PASS: ValueType ABI gate self-check rejects truncated ExplicitLayout struct (RealmEventData+Raw).");

foreach (var h in hooks)
{
    string ctx = $"{h.Type}.{h.Method}";
    AssertNoTruncatedValueTypeAbi(h.Ret, $"{ctx} return", new HashSet<string>(StringComparer.Ordinal));
    for (int i = 0; i < h.Args.Length; ++i)
        AssertNoTruncatedValueTypeAbi(h.Args[i], $"{ctx} arg[{i}]", new HashSet<string>(StringComparer.Ordinal));
}
Console.WriteLine($"PASS: ValueType ABI gate verified all {hooks.Length} Harmony hooks (0 truncated ExplicitLayout structs).");

// 3. Verify all required called native APIs (exact overloads called by NRFWWingedMother) exist uniquely.
var requiredApis = new[]
{
    (QAsm, Q + "SpawningAPI", "SpawnMinion", Q + "EntityRef",
        new[] { Q + "Frame", Q + "EntityRef", Q + "AssetRefNpcData", "System.Boolean" }),
    (QAsm, Q + "SpawningAPI", "SpawnEntity", Q + "EntityRef",
        new[] { Q + "Frame", Q + "AssetRefNpcData", FP3, FP, Q + "EntityRef", Q + "EnemyDifficulty" }),
    (QAsm, Q + "SpawningAPI", "AddDespawnOnCulledComponent", "Void",
        new[] { Q + "Frame", Q + "EntityRef" }),
    (QAsm, Q + "AiUtils", "TryGetTarget", "System.Boolean",
        new[] { Q + "Frame", Q + "EntityRef", Q + "EntityRef&" }),
    (QAsm, Q + "ActionComponent", "Execute", "System.Int32",
        new[] { Q + "Frame", Q + "ActionData", Q + "ActionComponent+BeforeActionExecutedDelegate", "System.Boolean", FP, "System.Int32", "System.Boolean", "System.Boolean", Q + "RuntimeActionAndOverrideRef" }),
    (QAsm, Q + "InventoryAPI", "AddGold", "System.Int32",
        new[] { Q + "Frame", Q + "EntityRef", "System.Int32", Q + "NewInventoryItemSource", "System.Boolean" }),
    (QAsm, Q + "PairedActionDummyActionData", "GetDirector", Q + "EntityRef",
        new[] { Q + "Frame", Q + "EntityRef" }),
    (QAsm, Q + "PairedActionDummyActionData", "GetDirectorComponent", Q + "PairedActionComponent*",
        new[] { Q + "Frame", Q + "EntityRef" }),
    (QAsm, Q + "PairedActionData", "PerformCleanup", "Void",
        new[] { Q + "Frame", Q + "EntityRef", "System.Boolean" }),
    (QAsm, Q + "AiControllerData", "CreateBehaviorTree", Q + "Tree",
        new[] { Q + "IAssetResolutionContext" }),
    (QAsm, Q + "RuntimeNpcAttachments", "FromSerializedNpcBlock", Q + "RuntimeNpcAttachments",
        new[] { Q + "Frame", Q + "SerializedNpcAttachments" }),
    (QAsm, Q + "InstanceDataStorageSystem", "Get", Q + "EntityData",
        new[] { Q + "EntityDataRef" }),
    (QAsm, Q + "InstanceDataStorageSystem", "Get", Q + "NpcData",
        new[] { Q + "NpcDataRef" }),
    (QAsm, Q + "InstanceDataStorageSystem", "Resolve", Q + "EntityDataRef",
        new[] { Q + "EntityDataId" }),
    (QAsm, Q + "EntityDataRef", "Get", Q + "EntityData",
        new[] { Q + "Frame" }),
    (QAsm, Q + "AffixSystem", "DistributeAffixes", "Void",
        new[] { Q + "Frame", Q + "EntityRef", Q + "NpcData" }),
    (QAsm, Q + "Frame", "TryGetPlayerRef", "System.Boolean",
        new[] { Q + "EntityRef", Q + "PlayerRef&" }),
    (QDet, Q + "PlayerRef", "get_IsValid", "System.Boolean",
        Array.Empty<string>()),
    (QDet, Q + "PlayerRef", "op_Implicit", Q + "PlayerRef",
        new[] { "System.Int32" }),
    (QAsm, Q + "StreamingAPI", "GetNodeContainingEntity", Q + "StreamingGraph.RuntimeStreamingNode",
        new[] { Q + "Frame", Q + "EntityRef", Q + "StreamingNodeKind" }),
    (QAsm, Q + "InfiniteDungeonAPI", "IsCrucibleRunInProgress", "System.Boolean",
        new[] { Q + "Frame" }),
    (QAsm, Q + "InfiniteDungeonAPI", "IsPlayerInsideCrucibleArea", "System.Boolean",
        new[] { Q + "Frame", Q + "RuntimeCharacterReference" }),
    (QAsm, Q + "BossBattleDirector", "IsActiveOrResettingState", "System.Boolean",
        new[] { Q + "BossBattleState" }),
    (QAsm, Q + "CinematicsSystem", "IsExecutingCinematic", "System.Boolean",
        new[] { Q + "Frame", Q + "EntityRef" }),
    (QAsm, Q + "NanoCinematicSystem", "IsExecutingCinematic", "System.Boolean",
        new[] { Q + "Frame", Q + "PlayerRef" }),
    (QAsm, Q + "RuntimeCharacterReference", "get_IsValid", "System.Boolean",
        Array.Empty<string>()),
    (QAsm, Q + "PolyNavMesh", "FindClosestTriangleAndPos", "System.Int32",
        new[] { Q + "Frame", FP3, FP, Q + "Mesh+DynamicData", FP3 + "&", "System.UInt32" }),
    (QAsm, Q + "PolyNavMesh", "FindTriangle", "System.Int32",
        new[] { Q + "Frame", FP3, Q + "Mesh+DynamicData", FP3 + "&", "System.UInt32", "System.Boolean", "System.Int32" }),
    (QAsm, Q + "NavMeshAPI", "GetActiveNavMeshFor", Q + "RuntimeNavigationData",
        new[] { Q + "Frame", FP3, "System.Boolean" }),
    (QAsm, Q + "AttributeComponent", "Clear", "Void",
        Array.Empty<string>()),
    (QAsm, Q + "StatsSystem+Npc", "DistributeAttributes", "Void",
        new[] { Q + "Frame", Q + "EntityRef", Q + "NpcData" }),
    (QAsm, Q + "StatsSystem", "UpdateStatsCache", "Void",
        new[] { Q + "Frame", Q + "EntityRef", Q + "AttributeComponent*", Q + "StatsComponent*" }),
    (QAsm, Q + "StatsSystem+Npc", "RestoreInitialStats", "Void",
        new[] { Q + "Frame", Q + "EntityRef", "System.Boolean" }),
    (QAsm, Q + "ProjectileData", "get_Speed", FP,
        Array.Empty<string>()),
    (QAsm, Q + "ProjectileData", "set_Speed", "Void",
        new[] { FP }),
    (QAsm, Q + "ProjectileData", "set_Allow3DRotation", "Void",
        new[] { "System.Boolean" }),
    (QAsm, Q + "ProjectileData", "set_AlignToVelocity", "Void",
        new[] { "System.Boolean" }),
    (QAsm, Q + "AiControl.ActionSelectionParams", "get_Additives",
        "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray`1<" + Q + "AiControl.WeightData>",
        Array.Empty<string>()),
    (QAsm, Q + "AiControl.ActionSelectionParams", "set_Additives", "Void",
        new[] { "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray`1<" + Q + "AiControl.WeightData>" }),
    (QAsm, Q + "AiControl.ActionSelectionParams+CooldownSettings", "set_ReceiveChannels", "Void",
        new[] { Q + "AiControl.CooldownChannel" }),
    (QAsm, Q + "AiControl.ActionSelectionParams+CooldownSettings", "set_CooldownEvents", "Void",
        new[] { "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray`1<" + Q + "AiControl.CooldownEventData>" }),
    (FAsm, F + "EntityView", "get_m_actionViewMap",
        "Il2CppSystem.Collections.Generic.Dictionary`2<" + Q + "AssetGuid," + F + "ActionView>",
        Array.Empty<string>()),
    (QEng, Q + "IAssetSerializerExtensions", "AssetToByteArray", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray`1<System.Byte>",
        new[] { Q + "IAssetSerializer", Q + "AssetObject" }),
    (QEng, Q + "IAssetSerializerExtensions", "AssetsFromByteArray", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.AssetObject>",
        new[] { Q + "IAssetSerializer", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray`1<System.Byte>" }),
    (WAsm, "Il2Cpp.AkSoundEngine", "PostEvent", "System.UInt32",
        new[] { "System.UInt32", "System.UInt64" }),
    (WAsm, "Il2Cpp.AkSoundEngine", "StopAll", "Void",
        new[] { "System.UInt64" }),
    (WAsm, "Il2Cpp.AkSoundEngine", "IsInitialized", "System.Boolean",
        Array.Empty<string>()),
    (FAsm, F + "RagdollCharacterDeathView", "Reset", "Void",
        Array.Empty<string>()),
    (FAsm, F + "RagdollCharacterDeathView", "Init", "Void",
        Array.Empty<string>()),
    (FAsm, F + "CharacterViewEffects", "CollectCharacterRenderers", "Void",
        Array.Empty<string>()),
    (FAsm, F + "CharacterViewEffects", "get_CharacterReactiveForces", "Il2Cpp.CharacterReactiveForces",
        Array.Empty<string>()),
    (FAsm, "Il2Cpp.CharacterReactiveForces", "set_m_pelvisTransform", "Void",
        new[] { "UnityEngine.Transform" }),
    (FAsm, "Il2Cpp.CharacterReactiveForces", "set_m_firstPositionUpdate", "Void",
        new[] { "System.Boolean" }),
    (FAsm, "Il2Cpp.CharacterReactiveForces", "OnReturnedToPool", "Void",
        Array.Empty<string>()),
    (FAsm, "Il2Cpp.PairedActionView", "get_AttackerCharacterView", F + "CharacterView",
        Array.Empty<string>()),
    (FAsm, "Il2Cpp.PairedActionView", "get_AttackerEntity", Q + "EntityRef",
        Array.Empty<string>()),
    (FAsm, "Il2Cpp.PairedActionView", "get_AttackerTimeline", T + "MoonTimeline",
        Array.Empty<string>()),
    (TAsm, T + "MoonTimeline", "get_MarkerRecords", "Il2CppSystem.Collections.Generic.List`1<" + T + "TimelineMarkerRecord>",
        Array.Empty<string>()),
    (TAsm, T + "MoonTimeline", "RemoveMarkerRecord", "Void",
        new[] { T + "EntityId" }),
    (TAsm, T + "TimelineMarkerRecord", "get_ConstrainedTo", T + "EntityId",
        Array.Empty<string>()),
    (TAsm, T + "TimelineMarkerRecord", "get_m_id", T + "EntityId",
        Array.Empty<string>()),
    (FAsm, F + "CharacterView", "get_GroundMovementView", F + "CharacterGroundMovementActionView",
        Array.Empty<string>()),
    (FAsm, F + "CharacterView", "get_CharacterMovementSoundsHandler", F + "CharacterMovementSoundsHandler",
        Array.Empty<string>()),
    (FAsm, F + "MovementSoundsHandler", "get_m_isScreaming", "System.Boolean",
        Array.Empty<string>()),
    (FAsm, F + "MovementSoundsHandler", "set_m_isScreaming", "Void",
        new[] { "System.Boolean" }),
    (FAsm, F + "CharacterView", "get_TargetLockIndicatorTransform", "UnityEngine.Transform",
        Array.Empty<string>()),
    (FAsm, F + "CharacterView", "set_TargetLockIndicatorTransform", "Void",
        new[] { "UnityEngine.Transform" }),
    (FAsm, F + "CharacterView", "get_TargetLockIndicators", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<" + F + "CharacterView+TargetLockIndicator>",
        Array.Empty<string>()),
    (FAsm, F + "CharacterView+TargetLockIndicator", "get_Transform", "UnityEngine.Transform",
        Array.Empty<string>()),
    (FAsm, F + "CharacterViewAvatar", "get_Root", "UnityEngine.Transform",
        Array.Empty<string>()),
    (FAsm, F + "CharacterViewAvatar", "get_Pelvis", "UnityEngine.Transform",
        Array.Empty<string>()),
    (FAsm, F + "CharacterView", "get_CameraTarget", F + "CameraTarget",
        Array.Empty<string>()),
    (FAsm, F + "EntityView", "get_StatsViewVerticalOffset", "System.Single",
        Array.Empty<string>()),
    (FAsm, F + "EntityView", "set_StatsViewVerticalOffset", "Void",
        new[] { "System.Single" }),
    (FAsm, F + "CharacterGroundMovementActionView", "get_MovementAnimation", "Il2CppMoon.MoonAnimation",
        Array.Empty<string>()),
    (FAsm, F + "CharacterGroundMovementActionView", "set_MovementAnimation", "Void",
        new[] { "Il2CppMoon.MoonAnimation" }),
    (FAsm, F + "CharacterGroundMovementActionView", "set_m_activeMovementAnimation", "Void",
        new[] { "Il2CppMoon.MoonAnimation" }),
    (FAsm, F + "SingleBossHealthBarStrategy", "UpdateHud", "Void",
        new[] { "System.Single" }),
    (FAsm, F + "SingleBossHealthBarStrategy", "UpdateTrackedEntity", "Void",
        new[] { Q + "EntityRef", "System.Single", "System.Single", "System.Int32" }),
    (FAsm, F + "BossStatsView", "ReleaseViewStrategy", "Void",
        Array.Empty<string>()),
    (FAsm, F + "ABossHealthBarStrategy", "Initialize", "Void",
        new[] { F + "BossStatsView", "System.Int32", Q + "EntityRef" }),
    (FAsm, F + "Core", "get_SettingsData", F + "SettingsData",
        Array.Empty<string>()),
    (FAsm, F + "Core", "get_Instance", F + "Core",
        Array.Empty<string>()),
    (FAsm, F + "Core", "get_IsDearImguiTakingInput", "System.Boolean",
        Array.Empty<string>()),
    (FAsm, F + "Core", "get_Revised_Input", F + "RevisedInput",
        Array.Empty<string>()),
    (FAsm, F + "SettingsData", "get_Account", F + "SettingsData+AccountSettings",
        Array.Empty<string>()),
    (FAsm, F + "SettingsData+AccountSettings", "get_Language", F + "Language",
        Array.Empty<string>()),
    (FAsm, F + "SettingsData+AccountSettings", "get_LastKnownSteamLanguage", "System.String",
        Array.Empty<string>()),
    (FAsm, F + "PlayerUIService", "get_Instance", F + "PlayerUIService",
        Array.Empty<string>()),
    (FAsm, F + "PlayerUIService", "get_PlayerMenu", "Il2Cpp.PlayerMenu",
        Array.Empty<string>()),
    (FAsm, "Il2Cpp.PlayerMenu", "get_IsOpen", "System.Boolean",
        Array.Empty<string>()),
    (FAsm, F + "RevisedInput", "get_CinematicLock", "System.Boolean",
        Array.Empty<string>()),
    (FAsm, F + "RevisedInput", "get_DoingRemap", "System.Boolean",
        Array.Empty<string>()),
    (FAsm, F + "RevisedInput", "GetCategoryActiveState", "System.Boolean",
        new[] { "System.Int32" }),
    (UCore, "UnityEngine.Time", "get_timeScale", "System.Single",
        Array.Empty<string>()),
    (UCore, "UnityEngine.Time", "get_deltaTime", "System.Single",
        Array.Empty<string>()),
    (UCore, "UnityEngine.Component", "GetComponent", "UnityEngine.Component",
        new[] { "Il2CppSystem.Type" }),
    (UCore, "UnityEngine.Component", "GetComponents", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<UnityEngine.Component>",
        new[] { "Il2CppSystem.Type" }),
    (UCore, "UnityEngine.Behaviour", "get_enabled", "System.Boolean",
        Array.Empty<string>()),
    (UCore, "UnityEngine.Behaviour", "set_enabled", "Void",
        new[] { "System.Boolean" }),
    (UCore, "UnityEngine.Transform", "SetParent", "Void",
        new[] { "UnityEngine.Transform", "System.Boolean", "System.Boolean" }),
    (UCore, "UnityEngine.Renderer", "get_enabled", "System.Boolean",
        Array.Empty<string>()),
    (UCore, "UnityEngine.Renderer", "set_enabled", "Void",
        new[] { "System.Boolean" }),
};

foreach (var api in requiredApis)
{
    int c = CountMethod(api.Item1, api.Item2, api.Item3, api.Item4, api.Item5);
    if (c != 1)
        throw new Exception($"FAIL: required API missing ({c}): {api.Item2}.{api.Item3}({string.Join(", ", api.Item5)}) -> {api.Item4}");
}
Console.WriteLine($"PASS: all {requiredApis.Length} required native APIs verified.");

// 4. Verify all critical explicit struct field layouts (including ActionComponent/ActionRuntime/PawnComponent/PairedActionComponent).
var expectedOffsets = new[]
{
    (Q + "MinionComponent", "Parent", Q + "EntityRef", 0x08),
    (Q + "TeamComponent", "Data", Q + "AssetRefTeamData", 0x00),
    (Q + "TransformComponent", "RawPosition", FP3, 0x08),
    (Q + "ProjectileComponent", "InstigatorRef", Q + "EntityRef", 0x30),
    (Q + "RaisedMinionComponent", "Owner", Q + "EntityRef", 0x10),
    (Q + "ActionComponent", "CurrentExecutionRequestId", Q + "ActionComponent+_CurrentExecutionRequestId_e__FixedBuffer", 0x14),
    (Q + "ActionComponent", "_Data_", Q + "ActionComponent+__Data__e__FixedBuffer", 0x30),
    (Q + "ActionComponent", "ActionCtx", Q + "ActionRuntime", 0x70),
    (Q + "ActionRuntime", "Time", FP, 0x68),
    (Q + "PawnComponent", "ControllerRef", Q + "EntityRef", 0x00),
    (Q + "PawnComponent", "InteractionControllerRef", Q + "EntityRef", 0x08),
    (Q + "PairedActionComponent", "Data", Q + "AssetRefPairedActionData", 0x00),
    (Q + "PairedActionComponent", "InstanceData", Q + "PairedActionInstanceData", 0x08),
    (Q + "PairedActionInstanceData", "FailedLockVictim", Q + "QBoolean", 0x10),
    (Q + "PairedActionInstanceData", "VictimLocked", Q + "QBoolean", 0x1C),
    (Q + "PairedActionInstanceData", "WasVictimLocked", Q + "QBoolean", 0x24),
    (Q + "PairedActionInstanceData", "Victim", Q + "EntityRef", 0x38),
    (Q + "PairedActionInstanceData", "Time", FP, 0x48),
    (Q + "LevelComponent", "m_level", "System.Int32", 0x00),
    (Q + "LevelComponent", "m_levelOffset", "System.Int32", 0x04),
    (Q + "UseNavDataComponent", "NavDataIndex", Q + "RuntimeNavigationDataRef", 0x00),
    (Q + "RuntimeNavigationDataRef", "m_index", "System.Int32", 0x00),
    (Q + "CorpseMarkerComponent", "OriginalNpcData", Q + "NpcDataRef", 0x00),
    (Q + "CorpseMarkerComponent", "IsConsumed", Q + "QBoolean", 0x04),
    (Q + "RealmEventData", "Kind", Q + "RealmEventDataKind", 0x00),
    (Q + "RealmEventData", "Data", Q + "RealmEventData+Raw", 0x01),
    (Q + "BossKillEvent", "Boss", Q + "AssetRefNpcData", 0x04),
    (Q + "PlayerDeathEvent", "KillerEnemy", Q + "AssetRefNpcData", 0x04),
    (Q + "EnemyKillEvent", "Enemy", Q + "AssetRefNpcData", 0x04),
    (Q + "AssetGuid", "Value", "System.Int64", 0x00),
    (Q + "EntityRef", "Raw", "System.UInt64", 0x00),
    (Q + "AiControl.WeightData", "Parameter", Q + "AiControl.WeightType", 0x00),
    (Q + "AiControl.WeightData", "PackedBits", "System.Int32", 0x04),
    (Q + "AiControl.WeightData", "Key0", "Il2CppPhoton.Deterministic.FPVector2", 0x08),
    (Q + "AiControl.WeightData", "Key1", "Il2CppPhoton.Deterministic.FPVector2", 0x18),
    (Q + "AiControl.VariableCooldown", "BaseValue", FP, 0x00),
    (Q + "AiControl.VariableCooldown", "VariationFrac", FP, 0x08),
    (Q + "AiControl.CooldownEventData", "Type", Q + "AiControl.CooldownEventType", 0x00),
    (Q + "AiControl.CooldownEventData", "Target", Q + "AiControl.CooldownEventTarget", 0x01),
    (Q + "AiControl.CooldownEventData", "Channels", Q + "AiControl.CooldownChannel", 0x04),
    (Q + "AiControl.CooldownEventData", "Operation", Q + "AiControl.CooldownOperation", 0x08),
    (Q + "AiControl.CooldownOperation", "Type", Q + "AiControl.CooldownOperationType", 0x00),
    (Q + "AiControl.CooldownOperation", "Value", FP, 0x08),
    (Q + "AiControl.CooldownOperation", "VariationFrac", FP, 0x10),
    (T + "EntityId", "Id", "System.Int32", 0x00),
    (FP, "RawValue", "System.Int64", 0x00),
};

foreach (var off in expectedOffsets)
{
    if (!explicitLayouts.Contains(off.Item1))
        throw new Exception($"FAIL: expected ExplicitLayout on {off.Item1}");
    if (!fieldLayouts.Contains(off))
        throw new Exception($"FAIL: field layout mismatch on {off.Item1}.{off.Item2} ({off.Item3} @ 0x{off.Item4:X})");
}
Console.WriteLine($"PASS: all {expectedOffsets.Length} explicit struct field offsets verified.");

// 4b. Verify IL2CPP native field pointers resolved dynamically at runtime
//     (MovementComponent.Internal @ 0x80 + MovementInternal.IsKnockdown @ 0x14 = 0x94;
//      SingleBossHealthBarStrategy.m_trackedBossEntity @ 0x30).
var expectedNativeFields = new[]
{
    (Q + "MovementComponent", "NativeFieldInfoPtr_Internal", "System.IntPtr"),
    (Q + "MovementInternal", "NativeFieldInfoPtr_IsKnockdown", "System.IntPtr"),
    (F + "SingleBossHealthBarStrategy", "NativeFieldInfoPtr_m_trackedBossEntity", "System.IntPtr"),
    (F + "HeroDamageAudioObserver+AudioPackage", "NativeFieldInfoPtr_DefenderView", "System.IntPtr"),
    (F + "EntityView", "NativeFieldInfoPtr_PrimarySoundHost", "System.IntPtr"),
};

foreach (var nf in expectedNativeFields)
{
    if (!fieldLayouts.Any(fl => fl.Type == nf.Item1 && fl.Field == nf.Item2 && fl.FieldType == nf.Item3))
        throw new Exception($"FAIL: missing expected IL2CPP ValueType native field pointer {nf.Item1}.{nf.Item2} ({nf.Item3})");
}
Console.WriteLine($"PASS: all {expectedNativeFields.Length} IL2CPP ValueType native field pointers verified.");

// 5. Inspect compiled NRFWWingedMother.dll metadata (assembly attributes, IMGUI/crypto/save/generic bans).
using var pluginStream = File.OpenRead(pluginDll);
using var pluginPe = new PEReader(pluginStream);
var pr = pluginPe.GetMetadataReader();

var asmRefs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
foreach (var arh in pr.AssemblyReferences)
    asmRefs.Add(pr.GetString(pr.GetAssemblyReference(arh).Name));

if (asmRefs.Contains("UnityEngine.IMGUIModule"))
    throw new Exception("FAIL: NRFWWingedMother references UnityEngine.IMGUIModule (T-135 violation).");
Console.WriteLine("PASS: zero UnityEngine.IMGUIModule assembly references.");

bool hasMelonInfo = false;
bool hasExcavationLine = false;
foreach (var handle in pr.GetAssemblyDefinition().GetCustomAttributes())
{
    var attr = pr.GetCustomAttribute(handle);
    if (attr.Constructor.Kind != HandleKind.MemberReference) continue;
    var parent = pr.GetMemberReference((MemberReferenceHandle)attr.Constructor).Parent;
    if (parent.Kind != HandleKind.TypeReference) continue;
    var type = pr.GetTypeReference((TypeReferenceHandle)parent);
    if (pr.StringComparer.Equals(type.Name, "MelonInfoAttribute"))
    {
        var blob = pr.GetBlobReader(attr.Value);
        blob.ReadUInt16();
        blob.ReadSerializedString();
        string name = blob.ReadSerializedString();
        if (name == "NRFW Winged Mother")
            hasMelonInfo = true;
    }
    if (pr.StringComparer.Equals(type.Namespace, "System.Reflection") &&
        pr.StringComparer.Equals(type.Name, "AssemblyMetadataAttribute"))
    {
        var blob = pr.GetBlobReader(attr.Value);
        if (blob.ReadUInt16() == 1 && blob.ReadSerializedString() == "NrfwLine" && blob.ReadSerializedString() == "excavation")
            hasExcavationLine = true;
    }
}

if (!hasMelonInfo)
    throw new Exception("FAIL: MelonInfo name is not 'NRFW Winged Mother'.");
if (!hasExcavationLine)
    throw new Exception("FAIL: AssemblyMetadata NrfwLine=excavation is missing.");
Console.WriteLine("PASS: MelonInfo ('NRFW Winged Mother') and AssemblyMetadata (NrfwLine=excavation) verified.");

foreach (var trh in pr.TypeReferences)
{
    var tr = pr.GetTypeReference(trh);
    string ns = pr.GetString(tr.Namespace);
    string tn = pr.GetString(tr.Name);
    if (ns == "System.Security.Cryptography" && (tn.StartsWith("SHA", StringComparison.Ordinal) || tn == "MD5" || tn == "HashAlgorithm"))
        throw new Exception("FAIL: forbidden local file hash API reference: " + ns + "." + tn);
    if (ns == "UnityEngine" && (tn == "GUI" || tn == "GUILayout" || tn == "GUIStyle" || tn == "GUIContent"))
        throw new Exception("FAIL: forbidden IMGUI type reference (T-135): " + ns + "." + tn);
}
Console.WriteLine("PASS: zero crypto/hash API or IMGUI type references.");

string[] forbiddenSaveMembers =
{
    "RemoveWorldEventFlags",
    "SetWorldEventFlags",
    "AddWorldEventFlags",
    "CompleteQuest",
    "ResetState",
};
var bannedEntityRefExtMethods = new HashSet<string>(StringComparer.Ordinal)
{
    "Has",
    "Get",
    "GetData",
    "TryGet",
};

foreach (var mrh in pr.MemberReferences)
{
    var mr = pr.GetMemberReference(mrh);
    string memberName = pr.GetString(mr.Name);
    if (forbiddenSaveMembers.Contains(memberName))
        throw new Exception($"FAIL: compiled plugin references forbidden persistent-progress mutation API: {memberName}");

    if (mr.GetKind() != MemberReferenceKind.Method) continue;
    string ownerType = mr.Parent.Kind == HandleKind.TypeReference
        ? provider.GetTypeFromReference(pr, (TypeReferenceHandle)mr.Parent, 0)
        : mr.Parent.Kind == HandleKind.TypeSpecification
            ? provider.GetTypeFromSpecification(pr, null, (TypeSpecificationHandle)mr.Parent, 0)
            : null;
    if (string.IsNullOrEmpty(ownerType)) continue;

    string rawOwner = StripGenericArgs(ownerType);
    var msig = mr.DecodeMethodSignature(provider, null);

    if (rawOwner == "Il2CppQuantum.EntityRefExtensions" && bannedEntityRefExtMethods.Contains(memberName))
        throw new Exception($"FAIL: banned unspecialized IL2CPP generic call: {rawOwner}.{memberName}");

    if ((rawOwner == "Il2CppQuantum.Frame" || rawOwner == "Il2CppQuantum.Core.FrameBase") &&
        (memberName == "GetComponentIterator" || (memberName == "FindAsset" && msig.GenericParameterCount > 0)))
        throw new Exception($"FAIL: banned unspecialized IL2CPP generic call: {rawOwner}.{memberName}");

    if (rawOwner == "UnityEngine.Transform" && memberName == "SetParent" &&
        msig.ParameterTypes.Length == 2 &&
        msig.ParameterTypes[0] == "UnityEngine.Transform" &&
        msig.ParameterTypes[1] == "System.Boolean")
        throw new Exception("FAIL: compiled plugin calls stripped 2-arg UnityEngine.Transform.SetParent(Transform, bool) stub.");

    // Playtest blocker gate: Il2CppInterop out-pointer wrappers emit System.UIntPtr..ctor(IntPtr), missing in .NET 6.0.36.
    if (rawOwner == "Il2CppQuantum.AiUtils" && memberName == "TryGetAiControllerComponentFromPawn")
        throw new Exception("FAIL: compiled plugin calls Il2CppQuantum.AiUtils.TryGetAiControllerComponentFromPawn (UIntPtr..ctor MissingMethodException in .NET 6.0.36); resolve PawnComponent->ControllerRef directly.");

    // Playtest blocker gate: SingleBossHealthBarStrategy.get_m_trackedBossEntity hits Il2CppInterop PointerToValueGeneric<EntityRef> double-boxing bug.
    if (rawOwner == F + "SingleBossHealthBarStrategy" && memberName == "get_m_trackedBossEntity")
        throw new Exception("FAIL: compiled plugin calls SingleBossHealthBarStrategy.get_m_trackedBossEntity (double-boxing bug); read NativeFieldInfoPtr_m_trackedBossEntity offset directly.");

    // Playtest Run-3 Cerim-scream gate (Ruling 2): mutating EntityView.PrimarySoundHost arms native
    // MovementSoundsHandler DeathFall (CharacterType=0 Hero -> CustomVoiceSwitch=Hero -> playerVOXMaleADeathFall).
    if (rawOwner == F + "EntityView" && memberName == "set_PrimarySoundHost")
        throw new Exception("FAIL: compiled plugin calls EntityView.set_PrimarySoundHost (arms native Cerim DeathFall scream); keep mod SoundHost private in WingedMotherViews.");
}
Console.WriteLine("PASS: zero forbidden save-mutation calls, zero banned IL2CPP generics, zero 2-arg Transform.SetParent, zero get_m_trackedBossEntity, and zero EntityView.set_PrimarySoundHost calls.");

// 6. Verify ALL 19 compiled Harmony callback methods across Assets, Simulation, Views, and BossHud.
const string P = "NRFW.WingedMother.";
var allCallbacks = new[]
{
    // WingedMotherAssets (1)
    (Holder: P + "WingedMotherAssets", Callback: "AfterContentInit", IsPrefix: false,
        Asm: QAsm, Type: Q + "InitializeContentSystem", Method: "OnInit", Ret: "Void",
        Args: new[] { Q + "Frame" }),
    // WingedMotherSimulation (6)
    (Holder: P + "WingedMotherSimulation", Callback: "AfterCreateSystems", IsPrefix: false,
        Asm: QAsm, Type: Q + "SystemSetup", Method: "CreateSystems",
        Ret: "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>",
        Args: new[] { Q + "RuntimeConfig", Q + "SimulationConfig" }),
    (Holder: P + "WingedMotherSimulation", Callback: "AfterEndOfFrame", IsPrefix: false,
        Asm: QAsm, Type: Q + "EndOfFrameSystem", Method: "Update", Ret: "Void",
        Args: new[] { Q + "Frame" }),
    (Holder: P + "WingedMotherSimulation", Callback: "AfterUpdateMinionSpawns", IsPrefix: false,
        Asm: QAsm, Type: Q + "ActionData", Method: "UpdateMinionSpawns", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "EntityRef", FP, FP }),
    (Holder: P + "WingedMotherSimulation", Callback: "BeforeScreamSpawn", IsPrefix: true,
        Asm: QAsm, Type: Q + "SpiderBatBossScreamAttackData", Method: "Spawn", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Holder: P + "WingedMotherSimulation", Callback: "BeforeLaunchFrenzyProjectile", IsPrefix: true,
        Asm: QAsm, Type: Q + "PhaseTransitioningProjectileAttackData", Method: "LaunchProjectile", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "EntityRef", FP3, Q + "PredictedSpawnId" }),
    (Holder: P + "WingedMotherSimulation", Callback: "BeforeStoreEntitySaveData", IsPrefix: true,
        Asm: QAsm, Type: Q + "GameSaveData", Method: "StoreEntitySaveData", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "EntityRef", Q + "AssetGuid" }),
    // WingedMotherViews (7)
    (Holder: P + "WingedMotherViews", Callback: "BeforeGetActionView", IsPrefix: true,
        Asm: FAsm, Type: F + "EntityView", Method: "GetActionView", Ret: F + "ActionView",
        Args: new[] { Q + "ActionData", "System.Boolean&" }),
    (Holder: P + "WingedMotherViews", Callback: "BeforeOnBoundToEntity", IsPrefix: true,
        Asm: FAsm, Type: F + "CharacterView", Method: "OnBoundToEntity", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Holder: P + "WingedMotherViews", Callback: "AfterOnBoundToEntity", IsPrefix: false,
        Asm: FAsm, Type: F + "CharacterView", Method: "OnBoundToEntity", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Holder: P + "WingedMotherViews", Callback: "BeforeOnUnboundFromEntity", IsPrefix: true,
        Asm: FAsm, Type: F + "CharacterView", Method: "OnUnboundFromEntity", Ret: "Void",
        Args: Array.Empty<string>()),
    (Holder: P + "WingedMotherViews", Callback: "BeforeOnReturnedToPool", IsPrefix: true,
        Asm: FAsm, Type: F + "CharacterView", Method: "OnReturnedToPool", Ret: "Void",
        Args: Array.Empty<string>()),
    (Holder: P + "WingedMotherViews", Callback: "BeforeEntityViewOnDestroy", IsPrefix: true,
        Asm: FAsm, Type: F + "EntityView", Method: "OnDestroy", Ret: "Void",
        Args: Array.Empty<string>()),
    (Holder: P + "WingedMotherViews", Callback: "AfterPairedActionViewOnBoundToEntity", IsPrefix: false,
        Asm: FAsm, Type: "Il2Cpp.PairedActionView", Method: "OnBoundToEntity", Ret: "Void",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    // WingedMotherBossHud (5)
    (Holder: P + "WingedMotherBossHud", Callback: "BeforeUpdateHud", IsPrefix: true,
        Asm: FAsm, Type: F + "BossStatsView", Method: "UpdateHud", Ret: "Void",
        Args: new[] { Q + "Frame", "System.Single", Q + "EntityRef" }),
    (Holder: P + "WingedMotherBossHud", Callback: "AfterIsBoss", IsPrefix: false,
        Asm: QAsm, Type: Q + "NpcAPI", Method: "IsBoss", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Holder: P + "WingedMotherBossHud", Callback: "AfterNpcShouldShowHealthBar", IsPrefix: false,
        Asm: QAsm, Type: Q + "NpcEntityData", Method: "ShouldShowHealthBar", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Holder: P + "WingedMotherBossHud", Callback: "AfterGenericNpcShouldShowHealthBar", IsPrefix: false,
        Asm: QAsm, Type: Q + "GenericNpcEntityData", Method: "ShouldShowHealthBar", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "EntityRef" }),
    (Holder: P + "WingedMotherBossHud", Callback: "AfterGetFirstValidBossInZone", IsPrefix: false,
        Asm: QAsm, Type: Q + "BossBattleAPI", Method: "GetFirstValidBossInZone", Ret: Q + "EntityRef",
        Args: new[] { Q + "Frame", "System.Int32" }),
};

foreach (var cb in allCallbacks)
{
    var targetMeta = FindUniqueMethod(cb.Asm, cb.Type, cb.Method, cb.Ret, cb.Args);
    var holderTh = pr.TypeDefinitions.Single(t => provider.GetTypeFromDefinition(pr, t, 0) == cb.Holder);
    var cbHandle = pr.GetTypeDefinition(holderTh).GetMethods()
        .Single(m => pr.GetString(pr.GetMethodDefinition(m).Name) == cb.Callback);
    var cbMethod = pr.GetMethodDefinition(cbHandle);

    if (!cbMethod.Attributes.HasFlag(MethodAttributes.Static))
        throw new Exception($"FAIL: Harmony callback {cb.Holder}.{cb.Callback} must be static.");

    var cbSig = cbMethod.DecodeSignature(provider, null);

    foreach (var ph in cbMethod.GetParameters())
    {
        var param = pr.GetParameter(ph);
        if (param.SequenceNumber == 0) continue;
        string pname = pr.GetString(param.Name);
        string actualType = cbSig.ParameterTypes[param.SequenceNumber - 1];

        if (pname == "__instance")
        {
            if (targetMeta.Static)
                throw new Exception($"FAIL: callback {cb.Holder}.{cb.Callback} declares __instance for static target {cb.Type}.{cb.Method}");
            if (actualType != cb.Type && actualType != cb.Type + "&")
                throw new Exception($"FAIL: callback {cb.Holder}.{cb.Callback} param __instance has {actualType}; expected {cb.Type}");
        }
        else if (pname == "__result")
        {
            if (cb.Ret == "Void")
                throw new Exception($"FAIL: callback {cb.Holder}.{cb.Callback} declares __result for Void target {cb.Type}.{cb.Method}");
            if (actualType != cb.Ret && actualType != cb.Ret + "&")
                throw new Exception($"FAIL: callback {cb.Holder}.{cb.Callback} param __result has {actualType}; expected {cb.Ret}");
        }
        else if (pname.StartsWith("__", StringComparison.Ordinal) && int.TryParse(pname.Substring(2), out int idx))
        {
            if (idx < 0 || idx >= cb.Args.Length)
                throw new Exception($"FAIL: callback {cb.Holder}.{cb.Callback} param {pname} out of bounds for {cb.Type}.{cb.Method} ({cb.Args.Length} args)");
            string expectedArg = cb.Args[idx];
            bool ok = expectedArg.EndsWith("&", StringComparison.Ordinal)
                ? actualType == expectedArg
                : (actualType == expectedArg || actualType == expectedArg + "&");
            if (!ok)
                throw new Exception($"FAIL: callback {cb.Holder}.{cb.Callback} param {pname} has {actualType}; expected {expectedArg}");
        }
        else
        {
            throw new Exception($"FAIL: unexpected Harmony parameter name '{pname}' on {cb.Holder}.{cb.Callback}");
        }
    }

    if (cbSig.ReturnType != "Void" && !(cb.IsPrefix && cbSig.ReturnType == "System.Boolean"))
        throw new Exception($"FAIL: invalid Harmony callback return type on {cb.Holder}.{cb.Callback}: {cbSig.ReturnType}");
}
Console.WriteLine($"PASS: all {allCallbacks.Length} compiled Harmony callbacks (Assets/Simulation/Views/BossHud) verified.");

// 6b. Verify NativeHook target & compiled detour for RecentEventsLog.Add (avoids 21-byte RealmEventData Harmony ABI trap).
if (CountMethod(QAsm, Q + "RecentEventsLog", "Add", "Void", new[] { Q + "Frame", Q + "RealmEventData" }) != 1)
    throw new Exception("FAIL: NativeHook target Il2CppQuantum.RecentEventsLog.Add(Frame, RealmEventData) -> Void missing.");
if (!fieldLayouts.Any(fl => fl.Type == Q + "RecentEventsLog" &&
        fl.Field == "NativeMethodInfoPtr_Add_Internal_Static_Void_Frame_RealmEventData_0" &&
        fl.FieldType == "System.IntPtr"))
    throw new Exception("FAIL: NativeHook field Il2CppQuantum.RecentEventsLog.NativeMethodInfoPtr_Add_Internal_Static_Void_Frame_RealmEventData_0 (System.IntPtr) missing.");
{
    var simTh = pr.TypeDefinitions.Single(t => provider.GetTypeFromDefinition(pr, t, 0) == P + "WingedMotherSimulation");
    var detourHandle = pr.GetTypeDefinition(simTh).GetMethods()
        .Single(m => pr.GetString(pr.GetMethodDefinition(m).Name) == "DetourRecentEventsLogAdd");
    var detourMethod = pr.GetMethodDefinition(detourHandle);
    if (!detourMethod.Attributes.HasFlag(MethodAttributes.Static))
        throw new Exception("FAIL: NativeHook detour WingedMotherSimulation.DetourRecentEventsLogAdd must be static.");
    var detourSig = detourMethod.DecodeSignature(provider, null);
    var expectedDetourArgs = new[] { "System.IntPtr", "System.Byte*", "System.IntPtr" };
    if (detourSig.ReturnType != "Void" || !detourSig.ParameterTypes.SequenceEqual(expectedDetourArgs))
        throw new Exception($"FAIL: NativeHook detour signature mismatch on DetourRecentEventsLogAdd: ({string.Join(", ", detourSig.ParameterTypes)}) -> {detourSig.ReturnType}");
}
Console.WriteLine("PASS: NativeHook target (RecentEventsLog.Add), NativeMethodInfoPtr, and compiled DetourRecentEventsLogAdd verified.");

// 6b-2. Verify NativeHook target & compiled detour for WwiseWeaponCompanion.OnWeaponStrikeConnected (scoped boss hit-audio borrow).
if (CountMethod(FAsm, "Il2Cpp.WwiseWeaponCompanion", "OnWeaponStrikeConnected", "Void", new[] { F + "HeroDamageAudioObserver+AudioPackage" }) != 1)
    throw new Exception("FAIL: NativeHook target Il2Cpp.WwiseWeaponCompanion.OnWeaponStrikeConnected(AudioPackage) -> Void missing.");
if (!fieldLayouts.Any(fl => fl.Type == "Il2Cpp.WwiseWeaponCompanion" &&
        fl.Field == "NativeMethodInfoPtr_OnWeaponStrikeConnected_Public_Void_AudioPackage_0" &&
        fl.FieldType == "System.IntPtr"))
    throw new Exception("FAIL: NativeHook field Il2Cpp.WwiseWeaponCompanion.NativeMethodInfoPtr_OnWeaponStrikeConnected_Public_Void_AudioPackage_0 (System.IntPtr) missing.");
{
    var viewsTh = pr.TypeDefinitions.Single(t => provider.GetTypeFromDefinition(pr, t, 0) == P + "WingedMotherViews");
    var detourHandle = pr.GetTypeDefinition(viewsTh).GetMethods()
        .Single(m => pr.GetString(pr.GetMethodDefinition(m).Name) == "DetourOnWeaponStrikeConnected");
    var detourMethod = pr.GetMethodDefinition(detourHandle);
    if (!detourMethod.Attributes.HasFlag(MethodAttributes.Static))
        throw new Exception("FAIL: NativeHook detour WingedMotherViews.DetourOnWeaponStrikeConnected must be static.");
    var detourSig = detourMethod.DecodeSignature(provider, null);
    var expectedDetourArgs = new[] { "System.IntPtr", "System.Byte*", "System.IntPtr" };
    if (detourSig.ReturnType != "Void" || !detourSig.ParameterTypes.SequenceEqual(expectedDetourArgs))
        throw new Exception($"FAIL: NativeHook detour signature mismatch on DetourOnWeaponStrikeConnected: ({string.Join(", ", detourSig.ParameterTypes)}) -> {detourSig.ReturnType}");
}
Console.WriteLine("PASS: NativeHook target (WwiseWeaponCompanion.OnWeaponStrikeConnected), NativeMethodInfoPtr, and compiled DetourOnWeaponStrikeConnected verified.");

// 6c. Permanent T-015/T-162/T-163 CoreCLR Virtual-Hook Deferral Gate (P29-G-CRITICAL-1):
//     Verify OnInitializeMelon preloads descendant MethodTables and NEVER installs virtual View/HUD hooks directly,
//     OnLateInitializeMelon exists, InstallDeferredViewAndHudHooks installs View+HUD hooks, and OnDeinitializeMelon
//     cleanly detaches the NativeHook.
{
    var internalMethodTokens = new Dictionary<int, string>();
    foreach (var th in pr.TypeDefinitions)
    {
        string tn = provider.GetTypeFromDefinition(pr, th, 0);
        foreach (var mh in pr.GetTypeDefinition(th).GetMethods())
        {
            var md = pr.GetMethodDefinition(mh);
            internalMethodTokens[MetadataTokens.GetToken(mh)] = tn + "." + pr.GetString(md.Name);
        }
    }

    var modTh = pr.TypeDefinitions.Single(t => provider.GetTypeFromDefinition(pr, t, 0) == P + "WingedMotherMod");
    var modMethods = pr.GetTypeDefinition(modTh).GetMethods()
        .ToDictionary(m => pr.GetString(pr.GetMethodDefinition(m).Name), m => pr.GetMethodDefinition(m), StringComparer.Ordinal);

    if (!modMethods.TryGetValue("OnInitializeMelon", out var onInitMethod))
        throw new Exception("FAIL: WingedMotherMod.OnInitializeMelon not found.");
    if (!modMethods.TryGetValue("OnLateInitializeMelon", out var onLateInitMethod))
        throw new Exception("FAIL: WingedMotherMod.OnLateInitializeMelon missing (required for T-015/T-162/T-163 deferred view hook handoff).");
    if (!modMethods.TryGetValue("InstallDeferredViewAndHudHooks", out var deferredMethod))
        throw new Exception("FAIL: WingedMotherMod.InstallDeferredViewAndHudHooks not found.");
    if (!modMethods.TryGetValue("OnDeinitializeMelon", out var onDeinitMethod))
        throw new Exception("FAIL: WingedMotherMod.OnDeinitializeMelon not found.");

    var onInitCalls = CollectInternalCalls(pluginPe, onInitMethod, internalMethodTokens);
    if (!onInitCalls.Contains(P + "WingedMotherMod.PreloadVirtualHookMetadata"))
        throw new Exception("FAIL: WingedMotherMod.OnInitializeMelon must call PreloadVirtualHookMetadata() before installing hooks.");
    if (onInitCalls.Contains(P + "WingedMotherViews.InstallHooks"))
        throw new Exception("FAIL: WingedMotherMod.OnInitializeMelon must NOT call WingedMotherViews.InstallHooks directly (CoreCLR 0xC0000005 virtual-hook crash risk).");
    if (onInitCalls.Contains(P + "WingedMotherBossHud.InstallHooks"))
        throw new Exception("FAIL: WingedMotherMod.OnInitializeMelon must NOT call WingedMotherBossHud.InstallHooks directly (CoreCLR 0xC0000005 virtual-hook crash risk).");

    var onLateInitCalls = CollectInternalCalls(pluginPe, onLateInitMethod, internalMethodTokens);
    if (!onLateInitCalls.Contains(P + "WingedMotherFourthTrialBridge.TryAttach"))
        throw new Exception("FAIL: WingedMotherMod.OnLateInitializeMelon must call WingedMotherFourthTrialBridge.TryAttach().");

    var deferredCalls = CollectInternalCalls(pluginPe, deferredMethod, internalMethodTokens);
    if (!deferredCalls.Contains(P + "WingedMotherViews.InstallHooks") ||
        !deferredCalls.Contains(P + "WingedMotherBossHud.InstallHooks"))
        throw new Exception("FAIL: WingedMotherMod.InstallDeferredViewAndHudHooks must call both WingedMotherViews.InstallHooks and WingedMotherBossHud.InstallHooks.");

    var onDeinitCalls = CollectInternalCalls(pluginPe, onDeinitMethod, internalMethodTokens);
    if (!onDeinitCalls.Contains(P + "WingedMotherFourthTrialBridge.Detach"))
        throw new Exception("FAIL: WingedMotherMod.OnDeinitializeMelon must call WingedMotherFourthTrialBridge.Detach().");
    if (!onDeinitCalls.Contains(P + "WingedMotherSimulation.UninstallNativeHooks"))
        throw new Exception("FAIL: WingedMotherMod.OnDeinitializeMelon must call WingedMotherSimulation.UninstallNativeHooks().");
    if (!onDeinitCalls.Contains(P + "WingedMotherViews.UninstallNativeHooks"))
        throw new Exception("FAIL: WingedMotherMod.OnDeinitializeMelon must call WingedMotherViews.UninstallNativeHooks().");

    foreach (var asmRefHandle in pr.AssemblyReferences)
    {
        string refName = pr.GetString(pr.GetAssemblyReference(asmRefHandle).Name);
        if (string.Equals(refName, "CrucibleUnlock", StringComparison.OrdinalIgnoreCase))
            throw new Exception("FAIL: NRFWWingedMother.dll must NOT carry a hard assembly reference to CrucibleUnlock (use FourthTrialBossApi reflection bridge only).");
    }
}
Console.WriteLine("PASS: T-015/T-162/T-163 CoreCLR virtual-hook deferral, NativeHook teardown, FourthTrial bridge lifecycle, and zero-CrucibleUnlock-coupling gate verified.");

// 7. IL unstripping-stub scanner across all referenced UnityEngine.*/Unity.*/Il2Cpp* calls.
var interopStubs = new Dictionary<(string Type, string Method, string Return, string Args), bool>();
var interopBases = new Dictionary<string, string>(StringComparer.Ordinal);
foreach (string dllPath in Directory.GetFiles(generatedDir, "*.dll"))
{
    string asmName = Path.GetFileNameWithoutExtension(dllPath);
    if (!asmName.StartsWith("UnityEngine", StringComparison.Ordinal) &&
        !asmName.StartsWith("Unity.", StringComparison.Ordinal) &&
        !asmName.StartsWith("Il2Cpp", StringComparison.Ordinal))
        continue;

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
        !rawOwner.StartsWith("Il2Cpp", StringComparison.Ordinal))
        continue;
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

Console.WriteLine($"PASS: WingedMotherHookAudit complete ({hooks.Length} hooks, 2 native hooks, {requiredApis.Length} APIs, {expectedOffsets.Length} offsets, {allCallbacks.Length} compiled callbacks, {scannedInteropCalls} interop calls, ValueType ABI/CoreCLR deferral/save/IMGUI/generic safety verified; metadata-only).");
return 0;

static HashSet<string> CollectInternalCalls(PEReader pe, MethodDefinition md, Dictionary<int, string> internalMethodTokens)
{
    var called = new HashSet<string>(StringComparer.Ordinal);
    if (md.RelativeVirtualAddress == 0) return called;
    var il = pe.GetMethodBody(md.RelativeVirtualAddress).GetILBytes();
    for (int i = 0; i + 4 < il.Length; i++)
    {
        if ((il[i] == 0x28 || il[i] == 0x6F) && il[i + 4] == 0x06)
        {
            int token = BitConverter.ToInt32(il, i + 1);
            if (internalMethodTokens.TryGetValue(token, out string target))
                called.Add(target);
        }
    }
    return called;
}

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
