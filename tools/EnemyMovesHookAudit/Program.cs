using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using EnemyMoves;

// Pure PE metadata audit: NEVER loads inspected game or plugin assemblies.
// Usage: EnemyMovesHookAudit <vendor/generated dir> <built NRFWEnemyMoves.dll>
if (args.Length < 2)
    throw new ArgumentException("Usage: EnemyMovesHookAudit <vendor/generated dir> <built NRFWEnemyMoves.dll>");

string generatedDir = args[0];
string pluginDll = args[1];

var provider = new SignatureNames();
var methods = new List<(string Assembly, string Type, string Method, string Return, string[] Args, bool Static)>();
var baseTypes = new Dictionary<string, string>();
var valueTypes = new HashSet<string>();
var explicitLayouts = new HashSet<string>();
var fieldLayouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var conditionTypeValues = new Dictionary<string, int>();

string[] inspectedAssemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
};

const string QAsm = "Il2Cppmoon.quantum.forsaken";
const string Q = "Il2CppQuantum.";
const string QEAsm = "Il2CppQuantum.Engine";
const string QCore = "Il2CppQuantum.Core.";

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
        if ((td.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.ExplicitLayout)
            explicitLayouts.Add(tn);
        if (!td.BaseType.IsNil)
        {
            string bt = td.BaseType.Kind == HandleKind.TypeDefinition
                ? provider.GetTypeFromDefinition(r, (TypeDefinitionHandle)td.BaseType, 0)
                : td.BaseType.Kind == HandleKind.TypeReference
                    ? provider.GetTypeFromReference(r, (TypeReferenceHandle)td.BaseType, 0)
                    : "?";
            baseTypes[tn] = bt;
            if (bt is "System.ValueType" or "Il2CppSystem.ValueType")
                valueTypes.Add(tn);
        }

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

            var dv = f.GetDefaultValue();
            if (!dv.IsNil && tn == Q + "AiControl.ConditionType")
            {
                var blob = r.GetBlobReader(r.GetConstant(dv).Value);
                if (blob.Length == 2)
                    conditionTypeValues[fn] = blob.ReadUInt16();
            }
        }
    }
}

int CountMethod(string asm, string type, string method, string ret, string[] pArgs) =>
    methods.Count(m => m.Assembly == asm && m.Type == type && m.Method == method && m.Return == ret && m.Args.SequenceEqual(pArgs));

// 1. Negative regression check: verify mismatched signature returns 0 matches.
if (CountMethod(QAsm, Q + "InitializeContentSystem", "OnInit", "Void", new[] { "System.Int32" }) != 0)
    throw new Exception("FAIL: metadata gate failed negative regression check.");
Console.WriteLine("PASS: metadata gate rejects mismatched parameter signature.");

// 2. Verify Harmony hook target signature uniquely exists.
var hooks = new[]
{
    (Holder: "EnemyMoves.EnemyMovesRuntime", Callback: "BeforeContentInit", IsPrefix: true,
        Asm: QAsm, Type: Q + "InitializeContentSystem", Method: "OnInit", Ret: "Void",
        Args: new[] { Q + "Frame" }),
};

foreach (var h in hooks)
{
    int matches = CountMethod(h.Asm, h.Type, h.Method, h.Ret, h.Args);
    if (matches != 1)
        throw new Exception($"FAIL: hook target did not uniquely match ({matches}): {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Ret}");
    Console.WriteLine($"PASS: hook target {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Ret}");
}

