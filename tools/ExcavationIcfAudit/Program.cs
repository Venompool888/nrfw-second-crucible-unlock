using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

// Pure System.Reflection.Metadata offline CI gate: never loads any game or plugin assembly, never computes file hashes.
// Enforces TWO permanent gates across ALL built plugin DLLs:
//   Gate 1: MSVC /OPT:ICF RVA Uniqueness Gate via MethodAddressToToken.db (prevents 0x09DD2D0-class startup crashes).
//   Gate 2: Universal IL2CPP Safety Gate (throwing UnstrippingFailed stubs, banned stripped IMGUI setters/overloads,
//           and banned unspecialized IL2CPP generics).
//
// Usage:
//   ExcavationIcfAudit <vendor/generated dir> [--db <MethodAddressToToken.db>] <plugin1.dll> [plugin2.dll ...]

if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: ExcavationIcfAudit <vendor/generated dir> [--db <MethodAddressToToken.db>] <plugin1.dll> [plugin2.dll ...]");
    return 2;
}

string generatedDir = args[0];
string dbPath = null;
var pluginDlls = new List<string>();
for (int i = 1; i < args.Length; ++i)
{
    if (args[i] == "--db" && i + 1 < args.Length)
    {
        dbPath = args[++i];
    }
    else
    {
        pluginDlls.Add(args[i]);
    }
}

if (pluginDlls.Count == 0)
{
    Console.Error.WriteLine("FAIL: No plugin DLL paths provided.");
    return 2;
}

if (string.IsNullOrWhiteSpace(dbPath))
{
    string inGen = Path.Combine(generatedDir, "MethodAddressToToken.db");
    if (File.Exists(inGen))
    {
        dbPath = inGen;
    }
    else
    {
        dbPath = FindMethodAddressDbFromEnvironmentOrSteam();
    }
}

static string FindMethodAddressDbFromEnvironmentOrSteam()
{
    string envDb = Environment.GetEnvironmentVariable("NRFW_METHOD_DB");
    if (!string.IsNullOrWhiteSpace(envDb) && File.Exists(envDb)) return envDb;

    string envGame = Environment.GetEnvironmentVariable("NRFW_GAME_DIR");
    if (!string.IsNullOrWhiteSpace(envGame))
    {
        string cand = Path.Combine(envGame, "MelonLoader", "Il2CppAssemblies", "MethodAddressToToken.db");
        if (File.Exists(cand)) return cand;
    }

    var candidateLibraries = new List<string>();
    string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
    if (!string.IsNullOrWhiteSpace(pf86))
    {
        string defaultSteamApps = Path.Combine(pf86, "Steam", "steamapps");
        candidateLibraries.Add(defaultSteamApps);
        string vdf = Path.Combine(defaultSteamApps, "libraryfolders.vdf");
        if (File.Exists(vdf))
        {
            foreach (string line in File.ReadLines(vdf))
            {
                var m = System.Text.RegularExpressions.Regex.Match(line, "\"path\"\\s+\"([^\"]+)\"");
                if (m.Success)
                {
                    string libRoot = m.Groups[1].Value.Replace("\\\\", "\\");
                    candidateLibraries.Add(Path.Combine(libRoot, "steamapps"));
                }
            }
        }
    }

    foreach (var drive in DriveInfo.GetDrives())
    {
        if (drive.DriveType == DriveType.Fixed && drive.IsReady)
        {
            candidateLibraries.Add(Path.Combine(drive.RootDirectory.FullName, "SteamLibrary", "steamapps"));
            candidateLibraries.Add(Path.Combine(drive.RootDirectory.FullName, "Steam", "steamapps"));
        }
    }

    foreach (string lib in candidateLibraries.Distinct(StringComparer.OrdinalIgnoreCase))
    {
        string cand = Path.Combine(lib, "common", "NoRestForTheWicked", "MelonLoader", "Il2CppAssemblies", "MethodAddressToToken.db");
        if (File.Exists(cand)) return cand;
    }

    return null;
}

if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
{
    Console.Error.WriteLine($"FAIL: MethodAddressToToken.db not found (pass --db <path>). Checked: {dbPath ?? "(default paths)"}");
    return 2;
}

if (!Directory.Exists(generatedDir))
{
    Console.Error.WriteLine($"FAIL: vendor/generated directory not found: {generatedDir}");
    return 2;
}

// 1. Parse MethodAddressToToken.db (Il2CppInterop UMTM v1)
var tokToRva = new Dictionary<(string Asm, uint Token), ulong>();
var rvaToEntries = new Dictionary<ulong, List<(string Asm, uint Token)>>();
LoadMethodAddressToTokenDb(dbPath, tokToRva, rvaToEntries);
Console.WriteLine($"[ICF-DB] Loaded {tokToRva.Count} token->RVA mappings across {rvaToEntries.Count} unique RVAs from {dbPath}");

// 2. Scan vendor/generated/*.dll once for:
//    - IL unstripping stubs
//    - Base type hierarchy
//    - Type/Method -> (Asm, Token, Return, Args) for ICF lookup
//    - (Asm, Token) -> human-readable name for collision reporting
var p = new Names();
var interopStubs = new Dictionary<(string Type, string Method, string Return, string Args), bool>();
var interopBases = new Dictionary<string, string>(StringComparer.Ordinal);
var typeMethods = new Dictionary<(string Type, string Method), List<GeneratedMethodEntry>>();
var knownGeneratedTypes = new HashSet<string>(StringComparer.Ordinal);
var tokenToReadable = new Dictionary<(string Asm, uint Token), string>();

