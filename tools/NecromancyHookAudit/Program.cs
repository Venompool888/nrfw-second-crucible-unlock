using System.Reflection.Emit;
using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Necromancy;

// Metadata only: never loads an inspected game or plugin assembly.
// args: <vendor/generated dir> <built NRFWNecromancy.dll>
var p = new Names();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var layoutFields = new[]
{
    (Type: "Il2CppQuantum.Damage", Field: "HitEntity", FieldType: "Il2CppQuantum.EntityRef", Offset: 0x28),
    (Type: "Il2CppQuantum.Damage", Field: "Proxy", FieldType: "Il2CppQuantum.PayloadProxyGroup", Offset: 0xb8),
    (Type: "Il2CppQuantum.DamageResponse", Field: "Type", FieldType: "Il2CppQuantum.DamagePayloadResponseType", Offset: 8),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "IsFollowing", FieldType: "Il2CppQuantum.QBoolean", Offset: 0x04),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "ApplyTintOverlay", FieldType: "Il2CppQuantum.QBoolean", Offset: 0),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "RaiseActionGuid", FieldType: "Il2CppQuantum.AssetGuid", Offset: 0x08),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "TintColorA", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x78),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "TintColorB", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x80),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "TintColorG", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x88),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "TintColorR", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x90),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "Owner", FieldType: "Il2CppQuantum.EntityRef", Offset: 0x10),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "EnemySearchRadius", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x20),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "FollowSpeed", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x30),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "FollowStartDistance", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x38),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "FollowStopDistance", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x40),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "FormationRadius", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x48),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "MaxDistanceBeforeTeleport", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x50),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "PlayerAvoidanceRadius", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x58),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "PlayerAvoidanceSpeed", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x60),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "StuckDuration", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x70),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "LastCheckedPosition", FieldType: "Il2CppPhoton.Deterministic.FPVector3", Offset: 0x98),
    (Type: "Il2CppQuantum.NpcAttachmentComponent", Field: "NpcData", FieldType: "Il2CppQuantum.NpcDataRef", Offset: 0x18),
    (Type: "Il2CppQuantum.AssetGuid", Field: "Value", FieldType: "System.Int64", Offset: 0x00),
    (Type: "Il2CppQuantum.TransformComponent", Field: "RawPosition", FieldType: "Il2CppPhoton.Deterministic.FPVector3", Offset: 0x08),
    (Type: "Il2CppQuantum.ProjectileComponent", Field: "InstigatorRef", FieldType: "Il2CppQuantum.EntityRef", Offset: 0x30),
    (Type: "Il2CppQuantum.CascadeInstanceComponent", Field: "Caster", FieldType: "Il2CppQuantum.EntityRef", Offset: 0x40),
    // T-016 round 3: Boss-rune minions get NavMeshTracker dynamic search; nav index is read for the log.
    (Type: "Il2CppQuantum.NavMeshTrackerComponent", Field: "NavMeshDynamicSearch", FieldType: "Il2CppQuantum.QBoolean", Offset: 0x08),
    (Type: "Il2CppQuantum.NavMeshTrackerComponent", Field: "State", FieldType: "Il2CppQuantum.NavMeshTrackerState", Offset: 0),
    // T-022: FOLLOW-TELEPORT reads plain fields, not the generated Waypoints accessor.
    (Type: "Il2CppQuantum.PathFollowingComponent", Field: "CurrentRequest", FieldType: "Il2CppQuantum.PathFollowingRequest", Offset: 0x548),
    (Type: "Il2CppQuantum.PathFollowingRequest", Field: "Status", FieldType: "Il2CppQuantum.PathFollowingRequestStatus", Offset: 0x08),
    (Type: "Il2CppQuantum.PathFollowingComponent", Field: "WaypointCount", FieldType: "System.Int32", Offset: 0x04),
    // T-037 sink diagnostics read the tracker's first / last on-navmesh positions.
    (Type: "Il2CppQuantum.NavMeshTrackerComponent", Field: "FirstPosOnNavmesh", FieldType: "Il2CppPhoton.Deterministic.FPVector3", Offset: 0x18),
    (Type: "Il2CppQuantum.NavMeshTrackerComponent", Field: "LastPosOnNavmesh", FieldType: "Il2CppPhoton.Deterministic.FPVector3", Offset: 0x30),
    (Type: "Il2CppQuantum.UseNavDataComponent", Field: "NavDataIndex", FieldType: "Il2CppQuantum.RuntimeNavigationDataRef", Offset: 0),
    (Type: "Il2CppQuantum.RuntimeNavigationDataRef", Field: "m_index", FieldType: "System.Int32", Offset: 0),
    // T-016 idle-follow: zeroed for one Update so TryFindNearbyEnemy (radius read at comp+0x20) finds nothing.
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "EnemySearchRadius", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x20),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "IsFollowing", FieldType: "Il2CppQuantum.QBoolean", Offset: 0x04),
    (Type: "Il2CppQuantum.RaisedMinionComponent", Field: "FollowStopDistance", FieldType: "Il2CppPhoton.Deterministic.FP", Offset: 0x40),
    // T-030: Roll is zeroed by LootSystem.GenerateLootContent once the chest loot is in the container.
    (Type: "Il2CppQuantum.LootContainerComponent", Field: "Roll", FieldType: "System.Int32", Offset: 0x04),
    (Type: "Il2CppQuantum.AssetRefLootSourceData", Field: "Id", FieldType: "Il2CppQuantum.AssetGuid", Offset: 0),
    (Type: "Il2CppQuantum.AssetRefInfiniteDungeonPlaylist", Field: "Id", FieldType: "Il2CppQuantum.AssetGuid", Offset: 0)
};
var roarFields = new[]
{
    (Type: "Il2CppQuantum.PerformGesturePlayerCommand", Field: "GestureData", FieldType: "Il2CppQuantum.AssetRefCollectableGestureData", Offset: 0),
    (Type: "Il2CppQuantum.AssetRefCollectableGestureData", Field: "Id", FieldType: "Il2CppQuantum.AssetGuid", Offset: 0),
    (Type: "Il2CppQuantum.AssetGuid", Field: "Value", FieldType: "System.Int64", Offset: 0),
    (Type: "Il2CppQuantum.EntityRef", Field: "Raw", FieldType: "System.UInt64", Offset: 0),
    (Type: "Il2CppPhoton.Deterministic.FP", Field: "RawValue", FieldType: "System.Int64", Offset: 0),
};
const string Q = "Il2CppQuantum.";
const string Arrays = "Il2CppInterop.Runtime.InteropTypes.Arrays.";
const string Collections = "Il2CppSystem.Collections.Generic.";
const string Storage = Q + "InstanceDataStorageSystem";
const string Resolver = "Il2Cpp.RuntimeAssetResolutionContext";
const string Frame = Q + "Frame";
const string FP = "Il2CppPhoton.Deterministic.FP";
const string FPVector3 = "Il2CppPhoton.Deterministic.FPVector3";
const string Guid = Q + "AssetGuid";
const string Entity = Q + "EntityRef";
const string Asset = Q + "AssetObject";
const string Serializer = Q + "IAssetSerializer";
const string Bytes = Arrays + "Il2CppStructArray`1<System.Byte>";
const string Actions = Arrays + "Il2CppStructArray`1<Il2CppQuantum.AssetRefActionData>";
const string Classes = Arrays + "Il2CppStructArray`1<Il2CppQuantum.WeaponClass>";
string[] bossTables = { "RuneData", "ItemData", "CommodityData", "ItemAttachments", "WeaponData", "EquipmentData" };
(string Type, string Field, string FieldType, int Offset)[] bossFields = bossTables
    .Select(t => (Type: Q + t + "Id", Field: "InternalId", FieldType: "System.Int64", Offset: 0))
    .Concat(new[] { (Type: Q + "RuntimeArmamentId", Field: "InternalId", FieldType: "System.Int64", Offset: 0) })
    .Concat(new[] { "AssetRefActionData", "AssetRefHeroItemData", "AssetRefHeroRuneData", "AssetRefNpcData", "AssetRefWeaponStaticData", "AssetRefArmamentData" }
        .Select(t => (Type: Q + t, Field: "Id", FieldType: Guid, Offset: 0)))
    .Concat(new[] {
        (Q + "RuneDataRef", "m_index", "System.Int32", 0),
        (Q + "RaisedMinionComponent", "RaiseActionGuid", Guid, 8),
        (Q + "QBoolean", "Value", "System.Int32", 0),
        (Q + "InventoryEnumeratorEntry", "Entity", Entity, 0),
    }).ToArray();
const string ShaderApi = "Il2CppMoon.Forsaken.ShaderApi";
const string ColorId = "Il2CppMoon.Forsaken.ShaderPropertyIdColor";
const string FloatId = "Il2CppMoon.Forsaken.ShaderPropertyIdFloat";
var lookEnumMembers = new[] { "Tint", "Overlay1Color", "EffectColor", "EmissiveColor" }
    .Select(field => (Type: ColorId, Field: field, FieldType: ColorId, Offset: -1))
    .Concat(new[] { "EffectAmount", "EffectLocalYAddOpacity", "DitheredAlpha" }
        .Select(field => (Type: FloatId, Field: field, FieldType: FloatId, Offset: -1)))
    .Concat(new[] { (Type: "UnityEngine.ParticleSystemRenderMode", Field: "Billboard", FieldType: "UnityEngine.ParticleSystemRenderMode", Offset: -1) }).ToArray();
var entranceFields = new[]
{
    (Type: Q + "AiControllerComponent", Field: "IsDisabled", FieldType: Q + "QBoolean", Offset: 0x14),
    (Type: Q + "DamageResolverComponent", Field: "IgnoreDamage", FieldType: Q + "QBoolean", Offset: 0),
    // T-028: Boss AI lives on PawnComponent.ControllerRef's entity; AiUtils.TryGetAiControllerComponentFromPawn reads offset 0.
    (Type: Q + "PawnComponent", Field: "ControllerRef", FieldType: Q + "EntityRef", Offset: 0x0),
    // T-139: AttachShield cleanup reads MinionComponent.Parent, SpawnerRefComponent.SpawnerEntityRef, PawnComponent.InteractionControllerRef, ExecutionerInstanceData.
    (Type: Q + "PawnComponent", Field: "InteractionControllerRef", FieldType: Q + "EntityRef", Offset: 0x8),
    (Type: Q + "MinionComponent", Field: "Parent", FieldType: Q + "EntityRef", Offset: 0x8),
    (Type: Q + "SpawnerRefComponent", Field: "SpawnerEntityRef", FieldType: Q + "EntityRef", Offset: 0x0),
    (Type: Q + "ExecutionerInstanceData", Field: "ShieldDetached", FieldType: Q + "QBoolean", Offset: 0x0),
    (Type: Q + "ExecutionerInstanceData", Field: "ShieldMinion", FieldType: Q + "EntityRef", Offset: 0x8),
    (Type: Q + "EntityInstanceData16Component", Field: "InstanceData",
        FieldType: Q + "EntityInstanceData16Component+_InstanceData_e__FixedBuffer", Offset: 0x0),
};
// T-013 round 2: only the offset is checked (the field type is the generated flags enum).
var assistFields = new[] { (Type: "Il2CppQuantum.HeroComponent", Field: "Flags", FieldType: "", Offset: 0) };
var castFields = new[]
{
    (Type: Q + "ActionComponent", Field: "CurrentExecutionRequestId",
        FieldType: Q + "ActionComponent+_CurrentExecutionRequestId_e__FixedBuffer", Offset: 0x14),
    (Type: Q + "ActionComponent+_CurrentExecutionRequestId_e__FixedBuffer", Field: "FixedElementField",
        FieldType: "System.Int32", Offset: 0),
};
var checkedFields = layoutFields.Concat(roarFields).Concat(bossFields).Concat(lookEnumMembers).Concat(entranceFields).Concat(assistFields).Concat(castFields).ToLookup(field => field.Type);
var layouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var explicitLayouts = new HashSet<string>();
var types = new HashSet<string>();
var bases = new Dictionary<string, string>();
var enemyTypes = new Dictionary<string, int>();
var assemblies = new List<string> { "Il2Cppmoon.quantum.forsaken", "Il2Cpp__forsaken", "Il2Cpp__animation", "Il2Cpp__timeline",
    "Il2Cpp__moonType", "Il2CppQuantum.Engine", "Il2CppQuantum.Deterministic", "Il2CppInterop.Runtime", "Il2Cppmscorlib", "UnityEngine.CoreModule",
    "Unity.Addressables", "Unity.ResourceManager", "UnityEngine.ParticleSystemModule" };
bool bossPng = File.Exists(Path.Combine(args[0], "UnityEngine.ImageConversionModule.dll"));
if (bossPng) assemblies.Add("UnityEngine.ImageConversionModule");
foreach (string assembly in assemblies)
{
    using var s = File.OpenRead(Path.Combine(args[0], assembly + ".dll")); using var pe = new PEReader(s); var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        string tn = p.GetTypeFromDefinition(r, th, 0); types.Add(tn);
        var definition = r.GetTypeDefinition(th);
        if ((definition.Attributes & System.Reflection.TypeAttributes.LayoutMask) == System.Reflection.TypeAttributes.ExplicitLayout)
            explicitLayouts.Add(tn);
        var bt = definition.BaseType;
        if (!bt.IsNil) bases[tn] = bt.Kind == HandleKind.TypeDefinition ? p.GetTypeFromDefinition(r, (TypeDefinitionHandle)bt, 0)
            : bt.Kind == HandleKind.TypeReference ? p.GetTypeFromReference(r, (TypeReferenceHandle)bt, 0) : "?";
        foreach (var mh in r.GetTypeDefinition(th).GetMethods())
        {
            var m = r.GetMethodDefinition(mh); var sg = m.DecodeSignature(p, (object)null);
            methods.Add((tn, r.GetString(m.Name), sg.ReturnType, sg.ParameterTypes.ToArray(), m.Attributes.HasFlag(System.Reflection.MethodAttributes.Static)));
        }
        if (tn == "Il2CppQuantum.EnemyType")
        {
            foreach (var handle in r.GetTypeDefinition(th).GetFields())
            {
                var field = r.GetFieldDefinition(handle);
                var value = field.GetDefaultValue();
                if (!value.IsNil)
                {
                    var constant = r.GetConstant(value);
                    if (constant.TypeCode == ConstantTypeCode.Int32)
                        enemyTypes.Add(r.GetString(field.Name), r.GetBlobReader(constant.Value).ReadInt32());
                }
            }
        }
        foreach (var candidate in checkedFields[tn])
        {
            foreach (var handle in r.GetTypeDefinition(th).GetFields())
            {
                var field = r.GetFieldDefinition(handle);
                if (r.GetString(field.Name) == candidate.Field)
                    layouts.Add((tn, candidate.Field, field.DecodeSignature(p, (object)null), field.GetOffset()));
            }
        }
    }
}
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS: " : "FAIL: ") + what); if (!ok) failures++; }

