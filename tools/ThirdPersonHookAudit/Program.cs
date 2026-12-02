using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using ThirdPerson;

// Pure PE metadata audit: never loads an inspected game or plugin assembly.
// Usage: ThirdPersonHookAudit <vendor/generated dir> <built NRFWThirdPerson.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: ThirdPersonHookAudit <vendor/generated dir> <built NRFWThirdPerson.dll>");
    return 2;
}

string referencesDir = args[0];
string pluginPath = args[1];
var provider = new SignatureNameProvider();

var methods = new List<(string Assembly, string Type, string Method, string Return, string[] Args, bool IsStatic)>();
var cameraModeEnumValues = new Dictionary<string, int>(StringComparer.Ordinal);

bool entityLayout = false;
foreach (string assembly in ThirdPersonHookPlan.Dependencies.Select(d => d.Assembly).Append("Il2CppQuantum.Engine").Distinct())
{
    string dllPath = Path.Combine(referencesDir, assembly + ".dll");
    using var stream = File.OpenRead(dllPath);
    using var pe = new PEReader(stream);
    var reader = pe.GetMetadataReader();

    foreach (var th in reader.TypeDefinitions)
    {
        var type = reader.GetTypeDefinition(th);
        string typeName = provider.GetTypeFromDefinition(reader, th, 0);

        if (typeName == "Il2CppQuantum.EntityRef")
            entityLayout |= type.GetFields().Select(reader.GetFieldDefinition).Any(f => reader.GetString(f.Name) == "Raw" && f.DecodeSignature(provider, null) == "System.UInt64" && f.GetOffset() == 0);

        if (typeName == "Il2CppMoon.Forsaken.PlayerCameraMode")
        {
            foreach (var fh in type.GetFields())
            {
                var field = reader.GetFieldDefinition(fh);
                var defaultValue = field.GetDefaultValue();
                if (!defaultValue.IsNil)
                {
                    var constant = reader.GetConstant(defaultValue);
                    if (constant.TypeCode == ConstantTypeCode.Int32)
                    {
                        cameraModeEnumValues[reader.GetString(field.Name)] = reader.GetBlobReader(constant.Value).ReadInt32();
                    }
                }
            }
        }

        foreach (var mh in type.GetMethods())
        {
            var method = reader.GetMethodDefinition(mh);
            var sig = method.DecodeSignature(provider, (object)null);
            methods.Add((
                assembly,
                typeName,
                reader.GetString(method.Name),
                sig.ReturnType,
                sig.ParameterTypes.ToArray(),
                method.Attributes.HasFlag(MethodAttributes.Static)));
        }
    }
}

int checks = 0;
int failures = 0;

void Check(bool ok, string message)
{
    checks++;
    Console.WriteLine((ok ? "PASS: " : "FAIL: ") + message);
    if (!ok) failures++;
}

int CountMethod(string assembly, string type, string method, string returnType, string[] parameters, bool isStatic) =>
    methods.Count(m =>
        m.Assembly == assembly &&
        m.Type == type &&
        m.Method == method &&
        m.Return == returnType &&
        m.IsStatic == isStatic &&
        m.Args.SequenceEqual(parameters));

Check(entityLayout, "EntityRef.Raw UInt64 @0");

// 1. Negative regression checks: ensure broken signatures are rejected.
Check(
    CountMethod("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerCamera", "SetCameraMode", "Void", new[] { "System.Int32" }, false) == 0,
    "negative gate rejects wrong Int32 parameter on PlayerCamera.SetCameraMode");
Check(
    CountMethod("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.ThirdPersonCameraFeatureToggle", "get_IsEnabled", "System.Boolean", new[] { "System.Boolean" }, true) == 0,
    "negative gate rejects wrong parameter list on ThirdPersonCameraFeatureToggle.get_IsEnabled");
Check(
    CountMethod("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerCamera", "CalculateDesiredThirdPersonTransform", "Void", new[] { "UnityEngine.Vector3", "UnityEngine.Vector3", "System.Single" }, false) == 0,
    "negative gate rejects non-byref Vector3 signature on CalculateDesiredThirdPersonTransform");

// 2. Enum value verification for PlayerCameraMode
foreach (var (name, expected) in new[] { ("Default", 0), ("Gameplay", 1), ("Debug", 3), ("ThirdPerson", 4) })
{
    Check(
        cameraModeEnumValues.TryGetValue(name, out int actual) && actual == expected,
        $"enum PlayerCameraMode.{name} == {expected}");
}