foreach (string dllPath in Directory.GetFiles(generatedDir, "*.dll"))
{
    string asmName = Path.GetFileNameWithoutExtension(dllPath);
    bool isInterop = asmName.StartsWith("UnityEngine", StringComparison.Ordinal) ||
                     asmName.StartsWith("Unity.", StringComparison.Ordinal) ||
                     asmName.StartsWith("Il2Cpp", StringComparison.Ordinal);
    if (!isInterop) continue;

    using var stream = File.OpenRead(dllPath);
    using var pe = new PEReader(stream);
    if (!pe.HasMetadata) continue;
    var r = pe.GetMetadataReader();

    foreach (var th in r.TypeDefinitions)
    {
        string tn;
        try { tn = p.GetTypeFromDefinition(r, th, 0); }
        catch { continue; }
        knownGeneratedTypes.Add(tn);

        var td = r.GetTypeDefinition(th);
        var bt = td.BaseType;
        if (!bt.IsNil)
        {
            string bn = bt.Kind == HandleKind.TypeDefinition ? p.GetTypeFromDefinition(r, (TypeDefinitionHandle)bt, 0)
                : bt.Kind == HandleKind.TypeReference ? p.GetTypeFromReference(r, (TypeReferenceHandle)bt, 0) : null;
            if (bn != null) interopBases[tn] = StripGenericArgs(bn);
        }

        foreach (var mh in td.GetMethods())
        {
            var m = r.GetMethodDefinition(mh);
            string mn = r.GetString(m.Name);
            MethodSignature<string> sg;
            try { sg = m.DecodeSignature(p, null); }
            catch { continue; }

            string argSig = string.Join(",", sg.ParameterTypes);
            bool isStub = HasUnstrippingFailedStub(pe, r, m);
            interopStubs[(tn, mn, sg.ReturnType, argSig)] = isStub;

            uint tok = (uint)MetadataTokens.GetToken(mh);
            var key = (tn, mn);
            if (!typeMethods.TryGetValue(key, out var list))
            {
                list = new List<GeneratedMethodEntry>();
                typeMethods[key] = list;
            }
            list.Add(new GeneratedMethodEntry(asmName, tok, sg.ReturnType, sg.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(MethodAttributes.Static)));
            tokenToReadable[(asmName, tok)] = $"{tn}.{mn}({argSig})";
        }
    }
}

// Verified benign semantic ICF aliases (identical signature & semantics, or legacy main pointer-guarded OnDisable).
// Any other RVA with >1 method in MethodAddressToToken.db FAILS Gate 1.
var benignIcfAllowlist = new Dictionary<ulong, (string Description, HashSet<string> AllowedTypes, bool AllowAllVoidLifecycle)>
{
    [0x05995B30UL] = (
        "TeamUtils.AreAllies == AiUtils.AreAllies (identical 3-arg Quantum ally predicate)",
        new HashSet<string>(StringComparer.Ordinal)
        {
            "Il2CppQuantum.TeamUtils",
            "Il2CppQuantum.AiUtils",
        },
        false),
    [0x05F3D690UL] = (
        "AttachmentAPI.ResolveNavDataAttachment == NavMeshAPI.GetNavMeshByEntityComponentEntity (identical 2-arg nav lookup)",
        new HashSet<string>(StringComparer.Ordinal)
        {
            "Il2CppQuantum.AttachmentAPI",
            "Il2CppQuantum.NavMeshAPI",
        },
        false),
    [0x089FCFB0UL] = (
        "PlayerCrucibleHUD.OnDisable (legacy main ThirdTrialHudRepair pointer-matched void OnDisable/OnDestroy)",
        new HashSet<string>(StringComparer.Ordinal)
        {
            "Il2CppMoon.Forsaken.PlayerCrucibleHUD",
        },
        true),
};

// Banned stripped IMGUI setters/overloads (Gate 2b)
var bannedImguiSetters = new HashSet<string>(StringComparer.Ordinal)
{
    "set_padding",
    "set_margin",
    "set_wordWrap",
    "set_fontStyle",
    "set_clipping",
    "set_fixedWidth",
    "set_fixedHeight",
};

// Banned unspecialized IL2CPP generics (Gate 2c)
var bannedEntityRefExtMethods = new HashSet<string>(StringComparer.Ordinal)
{
    "Has",
    "Get",
    "GetData",
    "TryGet",
};

int totalPassed = 0;
int totalFailures = 0;

void Check(bool ok, string message)
{
    if (ok) { ++totalPassed; Console.WriteLine("PASS: " + message); }
    else { ++totalFailures; Console.WriteLine("FAIL: " + message); }
}

// 3. Built-in negative self-checks (ensure our gates actually fire on known bugs!)
{
    bool caughtParryCooldown = CheckIcfCollision(
        "Il2CppQuantum.DuelBalanceRuntimeAPI", "GetEffectiveDuelParryCooldown", null,
        typeMethods, tokToRva, rvaToEntries, tokenToReadable, benignIcfAllowlist, out string parryReason);
    Check(!caughtParryCooldown, $"[self-check] ICF gate detects PvpArena 0x09DD2D0 collision: {parryReason}");

    bool caughtCheatStub = CheckIcfCollision(
        "Il2CppQuantum.CommandProcessingSystem", "ExecuteCheatPlayerCommand", null,
        typeMethods, tokToRva, rvaToEntries, tokenToReadable, benignIcfAllowlist, out string cheatReason);
    Check(!caughtCheatStub, $"[self-check] ICF gate detects ExecuteCheatPlayerCommand 0x09D7000 collision: {cheatReason}");

    bool allowedTeamUtils = CheckIcfCollision(
        "Il2CppQuantum.TeamUtils", "AreAllies", null,
        typeMethods, tokToRva, rvaToEntries, tokenToReadable, benignIcfAllowlist, out string alliesNote);
    Check(allowedTeamUtils, $"[self-check] ICF gate allows verified semantic alias TeamUtils.AreAllies: {alliesNote}");

    Check(interopStubs.TryGetValue(("UnityEngine.Transform", "SetParent", "Void", "UnityEngine.Transform,System.Boolean"), out bool knownStub) && knownStub,
        "[self-check] IL unstripping-stub scanner detects UnityEngine.Transform.SetParent(Transform, bool)");
}

