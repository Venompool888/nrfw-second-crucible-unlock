using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using BountiesWillem;

// Metadata-only PE audit: never loads any inspected game or plugin assembly.
// Usage: BountiesWillemHookAudit <vendor/generated dir> <built NRFWBountiesWillem.dll>
if (args.Length < 2)
{
    Console.WriteLine("Usage: BountiesWillemHookAudit <vendor/generated dir> <NRFWBountiesWillem.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginDll = args[1];

var provider = new Names();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var layouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var fieldPresence = new HashSet<(string Type, string Field, string FieldType)>();
var typeBases = new Dictionary<string, string>();
var explicitLayouts = new HashSet<string>();
var enumConstants = new Dictionary<(string Type, string Field), int>();

const string Q = "Il2CppQuantum.";
const string FP = "Il2CppPhoton.Deterministic.FP";
const string FPVector3 = "Il2CppPhoton.Deterministic.FPVector3";
const string Frame = Q + "Frame";
const string Entity = Q + "EntityRef";
const string Guid = Q + "AssetGuid";

var requiredFields = new[]
{
    (Type: Q + "TransformComponent", Field: "RawPosition", FieldType: FPVector3, Offset: BountiesWillemPolicy.TransformRawPositionOffset),
    (Type: Q + "HeroComponent", Field: "HouseData", FieldType: Q + "AssetRefHouseData", Offset: BountiesWillemPolicy.HeroHouseDataOffset),
    (Type: Q + "HeroComponent", Field: "RestedBonusData", FieldType: Q + "AssetRefRestedBonusData", Offset: BountiesWillemPolicy.HeroRestedBonusDataOffset),
    (Type: Q + "NpcAttachmentComponent", Field: "InteractionController", FieldType: Q + "InteractionControllerDataRef", Offset: BountiesWillemPolicy.NpcAttachmentInteractionControllerOffset),
    (Type: Q + "NpcAttachmentComponent", Field: "NpcData", FieldType: Q + "NpcDataRef", Offset: BountiesWillemPolicy.NpcAttachmentNpcDataOffset),
    (Type: Q + "HumanoidEnemyComponent", Field: "OffHandItem", FieldType: Q + "AssetRefEnemyWeaponData", Offset: 0x18),
    (Type: Q + "HouseItemComponent", Field: "HouseData", FieldType: Q + "AssetRefHouseData", Offset: 0x00),
    (Type: Q + "ComfortAPI+ComfortCalculationResult", Field: "BaseScore", FieldType: "System.Int32", Offset: 0x00),
    (Type: Q + "ComfortAPI+ComfortCalculationResult", Field: "CategoryVarietyBonus", FieldType: "System.Int32", Offset: 0x04),
    (Type: Q + "ComfortAPI+ComfortCalculationResult", Field: "ItemVarietyBonus", FieldType: "System.Int32", Offset: 0x08),
    (Type: Q + "ComfortAPI+ComfortCalculationResult", Field: "TierBonus", FieldType: "System.Int32", Offset: 0x0C),
    (Type: Q + "ComfortAPI+ComfortCalculationResult", Field: "FinalComfortScore", FieldType: "System.Int32", Offset: 0x10),
    (Type: Q + "ComfortAPI+ComfortCalculationResult", Field: "ItemsPlaced", FieldType: "System.Int32", Offset: 0x14),
    (Type: Q + "ComfortAPI+ComfortCalculationResult", Field: "UniqueItemTypes", FieldType: "System.Int32", Offset: 0x18),
    (Type: Q + "ComfortAPI+ComfortCalculationResult", Field: "CategoriesFilled", FieldType: "System.Int32", Offset: 0x1C),
    (Type: Q + "AssetRefNpcData", Field: "Id", FieldType: Guid, Offset: 0x00),
    (Type: Q + "AssetRefEnemyWeaponData", Field: "Id", FieldType: Guid, Offset: 0x00),
    (Type: Q + "AssetRefHouseData", Field: "Id", FieldType: Guid, Offset: 0x00),
    (Type: Q + "AssetRefRestedBonusData", Field: "Id", FieldType: Guid, Offset: 0x00),
    (Type: Q + "AssetRefComfortConfigData", Field: "Id", FieldType: Guid, Offset: 0x00),
    (Type: Guid, Field: "Value", FieldType: "System.Int64", Offset: 0x00),
    (Type: Entity, Field: "Raw", FieldType: "System.UInt64", Offset: 0x00),
    (Type: FP, Field: "RawValue", FieldType: "System.Int64", Offset: 0x00),
};

var checkedFieldsByType = requiredFields.ToLookup(f => f.Type);

string[] inspectedAssemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cpp__forsaken",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
    "UnityEngine.IMGUIModule",
    "Unity.Addressables",
    "Unity.ResourceManager",
};

foreach (string asm in inspectedAssemblies)
{
    string dllPath = Path.Combine(generatedDir, asm + ".dll");
    using var s = File.OpenRead(dllPath);
    using var pe = new PEReader(s);
    var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        var td = r.GetTypeDefinition(th);
        string tn = provider.GetTypeFromDefinition(r, th, 0);
        if ((td.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.ExplicitLayout)
            explicitLayouts.Add(tn);
        if (!td.BaseType.IsNil)
        {
            string bt = td.BaseType.Kind == HandleKind.TypeDefinition
                ? provider.GetTypeFromDefinition(r, (TypeDefinitionHandle)td.BaseType, 0)
                : td.BaseType.Kind == HandleKind.TypeReference
                    ? provider.GetTypeFromReference(r, (TypeReferenceHandle)td.BaseType, 0)
                    : "";
            if (bt.Length > 0) typeBases[tn] = bt;
        }

        foreach (var mh in td.GetMethods())
        {
            var m = r.GetMethodDefinition(mh);
            var sg = m.DecodeSignature(provider, null);
            methods.Add((tn, r.GetString(m.Name), sg.ReturnType, sg.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(MethodAttributes.Static)));
        }

        if (tn == Q + "HealthComponent")
        {
            foreach (var fh in td.GetFields())
            {
                var f = r.GetFieldDefinition(fh);
                fieldPresence.Add((tn, r.GetString(f.Name), f.DecodeSignature(provider, null)));
            }
        }

        if (tn is Q + "ComfortCategory" or Q + "EnemyDifficulty" or Q + "NewInventoryItemSource")
        {
            foreach (var fh in td.GetFields())
            {
                var f = r.GetFieldDefinition(fh);
                var dv = f.GetDefaultValue();
                if (!dv.IsNil)
                {
                    var c = r.GetConstant(dv);
                    if (c.TypeCode == ConstantTypeCode.Int32)
                        enumConstants[(tn, r.GetString(f.Name))] = r.GetBlobReader(c.Value).ReadInt32();
                }
            }
        }

        foreach (var candidate in checkedFieldsByType[tn])
        {
            foreach (var fh in td.GetFields())
            {
                var f = r.GetFieldDefinition(fh);
                if (r.GetString(f.Name) == candidate.Field)
                    layouts.Add((tn, candidate.Field, f.DecodeSignature(provider, null), f.GetOffset()));
            }
        }
    }
}

int failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "PASS: " : "FAIL: ") + what);
    if (!ok) failures++;
}