Check(NecromancyPolicy.Hooks.Length == 41, "41 hooks including T-031 view disable, T-064 duplicate ActionView guard and T-139 spawned-minion / UpdateCustomEvents / DestroyAllSpawnedMinions");
foreach (var h in NecromancyPolicy.Hooks)
{
    int n = methods.Count(m => m.Type == h.Type && m.Method == h.Method && m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(n == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique");
}
// T-035 minion landing calls; T-037 sink diagnostics and correction use the same get_IsOffline, SetHasDiscontinuousMovement and TryProjectToFloor.
foreach (var (type, name, result, isStatic, parameters) in new[]
{
    (Frame, "get_Game", Q + "MoonQuantumGame", false, Array.Empty<string>()),
    (Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", false, Array.Empty<string>()),
    (Q + "TransformComponent", "SetHasDiscontinuousMovement", "Void", false, Array.Empty<string>()),
    (Q + "Physics", "TryProjectToFloor", "System.Boolean", true, new[] { Frame, FPVector3, FP, FPVector3 + "&" }),
    (Q + "EventRaisedMinionTeleported", "set_TargetPosition", "Void", false, new[] { FPVector3 }),
})
    Check(methods.Count(m => m.Type == type && m.Method == name && m.Return == result && m.Static == isStatic &&
        m.Args.SequenceEqual(parameters)) == 1, $"minion landing call {type}.{name}({string.Join(",", parameters)}) -> {result}");
Check(methods.Count(m => m.Type == Q + "Core.FrameBase" && m.Method == "ComponentCount" && m.Return == "System.Int32" && !m.Static &&
    m.Args.SequenceEqual(new[] { "System.Int32", "System.Boolean" })) == 1,
    "T-145 frame component count call FrameBase.ComponentCount(Int32, Boolean) -> Int32");
const string Renderer = "UnityEngine.Renderer";
const string Color = "UnityEngine.Color";
const string Flags = ShaderApi + "+Flags";
foreach (var (name, result, parameters) in new[]
{
    ("HasColorProperty", "System.Boolean", new[] { Renderer, ColorId }),
    ("HasProperty", "System.Boolean", new[] { Renderer, FloatId }),
    ("SetColor", "Void", new[] { Renderer, ColorId, Color, Flags }),
    ("SetFloat", "Void", new[] { Renderer, FloatId, "System.Single", Flags }),
})
    Check(methods.Count(m => m.Type == ShaderApi && m.Method == name && m.Return == result && m.Static &&
        m.Args.SequenceEqual(parameters)) == 1, $"look call {ShaderApi}.{name}({string.Join(",", parameters)}) -> {result}");
foreach (var member in lookEnumMembers) Check(layouts.Contains(member), "look enum member " + member.Type + "." + member.Field);

const string MaterialPropertyBlock = "UnityEngine.MaterialPropertyBlock";
const string Material = "UnityEngine.Material";
const string Vector4 = "UnityEngine.Vector4";
foreach (var (type, name, result, isStatic, parameters) in new[]
{
    ("UnityEngine.Shader", "PropertyToID", "System.Int32", true, new[] { "System.String" }),
    (MaterialPropertyBlock, ".ctor", "Void", false, Array.Empty<string>()),
    (MaterialPropertyBlock, "HasFloat", "System.Boolean", false, new[] { "System.Int32" }),
    (MaterialPropertyBlock, "GetFloat", "System.Single", false, new[] { "System.Int32" }),
    (MaterialPropertyBlock, "SetFloat", "Void", false, new[] { "System.Int32", "System.Single" }),
    (MaterialPropertyBlock, "HasVector", "System.Boolean", false, new[] { "System.Int32" }),
    (MaterialPropertyBlock, "GetVector", Vector4, false, new[] { "System.Int32" }),
    (MaterialPropertyBlock, "SetVector", "Void", false, new[] { "System.Int32", Vector4 }),
    (Material, "HasFloat", "System.Boolean", false, new[] { "System.Int32" }),
    (Material, "GetFloat", "System.Single", false, new[] { "System.Int32" }),
    (Material, "SetFloat", "Void", false, new[] { "System.Int32", "System.Single" }),
    (Material, "HasColor", "System.Boolean", false, new[] { "System.Int32" }),
    (Material, "GetColor", Color, false, new[] { "System.Int32" }),
    (Material, "SetColor", "Void", false, new[] { "System.Int32", Color }),
    (Material, "HasVector", "System.Boolean", false, new[] { "System.Int32" }),
    (Material, "GetVector", Vector4, false, new[] { "System.Int32" }),
    (Renderer, "get_sharedMaterials", Arrays + "Il2CppReferenceArray`1<" + Material + ">", false, Array.Empty<string>()),
    (Renderer, "get_materials", Arrays + "Il2CppReferenceArray`1<" + Material + ">", false, Array.Empty<string>()),
    (Renderer, "SetPropertyBlock", "Void", false, new[] { MaterialPropertyBlock }),
    (Renderer, "GetPropertyBlock", "Void", false, new[] { MaterialPropertyBlock, "System.Int32" }),
    (Renderer, "SetPropertyBlock", "Void", false, new[] { MaterialPropertyBlock, "System.Int32" }),
    (Vector4, ".ctor", "Void", false, new[] { "System.Single", "System.Single", "System.Single", "System.Single" }),
})
    Check(methods.Count(m => m.Type == type && m.Method == name && m.Return == result && m.Static == isStatic &&
        m.Args.SequenceEqual(parameters)) == 1, $"look extra call {type}.{name}({string.Join(",", parameters)}) -> {result}");

const string Ps = "UnityEngine.ParticleSystem";
const string Handle = "UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle`1";
const string Vector3 = "UnityEngine.Vector3";
const string Transform = "UnityEngine.Transform";
const string Gradient = "UnityEngine.Gradient";
const string GradientColorKey = "UnityEngine.GradientColorKey";
const string GradientAlphaKey = "UnityEngine.GradientAlphaKey";
foreach (var (type, name, result, isStatic, parameters) in new[]
{
    ("UnityEngine.AddressableAssets.Addressables", "LoadAssetAsync", Handle + "<!!0>", true, new[] { "Il2CppSystem.Object" }),
    (Handle, "get_IsDone", "System.Boolean", false, Array.Empty<string>()),
    (Handle, "IsValid", "System.Boolean", false, Array.Empty<string>()),
    (Handle, "get_Status", "UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationStatus", false, Array.Empty<string>()),
    (Handle, "get_Result", "!0", false, Array.Empty<string>()),
    ("UnityEngine.GameObject", ".ctor", "Void", false, new[] { "System.String" }),
    ("UnityEngine.GameObject", "SetActive", "Void", false, new[] { "System.Boolean" }),
    ("UnityEngine.GameObject", "GetComponentsInChildren", Arrays + "Il2CppArrayBase`1<!!0>", false, new[] { "System.Boolean" }),
    ("UnityEngine.Object", "DontDestroyOnLoad", "Void", true, new[] { "UnityEngine.Object" }),
    ("UnityEngine.Object", "DestroyImmediate", "Void", true, new[] { "UnityEngine.Object" }),
    ("UnityEngine.Object", "Instantiate", "!!0", true, new[] { "!!0", Transform }),
    (Transform, "SetParent", "Void", false, new[] { Transform }),
    (Transform, "IsChildOf", "System.Boolean", false, new[] { Transform }),
    (Transform, "get_lossyScale", Vector3, false, Array.Empty<string>()),
    (Transform, "set_localScale", "Void", false, new[] { Vector3 }),
    (Ps, "get_main", Ps + "+MainModule", false, Array.Empty<string>()),
    (Ps, "get_emission", Ps + "+EmissionModule", false, Array.Empty<string>()),
    (Ps, "get_shape", Ps + "+ShapeModule", false, Array.Empty<string>()),
    (Ps, "get_colorOverLifetime", Ps + "+ColorOverLifetimeModule", false, Array.Empty<string>()),
    (Ps, "get_isPlaying", "System.Boolean", false, Array.Empty<string>()),
    (Ps, "Play", "Void", false, new[] { "System.Boolean" }),
    (Ps, "Stop", "Void", false, new[] { "System.Boolean", "UnityEngine.ParticleSystemStopBehavior" }),
    (Ps, "Clear", "Void", false, new[] { "System.Boolean" }),
    (Ps + "+MainModule", "set_loop", "Void", false, new[] { "System.Boolean" }),
    (Ps + "+MainModule", "set_simulationSpace", "Void", false, new[] { "UnityEngine.ParticleSystemSimulationSpace" }),
    (Ps + "+MainModule", "set_startSizeMultiplier", "Void", false, new[] { "System.Single" }),
    (Ps + "+MainModule", "set_startLifetimeMultiplier", "Void", false, new[] { "System.Single" }),
    (Ps + "+MainModule", "set_gravityModifier", "Void", false, new[] { Ps + "+MinMaxCurve" }),
    (Ps + "+MinMaxCurve", ".ctor", "Void", false, new[] { "System.Single", "System.Single" }),
    (Ps + "+ShapeModule", "set_scale", "Void", false, new[] { Vector3 }),
    (Ps + "+ColorOverLifetimeModule", "set_color", "Void", false, new[] { Ps + "+MinMaxGradient" }),
    (Ps + "+MinMaxGradient", ".ctor", "Void", false, new[] { Gradient }),
    ("UnityEngine.ParticleSystemRenderer", "set_renderMode", "Void", false, new[] { "UnityEngine.ParticleSystemRenderMode" }),
    (Gradient, ".ctor", "Void", false, Array.Empty<string>()),
    (GradientColorKey, ".ctor", "Void", false, new[] { Color, "System.Single" }),
    (GradientAlphaKey, ".ctor", "Void", false, new[] { "System.Single", "System.Single" }),
    (Gradient, "SetKeys", "Void", false, new[] { Arrays + "Il2CppStructArray`1<" + GradientColorKey + ">", Arrays + "Il2CppStructArray`1<" + GradientAlphaKey + ">" }),
    (Material, ".ctor", "Void", false, new[] { Material }),
    (Material, "HasProperty", "System.Boolean", false, new[] { "System.Int32" }),
    (Material, "SetColor", "Void", false, new[] { "System.Int32", Color }),
    (Material, "set_renderQueue", "Void", false, new[] { "System.Int32" }),
    (Renderer, "get_enabled", "System.Boolean", false, Array.Empty<string>()),
    (Renderer, "set_enabled", "Void", false, new[] { "System.Boolean" }),
    (Renderer, "set_sharedMaterial", "Void", false, new[] { Material }),
    ("Il2CppMoon.Forsaken.CharacterView", "get_ViewEffects", "Il2CppMoon.Forsaken.CharacterViewEffects", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.CharacterView", "get_CharacterAvatarView", "Il2CppMoon.Forsaken.CharacterViewAvatar", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.CharacterViewAvatar", "get_ModelGroup", "UnityEngine.GameObject", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.RaisedMinionVisualEffect", "set_m_renderers", "Void", false, new[] { Arrays + "Il2CppReferenceArray`1<" + Renderer + ">" }),
    ("Il2CppMoon.Forsaken.RaisedMinionVisualEffect", "CollectRenderers", "Void", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.RaisedMinionVisualEffect", "set_m_raiseActionGuid", "Void", false, new[] { Guid }),
    ("Il2CppMoon.Forsaken.RaisedMinionVisualEffect", "set_m_tintColor", "Void", false, new[] { Color }),
    ("Il2CppMoon.TheLoop.ViewFrame", "GetQtnVerified", Frame, false, Array.Empty<string>()),
    // T-120: per-entity view lookup replaces the scene-wide scan on the normal path.
    ("Il2CppMoon.Forsaken.EntityViewTracker", "TryGetByEntityRef", "System.Boolean", true,
        new[] { Entity, "Il2CppMoon.Forsaken.EntityView&" }),
    ("Il2CppMoon.Forsaken.EntityView", "get_IsBoundToEntity", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.EntityView", "get_IsBoundToEntityInPredictedFrame", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.EntityView", "get_PredictedFrame", Frame, false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.CharacterViewEffects", "get_Spine4Joint", Transform, false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.CharacterViewEffects", "get_Pelvis", Transform, false, Array.Empty<string>()),
    ("UnityEngine.SkinnedMeshRenderer", "get_bones", Arrays + "Il2CppReferenceArray`1<" + Transform + ">", false, Array.Empty<string>()),
    // T-076: ground-rise emergence & melt pool VFX/sound.
    (Renderer, "get_bounds", "UnityEngine.Bounds", false, Array.Empty<string>()),
    ("UnityEngine.Bounds", "get_min", Vector3, false, Array.Empty<string>()),
    ("UnityEngine.Bounds", "get_max", Vector3, false, Array.Empty<string>()),
    (Transform, "get_position", Vector3, false, Array.Empty<string>()),
    (Transform, "set_position", "Void", false, new[] { Vector3 }),
    (Transform, "get_localScale", Vector3, false, Array.Empty<string>()),
    (Transform, "Find", Transform, false, new[] { "System.String" }),
    ("UnityEngine.Time", "get_deltaTime", "System.Single", true, Array.Empty<string>()),
    ("Il2CppMoon.Timeline.WwiseSoundAnimator", "OnStartPlayback", "Void", false, Array.Empty<string>()),
    ("Il2CppMoon.Timeline.WwiseSoundAnimator", "ForceStopSound", "Void", false, Array.Empty<string>()),
})
    Check(methods.Count(m => m.Type == type && m.Method == name && m.Return == result && m.Static == isStatic &&
        m.Args.SequenceEqual(parameters)) == 1, $"look vfx call {type}.{name}({string.Join(",", parameters)}) -> {result}");

void BossCall(string type, string name, string result, bool isStatic, params string[] parameters) =>
    Check(methods.Count(m => m.Type == type && m.Method == name && m.Return == result && m.Static == isStatic &&
        m.Args.SequenceEqual(parameters)) == 1, $"boss-rune call {type}.{name}({string.Join(",", parameters)}) -> {result}");
foreach (var field in bossFields) Check(layouts.Contains(field), "boss-rune field " + field.Type + "." + field.Field);
foreach (var t in bossTables)
{
    BossCall(Q + t, ".ctor", "Void", false);
    BossCall(Storage, "get_m_storage" + t, Storage + "+Storage`1<" + Q + t + ">", false);
    BossCall(Storage, "Add", Q + t + "Ref", false, Q + t);
    BossCall(Storage, "Resolve", Q + t + "Ref", false, Q + t + "Id");
    BossCall(Q + t + "Ref", "Get", Q + t, false, Frame);
}
foreach (var t in new[] { "RuneData", "ItemData", "CommodityData", "UpgradesData", "WeaponData", "EquipmentData", "ArmorData", "CraftableData" })
    BossCall(Q + t + "Ref", "get_IsDefault", "System.Boolean", false);
foreach (var (type, name, result, get, set) in new[]
{
    (Asset, "Guid", Guid, false, true), (Asset, "Path", "System.String", false, true),
    (Q + "HeroRuneData", "Actions", Actions, true, true),
    (Q + "HeroRuneData", "CompatibleClasses", Classes, true, false),
    (Q + "HeroRuneData", "IsUtility", "System.Boolean", true, false),
    (Q + "RuneData", "Actions", Actions, true, true),
    (Q + "RuneData", "CompatibleClasses", Classes, false, true),
    (Q + "RuneData", "IsUtility", "System.Boolean", false, true),
    (Q + "RuneData", "OldData", Q + "AssetRefHeroRuneData", true, true),
    (Q + "RaiseMinionActionData", "MinionNpcData", Q + "AssetRefNpcData", true, true),
    (Q + "RaiseMinionActionData", "UseCorpseNpcType", "System.Boolean", true, true),
    (Q + "RaiseMinionActionData", "MaxActiveMinions", "System.Int32", true, true),
    (Q + "RaiseMinionActionData", "HealthMultiplierBoss", "Il2CppPhoton.Deterministic.FP", true, true),
    (Q + "RaiseMinionActionData", "HealthMultiplierGiant", "Il2CppPhoton.Deterministic.FP", true, true),
    (Q + "RaiseMinionActionData", "HealthMultiplierElite", "Il2CppPhoton.Deterministic.FP", true, true),
    (Q + "RaiseMinionActionData", "HealthMultiplierNormal", "Il2CppPhoton.Deterministic.FP", true, true),
    (Q + "ItemData", "OldItemData", Q + "AssetRefHeroItemData", true, true),
    (Q + "ItemAttachments", "Guid", Guid, true, true),
    (Q + "ItemAttachments", "OldItemId", Q + "AssetRefHeroItemData", true, true),
    ("Il2Cpp.AssetBase", "AssetGuid", Guid, true, true),
    ("Il2Cpp.AssetBase", "AssetObject", Asset, true, false),
})
{
    if (get) BossCall(type, "get_" + name, result, false);
    if (set) BossCall(type, "set_" + name, "Void", false, result);
}
foreach (var t in new[] { "RuneData", "ItemData", "CommodityData", "UpgradesData", "WeaponData", "EquipmentData", "ArmorData", "CraftableData" })
{
    BossCall(Q + "ItemAttachments", "get_" + t, Q + t + "Ref", false);
    if (bossTables.Contains(t)) BossCall(Q + "ItemAttachments", "set_" + t, "Void", false, Q + t + "Ref");
}
foreach (var (name, type) in new[] { ("MaxItemsInStack", "System.Int32"), ("SalePrice", "System.Int32"), ("ItemValue", "System.Int32"),
             ("CanBeSold", "System.Boolean"), ("CanBeDestroyed", "System.Boolean"), ("FilterType", Q + "SecondaryItemType") })
{
    BossCall(Q + "CommodityData", "get_" + name, type, false);
    BossCall(Q + "CommodityData", "set_" + name, "Void", false, type);
}
foreach (var (type, name, result, isStatic, parameters) in new[]
{
    (Frame, "get_InstanceDataStorage", Storage, false, ""),
    (Q + "Core.FrameBase", "get_DynamicAssetDB", Q + "DynamicAssetDB", false, ""),
    (Q + "Core.FrameBase", "FindAsset", "!!0", false, Guid),
    (Q + "Core.FrameBase", "AddAsset", "Void", false, Asset + "," + Guid),
    (Q + "Core.FrameBase", "Exists", "System.Boolean", false, Entity),
    (Q + "DynamicAssetDB", "FindAsset", Asset, false, Guid),
    (Q + "Core.FrameContext", "get_AssetSerializer", Serializer, false, ""),
    (Q + "IAssetSerializerExtensions", "AssetToByteArray", Bytes, true, Serializer + "," + Asset),
    (Q + "IAssetSerializerExtensions", "AssetsFromByteArray", Arrays + "Il2CppReferenceArray`1<" + Asset + ">", true, Serializer + "," + Bytes),
    (Arrays + "Il2CppArrayBase`1", "get_Length", "System.Int32", false, ""),
    (Arrays + "Il2CppReferenceArray`1", "get_Item", "!0", false, "System.Int32"),
    (Arrays + "Il2CppStructArray`1", "get_Item", "!0", false, "System.Int32"),
    (Arrays + "Il2CppStructArray`1", "set_Item", "Void", false, "System.Int32,!0"),
    ("Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase", "get_Pointer", "System.IntPtr", false, ""),
    (Storage + "+Storage`1", "get_m_lookup", Collections + "Dictionary`2<System.Int64,System.Int32>", false, ""),
    (Q + "EntityRefExtensions", "Has", "System.Boolean", true, Entity + "," + Frame),
    (Q + "EntityRefExtensions", "Get", "!!0*", true, Entity + "," + Frame),
    (Q + "ActionData", "GetCurrentTimelineTime", "Il2CppPhoton.Deterministic.FP", false, Frame + "," + Entity),
    (Q + "RunesAPI", "GetRune", Q + "RuneDataRef", true, Frame + "," + Q + "AssetRefHeroItemData"),
    (Q + "RunesAPI+Weapon", "TryFindRune", "System.Boolean", true, Frame + "," + Entity + "," + Q + "RuneDataRef,System.Int32&"),
    (Q + "InventoryAPI", "GetInventoryEntity", Entity, true, Frame + "," + Entity),
    (Q + "InventoryAPI", "GetItemMatchingCount", "System.Int32", true, Frame + "," + Entity + "," + Q + "AssetRefHeroItemData,System.Boolean"),
    (Q + "InventoryAPI", "GetInventoryItems", Q + "InventoryEnumerable", true, Frame + "," + Entity + ",System.Boolean,System.Boolean"),
    (Q + "InventoryEnumerable", "GetEnumerator", Q + "InventoryEnumerator", false, ""),
    (Q + "InventoryEnumerator", "MoveNext", "System.Boolean", false, ""),
    (Q + "InventoryEnumerator", "get_Current", Q + "InventoryEnumeratorEntry", false, ""),
    (Q + "EquipmentAPI", "GetItemEntity", Entity, true, Frame + "," + Q + "EquipmentSlot," + Entity),
    ("Il2CppMoon.Forsaken.Core", "get_AssetCtx", "Il2Cpp.IAssetWrapperResolver", true, ""),
    ("Il2CppMoon.Forsaken.Core", "get_ResourceManager", Q + "IResourceManager", true, ""),
    (Resolver, "TryFindWrapperImpl", "System.Boolean", false, Guid + ",Il2Cpp.AssetBase&,System.Boolean"),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_SessionHandler", "Il2CppSystem.ValueTuple`2<Il2Cppframeworks.session.SessionHandlerState,Il2Cppframeworks.session.SessionHandlerAPI>", false, ""),
    ("Il2Cppframeworks.session.SessionHandlerState", "get_CurrentlyBoundHandle", "Il2Cppframeworks.session.Session", false, ""),
    ("Il2Cppframeworks.session.Session", "SessionHasManualDestructionInProgress", "System.Boolean", false, ""),
    ("Il2Cppframeworks.session.Session", "get_GameStarted", "System.Boolean", false, ""),
    ("Il2Cppframeworks.session.Session", "get_Game", Q + "MoonQuantumGame", false, ""),
    ("Il2CppMoon.TheLoop.ViewFrame", "GetQtnVerified", Frame, false, ""),
    (Resolver, "get_m_assetByGuid", Collections + "Dictionary`2<" + Guid + "," + Asset + ">", false, ""),
    (Resolver, "get_m_loadedWrappers", Collections + "Dictionary`2<" + Guid + ",Il2Cpp.AssetBase>", false, ""),
    (Resolver, "get_m_wrappersBeingLoaded", Collections + "Dictionary`2<" + Guid + ",Il2CppMoon.Collections.DenseStorageHandle>", false, ""),
    (Collections + "Dictionary`2", "ContainsKey", "System.Boolean", false, "!0"),
    (Collections + "Dictionary`2", "TryGetValue", "System.Boolean", false, "!0,!1&"),
    (Collections + "Dictionary`2", "Add", "Void", false, "!0,!1"),
    (Collections + "Dictionary`2", "Remove", "System.Boolean", false, "!0"),
    (Collections + "List`1", "Add", "Void", false, "!0"),
    (Collections + "List`1", "Remove", "System.Boolean", false, "!0"),
    ("UnityEngine.Object", "Instantiate", "!!0", true, "!!0"),
    ("UnityEngine.Object", "Destroy", "Void", true, "UnityEngine.Object"),
    ("UnityEngine.Object", "set_hideFlags", "Void", false, "UnityEngine.HideFlags"),
    ("UnityEngine.Object", "op_Equality", "System.Boolean", true, "UnityEngine.Object,UnityEngine.Object"),
    ("UnityEngine.Object", "op_Inequality", "System.Boolean", true, "UnityEngine.Object,UnityEngine.Object"),
    // T-023 Necromancy Codex simulation & view contracts.
    (Arrays + "Il2CppReferenceArray`1", ".ctor", "Void", false, "System.Int64"),
    (Arrays + "Il2CppReferenceArray`1", "set_Item", "Void", false, "System.Int32,!0"),
    (Collections + "List`1", ".ctor", "Void", false, ""),
    (Collections + "List`1", "get_Count", "System.Int32", false, ""),
    (Collections + "List`1", "get_Item", "!0", false, "System.Int32"),
    (Collections + "Dictionary`2", "get_Count", "System.Int32", false, ""),
    ("Il2CppSystem.ValueTuple`2", "get_Item1", "!0", false, ""),
    (Storage, "get_m_storageRuntimeArmament", Storage + "+Storage`1<" + Q + "RuntimeArmament>", false, ""),
    (Storage, "Add", Q + "RuntimeArmamentRef", false, Q + "RuntimeArmament"),
    (Storage, "Resolve", Q + "RuntimeArmamentRef", false, Q + "RuntimeArmamentId"),
    (Q + "RuntimeArmamentRef", "Get", Q + "RuntimeArmament", false, Frame),
    (Q + "RuntimeArmamentRef", "get_IsDefault", "System.Boolean", false, ""),
    (Q + "RuntimeArmament", ".ctor", "Void", false, Frame + "," + Q + "SerializedArmament," + Q + "RuntimeArmamentFilter,System.Int64&"),
    (Q + "RuntimeArmament", "get_Id", Guid, false, ""),
    (Q + "RuntimeArmament", "get_Weapons", Collections + "List`1<" + Q + "AssetRefWeaponStaticData>", false, ""),
    (Q + "RuntimeArmament", "get_Parent", Q + "RuntimeArmamentFilter", false, ""),
    (Q + "RuntimeArmament", "get_RuntimeActionSelection", Q + "RuntimeArmamentActionSelection", false, ""),
    (Q + "RuntimeArmament", "GetCombo", Arrays + "Il2CppReferenceArray`1<" + Q + "RuntimeActionInfo>", false, Q + "IAssetResolutionContext," + Q + "ArmamentActionType"),
    (Q + "RuntimeActionInfo", "get_Action", Q + "AssetRefActionData", false, ""),
    ("Il2CppInterop.Runtime.IL2CPP", "il2cpp_object_new", "System.IntPtr", true, "System.IntPtr"),
    ("Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase", "Cast", "!!0", false, ""),
    (Q + "SerializedArmament", ".ctor", "Void", false, "System.IntPtr"),
    (Q + "SerializedArmament", "set_Data", "Void", false, Q + "AssetRefArmamentData"),
    (Q + "SerializedArmament", "set_Filter", "Void", false, Q + "AssetRefArmamentFilterData"),
    (Q + "SerializedArmament", "set_ActionSelection", "Void", false, Q + "AssetRefArmamentActionSelectionData"),
    (Q + "SerializedArmament", "set_WeaponCollider", "Void", false, Q + "AssetRefWeaponColliderData"),
    (Q + "SerializedArmament", "set_Weapons", "Void", false, Collections + "List`1<" + Q + "AssetRefWeaponStaticData>"),
    (Q + "SerializedArmament", "set_ViewAssets", "Void", false, Collections + "List`1<" + Q + "SerializedArmament+ViewAssetData>"),
    (Q + "WeaponData", "get_Class", Q + "WeaponClass", false, ""),
    (Q + "WeaponData", "set_Class", "Void", false, Q + "WeaponClass"),
    (Q + "EquipmentData", "get_EquipType", Q + "EquippableItemType", false, ""),
    (Q + "EquipmentData", "set_EquipType", "Void", false, Q + "EquippableItemType"),
    (Q + "HeroItemData", "get_CraftingIngredients", Arrays + "Il2CppReferenceArray`1<" + Q + "ItemReagentData>", false, ""),
    (Q + "HeroItemData", "set_CraftingIngredients", "Void", false, Arrays + "Il2CppReferenceArray`1<" + Q + "ItemReagentData>"),
    (Frame, "get_ArmamentSystem", Q + "ArmamentSystem", false, ""),
    (Q + "ArmamentSystem", "get_Armaments", Arrays + "Il2CppReferenceArray`1<" + Q + "RuntimeArmament>", false, ""),
    (Q + "ArmamentSystem", "set_Armaments", "Void", false, Arrays + "Il2CppReferenceArray`1<" + Q + "RuntimeArmament>"),
    (Q + "ArmamentSystem", "get_m_weaponToArmamentRef", Collections + "Dictionary`2<" + Q + "AssetRefWeaponStaticData," + Q + "RuntimeArmamentRef>", false, ""),
    (Q + "ArmamentSystem", "RebuildWeaponToArmamentLookup", "Void", false, Frame),
    (Q + "ArmamentSystem", "TryGetArmamentRef", "System.Boolean", false, Q + "AssetRefWeaponStaticData," + Q + "RuntimeArmamentRef&"),
    (Q + "ItemsAPI", "Create", Entity, true, Frame + "," + Q + "HeroItemData,System.Int32," + Q + "ItemRarity," + Q + "NewInventoryItemSource"),
    (Q + "InventoryAPI", "DirectlyAddItemToInventoryOrDropAsBag", "System.Boolean", true, Frame + "," + Entity + "," + Entity + "," + Q + "NewInventoryItemSource,System.Boolean"),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_Active", "Il2CppMoon.TheLoop.ViewFrame", true, ""),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_IsDisposed", "System.Boolean", false, ""),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_ArmamentViews", "Il2CppSystem.ValueTuple`2<Il2Cppframeworks.armaments.ArmamentViewState,Il2Cppframeworks.armaments.ArmamentViewAPI>", false, ""),
    ("Il2Cppframeworks.armaments.ArmamentViewState", "get_ViewsLookup", Collections + "Dictionary`2<" + Q + "AssetRefArmamentData,Il2Cppframeworks.armaments.RuntimeArmamentView>", false, ""),
    // T-023 ParryActionView broken MoonReference<MoonAnimator> repair contracts.
    ("Il2CppMoon.Forsaken.ParryActionView", "OnStartView", "Void", false, ""),
    ("Il2CppMoon.Forsaken.ParryActionView", "get_Animator", "Il2CppMoon.MoonReference`1<Il2CppMoon.MoonAnimator>", false, ""),
    ("Il2CppMoon.Forsaken.ParryActionView", "get_BaseTimeline", "Il2CppMoon.Timeline.MoonTimeline", false, ""),
    ("Il2CppMoon.Forsaken.ParryActionView", "get_SuccessTimeline", "Il2CppMoon.Timeline.MoonTimeline", false, ""),
    ("Il2CppMoon.Forsaken.ActionView", "get_QuantumAsset", "Il2Cpp.ActionDataAsset", false, ""),
    ("Il2CppMoon.Forsaken.ForsakenAnimationPlayer", "get_Animator", "Il2CppMoon.MoonReference`1<Il2CppMoon.MoonAnimator>", false, ""),
    ("Il2CppMoon.Forsaken.HeroItemView", "get_HeroAnimator", "Il2CppMoon.MoonAnimator", false, ""),
    ("Il2CppMoon.Forsaken.EntityView", "get_m_actionViewMap", Collections + "Dictionary`2<" + Guid + ",Il2CppMoon.Forsaken.ActionView>", false, ""),
    ("Il2CppMoon.Forsaken.HeroItemView", "HasActionView", "System.Boolean", false, "Il2Cpp.ActionDataAsset"),
    ("Il2CppMoon.Forsaken.HeroItemView", "get_m_dataResolver", "Il2CppMoon.DynamicDataResolver", false, ""),
    ("Il2CppMoon.DynamicDataResolver", "get_SerializedDataItems", Collections + "List`1<Il2CppMoon.DynamicDataResolver+SerializedDynamicDataLinkItem>", false, ""),
    ("Il2CppMoon.DynamicDataResolver+SerializedDynamicDataLinkItem", "get_Guid", "System.Int32", false, ""),
    ("Il2CppMoon.DynamicDataResolver+SerializedDynamicDataLinkItem", "get_DataLinkItem", "Il2CppMoon.DynamicDataLinkSerializedData", false, ""),
    ("Il2CppMoon.DynamicDataLinkSerializedData", "get_FieldID", "System.Int32", false, ""),
    ("Il2CppMoon.MoonReference`1", "CanResolve", "System.Boolean", false, "Il2CppMoon.IMoonResolverContext"),
    ("Il2CppMoon.MoonReference`1", "SetResolver", "Void", false, "Il2CppMoon.IMoonTypeResolver,UnityEngine.Object,System.Int32"),
    ("Il2CppMoon.MoonReference`1", "SetStaticValue", "Void", false, "!0"),
    ("UnityEngine.Component", "GetComponentInParent", "UnityEngine.Component", false, "Il2CppSystem.Type,System.Boolean"),
    ("UnityEngine.Component", "get_transform", "UnityEngine.Transform", false, ""),
    ("UnityEngine.Component", "get_gameObject", "UnityEngine.GameObject", false, ""),
    ("UnityEngine.GameObject", "GetComponent", "UnityEngine.Component", false, "Il2CppSystem.Type"),
    ("UnityEngine.Transform", "get_childCount", "System.Int32", false, ""),
    ("UnityEngine.Transform", "GetChild", "UnityEngine.Transform", false, "System.Int32"),
}) BossCall(type, name, result, isStatic, parameters.Length == 0 ? Array.Empty<string>() : parameters.Split(','));
Check(types.Contains("Il2Cppframeworks.armaments.RuntimeArmamentView"), "RuntimeArmamentView type exists");
foreach (string assetTable in new[] { "WeaponData", "EquipmentData", "ItemData", "CommodityData" })
    Check(bases.TryGetValue(Q + assetTable, out var assetBase) && assetBase == Asset,
        assetTable + " derives from AssetObject (inherits Guid)");
Check(bases.TryGetValue("Il2Cpp.WeaponStaticDataAsset", out var wsdaBase) && wsdaBase == "Il2Cpp.EquippableItemDataAsset" &&
      bases.TryGetValue("Il2Cpp.EquippableItemDataAsset", out var eidaBase) && eidaBase == "Il2Cpp.HeroItemDataAsset",
      "WeaponStaticDataAsset -> EquippableItemDataAsset -> HeroItemDataAsset");
Check(bases.TryGetValue("Il2CppMoon.Forsaken.LocalizedMessage", out var lmBase) && lmBase == "UnityEngine.ScriptableObject",
      "LocalizedMessage derives from UnityEngine.ScriptableObject");
BossCall("Il2Cpp.HeroItemDataAsset", "get_ItemNameMsg", "Il2CppMoon.Forsaken.LocalizedMessage", false);
// T-030: the Codex in the fourth trial's final reward chest.
BossCall(Q + "LinkedContainerData", "GetInstanceData", Q + "ContainerStaticInstanceData", false, Frame, Entity);
BossCall(Q + "ContainerStaticInstanceData", "get_Loot", Q + "LootSource", false);
BossCall(Q + "LootSource", "get_Sources", Arrays + "Il2CppStructArray`1<" + Q + "AssetRefLootSourceData>", false);
BossCall(Q + "LinkedEntityInstanceData", "get_InstanceGuid", "System.Int64", false);
BossCall(Q + "InfiniteDungeonAPI", "GetSourcePlaylist", Q + "AssetRefInfiniteDungeonPlaylist", true, Frame);
BossCall(Q + "EntityRefExtensions", "ExistsAndNotPendingDestruction", "System.Boolean", true, Entity, Frame);
BossCall(Q + "InventoryAPI", "TransferCount", "Il2CppSystem.ValueTuple`2<" + Entity + ",System.Int32>", true,
    Frame, Entity, Entity, "System.Int32", Q + "NewInventoryItemSource", "System.Boolean", "System.Boolean", "System.Boolean");
Check(bases.TryGetValue(Q + "ContainerStaticInstanceData", out var csidBase) && csidBase == Q + "LinkedEntityInstanceData",
      "ContainerStaticInstanceData derives from LinkedEntityInstanceData (InstanceGuid)");
// T-032: online-session detection and the sync diagnostics read these; no new hooks.
void CoopCall(string type, string name, string result, bool isStatic, params string[] parameters)
{
    bool ok = methods.Count(m => m.Type == type && m.Method == name && m.Return == result && m.Static == isStatic &&
        m.Args.SequenceEqual(parameters)) == 1;
    Check(ok, $"coop call {type}.{name}({string.Join(",", parameters)}) -> {result}");
    if (!ok)
        foreach (var m in methods.Where(m => m.Type == type && m.Method == name))
            Console.WriteLine("      found: " + m.Return + " (" + string.Join(",", m.Args) + ") static=" + m.Static);
}
CoopCall(Frame, "get_Game", Q + "MoonQuantumGame", false);
CoopCall(Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", false);
CoopCall(Q + "MoonQuantumGame", "get_DesyncCounter", "System.Int32", false);
CoopCall(Frame, "get_IsAuthoritativeVerified", "System.Boolean", false);
CoopCall(Frame, "get_PlayerCount", "System.Int32", false);
CoopCall(Frame, "get_PlayerConnectedCount", "System.Int32", false);
CoopCall(Frame, "GetPlayerHero", Entity, false, Q + "PlayerRef");
CoopCall(Q + "PlayerRef", "op_Implicit", Q + "PlayerRef", true, "System.Int32");
CoopCall("Il2CppPhoton.Deterministic.DeterministicFrame", "get_Number", "System.Int32", false);
CoopCall("Il2CppPhoton.Deterministic.DeterministicFrame", "get_IsVerified", "System.Boolean", false);
foreach (var field in new[]
{
    (Type: Q + "RaisedMinionComponent", Field: "RaiseActionGuid", FieldType: Guid, Offset: 0x08),
})
    Check(layouts.Contains(field), "coop fingerprint field " + field.Type + "." + field.Field);
BossCall("Il2Cpp.HeroItemDataAsset", "set_ItemNameMsg", "Void", false, "Il2CppMoon.Forsaken.LocalizedMessage");
foreach (string prop in new[] { "Id", "English", "SimplifiedChinese", "TraditionalChinese", "French", "Italian", "German",
             "Spanish", "BrazilianPortuguese", "Korean", "Russian", "Japanese", "Polish" })
    BossCall("Il2CppMoon.Forsaken.LocalizedMessage", "set_" + prop, "Void", false, "System.String");
if (bossPng)
{
    BossCall("UnityEngine.ImageConversion", "LoadImage", "System.Boolean", true, "UnityEngine.Texture2D", Bytes, "System.Boolean");
    BossCall(Arrays + "Il2CppStructArray`1", ".ctor", "Void", false, "!0[]");
    BossCall("UnityEngine.Texture2D", ".ctor", "Void", false, "System.Int32", "System.Int32");
    BossCall("UnityEngine.Texture", "get_width", "System.Int32", false);
    BossCall("UnityEngine.Texture", "get_height", "System.Int32", false);
    BossCall("UnityEngine.Rect", ".ctor", "Void", false, "System.Single", "System.Single", "System.Single", "System.Single");
    BossCall("UnityEngine.Vector2", ".ctor", "Void", false, "System.Single", "System.Single");
    BossCall("UnityEngine.Sprite", "Create", "UnityEngine.Sprite", true, "UnityEngine.Texture2D", "UnityEngine.Rect", "UnityEngine.Vector2", "System.Single");
    BossCall("Il2Cpp.HeroItemDataAsset", "set_ItemIcon", "Void", false, "UnityEngine.Sprite");
    BossCall("Il2Cpp.HeroItemDataAsset", "set_ItemTexture", "Void", false, "UnityEngine.Sprite");
    BossCall("Il2Cpp.AnimatedActionDataCommonAsset", "set_Icon", "Void", false, "UnityEngine.Sprite");
}

foreach (var field in entranceFields)
    Check(layouts.Contains(field) && explicitLayouts.Contains(field.Type) && bases.GetValueOrDefault(field.Type) == "System.ValueType",
        "entrance explicit value type field " + field.Type + "." + field.Field + " : " + field.FieldType);
Check(methods.Count(m => m.Type == Q + "ActionComponent" && m.Method == "Abort" && m.Return == "Void" && !m.Static &&
    m.Args.SequenceEqual(new[] { Frame, "System.Int32" })) == 1, "entrance call ActionComponent.Abort(Frame, Int32) -> Void");

var nativeEntrypoints = new[]
{
    (Type: "Il2CppQuantum.DamageResolverSystem", Name: "ResolveDamage", Return: "Void", Static: true,
        Args: new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.Damage&", "Il2CppQuantum.DamageResponse&" }),
    (Type: "Il2CppQuantum.ProjectileData", Name: "OnCollisionWithDamageReceiver", Return: "Void", Static: false,
        Args: new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.EntityRef", "Il2CppQuantum.EntityRef",
            "Il2CppPhoton.Deterministic.FPVector3", "Il2CppPhoton.Deterministic.FPVector3" }),
    (Type: "Il2CppQuantum.PayloadProxyGroup", Name: "TryGetProxyOfType", Return: "System.Boolean", Static: false,
        Args: new[] { "Il2CppQuantum.ProxyTypeFlags", "Il2CppQuantum.EntityRef&" })
};
foreach (var entry in nativeEntrypoints)
    Check(methods.Count(m => m.Type == entry.Type && m.Method == entry.Name && m.Return == entry.Return &&
        m.Static == entry.Static && m.Args.SequenceEqual(entry.Args)) == 1, "native damage entry " + entry.Type + "." + entry.Name);
foreach (var field in layoutFields)
    Check(layouts.Contains(field), "native field layout " + field.Type + "." + field.Field);
foreach (var field in roarFields)
    Check(layouts.Contains(field), "roar field " + field.Type + "." + field.Field);

foreach (var (type, name, result, isStatic, parameters) in new[]
{
    ("Il2CppQuantum.Frame", "GetPlayerHero", "Il2CppQuantum.EntityRef", false, "Il2CppQuantum.PlayerRef"),
    ("Il2CppQuantum.PlayerRef", "op_Implicit", "Il2CppQuantum.PlayerRef", true, "System.Int32"),
    ("Il2CppQuantum.EntityRef", "get_IsValid", "System.Boolean", false, ""),
    ("Il2CppPhoton.Deterministic.DeterministicFrame", "get_IsVerified", "System.Boolean", false, ""),
    ("Il2CppQuantum.Frame", "get_TimeSinceStart", "Il2CppPhoton.Deterministic.FP", false, ""),
    ("Il2CppQuantum.Frame", "get_Context", "Il2CppQuantum.FrameContextUser", false, ""),
    ("Il2CppQuantum.Core.FrameContext", "get_ResourceManager", "Il2CppQuantum.IResourceManager", false, ""),
    ("Il2CppQuantum.IResourceManager", "GetAsset", "Il2CppQuantum.AssetObject", false, "Il2CppQuantum.AssetGuid"),
    ("Il2CppQuantum.IResourceManager", "FindNextAssetGuid", "System.Boolean", false, "Il2CppQuantum.AssetObjectQuery&,Il2CppQuantum.AssetGuid&"),
    ("Il2CppQuantum.AssetObjectQuery", "op_Implicit", "Il2CppQuantum.AssetObjectQuery", true, "Il2CppSystem.Type"),
    ("Il2CppQuantum.AssetObjectQuery", "Dispose", "Void", false, ""),
    ("Il2CppInterop.Runtime.Il2CppType", "Of", "Il2CppSystem.Type", true, ""),
    ("Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase", "TryCast", "!!0", false, ""),
    ("Il2CppQuantum.AssetObject", "get_Path", "System.String", false, ""),
    ("Il2CppQuantum.AssetObject", "get_Guid", "Il2CppQuantum.AssetGuid", false, ""),
    ("Il2CppQuantum.Core.FrameBase", "GetComponentIterator", "Il2CppQuantum.ComponentIterator`1<!!0>", false, ""),
    ("Il2CppQuantum.ComponentIterator`1", "GetEnumerator", "Il2CppQuantum.ComponentIterator`1+Enumerator<!0>", false, ""),
    ("Il2CppQuantum.ComponentIterator`1+Enumerator", "MoveNext", "System.Boolean", false, ""),
    ("Il2CppQuantum.ComponentIterator`1+Enumerator", "get_Current", "Il2CppQuantum.EntityComponentPair`1<!0>", false, ""),
    ("Il2CppQuantum.EntityComponentPair`1", "get_Entity", "Il2CppQuantum.EntityRef", false, ""),
    ("Il2CppQuantum.EntityComponentPair`1", "get_Component", "!0", false, ""),
    ("Il2CppQuantum.EntityRefExtensions", "GetData", "!!0", true, "Il2CppQuantum.EntityRef,Il2CppQuantum.Frame"),
    ("Il2CppQuantum.ActionComponent", "Execute", "System.Int32", false,
     "Il2CppQuantum.Frame,Il2CppQuantum.ActionData,Il2CppQuantum.ActionComponent+BeforeActionExecutedDelegate,System.Boolean," +
     "Il2CppPhoton.Deterministic.FP,System.Int32,System.Boolean,System.Boolean,Il2CppQuantum.RuntimeActionAndOverrideRef"),
})
    Check(methods.Count(m => m.Type == type && m.Method == name && m.Return == result && m.Static == isStatic &&
        string.Join(",", m.Args) == parameters) == 1, $"roar call {type}.{name}({parameters}) -> {result}");

Check(NecromancyPolicy.IsWarrickNpc(2680182020363611965) && NecromancyPolicy.IsWarrickNpc(670058593051072033) &&
      !NecromancyPolicy.IsWarrickNpc(NecromancyPolicy.WildlingSwordNpc) && !NecromancyPolicy.IsWarrickNpc(0),
      "roar minion: only the two Warrick NpcData GUIDs qualify");
Check(NecromancyPolicy.RoarAssetGuid(" 123 ") == 123 && NecromancyPolicy.RoarAssetGuid("0") == 0 &&
      NecromancyPolicy.RoarAssetGuid("-5") == 0 && NecromancyPolicy.RoarAssetGuid("  ") == 0 &&
      NecromancyPolicy.RoarAssetGuid(null) == 0 && NecromancyPolicy.RoarAssetGuid("roar") == null,
      "roar setting: positive decimal GUID or keyword; blank/nonpositive rejected");
Check(NecromancyPolicy.MatchesRoarAsset("  ROAR ", 123, "gestures/heroRoarData") &&
      NecromancyPolicy.MatchesRoarAsset("123", 123, null) &&
      NecromancyPolicy.MatchesRoarAsset("mutantSoldierSwordAOEInnerData", 123, "multiplayerActions/mutantSoldierSwordAOEInnerData") &&
      !NecromancyPolicy.MatchesRoarAsset("mutantSoldierSwordAOEInnerData", 124, "multiplayerActions/mutantSoldierSwordAOEOuterData") &&
      NecromancyPolicy.MatchesRoarAsset(NecromancyPolicy.DefaultRoarGesture, 2126111680215882670, "") && !NecromancyPolicy.MatchesRoarAsset(NecromancyPolicy.DefaultRoarGesture, 1770795828947168763, "") &&
      NecromancyPolicy.MatchesRoarAsset(NecromancyPolicy.DefaultRoarAction, 4386907888524794362, null) && !NecromancyPolicy.MatchesRoarAsset(NecromancyPolicy.DefaultRoarAction, 3660829114871757151, null) &&
      !NecromancyPolicy.MatchesRoarAsset("roar", 123, "gestures/wave") && !NecromancyPolicy.MatchesRoarAsset("roar", 123, null) &&
      !NecromancyPolicy.MatchesRoarAsset("123", 124, "gestures/123") && !NecromancyPolicy.MatchesRoarAsset("roar", 0, "roar") &&
      !NecromancyPolicy.MatchesRoarAsset("-5", 123, "gestures/-5") && !NecromancyPolicy.MatchesRoarAsset("  ", 123, "roar"),
      "roar match: exact GUID or case-insensitive path keyword; no path fallback for numeric settings");
Check(!NecromancyPolicy.LifetimeExpired(0, (3L << 16) - 1, NecromancyPolicy.RoarCooldownSeconds) &&
      NecromancyPolicy.LifetimeExpired(0, 3L << 16, NecromancyPolicy.RoarCooldownSeconds), "roar cooldown: exactly 3 sim seconds");

foreach (var (type, method, result, parameters, isStatic) in new[]
{
    ("Il2CppQuantum.Frame+FrameEvents", "get__f", "Il2CppQuantum.Frame", Array.Empty<string>(), false),
    ("Il2CppQuantum.NpcDataRef", "get_IsDefault", "System.Boolean", Array.Empty<string>(), false),
    ("Il2CppQuantum.NpcDataRef", "Get", "Il2CppQuantum.NpcData", new[] { "Il2CppQuantum.Frame" }, false),
    ("Il2CppQuantum.NpcData", "get_EnemyType", "Il2CppQuantum.EnemyType", Array.Empty<string>(), false),
    ("Il2CppQuantum.AssetObject", "get_Guid", "Il2CppQuantum.AssetGuid", Array.Empty<string>(), false),
    ("Il2CppQuantum.EntityRefExtensions", "Has", "System.Boolean", new[] { "Il2CppQuantum.EntityRef", "Il2CppQuantum.Frame" }, true),
    ("Il2CppQuantum.EntityRefExtensions", "Get", "!!0*", new[] { "Il2CppQuantum.EntityRef", "Il2CppQuantum.Frame" }, true)
})
    Check(methods.Count(m => m.Type == type && m.Method == method && m.Return == result && m.Static == isStatic &&
          m.Args.SequenceEqual(parameters)) == 1, "minion profile call " + type + "." + method);
Check(bases.TryGetValue("Il2CppQuantum.EnemyType", out var enemyTypeBase) && enemyTypeBase == "System.Enum" && enemyTypes.Count == 6 &&
      new[] { "Normal", "Giant", "Elite", "Boss", "Critters", "PlotEnemy" }.Select((name, i) => enemyTypes.TryGetValue(name, out int value) && value == i).All(ok => ok),
      "EnemyType enum: Normal=0, Giant=1, Elite=2, Boss=3, Critters=4, PlotEnemy=5");

// T-014/T-024/T-139: the default reaction table starts with T-012's rule (Warrick behaviour unchanged), then the per-Boss rules + Broken Vow Salute.
{
    var table = GestureReactions.Parse(GestureReactions.DefaultJson(2126111680215882670, 4386907888524794362), out string tableError);
    Check(table != null && table.Errors.Length == 0 && table.Rules.Length == 64 && table.Rules[0].Name == "warrick-bestial-power" &&
          GestureReactions.Match(table, 2126111680215882670, NecromancyPolicy.WarrickBossNpc, null, "Boss")?.Actions.SequenceEqual(new[] { 4386907888524794362 }) == true &&
          GestureReactions.Match(table, GestureReactions.SaluteGesture, GestureReactions.ExecutionerNpc, null, "Boss")?.Actions.SequenceEqual(new[] { GestureReactions.ExecutionerShieldDetachAction }) == true &&
          GestureReactions.Match(table, 2126111680215882670, NecromancyPolicy.WildlingSwordNpc, null, "Normal") == null,
          "default reaction table: T-012 Warrick rule first + T-024 Boss rules + T-139 Salute, 64 (" + (tableError ?? "ok") + ")");
}
foreach (string t in new[] { "Il2CppQuantum.CorpseMarkerSystem", "Il2CppQuantum.RaisedMinionSystem" })
    Check(methods.Any(m => m.Type == t && m.Method == ".ctor" && m.Args.Length == 0), t + " has parameterless constructor");
Check(methods.Any(m => m.Type == "Il2CppQuantum.SystemBase" && m.Method == "get__children"), "SystemBase._children accessor");
Check(!NecromancyPolicy.LifetimeExpired(0, 119L << 16, 120) && NecromancyPolicy.LifetimeExpired(0, 120L << 16, 120) &&
      NecromancyPolicy.LifetimeExpired(10L << 16, 130L << 16, 120) && !NecromancyPolicy.LifetimeExpired(0, 1000L << 16, 0) &&
      !NecromancyPolicy.LifetimeExpired(50L << 16, 10L << 16, 120), "minion lifetime: 16.16 seconds, 0 disables, clock going backwards never expires");
Check(methods.Any(m => m.Type == "Il2CppQuantum.RaiseMinionActionData" && m.Method == "get_MaxDistanceBeforeTeleport" && m.Return == "Il2CppPhoton.Deterministic.FP") &&
      methods.Any(m => m.Type == "Il2CppQuantum.RaiseMinionActionData" && m.Method == "set_MaxDistanceBeforeTeleport" && m.Args.SequenceEqual(new[] { "Il2CppPhoton.Deterministic.FP" })),
      "RaiseMinionActionData.MaxDistanceBeforeTeleport FP get/set");
Check(NecromancyPolicy.ScaledTeleportRaw(20L << 16, 3f) == 60L << 16 && NecromancyPolicy.ScaledTeleportRaw(20L << 16, 1f) == 20L << 16 &&
      NecromancyPolicy.ScaledTeleportRaw(20L << 16, 0f) == 20L << 16 && NecromancyPolicy.ScaledTeleportRaw(20L << 16, float.NaN) == 20L << 16 &&
      NecromancyPolicy.ScaledTeleportRaw(20L << 16, 1000f) == 1000L << 16 && NecromancyPolicy.ScaledTeleportRaw(0, 3f) == 0,
      "teleport distance: 3x of 20 m is 60 m; <=0/NaN keep shipped value; capped at 50x");
Check(NecromancyPolicy.ShouldHoldStuckTeleport(false, true, true, 11L << 16, 10, 20L << 16, null) &&
      NecromancyPolicy.ShouldHoldStuckTeleport(true, true, true, 11L << 16, 10, 20L << 16, null),
      "stuck teleport hold: near owner always holds, even following or past cap without a hit");
Check(NecromancyPolicy.ShouldHoldStuckTeleport(false, true, false, 11L << 16, 10, 20L << 16, 16L << 16) &&
      !NecromancyPolicy.ShouldHoldStuckTeleport(false, true, false, 11L << 16, 10, 20L << 16, null) &&
      !NecromancyPolicy.ShouldHoldStuckTeleport(false, true, false, 10L << 16, 10, 20L << 16, 14L << 16) &&
      NecromancyPolicy.ShouldHoldStuckTeleport(false, true, false, 9L << 16, 10, 20L << 16, null) &&
      NecromancyPolicy.ShouldHoldStuckTeleport(false, true, false, 11L << 16, 0, 20L << 16, null) &&
      NecromancyPolicy.ShouldHoldStuckTeleport(true, true, false, 5L << 16, 10, 20L << 16, null) &&
      !NecromancyPolicy.ShouldHoldStuckTeleport(true, true, false, 11L << 16, 10, 20L << 16, 19L << 16) &&
      !NecromancyPolicy.ShouldHoldStuckTeleport(true, true, false, 11L << 16, 0, 20L << 16, null) &&
      NecromancyPolicy.ShouldHoldStuckTeleport(true, true, false, 9L << 16, 0, 20L << 16, null) &&
      !NecromancyPolicy.ShouldHoldStuckTeleport(false, false, false, 0, 0, 20L << 16, 20L << 16),
      "stuck teleport hold beyond near radius: off-follow and in range, recent hit or below cap, 0 uncaps");
var profileErrors = new List<string>();
var bossProfile = NecromancyPolicy.ParseMinionProfile(" Teleport=60,follow_start=8,follow_stop=2.5, formation_radius=3,enemy_search_radius=15,follow_speed=1.5,avoid_radius=1,avoid_speed=0.75,stuck=OFFFOLLOW,future_key=ignored ", profileErrors);
Check(bossProfile == new MinionProfile(60, 8, 2.5, 3, 15, 1.5, 1, 0.75, StuckHoldMode.OffFollow) && profileErrors.Count == 0,
      "minion profile parser: all fields, invariant decimals, ignores unknown keys");
var normalProfile = NecromancyPolicy.ParseMinionProfile("teleport=NaN,follow_start=-1,follow_stop=,stuck=bad,avoid_speed=1e100,missing_equals,stuck=vanilla", profileErrors);
Check(normalProfile == new MinionProfile(StuckHold: StuckHoldMode.Vanilla) && profileErrors.Count == 6 &&
      NecromancyPolicy.ParseMinionProfile("", profileErrors) == new MinionProfile(), "minion profile parser: malformed values are reported, omitted fields stay null");
profileErrors.Clear();
var overrides = NecromancyPolicy.ParseMinionProfileOverrides("42:stuck=never; bad-guid:teleport=99; missing_colon; 77:follow_speed=x,follow_stop=3; 42:teleport=50,stuck=never", profileErrors);
Check(overrides.Count == 2 && overrides[42] == new MinionProfile(TeleportDistance: 50, StuckHold: StuckHoldMode.Never) &&
      overrides[77] == new MinionProfile(FollowStop: 3) && profileErrors.Count == 3 && profileErrors.Any(e => e.Contains("77") && e.Contains("follow_speed")),
      "minion override parser: resolves decimal GUIDs, last entry wins, reports invalid entries and fields");
var tiers = new Dictionary<string, MinionProfile>
{
    ["boss"] = bossProfile, ["giant"] = new(TeleportDistance: 60), ["elite"] = new(FollowStart: 6), ["normal"] = normalProfile
};
Check(NecromancyPolicy.SelectMinionProfile(42, 3, tiers, overrides) == ("npc:42", overrides[42]) &&
      NecromancyPolicy.SelectMinionProfile(99, 3, tiers, overrides) == ("boss", bossProfile) &&
      NecromancyPolicy.SelectMinionProfile(99, 1, tiers, overrides) == ("giant", tiers["giant"]) &&
      NecromancyPolicy.SelectMinionProfile(99, 2, tiers, overrides) == ("elite", tiers["elite"]) &&
      new[] { 0, 4, 5, 99 }.All(type => NecromancyPolicy.SelectMinionProfile(99, type, tiers, overrides) == ("normal", normalProfile)) &&
      NecromancyPolicy.SelectMinionProfile(null, null, tiers, overrides) == ("default", normalProfile),
      "minion profile selection: GUID wins over tier, unclassified types use normal, unresolved uses default");
Check(NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, true, true, false, 5L << 16, 10, 20L << 16, null) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, true, true, false, 11L << 16, 10, 20L << 16, 19L << 16) &&
      NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Never, true, true, false, 11L << 16, 10, 20L << 16, 19L << 16) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Never, true, true, false, 11L << 16, 10, 20L << 16, null) &&
      NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.OffFollow, false, true, true, 11L << 16, 10, 20L << 16, null) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Vanilla, false, true, true, 0, 10, 20L << 16, 20L << 16) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Vanilla, false, true, false, 0, 0, 20L << 16, 20L << 16) &&
      !NecromancyPolicy.ShouldHoldStuck(StuckHoldMode.Never, false, false, false, 0, 0, 20L << 16, 20L << 16),
      "minion stuck mode: offfollow = 0.16.1 rules, never = following held like off-follow, vanilla never holds");