// 4. Audit every plugin DLL
foreach (string dllPath in pluginDlls)
{
    string dllName = Path.GetFileName(dllPath);
    if (!File.Exists(dllPath))
    {
        Check(false, $"[{dllName}] file does not exist: {dllPath}");
        continue;
    }

    using var ps = File.OpenRead(dllPath);
    using var ppe = new PEReader(ps);
    var pr = ppe.GetMetadataReader();

    // --- Gate 1: Extract Harmony/NativeHook targets and enforce ICF RVA uniqueness ---
    var extractedHooks = ExtractHookTargets(ppe, pr, p, knownGeneratedTypes, typeMethods);
    var icfViolations = new List<string>();
    var icfAllowNotes = new List<string>();
    int icfChecked = 0;

    foreach (var hook in extractedHooks)
    {
        if (!typeMethods.ContainsKey((hook.TargetType, hook.MethodName))) continue;
        ++icfChecked;
        if (!CheckIcfCollision(hook.TargetType, hook.MethodName, hook.ArgTypes,
            typeMethods, tokToRva, rvaToEntries, tokenToReadable, benignIcfAllowlist, out string detail))
        {
            icfViolations.Add($"{hook.TargetType}.{hook.MethodName} ({hook.Source}): {detail}");
        }
        else if (!string.IsNullOrEmpty(detail))
        {
            string note = $"{hook.TargetType}.{hook.MethodName}: {detail}";
            if (!icfAllowNotes.Contains(note)) icfAllowNotes.Add(note);
        }
    }

    // --- Gate 2: Universal IL2CPP Safety Gate ---
    int scannedInteropCalls = 0;
    var foundStubs = new List<string>();
    var foundBannedImgui = new List<string>();
    var foundBannedGenerics = new List<string>();

    // Collect every MemberReference actually referenced by compiled IL (plus all MemberReferences in metadata)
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

        string methodName = pr.GetString(mr.Name);
        MethodSignature<string> sg;
        try { sg = mr.DecodeMethodSignature(p, null); }
        catch { continue; }

        string argSig = string.Join(",", sg.ParameterTypes);

        // Gate 2a: Unstripping-failed stubs
        bool? stubState = LookupStub(interopStubs, interopBases, targetType, methodName, sg.ReturnType, argSig, isGenericParent);
        if (stubState.HasValue)
        {
            ++scannedInteropCalls;
            if (stubState.Value)
                foundStubs.Add($"{targetType}.{methodName}({argSig})");
        }

        // Gate 2b: Banned stripped IMGUI setters & overloads
        if (targetType == "UnityEngine.GUIStyle" && bannedImguiSetters.Contains(methodName))
        {
            foundBannedImgui.Add($"UnityEngine.GUIStyle.{methodName}({argSig})");
        }
        else if (targetType == "UnityEngine.GUI")
        {
            if (methodName == "HorizontalSlider" && sg.ParameterTypes.Length == 4)
                foundBannedImgui.Add($"UnityEngine.GUI.HorizontalSlider({argSig}) [4-arg stripped overload]");
            else if (methodName == "Toggle" && sg.ParameterTypes.Length == 3)
                foundBannedImgui.Add($"UnityEngine.GUI.Toggle({argSig}) [3-arg stripped overload]");
        }

        // Gate 2c: Banned unspecialized IL2CPP generics
        // Legacy main core plugins (CrucibleUnlock non-expansion & NRFWNecromancy) use pre-verified specialized generics
        // on main; ALL excavation plugins, ExcavationHub, BowgunAudioSync, and CrucibleExpansion* are strictly enforced.
        bool isLegacyMainCore = dllName.Equals("NRFWNecromancy.dll", StringComparison.OrdinalIgnoreCase) ||
                                dllName.Equals("CrucibleUnlock.dll", StringComparison.OrdinalIgnoreCase);
        if (!isLegacyMainCore)
        {
            if (targetType == "Il2CppQuantum.EntityRefExtensions" && bannedEntityRefExtMethods.Contains(methodName))
            {
                foundBannedGenerics.Add($"{targetType}.{methodName}<...>({argSig})");
            }
            else if ((targetType == "Il2CppQuantum.Frame" || targetType == "Il2CppQuantum.Core.FrameBase") &&
                     (methodName == "GetComponentIterator" || (methodName == "FindAsset" && sg.GenericParameterCount > 0)))
            {
                foundBannedGenerics.Add($"{targetType}.{methodName}<...>({argSig})");
            }
        }
    }

    // For CrucibleUnlock.dll, still strictly audit every CrucibleExpansion* type for banned generics!
    if (dllName.Equals("CrucibleUnlock.dll", StringComparison.OrdinalIgnoreCase))
    {
        foreach (string expGen in FindBannedGenericsInTypePrefix(ppe, pr, p, "CrucibleExpansion", bannedEntityRefExtMethods))
            foundBannedGenerics.Add(expGen);
    }

    bool pluginOk = icfViolations.Count == 0 && foundStubs.Count == 0 &&
                    foundBannedImgui.Count == 0 && foundBannedGenerics.Count == 0;
    string allowSuffix = icfAllowNotes.Count > 0 ? $" [allowlisted: {string.Join("; ", icfAllowNotes)}]" : "";
    Check(pluginOk,
        $"[{dllName}] icfHooks={icfChecked} interopCalls={scannedInteropCalls} icfViol={icfViolations.Count} stubs={foundStubs.Count} bannedImgui={foundBannedImgui.Count} bannedGen={foundBannedGenerics.Count}{allowSuffix}");

    foreach (string v in icfViolations) Console.WriteLine($"    [ICF-FAIL] {v}");
    foreach (string s in foundStubs) Console.WriteLine($"    [STUB-FAIL] {s}");
    foreach (string g in foundBannedImgui) Console.WriteLine($"    [IMGUI-FAIL] {g}");
    foreach (string b in foundBannedGenerics) Console.WriteLine($"    [GENERIC-FAIL] {b}");
}

