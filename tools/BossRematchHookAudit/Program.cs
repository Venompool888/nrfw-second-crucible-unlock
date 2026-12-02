using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

// Pure PE metadata audit: NEVER loads inspected game or plugin assemblies.
// Usage: BossRematchHookAudit <vendor/generated dir> <built NRFWBossRematch.dll>
if (args.Length < 2)
    throw new ArgumentException("Usage: BossRematchHookAudit <vendor/generated dir> <built NRFWBossRematch.dll>");

string generatedDir = args[0];
string pluginDll = args[1];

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
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
    "UnityEngine.IMGUIModule",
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
            if (!dv.IsNil && tn is "Il2CppQuantum.BossBattleState" or "Il2CppQuantum.NpcSpawnerData+SpawnFlags" or "Il2CppQuantum.NpcInstanceSpawningState")
            {
                var blob = r.GetBlobReader(r.GetConstant(dv).Value);
                if (blob.Length == 4)
                    enumValues[(tn, fn)] = blob.ReadInt32();
            }
        }
    }
}

int CountMethod(string asm, string type, string method, string ret, string[] pArgs) =>
    methods.Count(m => m.Assembly == asm && m.Type == type && m.Method == method && m.Return == ret && m.Args.SequenceEqual(pArgs));

// 1. Negative regression check: verify the metadata gate rejects wrong parameter/return types.
if (CountMethod("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.BossBattleDirectorStrategyData",
    "IsBossAlreadyDefeated", "System.Boolean", new[] { "System.Int32" }) != 0)
    throw new Exception("FAIL: metadata gate failed negative regression check.");
Console.WriteLine("PASS: metadata gate rejects mismatched parameter signature.");

// 2. Verify all 8 Harmony hook target signatures uniquely exist.
const string QAsm = "Il2Cppmoon.quantum.forsaken";
const string Q = "Il2CppQuantum.";
var hooks = new[]
{
    (Holder: "BossRematch.BossRematchRuntime", Callback: "BeforeGameDestroy", IsPrefix: true,
        Asm: QAsm, Type: Q + "MoonQuantumGame", Method: "OnDestroy", Ret: "Void", Args: Array.Empty<string>()),
    (Holder: "BossRematch.BossRematchRuntime", Callback: "AfterCreateSystems", IsPrefix: false,
        Asm: QAsm, Type: Q + "SystemSetup", Method: "CreateSystems", Ret: "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>", Args: new[] { Q + "RuntimeConfig", Q + "SimulationConfig" }),
    (Holder: "BossRematch.MoveInjectionRuntime", Callback: "BeforeContentInit", IsPrefix: true,
        Asm: QAsm, Type: Q + "InitializeContentSystem", Method: "OnInit", Ret: "Void",
        Args: new[] { Q + "Frame" }),
    (Holder: "BossRematch.BossRematchRuntime", Callback: "AfterIsBossAlreadyDefeated", IsPrefix: false,
        Asm: QAsm, Type: Q + "BossBattleDirectorStrategyData", Method: "IsBossAlreadyDefeated", Ret: "System.Boolean",
        Args: new[] { Q + "Frame" }),
    (Holder: "BossRematch.BossRematchRuntime", Callback: "AfterIsBossBlockedByConditions", IsPrefix: false,
        Asm: QAsm, Type: Q + "BossBattleDirectorStrategyData", Method: "IsBossBlockedByConditions", Ret: "System.Boolean",
        Args: new[] { Q + "Frame" }),
    (Holder: "BossRematch.BossRematchRuntime", Callback: "AfterDoesMeetSpawnConditions", IsPrefix: false,
        Asm: QAsm, Type: Q + "NpcSpawnerData", Method: "DoesMeetSpawnConditions", Ret: "System.Boolean",
        Args: new[] { Q + "Frame", Q + "NpcInstanceData", Q + "NpcSpawnerData+SpawnFlags" }),
    (Holder: "BossRematch.BossRematchRuntime", Callback: "AfterBossBattleDirectorUpdate", IsPrefix: false,
        Asm: QAsm, Type: Q + "BossBattleDirector", Method: "Update", Ret: "Void",
        Args: new[] { Q + "Frame" }),
    (Holder: "BossRematch.BossRematchRuntime", Callback: "AfterBossSpawnerUpdate", IsPrefix: false,
        Asm: QAsm, Type: Q + "BossEnemySpawnerOverride", Method: "OnUpdateEntityInstance", Ret: "Void",
        Args: new[] { Q + "Frame", "Il2CppPhoton.Deterministic.FP", Q + "EntityRef" }),
};