Check(NecromancyPolicy.StuckModeOf(new MinionProfile(TeleportDistance: 50)) == StuckHoldMode.OffFollow &&
      NecromancyPolicy.StuckModeOf(null) == StuckHoldMode.OffFollow &&
      NecromancyPolicy.StuckModeOf(new MinionProfile(StuckHold: StuckHoldMode.Vanilla)) == StuckHoldMode.Vanilla,
      "minion stuck mode: a profile without stuck= defaults to offfollow");
Check(NecromancyPolicy.EntityLabel(9223372084099418004UL) == "E.01940.011" && NecromancyPolicy.EntityLabel(9223372118459156023UL) == "E.01591.019",
      "entity label matches the Unity log form E.index.version");
Check(types.Contains("Il2CppQuantum.UseNavDataComponent") && types.Contains("Il2CppQuantum.CorpseMarkerComponent"), "UseNavDataComponent / CorpseMarkerComponent exist");
Check(types.Contains("Il2CppQuantum.MinionComponent") && types.Contains("Il2CppQuantum.SpawnerRefComponent") &&
      types.Contains("Il2CppQuantum.PawnComponent") && types.Contains("Il2CppQuantum.NpcSpawnerComponent") &&
      types.Contains("Il2CppQuantum.EntityInstanceData16Component"),
    "T-139 AttachShield cleanup components exist");