Console.WriteLine($"ExcavationIcfAudit: plugins={pluginDlls.Count} passed={totalPassed} failures={totalFailures}");
return totalFailures == 0 ? 0 : 1;

// ============================================================================
// Helper routines
// ============================================================================

static void LoadMethodAddressToTokenDb(
    string path,
    Dictionary<(string Asm, uint Token), ulong> tokToRva,
    Dictionary<ulong, List<(string Asm, uint Token)>> rvaToEntries)
{
    using var fs = File.OpenRead(path);
    using var br = new BinaryReader(fs);
    byte[] magic = br.ReadBytes(4);
    if (magic.Length != 4 || magic[0] != 'U' || magic[1] != 'M' || magic[2] != 'T' || magic[3] != 'M')
        throw new InvalidDataException("MethodAddressToToken.db does not start with UMTM magic.");
    uint version = br.ReadUInt32();
    uint numAssemblies = br.ReadUInt32();
    uint numMethods = br.ReadUInt32();
    uint dataOffset = br.ReadUInt32();
    if (version != 1)
        throw new InvalidDataException($"Unsupported UMTM version: {version}");

    var asms = new string[numAssemblies];
    for (int i = 0; i < numAssemblies; ++i)
    {
        string full = br.ReadString();
        int comma = full.IndexOf(',');
        asms[i] = comma >= 0 ? full[..comma] : full;
    }

    fs.Position = dataOffset;
    var rvas = new ulong[numMethods];
    for (int i = 0; i < numMethods; ++i)
        rvas[i] = br.ReadUInt64();

    for (int i = 0; i < numMethods; ++i)
    {
        uint token = br.ReadUInt32();
        uint asmIdx = br.ReadUInt32();
        if (asmIdx >= numAssemblies) continue;
        string asm = asms[asmIdx];
        ulong rva = rvas[i];
        tokToRva[(asm, token)] = rva;
        if (!rvaToEntries.TryGetValue(rva, out var list))
        {
            list = new List<(string Asm, uint Token)>();
            rvaToEntries[rva] = list;
        }
        list.Add((asm, token));
    }
}

static bool CheckIcfCollision(
    string targetType,
    string methodName,
    string[] argTypes,
    Dictionary<(string Type, string Method), List<GeneratedMethodEntry>> typeMethods,
    Dictionary<(string Asm, uint Token), ulong> tokToRva,
    Dictionary<ulong, List<(string Asm, uint Token)>> rvaToEntries,
    Dictionary<(string Asm, uint Token), string> tokenToReadable,
    Dictionary<ulong, (string Description, HashSet<string> AllowedTypes, bool AllowAllVoidLifecycle)> allowlist,
    out string detail)
{
    detail = "";
    if (!typeMethods.TryGetValue((targetType, methodName), out var overloads) || overloads.Count == 0)
        return true;

    IEnumerable<GeneratedMethodEntry> candidates = overloads;
    if (argTypes != null)
    {
        var exact = overloads.Where(o => o.Args.Length == argTypes.Length &&
            o.Args.Zip(argTypes, (a, b) => NormalizeTypeName(a) == NormalizeTypeName(b)).All(x => x)).ToList();
        if (exact.Count > 0) candidates = exact;
    }

    var notes = new List<string>();
    foreach (var ov in candidates)
    {
        if (!tokToRva.TryGetValue((ov.Asm, ov.Token), out ulong rva)) continue;
        if (!rvaToEntries.TryGetValue(rva, out var bucket) || bucket.Count <= 1) continue;

        if (allowlist.TryGetValue(rva, out var allowed))
        {
            bool allAllowed = true;
            if (allowed.AllowAllVoidLifecycle)
            {
                if (!allowed.AllowedTypes.Contains(targetType)) allAllowed = false;
                else
                {
                    foreach (var entry in bucket)
                    {
                        if (!tokenToReadable.TryGetValue(entry, out string name)) { allAllowed = false; break; }
                        if (!name.EndsWith("()", StringComparison.Ordinal))
                        { allAllowed = false; break; }
                    }
                }
            }
            else
            {
                foreach (var entry in bucket)
                {
                    if (!tokenToReadable.TryGetValue(entry, out string name)) { allAllowed = false; break; }
                    int lastDot = name.LastIndexOf('.', name.IndexOf('('));
                    string entryType = lastDot > 0 ? name[..lastDot] : name;
                    if (!allowed.AllowedTypes.Contains(entryType)) { allAllowed = false; break; }
                }
            }
            if (allAllowed)
            {
                notes.Add($"RVA=0x{rva:X7} ({allowed.Description})");
                continue;
            }
        }

        var others = bucket
            .Select(e => tokenToReadable.TryGetValue(e, out string n) ? n : $"{e.Asm}:0x{e.Token:X8}")
            .Where(n => !n.StartsWith(targetType + "." + methodName + "(", StringComparison.Ordinal))
            .Distinct()
            .Take(4)
            .ToArray();
        detail = $"RVA=0x{rva:X7} ICF-folded with {bucket.Count} methods (e.g. {string.Join(", ", others)})";
        return false;
    }

    detail = string.Join("; ", notes);
    return true;
}