// 3. Verify every Harmony hook target uniquely matches metadata.
foreach (var spec in ThirdPersonHookPlan.Hooks)
{
    int count = CountMethod(spec.Assembly, spec.Type, spec.Method, spec.ReturnType, spec.Parameters, spec.IsStatic);
    Check(
        count == 1,
        $"hook target {spec.Type}.{spec.Method}({string.Join(", ", spec.Parameters)}) -> {spec.ReturnType} [static={spec.IsStatic}] unique (count={count})");
}

// 4. Verify every runtime native dependency uniquely matches metadata.
foreach (var dep in ThirdPersonHookPlan.Dependencies)
{
    int count = CountMethod(dep.Assembly, dep.Type, dep.Method, dep.ReturnType, dep.Parameters, dep.IsStatic);
    Check(
        count == 1,
        $"dependency {dep.Type}.{dep.Method}({string.Join(", ", dep.Parameters)}) -> {dep.ReturnType} [static={dep.IsStatic}] unique (count={count})");
}

// 5. Audit the built NRFWThirdPerson.dll PE metadata without loading it.
using (var pluginStream = File.OpenRead(pluginPath))
using (var pluginPe = new PEReader(pluginStream))
{
    var plugin = pluginPe.GetMetadataReader();
    var asmDef = plugin.GetAssemblyDefinition();
    string asmName = plugin.GetString(asmDef.Name);
    Check(asmName == "NRFWThirdPerson", "built AssemblyName == NRFWThirdPerson (actual=" + asmName + ")");

    bool referencesInputLegacy = false;
    bool referencesCrypto = false;
    foreach (var refHandle in plugin.AssemblyReferences)
    {
        string refName = plugin.GetString(plugin.GetAssemblyReference(refHandle).Name);
        if (refName.Contains("InputLegacyModule", StringComparison.OrdinalIgnoreCase)) referencesInputLegacy = true;
        if (refName.Contains("Cryptography", StringComparison.OrdinalIgnoreCase)) referencesCrypto = true;
    }
    Check(!referencesInputLegacy, "built plugin has zero UnityEngine.InputLegacyModule dependency");
    Check(!referencesCrypto, "built plugin has zero Cryptography/hashing dependency");

    TypeDefinitionHandle modTypeHandle = default;
    foreach (var th in plugin.TypeDefinitions)
    {
        if (provider.GetTypeFromDefinition(plugin, th, 0) == "ThirdPerson.ThirdPersonMod")
        {
            modTypeHandle = th;
            break;
        }
    }
    Check(!modTypeHandle.IsNil, "built plugin defines ThirdPerson.ThirdPersonMod");

    if (!modTypeHandle.IsNil)
    {
        var modType = plugin.GetTypeDefinition(modTypeHandle);
        foreach (var spec in ThirdPersonHookPlan.Hooks)
        {
            foreach (var (callbackName, isPrefix) in new[] { (spec.Prefix, true), (spec.Postfix, false) })
            {
                if (string.IsNullOrEmpty(callbackName)) continue;

                var matchingMethods = modType.GetMethods()
                    .Select(mh => plugin.GetMethodDefinition(mh))
                    .Where(m => plugin.GetString(m.Name) == callbackName)
                    .ToList();
                Check(matchingMethods.Count == 1, $"callback ThirdPersonMod.{callbackName} exists uniquely");
                if (matchingMethods.Count != 1) continue;

                var cb = matchingMethods[0];
                Check(cb.Attributes.HasFlag(MethodAttributes.Static), $"callback {callbackName} is static");

                var sig = cb.DecodeSignature(provider, (object)null);
                bool validReturn = sig.ReturnType == "Void" || (isPrefix && sig.ReturnType == "System.Boolean");
                Check(validReturn, $"callback {callbackName} return type valid ({sig.ReturnType})");

                foreach (var ph in cb.GetParameters())
                {
                    var param = plugin.GetParameter(ph);
                    if (param.SequenceNumber == 0) continue;

                    string paramName = plugin.GetString(param.Name);
                    string actualType = sig.ParameterTypes[param.SequenceNumber - 1];
                    string expectedType;

                    if (paramName == "__instance")
                    {
                        expectedType = spec.IsStatic ? "<invalid-static-instance>" : spec.Type;
                    }
                    else if (paramName == "__result")
                    {
                        expectedType = spec.ReturnType + (actualType.EndsWith("&", StringComparison.Ordinal) ? "&" : "");
                    }
                    else if (paramName == "__state")
                    {
                        string baseState = string.IsNullOrEmpty(spec.StateType) ? "System.Object" : spec.StateType;
                        expectedType = baseState + (isPrefix ? "&" : "");
                    }
                    else if (paramName.StartsWith("__", StringComparison.Ordinal) &&
                             int.TryParse(paramName.Substring(2), out int paramIdx) &&
                             paramIdx >= 0 && paramIdx < spec.Parameters.Length)
                    {
                        expectedType = spec.Parameters[paramIdx];
                    }
                    else
                    {
                        expectedType = "<unexpected-param:" + paramName + ">";
                    }

                    Check(
                        actualType == expectedType,
                        $"callback {callbackName} param {paramName}: actual={actualType}, expected={expectedType}");
                }
            }
        }
    }

    // 6. Full IL-body unstripping-stub scan + banned-generic check across all vendor/generated DLLs.
    var interopStubs = new Dictionary<(string Type, string Method, string Return, string Args), bool>();
    var interopBases = new Dictionary<string, string>();
    foreach (string dllPath in Directory.EnumerateFiles(referencesDir, "*.dll"))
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

    int scannedInterop = 0;
    var foundStubs = new List<string>();
    var unresolvedInterop = new List<string>();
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
        if (stubState is null) unresolvedInterop.Add($"{scopeAsm}!{targetType}.{mName}({argSig})->{sg.ReturnType}");
        else
        {
            scannedInterop++;
            if (stubState.Value) foundStubs.Add($"{scopeAsm}!{targetType}.{mName}({argSig})");
        }
    }

    Check(scannedInterop >= 30, $"IL unstripping-stub scan checked {scannedInterop} Unity/IL2CPP methods");
    Check(unresolvedInterop.Count == 0, "all referenced Unity/IL2CPP methods resolved" +
        (unresolvedInterop.Count > 0 ? ": " + string.Join("; ", unresolvedInterop.Take(5)) : ""));
    Check(foundStubs.Count == 0, "zero 'Method unstripping failed' stubs called" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));
}