foreach (var (type, name, result, parameters) in new[]
{
    ("Il2CppQuantum.ComponentTypeId", "GetComponentIndex", "System.Int32", "System.String"),
    ("Il2CppQuantum.Core.FrameBase", "Has", "System.Boolean", "Il2CppQuantum.EntityRef,System.Int32"),
    ("Il2CppQuantum.Core.FrameBase", "GetPointer", "Void*", "Il2CppQuantum.EntityRef,System.Int32"),
})
    Check(methods.Count(m => m.Type == type && m.Method == name && m.Return == result && m.Static == (name == "GetComponentIndex") &&
        string.Join(",", m.Args) == parameters) == 1, $"nav call {type}.{name}({parameters}) -> {result}");
Check(bases.TryGetValue("Il2CppQuantum.Frame", out var frameBase) && frameBase == "Il2CppQuantum.Core.FrameBase", "Frame derives from FrameBase (non-generic Has/GetPointer)");
// T-013 round 2: assist teleport reads HeroComponent.Flags (bit 0x4000 = IsSelfInCombat, native getter 0x05B2FF20)
// and HealthComponent Amount / MaxAmount (native +0x10 / +0x40) through the same non-generic index path.
foreach (var (type, name, result) in new[]
{
    ("Il2CppQuantum.HeroComponent", "get_IsSelfInCombat", "System.Boolean"),
    ("Il2CppQuantum.HealthComponent", "get_Amount", "Il2CppPhoton.Deterministic.FP"),
    ("Il2CppQuantum.HealthComponent", "get_MaxAmount", "Il2CppPhoton.Deterministic.FP"),
})
    Check(methods.Count(m => m.Type == type && m.Method == name && m.Return == result && !m.Static && m.Args.Length == 0) == 1,
        $"assist read {type}.{name} -> {result}");