static string NormalizeTypeName(string s)
{
    if (string.IsNullOrEmpty(s)) return s;
    return s.Replace('/', '+').Trim();
}

static List<HookTargetRef> ExtractHookTargets(
    PEReader pe,
    MetadataReader r,
    Names p,
    HashSet<string> knownTypes,
    Dictionary<(string TypeName, string MethodName), List<GeneratedMethodEntry>> typeMethods)
{
    var results = new List<HookTargetRef>();
    var seen = new HashSet<string>(StringComparer.Ordinal);

    void Add(string typeName, string methodName, string[] argTypes, string source)
    {
        if (string.IsNullOrEmpty(typeName) || string.IsNullOrEmpty(methodName)) return;
        string normType = NormalizeTypeName(typeName);
        if (!knownTypes.Contains(normType)) return;
        string argKey = argTypes == null ? "*" : string.Join(",", argTypes);
        string dedup = $"{normType}|{methodName}|{argKey}";
        if (seen.Add(dedup))
            results.Add(new HookTargetRef(normType, methodName, argTypes, source));
    }

    // Build quick map of short/simple type name -> full names for string-literal specs if needed
    // (Most specs in our repo use full names like "Il2CppMoon.Forsaken.PlayerCamera")

    // 1. Scan [HarmonyPatch] custom attributes if any exist
    foreach (var cah in r.CustomAttributes)
    {
        var ca = r.GetCustomAttribute(cah);
        string attrType = GetConstructorDeclaringTypeName(r, p, ca.Constructor);
        if (attrType == null || !attrType.Contains("HarmonyPatch", StringComparison.Ordinal)) continue;
        // Best-effort decode for [HarmonyPatch(typeof(T), "MethodName")]
        try
        {
            var br = r.GetBlobReader(ca.Value);
            if (br.ReadUInt16() == 1)
            {
                string first = br.ReadSerializedString();
                string second = br.RemainingBytes > 2 ? br.ReadSerializedString() : null;
                if (!string.IsNullOrEmpty(first) && !string.IsNullOrEmpty(second))
                {
                    int comma = first.IndexOf(',');
                    string tname = comma > 0 ? first[..comma] : first;
                    Add(tname, second, null, "[HarmonyPatch]");
                }
            }
        }
        catch { }
    }

    // 2. Walk IL bytecode of every method in the plugin DLL to find:
    //    (a) Patch* / AccessTools.Method / Type.GetMethod call sites fed by ldtoken <Type> + ldstr "<MethodName>"
    //    (b) HookSpec / HookTarget constructor calls fed by ldstr "<TypeFullName>" + ldstr "<MethodName>"
    foreach (var th in r.TypeDefinitions)
    {
        var td = r.GetTypeDefinition(th);
        string declType = p.GetTypeFromDefinition(r, th, 0);

        foreach (var mh in td.GetMethods())
        {
            var md = r.GetMethodDefinition(mh);
            if (md.RelativeVirtualAddress == 0) continue;
            string declMethod = r.GetString(md.Name);

            byte[] il;
            try { il = pe.GetMethodBody(md.RelativeVirtualAddress).GetILBytes(); }
            catch { continue; }

            var ops = DecodeIlTokens(il);
            var recentTypes = new List<(int Idx, string TypeName)>();
            var recentStrings = new List<(int Idx, string Value)>();
            bool inTypeArray = false;
            int expectedArrayLen = -1;
            int arrayStelemCount = 0;
            var currentArgTypes = new List<string>();
            var lastCompletedArgTypes = (string[])null;
            int lastArgArrayIdx = -100;
            int opSeq = 0;

            for (int i = 0; i < ops.Count; ++i)
            {
                var op = ops[i];
                if (op.Opcode == 0x20) // normalized ldc.i4*
                {
                    continue;
                }
                if (op.Opcode == 0xA2) // stelem.ref
                {
                    if (inTypeArray)
                    {
                        arrayStelemCount++;
                        if (expectedArrayLen > 0 && arrayStelemCount >= expectedArrayLen)
                        {
                            lastCompletedArgTypes = currentArgTypes.ToArray();
                            lastArgArrayIdx = opSeq;
                            inTypeArray = false;
                            expectedArrayLen = -1;
                            arrayStelemCount = 0;
                            currentArgTypes.Clear();
                        }
                    }
                    continue;
                }

                if (op.Opcode == 0x7E) // ldsfld (only track System.Type.EmptyTypes without shifting opSeq for unrelated fields)
                {
                    string fieldDecl = ResolveCalleeName(r, p, op.Token, out string fieldName);
                    if (fieldDecl == "System.Type" && fieldName == "EmptyTypes")
                    {
                        lastCompletedArgTypes = Array.Empty<string>();
                        lastArgArrayIdx = opSeq;
                        if (inTypeArray)
                        {
                            inTypeArray = false;
                            expectedArrayLen = -1;
                            arrayStelemCount = 0;
                            currentArgTypes.Clear();
                        }
                    }
                    continue;
                }

                opSeq++;
                if (op.Opcode == 0xD0) // ldtoken
                {
                    string tname = ResolveTokenToTypeName(r, p, op.Token);
                    if (tname != null)
                    {
                        if (inTypeArray)
                            currentArgTypes.Add(tname);
                        else
                            recentTypes.Add((opSeq, tname));
                    }
                }
                else if (op.Opcode == 0x72) // ldstr
                {
                    try
                    {
                        string s = r.GetUserString(MetadataTokens.UserStringHandle(op.Token & 0x00FFFFFF));
                        if (!string.IsNullOrEmpty(s))
                            recentStrings.Add((opSeq, s));
                    }
                    catch { }
                }
                else if (op.Opcode == 0x8D) // newarr
                {
                    string arrElem = ResolveTokenToTypeName(r, p, op.Token);
                    if (arrElem == "System.Type")
                    {
                        int arrLen = -1;
                        if (i > 0 && ops[i - 1].Opcode == 0x20 && op.Offset - ops[i - 1].Offset <= 5)
                            arrLen = ops[i - 1].Token;
                        if (arrLen == 0)
                        {
                            lastCompletedArgTypes = Array.Empty<string>();
                            lastArgArrayIdx = opSeq;
                            inTypeArray = false;
                            expectedArrayLen = -1;
                            arrayStelemCount = 0;
                            currentArgTypes.Clear();
                        }
                        else
                        {
                            inTypeArray = true;
                            expectedArrayLen = arrLen;
                            arrayStelemCount = 0;
                            currentArgTypes.Clear();
                        }
                    }
                }
                else if (op.Opcode == 0x28 || op.Opcode == 0x6F || op.Opcode == 0x73) // call, callvirt, newobj
                {
                    string calleeDecl = ResolveCalleeName(r, p, op.Token, out string calleeName);
                    if (calleeName == null) continue;

                    // Ignore GetTypeFromHandle / MakeByRefType / MakePointerType inside Type[] construction
                    if (calleeName == "GetTypeFromHandle") continue;
                    if (calleeName == "MakeByRefType" && inTypeArray && currentArgTypes.Count > 0)
                    {
                        currentArgTypes[^1] += "&";
                        continue;
                    }
                    if (calleeName == "MakePointerType" && inTypeArray && currentArgTypes.Count > 0)
                    {
                        currentArgTypes[^1] += "*";
                        continue;
                    }
                    if (calleeName == "Empty" && calleeDecl == "System.Array")
                    {
                        lastCompletedArgTypes = Array.Empty<string>();
                        lastArgArrayIdx = opSeq;
                        continue;
                    }

                    if (inTypeArray)
                    {
                        lastCompletedArgTypes = currentArgTypes.ToArray();
                        lastArgArrayIdx = opSeq;
                        inTypeArray = false;
                        expectedArrayLen = -1;
                        arrayStelemCount = 0;
                        currentArgTypes.Clear();
                    }

                    // Case A: HookSpec / HookTarget / PatchSpec constructors (string-based target declarations)
                    if (op.Opcode == 0x73 && calleeDecl != null &&
                        (calleeDecl.Contains("HookSpec", StringComparison.Ordinal) ||
                         calleeDecl.Contains("HookTarget", StringComparison.Ordinal) ||
                         calleeDecl.Contains("PatchSpec", StringComparison.Ordinal)))
                    {
                        // Walk forward from the earliest string in this spec constructor (target type comes before method name and parameter array!)
                        for (int k = 0; k < recentStrings.Count; ++k)
                        {
                            if (opSeq - recentStrings[k].Idx > 40) continue;
                            string cand = NormalizeTypeName(recentStrings[k].Value);
                            if (knownTypes.Contains(cand))
                            {
                                for (int m = k + 1; m < recentStrings.Count; ++m)
                                {
                                    string mn = recentStrings[m].Value;
                                    if (!knownTypes.Contains(NormalizeTypeName(mn)) && IsPlausibleMethodName(mn))
                                    {
                                        Add(cand, mn, null, $"{declType}.{declMethod} ({calleeDecl})");
                                        break;
                                    }
                                }
                                break;
                            }
                        }
                        recentStrings.Clear();
                        recentTypes.Clear();
                        continue;
                    }

                    // Case B: Direct Patch / PatchPrefix / PatchPostfix / GetMethod / AccessTools.Method calls
                    bool isPatchOrResolveCall =
                        calleeName.StartsWith("Patch", StringComparison.Ordinal) ||
                        calleeName.StartsWith("TryPatch", StringComparison.Ordinal) ||
                        calleeName == "GetMethod" ||
                        (calleeDecl != null && calleeDecl.Contains("AccessTools", StringComparison.Ordinal) && calleeName == "Method");

                    if (isPatchOrResolveCall)
                    {
                        // Match the nearest preceding generated IL2CPP type that actually declares a following method name
                        // in typeMethods (so trailing typeof(ReturnType) args like ProjectileData + "AfterGetProjectileData"
                        // or expectedReturnType: typeof(EntityRef) never shadow the true target type).
                        string targetType = null;
                        string methodStr = null;
                        for (int k = recentTypes.Count - 1; k >= 0 && opSeq - recentTypes[k].Idx <= 25; --k)
                        {
                            string normCand = NormalizeTypeName(recentTypes[k].TypeName);
                            if (!knownTypes.Contains(normCand)) continue;
                            int candIdx = recentTypes[k].Idx;
                            string candMethod = null;
                            for (int m = recentStrings.Count - 1; m >= 0 && recentStrings[m].Idx > candIdx; --m)
                            {
                                string s = recentStrings[m].Value;
                                if (IsPlausibleMethodName(s) && typeMethods.ContainsKey((normCand, s)))
                                {
                                    // Prefer the earliest declared method name on normCand right after targetType
                                    // (method name comes before prefix/postfix handler names!).
                                    candMethod = s;
                                }
                            }
                            if (candMethod != null)
                            {
                                targetType = normCand;
                                methodStr = candMethod;
                                break;
                            }
                        }
                        if (targetType != null && methodStr != null)
                        {
                            string[] argTypes = (opSeq - lastArgArrayIdx <= 20) ? lastCompletedArgTypes : null;
                            Add(targetType, methodStr, argTypes, $"{declType}.{declMethod} -> {calleeName}");
                        }
                        recentStrings.Clear();
                        recentTypes.Clear();
                        lastCompletedArgTypes = null;
                    }
                }
            }
        }
    }

    return results;
}

