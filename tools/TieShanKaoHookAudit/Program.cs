using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

// Pure System.Reflection.Metadata PE audit: never loads an inspected game or plugin assembly.
// args: <vendor/generated dir> <built TieShanKao.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: TieShanKaoHookAudit <vendor/generated dir> <built TieShanKao.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginPath = args[1];

var p = new Names();
var interopStubs = new Dictionary<(string Type, string Method, string Return, string Args), bool>();
var interopBases = new Dictionary<string, string>();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();

foreach (string dllPath in Directory.EnumerateFiles(generatedDir, "*.dll"))
{
    using var s = File.OpenRead(dllPath);
    using var pe = new PEReader(s);
    if (!pe.HasMetadata) continue;
    var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        string tn = p.GetTypeFromDefinition(r, th, 0);
        var td = r.GetTypeDefinition(th);
        var bt = td.BaseType;
        if (!bt.IsNil)
        {
            string bn = bt.Kind == HandleKind.TypeDefinition
                ? p.GetTypeFromDefinition(r, (TypeDefinitionHandle)bt, 0)
                : bt.Kind == HandleKind.TypeReference
                    ? p.GetTypeFromReference(r, (TypeReferenceHandle)bt, 0)
                    : null;
            if (bn != null) interopBases[tn] = StripGenericArgs(bn);
        }
        foreach (var mh in td.GetMethods())
        {
            var md = r.GetMethodDefinition(mh);
            var sg = md.DecodeSignature(p, null);
            string mName = r.GetString(md.Name);
            bool isStatic = md.Attributes.HasFlag(MethodAttributes.Static);
            methods.Add((tn, mName, sg.ReturnType, sg.ParameterTypes.ToArray(), isStatic));
            interopStubs[(tn, mName, sg.ReturnType, string.Join(",", sg.ParameterTypes))] =
                HasUnstrippingFailedStub(pe, r, md);
        }
    }
}

int failures = 0;
int checks = 0;
void Check(bool ok, string what)
{
    ++checks;
    Console.WriteLine((ok ? "PASS: " : "FAIL: ") + what);
    if (!ok) ++failures;
}

