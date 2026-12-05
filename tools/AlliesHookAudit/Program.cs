using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Allies;

// Pure System.Reflection.Metadata audit: never loads game or plugin assemblies into the CLR.
// Usage: AlliesHookAudit <vendor/generated dir> <built NRFWAllies.dll>
if (args.Length < 2)
{
    Console.WriteLine("Usage: AlliesHookAudit <vendor/generated dir> <built NRFWAllies.dll>");
    return 1;
}

string generatedDir = args[0];
string pluginPath = args[1];

var provider = new TypeNameProvider();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var layouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var explicitLayouts = new HashSet<string>();
var types = new HashSet<string>();

const string Q = "Il2CppQuantum.";
const string FP = "Il2CppPhoton.Deterministic.FP";
const string FPVector3 = "Il2CppPhoton.Deterministic.FPVector3";
const string Frame = Q + "Frame";
const string Entity = Q + "EntityRef";
const string Guid = Q + "AssetGuid";

var expectedFields = new (string Type, string Field, string FieldType, int Offset)[]
{
    (Q + "Damage", "HitEntity", Entity, 0x28),
    (Q + "Damage", "Proxy", Q + "PayloadProxyGroup", 0xb8),
    (Q + "DamageResponse", "Type", Q + "DamagePayloadResponseType", 0x08),
    (Q + "ProjectileComponent", "InstigatorRef", Entity, 0x30),
    (Q + "CascadeInstanceComponent", "Caster", Entity, 0x40),
    (Q + "TeamComponent", "Data", Q + "AssetRefTeamData", 0x00),
    (Q + "TransformComponent", "RawPosition", FPVector3, 0x08),
    (Q + "NavMeshTrackerComponent", "NavMeshDynamicSearch", Q + "QBoolean", 0x08),
    (Q + "DamageResolverComponent", "IgnoreDamage", Q + "QBoolean", 0x00),
    (Q + "PawnComponent", "ControllerRef", Entity, 0x00),
    (Q + "PathFollowingRequest", "SqrAcceptanceRadius", FP, 0x38),
    (Q + "AssetRefNpcData", "Id", Guid, 0x00),
    (Q + "AssetRefEntityData", "Id", Guid, 0x00),
    (Q + "AssetRefTeamData", "Id", Guid, 0x00),
    (Q + "AssetRefModifierData", "Id", Guid, 0x00),
    (Q + "AssetGuid", "Value", "System.Int64", 0x00),
    (Q + "EntityRef", "Raw", "System.UInt64", 0x00),
    (Q + "QBoolean", "Value", "System.Int32", 0x00),
    (FP, "RawValue", "System.Int64", 0x00),
};

var expectedFieldLookup = expectedFields.ToLookup(f => f.Type);

string[] inspectedAssemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2Cpp__forsaken",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
    "UnityEngine.IMGUIModule",
};

