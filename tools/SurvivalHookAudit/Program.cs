using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Survival;

// Pure PE metadata audit: never loads an inspected game or plugin assembly.
// Usage: SurvivalHookAudit <vendor/generated dir> <built NRFWSurvival.dll>
if (args.Length < 2)
    throw new ArgumentException("Usage: SurvivalHookAudit <vendor/generated dir> <built NRFWSurvival.dll>");

string generatedDir = args[0];
string pluginPath = args[1];
var provider = new Names();

var methods = new List<(string Assembly, string Type, string Method, string Return, string[] Args, bool IsStatic)>();
var fieldLayouts = new HashSet<(string Assembly, string Type, string Field, string FieldType, int Offset)>();
var properties = new HashSet<(string Assembly, string Type, string Property, bool HasGetter, bool HasSetter)>();

string[] inspectedAssemblies =
{
    SurvivalHookPlan.ForsakenAssembly,
    "UnityEngine.CoreModule",
    "UnityEngine.UI",
    SurvivalHookPlan.QuantumAssembly,
    SurvivalHookPlan.QuantumEngineAssembly,
    SurvivalHookPlan.QuantumDeterministicAssembly,
};

foreach (string asmName in inspectedAssemblies)
{
    string dllPath = Path.Combine(generatedDir, asmName + ".dll");
    if (!File.Exists(dllPath))
        throw new FileNotFoundException("Missing vendor generated assembly for PE audit", dllPath);

    using var stream = File.OpenRead(dllPath);
    using var pe = new PEReader(stream);
    var reader = pe.GetMetadataReader();

    foreach (var th in reader.TypeDefinitions)
    {
        var type = reader.GetTypeDefinition(th);
        string typeName = provider.GetTypeFromDefinition(reader, th, 0);

        foreach (var mh in type.GetMethods())
        {
            var m = reader.GetMethodDefinition(mh);
            var sig = m.DecodeSignature(provider, (object)null);
            bool isStatic = (m.Attributes & MethodAttributes.Static) != 0;
            methods.Add((asmName, typeName, reader.GetString(m.Name), sig.ReturnType, sig.ParameterTypes.ToArray(), isStatic));
        }

        foreach (var fh in type.GetFields())
        {
            var f = reader.GetFieldDefinition(fh);
            if ((f.Attributes & FieldAttributes.Static) != 0) continue;
            int offset = f.GetOffset();
            string fieldType = f.DecodeSignature(provider, (object)null);
            fieldLayouts.Add((asmName, typeName, reader.GetString(f.Name), fieldType, offset));
        }

        foreach (var ph in type.GetProperties())
        {
            var prop = reader.GetPropertyDefinition(ph);
            var accessors = prop.GetAccessors();
            properties.Add((asmName, typeName, reader.GetString(prop.Name), !accessors.Getter.IsNil, !accessors.Setter.IsNil));
        }
    }
}

int CountMethod(string asm, string type, string method, string ret, string[] parms, bool isStatic) =>
    methods.Count(m =>
        m.Assembly == asm &&
        m.Type == type &&
        m.Method == method &&
        m.Return == ret &&
        m.IsStatic == isStatic &&
        m.Args.SequenceEqual(parms));

// 1. Negative regression check: verify broken managed-array signature is rejected.
int brokenCount = CountMethod(
    SurvivalHookPlan.QuantumAssembly,
    "Il2CppQuantum.SystemSetup",
    "CreateSystems",
    "Il2CppQuantum.SystemBase[]",
    new[] { "Il2CppQuantum.RuntimeConfig", "Il2CppQuantum.SimulationConfig" },
    isStatic: true);
if (brokenCount != 0)
    throw new Exception("FAIL: regression fixture unexpectedly matched managed-array SystemBase[] signature.");
Console.WriteLine("PASS: metadata gate rejects broken managed-array SystemSetup.CreateSystems signature.");

// 2. Verify all declared Harmony hook targets exist uniquely.
foreach (var spec in SurvivalHookPlan.Hooks)
{
    int found = CountMethod(spec.Assembly, spec.Type, spec.Method, spec.ReturnType, spec.Parameters, spec.IsStatic);
    if (found != 1)
        throw new Exception($"FAIL: hook target count={found} (expected 1) for {spec.Type}.{spec.Method}({string.Join(", ", spec.Parameters)}) -> {spec.ReturnType}");
    Console.WriteLine($"PASS: hook target {spec.Type}.{spec.Method}({string.Join(", ", spec.Parameters)}) -> {spec.ReturnType}");
}