// 1. Audit all 6 Harmony hook target signatures used by Wheel.cs and AnimatorHook.cs
var hooks = new (string Type, string Method, bool Static, string Return, string[] Args)[]
{
    ("Il2CppMoon.Forsaken.GestureScreen", "OnSlotPressed", false, "Void", new[] { "Il2CppMoon.Forsaken.GestureSlot" }),
    ("Il2CppMoon.Forsaken.GestureScreen", "ConfirmSelectedGesture", false, "Void", Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.GestureScreen", "OnUpdateActiveScreen", false, "Void", new[] { "System.Single" }),
    ("Il2CppMoon.Forsaken.GestureScreen", "Hide", false, "Void", Array.Empty<string>()),
    ("Il2CppMoon.MoonAnimator", "OnAfterPlayableGraphEvaluated", false, "Void", new[] { "System.Single" }),
    ("Il2CppMoon.AnimationControl.UpdateAnimations", "Tick", true, "Void", new[] { "Il2CppMoon.TheLoop.ViewFrame" }),
};

foreach (var h in hooks)
{
    int n = methods.Count(m => m.Type == h.Type && m.Method == h.Method && m.Static == h.Static &&
        m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(n == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} (static={h.Static}) unique");
}

// 2. Audit built TieShanKao.dll PE metadata, types, callbacks, resources, and IL calls
Check(File.Exists(pluginPath), "built plugin exists: " + Path.GetFileName(pluginPath));
if (File.Exists(pluginPath))
{
    using var ps = File.OpenRead(pluginPath);
    using var ppe = new PEReader(ps);
    var pr = ppe.GetMetadataReader();
    string asmName = pr.GetString(pr.GetAssemblyDefinition().Name);
    Check(asmName == "TieShanKao" || asmName == "CrucibleUnlock",
        "AssemblyName == TieShanKao or CrucibleUnlock (actual: " + asmName + ")");

    var refs = pr.AssemblyReferences.Select(h => pr.GetString(pr.GetAssemblyReference(h).Name)).ToHashSet();
    Check(!refs.Contains("CrucibleUnlock") && !refs.Contains("NRFWNecromancy"),
        "TieShanKao has no dependency on CrucibleUnlock or NRFWNecromancy");
    Check(refs.Contains("0Harmony") && refs.Contains("MelonLoader"),
        "TieShanKao references 0Harmony and MelonLoader");

    var typeMethods = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
    foreach (var th in pr.TypeDefinitions)
    {
        string tn = p.GetTypeFromDefinition(pr, th, 0);
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mh in pr.GetTypeDefinition(th).GetMethods())
            set.Add(pr.GetString(pr.GetMethodDefinition(mh).Name));
        typeMethods[tn] = set;
    }

    Check(typeMethods.ContainsKey("TieShanKao.TieMod"), "TieShanKao.TieMod type present");
    foreach (var cb in new[] { "Refresh", "Hide", "Press", "Confirm" })
        Check(typeMethods.TryGetValue("TieShanKao.Wheel", out var wm) && wm.Contains(cb),
            "Wheel Harmony callback present: " + cb);
    foreach (var cb in new[] { "OnAfterEvaluatedPrefix", "OnUpdateAnimationsPostfix" })
        Check(typeMethods.TryGetValue("TieShanKao.AnimatorHook", out var am) && am.Contains(cb),
            "AnimatorHook Harmony callback present: " + cb);

    var resources = pr.ManifestResources
        .Select(h => pr.GetString(pr.GetManifestResource(h).Name))
        .OrderBy(n => n, StringComparer.Ordinal)
        .ToArray();
    var expectedResources = new[] { "ball.png", "ball1.wav", "ball2.wav", "ball3.wav", "ball4.wav", "cues.json", "dance.bin", "icon.png" };
    if (asmName == "TieShanKao")
    {
        Check(resources.SequenceEqual(expectedResources),
            "manifest resources match copyright-safe allowlist (" + string.Join(", ", resources) + ")");
    }
    else
    {
        var missing = expectedResources.Where(e => !resources.Contains(e, StringComparer.Ordinal)).ToArray();
        var unexpectedMedia = resources
            .Where(r => !expectedResources.Contains(r, StringComparer.Ordinal) &&
                        (r.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ||
                         r.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ||
                         r.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ||
                         r.EndsWith(".motion", StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        Check(missing.Length == 0 && unexpectedMedia.Length == 0,
            "bundled TieShanKao resources present and no unexpected audio/motion resources (missing=" +
            string.Join(",", missing) + "; unexpectedMedia=" + string.Join(",", unexpectedMedia) + ")");
    }

    int scannedInterop = 0;
    var foundStubs = new List<string>();
    var unresolvedInterop = new List<string>();
    foreach (var mrh in pr.MemberReferences)
    {
        var mr = pr.GetMemberReference(mrh);
        if (mr.GetKind() != MemberReferenceKind.Method) continue;
        string targetType = ResolveMemberParent(pr, p, mr.Parent, out string scopeAsm, out bool isGenericParent);
        if (targetType == null || scopeAsm == null) continue;
        if (!scopeAsm.StartsWith("UnityEngine", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Unity.", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Il2Cpp", StringComparison.Ordinal))
            continue;
        string mName = pr.GetString(mr.Name);
        var sg = mr.DecodeMethodSignature(p, null);
        string argSig = string.Join(",", sg.ParameterTypes);
        bool? stubState = LookupStub(interopStubs, interopBases, targetType, mName, sg.ReturnType, argSig, isGenericParent);
        if (stubState is null) unresolvedInterop.Add($"{scopeAsm}!{targetType}.{mName}({argSig})->{sg.ReturnType}");
        else
        {
            scannedInterop++;
            if (stubState.Value) foundStubs.Add($"{scopeAsm}!{targetType}.{mName}({argSig})");
        }
    }

    Check(scannedInterop >= 50, $"IL unstripping-stub scan checked {scannedInterop} Unity/IL2CPP methods");
    Check(unresolvedInterop.Count == 0, "all referenced Unity/IL2CPP methods resolved" +
        (unresolvedInterop.Count > 0 ? ": " + string.Join("; ", unresolvedInterop.Take(5)) : ""));
    Check(foundStubs.Count == 0, "zero 'Method unstripping failed' stubs called" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));
}

Console.WriteLine($"TieShanKaoHookAudit: {checks - failures}/{checks} passed, {failures} failed");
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
    public string GetPrimitiveType(PrimitiveTypeCode c) => c == PrimitiveTypeCode.Void ? "Void" : "System." + c;
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte _)
    {
        var t = r.GetTypeDefinition(h); string n = r.GetString(t.Name);
        if (t.IsNested)
        {
            var decl = t.GetDeclaringType();
            if (!decl.IsNil) return GetTypeFromDefinition(r, decl, 0) + "+" + n;
        }
        string ns = r.GetString(t.Namespace); return ns.Length > 0 ? ns + "." + n : n;
    }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte _)
    {
        var t = r.GetTypeReference(h); string n = r.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference) return GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + n;
        string ns = r.GetString(t.Namespace); return ns.Length > 0 ? ns + "." + n : n;
    }
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte _) => r.GetTypeSpecification(h).DecodeSignature(this, c);
    public string GetSZArrayType(string e) => e + "[]";
    public string GetArrayType(string e, ArrayShape s) => e + "[,]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetPointerType(string e) => e + "*";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g + "<" + string.Join(",", a) + ">";
    public string GetGenericMethodParameter(object c, int i) => "!!" + i;
    public string GetGenericTypeParameter(object c, int i) => "!" + i;
    public string GetModifiedType(string m, string u, bool req) => u;
    public string GetPinnedType(string e) => e;
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
}