// 1. Verify every Harmony hook in BountiesWillemPolicy.Hooks uniquely matches game metadata.
Check(BountiesWillemPolicy.Hooks.Length == 3, "exactly 3 Harmony hooks declared");
foreach (var h in BountiesWillemPolicy.Hooks)
{
    int matches = methods.Count(m =>
        m.Type == h.Type &&
        m.Method == h.Method &&
        m.Return == h.Return &&
        m.Static == h.Static &&
        m.Args.SequenceEqual(h.Args));
    Check(matches == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} [static={h.Static}] unique");
}

// 2. Verify all native component/struct field layouts & offsets.
foreach (var req in requiredFields)
{
    Check(explicitLayouts.Contains(req.Type), $"explicit layout on {req.Type}");
    Check(layouts.Contains((req.Type, req.Field, req.FieldType, req.Offset)),
        $"field layout {req.Type}.{req.Field} ({req.FieldType}) @0x{req.Offset:X}");
}

// 2b. Verify non-blittable IL2CPP ValueType wrapper for HealthComponent (runtime offset lookup via IL2CPP.il2cpp_field_get_offset).
Check(typeBases.TryGetValue(Q + "HealthComponent", out string hcBase) && hcBase == "Il2CppSystem.ValueType",
    "Il2CppQuantum.HealthComponent is non-blittable Il2CppSystem.ValueType wrapper");
Check(!explicitLayouts.Contains(Q + "HealthComponent"),
    "Il2CppQuantum.HealthComponent has no managed ExplicitLayout (must resolve m_amount/m_maxAmount offsets via IL2CPP)");
Check(fieldPresence.Contains((Q + "HealthComponent", "NativeFieldInfoPtr_m_amount", "System.IntPtr")),
    "Il2CppQuantum.HealthComponent.NativeFieldInfoPtr_m_amount (IntPtr) present");