Check(layouts.Any(l => l.Type == "Il2CppQuantum.HeroComponent" && l.Field == "Flags" && l.Offset == 0), "HeroComponent.Flags is the first field (combat bit read at +0)");
// T-029 reads the live action request and plays only the local hero's missing view animation.
foreach (var field in castFields)
    Check(layouts.Contains(field), $"cast layout {field.Type}.{field.Field} at +0x{field.Offset:x}");
const string CastState = "Il2CppMoon.IActiveAnimation";
foreach (var (type, name, result, parameters) in new[]
{
    (Q + "ActionComponent", "get_ActionLayerData", Q + "AssetRefActionData", ""),
    (Q + "ActionComponent", "GetData", Q + "ActionData", Frame + ",System.Int32"),
    ("Il2Cpp.QuantumAnimationDataAsset", "get_SourceAnim", "Il2CppMoon.ClipAnimation", ""),
    ("Il2CppMoon.MoonAnimator", "GetActiveAnimation", CastState, "Il2CppMoon.IAnimation"),
    ("Il2CppMoon.MoonAnimator", "Play", CastState,
        "Il2CppMoon.IAnimation,System.Int32,Il2CppSystem.Func`1<System.Boolean>,Il2CppSystem.Nullable`1<Il2CppMoon.MoonAnimatorLayerName>,Il2CppSystem.Action"),
    (CastState, "get_IsScheduledOrPlaying", "System.Boolean", ""),
    (CastState, "set_Time", "Void", "System.Single"),
    (CastState, "RequestStop", "Void", ""),
})
    Check(methods.Count(m => m.Type == type && m.Method == name && m.Return == result && !m.Static &&
        string.Join(",", m.Args) == parameters) == 1, $"cast call {type}.{name}({parameters}) -> {result}");
{
    var rings = NecromancyPolicy.AssignRings(new (ulong Id, double BaseRadius, double Spacing)[] { (7, 2, 1.5), (3, 2, 0.5), (5, 2, 0.5), (9, 2, 0) });
    Check(rings.Count == 3 && rings[3] == 2 && rings[5] == 3 && rings[7] == 5 && !rings.ContainsKey(9),
        "spacing rings: small personal radius innermost, one ring each, spacing 0 left alone");
    Check(NecromancyPolicy.EffectiveRing(1, 2, 5) == 2 && NecromancyPolicy.EffectiveRing(3.5, 2, 5) == 3.5 && NecromancyPolicy.EffectiveRing(9, 2, 5) == 5,
        "spacing ring only pulls inward");
    var far = new (double Distance, bool Near, bool Fighting, bool Eligible)[] { (20, false, true, true), (12, false, false, true) };
    var busy = new (double Distance, bool Near, bool Fighting, bool Eligible)[] { (20, false, true, true), (12, false, true, true) };
    Check(NecromancyPolicy.ChooseAssist(true, 0.9, 0.5, far, 100, 6) == (1, AssistReason.IdleMinion) &&
          NecromancyPolicy.ChooseAssist(true, 0.9, 0.5, busy, 100, 6) == (-1, AssistReason.None) &&
          NecromancyPolicy.ChooseAssist(true, 0.4, 0.5, busy, 100, 6) == (1, AssistReason.LowHealth) &&
          NecromancyPolicy.ChooseAssist(false, 0.1, 0.5, far, 100, 6) == (-1, AssistReason.None) &&
          NecromancyPolicy.ChooseAssist(true, 0.1, 0.5, far, 2, 6) == (-1, AssistReason.None),
        "assist teleport: idle minion at once, fighting minion only under the health threshold, never out of combat or inside the cooldown");
}
Check(NecromancyPolicy.InHoldRange(59, 7.9, 60, 8) && !NecromancyPolicy.InHoldRange(61, 0, 60, 8) && !NecromancyPolicy.InHoldRange(10, -8.1, 60, 8) &&
      NecromancyPolicy.InHoldRange(55, 30, 60, 0), "hold range: horizontal <= teleport distance and |dy| <= max dy (0 = no limit)");