static List<string> FindBannedGenericsInTypePrefix(
    PEReader pe, MetadataReader r, Names p, string typeNameContains, HashSet<string> bannedEntityRefExtMethods)
{
    var found = new List<string>();
    foreach (var th in r.TypeDefinitions)
    {
        string tn = p.GetTypeFromDefinition(r, th, 0);
        if (!tn.Contains(typeNameContains, StringComparison.Ordinal)) continue;
        var td = r.GetTypeDefinition(th);
        foreach (var mh in td.GetMethods())
        {
            var md = r.GetMethodDefinition(mh);
            if (md.RelativeVirtualAddress == 0) continue;
            byte[] il;
            try { il = pe.GetMethodBody(md.RelativeVirtualAddress).GetILBytes(); }
            catch { continue; }
            foreach (var op in DecodeIlTokens(il))
            {
                if (op.Opcode is not (0x28 or 0x6F)) continue;
                int table = (op.Token >> 24) & 0xFF;
                int rid = op.Token & 0x00FFFFFF;
                if (table != 0x2B || rid == 0) continue; // MethodSpec (generic method instantiation)
                var ms = r.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(rid));
                if (ms.Method.Kind != HandleKind.MemberReference) continue;
                var mr = r.GetMemberReference((MemberReferenceHandle)ms.Method);
                string parent = ResolveMemberParent(r, p, mr.Parent, out _, out _);
                string mname = r.GetString(mr.Name);
                if (parent == "Il2CppQuantum.EntityRefExtensions" && bannedEntityRefExtMethods.Contains(mname))
                    found.Add($"{tn}.{r.GetString(md.Name)} -> {parent}.{mname}<...>");
                else if ((parent == "Il2CppQuantum.Frame" || parent == "Il2CppQuantum.Core.FrameBase") &&
                         (mname == "GetComponentIterator" || mname == "FindAsset"))
                    found.Add($"{tn}.{r.GetString(md.Name)} -> {parent}.{mname}<...>");
            }
        }
    }
    return found;
}