Check(fieldPresence.Contains((Q + "HealthComponent", "NativeFieldInfoPtr_m_maxAmount", "System.IntPtr")),
    "Il2CppQuantum.HealthComponent.NativeFieldInfoPtr_m_maxAmount (IntPtr) present");
Check(BountiesWillemPolicy.HealthAmountOffset == 0x10 && BountiesWillemPolicy.HealthMaxAmountOffset == 0x40,
    "HealthComponent expected native offsets match verified public 22928553 get_Amount=0x10 / get_MaxAmount=0x40");

// 3. Verify enum values used at runtime.
var expectedEnums = new[]
{
    (Q + "ComfortCategory", "None", 0),
    (Q + "ComfortCategory", "Bedding", 1),
    (Q + "ComfortCategory", "Seating", 2),
    (Q + "ComfortCategory", "Lighting", 3),
    (Q + "ComfortCategory", "Storage", 4),
    (Q + "ComfortCategory", "Decoration", 5),
    (Q + "ComfortCategory", "Table", 6),
    (Q + "ComfortCategory", "Utility", 7),
    (Q + "ComfortCategory", "Nature", 8),
    (Q + "EnemyDifficulty", "Normal", 2),
    (Q + "NewInventoryItemSource", "Loot", 3),
};
foreach (var (t, f, v) in expectedEnums)
    Check(enumConstants.TryGetValue((t, f), out int actual) && actual == v, $"enum {t}.{f} == {v}");

