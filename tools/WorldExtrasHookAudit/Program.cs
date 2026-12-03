using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using WorldExtras;

// Metadata only: never loads an inspected game or plugin assembly.
// args: <vendor/generated dir> <built NRFWWorldExtras.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: WorldExtrasHookAudit <vendor/generated dir> <NRFWWorldExtras.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginPath = args[1];

var sigProvider = new SigNames();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var fieldLayouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var enumValues = new Dictionary<(string Type, string Field), int>();
var types = new HashSet<string>();

const string Q = "Il2CppQuantum.";
const string F = "Il2CppMoon.Forsaken.";
const string Arrays = "Il2CppInterop.Runtime.InteropTypes.Arrays.";
const string Collections = "Il2CppSystem.Collections.Generic.";
const string FP = "Il2CppPhoton.Deterministic.FP";
const string SimCfg = Q + "SimulationConfig";
const string WhisperCfg = SimCfg + "+WhisperUpgradesConfig";
const string WhisperTier = WhisperCfg + "+WhisperFeatureTier";
const string WhisperRest = WhisperCfg + "+WhisperRestEffects";

var checkedLayouts = new[]
{
    (Type: Q + "CerimWhisperInstanceData", Field: "Level", FieldType: "System.Int32", Offset: 0x00),
    (Type: Q + "CerimWhisperInstanceData", Field: "UnlockedFeatures", FieldType: Q + "WhisperFeatureUpgrades", Offset: 0x04),
    (Type: Q + "CerimWhisperInstanceData", Field: "FirstInteractingPlayer", FieldType: Q + "EntityRef", Offset: 0x08),
    (Type: Q + "CerimWhisperInstanceData", Field: "CurrentLevelExp", FieldType: FP, Offset: 0x10),
    (Type: Q + "WhisperUpgradeContributedItem", Field: "Count", FieldType: "System.Int32", Offset: 0x00),
    (Type: Q + "WhisperUpgradeContributedItem", Field: "Item", FieldType: Q + "AssetRefHeroItemData", Offset: 0x08),
    (Type: Q + "WhisperUpgradeContributedItem", Field: "ItemRef", FieldType: Q + "EntityRef", Offset: 0x10),
    (Type: Q + "AssetRefHeroItemData", Field: "Id", FieldType: Q + "AssetGuid", Offset: 0x00),
    (Type: Q + "AssetGuid", Field: "Value", FieldType: "System.Int64", Offset: 0x00),
    (Type: Q + "EntityRef", Field: "Raw", FieldType: "System.UInt64", Offset: 0x00),
    (Type: FP, Field: "RawValue", FieldType: "System.Int64", Offset: 0x00),
};
var layoutLookup = checkedLayouts.ToLookup(x => x.Type);

var checkedEnums = new[]
{
    (Type: Q + "WhisperFeatureUpgrades", Field: "Heal", Value: WorldExtrasPolicy.FeatureHeal),
    (Type: Q + "WhisperFeatureUpgrades", Field: "FastTravelPoint", Value: WorldExtrasPolicy.FeatureFastTravelPoint),
    (Type: Q + "WhisperFeatureUpgrades", Field: "FocusHeal", Value: WorldExtrasPolicy.FeatureFocusHeal),
    (Type: Q + "WhisperFeatureUpgrades", Field: "StaminaBuff", Value: WorldExtrasPolicy.FeatureStaminaBuff),
    (Type: Q + "WhisperFeatureUpgrades", Field: "RepairGear", Value: WorldExtrasPolicy.FeatureRepairGear),
    (Type: Q + "WhisperFeatureUpgrades", Field: "DamageBuff", Value: WorldExtrasPolicy.FeatureDamageBuff),
    (Type: F + "CompendiumCategory", Field: "Tutorials", Value: WorldExtrasPolicy.CompendiumCategoryTutorials),
    (Type: F + "CompendiumCategory", Field: "Characters", Value: WorldExtrasPolicy.CompendiumCategoryCharacters),
    (Type: F + "CompendiumCategory", Field: "Bestiary", Value: WorldExtrasPolicy.CompendiumCategoryBestiary),
    (Type: F + "CompendiumItemCategory", Field: "Rune", Value: 6),
    (Type: F + "CompendiumItemCategory", Field: "UtilityRune", Value: 9),
    (Type: F + "CompendiumCategory", Field: "Items", Value: WorldExtrasPolicy.CompendiumCategoryItems),
    (Type: F + "CompendiumCategory", Field: "Archives", Value: WorldExtrasPolicy.CompendiumCategoryArchives),
};
var enumTypesToInspect = new HashSet<string>(checkedEnums.Select(e => e.Type));