foreach (string asmName in inspectedAssemblies)
{
    string path = Path.Combine(generatedDir, asmName + ".dll");
    using var stream = File.OpenRead(path);
    using var pe = new PEReader(stream);
    var reader = pe.GetMetadataReader();

    foreach (var th in reader.TypeDefinitions)
    {
        string typeName = provider.GetTypeFromDefinition(reader, th, 0);
        types.Add(typeName);
        var def = reader.GetTypeDefinition(th);
        if ((def.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.ExplicitLayout)
            explicitLayouts.Add(typeName);

        foreach (var mh in def.GetMethods())
        {
            var m = reader.GetMethodDefinition(mh);
            var sig = m.DecodeSignature(provider, (object)null!);
            methods.Add((typeName, reader.GetString(m.Name), sig.ReturnType, sig.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(MethodAttributes.Static)));
        }

        foreach (var expected in expectedFieldLookup[typeName])
        {
            foreach (var fh in def.GetFields())
            {
                var field = reader.GetFieldDefinition(fh);
                if (reader.GetString(field.Name) == expected.Field)
                    layouts.Add((typeName, expected.Field, field.DecodeSignature(provider, (object)null!), field.GetOffset()));
            }
        }
    }
}

int failures = 0;
int passes = 0;
void Check(bool ok, string label)
{
    if (ok)
    {
        passes++;
    }
    else
    {
        failures++;
        Console.WriteLine("FAIL: " + label);
    }
}

// 1. Verify every declared Harmony/Native hook target exists uniquely with exact signature.
Check(AlliesPolicy.Hooks.Length == 8, "8 hook/native targets declared in AlliesPolicy.Hooks");
foreach (var h in AlliesPolicy.Hooks)
{
    int matches = methods.Count(m =>
        m.Type == h.Type && m.Method == h.Method && m.Return == h.Return &&
        m.Static == h.IsStatic && m.Args.SequenceEqual(h.Args));
    Check(matches == 1, $"hook target {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} static={h.IsStatic}");
}

// 2. Verify all runtime APIs called by AlliesSimulation / AlliesPanel / AlliesDamageProtection.
var requiredCalls = new (string Type, string Method, string Return, bool Static, string[] Args)[]
{
    ("Il2CppPhoton.Deterministic.DeterministicFrame", "get_IsVerified", "System.Boolean", false, Array.Empty<string>()),
    (Q + "StreamingAPI", "FindScopeEntityForChunkContainingEntity", Entity, true, new[] { Frame, Entity }),
    (Frame, "get_InstanceDataStorage", Q + "InstanceDataStorageSystem", false, Array.Empty<string>()),
    (Q + "InstanceDataStorageSystem", "get_m_storageNpcData", Q + "InstanceDataStorageSystem+Storage`1<" + Q + "NpcData>", false, Array.Empty<string>()),
    (Q + "InstanceDataStorageSystem", "get_m_storageEntityData", Q + "InstanceDataStorageSystem+Storage`1<" + Q + "EntityData>", false, Array.Empty<string>()),
    (Q + "InstanceDataStorageSystem+Storage`1", "get_m_lookup", "Il2CppSystem.Collections.Generic.Dictionary`2<System.Int64,System.Int32>", false, Array.Empty<string>()),
    (Q + "InstanceDataStorageSystem+Storage`1", "get_m_storage", "Il2CppSystem.Collections.Generic.List`1<!0>", false, Array.Empty<string>()),
    ("Il2CppSystem.Collections.Generic.Dictionary`2", "TryGetValue", "System.Boolean", false, new[] { "!0", "!1&" }),
    ("Il2CppSystem.Collections.Generic.List`1", "get_Count", "System.Int32", false, Array.Empty<string>()),
    ("Il2CppSystem.Collections.Generic.List`1", "get_Item", "!0", false, new[] { "System.Int32" }),
    (Q + "AssetObject", "get_Guid", Guid, false, Array.Empty<string>()),
    (Q + "NpcData", "get_EntityDataAssetRef", Q + "AssetRefEntityData", false, Array.Empty<string>()),
    (Q + "Core.FrameBase", "Exists", "System.Boolean", false, new[] { Entity }),
    (Q + "IntegrationAPI", "GetRootIntegrationGroup", Entity, true, new[] { Frame }),
    (Q + "SpawningAPI", "SpawnEntity", Entity, true, new[] { Frame, Q + "AssetRefNpcData", FPVector3, FP, Entity, Q + "EnemyDifficulty" }),
    (Q + "ModifierSystem", "AddModifier", Q + "ModifierInstance*", true, new[] { Frame, Entity, Entity, Q + "AssetRefModifierData", Q + "PayloadProxyGroup", Q + "ScalingMeta" }),
    (Q + "PayloadProxyGroup", "RegisterProxy", "Void", false, new[] { Frame, Entity }),
    (Q + "ScalingMeta", "get_Default", Q + "ScalingMeta", true, Array.Empty<string>()),
    (Q + "Physics", "TryProjectToFloor", "System.Boolean", true, new[] { Frame, FPVector3, FP, FPVector3 + "&" }),
    (Q + "TransformComponent", "SetHasDiscontinuousMovement", "Void", false, Array.Empty<string>()),
    (Q + "TransformComponent", "get_Rotation", FP, false, Array.Empty<string>()),
    (Q + "AiUtils", "TryGetAiControllerComponentFromPawn", "System.Boolean", true, new[] { Frame, Entity, Q + "AiControllerComponent*&" }),
    (Q + "AiControllerComponent", "HasAttackTarget", "System.Boolean", false, new[] { Frame }),
    (Q + "AiControllerComponent", "SetAttackTarget", "Void", false, new[] { Frame, Entity }),
    (Q + "PathFollowingRequest", ".ctor", "Void", false, new[] { FPVector3 }),
    (Q + "PathFollowingComponent", "SubmitRequest", Q + "PathFollowingRequestStatus", false, new[] { Frame, Q + "PathFollowingRequest&" }),
    (Q + "ComponentTypeId", "GetComponentIndex", "System.Int32", true, new[] { "System.String" }),
    (Q + "Core.FrameBase", "Has", "System.Boolean", false, new[] { Entity, "System.Int32" }),
    (Q + "Core.FrameBase", "GetPointer", "Void*", false, new[] { Entity, "System.Int32" }),
    (Q + "Core.FrameBase", "GetAllEntityRefs", "Void", false, new[] { "Il2CppSystem.Collections.Generic.List`1<" + Entity + ">" }),
    (Frame, "Destroy", Q + "DestroyResult", false, new[] { Entity }),
    (Frame, "GetPlayerHero", Entity, false, new[] { Q + "PlayerRef" }),
    (Frame, "get_Game", Q + "MoonQuantumGame", false, Array.Empty<string>()),
    (Frame, "get_IsAuthoritativeVerified", "System.Boolean", false, Array.Empty<string>()),
    (Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", false, Array.Empty<string>()),
    (Q + "EntityRefExtensions", "ExistsAndNotPendingDestruction", "System.Boolean", true, new[] { Entity, Frame }),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_Active", "Il2CppMoon.TheLoop.ViewFrame", true, Array.Empty<string>()),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_IsDisposed", "System.Boolean", false, Array.Empty<string>()),
    ("UnityEngine.GUI", "Box", "Void", true, new[] { "UnityEngine.Rect", "System.String" }),
    ("UnityEngine.GUI", "Label", "Void", true, new[] { "UnityEngine.Rect", "System.String" }),
    ("UnityEngine.GUI", "Button", "System.Boolean", true, new[] { "UnityEngine.Rect", "System.String" }),
    ("UnityEngine.Rect", ".ctor", "Void", false, new[] { "System.Single", "System.Single", "System.Single", "System.Single" }),
};

foreach (var c in requiredCalls)
{
    int matches = methods.Count(m =>
        m.Type == c.Type && m.Method == c.Method && m.Return == c.Return &&
        m.Static == c.Static && m.Args.SequenceEqual(c.Args));
    Check(matches == 1, $"API call {c.Type}.{c.Method}({string.Join(", ", c.Args)}) -> {c.Return}");
}

// 3. Verify explicit struct layouts and native field offsets.
foreach (var field in expectedFields)
{
    Check(explicitLayouts.Contains(field.Type), $"explicit layout on {field.Type}");
    Check(layouts.Contains(field), $"field layout {field.Type}.{field.Field} : {field.FieldType} @ 0x{field.Offset:X}");
}

// 4. Inspect built NRFWAllies.dll metadata (assembly identity, Harmony callback methods, no CrucibleUnlock dependency).
Check(File.Exists(pluginPath), "built plugin DLL exists");
if (File.Exists(pluginPath))
{
    using var pluginStream = File.OpenRead(pluginPath);
    using var pluginPe = new PEReader(pluginStream);
    var pr = pluginPe.GetMetadataReader();
    var asmDef = pr.GetAssemblyDefinition();
    Check(pr.GetString(asmDef.Name) == "NRFWAllies", "assembly name is NRFWAllies");

    var refs = new HashSet<string>();
    foreach (var rh in pr.AssemblyReferences)
        refs.Add(pr.GetString(pr.GetAssemblyReference(rh).Name));
    Check(!refs.Contains("CrucibleUnlock"), "standalone: no dependency on CrucibleUnlock");
    Check(!refs.Contains("NRFWNecromancy"), "standalone: no dependency on NRFWNecromancy");
    Check(refs.Contains("UnityEngine.IMGUIModule"), "references UnityEngine.IMGUIModule");

    var pluginMethods = new HashSet<string>();
    foreach (var th in pr.TypeDefinitions)
    {
        string tn = provider.GetTypeFromDefinition(pr, th, 0);
        foreach (var mh in pr.GetTypeDefinition(th).GetMethods())
            pluginMethods.Add(tn + "." + pr.GetString(pr.GetMethodDefinition(mh).Name));
    }

    string[] expectedCallbacks =
    {
        "Allies.AlliesMod.AfterCreateSystems",
        "Allies.AlliesMod.AfterEndOfFrame",
        "Allies.AlliesMod.AfterAreAllies",
        "Allies.AlliesMod.AfterDoesSupportSerialization",
        "Allies.AlliesMod.BeforePreSerialize",
        "Allies.AlliesMod.BeforeResolveCompanionDamage",
        "Allies.AlliesMod.BeforeCompanionProjectileImpact",
        "Allies.AlliesMod.OnInitializeMelon",
        "Allies.AlliesMod.OnDeinitializeMelon",
        "Allies.AlliesMod.OnUpdate",
        "Allies.AlliesMod.OnGUI",
    };
    foreach (string cb in expectedCallbacks)
        Check(pluginMethods.Contains(cb), "plugin callback present: " + cb);

    // Verify no risky IL2CPP generic component calls (we use non-generic ComponentTypeId + Has/GetPointer everywhere).
    var memberRefs = new HashSet<string>();
    foreach (var mrh in pr.MemberReferences)
    {
        var mr = pr.GetMemberReference(mrh);
        string mname = pr.GetString(mr.Name);
        if (mr.Parent.Kind == HandleKind.TypeReference)
        {
            string parentType = provider.GetTypeFromReference(pr, (TypeReferenceHandle)mr.Parent, 0);
            memberRefs.Add(parentType + "." + mname);
        }
    }
    Check(!memberRefs.Contains("Il2CppQuantum.EntityRefExtensions.Has"), "no generic EntityRefExtensions.Has<T>");
    Check(!memberRefs.Contains("Il2CppQuantum.EntityRefExtensions.Get"), "no generic EntityRefExtensions.Get<T>");
    Check(!memberRefs.Contains("Il2CppQuantum.Core.FrameBase.GetComponentIterator"), "no generic FrameBase.GetComponentIterator<T>");
    Check(memberRefs.Contains("Il2CppQuantum.ComponentTypeId.GetComponentIndex"), "uses non-generic ComponentTypeId.GetComponentIndex");
    Check(memberRefs.Contains("Il2CppQuantum.SpawningAPI.SpawnEntity"), "calls SpawningAPI.SpawnEntity");
    Check(memberRefs.Contains("Il2CppQuantum.ModifierSystem.AddModifier"), "calls ModifierSystem.AddModifier");
}

Console.WriteLine($"AlliesHookAudit: {passes} passed, {failures} failed.");
return failures == 0 ? 0 : 1;

sealed class TypeNameProvider : ISignatureTypeProvider<string, object>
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
        return t.ResolutionScope.Kind == HandleKind.TypeReference
            ? GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + r.GetString(t.Name)
            : (string.IsNullOrEmpty(r.GetString(t.Namespace)) ? r.GetString(t.Name) : r.GetString(t.Namespace) + "." + r.GetString(t.Name));
    }
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k)
        => r.GetTypeSpecification(h).DecodeSignature(this, c);
}
