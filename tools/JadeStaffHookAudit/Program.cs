using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using NRFWJadeStaff;

// Pure System.Reflection.Metadata audit: never loads an inspected game or plugin assembly.
// args: <vendor/generated dir> <built NRFWJadeStaff.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: JadeStaffHookAudit <vendor/generated dir> <NRFWJadeStaff.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginDll = args[1];

var p = new Names();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();

string[] assemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cppmoon.common",
    "Il2Cpp__forsaken",
    "Il2Cpp__moonCore",
    "Il2Cpp__moonCoreCommon",
    "Il2Cpp__moonType",
    "Il2Cpp__animation",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
    "UnityEngine.AnimationModule",
    "UnityEngine.ImageConversionModule",
    "UnityEngine.ParticleSystemModule",
    "UnityEngine.PhysicsModule",
};

foreach (string asm in assemblies)
{
    string dllPath = Path.Combine(generatedDir, asm + ".dll");
    if (!File.Exists(dllPath)) continue;
    using var stream = File.OpenRead(dllPath);
    using var pe = new PEReader(stream);
    var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        string tn;
        try { tn = p.GetTypeFromDefinition(r, th, 0); }
        catch { continue; }
        var td = r.GetTypeDefinition(th);
        foreach (var mh in td.GetMethods())
        {
            var m = r.GetMethodDefinition(mh);
            var sg = m.DecodeSignature(p, null);
            methods.Add((tn, r.GetString(m.Name), sg.ReturnType, sg.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(MethodAttributes.Static)));
        }
    }
}

int passed = 0, failures = 0;
void Check(bool ok, string what)
{
    if (ok) { ++passed; Console.WriteLine("PASS: " + what); }
    else { ++failures; Console.WriteLine("FAIL: " + what); }
}

// 1. Audit all declared Harmony hook targets against generated game assemblies.
foreach (var h in JadeStaffPolicy.Hooks)
{
    int count = methods.Count(m => m.Type == h.Type && m.Method == h.Method && m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(count == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique");
}

// 2. Audit built plugin PE: MelonInfo/Assembly name, zero embedded third-party assets, and hook call site parity.
Check(File.Exists(pluginDll), "plugin DLL exists");
if (File.Exists(pluginDll))
{
    using var ps = File.OpenRead(pluginDll);
    using var ppe = new PEReader(ps);
    var pr = ppe.GetMetadataReader();

    string asmName = pr.GetString(pr.GetAssemblyDefinition().Name);
    Check(asmName == "NRFWJadeStaff", $"assembly name == NRFWJadeStaff (actual={asmName})");

    // Ensure no external third-party meshes/motions/audio are embedded in the DLL.
    int embeddedCount = pr.ManifestResources.Count;
    Check(embeddedCount == 0, $"zero embedded binary assets in NRFWJadeStaff.dll (actual={embeddedCount})");

    int patchHelperCalls = 0;
    foreach (var th in pr.TypeDefinitions)
    {
        var td = pr.GetTypeDefinition(th);
        if (pr.GetString(td.Name) != "JadeStaffMod") continue;
        foreach (var mh in td.GetMethods())
        {
            var md = pr.GetMethodDefinition(mh);
            if (md.RelativeVirtualAddress == 0) continue;
            var body = ppe.GetMethodBody(md.RelativeVirtualAddress);
            var il = body.GetILBytes();
            if (il == null) continue;
            for (int i = 0; i + 4 < il.Length; ++i)
            {
                if (il[i] == 0x28)
                {
                    int token = BitConverter.ToInt32(il, i + 1);
                    if ((token >> 24) == 0x06)
                    {
                        var targetHandle = System.Reflection.Metadata.Ecma335.MetadataTokens.MethodDefinitionHandle(token & 0x00FFFFFF);
                        if (targetHandle.IsNil) continue;
                        string targetName = pr.GetString(pr.GetMethodDefinition(targetHandle).Name);
                        if (targetName is "PatchPostfix" or "PatchPrefix")
                            ++patchHelperCalls;
                    }
                }
            }
        }
    }
    Check(patchHelperCalls == JadeStaffPolicy.Hooks.Length,
        $"JadeStaffMod IL PatchPrefix/PatchPostfix call sites ({patchHelperCalls}) == JadeStaffPolicy.Hooks.Length ({JadeStaffPolicy.Hooks.Length})");
}

Console.WriteLine($"JadeStaffHookAudit: passed={passed} failures={failures}");
return failures == 0 ? 0 : 1;

sealed class Names : ISignatureTypeProvider<string, object?>
{
    public string GetPrimitiveType(PrimitiveTypeCode c) => c switch
    {
        PrimitiveTypeCode.Void => "Void",
        PrimitiveTypeCode.Boolean => "System.Boolean",
        PrimitiveTypeCode.Byte => "System.Byte",
        PrimitiveTypeCode.SByte => "System.SByte",
        PrimitiveTypeCode.Int16 => "System.Int16",
        PrimitiveTypeCode.UInt16 => "System.UInt16",
        PrimitiveTypeCode.Int32 => "System.Int32",
        PrimitiveTypeCode.UInt32 => "System.UInt32",
        PrimitiveTypeCode.Int64 => "System.Int64",
        PrimitiveTypeCode.UInt64 => "System.UInt64",
        PrimitiveTypeCode.Single => "System.Single",
        PrimitiveTypeCode.Double => "System.Double",
        PrimitiveTypeCode.String => "System.String",
        PrimitiveTypeCode.Object => "System.Object",
        PrimitiveTypeCode.IntPtr => "System.IntPtr",
        _ => c.ToString(),
    };

    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte _)
    {
        var t = r.GetTypeDefinition(h);
        string n = r.GetString(t.Name);
        if (t.IsNested) return GetTypeFromDefinition(r, t.GetDeclaringType(), 0) + "+" + n;
        string ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? n : ns + "." + n;
    }

    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte _)
    {
        var t = r.GetTypeReference(h);
        string n = r.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference)
            return GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + n;
        string ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? n : ns + "." + n;
    }

    public string GetTypeFromSpecification(MetadataReader r, object? _, TypeSpecificationHandle h, byte __) =>
        r.GetTypeSpecification(h).DecodeSignature(this, null);
    public string GetSZArrayType(string e) => e + "[]";
    public string GetArrayType(string e, ArrayShape s) => e + "[,]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetPointerType(string e) => e + "*";
    public string GetPinnedType(string e) => e;
    public string GetModifiedType(string m, string u, bool _) => u;
    public string GetFunctionPointerType(MethodSignature<string> s) => "fn*";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => $"{g}<{string.Join(",", a)}>";
    public string GetGenericMethodParameter(object? _, int i) => $"!!{i}";
    public string GetGenericTypeParameter(object? _, int i) => $"!{i}";
}