// 4. Verify all critical Quantum/Unity/Addressables APIs exist with exact signatures.
var requiredApis = new[]
{
    (Q + "SpawningAPI", "SpawnEntity", Entity, true, new[] { Frame, Q + "AssetRefNpcData", FPVector3, FP, Entity, Q + "EnemyDifficulty" }),
    (Q + "SpawningAPI", "SnapPositionToGround", FPVector3, true, new[] { Frame, FPVector3 }),
    (Q + "SpawningAPI", "AddDespawnOnCulledComponent", "Void", true, new[] { Frame, Entity }),
    (Q + "StreamingAPI", "FindScopeEntityForChunkContainingEntity", Entity, true, new[] { Frame, Entity }),
    (Q + "IntegrationAPI", "GetRootIntegrationGroup", Entity, true, new[] { Frame }),
    ("Il2CppPhoton.Deterministic.DeterministicFrame", "get_IsVerified", "System.Boolean", false, Array.Empty<string>()),
    (Frame, "GetPlayerHero", Entity, false, new[] { Q + "PlayerRef" }),
    (Q + "PlayerRef", "op_Implicit", Q + "PlayerRef", true, new[] { "System.Int32" }),
    (Q + "InteractionControllerDataRef", "get_IsDefault", "System.Boolean", false, Array.Empty<string>()),
    (Q + "Core.FrameBase", "GetDataBuffer", Q + "ComponentDataBuffer*", false, new[] { "System.Int32" }),
    (Q + "ComponentDataBuffer", "get_Count", "System.Int32", false, Array.Empty<string>()),
    (Q + "ComponentDataBuffer", "GetEntityRefByIndex", Entity, false, new[] { "System.Int32" }),
    (Q + "InventoryAPI", "AddGold", "System.Int32", true, new[] { Frame, Entity, "System.Int32", Q + "NewInventoryItemSource", "System.Boolean" }),
    (Q + "ComfortAPI", "CalculateHouseComfort", Q + "ComfortAPI+ComfortCalculationResult", true, new[] { Frame, Q + "AssetRefHouseData", Q + "ComfortConfigData" }),
    (Q + "ComfortAPI", "GetComfortGrade", Q + "ComfortGradeData", true, new[] { Frame, "System.Int32", Q + "ComfortConfigData" }),
    (Q + "ComfortAPI", "GetNextComfortGrade", Q + "ComfortGradeData", true, new[] { Frame, "System.Int32", Q + "ComfortConfigData" }),
    (Q + "HousingAPI", "IsInPlayerHouse", "System.Boolean", true, new[] { Frame, Entity }),
    (Q + "HouseItemData", "get_ComfortValue", "System.Int32", false, Array.Empty<string>()),
    (Q + "HouseItemData", "get_ComfortCategory", Q + "ComfortCategory", false, Array.Empty<string>()),
    (Q + "HumanoidEnemyAiControllerData", "get_OffHandItem", Q + "AssetRefEnemyWeaponData", false, Array.Empty<string>()),
    (Q + "HumanoidEnemyAiControllerData", "set_OffHandItem", "Void", false, new[] { Q + "AssetRefEnemyWeaponData" }),
    (Q + "HealthComponent", "get_Amount", FP, false, Array.Empty<string>()),
    (Q + "HealthComponent", "get_MaxAmount", FP, false, Array.Empty<string>()),
    (Q + "HealthComponent", "get_m_amount", FP, false, Array.Empty<string>()),
    (Q + "HealthComponent", "get_m_maxAmount", FP, false, Array.Empty<string>()),
    ("Il2CppInterop.Runtime.IL2CPP", "il2cpp_class_get_field_from_name", "System.IntPtr", true, new[] { "System.IntPtr", "System.String" }),
    ("Il2CppInterop.Runtime.IL2CPP", "il2cpp_field_get_offset", "System.UInt32", true, new[] { "System.IntPtr" }),
    (Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", false, Array.Empty<string>()),
    (Q + "ComponentTypeId", "GetComponentIndex", "System.Int32", true, new[] { "System.String" }),
    (Q + "EntityRefExtensions", "Exists", "System.Boolean", true, new[] { Entity, Frame }),
    (Q + "EntityRefExtensions", "ExistsAndNotPendingDestruction", "System.Boolean", true, new[] { Entity, Frame }),
    (Q + "EntityRefExtensions", "Destroy", "Void", true, new[] { Entity, Frame }),
    (Q + "EntityRefExtensions", "GetData", "!!0", true, new[] { Entity, Frame }),
    ("UnityEngine.AddressableAssets.Addressables", "LoadAssetAsync",
        "UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle`1<!!0>", true,
        new[] { "Il2CppSystem.Object" }),
    ("UnityEngine.AddressableAssets.Addressables", "Release", "Void", true,
        new[] { "UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle`1<!!0>" }),
};
foreach (var (t, m, ret, isStatic, pArgs) in requiredApis)
{
    int count = methods.Count(x => x.Type == t && x.Method == m && x.Return == ret && x.Static == isStatic && x.Args.SequenceEqual(pArgs));
    Check(count == 1, $"API {t}.{m}({string.Join(", ", pArgs)}) -> {ret}");
}

// 5. Inspect built NRFWBountiesWillem.dll: assembly identity, no unsafe TryGetPointer / hashing, and 0 unstripping stubs!
Check(File.Exists(pluginDll), "built plugin DLL exists: " + Path.GetFileName(pluginDll));
if (File.Exists(pluginDll))
{
    var interopStubs = new Dictionary<(string Type, string Method, string Return, string Args), bool>();
    var interopBases = new Dictionary<string, string>();
    foreach (string dllPath in Directory.EnumerateFiles(generatedDir, "*.dll"))
    {
        using var ds = File.OpenRead(dllPath);
        using var dpe = new PEReader(ds);
        if (!dpe.HasMetadata) continue;
        var dr = dpe.GetMetadataReader();
        foreach (var th in dr.TypeDefinitions)
        {
            string tn = provider.GetTypeFromDefinition(dr, th, 0);
            var td = dr.GetTypeDefinition(th);
            var bt = td.BaseType;
            if (!bt.IsNil)
            {
                string bn = bt.Kind == HandleKind.TypeDefinition
                    ? provider.GetTypeFromDefinition(dr, (TypeDefinitionHandle)bt, 0)
                    : bt.Kind == HandleKind.TypeReference
                        ? provider.GetTypeFromReference(dr, (TypeReferenceHandle)bt, 0)
                        : null;
                if (bn != null) interopBases[tn] = StripGenericArgs(bn);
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

    // Self-check that the scanner catches a known unstripping stub in vendor/generated.
    Check(interopStubs.TryGetValue(("UnityEngine.Transform", "SetParent", "Void", "UnityEngine.Transform,System.Boolean"), out bool knownStub) && knownStub,
        "IL unstripping-stub scanner self-check detects known stub UnityEngine.Transform.SetParent(Transform, bool)");

    using var ps = File.OpenRead(pluginDll);
    using var ppe = new PEReader(ps);
    var pr = ppe.GetMetadataReader();
    string asmName = pr.GetString(pr.GetAssemblyDefinition().Name);
    Check(asmName == "NRFWBountiesWillem", "compiled AssemblyName == NRFWBountiesWillem");

    int scannedInteropCalls = 0;
    var foundStubs = new List<string>();
    var unresolvedInterop = new List<string>();
    bool worldScan = false, sharedAiWrite = false;
    bool usesTryGetPointer = false;
    bool usesCryptoHash = false;
    bool callsFindScopeEntity = false;
    bool callsRootIntegrationGroup = false;
    bool callsFieldGetOffset = false;

    foreach (var mrh in pr.MemberReferences)
    {
        var mr = pr.GetMemberReference(mrh);
        if (mr.GetKind() != MemberReferenceKind.Method) continue;
        string targetType = ResolveMemberParent(pr, provider, mr.Parent, out string scopeAsm, out bool isGenericParent);
        string methodName = pr.GetString(mr.Name);

        if (methodName == "GetAllEntityRefs") worldScan = true;
        if (targetType == Q + "HumanoidEnemyAiControllerData" && methodName == "set_OffHandItem") sharedAiWrite = true;
        if (methodName == "TryGetPointer") usesTryGetPointer = true;
        if (targetType == Q + "StreamingAPI" && methodName == "FindScopeEntityForChunkContainingEntity") callsFindScopeEntity = true;
        if (targetType == Q + "IntegrationAPI" && methodName == "GetRootIntegrationGroup") callsRootIntegrationGroup = true;
        if (targetType == "Il2CppInterop.Runtime.IL2CPP" && methodName == "il2cpp_field_get_offset") callsFieldGetOffset = true;
        if (targetType != null && targetType.StartsWith("System.Security.Cryptography.", StringComparison.Ordinal))
            usesCryptoHash = true;

        if (targetType == null || scopeAsm == null) continue;
        if (!scopeAsm.StartsWith("UnityEngine", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Unity.", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Il2Cpp", StringComparison.Ordinal))
            continue;

        var sg = mr.DecodeMethodSignature(provider, null);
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

    bool hasGenericQuantumHealthCall = false;
    for (int i = 1; i <= pr.GetTableRowCount(TableIndex.MethodSpec); ++i)
    {
        var ms = pr.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(i));
        var typeArgs = ms.DecodeSignature(provider, null);
        if (typeArgs.Any(a => a.Contains("HealthComponent", StringComparison.Ordinal)))
            hasGenericQuantumHealthCall = true;
    }

    Check(!worldScan && !sharedAiWrite, "no full entity scan or shared AI offhand write in compiled plugin");
    Check(!usesTryGetPointer, "compiled plugin never calls IL2CPP-unsafe Frame.TryGetPointer");
    Check(!hasGenericQuantumHealthCall, "compiled plugin has zero generic MethodSpec calls over HealthComponent");
    Check(callsFindScopeEntity && callsRootIntegrationGroup,
        "compiled plugin resolves SpawnEntity scopeEntity via StreamingAPI + IntegrationAPI fallback");
    Check(callsFieldGetOffset, "compiled plugin resolves HealthComponent field offsets via IL2CPP.il2cpp_field_get_offset");
    Check(!usesCryptoHash, "compiled plugin uses zero local cryptographic hash APIs");
    Check(scannedInteropCalls >= 25, $"IL unstripping-stub scanner checked {scannedInteropCalls} referenced Unity/IL2CPP methods");
    Check(unresolvedInterop.Count == 0, "all referenced Unity/IL2CPP methods resolved in vendor/generated" +
        (unresolvedInterop.Count > 0 ? ": " + string.Join("; ", unresolvedInterop.Take(5)) : ""));
    Check(foundStubs.Count == 0, "compiled plugin calls zero 'Method unstripping failed' stubs" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));
}

if (failures > 0)
{
    Console.WriteLine(failures + " check(s) failed.");
    return 1;
}
Console.WriteLine("All BountiesWillem PE metadata checks passed.");
return 0;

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

static bool? LookupStub(
    Dictionary<(string Type, string Method, string Return, string Args), bool> stubs,
    Dictionary<string, string> bases,
    string startType,
    string method,
    string ret,
    string args,
    bool isGenericParent)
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
        var t = r.GetTypeDefinition(h);
        if (t.IsNested)
        {
            var parent = t.GetDeclaringType();
            if (!parent.IsNil) return GetTypeFromDefinition(r, parent, 0) + "+" + r.GetString(t.Name);
        }
        string ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? r.GetString(t.Name) : ns + "." + r.GetString(t.Name);
    }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k)
    {
        var t = r.GetTypeReference(h);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference)
            return GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + r.GetString(t.Name);
        string ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? r.GetString(t.Name) : ns + "." + r.GetString(t.Name);
    }
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) =>
        r.GetTypeSpecification(h).DecodeSignature(this, c);
}