// T-010 summon swap: field types the plugin writes, and the setting/limit rules.
const string Raise = "Il2CppQuantum.RaiseMinionActionData";
Check(methods.Any(m => m.Type == Raise && m.Method == "get_MinionNpcData" && m.Return == "Il2CppQuantum.AssetRefNpcData") &&
      methods.Any(m => m.Type == Raise && m.Method == "set_MinionNpcData" && m.Args.SequenceEqual(new[] { "Il2CppQuantum.AssetRefNpcData" })),
      "RaiseMinionActionData.MinionNpcData AssetRefNpcData get/set");
Check(methods.Any(m => m.Type == Raise && m.Method == "get_MaxActiveMinions" && m.Return == "System.Int32") &&
      methods.Any(m => m.Type == Raise && m.Method == "set_MaxActiveMinions" && m.Args.SequenceEqual(new[] { "System.Int32" })),
      "RaiseMinionActionData.MaxActiveMinions Int32 get/set");
Check(methods.Any(m => m.Type == Raise && m.Method == "get_UseCorpseNpcType" && (m.Return == "System.Boolean" || m.Return == "Il2CppQuantum.QBoolean")),
      "RaiseMinionActionData.UseCorpseNpcType readable (separates raiseMinion from revive)");
Check(methods.Any(m => m.Type == "Il2CppQuantum.NpcData" && m.Method == "get_EnemyType"), "NpcData.EnemyType readable");
// T-012 0.15.14: the roar move goes on ActionComponent.ActionLayer (ActionLayer.Action = 1), not layer 0 (Base = locomotion).
Check(methods.Count(m => m.Type == "Il2CppQuantum.ActionComponent" && m.Method == "get_ActionLayer" && m.Return == "System.Int32" && m.Args.Length == 0) == 1 &&
      methods.Count(m => m.Type == "Il2CppQuantum.ActionComponent" && m.Method == "get_BaseLayer" && m.Return == "System.Int32" && m.Args.Length == 0) == 1,
      "ActionComponent.ActionLayer / BaseLayer Int32 getters");