// 3. Verify native struct field offsets.
foreach (var layout in SurvivalHookPlan.NativeLayouts)
{
    if (!fieldLayouts.Contains((layout.Assembly, layout.Type, layout.Field, layout.FieldType, layout.Offset)))
        throw new Exception($"FAIL: native field layout mismatch for {layout.Type}.{layout.Field} ({layout.FieldType}) @ 0x{layout.Offset:X}");
    Console.WriteLine($"PASS: layout {layout.Type}.{layout.Field} ({layout.FieldType}) @ 0x{layout.Offset:X}");
}

// 4. Verify required game API methods.
foreach (var api in SurvivalHookPlan.RequiredApiMethods)
{
    int found = CountMethod(api.Assembly, api.Type, api.Method, api.ReturnType, api.Parameters, api.IsStatic);
    if (found != 1)
        throw new Exception($"FAIL: required API count={found} (expected 1) for {api.Type}.{api.Method}({string.Join(", ", api.Parameters)}) -> {api.ReturnType}");
    Console.WriteLine($"PASS: API {api.Type}.{api.Method}({string.Join(", ", api.Parameters)}) -> {api.ReturnType}");
}

// 5. Verify all 28 Survival* properties on RuntimeConfigUserData have both getter and setter.
foreach (string propName in SurvivalHookPlan.RequiredRuntimeConfigUserProperties)
{
    if (!properties.Contains((SurvivalHookPlan.QuantumAssembly, "Il2CppQuantum.RuntimeConfigUserData", propName, true, true)))
        throw new Exception($"FAIL: RuntimeConfigUserData missing read/write property {propName}");
}
Console.WriteLine($"PASS: all {SurvivalHookPlan.RequiredRuntimeConfigUserProperties.Length} RuntimeConfigUserData.Survival* properties verified (get+set).");

// 6. Audit the compiled NRFWSurvival.dll PE metadata (no Assembly.Load!).
if (!File.Exists(pluginPath))
    throw new FileNotFoundException("Built plugin DLL not found", pluginPath);

using var pluginStream = File.OpenRead(pluginPath);
using var pluginPe = new PEReader(pluginStream);
var plugin = pluginPe.GetMetadataReader();

string asmSimpleName = plugin.GetString(plugin.GetAssemblyDefinition().Name);
if (asmSimpleName != "NRFWSurvival")
    throw new Exception($"FAIL: compiled AssemblyName is '{asmSimpleName}'; expected 'NRFWSurvival'.");
Console.WriteLine("PASS: compiled AssemblyName is NRFWSurvival.");

// Verify plugin does not invoke generic FrameBase.Has<T> / GetPointer<T> (must use ComponentTypeId non-generic path).
int methodSpecRows = plugin.GetTableRowCount(TableIndex.MethodSpec);
for (int row = 1; row <= methodSpecRows; ++row)
{
    var ms = plugin.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(row));
    if (ms.Method.Kind == HandleKind.MemberReference)
    {
        var mr = plugin.GetMemberReference((MemberReferenceHandle)ms.Method);
        string mname = plugin.GetString(mr.Name);
        if (mname is "Has" or "GetPointer" or "TryGetPointer")
            throw new Exception($"FAIL: compiled plugin uses generic component lookup '{mname}<T>'; must use ComponentTypeId non-generic index.");
    }
}
Console.WriteLine($"PASS: compiled plugin uses non-generic ComponentTypeId component access (checked {methodSpecRows} MethodSpec rows; no generic Has<T>/GetPointer<T>).");

// Verify every Harmony callback in Survival.SurvivalMod matches the exact target signature.
var modTypeHandle = plugin.TypeDefinitions.Single(t => provider.GetTypeFromDefinition(plugin, t, 0) == "Survival.SurvivalMod");
var modType = plugin.GetTypeDefinition(modTypeHandle);

if (modType.GetMethods().Any(h => plugin.GetString(plugin.GetMethodDefinition(h).Name) == "OnGUI"))
    throw new Exception("Survival must not render its persistent HUD through OnGUI.");
