using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using PvpArena;

// Pure System.Reflection.Metadata PE audit: never loads an inspected game or plugin assembly.
// args: <vendor/generated dir> <built NRFWPvpArena.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: PvpArenaHookAudit <vendor/generated dir> <built NRFWPvpArena.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginDll = args[1];

var sig = new TypeNameProvider();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool IsStatic)>();
var fieldOffsets = new Dictionary<(string Type, string Field), (string FieldType, int Offset)>();
var enumConsts = new Dictionary<(string Type, string Field), int>();

string[] assemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cpp__forsaken",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2Cppmoon.common",
    "Il2Cpp__moonCore",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
    "UnityEngine.IMGUIModule",
    "UnityEngine.UI"
};

foreach (string asm in assemblies)
{
    string fullPath = Path.Combine(generatedDir, asm + ".dll");
    using var fs = File.OpenRead(fullPath);
    using var pe = new PEReader(fs);
    var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        var td = r.GetTypeDefinition(th);
        string tn = sig.GetTypeFromDefinition(r, th, 0);

        foreach (var mh in td.GetMethods())
        {
            var m = r.GetMethodDefinition(mh);
            var decoded = m.DecodeSignature(sig, null);
            methods.Add((
                tn,
                r.GetString(m.Name),
                decoded.ReturnType,
                decoded.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(MethodAttributes.Static)));
        }

        foreach (var fh in td.GetFields())
        {
            var f = r.GetFieldDefinition(fh);
            string fn = r.GetString(f.Name);
            int off = f.GetOffset();
            if (off >= 0)
            {
                string ft = f.DecodeSignature(sig, null);
                fieldOffsets[(tn, fn)] = (ft, off);
            }
            var dv = f.GetDefaultValue();
            if (!dv.IsNil)
            {
                var c = r.GetConstant(dv);
                if (c.TypeCode == ConstantTypeCode.Int32)
                    enumConsts[(tn, fn)] = r.GetBlobReader(c.Value).ReadInt32();
            }
        }
    }
}

int failures = 0;
int passes = 0;
void Check(bool ok, string label)
{
    if (ok) { passes++; Console.WriteLine("PASS: " + label); }
    else { failures++; Console.WriteLine("FAIL: " + label); }
}

// 1. Audit every Harmony hook in PvpArenaPolicy.Hooks for unique exact signature.
Check(PvpArenaPolicy.Hooks.Length == 14, "14 Harmony hooks registered in PvpArenaPolicy.Hooks");
foreach (var h in PvpArenaPolicy.Hooks)
{
    int matches = methods.Count(m =>
        m.Type == h.Type &&
        m.Method == h.Method &&
        m.Return == h.Return &&
        m.IsStatic == h.IsStatic &&
        m.Args.SequenceEqual(h.Args));
    Check(matches == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} [static={h.IsStatic}] unique (matches={matches})");
}

// 2. Audit required runtime APIs invoked by NRFWPvpArena modules.
const string Q = "Il2CppQuantum.";
const string FP = "Il2CppPhoton.Deterministic.FP";
const string FP3 = "Il2CppPhoton.Deterministic.FPVector3";
const string Frame = Q + "Frame";
const string Entity = Q + "EntityRef";
const string CharRef = Q + "RuntimeCharacterReference";
const string Mask = Q + "CharacterMask";

