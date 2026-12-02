using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Classes;

// Pure System.Reflection.Metadata PE audit: never loads game or plugin assemblies.
// Usage: ClassesHookAudit <vendor/generated dir> <built NRFWClasses.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: ClassesHookAudit <vendor/generated dir> <built NRFWClasses.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginPath = args[1];

var p = new Names();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var characterClasses = new Dictionary<string, int>(StringComparer.Ordinal);
var statTypes = new Dictionary<string, int>(StringComparer.Ordinal);
var statModTypes = new Dictionary<string, int>(StringComparer.Ordinal);
var fieldLayouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();

string[] inspectedAssemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cppmoon.common",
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
    using var s = File.OpenRead(Path.Combine(generatedDir, asm + ".dll"));
    using var pe = new PEReader(s);
    var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        string tn = p.GetTypeFromDefinition(r, th, 0);
        var td = r.GetTypeDefinition(th);
        foreach (var mh in td.GetMethods())
        {
            var m = r.GetMethodDefinition(mh);
            var sg = m.DecodeSignature(p, null);
            methods.Add((tn, r.GetString(m.Name), sg.ReturnType, sg.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(MethodAttributes.Static)));
        }

        if (tn is "Il2CppQuantum.CharacterClass" or "Il2CppQuantum.StatType" or "Il2CppQuantum.StatModificationType")
        {
            var dict = tn switch
            {
                "Il2CppQuantum.CharacterClass" => characterClasses,
                "Il2CppQuantum.StatType" => statTypes,
                _ => statModTypes,
            };
            foreach (var fh in td.GetFields())
            {
                var f = r.GetFieldDefinition(fh);
                var dv = f.GetDefaultValue();
                if (!dv.IsNil)
                {
                    var c = r.GetConstant(dv);
                    if (c.TypeCode == ConstantTypeCode.Int32)
                        dict[r.GetString(f.Name)] = r.GetBlobReader(c.Value).ReadInt32();
                }
            }
        }

        if (tn is "Il2CppQuantum.EntityRef" or "Il2CppPhoton.Deterministic.FP" or "Il2CppMoon.SerializableGuid" or "Il2CppQuantum.RuntimeCrossReferenceDefinitions+Source" or "Il2CppQuantum.StatsComponent")
        {
            foreach (var fh in td.GetFields())
            {
                var f = r.GetFieldDefinition(fh);
                fieldLayouts.Add((tn, r.GetString(f.Name), f.DecodeSignature(p, null), f.GetOffset()));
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

// 1. Verify all 4 Harmony hooks exist uniquely in vendor/generated.
Check(ClassesPolicy.Hooks.Length == 4, "4 Harmony hooks declared in ClassesPolicy.Hooks");
foreach (var h in ClassesPolicy.Hooks)
{
    int matches = methods.Count(m => m.Type == h.Type && m.Method == h.Method &&
        m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(matches == 1, $"hook target {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique");
}

// 2. Verify all 20 curated classes align 1:1 with Il2CppQuantum.CharacterClass enum values.
Check(characterClasses.Count == 42, $"Il2CppQuantum.CharacterClass has 42 entries (None + 41 classes, found {characterClasses.Count})");
foreach (var cls in ClassesCatalog.All)
{
    Check(characterClasses.TryGetValue(cls.EnumName, out int realVal) && realVal == cls.EnumId,
        $"class {cls.EnumName} = {cls.EnumId} matches official Il2CppQuantum.CharacterClass");
}

// 3. Verify every StatType & StatModificationType used by catalog/clamps exists in game enums.
var statTypeValues = new HashSet<int>(statTypes.Values);
var statModValues = new HashSet<int>(statModTypes.Values);
foreach (var kv in ClassesPolicy.StatClamps)
{
    Check(statTypeValues.Contains(kv.Key) && statModValues.Contains(kv.Value.DefaultModType),
        $"clamped stat {kv.Key} (modType={kv.Value.DefaultModType}) exists in Il2CppQuantum enums");
}

// 4. Verify key native API signatures & struct layouts used by NRFWClasses.
const string Q = "Il2CppQuantum.";
const string Frame = Q + "Frame";
const string Entity = Q + "EntityRef";
const string FP = "Il2CppPhoton.Deterministic.FP";
foreach (var (type, name, ret, isStatic, argsSig) in new[]
{
    (Q + "StatsSystem", "RequestStatsUpdate", "Void", true, new[] { Frame, Entity }),
    (Q + "StatsComponent", "Add", "Void", false, new[] { Frame, Q + "StatType", Q + "StatModificationType", FP }),
    (Q + "LevelSystem", "GetLevel", "System.Int32", true, new[] { Frame, Entity }),
    (Q + "RuntimeCharacterDataAPI", "TryGetCharacterRef", "System.Boolean", true, new[] { Frame, Entity, Q + "RuntimeCharacterReference&" }),
    (Q + "QuantumGame", "GetLocalPlayers", "Il2CppSystem.Collections.Generic.List`1<Il2CppQuantum.PlayerRef>", false, Array.Empty<string>()),
    (Q + "PlayerRef", "op_Implicit", "System.Int32", true, new[] { Q + "PlayerRef" }),
    ("Il2CppSystem.Collections.Generic.List`1", "get_Item", "!0", false, new[] { "System.Int32" }),
    ("Il2CppSystem.Collections.Generic.List`1", "get_Count", "System.Int32", false, Array.Empty<string>()),
    (Frame, "GetSharedVerifiedData", Q + "SharedVerifiedData", false, Array.Empty<string>()),
    (Q + "SharedVerifiedData", "get_CrossReferences", Q + "RuntimeCrossReferenceDefinitions", false, Array.Empty<string>()),
    (Q + "RuntimeCrossReferenceDefinitions", "get_Characters", "Il2CppMoon.Collections.ValueList`1<Il2CppQuantum.RuntimeCrossReferenceDefinitions+Source>", false, Array.Empty<string>()),
    ("Il2CppMoon.Collections.ValueList`1", "get_Count", "System.Int32", false, Array.Empty<string>()),
    ("Il2CppMoon.Collections.ValueList`1", "get_Item", "!0", false, new[] { "System.Int32" }),
    (Q + "RuntimeCharacterReference", "get_Index", "System.Int32", false, Array.Empty<string>()),
    (Q + "Core.FrameBase", "Exists", "System.Boolean", false, new[] { Entity }),
    (Q + "StatsComponent", "get_SIZE", "System.Int32", true, Array.Empty<string>()),
    ("UnityEngine.Object", "Destroy", "Void", true, new[] { "UnityEngine.Object" }),
    (Q + "SavesAPIReferenceExtensions", "GetName", "System.String", true, new[] { Q + "RuntimeCharacterReference", Frame }),
    (Frame, "get_Game", Q + "MoonQuantumGame", false, Array.Empty<string>()),
    (Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", false, Array.Empty<string>()),
    (Frame, "get_IsAuthoritativeVerified", "System.Boolean", false, Array.Empty<string>()),
    (Frame, "get_PlayerCount", "System.Int32", false, Array.Empty<string>()),
    (Frame, "GetPlayerHero", Entity, false, new[] { Q + "PlayerRef" }),
    ("Il2CppPhoton.Deterministic.DeterministicFrame", "get_IsVerified", "System.Boolean", false, Array.Empty<string>()),
    (FP, "FromRaw", FP, true, new[] { "System.Int64" }),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_Active", "Il2CppMoon.TheLoop.ViewFrame", true, Array.Empty<string>()),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_IsDisposed", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.CharacterClassScreenMain", "get_m_lastSelectedClass", Q + "CharacterClass", false, Array.Empty<string>()),
})
{
    int matches = methods.Count(m => m.Type == type && m.Method == name && m.Return == ret &&
        m.Static == isStatic && m.Args.SequenceEqual(argsSig));
    Check(matches == 1, $"native API {type}.{name}({string.Join(", ", argsSig)}) -> {ret}");
}

Check(fieldLayouts.Contains((Q + "RuntimeCrossReferenceDefinitions+Source", "LocalSaveId", "Il2CppMoon.SerializableGuid", 8)), "runtime character source.LocalSaveId @8");
Check(fieldLayouts.Contains(("Il2CppMoon.SerializableGuid", "m_data1", "System.UInt64", 0)) && fieldLayouts.Contains(("Il2CppMoon.SerializableGuid", "m_data2", "System.UInt64", 8)), "128-bit save GUID layout");
Check(fieldLayouts.Contains((Q + "StatsComponent", "_Stats_", Q + "StatsComponent+__Stats__e__FixedBuffer", 8)), "inline stats buffer @8");
Check(fieldLayouts.Contains((Entity, "Raw", "System.UInt64", 0)), "EntityRef.Raw @0x0 verified");
Check(fieldLayouts.Contains((FP, "RawValue", "System.Int64", 0)), "FP.RawValue @0x0 verified");

// 5. Inspect compiled NRFWClasses.dll metadata & IL references.
using (var ps = File.OpenRead(pluginPath))
using (var ppe = new PEReader(ps))
{
    var pr = ppe.GetMetadataReader();
    var refMethodNames = new HashSet<string>(StringComparer.Ordinal);
    var refTypes = new HashSet<string>(StringComparer.Ordinal);
    foreach (var trh in pr.TypeReferences)
        refTypes.Add(p.GetTypeFromReference(pr, trh, 0));
    foreach (var mrh in pr.MemberReferences)
    {
        var mr = pr.GetMemberReference(mrh);
        refMethodNames.Add(pr.GetString(mr.Name));
    }

    var userStrings = new List<string>();
    var us = MetadataTokens.UserStringHandle(1);
    while (!us.IsNil)
    {
        userStrings.Add(pr.GetUserString(us));
        us = pr.GetNextHandle(us);
    }

    Check(!refMethodNames.Contains("GetName") && !refMethodNames.Contains("get_IsAuthoritativeVerified"), "no display-name binding or authority-as-offline fallback");
    // Hook names referenced in plugin
    foreach (var h in ClassesPolicy.Hooks)
        Check(userStrings.Contains(h.Method), $"compiled plugin patches '{h.Method}' by name");

    // Verify Harmony callback signatures in compiled Classes.ClassesMod
    var modType = pr.TypeDefinitions.Single(h => p.GetTypeFromDefinition(pr, h, 0) == "Classes.ClassesMod");
    foreach (var (cbName, cbRet, cbArgs) in new[]
    {
        ("AfterCreateSystems", "Void", new[] { "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>&" }),
        ("AfterEndOfFrame", "Void", new[] { Frame }),
        ("AfterExtractStats", "Void", new[] { Frame, Entity, Q + "AttributeComponent*", Q + "StatsComponent*" }),
        ("AfterClassScreenShow", "Void", new[] { "Il2CppMoon.Forsaken.CharacterClassScreenMain" }),
    })
    {
        int matches = pr.GetTypeDefinition(modType).GetMethods().Count(h =>
        {
            var m = pr.GetMethodDefinition(h);
            if (pr.GetString(m.Name) != cbName || !m.Attributes.HasFlag(MethodAttributes.Static)) return false;
            var sg = m.DecodeSignature(p, null);
            return sg.ReturnType == cbRet && sg.ParameterTypes.SequenceEqual(cbArgs);
        });
        Check(matches == 1 && userStrings.Contains(cbName), $"compiled Harmony callback {cbName} signature matches");
    }

    // Hard prohibition: ZERO references to dead ClassAPI or ClassSystem stubs!
    Check(!refTypes.Contains("Il2CppQuantum.ClassAPI"), "compiled plugin has ZERO references to dead Il2CppQuantum.ClassAPI stubs");
    Check(!refTypes.Contains("Il2CppQuantum.ClassSystem"), "compiled plugin has ZERO references to dead Il2CppQuantum.ClassSystem stubs");
    Check(!refTypes.Contains("Il2CppQuantum.ClassComponent"), "compiled plugin has ZERO references to Il2CppQuantum.ClassComponent");

    // Hard prohibition: ZERO generic Frame.Has<T>/Get<T> or EntityRefExtensions.Has<T>/Get<T> or TryGetPointer!
    Check(!refTypes.Contains("Il2CppQuantum.EntityRefExtensions"), "compiled plugin does not call generic EntityRefExtensions");
    Check(!refMethodNames.Contains("TryGetPointer"), "compiled plugin never calls Frame.TryGetPointer");
    Check(!refMethodNames.Contains("GetPointer"), "compiled plugin does not use generic Frame.GetPointer<T>");

    // Hard prohibition: NO cryptographic/local-file hash APIs (SHA256/SHA1/MD5).
    Check(!refTypes.Any(t => t.Contains("SHA256", StringComparison.OrdinalIgnoreCase) ||
                             t.Contains("SHA1", StringComparison.OrdinalIgnoreCase) ||
                             t.Contains("MD5", StringComparison.OrdinalIgnoreCase)),
        "compiled plugin has ZERO local file hash API references");

    // Verify key required runtime symbols (external MemberReferences + Win32 P/Invoke MethodDefinitions).
    var pinvokeNames = new HashSet<string>(StringComparer.Ordinal);
    foreach (var mh in pr.GetTypeDefinition(modType).GetMethods())
    {
        var md = pr.GetMethodDefinition(mh);
        if (md.Attributes.HasFlag(MethodAttributes.PinvokeImpl))
            pinvokeNames.Add(pr.GetString(md.Name));
    }
    Check(refMethodNames.Contains("RequestStatsUpdate") && refMethodNames.Contains("Add") &&
          refMethodNames.Contains("GetLevel") && refMethodNames.Contains("get_IsOffline") &&
          pinvokeNames.Contains("GetForegroundWindow") && pinvokeNames.Contains("GetWindowThreadProcessId") &&
          pinvokeNames.Contains("GetAsyncKeyState"),
        "compiled plugin references StatsSystem.RequestStatsUpdate, StatsComponent.Add, LevelSystem.GetLevel, IsOffline, and Win32 P/Invoke focus/hotkey");

    // 6. Full IL unstripping-stub scan across all vendor/generated Unity/IL2CPP assemblies.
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
                var sg = md.DecodeSignature(p, null);
                interopStubs[(tn, dr.GetString(md.Name), sg.ReturnType, string.Join(",", sg.ParameterTypes))] =
                    HasUnstrippingFailedStub(dpe, dr, md);
            }
        }
    }

    // Self-check: scanner MUST detect known unstripping stubs!
    Check(interopStubs.TryGetValue(("UnityEngine.GUIStyle", "set_wordWrap", "Void", "System.Boolean"), out bool knownGuiStub) && knownGuiStub,
        "IL unstripping-stub scanner self-check detects known stub UnityEngine.GUIStyle.set_wordWrap(bool)");
    Check(interopStubs.TryGetValue(("UnityEngine.Transform", "SetParent", "Void", "UnityEngine.Transform,System.Boolean"), out bool knownTfStub) && knownTfStub,
        "IL unstripping-stub scanner self-check detects known stub UnityEngine.Transform.SetParent(Transform, bool)");

    int scannedCalls = 0;
    var foundStubs = new List<string>();
    var unresolved = new List<string>();
    foreach (var mrh in pr.MemberReferences)
    {
        var mr = pr.GetMemberReference(mrh);
        if (mr.GetKind() != MemberReferenceKind.Method) continue;
        string targetType = ResolveMemberParent(pr, p, mr.Parent, out string scopeAsm, out bool isGenericParent);
        if (targetType == null || scopeAsm == null) continue;
        if (!scopeAsm.StartsWith("UnityEngine", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Unity.", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Il2Cpp", StringComparison.Ordinal)) continue;
        string methodName = pr.GetString(mr.Name);
        var sg = mr.DecodeMethodSignature(p, null);
        string ret = sg.ReturnType;
        string argSig = string.Join(",", sg.ParameterTypes);
        bool? stubState = LookupStub(interopStubs, interopBases, targetType, methodName, ret, argSig, isGenericParent);
        if (stubState is null)
        {
            unresolved.Add($"{scopeAsm}!{targetType}.{methodName}({argSig}) -> {ret}");
            continue;
        }
        scannedCalls++;
        if (stubState.Value) foundStubs.Add($"{scopeAsm}!{targetType}.{methodName}({argSig})");
    }

    Check(scannedCalls >= 82, $"IL unstripping-stub scanner verified {scannedCalls} referenced Unity/IL2CPP methods");
    Check(unresolved.Count == 0, "all referenced Unity/IL2CPP methods resolved cleanly" +
        (unresolved.Count > 0 ? ": " + string.Join("; ", unresolved.Take(5)) : ""));
    Check(foundStubs.Count == 0, "compiled plugin calls ZERO 'Method unstripping failed' stubs" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));
}

if (failures > 0)
{
    Console.WriteLine(failures + " check(s) failed.");
    return 1;
}
Console.WriteLine("All NRFWClasses PE metadata & unstripping-stub checks passed.");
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
        var t = r.GetTypeDefinition(h);
        var parent = t.GetDeclaringType();
        return parent.IsNil
            ? r.GetString(t.Namespace) + "." + r.GetString(t.Name)
            : GetTypeFromDefinition(r, parent, 0) + "+" + r.GetString(t.Name);
    }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k)
    {
        var t = r.GetTypeReference(h);
        return t.ResolutionScope.Kind == HandleKind.TypeReference
            ? GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + r.GetString(t.Name)
            : r.GetString(t.Namespace) + "." + r.GetString(t.Name);
    }
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) =>
        r.GetTypeSpecification(h).DecodeSignature(this, c);
}
