using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using ExcavationHub;

// Pure System.Reflection.Metadata PE audit for NRFWExcavationHub.dll (never loads game/plugin assemblies).
// Usage: ExcavationHubHookAudit <vendor/generated dir> <built NRFWExcavationHub.dll> [optional MethodAddressToToken.db]
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: ExcavationHubHookAudit <vendor/generated dir> <built NRFWExcavationHub.dll> [MethodAddressToToken.db]");
    return 2;
}

string generatedDir = args[0];
string pluginPath = args[1];
string methodDbPath = args.Length >= 3
    ? args[2]
    : Path.Combine(generatedDir, "MethodAddressToToken.db");

var p = new Names();
var methods = new List<(string Asm, string Type, string Method, string Return, string[] Args, bool Static, int Token)>();

string[] inspectedAssemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cpp__forsaken",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
    "UnityEngine.UI",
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
            methods.Add((asm, tn, r.GetString(m.Name), sg.ReturnType, sg.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(MethodAttributes.Static), MetadataTokens.GetToken(mh)));
        }
    }
}

int failures = 0;
void Check(bool ok, string what)
{
    Console.WriteLine((ok ? "PASS: " : "FAIL: ") + what);
    if (!ok) failures++;
}

// Optional ICF uniqueness map from MethodAddressToToken.db
Dictionary<(string Asm, uint Token), (ulong Rva, int PeerCount)> icfMap = null;
if (!string.IsNullOrWhiteSpace(methodDbPath) && File.Exists(methodDbPath))
{
    icfMap = LoadMethodAddressDb(methodDbPath);
    Check(icfMap.Count > 100000, $"MethodAddressToToken.db loaded ({icfMap.Count} methods) for ICF uniqueness verification");
}

// 1. Verify all 10 Harmony hooks exist uniquely in vendor/generated AND are ICF-unique!
Check(HubPolicy.Hooks.Length == 11, "11 Harmony hooks declared in HubPolicy.Hooks");
foreach (var h in HubPolicy.Hooks)
{
    var matched = methods.Where(m => m.Asm == h.Assembly && m.Type == h.Type && m.Method == h.Method &&
        m.Return == h.Return && m.Static == h.Static && m.Args.SequenceEqual(h.Args)).ToList();
    Check(matched.Count == 1, $"hook target {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique");

    if (matched.Count == 1 && icfMap != null)
    {
        bool found = icfMap.TryGetValue((h.Assembly, (uint)matched[0].Token), out var icf);
        Check(found && icf.PeerCount == 1,
            $"ICF unique (count={(found ? icf.PeerCount : -1)}, rva=0x{(found ? icf.Rva : 0):X}) for {h.Type}.{h.Method}");
    }
}