static bool IsPlausibleMethodName(string s)
{
    if (string.IsNullOrEmpty(s) || s.Length > 128) return false;
    if (s.Contains(' ') || s.Contains('/') || s.Contains('\\') || s.Contains(':')) return false;
    return true;
}

static List<(int Offset, byte Opcode, int Token)> DecodeIlTokens(byte[] il)
{
    // Minimal exact CIL instruction length decoder so we never misinterpret operand bytes as opcodes!
    var result = new List<(int, byte, int)>();
    int pos = 0;
    while (pos < il.Length)
    {
        int start = pos;
        byte op = il[pos++];
        if (op == 0xFE)
        {
            if (pos >= il.Length) break;
            byte op2 = il[pos++];
            // 2-byte opcodes: operand sizes
            int len2 = op2 switch
            {
                0x06 or 0x07 or 0x15 or 0x16 or 0x1C => 4, // ldftn, ldvirtftn, initobj, constrained, sizeof
                0x09 or 0x0A or 0x0B or 0x0C or 0x0D or 0x0E => 2, // ldarg, ldarga, starg, ldloc, ldloca, stloc
                0x12 => 1, // unaligned.
                _ => 0,
            };
            pos += len2;
            continue;
        }

        // Single-byte opcode operand sizes
        switch (op)
        {
            case 0x28: // call
            case 0x29: // calli
            case 0x6F: // callvirt
            case 0x70: // cpobj
            case 0x71: // ldobj
            case 0x72: // ldstr
            case 0x73: // newobj
            case 0x74: // castclass
            case 0x75: // isinst
            case 0x79: // unbox
            case 0x7B: // ldfld
            case 0x7C: // ldflda
            case 0x7D: // stfld
            case 0x7E: // ldsfld
            case 0x7F: // ldsflda
            case 0x80: // stsfld
            case 0x81: // stobj
            case 0x8C: // box
            case 0x8D: // newarr
            case 0x8F: // ldelema
            case 0xA3: // ldelem
            case 0xA4: // stelem
            case 0xA5: // unbox.any
            case 0xC2: // refanyval
            case 0xC6: // mkrefany
            case 0xD0: // ldtoken
                if (pos + 4 <= il.Length)
                {
                    int tok = BitConverter.ToInt32(il, pos);
                    if (op is 0xD0 or 0x72 or 0x7E or 0x8D or 0x28 or 0x6F or 0x73)
                        result.Add((start, op, tok));
                }
                pos += 4;
                break;

            case 0x16: case 0x17: case 0x18: case 0x19:
            case 0x1A: case 0x1B: case 0x1C: case 0x1D: case 0x1E: // ldc.i4.0..ldc.i4.8
                result.Add((start, 0x20, op - 0x16));
                break;

            case 0xA2: // stelem.ref
                result.Add((start, 0xA2, 0));
                break;

            case 0x20: // ldc.i4
                if (pos + 4 <= il.Length)
                    result.Add((start, 0x20, BitConverter.ToInt32(il, pos)));
                pos += 4;
                break;

            case 0x22: // ldc.r4
            case 0x38: case 0x39: case 0x3A: case 0x3B: case 0x3C:
            case 0x3D: case 0x3E: case 0x3F: case 0x40: case 0x41:
            case 0x42: case 0x43: case 0x44: // br..blt.un
            case 0xDD: // leave
                pos += 4;
                break;

            case 0x21: // ldc.i8
            case 0x23: // ldc.r8
                pos += 8;
                break;

            case 0x1F: // ldc.i4.s
                if (pos < il.Length)
                    result.Add((start, 0x20, (sbyte)il[pos]));
                pos += 1;
                break;

            case 0x0E: case 0x0F: case 0x10: case 0x11: case 0x12: case 0x13: // ldarg.s..stloc.s
            case 0x2B: case 0x2C: case 0x2D: case 0x2E: case 0x2F:
            case 0x30: case 0x31: case 0x32: case 0x33: case 0x34:
            case 0x35: case 0x36: case 0x37: // br.s..blt.un.s
            case 0xDE: // leave.s
                pos += 1;
                break;

            case 0x45: // switch
                if (pos + 4 <= il.Length)
                {
                    uint count = BitConverter.ToUInt32(il, pos);
                    pos += 4 + (int)(count * 4);
                }
                else pos = il.Length;
                break;

            default:
                break;
        }
    }
    return result;
}