if (hooks.Length != 8) throw new Exception("FAIL: incomplete runtime hook registry");
foreach (var h in hooks)
{
    int matches = CountMethod(h.Asm, h.Type, h.Method, h.Ret, h.Args);
    if (matches != 1)
        throw new Exception($"FAIL: hook target did not uniquely match ({matches}): {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Ret}");
    Console.WriteLine($"PASS: hook target {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Ret}");
}

// 3. Verify critical native API methods, base types, enum constants, and explicit struct layouts.
var requiredApis = new[]
{
    ("UnityEngine.IMGUIModule", "UnityEngine.GUIUtility", "get_keyboardControl", "System.Int32", Array.Empty<string>()),
    ("Il2CppQuantum.Deterministic", "Il2CppPhoton.Deterministic.DeterministicFrame", "get_Number", "System.Int32", Array.Empty<string>()),
    (QAsm, Q + "Frame", "GetPlayerHero", Q + "EntityRef", new[] { Q + "PlayerRef" }),
    ("Il2CppQuantum.Deterministic", Q + "PlayerRef", "op_Implicit", Q + "PlayerRef", new[] { "System.Int32" }),
    (QAsm, Q + "BossBattleDirector", "GetBattleState", Q + "BossBattleState", new[] { Q + "Frame" }),
    (QAsm, Q + "BossBattleDirector", "SetState", "Void", new[] { Q + "Frame", Q + "BossBattleState", Q + "EntityRef" }),
    (QAsm, Q + "BossBattleDirector", "DestroyAllAssociatedEnemiesForRespawn", "Void", new[] { Q + "Frame" }),
    (QAsm, Q + "BossBattleDirector", "ResetDestructiblesInArena", "Void", new[] { Q + "Frame" }),
    (QAsm, Q + "NpcSpawnerData", "DespawnAllEntitiesForSpawner", "Void", new[] { Q + "Frame", Q + "EntityRef" }),
    (QAsm, Q + "NpcSpawnerData", "Respawn", "Void", new[] { Q + "Frame", Q + "EntityRef" }),
    (QAsm, Q + "NpcSpawnerData", "TrySpawnEntityForSpawner", "System.Boolean", new[] { Q + "Frame", Q + "EntityRef", Q + "NpcSpawnerData+SpawnFlags" }),
    (QAsm, Q + "AiControllerData", "get_ActionList", Q + "AiControl.ActionListContainer", Array.Empty<string>()),
    (QAsm, Q + "EnemyWeaponData", "get_ActionList", Q + "AiControl.ActionListContainer", Array.Empty<string>()),
    ("Il2CppQuantum.Engine", Q + "IAssetSerializerExtensions", "AssetToByteArray", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray`1<System.Byte>", new[] { Q + "IAssetSerializer", Q + "AssetObject" }),
    ("Il2CppQuantum.Engine", Q + "IAssetSerializerExtensions", "AssetsFromByteArray", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.AssetObject>", new[] { Q + "IAssetSerializer", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray`1<System.Byte>" }),
};

int preflightChecks = 0;
ActionPreflightContracts.Require(false, (type, name, ret, parameters) =>
{
    if (methods.Count(m => !m.Static && m.Type == type && m.Method == name && m.Return == ret && m.Args.SequenceEqual(parameters)) != 1)
        throw new Exception($"FAIL: preflight call {type}.{name} -> {ret}");
    preflightChecks++;
}, (type, name, ft, offset) =>
{
    if (!fieldLayouts.Contains((type, name, ft, offset))) throw new Exception($"FAIL: preflight field {type}.{name}");
    preflightChecks++;
});
if (preflightChecks != 35) throw new Exception("FAIL: incomplete move preflight contract registry");
Console.WriteLine($"PASS: {preflightChecks} move preflight calls and fields verified.");

foreach (var api in requiredApis)
{
    int c = CountMethod(api.Item1, api.Item2, api.Item3, api.Item4, api.Item5);
    if (c != 1)
        throw new Exception($"FAIL: required API missing ({c}): {api.Item2}.{api.Item3}");
}
Console.WriteLine($"PASS: all {requiredApis.Length} required native APIs verified.");

if (baseTypes.GetValueOrDefault(Q + "BossEnemySpawnerOverride") != Q + "NpcSpawnerData")
    throw new Exception("FAIL: BossEnemySpawnerOverride no longer inherits NpcSpawnerData.");
if (!valueTypes.Contains(Q + "AiControl.ActionSelectionGroup") &&
    baseTypes.GetValueOrDefault(Q + "AiControl.ActionSelectionGroup") != "Il2CppSystem.ValueType")
    throw new Exception("FAIL: ActionSelectionGroup is not a ValueType.");

var expectedEnums = new[]
{
    (Q + "BossBattleState", "Unavailable", 0),
    (Q + "BossBattleState", "Inactive", 1),
    (Q + "BossBattleState", "Pending", 2),
    (Q + "BossBattleState", "Reseting", 3),
    (Q + "BossBattleState", "Defeated", 4),
    (Q + "NpcSpawnerData+SpawnFlags", "ForceSpawn", 1),
};
foreach (var e in expectedEnums)
{
    if (!enumValues.TryGetValue((e.Item1, e.Item2), out int actual) || actual != e.Item3)
        throw new Exception($"FAIL: enum mismatch {e.Item1}.{e.Item2}: expected {e.Item3}, got {(enumValues.ContainsKey((e.Item1, e.Item2)) ? actual.ToString() : "missing")}");
}
Console.WriteLine($"PASS: inheritance and {expectedEnums.Length} enum constants verified.");

var expectedOffsets = new[]
{
    (Q + "AiControl.VariableCooldown", "BaseValue", "Il2CppPhoton.Deterministic.FP", 0x0),
    (Q + "AiControl.VariableCooldown", "VariationFrac", "Il2CppPhoton.Deterministic.FP", 0x8),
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

// 4. Inspect compiled NRFWBossRematch.dll callbacks and verify save-safety (no WorldEvent/Quest write calls).
using var pluginStream = File.OpenRead(pluginDll);
using var pluginPe = new PEReader(pluginStream);
var pr = pluginPe.GetMetadataReader();

string[] forbiddenWriteMembers = { "RemoveWorldEventFlags", "SetWorldEventFlags", "AddWorldEventFlags", "CompleteQuest", "ResetState" };
foreach (var mh in pr.MemberReferences)
{
    string memberName = pr.GetString(pr.GetMemberReference(mh).Name);
    if (forbiddenWriteMembers.Contains(memberName))
        throw new Exception($"FAIL: compiled plugin references forbidden persistent-progress mutation API: {memberName}");
}
Console.WriteLine("PASS: compiled plugin has zero persistent WorldEvent/Quest mutation calls (save-safe).");

foreach (var h in hooks)
{
    var holderTh = pr.TypeDefinitions.Single(t => provider.GetTypeFromDefinition(pr, t, 0) == h.Holder);
    var cbHandle = pr.GetTypeDefinition(holderTh).GetMethods()
        .Single(m => pr.GetString(pr.GetMethodDefinition(m).Name) == h.Callback);
    var cbMethod = pr.GetMethodDefinition(cbHandle);
    var cbSig = cbMethod.DecodeSignature(provider, null);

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
                : pname.StartsWith("__") && int.TryParse(pname.Substring(2), out int idx)
                    ? h.Args[idx]
                    : throw new Exception("Unexpected Harmony parameter name: " + pname);
        if (actualType != expectedType)
            throw new Exception($"FAIL: callback {h.Callback} param {pname} has {actualType}; expected {expectedType}");
    }

    if (cbSig.ReturnType != "Void" && !(h.IsPrefix && cbSig.ReturnType == "System.Boolean"))
        throw new Exception($"FAIL: invalid Harmony callback return type on {h.Callback}: {cbSig.ReturnType}");

    Console.WriteLine($"PASS: compiled callback {h.Holder}.{h.Callback} matches target signature.");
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
        // Also check generic-erased signatures for Il2CppReferenceArray / Il2CppStructArray / List
        if (!interopBases.TryGetValue(cur, out cur)) break;
        cur = StripGenericArgs(cur);
    }
    if (!resolved && !ownerType.Contains('<'))
    {
        // Check if any overload with same name on cur exists as a stub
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

Console.WriteLine($"PASS: BossRematchHookAudit complete ({hooks.Length} hooks, {requiredApis.Length} APIs, {expectedOffsets.Length} offsets, {scannedInteropCalls} interop calls, save-safety verified; metadata-only).");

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
