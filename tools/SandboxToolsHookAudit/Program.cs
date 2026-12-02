using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using SandboxTools;

// Pure PE metadata audit: never loads any game or plugin assembly.
// Usage: SandboxToolsHookAudit <vendor/generated dir> <built NRFWSandboxTools.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: SandboxToolsHookAudit <vendor/generated dir> <built NRFWSandboxTools.dll>");
    return 2;
}

string referencesDir = args[0];
string pluginPath = args[1];
var provider = new SignatureNameProvider();

var methods = new List<(string Assembly, string Type, string Method, string Return, string[] Args, bool IsStatic)>();
var fieldLayouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var enumValues = new Dictionary<(string Assembly, string Type, string Field), int>();

string[] inspectedAssemblies =
{
    "Il2Cpp__forsaken",
    "Il2Cppmoon.quantum.forsaken",
    "Il2CppQuantum.Deterministic",
    "Il2CppQuantum.Engine",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
    "UnityEngine.IMGUIModule",
};

foreach (string assembly in inspectedAssemblies)
{
    string dllPath = Path.Combine(referencesDir, assembly + ".dll");
    using var stream = File.OpenRead(dllPath);
    using var pe = new PEReader(stream);
    var reader = pe.GetMetadataReader();

    foreach (var th in reader.TypeDefinitions)
    {
        var type = reader.GetTypeDefinition(th);
        string typeName = provider.GetTypeFromDefinition(reader, th, 0);

        foreach (var fh in type.GetFields())
        {
            var field = reader.GetFieldDefinition(fh);
            if (field.GetOffset() >= 0)
                fieldLayouts.Add((typeName, reader.GetString(field.Name), field.DecodeSignature(provider, null), field.GetOffset()));
            var defaultValue = field.GetDefaultValue();
            if (!defaultValue.IsNil)
            {
                var constant = reader.GetConstant(defaultValue);
                var blob = reader.GetBlobReader(constant.Value);
                int? val = constant.TypeCode switch
                {
                    ConstantTypeCode.Int32 => blob.ReadInt32(),
                    ConstantTypeCode.UInt16 => blob.ReadUInt16(),
                    ConstantTypeCode.Int16 => blob.ReadInt16(),
                    ConstantTypeCode.Byte => blob.ReadByte(),
                    _ => null,
                };
                if (val.HasValue)
                {
                    enumValues[(assembly, typeName, reader.GetString(field.Name))] = val.Value;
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

// 1. Negative regression checks: ensure broken signatures are rejected.
Check(
    CountMethod("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.FootageRecordingAPI", "SetDebugUI", "Void", new[] { "Il2CppMoon.Forsaken.FootagePreset" }, true) == 0,
    "negative gate rejects non-byref FootagePreset parameter on FootageRecordingAPI.SetDebugUI");
Check(
    CountMethod("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.CommandProcessingSystem", "DispatchPlayerCommand", "Void", new[] { "Il2CppQuantum.Frame", "System.Int32" }, false) == 0,
    "negative gate rejects truncated parameter list on CommandProcessingSystem.DispatchPlayerCommand");
Check(
    CountMethod("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.SpawningAPI", "SpawnEntity", "Il2CppQuantum.EntityRef", new[] { "Il2CppQuantum.Frame", "Il2CppQuantum.AssetRefNpcData" }, true) == 0,
    "negative gate rejects invalid 2-arg overload on SpawningAPI.SpawnEntity");
Check(
    CountMethod("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerCamera", "SetCameraMode", "Void", new[] { "System.Int32" }, false) == 0,
    "negative gate rejects raw Int32 parameter on PlayerCamera.SetCameraMode");

// 2. Enum value verification
foreach (var exp in SandboxToolsHookPlan.EnumExpectations)
{
    bool ok = enumValues.TryGetValue((exp.Assembly, exp.EnumType, exp.FieldName), out int actual) && actual == exp.ExpectedValue;
    Check(ok, $"enum {exp.EnumType}.{exp.FieldName} == {exp.ExpectedValue}");
}

// 3. Verify every Harmony hook target uniquely matches metadata & never patches ExecuteCheatPlayerCommand folded stub.
foreach (var spec in SandboxToolsHookPlan.Hooks)
{
    Check(spec.Method != "ExecuteCheatPlayerCommand", "hook target avoids 3-byte folded stub ExecuteCheatPlayerCommand (0x009D7000)");
    int count = CountMethod(spec.Assembly, spec.Type, spec.Method, spec.ReturnType, spec.Parameters, spec.IsStatic);
    Check(
        count == 1,
        $"hook target {spec.Type}.{spec.Method}({string.Join(", ", spec.Parameters)}) -> {spec.ReturnType} [static={spec.IsStatic}] unique (count={count})");
}

// 4. Verify every runtime native dependency uniquely matches metadata.
foreach (var dep in SandboxToolsHookPlan.Dependencies)
{
    int count = CountMethod(dep.Assembly, dep.Type, dep.Method, dep.ReturnType, dep.Parameters, dep.IsStatic);
    Check(
        count == 1,
        $"dependency {dep.Type}.{dep.Method}({string.Join(", ", dep.Parameters)}) -> {dep.ReturnType} [static={dep.IsStatic}] unique (count={count})");
}

int startRuntimeChecks = checks;
void RuntimeCall(string asm, string type, string name, string ret, bool stat, params string[] p) =>
    Check(CountMethod(asm, type, name, ret, p, stat) == 1, $"session call {type}.{name}");
const string View = "Il2Cpp__forsaken", Det = "Il2CppQuantum.Deterministic", Eng = "Il2CppQuantum.Engine";
const string Stream = "Il2CppPhoton.Deterministic.BitStream", Interface = "Il2CppPhoton.Deterministic.IBitStream";
const string Bytes = "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<System.Byte>", Serializer = "Il2CppQuantum.FrameSerializer";
const string Mode = "Il2CppPhoton.Deterministic.DeterministicFrameSerializeMode";
RuntimeCall(View, "Il2Cpp.MoonRenderPipeline", "get_currentAsset", "Il2Cpp.MoonRenderPipelineAsset", true);
foreach (var flag in new[] { "UIEnabled", "DebugUIEnabled", "DamageVignetteEnabled", "WatermarkEnabled", "ShowRevision", "ShowServerRegion" })
{
    RuntimeCall(View, "Il2Cpp.MoonRenderPipelineAsset", "get_" + flag, "System.Boolean", false);
    RuntimeCall(View, "Il2Cpp.MoonRenderPipelineAsset", "set_" + flag, "Void", false, "System.Boolean");
}
RuntimeCall("UnityEngine.IMGUIModule", "UnityEngine.GUIUtility", "get_keyboardControl", "System.Int32", true);
RuntimeCall("UnityEngine.CoreModule", "UnityEngine.Time", "get_frameCount", "System.Int32", true);
RuntimeCall(Det, Stream, "get_Data", Bytes, false);
RuntimeCall(Det, Stream, ".ctor", "Void", false, Bytes, "System.Int32", "System.Int32");
foreach (string n in new[]{"Capacity", "Offset"}) RuntimeCall(Det, Stream, "get_" + n, "System.Int32", false);
foreach (string n in new[]{"Reading", "Overflowing", "Done"}) RuntimeCall(Det, Stream, "get_" + n, "System.Boolean", false);
RuntimeCall(Det, Stream, "set_Reading", "Void", false, "System.Boolean");
RuntimeCall(Eng, Serializer, ".ctor", "Void", false, Mode, "Il2CppQuantum.Core.FrameBase", Interface);
RuntimeCall(Eng, Serializer, "get_Stream", Interface, false);
RuntimeCall(Eng, Serializer, "get_Mode", Mode, false);
RuntimeCall(Eng, Serializer, "get_InputMode", "System.Boolean", false);
RuntimeCall(Eng, Serializer, "set_InputMode", "Void", false, "System.Boolean");
RuntimeCall(Det, "Il2CppQuantum.PlayerRef", "op_Implicit", "Il2CppQuantum.PlayerRef", true, "System.Int32");
Check(checks - startRuntimeChecks == 29 && SandboxToolsHookPlan.Hooks.Length == 5, "complete Round 2 native contracts");

int beforePreflight = checks;
ActionPreflightContracts.Require(true, (type, name, ret, parameters) =>
{
    string formatted = System.Text.RegularExpressions.Regex.Replace(ret, @"`\d+<", "<").Replace(",", ", ");
    Check(methods.Count(m => !m.IsStatic && m.Type == type && m.Method == name && m.Return == formatted && m.Args.SequenceEqual(parameters)) == 1,
        $"preflight call {type}.{name} -> {ret}");
}, (type, name, ft, offset) => Check(fieldLayouts.Contains((type, name, ft, offset)), $"preflight field {type}.{name} @ {offset}"));

Check(checks - beforePreflight == 53, "complete spawn preflight contract registry");

// 5. Audit the built NRFWSandboxTools.dll PE metadata without loading it.
using (var pluginStream = File.OpenRead(pluginPath))
using (var pluginPe = new PEReader(pluginStream))
{
    var plugin = pluginPe.GetMetadataReader();
    var asmDef = plugin.GetAssemblyDefinition();
    string asmName = plugin.GetString(asmDef.Name);
    Check(asmName == "NRFWSandboxTools", "built AssemblyName == NRFWSandboxTools (actual=" + asmName + ")");

    bool referencesInputLegacy = false;
    bool referencesCrypto = false;
    bool referencesCrucibleOrNecro = false;
    foreach (var refHandle in plugin.AssemblyReferences)
    {
        string refName = plugin.GetString(plugin.GetAssemblyReference(refHandle).Name);
        if (refName.Contains("InputLegacyModule", StringComparison.OrdinalIgnoreCase)) referencesInputLegacy = true;
        if (refName.Contains("Cryptography", StringComparison.OrdinalIgnoreCase)) referencesCrypto = true;
        if (refName.Contains("CrucibleUnlock", StringComparison.OrdinalIgnoreCase) ||
            refName.Contains("Necromancy", StringComparison.OrdinalIgnoreCase)) referencesCrucibleOrNecro = true;
    }
    Check(!referencesInputLegacy, "built plugin has zero UnityEngine.InputLegacyModule dependency");
    Check(!referencesCrypto, "built plugin has zero Cryptography/hashing dependency");
    Check(!referencesCrucibleOrNecro, "built plugin is standalone (zero CrucibleUnlock/NRFWNecromancy dependency)");

    TypeDefinitionHandle modTypeHandle = default;
    foreach (var th in plugin.TypeDefinitions)
    {
        if (provider.GetTypeFromDefinition(plugin, th, 0) == "SandboxTools.SandboxToolsMod")
        {
            modTypeHandle = th;
            break;
        }
    }
    Check(!modTypeHandle.IsNil, "built plugin defines SandboxTools.SandboxToolsMod");

    if (!modTypeHandle.IsNil)
    {
        var modType = plugin.GetTypeDefinition(modTypeHandle);
        foreach (var spec in SandboxToolsHookPlan.Hooks)
        {
            foreach (var (callbackName, isPrefix) in new[] { (spec.Prefix, true), (spec.Postfix, false) })
            {
                if (string.IsNullOrEmpty(callbackName)) continue;

                var matchingMethods = modType.GetMethods()
                    .Select(mh => plugin.GetMethodDefinition(mh))
                    .Where(m => plugin.GetString(m.Name) == callbackName)
                    .ToList();
                Check(matchingMethods.Count == 1, $"callback SandboxToolsMod.{callbackName} exists uniquely");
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

    // 6. Scan IL bodies of every referenced UnityEngine.*/Unity.*/Il2Cpp* method in vendor/generated
    //    and fail if any resolves to an Il2CppInterop "Method unstripping failed" stub.
    var rawProvider = new RawSignatureNameProvider();
    var interopStubs = new Dictionary<(string Type, string Method, string Return, string Args), bool>();
    var interopBases = new Dictionary<string, string>();
    foreach (string dllPath in Directory.GetFiles(referencesDir, "*.dll"))
    {
        string refAsm = Path.GetFileNameWithoutExtension(dllPath);
        if (!refAsm.StartsWith("UnityEngine", StringComparison.Ordinal) &&
            !refAsm.StartsWith("Unity.", StringComparison.Ordinal) &&
            !refAsm.StartsWith("Il2Cpp", StringComparison.Ordinal)) continue;
        using var ds = File.OpenRead(dllPath);
        using var dpe = new PEReader(ds);
        if (!dpe.HasMetadata) continue;
        var dr = dpe.GetMetadataReader();
        foreach (var th in dr.TypeDefinitions)
        {
            string tn = rawProvider.GetTypeFromDefinition(dr, th, 0);
            var td = dr.GetTypeDefinition(th);
            var bt = td.BaseType;
            if (!bt.IsNil)
            {
                string bn = bt.Kind == HandleKind.TypeDefinition ? rawProvider.GetTypeFromDefinition(dr, (TypeDefinitionHandle)bt, 0)
                    : bt.Kind == HandleKind.TypeReference ? rawProvider.GetTypeFromReference(dr, (TypeReferenceHandle)bt, 0) : null;
                if (bn != null) interopBases[tn] = StripGenericArgs(bn);
            }
            foreach (var mh in td.GetMethods())
            {
                var md = dr.GetMethodDefinition(mh);
                var sg = md.DecodeSignature(rawProvider, (object)null);
                bool isStub = HasUnstrippingFailedStub(dpe, dr, md);
                interopStubs[(tn, dr.GetString(md.Name), sg.ReturnType, string.Join(",", sg.ParameterTypes))] = isStub;
            }
        }
    }

    Check(
        interopStubs.TryGetValue(("UnityEngine.Transform", "SetParent", "Void", "UnityEngine.Transform,System.Boolean"), out bool knownStub) && knownStub,
        "IL unstripping-stub scanner self-check detects known stub UnityEngine.Transform.SetParent(Transform, bool)");

    int scannedInteropCalls = 0;
    var foundStubs = new List<string>();
    var unresolvedInterop = new List<string>();
    foreach (var mrh in plugin.MemberReferences)
    {
        var mr = plugin.GetMemberReference(mrh);
        if (mr.GetKind() != MemberReferenceKind.Method) continue;
        string targetType = ResolveMemberParent(plugin, rawProvider, mr.Parent, out string scopeAsm, out bool isGenericParent);
        if (targetType == null || scopeAsm == null) continue;
        if (!scopeAsm.StartsWith("UnityEngine", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Unity.", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Il2Cpp", StringComparison.Ordinal)) continue;
        string methodName = plugin.GetString(mr.Name);
        var sg = mr.DecodeMethodSignature(rawProvider, (object)null);
        string ret = sg.ReturnType;
        string argSig = string.Join(",", sg.ParameterTypes);
        bool? stubState = LookupStub(interopStubs, interopBases, targetType, methodName, ret, argSig, isGenericParent);
        if (stubState is null)
        {
            unresolvedInterop.Add($"{scopeAsm}!{targetType}.{methodName}({argSig}) -> {ret}");
            continue;
        }
        scannedInteropCalls++;
        if (stubState.Value) foundStubs.Add($"{scopeAsm}!{targetType}.{methodName}({argSig})");
    }

    Check(scannedInteropCalls > 40, $"IL unstripping-stub scanner checked {scannedInteropCalls} referenced Unity/IL2CPP methods");
    Check(unresolvedInterop.Count == 0, "all referenced Unity/IL2CPP methods resolved in vendor/generated" +
        (unresolvedInterop.Count > 0 ? ": " + string.Join("; ", unresolvedInterop.Take(5)) : ""));
    Check(foundStubs.Count == 0, "compiled plugin calls zero 'Method unstripping failed' stubs" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));
}

Console.WriteLine($"SUMMARY: {checks} checks, {failures} failures (PE metadata only; no game or plugin assemblies loaded).");
return failures == 0 ? 0 : 1;

static string StripGenericArgs(string typeName)
{
    int lt = typeName.IndexOf('<');
    return lt < 0 ? typeName : typeName.Substring(0, lt);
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
                if (r.GetUserString(System.Reflection.Metadata.Ecma335.MetadataTokens.UserStringHandle(token & 0x00FFFFFF))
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

static string ResolveMemberParent(MetadataReader r, RawSignatureNameProvider p, EntityHandle parent, out string scopeAsm, out bool isGenericParent)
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
        if (c == '<') depth++;
        else if (c == '>') depth--;
        else if (c == ',' && depth == 0) commas++;
    }
    return commas;
}

sealed class RawSignatureNameProvider : ISignatureTypeProvider<string, object>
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

sealed class SignatureNameProvider : ISignatureTypeProvider<string, object>
{
    public string GetArrayType(string elementType, ArrayShape shape) =>
        elementType + "[" + new string(',', shape.Rank - 1) + "]";

    public string GetByReferenceType(string elementType) => elementType + "&";
    public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";

    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments)
    {
        int tick = genericType.IndexOf('`');
        string cleanGeneric = tick >= 0 ? genericType.Substring(0, tick) : genericType;
        return cleanGeneric + "<" + string.Join(", ", typeArguments) + ">";
    }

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