void RequireCall(string type, string method)
{
    if (!plugin.MemberReferences.Any(h => {
        var m = plugin.GetMemberReference(h);
        return m.GetKind() == MemberReferenceKind.Method && plugin.GetString(m.Name) == method &&
            ResolveMemberParent(plugin, provider, m.Parent, out _, out _) == type;
    })) throw new Exception($"Missing compiled call {type}.{method}");
}
RequireCall("Il2Cppframeworks.session.Session", "get_Game");
RequireCall("Il2CppMoon.TheLoop.ViewFrame", "GetQtn");
RequireCall("UnityEngine.Object", "Instantiate");
RequireCall("UnityEngine.Object", "Destroy");
RequireCall("UnityEngine.UI.Text", "set_text");
RequireCall("UnityEngine.UI.Graphic", "set_raycastTarget");
foreach (var spec in SurvivalHookPlan.Hooks)
{
    foreach (string callbackName in new[] { spec.Prefix, spec.Postfix }.Where(n => !string.IsNullOrEmpty(n)))
    {
        var cbHandle = modType.GetMethods().Single(m => plugin.GetString(plugin.GetMethodDefinition(m).Name) == callbackName);
        var cb = plugin.GetMethodDefinition(cbHandle);
        if ((cb.Attributes & MethodAttributes.Static) == 0)
            throw new Exception($"FAIL: callback {callbackName} must be static.");

        var sig = cb.DecodeSignature(provider, (object)null);
        foreach (var ph in cb.GetParameters())
        {
            var param = plugin.GetParameter(ph);
            if (param.SequenceNumber == 0) continue;
            string pName = plugin.GetString(param.Name);
            string actualType = sig.ParameterTypes[param.SequenceNumber - 1];
            string expectedType;
            if (pName == "__instance")
            {
                if (spec.IsStatic) throw new Exception($"FAIL: callback {callbackName} declares __instance on static target.");
                expectedType = spec.Type;
            }
            else if (pName == "__result")
            {
                expectedType = spec.ReturnType + (actualType.EndsWith("&", StringComparison.Ordinal) ? "&" : "");
            }
            else if (pName.StartsWith("__", StringComparison.Ordinal) && int.TryParse(pName.Substring(2), out int argIdx))
            {
                if (argIdx < 0 || argIdx >= spec.Parameters.Length)
                    throw new Exception($"FAIL: callback {callbackName} parameter {pName} out of range.");
                expectedType = spec.Parameters[argIdx];
            }
            else
            {
                throw new Exception($"FAIL: unexpected Harmony callback parameter '{pName}' on {callbackName}.");
            }

            if (actualType != expectedType)
                throw new Exception($"FAIL: callback {callbackName} param {pName} is '{actualType}'; expected '{expectedType}'.");
        }

        if (sig.ReturnType != "Void" && !(callbackName == spec.Prefix && sig.ReturnType == "System.Boolean"))
            throw new Exception($"FAIL: callback {callbackName} has invalid return type '{sig.ReturnType}'.");

        Console.WriteLine($"PASS: compiled callback SurvivalMod.{callbackName} matches target signature.");
    }
}

// 6. Full IL unstripping-stub scan across all referenced Unity/IL2CPP methods in NRFWSurvival.dll.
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

    if (!(interopStubs.TryGetValue(("UnityEngine.GUIStyle", "set_wordWrap", "Void", "System.Boolean"), out bool knownWordWrapStub) && knownWordWrapStub))
        throw new Exception("FAIL: IL unstripping-stub self-check failed to detect GUIStyle.set_wordWrap(bool).");
    if (!(interopStubs.TryGetValue(("UnityEngine.Transform", "SetParent", "Void", "UnityEngine.Transform,System.Boolean"), out bool knownSetParentStub) && knownSetParentStub))
        throw new Exception("FAIL: IL unstripping-stub self-check failed to detect Transform.SetParent(Transform, bool).");

    int scannedCalls = 0;
    var foundStubs = new List<string>();
    var unresolvedCalls = new List<string>();
    foreach (var mrh in plugin.MemberReferences)
    {
        var mr = plugin.GetMemberReference(mrh);
        if (mr.GetKind() != MemberReferenceKind.Method) continue;
        string targetType = ResolveMemberParent(plugin, provider, mr.Parent, out string scopeAsm, out bool isGenericParent);
        if (targetType == null || scopeAsm == null) continue;
        if (!scopeAsm.StartsWith("UnityEngine", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Unity.", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Il2Cpp", StringComparison.Ordinal))
            continue;
        string mName = plugin.GetString(mr.Name);
        var sg = mr.DecodeMethodSignature(provider, null);
        string argSig = string.Join(",", sg.ParameterTypes);
        bool? stubState = LookupStub(interopStubs, interopBases, targetType, mName, sg.ReturnType, argSig, isGenericParent);
        if (stubState is null) unresolvedCalls.Add($"{scopeAsm}!{targetType}.{mName}({argSig})->{sg.ReturnType}");
        else
        {
            scannedCalls++;
            if (stubState.Value) foundStubs.Add($"{scopeAsm}!{targetType}.{mName}({argSig})");
        }
    }
    if (unresolvedCalls.Count > 0)
        throw new Exception("FAIL: unresolved Unity/IL2CPP references: " + string.Join("; ", unresolvedCalls.Take(5)));
    if (foundStubs.Count > 0)
        throw new Exception("FAIL: compiled plugin calls 'Method unstripping failed' stubs: " + string.Join("; ", foundStubs));
    Console.WriteLine($"PASS: IL unstripping-stub scan checked {scannedCalls} Unity/IL2CPP calls (0 throwing stubs, self-check passed).");
}