// 2. Verify key native Unity/Quantum APIs used by NRFWExcavationHub.
const string Q = "Il2CppQuantum.";
const string Frame = Q + "Frame";
const string Entity = Q + "EntityRef";
foreach (var (type, name, ret, isStatic, argsSig) in new[]
{
    ("Il2CppMoon.Forsaken.QuantumLocalInputSource", "Clear", "Void", false, Array.Empty<string>()),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_Active", "Il2CppMoon.TheLoop.ViewFrame", true, Array.Empty<string>()),
    ("Il2CppMoon.TheLoop.ViewFrame", "GetQtnSession", "Il2Cppframeworks.session.Session", false, Array.Empty<string>()),
    ("Il2Cppframeworks.session.Session", "get_GameStarted", "System.Boolean", false, Array.Empty<string>()),
    ("UnityEngine.EventSystems.EventSystem", "SetSelectedGameObject", "Void", false, new[] { "UnityEngine.GameObject" }),
    ("UnityEngine.EventSystems.EventSystem", "get_currentSelectedGameObject", "UnityEngine.GameObject", false, Array.Empty<string>()),
    ("UnityEngine.EventSystems.EventSystem", "get_sendNavigationEvents", "System.Boolean", false, Array.Empty<string>()),
    ("UnityEngine.EventSystems.EventSystem", "set_sendNavigationEvents", "Void", false, new[] { "System.Boolean" }),
    ("UnityEngine.EventSystems.EventSystem", "get_m_EventSystems", "Il2CppSystem.Collections.Generic.List`1<UnityEngine.EventSystems.EventSystem>", true, Array.Empty<string>()),
    (Q + "LevelSystem", "GetLevel", "System.Int32", true, new[] { Frame, Entity }),
    (Frame, "get_Game", Q + "MoonQuantumGame", false, Array.Empty<string>()),
    (Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", false, Array.Empty<string>()),
    (Frame, "get_IsAuthoritativeVerified", "System.Boolean", false, Array.Empty<string>()),
    (Frame, "get_PlayerCount", "System.Int32", false, Array.Empty<string>()),
    (Frame, "GetPlayerHero", Entity, false, new[] { Q + "PlayerRef" }),
    ("Il2CppPhoton.Deterministic.DeterministicFrame", "get_IsVerified", "System.Boolean", false, Array.Empty<string>()),
    ("UnityEngine.GUISkin", "set_font", "Void", false, new[] { "UnityEngine.Font" }),
    ("UnityEngine.GUIStyle", "set_font", "Void", false, new[] { "UnityEngine.Font" }),
    ("UnityEngine.GUIStyle", "get_padding", "UnityEngine.RectOffset", false, Array.Empty<string>()),
    ("UnityEngine.GUIStyle", "get_margin", "UnityEngine.RectOffset", false, Array.Empty<string>()),
    ("UnityEngine.RectOffset", "set_left", "Void", false, new[] { "System.Int32" }),
    ("UnityEngine.RectOffset", "set_right", "Void", false, new[] { "System.Int32" }),
    ("UnityEngine.RectOffset", "set_top", "Void", false, new[] { "System.Int32" }),
    ("UnityEngine.RectOffset", "set_bottom", "Void", false, new[] { "System.Int32" }),
})
{
    int matches = methods.Count(m => m.Type == type && m.Method == name && m.Return == ret &&
        m.Static == isStatic && m.Args.SequenceEqual(argsSig));
    Check(matches == 1, $"native API {type}.{name}({string.Join(", ", argsSig)}) -> {ret}");
}

// 3. Inspect compiled NRFWExcavationHub.dll metadata, Harmony callbacks, banned IMGUI setters & IL stubs.
using (var ps = File.OpenRead(pluginPath))
using (var ppe = new PEReader(ps))
{
    var pr = ppe.GetMetadataReader();
    var refTypes = new HashSet<string>(StringComparer.Ordinal);
    var refMethodKeys = new HashSet<string>(StringComparer.Ordinal);
    var refMethodNames = new HashSet<string>(StringComparer.Ordinal);

    foreach (var trh in pr.TypeReferences)
        refTypes.Add(p.GetTypeFromReference(pr, trh, 0));

    foreach (var mrh in pr.MemberReferences)
    {
        var mr = pr.GetMemberReference(mrh);
        if (mr.GetKind() != MemberReferenceKind.Method) continue;
        string mName = pr.GetString(mr.Name);
        refMethodNames.Add(mName);
        string parentType = ResolveMemberParent(pr, p, mr.Parent, out _, out _);
        var sg = mr.DecodeMethodSignature(p, null);
        if (parentType != null)
        {
            refMethodKeys.Add($"{parentType}.{mName}({string.Join(",", sg.ParameterTypes)})");
        }
    }

    var userStrings = new List<string>();
    var us = MetadataTokens.UserStringHandle(1);
    while (!us.IsNil)
    {
        userStrings.Add(pr.GetUserString(us));
        us = pr.GetNextHandle(us);
    }

    // Verify all declared hook methods appear in user strings
    foreach (var h in HubPolicy.Hooks)
        Check(userStrings.Contains(h.Method), $"compiled plugin patches '{h.Method}' by name");

    // Verify Harmony callback signatures on ExcavationHub.ExcavationHubMod
    var modType = pr.TypeDefinitions.Single(h => p.GetTypeFromDefinition(pr, h, 0) == "ExcavationHub.ExcavationHubMod");
    foreach (var (cbName, cbRet, cbArgs) in new[]
    {
        ("AfterCreateSystems", "Void", new[] { "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>&" }),
        ("AfterEndOfFrame", "Void", new[] { Frame }),
        ("BeforeUpdateQuantumInput", "System.Boolean", new[] { "Il2CppMoon.Forsaken.QuantumLocalInputSource", Frame }),
        ("AfterPoll", "Void", new[] { "Il2CppQuantum.Input&" }),
        ("BeforeProcessEscapeMenu", "System.Boolean", Array.Empty<string>()),
        ("BeforeBlockMenuShortcut", "System.Boolean", Array.Empty<string>()),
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

    // STRICT BAN: stripped / dangerous IMGUI setters & wrappers
    string[] bannedImguiCalls =
    {
        "UnityEngine.GUIStyle.set_padding",
        "UnityEngine.GUIStyle.set_margin",
        "UnityEngine.GUIStyle.set_wordWrap",
        "UnityEngine.GUIStyle.set_fontStyle",
        "UnityEngine.GUIStyle.set_clipping",
        "UnityEngine.GUIStyle.set_fixedWidth",
        "UnityEngine.GUIStyle.set_fixedHeight",
        "UnityEngine.GUIStyleState.get_background",
        "UnityEngine.GUIStyleState.get_textColor",
        "UnityEngine.GUI.get_enabled",
        "UnityEngine.GUILayout.MinWidth",
        "UnityEngine.GUILayout.MaxWidth",
    };
    foreach (string banned in bannedImguiCalls)
    {
        bool used = refMethodKeys.Any(k => k.StartsWith(banned + "(", StringComparison.Ordinal));
        Check(!used, $"ZERO banned IMGUI call: {banned}");
    }
    Check(!refMethodKeys.Any(k => k.StartsWith("UnityEngine.GUI.HorizontalSlider(UnityEngine.Rect,", StringComparison.Ordinal) && CountTopLevelCommas(k) == 3),
        "ZERO banned 4-arg GUI.HorizontalSlider");
    Check(!refMethodKeys.Any(k => k.StartsWith("UnityEngine.GUI.Toggle(UnityEngine.Rect,", StringComparison.Ordinal) && CountTopLevelCommas(k) == 2),
        "ZERO banned 3-arg GUI.Toggle");

    // STRICT BAN: unspecialized IL2CPP generics, hash APIs, private_beta refs
    Check(!refTypes.Contains("Il2CppQuantum.EntityRefExtensions"), "ZERO calls to generic EntityRefExtensions");
    Check(!refMethodNames.Contains("GetComponentIterator"), "ZERO calls to generic GetComponentIterator");
    Check(!refMethodNames.Contains("TryGetPointer"), "ZERO calls to Frame.TryGetPointer");
    Check(!refMethodNames.Contains("FindAsset"), "ZERO calls to generic Frame.FindAsset");
    Check(!refTypes.Any(t => t.Contains("SHA256", StringComparison.OrdinalIgnoreCase) ||
                             t.Contains("SHA1", StringComparison.OrdinalIgnoreCase) ||
                             t.Contains("MD5", StringComparison.OrdinalIgnoreCase)),
        "ZERO local file hash API references");
    Check(!userStrings.Any(s => s.Contains("private_beta", StringComparison.OrdinalIgnoreCase) ||
                                s.Contains("26053765", StringComparison.Ordinal)),
        "ZERO private_beta strings in compiled plugin");

    // Full IL unstripping-stub scan across all vendor/generated Unity/IL2CPP assemblies.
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

    // Scanner self-checks
    Check(interopStubs.TryGetValue(("UnityEngine.GUIStyle", "set_wordWrap", "Void", "System.Boolean"), out bool knownGuiStub) && knownGuiStub,
        "IL unstripping-stub scanner self-check detects UnityEngine.GUIStyle.set_wordWrap(bool)");
    Check(interopStubs.TryGetValue(("UnityEngine.GUISkin", "set_font", "Void", "UnityEngine.Font"), out bool skinFontStub) && !skinFontStub,
        "UnityEngine.GUISkin.set_font(Font) verified native non-stub");
    Check(interopStubs.TryGetValue(("UnityEngine.GUIStyle", "set_font", "Void", "UnityEngine.Font"), out bool styleFontStub) && !styleFontStub,
        "UnityEngine.GUIStyle.set_font(Font) verified native non-stub");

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

    Check(scannedCalls >= 25, $"IL unstripping-stub scanner verified {scannedCalls} referenced Unity/IL2CPP methods");
    Check(unresolved.Count == 0, "all referenced Unity/IL2CPP methods resolved cleanly" +
        (unresolved.Count > 0 ? ": " + string.Join("; ", unresolved.Take(5)) : ""));
    Check(foundStubs.Count == 0, "compiled plugin calls ZERO 'Method unstripping failed' stubs" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));

    // Verify uGUI proxy guard & circuit-breaker symbols exist in compiled NRFWExcavationHub.dll
    bool hasGuardType = pr.TypeDefinitions.Any(th =>
    {
        var td = pr.GetTypeDefinition(th);
        return pr.GetString(td.Namespace) == "Nrfw.Ui" && pr.GetString(td.Name) == "UguiReflectionGuard";
    });
    var modDef = pr.GetTypeDefinition(modType);
    bool hasHubUiFailed = modDef.GetMethods().Any(mh => pr.GetString(pr.GetMethodDefinition(mh).Name) == "get__hubUiFailed");
    bool hasBreaker = modDef.GetMethods().Any(mh => pr.GetString(pr.GetMethodDefinition(mh).Name) == "TripHubUiCircuitBreaker");
    bool hasForceClose = modDef.GetMethods().Any(mh => pr.GetString(pr.GetMethodDefinition(mh).Name) == "ForceHubClosedAndRestoreInput");
    Check(hasGuardType, "NRFWExcavationHub.dll embeds Nrfw.Ui.UguiReflectionGuard");
    Check(hasHubUiFailed && hasBreaker && hasForceClose,
        "ExcavationHubMod declares _hubUiFailed, TripHubUiCircuitBreaker, ForceHubClosedAndRestoreInput");
}

if (failures > 0)
{
    Console.WriteLine(failures + " check(s) failed.");
    return 1;
}
Console.WriteLine("All NRFWExcavationHub PE metadata, ICF uniqueness, IMGUI safety & unstripping-stub checks passed.");
return 0;

static Dictionary<(string Asm, uint Token), (ulong Rva, int PeerCount)> LoadMethodAddressDb(string path)
{
    byte[] data = File.ReadAllBytes(path);
    int asmCnt = BitConverter.ToInt32(data, 8);
    int methodCnt = BitConverter.ToInt32(data, 12);
    int dataOff = BitConverter.ToInt32(data, 16);

    int pos = 20;
    var asms = new string[asmCnt];
    for (int i = 0; i < asmCnt; i++)
    {
        int shift = 0, len = 0;
        while (true)
        {
            byte b = data[pos++];
            len |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0) break;
            shift += 7;
        }
        string full = System.Text.Encoding.UTF8.GetString(data, pos, len);
        pos += len;
        int comma = full.IndexOf(',');
        asms[i] = comma >= 0 ? full[..comma] : full;
    }

    int rvaBase = dataOff;
    int tokBase = dataOff + methodCnt * 8;
    var rvaCounts = new Dictionary<ulong, int>();
    var entries = new (string Asm, uint Token, ulong Rva)[methodCnt];

    for (int i = 0; i < methodCnt; i++)
    {
        ulong rva = BitConverter.ToUInt64(data, rvaBase + i * 8);
        uint tok = BitConverter.ToUInt32(data, tokBase + i * 8);
        int aidx = BitConverter.ToInt32(data, tokBase + i * 8 + 4);
        string asm = aidx >= 0 && aidx < asms.Length ? asms[aidx] : "";
        entries[i] = (asm, tok, rva);
        rvaCounts.TryGetValue(rva, out int c);
        rvaCounts[rva] = c + 1;
    }

    var map = new Dictionary<(string Asm, uint Token), (ulong Rva, int PeerCount)>(methodCnt);
    foreach (var e in entries)
    {
        map[(e.Asm, e.Token)] = (e.Rva, rvaCounts[e.Rva]);
    }
    return map;
}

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
