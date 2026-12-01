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

// 2. Verify all 6 declared Harmony hook targets exist uniquely.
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

Console.WriteLine($"PASS: SurvivalHookAudit verified {SurvivalHookPlan.Hooks.Length} hooks, {SurvivalHookPlan.NativeLayouts.Length} layouts, {SurvivalHookPlan.RequiredApiMethods.Length} APIs, and {SurvivalHookPlan.RequiredRuntimeConfigUserProperties.Length} RuntimeConfig properties (PE metadata only).");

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