// 3. Verify critical native APIs uniquely exist.
var requiredApis = new[]
{
    (QAsm, Q + "AiControllerData", "get_ActionList", Q + "AiControl.ActionListContainer", Array.Empty<string>()),
    (QAsm, Q + "EnemyWeaponData", "get_ActionList", Q + "AiControl.ActionListContainer", Array.Empty<string>()),
    (QEAsm, Q + "IAssetSerializerExtensions", "AssetToByteArray", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray`1<System.Byte>", new[] { Q + "IAssetSerializer", Q + "AssetObject" }),
    (QEAsm, Q + "IAssetSerializerExtensions", "AssetsFromByteArray", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.AssetObject>", new[] { Q + "IAssetSerializer", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray`1<System.Byte>" }),
    (QAsm, Q + "Frame", "get_Game", Q + "MoonQuantumGame", Array.Empty<string>()),
    (QAsm, Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", Array.Empty<string>()),
    (QAsm, Q + "Frame", "get_Context", Q + "FrameContextUser", Array.Empty<string>()),
    (QEAsm, QCore + "FrameContext", "get_ResourceManager", Q + "IResourceManager", Array.Empty<string>()),
    (QEAsm, QCore + "FrameContext", "get_AssetSerializer", Q + "IAssetSerializer", Array.Empty<string>()),
    (QEAsm, Q + "IResourceManager", "GetAsset", Q + "AssetObject", new[] { Q + "AssetGuid" }),
};

foreach (var api in requiredApis)
{
    int c = CountMethod(api.Item1, api.Item2, api.Item3, api.Item4, api.Item5);
    if (c != 1)
        throw new Exception($"FAIL: required API missing ({c}): {api.Item2}.{api.Item3}");
}
Console.WriteLine($"PASS: all {requiredApis.Length} required native APIs verified.");

// 4. Verify ActionSelectionGroup value-type & FrameContextUser inheritance.
if (!valueTypes.Contains(Q + "AiControl.ActionSelectionGroup") &&
    baseTypes.GetValueOrDefault(Q + "AiControl.ActionSelectionGroup") != "Il2CppSystem.ValueType")
    throw new Exception("FAIL: ActionSelectionGroup is not a ValueType.");
if (baseTypes.GetValueOrDefault(Q + "FrameContextUser") != QCore + "FrameContext")
    throw new Exception("FAIL: FrameContextUser does not inherit FrameContext.");
Console.WriteLine("PASS: ActionSelectionGroup value-type and FrameContextUser inheritance verified.");

// 5. Verify Il2CppQuantum.AiControl.ConditionType enum UInt16 constants match EnemyMovesPolicy.
if (!conditionTypeValues.TryGetValue("Angle", out int actualAngle) || actualAngle != EnemyMovesPolicy.CondAngle)
    throw new Exception($"FAIL: ConditionType.Angle mismatch: metadata={actualAngle}, policy={EnemyMovesPolicy.CondAngle}");
if (!conditionTypeValues.TryGetValue("Distance", out int actualDistance) || actualDistance != EnemyMovesPolicy.CondDistance)
    throw new Exception($"FAIL: ConditionType.Distance mismatch: metadata={actualDistance}, policy={EnemyMovesPolicy.CondDistance}");
Console.WriteLine($"PASS: ConditionType constants verified (Angle={actualAngle}, Distance={actualDistance}).");

// 6. Verify explicit struct field offsets.
var expectedOffsets = new[]
{
    (Q + "AiControl.VariableCooldown", "BaseValue", "Il2CppPhoton.Deterministic.FP", 0x0),
    (Q + "AiControl.VariableCooldown", "VariationFrac", "Il2CppPhoton.Deterministic.FP", 0x8),
    (Q + "AssetGuid", "Value", "System.Int64", 0x0),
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

// 7. Inspect compiled NRFWEnemyMoves.dll callbacks and verify save-safety (no WorldEvent/Quest write calls).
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

// 8. IL unstripping-stub scanner: verify zero referenced UnityEngine.*/Il2Cpp* methods are unstripping stubs!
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

Console.WriteLine($"PASS: EnemyMovesHookAudit complete ({hooks.Length} hooks, {requiredApis.Length} APIs, ConditionType verified, {expectedOffsets.Length} offsets, {scannedInteropCalls} interop calls, save-safety verified).");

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