string[] assemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cpp__forsaken",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
};

foreach (string asm in assemblies)
{
    string dllPath = Path.Combine(generatedDir, asm + ".dll");
    using var fs = File.OpenRead(dllPath);
    using var pe = new PEReader(fs);
    var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        string tn = sigProvider.GetTypeFromDefinition(r, th, 0);
        types.Add(tn);
        var td = r.GetTypeDefinition(th);
        foreach (var mh in td.GetMethods())
        {
            var m = r.GetMethodDefinition(mh);
            var sg = m.DecodeSignature(sigProvider, (object)null);
            methods.Add((tn, r.GetString(m.Name), sg.ReturnType, sg.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(MethodAttributes.Static)));
        }

        if (enumTypesToInspect.Contains(tn))
        {
            foreach (var fh in td.GetFields())
            {
                var field = r.GetFieldDefinition(fh);
                var dv = field.GetDefaultValue();
                if (!dv.IsNil)
                {
                    var c = r.GetConstant(dv);
                    if (c.TypeCode == ConstantTypeCode.Int32)
                        enumValues[(tn, r.GetString(field.Name))] = r.GetBlobReader(c.Value).ReadInt32();
                }
            }
        }

        foreach (var candidate in layoutLookup[tn])
        {
            foreach (var fh in td.GetFields())
            {
                var field = r.GetFieldDefinition(fh);
                if (r.GetString(field.Name) == candidate.Field)
                    fieldLayouts.Add((tn, candidate.Field, field.DecodeSignature(sigProvider, (object)null), field.GetOffset()));
            }
        }
    }
}

int failures = 0;
void Check(bool ok, string label)
{
    Console.WriteLine((ok ? "PASS: " : "FAIL: ") + label);
    if (!ok) failures++;
}

// 1. Audit every Harmony hook target declared in WorldExtrasPolicy.Hooks
Check(WorldExtrasPolicy.Hooks.Length == 8, "8 declared Harmony hooks in WorldExtrasPolicy");
foreach (var h in WorldExtrasPolicy.Hooks)
{
    int matches = methods.Count(m =>
        m.Type == h.Type &&
        m.Method == h.Method &&
        m.Return == h.Return &&
        m.Static == h.Static &&
        m.Args.SequenceEqual(h.Args));
    Check(matches == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} static={h.Static} unique");
}

// 2. Audit every native struct field offset accessed by unsafe code
foreach (var f in checkedLayouts)
{
    Check(fieldLayouts.Contains(f), $"layout {f.Type}.{f.Field} ({f.FieldType}) @ 0x{f.Offset:X}");
}

// 3. Audit every enum constant mirrored in WorldExtrasPolicy
foreach (var e in checkedEnums)
{
    Check(enumValues.TryGetValue((e.Type, e.Field), out int actual) && actual == e.Value,
        $"enum {e.Type}.{e.Field} == {e.Value}");
}