var requiredApis = new (string Type, string Method, string Return, bool IsStatic, string[] Args)[]
{
    (Q + "DuelAPI", "GetActiveDuelCount", "System.Int32", true, new[] { Frame }),
    (Q + "DuelAPI", "AreDuelsEnabled", "System.Boolean", true, new[] { Frame }),
    (Q + "DuelArenaDirector", "GetActiveDuelCount", "System.Int32", false, new[] { Frame }),
    (Q + "DuelArenaDirectorStrategyData", "set_DuelsEnabled", "System.Void", false, new[] { "System.Boolean" }),
    (Q + "DuelArenaDirectorStrategyData", "set_AutoAcceptDuels", "System.Void", false, new[] { "System.Boolean" }),
    (Q + "DuelArenaDirectorStrategyData", "set_DuelRadius", "System.Void", false, new[] { FP }),
    (Q + "DuelArenaDirectorStrategyData", "set_CountdownDuration", "System.Void", false, new[] { FP }),
    (Q + "DuelArenaDirectorStrategyData", "set_DuelParryCooldown", "System.Void", false, new[] { FP }),
    (Q + "DuelArenaDirectorStrategyData", "set_StartingFocusValue", "System.Void", false, new[] { "System.Int32" }),
    (Q + "QuantumGame", "get_Session", "Il2CppPhoton.Deterministic.DeterministicSession", false, Array.Empty<string>()),
    ("Il2CppPhoton.Deterministic.DeterministicSession", "get_FrameVerified", "Il2CppPhoton.Deterministic.DeterministicFrame", false, Array.Empty<string>()),
    (Frame, "get_Game", Q + "MoonQuantumGame", false, Array.Empty<string>()),
    (Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", false, Array.Empty<string>()),
    (Frame, "GetPlayerHero", Entity, false, new[] { Q + "PlayerRef" }),
    (Q + "PlayerRef", "op_Implicit", Q + "PlayerRef", true, new[] { "System.Int32" }),
    (Q + "HeroItemData", "get_ThomasApproved", "System.Boolean", false, Array.Empty<string>()),
    (Q + "HeroItemData", "get_CanBeSold", "System.Boolean", false, Array.Empty<string>()),
    (Q + "HeroItemData", "get_CanBeDropped", "System.Boolean", false, Array.Empty<string>()),
    (Frame, "get_GameComponent", Q + "GameData*", false, Array.Empty<string>()),
    (Frame, "get_SimulationConfig", Q + "SimulationConfig", false, Array.Empty<string>()),
    (Q + "GameData", "HasFlag", "System.Boolean", false, new[] { Q + "MoonGameFlags" }),
    (Q + "GameData", "SetFlag", "System.Void", false, new[] { Q + "MoonGameFlags", "System.Boolean" }),
    (Q + "SimulationConfig+ArenaConfig", "set_TimeToStartFirstRound", "System.Void", false, new[] { FP }),
    (Q + "SimulationConfig+ArenaConfig", "set_TimeToStartSubsequentRound", "System.Void", false, new[] { FP }),
    (Q + "SimulationConfig+ArenaConfig", "set_TimeToStartRestart", "System.Void", false, new[] { FP }),
    (Q + "SimulationConfig+ArenaConfig", "set_TimeToStartEnd", "System.Void", false, new[] { FP }),
    (Q + "SimulationConfig+ArenaConfig", "set_TimeToAutoLeave", "System.Void", false, new[] { FP }),
    (Q + "MatchmakingPVPDirectorStrategyData", "set_BypassMatchmakingCheck", "System.Void", false, new[] { "System.Boolean" }),
    (Q + "MatchmakingPVPDirectorStrategyData", "set_OnlyRequireOneReadyRematch", "System.Void", false, new[] { "System.Boolean" }),
    (Q + "RoundBasedArenaDirectorStrategyData", "set_MinPlayersRequiredForMatch", "System.Void", false, new[] { "System.Int32" }),
    (Q + "RoundBasedArenaDirectorStrategyData", "set_RoundWinsNeededForVictory", "System.Void", false, new[] { "System.Int32" }),
    (Q + "RoundBasedArenaDirector", "InitializeState", "System.Void", false, new[] { Frame }),
    (Q + "RoundBasedArenaDirector", "StartMatch", "System.Int32", false, new[] { Frame, Mask }),
    (Q + "RoundBasedArenaDirector", "AbortMatch", "System.Void", false, new[] { Frame, "System.Int32" }),
    (Q + "RoundBasedArenaDirector", "HasActiveMatch", "System.Boolean", false, new[] { Frame }),
    (Q + "RoundBasedArenaDirector", "Update", "System.Void", false, new[] { Frame }),
    (Q + "SpawningAPI", "SpawnEntity", Entity, true, new[] { Frame, Q + "AssetRefNpcData", FP3, FP, Entity, Q + "EnemyDifficulty" }),
    (Q + "RuntimeCharacterDataAPI", "FindAllActiveCharacters", Mask, true, new[] { Frame }),
    (Q + "RuntimeCharacterDataAPI", "TryGetCharacterRef", "System.Boolean", true, new[] { Frame, Entity, CharRef + "&" }),
    (Q + "EntityRefExtensions", "Exists", "System.Boolean", true, new[] { Entity, Frame }),
    (Q + "EntityRefExtensions", "Destroy", "System.Void", true, new[] { Entity, Frame }),
    (Q + "HeroItemData", "set_ThomasApproved", "System.Void", false, new[] { "System.Boolean" }),
    (Q + "HeroItemData", "set_CanBeSold", "System.Void", false, new[] { "System.Boolean" }),
    (Q + "HeroItemData", "set_CanBeDropped", "System.Void", false, new[] { "System.Boolean" }),
    (Q + "HeroItemData", "set_BaseItemValue", "System.Void", false, new[] { "System.Int32" }),
    (Q + "VendorTableData", "get_Items", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.VendorTableData+VendorTableItem>", false, Array.Empty<string>()),
    (Q + "VendorTableData", "set_Items", "System.Void", false, new[] { "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.VendorTableData+VendorTableItem>" }),
    (Q + "VendorTableData+VendorTableItem", "get_Conditions", Q + "ConditionCollection", false, Array.Empty<string>()),
    (Q + "VendorTableData+VendorTableItem", "set_Conditions", "System.Void", false, new[] { Q + "ConditionCollection" }),
    (Q + "ConditionCollection", "get_HasGold", Q + "QuantumConditionHasGold", false, Array.Empty<string>()),
    (Q + "QuantumConditionHasGold", "get_Gold", "System.Int32", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.DuelUIHUD", "get_OpponentPortraitSlotCount", "System.Int32", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.MatchmakingArenaResultsScreen", "get_AllowRematch", "System.Boolean", false, Array.Empty<string>()),
    ("UnityEngine.Application", "get_isFocused", "System.Boolean", true, Array.Empty<string>()),
    ("UnityEngine.GUI", "Box", "System.Void", true, new[] { "UnityEngine.Rect", "System.String" }),
    ("UnityEngine.GUILayout", "Label", "System.Void", true, new[] { "System.String", "UnityEngine.GUILayoutOption[]" }),
    ("UnityEngine.GUILayout", "Button", "System.Boolean", true, new[] { "System.String", "UnityEngine.GUILayoutOption[]" }),
    ("UnityEngine.GUILayout", "Toggle", "System.Boolean", true, new[] { "System.Boolean", "System.String", "UnityEngine.GUILayoutOption[]" }),
    ("UnityEngine.GUILayout", "HorizontalSlider", "System.Single", true, new[] { "System.Single", "System.Single", "System.Single", "UnityEngine.GUILayoutOption[]" })
};

foreach (var api in requiredApis)
{
    int n = methods.Count(m =>
        m.Type == api.Type &&
        m.Method == api.Method &&
        m.Return == api.Return &&
        m.IsStatic == api.IsStatic &&
        m.Args.SequenceEqual(api.Args));
    Check(n == 1, $"api {api.Type}.{api.Method}({string.Join(", ", api.Args)}) -> {api.Return} unique");
}

// 3. Audit native explicit-layout struct field offsets & enum constants.
var expectedOffsets = new (string Type, string Field, string FieldType, int Offset)[]
{
    (Q + "GameData", "Flags", Q + "MoonGameFlags", 0x08),
    (Q + "TransformComponent", "RawPosition", FP3, 0x08),
    (Q + "AssetGuid", "Value", "System.Int64", 0x00),
    (Q + "EntityRef", "Raw", "System.UInt64", 0x00),
    (FP, "RawValue", "System.Int64", 0x00),
    (Q + "AssetRefHeroItemData", "Id", Q + "AssetGuid", 0x00),
    (Q + "AssetRefNpcData", "Id", Q + "AssetGuid", 0x00),
    (Q + "AssetRefFreeForAllPVPDirectorStrategyData", "Id", Q + "AssetGuid", 0x00),
    (Q + "AssetRefMatchmakingPVPDirectorStrategyData", "Id", Q + "AssetGuid", 0x00),
    (Q + "PersistentStackData", "Count", "System.Int32", 0x00),
    (Q + "PersistentDurabilityData", "Durability", "System.Int32", 0x00)
};

foreach (var f in expectedOffsets)
{
    bool ok = fieldOffsets.TryGetValue((f.Type, f.Field), out var actual) && actual.FieldType == f.FieldType && actual.Offset == f.Offset;
    Check(ok, $"layout {f.Type}.{f.Field} ({f.FieldType}) @ 0x{f.Offset:X}");
}

Check(enumConsts.TryGetValue((Q + "MoonGameFlags", "Pvp"), out int pvpConst) && pvpConst == 1, "enum MoonGameFlags.Pvp == 1");
Check(enumConsts.TryGetValue((Q + "MoonGameFlags", "FriendlyFire"), out int ffConst) && ffConst == 4, "enum MoonGameFlags.FriendlyFire == 4");

// 4. Audit built NRFWPvpArena.dll PE metadata (without loading it).
Check(File.Exists(pluginDll), "built plugin DLL exists");
if (File.Exists(pluginDll))
{
    using var pfs = File.OpenRead(pluginDll);
    using var ppe = new PEReader(pfs);
    var pr = ppe.GetMetadataReader();
    var asmDef = pr.GetAssemblyDefinition();
    string asmName = pr.GetString(asmDef.Name);
    Check(asmName == PvpArenaPolicy.AssemblyName, $"plugin AssemblyName == {PvpArenaPolicy.AssemblyName} (actual={asmName})");

    var asmRefs = pr.AssemblyReferences.Select(h => pr.GetString(pr.GetAssemblyReference(h).Name)).ToHashSet();
    Check(!asmRefs.Contains("UnityEngine.InputLegacyModule"), "plugin does not reference missing UnityEngine.InputLegacyModule");

    var memberRefs = pr.MemberReferences.Select(h => pr.GetString(pr.GetMemberReference(h).Name)).ToHashSet();
    Check(memberRefs.Contains("get_GameComponent") && !pr.MemberReferences.Select(pr.GetMemberReference).Any(m =>
        m.Parent.Kind == HandleKind.TypeReference && pr.GetString(pr.GetTypeReference((TypeReferenceHandle)m.Parent).Name) == "_globals_"),
        "plugin reads GameComponent directly and never calls a _globals_ wrapper member");
    Check(!memberRefs.Contains("TryGetPointer"), "plugin avoids IL2CPP-unsafe Frame.TryGetPointer");

    var simCallbacks = new HashSet<string> {
        "AfterCreateSystems", "AfterEndOfFrame", "AfterExecuteDuelCommand", "AfterStartDuelMatch", "AfterEndDuelWithWinner",
        "AfterTryGetPvpDamageScalarOverride", "BeforeFfaCharacterEngaged", "AfterFfaCharacterEngaged", "AfterFfaCharacterDisengaged",
        "BeforeTryRestockVendor", "BeforeMatchmakingUpdateNoActiveMatch", "BeforeGameDestroy", "OnUpdate", "OnGUI",
        "AfterMatchmakingResultsEnter", "AfterDuelHudSetVisible", "BeforeDuelHudSetTwoVTwo", "AfterDuelHudSetTwoVTwo"
    };
    foreach (var mh in pr.MethodDefinitions)
    {
        var m = pr.GetMethodDefinition(mh);
        if (!simCallbacks.Contains(pr.GetString(m.Name)) || sig.GetTypeFromDefinition(pr, m.GetDeclaringType(), 0) != "PvpArena.PvpArenaMod") continue;
        if (ppe.GetMethodBody(m.RelativeVirtualAddress).ExceptionRegions.Any(e => e.Kind == ExceptionRegionKind.Catch &&
            e.TryOffset == 0 && e.CatchType.Kind == HandleKind.TypeReference &&
            sig.GetTypeFromReference(pr, (TypeReferenceHandle)e.CatchType, 0) == "System.Exception")) simCallbacks.Remove(pr.GetString(m.Name));
    }
    Check(simCallbacks.Count == 0, "all simulation callbacks catch System.Exception from entry; missing: " + string.Join(", ", simCallbacks));

    var pluginTypes = pr.TypeDefinitions.Select(th => sig.GetTypeFromDefinition(pr, th, 0)).ToHashSet();
    Check(pluginTypes.Contains("PvpArena.PvpArenaMod"), "plugin defines PvpArena.PvpArenaMod");
    Check(pluginTypes.Contains("PvpArena.PvpArenaPolicy"), "plugin defines PvpArena.PvpArenaPolicy");
    Check(pluginTypes.Contains("PvpArena.PvpArenaBuildGuard"), "plugin defines PvpArena.PvpArenaBuildGuard");

    bool hasGitBranch = false, hasGitCommit = false, hasInfoVersion = false;
    foreach (var cah in asmDef.GetCustomAttributes())
    {
        var ca = pr.GetCustomAttribute(cah);
        string ctorType = "";
        if (ca.Constructor.Kind == HandleKind.MemberReference)
        {
            var mr = pr.GetMemberReference((MemberReferenceHandle)ca.Constructor);
            if (mr.Parent.Kind == HandleKind.TypeReference)
                ctorType = sig.GetTypeFromReference(pr, (TypeReferenceHandle)mr.Parent, 0);
        }
        var br = pr.GetBlobReader(ca.Value);
        if (br.RemainingBytes < 2 || br.ReadUInt16() != 1) continue;
        if (ctorType == "System.Reflection.AssemblyMetadataAttribute")
        {
            string k = br.ReadSerializedString() ?? "";
            string v = br.ReadSerializedString() ?? "";
            if (k == "GitBranch" && !string.IsNullOrEmpty(v)) hasGitBranch = true;
            if (k == "GitCommit" && !string.IsNullOrEmpty(v)) hasGitCommit = true;
        }
        else if (ctorType == "System.Reflection.AssemblyInformationalVersionAttribute")
        {
            string v = br.ReadSerializedString() ?? "";
            if (v.StartsWith(PvpArenaPolicy.Version, StringComparison.Ordinal)) hasInfoVersion = true;
        }
    }
    Check(hasInfoVersion, $"plugin InformationalVersion starts with {PvpArenaPolicy.Version}");
    Check(hasGitBranch && hasGitCommit, "plugin embeds GitBranch & GitCommit AssemblyMetadata");

    // 5. Verify scopeEntity resolution APIs, zero generic Frame/EntityRefExtensions Has/Get/TryGet, and 0 unstripping stubs.
    Check(methods.Count(m => m.Type == Q + "StreamingAPI" && m.Method == "FindScopeEntityForChunkContainingEntity" &&
        m.Return == Q + "EntityRef" && m.IsStatic && m.Args.SequenceEqual(new[] { Q + "Frame", Q + "EntityRef" })) == 1,
        "API Il2CppQuantum.StreamingAPI.FindScopeEntityForChunkContainingEntity(Frame, EntityRef) -> EntityRef");
    Check(methods.Count(m => m.Type == Q + "IntegrationAPI" && m.Method == "GetRootIntegrationGroup" &&
        m.Return == Q + "EntityRef" && m.IsStatic && m.Args.SequenceEqual(new[] { Q + "Frame" })) == 1,
        "API Il2CppQuantum.IntegrationAPI.GetRootIntegrationGroup(Frame) -> EntityRef");
    Check(memberRefs.Contains("FindScopeEntityForChunkContainingEntity") && memberRefs.Contains("GetRootIntegrationGroup"),
        "plugin resolves SpawnEntity scopeEntity via StreamingAPI + IntegrationAPI fallback");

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
            string tn = sig.GetTypeFromDefinition(dr, th, 0);
            var td = dr.GetTypeDefinition(th);
            var bt = td.BaseType;
            if (!bt.IsNil)
            {
                string bn = bt.Kind == HandleKind.TypeDefinition
                    ? sig.GetTypeFromDefinition(dr, (TypeDefinitionHandle)bt, 0)
                    : bt.Kind == HandleKind.TypeReference
                        ? sig.GetTypeFromReference(dr, (TypeReferenceHandle)bt, 0)
                        : null;
                if (bn != null) interopBases[tn] = StripGenericArgs(bn);
            }
            foreach (var mh in td.GetMethods())
            {
                var md = dr.GetMethodDefinition(mh);
                var sgm = md.DecodeSignature(sig, null);
                interopStubs[(tn, dr.GetString(md.Name), sgm.ReturnType, string.Join(",", sgm.ParameterTypes))] =
                    HasUnstrippingFailedStub(dpe, dr, md);
            }
        }
    }

    Check(interopStubs.TryGetValue(("UnityEngine.Transform", "SetParent", "System.Void", "UnityEngine.Transform,System.Boolean"), out bool knownStub) && knownStub,
        "IL unstripping-stub self-check detects UnityEngine.Transform.SetParent(Transform, bool)");

    int scannedInterop = 0;
    var foundStubs = new List<string>();
    var unresolvedInterop = new List<string>();
    foreach (var mrh in pr.MemberReferences)
    {
        var mr = pr.GetMemberReference(mrh);
        if (mr.GetKind() != MemberReferenceKind.Method) continue;
        string targetType = ResolveMemberParent(pr, sig, mr.Parent, out string scopeAsm, out bool isGenericParent);
        if (targetType == null || scopeAsm == null) continue;
        if (!scopeAsm.StartsWith("UnityEngine", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Unity.", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Il2Cpp", StringComparison.Ordinal))
            continue;
        string mName = pr.GetString(mr.Name);
        var sgm = mr.DecodeMethodSignature(sig, null);
        string argSig = string.Join(",", sgm.ParameterTypes);
        bool? stubState = LookupStub(interopStubs, interopBases, targetType, mName, sgm.ReturnType, argSig, isGenericParent);
        if (stubState is null) unresolvedInterop.Add($"{scopeAsm}!{targetType}.{mName}({argSig})->{sgm.ReturnType}");
        else
        {
            scannedInterop++;
            if (stubState.Value) foundStubs.Add($"{scopeAsm}!{targetType}.{mName}({argSig})");
        }
    }

    var genericEntityCalls = new List<string>();
    for (int i = 1; i <= pr.GetTableRowCount(TableIndex.MethodSpec); ++i)
    {
        var ms = pr.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(i));
        if (ms.Method.Kind != HandleKind.MemberReference) continue;
        var mr = pr.GetMemberReference((MemberReferenceHandle)ms.Method);
        string callee = pr.GetString(mr.Name);
        string parent = ResolveMemberParent(pr, sig, mr.Parent, out _, out _) ?? "";
        if ((parent == Q + "EntityRefExtensions" || parent == Q + "Frame" || parent == "Il2CppQuantum.Core.FrameBase") &&
            callee is "Has" or "Get" or "TryGet" or "TryGetPointer")
        {
            var typeArgs = ms.DecodeSignature(sig, null);
            genericEntityCalls.Add($"{parent}.{callee}<{string.Join(",", typeArgs)}>");
        }
    }

    Check(scannedInterop >= 50, $"IL unstripping-stub scan checked {scannedInterop} referenced Unity/IL2CPP methods");
    Check(unresolvedInterop.Count == 0, "all referenced Unity/IL2CPP methods resolved" +
        (unresolvedInterop.Count > 0 ? ": " + string.Join("; ", unresolvedInterop.Take(5)) : ""));
    Check(foundStubs.Count == 0, "compiled plugin calls zero 'Method unstripping failed' stubs" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));
    Check(genericEntityCalls.Count == 0, "compiled plugin has zero generic Frame/EntityRefExtensions Has/Get/TryGet calls" +
        (genericEntityCalls.Count > 0 ? ": " + string.Join("; ", genericEntityCalls) : ""));
}