static string ResolveTokenToTypeName(MetadataReader r, Names p, int token)
{
    int table = (token >> 24) & 0xFF;
    int rid = token & 0x00FFFFFF;
    if (rid == 0) return null;
    try
    {
        return table switch
        {
            0x01 => p.GetTypeFromReference(r, MetadataTokens.TypeReferenceHandle(rid), 0),
            0x02 => p.GetTypeFromDefinition(r, MetadataTokens.TypeDefinitionHandle(rid), 0),
            0x1B => StripGenericArgs(p.GetTypeFromSpecification(r, null, MetadataTokens.TypeSpecificationHandle(rid), 0)),
            _ => null,
        };
    }
    catch { return null; }
}

static string ResolveCalleeName(MetadataReader r, Names p, int token, out string methodName)
{
    methodName = null;
    int table = (token >> 24) & 0xFF;
    int rid = token & 0x00FFFFFF;
    if (rid == 0) return null;
    try
    {
        if (table == 0x06) // MethodDef
        {
            var md = r.GetMethodDefinition(MetadataTokens.MethodDefinitionHandle(rid));
            methodName = r.GetString(md.Name);
            return p.GetTypeFromDefinition(r, md.GetDeclaringType(), 0);
        }
        if (table == 0x0A) // MemberRef
        {
            var mr = r.GetMemberReference(MetadataTokens.MemberReferenceHandle(rid));
            methodName = r.GetString(mr.Name);
            return ResolveMemberParent(r, p, mr.Parent, out _, out _);
        }
        if (table == 0x2B) // MethodSpec
        {
            var ms = r.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(rid));
            return ResolveCalleeName(r, p, MetadataTokens.GetToken(ms.Method), out methodName);
        }
    }
    catch { }
    return null;
}

static string GetConstructorDeclaringTypeName(MetadataReader r, Names p, EntityHandle ctor)
{
    if (ctor.Kind == HandleKind.MemberReference)
    {
        var mr = r.GetMemberReference((MemberReferenceHandle)ctor);
        return ResolveMemberParent(r, p, mr.Parent, out _, out _);
    }
    if (ctor.Kind == HandleKind.MethodDefinition)
    {
        var md = r.GetMethodDefinition((MethodDefinitionHandle)ctor);
        return p.GetTypeFromDefinition(r, md.GetDeclaringType(), 0);
    }
    return null;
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
    for (int i = 0; i + 4 < il.Length; ++i)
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

static bool? LookupStub(Dictionary<(string Type, string Method, string Return, string Args), bool> stubs,
    Dictionary<string, string> bases, string startType, string method, string ret, string args, bool isGenericParent)
{
    string cur = startType;
    for (int depth = 0; cur != null && depth < 16; ++depth)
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

readonly record struct GeneratedMethodEntry(string Asm, uint Token, string Return, string[] Args, bool IsStatic);
readonly record struct HookTargetRef(string TargetType, string MethodName, string[] ArgTypes, string Source);

sealed class Names : ISignatureTypeProvider<string, object>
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

    public string GetTypeFromSpecification(MetadataReader r, object _, TypeSpecificationHandle h, byte __) =>
        r.GetTypeSpecification(h).DecodeSignature(this, null);
    public string GetSZArrayType(string e) => e + "[]";
    public string GetArrayType(string e, ArrayShape s) => e + "[,]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetPointerType(string e) => e + "*";
    public string GetPinnedType(string e) => e;
    public string GetModifiedType(string m, string u, bool _) => u;
    public string GetFunctionPointerType(MethodSignature<string> s) => "fn*";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => $"{g}<{string.Join(",", a)}>";
    public string GetGenericMethodParameter(object _, int i) => $"!!{i}";
    public string GetGenericTypeParameter(object _, int i) => $"!{i}";
}