// 4. Audit every game API call used by WhisperUpgradesModule and ItemCompendiumModule
var apiCalls = new (string Type, string Name, string Return, bool Static, string[] Args)[]
{
    (SimCfg, "set_WhisperUpgrades", "Void", false, new[] { WhisperCfg }),
    (WhisperCfg, ".ctor", "Void", false, Array.Empty<string>()),
    (WhisperCfg, "set_RestEffects", "Void", false, new[] { Collections + "List`1<" + WhisperRest + ">" }),
    (WhisperCfg, "get_GlobalItemValueMultiplier", FP, false, Array.Empty<string>()),
    (WhisperCfg, "set_GlobalItemValueMultiplier", "Void", false, new[] { FP }),
    ("Il2CppPhoton.Deterministic.DeterministicFrame", "get_IsVerified", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase", "get_Pointer", "System.IntPtr", false, Array.Empty<string>()),
    (SimCfg, "get_WhisperUpgrades", WhisperCfg, false, Array.Empty<string>()),
    (WhisperCfg, "get_ItemValueExpPerLevel", Arrays + "Il2CppStructArray`1<" + FP + ">", false, Array.Empty<string>()),
    (WhisperCfg, "set_ItemValueExpPerLevel", "Void", false, new[] { Arrays + "Il2CppStructArray`1<" + FP + ">" }),
    (WhisperCfg, "get_FeatureTiers", Collections + "List`1<" + WhisperTier + ">", false, Array.Empty<string>()),
    (WhisperCfg, "set_FeatureTiers", "Void", false, new[] { Collections + "List`1<" + WhisperTier + ">" }),
    (WhisperCfg, "get_RestEffects", Collections + "List`1<" + WhisperRest + ">", false, Array.Empty<string>()),
    (WhisperTier, ".ctor", "Void", false, Array.Empty<string>()),
    (WhisperTier, "get_AvailableAtWhisperLevel", "System.Int32", false, Array.Empty<string>()),
    (WhisperTier, "set_AvailableAtWhisperLevel", "Void", false, new[] { "System.Int32" }),
    (WhisperTier, "get_FeaturesAvailableInTier", Arrays + "Il2CppStructArray`1<" + Q + "WhisperFeatureUpgrades>", false, Array.Empty<string>()),
    (WhisperTier, "set_FeaturesAvailableInTier", "Void", false, new[] { Arrays + "Il2CppStructArray`1<" + Q + "WhisperFeatureUpgrades>" }),
    (WhisperRest, "get_Upgrade", Q + "WhisperFeatureUpgrades", false, Array.Empty<string>()),
    (WhisperRest, "get_Payloads", Arrays + "Il2CppReferenceArray`1<" + Q + "PayloadData>", false, Array.Empty<string>()),
    (Q + "Frame", "get_Game", Q + "MoonQuantumGame", false, Array.Empty<string>()),
    (Q + "Frame", "get_SimulationConfig", SimCfg, false, Array.Empty<string>()),
    (Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", false, Array.Empty<string>()),
    (Q + "CerimWhisperAPI", "GetExpValueForItem", FP, true, new[] { Q + "Frame", Q + "HeroItemData" }),
    (Q + "CerimWhisperAPI", "IsPrimaryWhisper", "System.Boolean", true, new[] { Q + "Frame", Q + "EntityRef" }),
    (Q + "CerimWhisperData+EcsPersistentData", "get_Level", "System.Int32", false, Array.Empty<string>()),
    (Q + "CerimWhisperData+EcsPersistentData", "set_Level", "Void", false, new[] { "System.Int32" }),
    (Q + "CerimWhisperData+EcsPersistentData", "get_UnlockedFeatures", Q + "WhisperFeatureUpgrades", false, Array.Empty<string>()),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_Active", "Il2CppMoon.TheLoop.ViewFrame", true, Array.Empty<string>()),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_IsDisposed", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.TheLoop.ViewFrame", "GetQtn", Q + "Frame", false, Array.Empty<string>()),
    (F + "WhisperUpgradeScreen", "get_FeatureLocalizations", F + "WhisperUpgradeScreen+WhisperFeatureLocalizations", false, Array.Empty<string>()),
    (F + "WhisperUpgradeScreen+WhisperFeatureLocalizations", "get_m_featureLocalizations",
        Collections + "List`1<" + F + "WhisperUpgradeScreen+WhisperFeatureLocalizations+WhisperFeatureLocalizationEntry>", false, Array.Empty<string>()),
    (F + "WhisperUpgradeScreen+WhisperFeatureLocalizations+WhisperFeatureLocalizationEntry", "get_FeatureFlag", Q + "WhisperFeatureUpgrades", false, Array.Empty<string>()),
    (F + "WhisperUpgradeScreen+WhisperFeatureLocalizations+WhisperFeatureLocalizationEntry", "get_Localization", F + "LocalizedMessage", false, Array.Empty<string>()),
    (F + "WhisperUpgradeScreen+WhisperFeatureLocalizations+WhisperFeatureLocalizationEntry", "get_Icon", "UnityEngine.Sprite", false, Array.Empty<string>()),
    (F + "CompendiumCollectionController`2", "get_CollectionViewData",
        F + "CompendiumCollectionController`2+CompendiumCollectionViewDataMap<!0,!1>", false, Array.Empty<string>()),
    (Collections + "Dictionary`2", "ContainsKey", "System.Boolean", false, new[] { "!0" }),
    (Collections + "Dictionary`2", "get_Item", "!1", false, new[] { "!0" }),
    (Collections + "Dictionary`2", "Remove", "System.Boolean", false, new[] { "!0" }),
    (F + "CompendiumCollectionViewData", "get_Title", F + "LocalizedMessage", false, Array.Empty<string>()),
    (F + "CompendiumCollectionViewData", "get_Description", F + "LocalizedMessage", false, Array.Empty<string>()),
    (F + "CompendiumCollectionViewData", "get_ExecuteEntryButtonLabel", F + "LocalizedMessage", false, Array.Empty<string>()),
    (F + "CompendiumCollectionViewData", "get_Icon", "UnityEngine.Sprite", false, Array.Empty<string>()),
    (F + "CompendiumCollectionViewData", "get_Background", "UnityEngine.Sprite", false, Array.Empty<string>()),
    (F + "CompendiumCollectionViewData", "get_SortOrder", "System.Int32", false, Array.Empty<string>()),
    (F + "CompendiumCollectionViewData", "get_Layout", F + "CollectionLayout", false, Array.Empty<string>()),
    (F + "CompendiumCollectionViewData", "get_LayoutFlags", F + "CollectionLayoutFlags", false, Array.Empty<string>()),
    ("Il2CppInterop.Runtime.IL2CPP", "il2cpp_class_is_valuetype", "System.Boolean", true, new[] { "System.IntPtr" }),
    ("Il2CppInterop.Runtime.IL2CPP", "il2cpp_object_get_class", "System.IntPtr", true, new[] { "System.IntPtr" }),
    ("Il2CppInterop.Runtime.IL2CPP", "il2cpp_class_instance_size", "System.Int32", true, new[] { "System.IntPtr" }),
    ("Il2CppInterop.Runtime.IL2CPP", "GetIl2CppField", "System.IntPtr", true, new[] { "System.IntPtr", "System.String" }),
    ("Il2CppInterop.Runtime.IL2CPP", "il2cpp_field_get_offset", "System.UInt32", true, new[] { "System.IntPtr" }),
    ("Il2CppInterop.Runtime.IL2CPP", "il2cpp_object_unbox", "System.IntPtr", true, new[] { "System.IntPtr" }),
    ("Il2CppInterop.Runtime.IL2CPP", "il2cpp_class_get_parent", "System.IntPtr", true, new[] { "System.IntPtr" }),
    ("Il2CppInterop.Runtime.IL2CPP", "il2cpp_class_get_method_from_name", "System.IntPtr", true, new[] { "System.IntPtr", "System.String", "System.Int32" }),
    ("Il2CppInterop.Runtime.IL2CPP", "il2cpp_method_get_name", "System.IntPtr", true, new[] { "System.IntPtr" }),
    ("Il2CppInterop.Runtime.IL2CPP", "il2cpp_method_get_param_count", "System.UInt32", true, new[] { "System.IntPtr" }),
    ("Il2CppInterop.Runtime.IL2CPP", "il2cpp_runtime_invoke", "System.IntPtr", true, new[] { "System.IntPtr", "System.IntPtr", "Void**", "System.IntPtr&" }),
    ("Il2CppInterop.Runtime.Il2CppException", "RaiseExceptionIfNecessary", "Void", true, new[] { "System.IntPtr" }),
    ("Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase", "TryCast", "!!0", false, Array.Empty<string>()),
    (F + "CompendiumCategoryButton", "get_Category", F + "CompendiumCategory", false, Array.Empty<string>()),
    (F + "CompendiumCategoryButton", "get_CollectionController", F + "CompendiumCollectionControllerBase", false, Array.Empty<string>()),
    (F + "CompendiumScreen", "get_CategoriesContainer", F + "CompendiumCategoriesContainer", false, Array.Empty<string>()),
    (F + "CompendiumCategoriesContainer", "get_m_categoryButtons",
        Collections + "Dictionary`2<" + F + "CompendiumCategory," + F + "CompendiumCategoryButton>", false, Array.Empty<string>()),
    ("UnityEngine.Component", "get_gameObject", "UnityEngine.GameObject", false, Array.Empty<string>()),
    ("UnityEngine.GameObject", "GetComponentsInChildren", Arrays + "Il2CppArrayBase`1<!!0>", false, new[] { "System.Boolean" }),
    ("UnityEngine.GameObject", "get_activeSelf", "System.Boolean", false, Array.Empty<string>()),
    ("UnityEngine.GameObject", "SetActive", "Void", false, new[] { "System.Boolean" }),
};

foreach (var c in apiCalls)
{
    int matches = methods.Count(m =>
        m.Type == c.Type &&
        m.Method == c.Name &&
        m.Return == c.Return &&
        m.Static == c.Static &&
        m.Args.SequenceEqual(c.Args));
    Check(matches == 1, $"api {c.Type}.{c.Name}({string.Join(", ", c.Args)}) -> {c.Return}");
}

// 5. Audit the built NRFWWorldExtras.dll PE metadata (no loading)
Check(File.Exists(pluginPath), "built plugin exists: " + Path.GetFileName(pluginPath));
if (File.Exists(pluginPath))
{
    using var pfs = File.OpenRead(pluginPath);
    using var ppe = new PEReader(pfs);
    var pr = ppe.GetMetadataReader();
    var asmDef = pr.GetAssemblyDefinition();
    string asmName = pr.GetString(asmDef.Name);
    Check(asmName == "NRFWWorldExtras", "AssemblyName == NRFWWorldExtras (got " + asmName + ")");

    var pluginTypes = new HashSet<string>();
    foreach (var th in pr.TypeDefinitions)
        pluginTypes.Add(sigProvider.GetTypeFromDefinition(pr, th, 0));

    foreach (string expectedType in new[]
    {
        "WorldExtras.WorldExtrasMod",
        "WorldExtras.WorldExtrasPolicy",
        "WorldExtras.WorldExtrasBuildGuard",
        "WorldExtras.WhisperUpgradesModule",
        "WorldExtras.ItemCompendiumModule",
    })
        Check(pluginTypes.Contains(expectedType), "plugin defines " + expectedType);

    var asmRefs = new HashSet<string>();
    foreach (var arh in pr.AssemblyReferences)
        asmRefs.Add(pr.GetString(pr.GetAssemblyReference(arh).Name));

    Check(!asmRefs.Contains("CrucibleUnlock"), "NRFWWorldExtras is standalone (does not depend on CrucibleUnlock)");
    Check(!asmRefs.Contains("NRFWNecromancy"), "NRFWWorldExtras is standalone (does not depend on NRFWNecromancy)");
    Check(asmRefs.Contains("MelonLoader"), "NRFWWorldExtras references MelonLoader");
    Check(asmRefs.Contains("0Harmony"), "NRFWWorldExtras references 0Harmony");

    // 6. Full IL-body unstripping-stub scan + banned-generic EntityRefExtensions/Frame check.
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
            string tn = sigProvider.GetTypeFromDefinition(dr, th, 0);
            var td = dr.GetTypeDefinition(th);
            var bt = td.BaseType;
            if (!bt.IsNil)
            {
                string bn = bt.Kind == HandleKind.TypeDefinition
                    ? sigProvider.GetTypeFromDefinition(dr, (TypeDefinitionHandle)bt, 0)
                    : bt.Kind == HandleKind.TypeReference
                        ? sigProvider.GetTypeFromReference(dr, (TypeReferenceHandle)bt, 0)
                        : null;
                if (bn != null) interopBases[tn] = StripGenericArgs(bn);
            }
            foreach (var mh in td.GetMethods())
            {
                var md = dr.GetMethodDefinition(mh);
                var sg = md.DecodeSignature(sigProvider, null);
                interopStubs[(tn, dr.GetString(md.Name), sg.ReturnType, string.Join(",", sg.ParameterTypes))] =
                    HasUnstrippingFailedStub(dpe, dr, md);
            }
        }
    }

    int scannedInterop = 0;
    var foundStubs = new List<string>();
    var unresolvedInterop = new List<string>();
    var bannedDictStructWrites = new List<string>();
    foreach (var mrh in pr.MemberReferences)
    {
        var mr = pr.GetMemberReference(mrh);
        if (mr.GetKind() != MemberReferenceKind.Method) continue;
        string targetType = ResolveMemberParent(pr, sigProvider, mr.Parent, out string scopeAsm, out bool isGenericParent, out string fullGenericType);
        if (targetType == null || scopeAsm == null) continue;
        if (!scopeAsm.StartsWith("UnityEngine", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Unity.", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Il2Cpp", StringComparison.Ordinal))
            continue;
        string mName = pr.GetString(mr.Name);
        if (targetType == Collections + "Dictionary`2" &&
            fullGenericType != null &&
            fullGenericType.Contains("CompendiumCollectionViewData", StringComparison.Ordinal) &&
            mName is "Add" or "set_Item" or "TryAdd" or "TryInsert")
        {
            bannedDictStructWrites.Add($"{fullGenericType}.{mName}");
        }
        var sg = mr.DecodeMethodSignature(sigProvider, null);
        string argSig = string.Join(",", sg.ParameterTypes);
        bool? stubState = LookupStub(interopStubs, interopBases, targetType, mName, sg.ReturnType, argSig, isGenericParent);
        if (stubState is null) unresolvedInterop.Add($"{scopeAsm}!{targetType}.{mName}({argSig})->{sg.ReturnType}");
        else
        {
            scannedInterop++;
            if (stubState.Value) foundStubs.Add($"{scopeAsm}!{targetType}.{mName}({argSig})");
        }
    }

    var bannedGenerics = new List<string>();
    for (int i = 1; i <= pr.GetTableRowCount(TableIndex.MethodSpec); ++i)
    {
        var ms = pr.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(i));
        if (ms.Method.Kind != HandleKind.MemberReference) continue;
        var mr = pr.GetMemberReference((MemberReferenceHandle)ms.Method);
        string callee = pr.GetString(mr.Name);
        string parent = ResolveMemberParent(pr, sigProvider, mr.Parent, out _, out _, out _) ?? "";
        if ((parent == Q + "EntityRefExtensions" && callee is "Has" or "Get" or "GetData") ||
            ((parent == Q + "Frame" || parent == "Il2CppQuantum.Core.FrameBase") &&
             callee is "Has" or "Get" or "TryGet" or "TryGetPointer" or "GetComponentIterator" or "FindAsset"))
        {
            var typeArgs = ms.DecodeSignature(sigProvider, null);
            bannedGenerics.Add($"{parent}.{callee}<{string.Join(",", typeArgs)}>");
        }
    }

    Check(scannedInterop >= 30, $"IL unstripping-stub scan checked {scannedInterop} Unity/IL2CPP methods");
    Check(unresolvedInterop.Count == 0, "all referenced Unity/IL2CPP methods resolved" +
        (unresolvedInterop.Count > 0 ? ": " + string.Join("; ", unresolvedInterop.Take(5)) : ""));
    Check(foundStubs.Count == 0, "zero 'Method unstripping failed' stubs called" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));
    Check(bannedGenerics.Count == 0, "zero banned generic EntityRefExtensions/Frame calls" +
        (bannedGenerics.Count > 0 ? ": " + string.Join("; ", bannedGenerics) : ""));
    Check(bannedDictStructWrites.Count == 0, "zero proxy Dictionary<K, CompendiumCollectionViewData> Add/set_Item writes" +
        (bannedDictStructWrites.Count > 0 ? ": " + string.Join("; ", bannedDictStructWrites) : ""));
}