Console.WriteLine($"PASS: SurvivalHookAudit verified {SurvivalHookPlan.Hooks.Length} hooks, {SurvivalHookPlan.NativeLayouts.Length} layouts, {SurvivalHookPlan.RequiredApiMethods.Length} APIs, and {SurvivalHookPlan.RequiredRuntimeConfigUserProperties.Length} RuntimeConfig properties (PE metadata only).");

static string StripGenericArgs(string t) { int lt = t.IndexOf('<'); return lt < 0 ? t : t[..lt]; }
static bool HasUnstrippingFailedStub(PEReader pe, MetadataReader r, MethodDefinition md)
{
    if (md.RelativeVirtualAddress == 0) return false;
    var il = pe.GetMethodBody(md.RelativeVirtualAddress).GetILBytes();
    for (int i = 0; i + 4 < il.Length; i++)
        if (il[i] == 0x72 && il[i + 4] == 0x70)
        {
            int token = BitConverter.ToInt32(il, i + 1);
            try { if (r.GetUserString(MetadataTokens.UserStringHandle(token & 0x00FFFFFF)).Contains("Method unstripping failed", StringComparison.Ordinal)) return true; }
            catch { }
        }
    return false;
}
static string ResolveAssemblyScope(MetadataReader r, EntityHandle scope)
{
    while (!scope.IsNil && scope.Kind == HandleKind.TypeReference)
        scope = r.GetTypeReference((TypeReferenceHandle)scope).ResolutionScope;
    return scope.Kind == HandleKind.AssemblyReference ? r.GetString(r.GetAssemblyReference((AssemblyReferenceHandle)scope).Name) : null;
}
static string ResolveMemberParent(MetadataReader r, Names p, EntityHandle parent, out string scopeAsm, out bool isGenericParent)
{
    scopeAsm = null; isGenericParent = false;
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
            if (p.GetTypeFromReference(r, trh, 0) == baseName)
            { scopeAsm = ResolveAssemblyScope(r, r.GetTypeReference(trh).ResolutionScope); break; }
        return baseName;
    }
    return null;
}
static bool? LookupStub(Dictionary<(string, string, string, string), bool> stubs, Dictionary<string, string> bases,
    string startType, string method, string ret, string args, bool isGenericParent)
{
    string cur = startType;
    for (int d = 0; cur != null && d < 16; d++)
    {
        if (stubs.TryGetValue((cur, method, ret, args), out bool exact)) return exact;
        if (isGenericParent)
        {
            int ac = args.Length == 0 ? 0 : CountTopLevelCommas(args) + 1;
            foreach (var kv in stubs)
                if (kv.Key.Item1 == cur && kv.Key.Item2 == method)
                {
                    int dac = kv.Key.Item4.Length == 0 ? 0 : CountTopLevelCommas(kv.Key.Item4) + 1;
                    if (dac == ac) return kv.Value;
                }
        }
        bases.TryGetValue(cur, out cur);
    }
    return null;
}
static int CountTopLevelCommas(string s)
{
    int depth = 0, commas = 0;
    foreach (char c in s) { if (c == '<') ++depth; else if (c == '>') --depth; else if (c == ',' && depth == 0) ++commas; }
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