Console.WriteLine($"SUMMARY: {checks} checks, {failures} failures (PE metadata only; no game or plugin assemblies loaded).");
return failures == 0 ? 0 : 1;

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
static string ResolveMemberParent(MetadataReader r, SignatureNameProvider p, EntityHandle parent, out string scopeAsm, out bool isGenericParent)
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

sealed class SignatureNameProvider : ISignatureTypeProvider<string, object>
{
    public string GetArrayType(string elementType, ArrayShape shape) =>
        elementType + "[" + new string(',', shape.Rank - 1) + "]";

    public string GetByReferenceType(string elementType) => elementType + "&";
    public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) =>
        genericType + "<" + string.Join(",", typeArguments) + ">";
    public string GetGenericMethodParameter(object genericContext, int index) => "!!" + index;
    public string GetGenericTypeParameter(object genericContext, int index) => "!" + index;
    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
    public string GetPinnedType(string elementType) => elementType;
    public string GetPointerType(string elementType) => elementType + "*";
    public string GetPrimitiveType(PrimitiveTypeCode typeCode) =>
        typeCode == PrimitiveTypeCode.Void ? "Void" : "System." + typeCode;
    public string GetSZArrayType(string elementType) => elementType + "[]";

    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        var type = reader.GetTypeDefinition(handle);
        var parent = type.GetDeclaringType();
        if (!parent.IsNil)
            return GetTypeFromDefinition(reader, parent, 0) + "+" + reader.GetString(type.Name);
        string ns = reader.GetString(type.Namespace);
        return string.IsNullOrEmpty(ns) ? reader.GetString(type.Name) : ns + "." + reader.GetString(type.Name);
    }

    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        var type = reader.GetTypeReference(handle);
        if (type.ResolutionScope.Kind == HandleKind.TypeReference)
            return GetTypeFromReference(reader, (TypeReferenceHandle)type.ResolutionScope, 0) + "+" + reader.GetString(type.Name);
        string ns = reader.GetString(type.Namespace);
        return string.IsNullOrEmpty(ns) ? reader.GetString(type.Name) : ns + "." + reader.GetString(type.Name);
    }

    public string GetTypeFromSpecification(MetadataReader reader, object genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
        reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
}