Console.WriteLine(failures == 0
    ? "PASS: WorldExtrasHookAudit completed with 0 failures."
    : $"FAIL: WorldExtrasHookAudit failed with {failures} error(s).");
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
static string ResolveMemberParent(MetadataReader r, SigNames p, EntityHandle parent, out string scopeAsm, out bool isGenericParent, out string fullGenericType)
{
    scopeAsm = null; isGenericParent = false; fullGenericType = null;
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
        fullGenericType = full;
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

sealed class SigNames : ISignatureTypeProvider<string, object>
{
    public string GetArrayType(string e, ArrayShape s) => e + "[]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => $"{g}<{string.Join(",", a)}>";
    public string GetGenericMethodParameter(object c, int i) => "!!" + i;
    public string GetGenericTypeParameter(object c, int i) => "!" + i;
    public string GetModifiedType(string m, string u, bool req) => u;
    public string GetPinnedType(string e) => e;
    public string GetPointerType(string e) => e + "*";
    public string GetSZArrayType(string e) => e + "[]";
    public string GetPrimitiveType(PrimitiveTypeCode code) => code switch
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
        PrimitiveTypeCode.IntPtr => "System.IntPtr",
        PrimitiveTypeCode.UIntPtr => "System.UIntPtr",
        PrimitiveTypeCode.Object => "System.Object",
        _ => code.ToString(),
    };

    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte raw)
    {
        var t = r.GetTypeDefinition(h);
        var parent = t.GetDeclaringType();
        string n = r.GetString(t.Name);
        if (!parent.IsNil) return GetTypeFromDefinition(r, parent, 0) + "+" + n;
        string ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? n : ns + "." + n;
    }

    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte raw)
    {
        var t = r.GetTypeReference(h);
        string n = r.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference)
            return GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + n;
        string ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? n : ns + "." + n;
    }

    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte raw)
        => r.GetTypeSpecification(h).DecodeSignature(this, c);
}