Check(methods.Any(m => m.Type == "Il2CppQuantum.ActionComponent" && m.Method == "IsExecutingAction" && m.Return == "System.Boolean" &&
          m.Args.SequenceEqual(new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.ActionData" })) &&
      methods.Any(m => m.Type == "Il2CppQuantum.ActionComponent" && m.Method == "IsExecuting" && m.Return == "System.Boolean" &&
          m.Args.SequenceEqual(new[] { "Il2CppQuantum.Frame", "System.Int32" })),
      "ActionComponent.IsExecutingAction(Frame, ActionData) / IsExecuting(Frame, Int32) for the roar trace");
Check(methods.Count(m => m.Type == "Il2CppQuantum.NpcDataRef" && m.Method == "Get" && m.Return == "Il2CppQuantum.NpcData" && m.Args.SequenceEqual(new[] { "Il2CppQuantum.Frame" })) == 1 &&
      methods.Any(m => m.Type == "Il2CppQuantum.NpcDataRef" && m.Method == "get_IsDefault") && types.Contains("Il2CppQuantum.NpcAttachmentComponent"),
      "minion NPC identity: NpcAttachmentComponent + NpcDataRef.Get(Frame) -> NpcData");
Check(NecromancyPolicy.MinionNpcGuid("warrick_boss") == 2680182020363611965 && NecromancyPolicy.MinionNpcGuid(" Warrick_Boss ") == NecromancyPolicy.WarrickBossNpc &&
      NecromancyPolicy.MinionNpcGuid("warrick_enemy") == 670058593051072033 && NecromancyPolicy.MinionNpcGuid("wildling") == NecromancyPolicy.WildlingSwordNpc &&
      NecromancyPolicy.MinionNpcGuid("native") == 0 && NecromancyPolicy.MinionNpcGuid("") == 0 && NecromancyPolicy.MinionNpcGuid(null) == 0 &&
      NecromancyPolicy.MinionNpcGuid("123") == 123 && NecromancyPolicy.MinionNpcGuid("-5") == 0 && NecromancyPolicy.MinionNpcGuid("warrick") == 0 &&
      NecromancyPolicy.DefaultMinionNpc == "native" && NecromancyPolicy.MinionNpcGuid(NecromancyPolicy.DefaultMinionNpc) == 0,
      "minion_npc: presets, GUID, native/empty/unknown/negative keep shipped data; default is native");
Check(NecromancyPolicy.MinionMaxActive(NecromancyPolicy.WarrickBossNpc, 1, 5) == 1 && NecromancyPolicy.MinionMaxActive(NecromancyPolicy.WarrickBossNpc, 0, 5) == 5 &&
      NecromancyPolicy.MinionMaxActive(0, 1, 5) == 5 && NecromancyPolicy.MinionMaxActive(NecromancyPolicy.WarrickBossNpc, 9, 5) == 5 &&
      NecromancyPolicy.MinionMaxActive(NecromancyPolicy.WarrickBossNpc, -2, 5) == 5 && NecromancyPolicy.MinionMaxActive(NecromancyPolicy.WarrickBossNpc, 3, 5) == 3,
      "minion_max_active: applies only while swapped, 0/negative keep shipped, never above shipped");
Check(Math.Abs(NecromancyPolicy.DistanceRaw(0, 0, 0, 3L << 16, 0, 4L << 16) - 5) < 1e-9, "teleport log distance: 16.16 vector length");
Check(NecromancyPolicy.ProxyLayoutOk(16, 184, 80, 264, 16, 4, 8) && !NecromancyPolicy.ProxyLayoutOk(16, 184, 80, 200, 16, 4, 8) &&
      !NecromancyPolicy.ProxyLayoutOk(16, 184, 80, 264, 16, 14, 8) && !NecromancyPolicy.ProxyLayoutOk(16, 184, 80, 264, 12, 4, 8) &&
      !NecromancyPolicy.ProxyLayoutOk(16, 184, 80, 264, 16, 4, 9) && !NecromancyPolicy.ProxyLayoutOk(0, 184, 80, 264, 16, 4, 8),
      "proxy layout guard: buffer inside group, group inside Damage, counter before buffer");
Check(methods.Any(m => m.Type == "Il2CppQuantum.PayloadProxyGroup" && m.Method == "get_Main") &&
      types.Contains("Il2CppQuantum.EventDamageResolved") && types.Contains("Il2CppQuantum.Damage"), "PayloadProxyGroup / Damage / EventDamageResolved exist");
Check(methods.Count(m => m.Type == "Il2CppQuantum.DamageAPI" && m.Method == "Kill" && m.Args.Length == 8) == 1, "DamageAPI.Kill(8 args) exists for lifetime expiry");
Check(NecromancyPolicy.ShouldRetryTint(0, 0) && NecromancyPolicy.ShouldRetryTint(2, 0) && !NecromancyPolicy.ShouldRetryTint(3, 0) &&
      !NecromancyPolicy.ShouldRetryTint(500, 0) && NecromancyPolicy.ShouldRetryTint(500, 1), "tint guard: give up after 3 attempts with no success, never once it has succeeded");
Check(NecromancyPolicy.MinionTeamTarget("players_noff", NecromancyPolicy.TeamPlayers) == NecromancyPolicy.TeamPlayersNoFF &&
      NecromancyPolicy.MinionTeamTarget("players_noff", NecromancyPolicy.TeamEnemies) == 0 && NecromancyPolicy.MinionTeamTarget("players_noff", 0) == 0 &&
      NecromancyPolicy.MinionTeamTarget("native", NecromancyPolicy.TeamPlayers) == 0 && NecromancyPolicy.MinionTeamTarget("players_noff", NecromancyPolicy.TeamPlayersNoFF) == 0,
      "minion team: only a Players-team minion moves to PlayersNoFF, and only in players_noff mode");
Check(methods.Count(m => m.Type == "Il2CppQuantum.TeamComponent") > 0 && methods.Any(m => m.Type == "Il2CppQuantum.EventDamageResolved" && m.Method == "get_Response"),
      "TeamComponent and EventDamageResolved.Response exist");
Check(NecromancyPolicy.MinionPairIsAllied(true, false, false, true) && NecromancyPolicy.MinionPairIsAllied(false, true, true, false) &&
      NecromancyPolicy.MinionPairIsAllied(true, false, true, false) && !NecromancyPolicy.MinionPairIsAllied(false, true, false, true) &&
      !NecromancyPolicy.MinionPairIsAllied(true, false, false, false) && !NecromancyPolicy.MinionPairIsAllied(false, false, true, false),
      "friendly-fire rule: minion<->hero and minion<->minion allied; hero<->hero and minion<->enemy unchanged");
foreach (var (name, sourcePlayer, sourceRaisedByPlayer, hitPlayer, hitRaisedByPlayer, expected) in new[]
{
    ("raised minion -> player", false, true, true, false, true),
    ("player -> raised minion", true, false, false, true, true),
    ("raised minion -> raised minion", false, true, false, true, true),
    ("player -> player", true, false, true, false, false),
    ("raised minion -> enemy", false, true, false, false, false),
    ("enemy -> raised minion", false, false, false, true, false),
    ("player -> enemy", true, false, false, false, false),
    ("unknown -> player", false, false, true, false, false)
})
{
    bool actual = NecromancyPolicy.BlocksRaisedMinionDamage(sourcePlayer, sourceRaisedByPlayer, hitPlayer, hitRaisedByPlayer);
    Check(actual == expected, "raised-minion damage: " + name);
}
Check(NecromancyPolicy.ShouldGrantCharacter("hero-b", "hero-a") && !NecromancyPolicy.ShouldGrantCharacter("hero-b", "hero-a, hero-b") &&
      !NecromancyPolicy.ShouldGrantCharacter("", "") && NecromancyPolicy.AddCharacter("hero-a", "hero-b") == "hero-a,hero-b" &&
      NecromancyPolicy.AddCharacter("hero-a,hero-b", "hero-b") == "hero-a,hero-b" && NecromancyPolicy.AddCharacter("", "hero-b") == "hero-b",
      "per-character grant list: grants once per name, case-insensitive");
Check(NecromancyPolicy.SlotLayoutOk(16, 16, 72, 12, 8, 4, 0, 8, 12) && NecromancyPolicy.SlotLayoutOk(16, 16, 64, 64, 8, 3, 0, 4, 12) && !NecromancyPolicy.SlotLayoutOk(16, 16, 71, 12, 8, 4, 0, 8, 12) && !NecromancyPolicy.SlotLayoutOk(16, 20, 64, 64, 8, 3, 0, 4, 12) &&
      !NecromancyPolicy.SlotLayoutOk(16, 16, 40, 40, 8, 3, 0, 4, 12) && !NecromancyPolicy.SlotLayoutOk(16, 16, 64, 64, 8, 3, 0, 0, 12),
      "slot layout guard accepts a consistent layout and rejects size/overflow/overlap mismatches");
Check(bases.TryGetValue("Il2CppQuantum.WeaponStaticData", out var wb) && wb == "Il2CppQuantum.EquippableItemData" &&
      bases.TryGetValue("Il2CppQuantum.EquippableItemData", out var eb) && eb == "Il2CppQuantum.HeroItemData",
      "WeaponStaticData -> EquippableItemData -> HeroItemData (tome can be awarded as AssetRefHeroItemData)");
Check(NecromancyPolicy.RunedTome.Length == NecromancyPolicy.RuneKeys.Length && NecromancyPolicy.RunedTome.Distinct().Count() == NecromancyPolicy.RunedTome.Length, "tome rune list well-formed");

// The compiled plugin must reference every hooked method name and must not use the Cheat item source.
using (var s = File.OpenRead(args[1]))
using (var pe = new PEReader(s))
{
    var r = pe.GetMetadataReader();
    var strings = new HashSet<string>();
    foreach (var h in r.MemberReferences) strings.Add(r.GetString(r.GetMemberReference(h).Name));
    var userStrings = new List<string>();
    var us = MetadataTokens.UserStringHandle(1);
    while (!us.IsNil) { userStrings.Add(r.GetUserString(us)); us = r.GetNextHandle(us); }
    var necroUserStrings = new HashSet<string>(StringComparer.Ordinal);
    var necroCallNames = new HashSet<string>(StringComparer.Ordinal);
    var necroTypeNames = new HashSet<string>(StringComparer.Ordinal);
    var necroGenericArgs = new List<string>();
    foreach (var th in r.TypeDefinitions)
    {
        string tn = p.GetTypeFromDefinition(r, th, 0);
        if (tn != "Necromancy" && !tn.StartsWith("Necromancy.", StringComparison.Ordinal)) continue;
        foreach (var fh in r.GetTypeDefinition(th).GetFields())
            necroTypeNames.Add(r.GetFieldDefinition(fh).DecodeSignature(p, (object)null));
        foreach (var mh in r.GetTypeDefinition(th).GetMethods())
        {
            var md = r.GetMethodDefinition(mh);
            var msig = md.DecodeSignature(p, (object)null);
            necroTypeNames.Add(msig.ReturnType);
            foreach (var pt in msig.ParameterTypes) necroTypeNames.Add(pt);
            if (md.RelativeVirtualAddress == 0) continue;
            var body = pe.GetMethodBody(md.RelativeVirtualAddress);
            if (!body.LocalSignature.IsNil)
            {
                foreach (var lt in r.GetStandaloneSignature(body.LocalSignature).DecodeLocalSignature(p, (object)null))
                    necroTypeNames.Add(lt);
            }
            var il = body.GetILBytes();
            for (int idx = 0; idx < il.Length;)
            {
                ushort code = il[idx++];
                if (code == 0xFE) code = (ushort)(0xfe00 | il[idx++]);
                var op = AuditOpcodes.ByValue[code];
                int size = op.OperandType switch
                {
                    OperandType.InlineNone => 0,
                    OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                    OperandType.InlineVar => 2,
                    OperandType.InlineI8 or OperandType.InlineR => 8,
                    OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, idx),
                    _ => 4
                };
                if (op.OperandType == OperandType.InlineString)
                {
                    int token = BitConverter.ToInt32(il, idx);
                    try { necroUserStrings.Add(r.GetUserString(MetadataTokens.UserStringHandle(token & 0x00FFFFFF))); } catch { }
                }
                else if (op.OperandType is OperandType.InlineMethod or OperandType.InlineField or OperandType.InlineType or OperandType.InlineTok)
                {
                    var token = MetadataTokens.EntityHandle(BitConverter.ToInt32(il, idx));
                    if (token.Kind == HandleKind.MethodSpecification)
                    {
                        var ms = r.GetMethodSpecification((MethodSpecificationHandle)token);
                        foreach (var ta in ms.DecodeSignature(p, (object)null)) necroGenericArgs.Add(ta);
                        if (ms.Method.Kind == HandleKind.MemberReference)
                        {
                            var mr = r.GetMemberReference((MemberReferenceHandle)ms.Method);
                            necroCallNames.Add(r.GetString(mr.Name));
                        }
                    }
                    else if (token.Kind == HandleKind.MemberReference)
                    {
                        var mr = r.GetMemberReference((MemberReferenceHandle)token);
                        if (mr.GetKind() == MemberReferenceKind.Method) necroCallNames.Add(r.GetString(mr.Name));
                        string parent = ResolveMemberParent(r, p, mr.Parent, out _, out _);
                        if (parent != null) necroTypeNames.Add(parent);
                    }
                    else if (token.Kind == HandleKind.TypeReference)
                    {
                        necroTypeNames.Add(p.GetTypeFromReference(r, (TypeReferenceHandle)token, 0));
                    }
                    else if (token.Kind == HandleKind.TypeSpecification)
                    {
                        necroTypeNames.Add(p.GetTypeFromSpecification(r, null, (TypeSpecificationHandle)token, 0));
                    }
                }
                idx += size;
            }
        }
    }

    foreach (var h in NecromancyPolicy.Hooks) Check(userStrings.Contains(h.Method), "plugin patches '" + h.Method + "' by name");
    Check(userStrings.Any(u => u.StartsWith("entrance start", StringComparison.Ordinal)), "plugin logs entrance start");
    Check(userStrings.Any(u => u.StartsWith("rise sim START", StringComparison.Ordinal)) &&
          userStrings.Any(u => u.StartsWith("rise visual START", StringComparison.Ordinal)), "plugin logs T-076 ground rise");
    // T-015 0.18.2: CrucibleUnlock JIT-compiles its view helpers before its own EntityView.GetActionView /
    // InitializeResourceManager detours; patching those first from this plugin crashed the game at launch.
    foreach (string forbidden in new[] { "GetActionView", "InitializeResourceManager" })
        Check(!necroUserStrings.Contains(forbidden), "Necromancy does not patch '" + forbidden + "' (CrucibleUnlock startup JIT order)");
    foreach (var entry in nativeEntrypoints)
        Check(userStrings.Contains(entry.Name), "compiled plugin resolves native entry " + entry.Name);

    foreach (var (name, result, parameters) in new[]
    {
        ("ResolveDamageNative", "Void", new[] { "System.IntPtr", "Il2CppQuantum.Damage*", "Il2CppQuantum.DamageResponse*", "System.IntPtr" }),
        ("ProjectileImpactNative", "Void", new[] { "System.IntPtr", "System.IntPtr", "System.UInt64", "System.UInt64",
            "System.IntPtr", "System.IntPtr", "System.IntPtr" }),
        ("ProxyLookupNative", "System.Boolean", new[] { "System.IntPtr", "Il2CppQuantum.ProxyTypeFlags",
            "Il2CppQuantum.EntityRef&", "System.IntPtr" })
    })
    {
        int matches = 0;
        foreach (var handle in r.TypeDefinitions)
        {
            var type = r.GetTypeDefinition(handle);
            if (r.GetString(type.Name) != name) continue;
            foreach (var method in type.GetMethods())
            {
                var definition = r.GetMethodDefinition(method);
                if (r.GetString(definition.Name) != "Invoke") continue;
                var signature = definition.DecodeSignature(p, (object)null);
                if (signature.ReturnType == result && signature.ParameterTypes.SequenceEqual(parameters)) matches++;
            }
        }
        Check(matches == 1, "compiled Windows x64 damage delegate " + name);
    }

    var pluginType = r.TypeDefinitions.Single(h => p.GetTypeFromDefinition(r, h, 0) == "Necromancy.NecromancyMod");
    var modMethods = r.GetTypeDefinition(pluginType).GetMethods();
    var installVisuals = modMethods.Single(h => r.GetString(r.GetMethodDefinition(h).Name) == "InstallMinionVisuals");
    var installCallers = modMethods.Where(h => CallsMethod(pe, r.GetMethodDefinition(h), installVisuals))
        .Select(h => r.GetString(r.GetMethodDefinition(h).Name)).ToArray();
    Check(installCallers.SequenceEqual(new[] { "OnUpdate" }),
        "visual hooks register only in OnUpdate after loader startup (callers: " + string.Join(", ", installCallers) + ")");

    foreach (var (name, result, parameters) in new[]
    {
        ("BeforeBossContentInit", "Void", new[] { Frame }),
        ("AfterBossContentInit", "Void", new[] { Frame }),
        ("BeforeBossCount", "System.Boolean", new[] { Frame, Entity, Q + "RaiseMinionActionData", "System.Int32&" }),
        ("BeforeBossHeroLoad", "Void", new[] { Frame }),
        ("AfterBossName", "Void", new[] { "Il2Cpp.HeroItemDataAsset", "System.String&" }),
        ("AfterBossDescription", "Void", new[] { "Il2Cpp.HeroItemDataAsset", "System.String&" }),
        ("AfterRaiseExecute", "Void", new[] { Frame, Entity, Q + "RaiseMinionActionData", "System.Boolean" }),
        ("AfterMinionSpawned", "Void", new[] { Entity, FPVector3, Guid }),
        ("AfterMinionTeleported", "Void", new[] { Entity, FPVector3, FPVector3, Q + "EventRaisedMinionTeleported" }),
        // T-013 round 2: the prefix also reads the frame and the target (assist retarget); the formation-slot
        // postfix rewrites the slot of a ringed minion.
        ("BeforeTargetStillValid", "System.Boolean", new[] { Frame, Entity, Entity, "System.Boolean&" }),
        ("AfterFormationSlot", "Void", new[] { Frame, Entity, Entity, "System.Int32&" }),
        ("BeforeCodexParryStart", "Void", new[] { "Il2CppMoon.Forsaken.ParryActionView" }),
        ("BeforeRuneScreenUniqueCheck", "System.Boolean", new[] { "Il2CppMoon.Forsaken.RuneScreen", Frame, "System.Boolean&" }),
        ("AfterRuneScreenRuneFilter", "Void", new[] { "Il2CppMoon.Forsaken.RuneScreen+__c__DisplayClass160_0", Frame, Entity, "System.Boolean&" }),
        ("AfterContainerInteract", "Void", new[] { Q + "LinkedContainerData", Frame, Entity, Entity }),
        ("AfterSpawningApiSpawnMinion", "Void", new[] { Frame, Entity, Entity }),
        ("AfterMinionSpawnedByAction", "Void", new[] { Frame, Entity, Entity }),
        ("BeforeActionUpdateCustomEvents", "Void", new[] { Frame, Entity, "System.Int32" }),
        ("BeforeDestroyAllSpawnedMinions", "System.Boolean", new[] { Frame, Entity }),
    })
    {
        int matches = r.GetTypeDefinition(pluginType).GetMethods().Count(h =>
        {
            var m = r.GetMethodDefinition(h);
            if (r.GetString(m.Name) != name || !m.Attributes.HasFlag(System.Reflection.MethodAttributes.Static)) return false;
            var sg = m.DecodeSignature(p, (object)null);
            return sg.ReturnType == result && sg.ParameterTypes.SequenceEqual(parameters);
        });
        Check(matches == 1 && userStrings.Contains(name), "compiled Necromancy callback " + name);
    }
    Check(necroCallNames.Contains("LoadImage") == bossPng, "plugin PNG support matches the ImageConversion reference");
    Check(!necroCallNames.Contains("PreviewAwardItemImmediate"), "no pickup-only loose rune grant");
    Check(!necroCallNames.Contains("get_m_allAssets"), "T-163: Necromancy never writes dynamic assets into RuntimeAssetResolutionContext.m_allAssets");
    // T-025 round 2: Boss runes are sold, not granted loose; shelves are topped up with the native add path.
    Check(!necroUserStrings.Any(u => u.Contains("GRANT NOT ADDED")), "plugin no longer grants Boss runes loose");
    Check(strings.Contains("TransferCount") && strings.Contains("GetInventoryEntity") && userStrings.Any(u => u.Contains(" shelf=")),
        "plugin tops up Eleanor's existing shelves");
    Check(userStrings.Contains("tome-runes rune screen hooks installed (deferred)"), "plugin installs the rune screen hooks deferred");
    // T-030: the Codex goes into the fourth trial's final reward chest and is recorded once it is taken out.
    Check(userStrings.Contains("boss-runes codex chest hook installed (fourth trial final reward chest)") &&
          userStrings.Any(u => u.StartsWith("boss-runes CODEX chest: fourth trial final reward chest=")) &&
          userStrings.Any(u => u.StartsWith("boss-runes CODEX chest: taken by '")) &&
          strings.Contains("GetSourcePlaylist") && strings.Contains("GetInstanceData"),
        "plugin puts the Codex in the fourth trial's final reward chest and records it when taken");
    Check(userStrings.Contains("codex_in_fourth_trial_chest") && userStrings.Contains("codex_auto_grant"),
        "plugin has the codex_in_fourth_trial_chest and codex_auto_grant settings");
    Check(userStrings.Contains("late hooks installing at main menu (no world simulation)") &&
          userStrings.Any(u => u.StartsWith("late hooks SKIPPED: a world started before the main-menu install window")),
        "plugin installs late hooks only at the main menu, never during a world (0.22.0-t025.2 crash)");
    // T-025 round 3: Boss runes and the Codex are entered in the UI item order map; the Codex is a White item.
    Check(strings.Contains("get_s_hierarchicalItemTypeMap") &&userStrings.Any(u => u.StartsWith("boss-runes item order: added=")),
        "plugin adds Boss runes and the Codex to InventoryHelper's item order map (empty vendor page)");
    Check(strings.Contains("TryChangeItemRarity") && userStrings.Any(u => u.StartsWith("boss-runes CODEX plain: entity=")),
        "plugin turns an older Gold Codex White with the native rarity change");
    // T-025 round 4: tooltips read ItemNameMsg, which the shipped raise-minion rune lacks.
    Check(strings.Contains("set_ItemNameMsg") && userStrings.Any(u => u.StartsWith("boss-runes NAME-MSG set on ")),
        "plugin gives every Boss rune wrapper its own name message (tooltip title)");
    // T-023: built DLL contains Codex registration, view, armament-view mapping and grant markers.
    Check(userStrings.Any(u => u.Contains("codex VIEW READY")), "plugin logs codex VIEW READY");
    Check(userStrings.Any(u => u.StartsWith("codex I=")), "plugin logs codex SIM READY");
    Check(userStrings.Contains("codex ARMAMENT-VIEW mapped"), "plugin logs codex ARMAMENT-VIEW mapped");
    Check(userStrings.Any(u => u.StartsWith("codex PARRY-VIEW repaired", StringComparison.Ordinal)), "plugin logs codex PARRY-VIEW repaired");
    Check(strings.Contains("set_ItemNameMsg") && userStrings.Any(u => u.StartsWith("codex NAME-MSG cloned", StringComparison.Ordinal)),
        "plugin clones ItemNameMsg and logs codex NAME-MSG cloned");
    Check(userStrings.Contains("CODEX") && userStrings.Any(u => u.StartsWith("boss-runes CODEX FAILED")) &&
        userStrings.Contains(" created for '"), "plugin logs boss-runes CODEX grant");
    Check(strings.Contains("RebuildWeaponToArmamentLookup") && strings.Contains("TryGetArmamentRef"), "plugin references ArmamentSystem lookup methods");
    // T-014: the built DLL carries the table-driven reaction path (a DLL built before T-014 fails these).
    Check(userStrings.Contains(GestureReactions.FileName) && userStrings.Any(u => u.StartsWith("reaction minion entity=")),
        "plugin loads " + GestureReactions.FileName + " and logs reaction commands");
    Check(!necroUserStrings.Any(u => u.StartsWith("roar minion entity=")), "plugin no longer runs the hard-coded Warrick roar path");
    // T-015 0.18.3: the Boss rune count must use native AiUtils.ExistsAlive; a managed Has<PendingDestructionComponent> /
    // Get<HealthComponent> threw NullReferenceException in play and blocked re-summoning after a Boss died.
    Check(!necroTypeNames.Any(t => t.Contains("PendingDestructionComponent", StringComparison.Ordinal)),
        "Necromancy does not touch PendingDestructionComponent from managed code (use AiUtils.ExistsAlive)");
    // T-016 round 3: the tracker is reached only through the non-generic index path; no managed generic over
    // NavMeshTrackerComponent (unproven in play) may be compiled into the plugin.
    Check(strings.Contains("GetComponentIndex") && strings.Contains("GetPointer") && userStrings.Any(u => u.StartsWith("minion NAV ")),
        "plugin turns on minion nav dynamic search via ComponentTypeId index");
    Check(!necroGenericArgs.Any(a => a.Contains("NavMeshTrackerComponent", StringComparison.Ordinal)),
        "Necromancy has no generic instantiation over NavMeshTrackerComponent");
    // T-028: the entrance finds Boss AI through PawnComponent.ControllerRef, reached only through the same index path.
    Check(userStrings.Contains("PawnComponent") && userStrings.Contains("AiControllerComponent") &&
          userStrings.Any(u => u.StartsWith("entrance AI component index ")),
        "entrance resolves PawnComponent / AiControllerComponent via ComponentTypeId index");
    Check(!necroGenericArgs.Any(a => a.Contains("PawnComponent", StringComparison.Ordinal)),
        "Necromancy has no generic instantiation over PawnComponent");
    foreach (string nonGeneric in new[] { "MinionComponent", "SpawnerRefComponent", "NpcSpawnerComponent", "EntityInstanceData16Component" })
        Check(!necroGenericArgs.Any(a => a.Contains("." + nonGeneric, StringComparison.Ordinal)),
            "Necromancy has no generic instantiation over " + nonGeneric);
    Check(!necroCallNames.Contains("TryGetPointer"), "Necromancy never calls Frame.TryGetPointer (its out T* wrapper needs the missing UIntPtr..ctor(IntPtr))");
    // T-013 round 2: owner health is read through the component index only; a managed generic over HealthComponent
    // threw in play (T-015 0.18.2 / 0.18.3).
    Check(userStrings.Any(u => u.StartsWith("minion ASSIST-TELEPORT ")) && userStrings.Any(u => u.StartsWith("minion SPACING ")) &&
          userStrings.Contains("HeroComponent") && userStrings.Contains("HealthComponent"),
        "plugin has the spacing rings and the assist teleport (component index path)");
    Check(!necroGenericArgs.Any(a => a.Contains("HealthComponent", StringComparison.Ordinal)),
        "Necromancy has no generic instantiation over HealthComponent");
    foreach (string shaderProp in new[] { "_EffectRimPower", "_EffectOpacity", "_EffectMaskLocalY", "_EffectMaskUV", "_EffectMaskUV2", "pooled_prefab_a1b6718c86a42414da2a92e41674369a", "_TintColor" })
        Check(userStrings.Contains(shaderProp), "plugin resolves look shader/vfx string '" + shaderProp + "'");
    foreach (var (type, name, sig) in new[] {

        ("Il2CppQuantum.RunesAPI+Weapon", "ApplyRuneModification", "Il2CppQuantum.Frame,Il2CppQuantum.RuneModificationType,Il2CppQuantum.EntityRef,System.Int32,Il2CppQuantum.EntityRef,Il2CppQuantum.EntityRef"),

        ("Il2CppQuantum.InventoryAPI", "GetFirstItemOfType", "Il2CppQuantum.Frame,Il2CppQuantum.EntityRef,Il2CppQuantum.HeroItemData"),

        ("Il2CppQuantum.ItemStatsSystem", "GetOrInitializeAllRunes", "Il2CppQuantum.Frame"),
        ("Il2CppQuantum.RunesAPI+Weapon", "HasRune", "Il2CppQuantum.Frame,Il2CppQuantum.EntityRef,System.Int32"),
        ("Il2CppQuantum.RunesAPI", "GetRune", "Il2CppQuantum.Frame,Il2CppQuantum.AssetRefHeroItemData"),
        ("Il2CppQuantum.AiUtils", "ExistsAlive", "Il2CppQuantum.Frame,Il2CppQuantum.EntityRef"),
        ("Il2CppQuantum.RuntimeCharacterDataAPI", "TryGetCharacterRef", "Il2CppQuantum.Frame,Il2CppQuantum.EntityRef,Il2CppQuantum.RuntimeCharacterReference&"),
        ("Il2CppQuantum.SavesAPIReferenceExtensions", "GetName", "Il2CppQuantum.RuntimeCharacterReference,Il2CppQuantum.Frame") })
    {
        Check(methods.Count(m => m.Type == type && m.Method == name && string.Join(",", m.Args) == sig) == 1 && strings.Contains(name),
            "runed-tome call " + type + "." + name + "(" + sig + ") exists and is referenced");
    }

    // Scan IL bodies of every external UnityEngine.*/Unity.*/Il2Cpp* method referenced by the compiled plugin
    // inside vendor/generated interop DLLs and fail if any resolves to an Il2CppInterop "Method unstripping failed" stub.
    var interopStubs = new Dictionary<(string Type, string Method, string Return, string Args), bool>();
    var interopBases = new Dictionary<string, string>();
    foreach (string dllPath in Directory.GetFiles(args[0], "*.dll"))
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
            string tn = p.GetTypeFromDefinition(dr, th, 0);
            var td = dr.GetTypeDefinition(th);
            var bt = td.BaseType;
            if (!bt.IsNil)
            {
                string bn = bt.Kind == HandleKind.TypeDefinition ? p.GetTypeFromDefinition(dr, (TypeDefinitionHandle)bt, 0)
                    : bt.Kind == HandleKind.TypeReference ? p.GetTypeFromReference(dr, (TypeReferenceHandle)bt, 0) : null;
                if (bn != null) interopBases[tn] = StripGenericArgs(bn);
            }
            foreach (var mh in td.GetMethods())
            {
                var md = dr.GetMethodDefinition(mh);
                var sg = md.DecodeSignature(p, (object)null);
                bool isStub = HasUnstrippingFailedStub(dpe, dr, md);
                interopStubs[(tn, dr.GetString(md.Name), sg.ReturnType, string.Join(",", sg.ParameterTypes))] = isStub;
            }
        }
    }
    Check(interopStubs.TryGetValue(("UnityEngine.Transform", "SetParent", "Void", "UnityEngine.Transform,System.Boolean"), out bool knownStub) && knownStub,
        "IL unstripping-stub scanner self-check detects known stub UnityEngine.Transform.SetParent(Transform, bool)");

    int scannedInteropCalls = 0;
    var foundStubs = new List<string>();
    var unresolvedInterop = new List<string>();
    foreach (var mrh in r.MemberReferences)
    {
        var mr = r.GetMemberReference(mrh);
        if (mr.GetKind() != MemberReferenceKind.Method) continue;
        string targetType = ResolveMemberParent(r, p, mr.Parent, out string scopeAsm, out bool isGenericParent);
        if (targetType == null || scopeAsm == null) continue;
        if (!scopeAsm.StartsWith("UnityEngine", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Unity.", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Il2Cpp", StringComparison.Ordinal)) continue;
        string methodName = r.GetString(mr.Name);
        var sg = mr.DecodeMethodSignature(p, (object)null);
        string ret = sg.ReturnType;
        string argSig = string.Join(",", sg.ParameterTypes);
        bool? stubState = LookupStub(interopStubs, interopBases, targetType, methodName, ret, argSig, isGenericParent);
        if (stubState is null)
        {
            unresolvedInterop.Add($"{scopeAsm}!{targetType}.{methodName}({argSig}) -> {ret}");
            continue;
        }
        ++scannedInteropCalls;
        if (stubState.Value) foundStubs.Add($"{scopeAsm}!{targetType}.{methodName}({argSig})");
    }
    Check(scannedInteropCalls > 50, $"IL unstripping-stub scanner checked {scannedInteropCalls} referenced Unity/IL2CPP methods");
    Check(unresolvedInterop.Count == 0, "all referenced Unity/IL2CPP methods resolved in vendor/generated" +
        (unresolvedInterop.Count > 0 ? ": " + string.Join("; ", unresolvedInterop.Take(5)) : ""));
    Check(foundStubs.Count == 0, "compiled plugin calls zero 'Method unstripping failed' stubs" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));
}
if (failures > 0) { Console.WriteLine(failures + " check(s) failed"); return 1; }
Console.WriteLine("All necromancy metadata checks passed.");
return 0;