Console.WriteLine($"PvpArenaHookAudit summary: passed={passes}, failed={failures}");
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
static string ResolveMemberParent(MetadataReader r, TypeNameProvider p, EntityHandle parent, out string scopeAsm, out bool isGenericParent)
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

sealed class TypeNameProvider : ISignatureTypeProvider<string, object>
{
    public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
    {
        PrimitiveTypeCode.Void => "System.Void",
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
        PrimitiveTypeCode.IntPtr => "System.IntPtr",
        PrimitiveTypeCode.UIntPtr => "System.UIntPtr",
        PrimitiveTypeCode.Object => "System.Object",
        PrimitiveTypeCode.Char => "System.Char",
        _ => typeCode.ToString()
    };

    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte raw)
    {
        var d = r.GetTypeDefinition(h);
        string name = r.GetString(d.Name);
        if (d.IsNested)
        {
            var decl = d.GetDeclaringType();
            if (!decl.IsNil) return GetTypeFromDefinition(r, decl, 0) + "+" + name;
        }
        string ns = r.GetString(d.Namespace);
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte raw)
    {
        var tr = r.GetTypeReference(h);
        string name = r.GetString(tr.Name);
        if (tr.ResolutionScope.Kind == HandleKind.TypeReference)
            return GetTypeFromReference(r, (TypeReferenceHandle)tr.ResolutionScope, 0) + "+" + name;
        string ns = r.GetString(tr.Namespace);
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    public string GetTypeFromSpecification(MetadataReader r, object ctx, TypeSpecificationHandle h, byte raw) =>
        r.GetTypeSpecification(h).DecodeSignature(this, ctx);
    public string GetSZArrayType(string el) => el + "[]";
    public string GetArrayType(string el, ArrayShape shape) => el + "[,]";
    public string GetByReferenceType(string el) => el + "&";
    public string GetPointerType(string el) => el + "*";
    public string GetPinnedType(string el) => el;
    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments) =>
        $"{genericType}<{string.Join(", ", typeArguments)}>";
    public string GetGenericMethodParameter(object ctx, int index) => $"!!{index}";
    public string GetGenericTypeParameter(object ctx, int index) => $"!{index}";
    public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
}