static string StripGenericArgs(string typeName)
{
    int lt = typeName.IndexOf('<');
    return lt < 0 ? typeName : typeName[..lt];
}

// Decode instruction boundaries: a metadata token can also occur inside unrelated operands.
static bool CallsMethod(PEReader pe, MethodDefinition caller, MethodDefinitionHandle callee)
{
    if (caller.RelativeVirtualAddress == 0) return false;
    var il = pe.GetMethodBody(caller.RelativeVirtualAddress).GetILBytes();
    for (int i = 0; i < il.Length;)
    {
        ushort code = il[i++];
        if (code == 0xfe) code = (ushort)(0xfe00 | il[i++]);
        var opcode = AuditOpcodes.ByValue[code];
        if (opcode == OpCodes.Call &&
            BitConverter.ToInt32(il, i) == MetadataTokens.GetToken(callee)) return true;
        i += opcode.OperandType switch
        {
            OperandType.InlineNone => 0,
            OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
            OperandType.InlineVar => 2,
            OperandType.InlineI8 or OperandType.InlineR => 8,
            OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
            _ => 4
        };
    }
    return false;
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

static string ResolveAssemblyScope(MetadataReader r, EntityHandle scope)
{
    while (!scope.IsNil && scope.Kind == HandleKind.TypeReference)
        scope = r.GetTypeReference((TypeReferenceHandle)scope).ResolutionScope;
    return scope.Kind == HandleKind.AssemblyReference
        ? r.GetString(r.GetAssemblyReference((AssemblyReferenceHandle)scope).Name)
        : null;
}

static string ResolveMemberParent(MetadataReader r, Names p, EntityHandle parent, out string scopeAsm, out bool isGenericParent)
{
    scopeAsm = null;
    isGenericParent = false;
    if (parent.Kind == HandleKind.TypeReference)
    {
        var tr = r.GetTypeReference((TypeReferenceHandle)parent);
        scopeAsm = ResolveAssemblyScope(r, tr.ResolutionScope);
        return p.GetTypeFromReference(r, (TypeReferenceHandle)parent, 0);
    }
    if (parent.Kind == HandleKind.TypeSpecification)
    {
        isGenericParent = true;
        string full = p.GetTypeFromSpecification(r, null, (TypeSpecificationHandle)parent, 0);
        string baseName = StripGenericArgs(full);
        foreach (var trh in r.TypeReferences)
        {
            if (p.GetTypeFromReference(r, trh, 0) == baseName)
            {
                scopeAsm = ResolveAssemblyScope(r, r.GetTypeReference(trh).ResolutionScope);
                break;
            }
        }
        return baseName;
    }
    return null;
}

static bool? LookupStub(Dictionary<(string Type, string Method, string Return, string Args), bool> stubs,
    Dictionary<string, string> bases, string startType, string method, string ret, string args, bool isGenericParent)
{
    string cur = startType;
    for (int depth = 0; cur != null && depth < 16; depth++)
    {
        if (stubs.TryGetValue((cur, method, ret, args), out bool exact)) return exact;
        if (isGenericParent)
        {
            int argCount = args.Length == 0 ? 0 : CountTopLevelCommas(args) + 1;
            foreach (var kv in stubs)
            {
                if (kv.Key.Type == cur && kv.Key.Method == method)
                {
                    int defArgCount = kv.Key.Args.Length == 0 ? 0 : CountTopLevelCommas(kv.Key.Args) + 1;
                    if (defArgCount == argCount) return kv.Value;
                }
            }
        }
        bases.TryGetValue(cur, out cur);
    }
    return null;
}

static int CountTopLevelCommas(string s)
{
    int depth = 0, commas = 0;
    foreach (char c in s)
    {
        if (c == '<') ++depth;
        else if (c == '>') --depth;
        else if (c == ',' && depth == 0) ++commas;
    }
    return commas;
}
sealed class Names : ISignatureTypeProvider<string, object>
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
        var t = r.GetTypeDefinition(h); var parent = t.GetDeclaringType();
        return parent.IsNil ? r.GetString(t.Namespace) + "." + r.GetString(t.Name) : GetTypeFromDefinition(r, parent, 0) + "+" + r.GetString(t.Name);
    }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k)
    {
        var t = r.GetTypeReference(h);
        return t.ResolutionScope.Kind == HandleKind.TypeReference
            ? GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + r.GetString(t.Name)
            : r.GetString(t.Namespace) + "." + r.GetString(t.Name);
    }
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) => r.GetTypeSpecification(h).DecodeSignature(this, c);
}


static class AuditOpcodes
{
    public static readonly Dictionary<ushort, OpCode> ByValue =
        typeof(OpCodes).GetFields()
        .Where(f => f.FieldType == typeof(OpCode))
        .Select(f => (OpCode)f.GetValue(null))
        .ToDictionary(op => unchecked((ushort)op.Value));
}
