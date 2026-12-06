using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

// Pure PE metadata audit (System.Reflection.Metadata only; never loads game or plugin assemblies).
// args: <vendor/generated dir> <built NRFWTownEconomy.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: TownEconomyHookAudit <vendor/generated dir> <NRFWTownEconomy.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginDll = args[1];
string quantumDll = Path.Combine(generatedDir, "Il2Cppmoon.quantum.forsaken.dll");
string engineDll = Path.Combine(generatedDir, "Il2CppQuantum.Engine.dll");
string detDll = Path.Combine(generatedDir, "Il2CppQuantum.Deterministic.dll");
string forsakenDll = Path.Combine(generatedDir, "Il2Cpp__forsaken.dll");
string unityCoreDll = Path.Combine(generatedDir, "UnityEngine.CoreModule.dll");
string imageConvDll = Path.Combine(generatedDir, "UnityEngine.ImageConversionModule.dll");

if (!File.Exists(quantumDll)) throw new FileNotFoundException("Missing game assembly", quantumDll);
if (!File.Exists(engineDll)) throw new FileNotFoundException("Missing Quantum engine assembly", engineDll);
if (!File.Exists(detDll)) throw new FileNotFoundException("Missing deterministic assembly", detDll);
if (!File.Exists(forsakenDll)) throw new FileNotFoundException("Missing forsaken assembly", forsakenDll);
if (!File.Exists(unityCoreDll)) throw new FileNotFoundException("Missing UnityEngine.CoreModule assembly", unityCoreDll);
if (!File.Exists(imageConvDll)) throw new FileNotFoundException("Missing UnityEngine.ImageConversionModule assembly", imageConvDll);
if (!File.Exists(pluginDll)) throw new FileNotFoundException("Missing built plugin DLL", pluginDll);

var quantum = PeIndex.Load(quantumDll);
var engine = PeIndex.Load(engineDll);
var det = PeIndex.Load(detDll);
var forsaken = PeIndex.Load(forsakenDll);
var unityCore = PeIndex.Load(unityCoreDll);
var imageConv = PeIndex.Load(imageConvDll);
var plugin = PeIndex.Load(pluginDll);

int checks = 0;

void CheckMethod(PeIndex idx, string type, string method, string ret, string[] paramTypes, bool isStatic)
{
    var found = idx.FindMethods(type, method);
    bool ok = found.Any(m => m.IsStatic == isStatic && m.ReturnType == ret && m.Params.SequenceEqual(paramTypes));
    if (!ok)
    {
        string actual = found.Count == 0
            ? "<none>"
            : string.Join(" | ", found.Select(m => $"{(m.IsStatic ? "static " : "")}{m.ReturnType}({string.Join(", ", m.Params)})"));
        throw new InvalidOperationException($"Hook/API signature mismatch: {type}.{method} expected {(isStatic ? "static " : "")}{ret}({string.Join(", ", paramTypes)}), found: {actual}");
    }
    ++checks;
}

void CheckProperty(PeIndex idx, string type, string prop, string propType, bool needGetter, bool needSetter)
{
    if (!idx.TryGetProperty(type, prop, out var info))
        throw new InvalidOperationException($"Missing property: {type}.{prop}");
    if (info.Type != propType)
        throw new InvalidOperationException($"Property type mismatch: {type}.{prop} expected {propType}, found {info.Type}");
    if (needGetter && !info.HasGetter) throw new InvalidOperationException($"Property missing getter: {type}.{prop}");
    if (needSetter && !info.HasSetter) throw new InvalidOperationException($"Property missing setter: {type}.{prop}");
    ++checks;
}

void CheckFieldOffset(PeIndex idx, string type, string field, string fieldType, int expectedOffset)
{
    if (!idx.TryGetField(type, field, out var info))
        throw new InvalidOperationException($"Missing struct field: {type}.{field}");
    if (info.Type != fieldType)
        throw new InvalidOperationException($"Field type mismatch: {type}.{field} expected {fieldType}, found {info.Type}");
    if (expectedOffset >= 0 && info.Offset != expectedOffset)
        throw new InvalidOperationException($"Field offset mismatch: {type}.{field} expected 0x{expectedOffset:X}, found 0x{info.Offset:X}");
    ++checks;
}

void CheckEnumMember(PeIndex idx, string type, string member, int expectedValue)
{
    if (!idx.TryGetEnumValue(type, member, out int actual))
        throw new InvalidOperationException($"Missing enum member: {type}.{member}");
    if (actual != expectedValue)
        throw new InvalidOperationException($"Enum value mismatch: {type}.{member} expected {expectedValue}, found {actual}");
    ++checks;
}

const string Q = "Il2CppQuantum.";
const string Arr = "Il2CppInterop.Runtime.InteropTypes.Arrays.";

// 1. Audit all 5 Harmony hook targets in Il2Cppmoon.quantum.forsaken.dll
CheckMethod(quantum, Q + "SystemSetup", "CreateSystems", Arr + "Il2CppReferenceArray`1<" + Q + "SystemBase>",
    new[] { Q + "RuntimeConfig", Q + "SimulationConfig" }, isStatic: true);
CheckMethod(quantum, Q + "InitializeContentSystem", "OnInit", "System.Void",
    new[] { Q + "Frame" }, isStatic: false);
CheckMethod(quantum, Q + "SelectionSystem", "OnInit", "System.Void",
    new[] { Q + "Frame" }, isStatic: false);
CheckMethod(quantum, Q + "VendorUpgradeActivityDirectorStrategyData", "CreateDirector", Q + "RuntimeDirector",
    new[] { Q + "Frame", Q + "RuntimeActivityRef" }, isStatic: false);
CheckMethod(quantum, Q + "EndOfFrameSystem", "Update", "System.Void",
    new[] { Q + "Frame" }, isStatic: false);

// 2. Audit Module A APIs & properties (Vendor Level 4 & L4-L6 restocks)
CheckProperty(quantum, Q + "VendorUpgradeActivityDirectorStrategyData", "UpgradeLevels",
    Arr + "Il2CppReferenceArray`1<" + Q + "VendorUpgradeActivityDirectorStrategyData+UpgradeLevel>", true, true);
CheckProperty(quantum, Q + "VendorUpgradeActivityDirectorStrategyData", "CachedActivityIdx",
    Arr + "Il2CppStructArray`1<System.Int32>", true, true);
CheckProperty(quantum, Q + "VendorUpgradeActivityDirectorStrategyData+UpgradeLevel", "UpgradeActivity",
    Q + "AssetRefActivityData", true, true);
CheckProperty(quantum, Q + "VendorUpgradeActivityDirectorStrategyData+UpgradeLevel", "UpgradeTasks",
    Q + "QuantumTasks", true, true);
CheckProperty(quantum, Q + "QuantumTasks", "WorldEvents", Arr + "Il2CppStructArray`1<" + Q + "AssetRefWorldEventData>", true, true);
CheckProperty(quantum, Q + "QuantumTasks", "WorldEventStates", Arr + "Il2CppStructArray`1<System.Int64>", true, true);
CheckProperty(quantum, Q + "NpcVendorInteractionControllerData", "InteractionData", Q + "MenuInteractionData", true, true);
CheckProperty(quantum, Q + "MenuInteractionData", "Options", Arr + "Il2CppReferenceArray`1<" + Q + "MenuInteractionOptionData>", true, true);
CheckProperty(quantum, Q + "MenuInteractionOptionData", "VendorRestockActivitySetup", Q + "MenuInteractionOptionData+VendorRestockSetup", true, true);
CheckProperty(quantum, Q + "MenuInteractionOptionData+VendorRestockSetup", "VendorUpgradeActivity", Q + "AssetRefActivityData", true, true);
CheckProperty(quantum, Q + "MenuInteractionOptionData+VendorRestockSetup", "VendorRestockLevelActivities",
    Arr + "Il2CppStructArray`1<" + Q + "AssetRefActivityData>", true, true);
CheckProperty(quantum, Q + "RewardVendorTableData", "AdditionalTables",
    Arr + "Il2CppStructArray`1<" + Q + "AssetRefRewardVendorTableData>", true, true);
CheckProperty(quantum, Q + "RewardVendorTableData", "AdditionalLoot", Q + "LootSource", true, true);
CheckProperty(quantum, Q + "LootSource", "Sources", Arr + "Il2CppStructArray`1<" + Q + "AssetRefLootSourceData>", true, true);
CheckProperty(quantum, Q + "LootSourceData", "Groups", Arr + "Il2CppReferenceArray`1<" + Q + "LootGroup>", true, true);
CheckProperty(quantum, Q + "ActivityRewardDistributionDirectorStrategyData", "RewardsAt",
    Q + "ActivityRewardDistributionDirectorStrategyData+RewardPhase", true, true);
CheckProperty(quantum, Q + "ActivityRewardDistributionDirectorStrategyData", "LootTierLevels",
    Arr + "Il2CppReferenceArray`1<" + Q + "ActivityRewardDistributionDirectorStrategyData+LootTierLevelDefinition>", true, true);
CheckProperty(quantum, Q + "ActivityRewardDistributionDirectorStrategyData+LootTierLevelDefinition", "TargetRealmTier", Q + "TierType", true, true);
CheckProperty(quantum, Q + "ActivityRewardDistributionDirectorStrategyData+LootTierLevelDefinition", "LootTier", Q + "TierType", true, true);
CheckEnumMember(quantum, Q + "ActivityRewardDistributionDirectorStrategyData+RewardPhase", "ExplicitRequest", 2);
CheckEnumMember(quantum, Q + "TierType", "Tier4", 4);

// 3. Audit Module B APIs & properties (Enchantments, 8 Rings, Eleanor stock/shelves)
CheckProperty(quantum, Q + "EnchantmentData", "DropFrequency", "Il2CppPhoton.Deterministic.FP", true, true);
CheckProperty(quantum, Q + "EnchantmentData", "Type", Q + "EnchantmentType", true, true);
CheckProperty(quantum, Q + "EnchantmentData", "ItemType", Q + "EnchantableItemType", true, true);
CheckProperty(quantum, Q + "EnchantmentData", "ModifierDataRef", Q + "AssetRefModifierData", true, true);
CheckProperty(quantum, Q + "HeroItemData", "CanBeDropped", "System.Boolean", true, true);
CheckProperty(quantum, Q + "HeroItemData", "ThomasApproved", "System.Boolean", true, true);
CheckProperty(quantum, Q + "HeroItemData", "DropLevel", "System.Int32", true, true);
CheckProperty(quantum, Q + "HeroItemData", "BaseItemValue", "System.Int32", true, true);
CheckProperty(quantum, Q + "HeroItemData", "UniqueItemConfig", Q + "UniqueItemConfig", true, true);
CheckProperty(quantum, Q + "UniqueItemConfig", "IsUnique", "System.Boolean", true, true);
CheckProperty(quantum, Q + "UniqueItemConfig", "UniqueRarity", Q + "ItemRarity", true, true);
CheckProperty(quantum, Q + "UniqueItemConfig", "UniqueEnchantments", Q + "UniqueEnchantmentsList", true, true);
CheckProperty(quantum, Q + "UniqueEnchantment", "Enchantment", Q + "AssetRefEnchantmentData", true, true);
CheckProperty(quantum, Q + "VendorTableData", "Items", Arr + "Il2CppReferenceArray`1<" + Q + "VendorTableData+VendorTableItem>", true, true);
CheckProperty(quantum, Q + "VendorTableData+VendorTableItem", "Item", Q + "PersistentItemInstance", true, true);
CheckProperty(quantum, Q + "VendorTableData+VendorTableItem", "Conditions", Q + "ConditionCollection", true, true);
CheckProperty(quantum, Q + "ConditionCollection", "HasGold", Q + "QuantumConditionHasGold", true, true);
CheckProperty(quantum, Q + "QuantumConditionHasGold", "Gold", "System.Int32", true, true);
CheckProperty(quantum, Q + "PersistentItemInstance", "ItemData", Q + "AssetRefHeroItemData", true, true);
CheckProperty(quantum, Q + "PersistentItemInstance", "Rarity", Q + "ItemRarity", true, true);
CheckMethod(quantum, Q + "ItemsAPI", "Create", Q + "EntityRef",
    new[] { Q + "Frame", Q + "HeroItemData", "System.Int32", Q + "ItemRarity", Q + "NewInventoryItemSource" }, isStatic: true);
CheckMethod(quantum, Q + "InventoryAPI", "GetInventoryEntity", Q + "EntityRef",
    new[] { Q + "Frame", Q + "EntityRef" }, isStatic: true);
CheckMethod(quantum, Q + "InventoryAPI", "GetItemMatchingCount", "System.Int32",
    new[] { Q + "Frame", Q + "EntityRef", Q + "AssetRefHeroItemData", "System.Boolean" }, isStatic: true);
CheckMethod(quantum, Q + "InventoryAPI", "TransferCount", "Il2CppSystem.ValueTuple`2<" + Q + "EntityRef,System.Int32>",
    new[] { Q + "Frame", Q + "EntityRef", Q + "EntityRef", "System.Int32", Q + "NewInventoryItemSource", "System.Boolean", "System.Boolean", "System.Boolean" }, isStatic: true);
CheckMethod(quantum, Q + "EnchantmentsAPI", "GetEnchantmentCount", "System.Int32",
    new[] { Q + "Frame", Q + "EntityRef" }, isStatic: true);
CheckMethod(quantum, Q + "EnchantmentsAPI", "AddEnchantment", "System.Void",
    new[] { Q + "Frame", Q + "EntityRef", Q + "AssetRefEnchantmentData" }, isStatic: true);
CheckMethod(quantum, Q + "RuntimeActivity", "GetInventoryEntity", Q + "EntityRef",
    new[] { Q + "Frame" }, isStatic: false);
CheckEnumMember(quantum, Q + "ItemRarity", "Gold", 3);
CheckEnumMember(quantum, Q + "EnchantmentType", "Blue", 0);
CheckEnumMember(quantum, Q + "EnchantmentType", "Purple", 1);
CheckEnumMember(quantum, Q + "EnchantmentType", "Golden", 3);

// 4. Audit Module C APIs & properties (ORCA LocalAvoidanceSystem + SimulationConfig.Ai)
CheckMethod(quantum, Q + "Avoidance.LocalAvoidanceSystem", ".ctor", "System.Void", Array.Empty<string>(), isStatic: false);
CheckMethod(quantum, Q + "Avoidance.LocalAvoidanceSystem", "Update", "System.Void", new[] { Q + "Frame" }, isStatic: false);
CheckProperty(quantum, Q + "SimulationConfig", "Ai", Q + "SimulationConfig+AiConfig", true, true);
CheckProperty(quantum, Q + "SimulationConfig+AiConfig", "AvoidanceEnabled", "System.Boolean", true, true);
CheckProperty(quantum, Q + "SimulationConfig+AiConfig", "AvoidanceMaxAgents", "System.Int32", true, true);
CheckProperty(quantum, Q + "SimulationConfig+AiConfig", "AvoidanceMaxObstacles", "System.Int32", true, true);
CheckProperty(quantum, Q + "SimulationConfig+AiConfig", "AvoidanceUpdateInterval", "System.Int32", true, true);
CheckProperty(quantum, Q + "SimulationConfig+AiConfig", "AvoidanceTimeHorizon", "Il2CppPhoton.Deterministic.FP", true, true);
CheckProperty(quantum, Q + "SimulationConfig+AiConfig", "AvoidanceBoundRadiusScale", "Il2CppPhoton.Deterministic.FP", true, true);

// 5. Audit native struct field offsets used directly
CheckFieldOffset(engine, Q + "AssetGuid", "Value", "System.Int64", 0x00);
CheckFieldOffset(engine, Q + "EntityRef", "Raw", "System.UInt64", 0x00);
CheckFieldOffset(det, "Il2CppPhoton.Deterministic.FP", "RawValue", "System.Int64", 0x00);

// 5b. Audit T-088 / T-140 RuneIconOverrideModule runtime APIs & embedded resources
CheckProperty(forsaken, "Il2Cpp.HeroItemDataAsset", "ItemIcon", "UnityEngine.Sprite", true, true);
CheckProperty(forsaken, "Il2Cpp.HeroItemDataAsset", "ItemTexture", "UnityEngine.Sprite", true, true);
foreach (string actionAssetType in new[]
{
    "Il2Cpp.MeleeAttackDataBaseAsset",
    "Il2Cpp.RangedAttackDataAsset",
    "Il2Cpp.ChargedMagicActionDataAsset",
    "Il2Cpp.AnimatedActionDataCommonAsset",
    "Il2Cpp.StartLoopEndActionDataAsset",
    "Il2Cpp.BowAttackDataAsset",
    "Il2Cpp.BowMultishotAttackDataAsset",
    "Il2Cpp.ParryActionDataAsset",
    "Il2Cpp.ReturnSpellActionDataAsset",
})
{
    CheckProperty(forsaken, actionAssetType, "Icon", "UnityEngine.Sprite", true, true);
}
CheckProperty(forsaken, "Il2CppMoon.Forsaken.Core", "AssetCtx", "Il2Cpp.IAssetWrapperResolver", true, false);
CheckMethod(forsaken, "Il2Cpp.RuntimeAssetResolutionContext", "TryFindWrapperImpl", "System.Boolean",
    new[] { Q + "AssetGuid", "ref Il2Cpp.AssetBase", "System.Boolean" }, isStatic: false);

// 5c. Audit T-085 Ring/Modifier Localization APIs in Il2Cpp__forsaken.dll
const string F = "Il2Cpp.";
const string MF = "Il2CppMoon.Forsaken.";
CheckProperty(forsaken, F + "RuntimeAssetResolutionContext", "m_loadedWrappers",
    "Il2CppSystem.Collections.Generic.Dictionary`2<" + Q + "AssetGuid," + F + "AssetBase>", true, false);
CheckProperty(forsaken, F + "HeroItemDataAsset", "ItemNameMsg", MF + "LocalizedMessage", true, true);
CheckProperty(forsaken, F + "HeroItemDataAsset", "ItemFlavourMsg", MF + "LocalizedMessage", true, true);
CheckProperty(forsaken, F + "HeroItemDataAsset", "DescriptionData", MF + "DescriptionData", true, true);
CheckProperty(forsaken, F + "ModifierDataAsset", "DescriptionData", MF + "DescriptionData", true, true);
CheckProperty(forsaken, MF + "DescriptionData", "IsPlaceholder", "System.Boolean", true, true);
CheckProperty(forsaken, MF + "DescriptionData", "Description", MF + "LocalizedMessage", true, true);
CheckProperty(forsaken, MF + "DescriptionData", "OrderOverrideList", "Il2CppSystem.Collections.Generic.List`1<System.Int32>", true, true);
CheckProperty(forsaken, MF + "LocalizedMessage", "Id", "System.String", true, true);
CheckProperty(forsaken, MF + "LocalizedMessage", "English", "System.String", true, true);
CheckProperty(forsaken, MF + "LocalizedMessage", "SimplifiedChinese", "System.String", true, true);
CheckProperty(forsaken, MF + "LocalizedMessage", "TraditionalChinese", "System.String", true, true);
CheckMethod(imageConv, "UnityEngine.ImageConversion", "LoadImage", "System.Boolean",
    new[] { "UnityEngine.Texture2D", Arr + "Il2CppStructArray`1<System.Byte>", "System.Boolean" }, isStatic: true);
CheckMethod(unityCore, "UnityEngine.Texture2D", ".ctor", "System.Void",
    new[] { "System.Int32", "System.Int32" }, isStatic: false);
CheckMethod(unityCore, "UnityEngine.Sprite", "Create", "UnityEngine.Sprite",
    new[] { "UnityEngine.Texture2D", "UnityEngine.Rect", "UnityEngine.Vector2", "System.Single" }, isStatic: true);
CheckProperty(unityCore, "UnityEngine.Object", "hideFlags", "UnityEngine.HideFlags", true, true);
CheckMethod(unityCore, "UnityEngine.Object", "Destroy", "System.Void",
    new[] { "UnityEngine.Object" }, isStatic: true);

// 6. Audit the built NRFWTownEconomy.dll PE metadata itself
if (plugin.AssemblyName != "NRFWTownEconomy")
    throw new InvalidOperationException("Unexpected AssemblyName: " + plugin.AssemblyName);
++checks;
if (!plugin.HasAssemblyAttribute("MelonInfoAttribute") || !plugin.HasAssemblyAttribute("MelonGameAttribute"))
    throw new InvalidOperationException("Missing MelonInfoAttribute or MelonGameAttribute in NRFWTownEconomy.dll");
++checks;
foreach (var spec in TownEconomy.RuneIconCatalog.AllSpecs)
{
    if (!plugin.HasManifestResource(spec.ResourceName))
        throw new InvalidOperationException("Missing embedded PNG resource in NRFWTownEconomy.dll: " + spec.ResourceName);
    ++checks;
}

CheckMethod(plugin, "TownEconomy.TownEconomyMod", "AfterCreateSystems", "System.Void",
    new[] { Q + "RuntimeConfig", Q + "SimulationConfig", "ref " + Arr + "Il2CppReferenceArray`1<" + Q + "SystemBase>" }, isStatic: true);
CheckMethod(plugin, "TownEconomy.TownEconomyMod", "BeforeContentInit", "System.Void",
    new[] { Q + "Frame" }, isStatic: true);
CheckMethod(plugin, "TownEconomy.TownEconomyMod", "AfterContentInit", "System.Void",
    new[] { Q + "Frame" }, isStatic: true);
CheckMethod(plugin, "TownEconomy.TownEconomyMod", "BeforeSelectionInit", "System.Void",
    new[] { Q + "Frame" }, isStatic: true);
CheckMethod(plugin, "TownEconomy.TownEconomyMod", "BeforeCreateVendorUpgradeDirector", "System.Void",
    new[] { Q + "VendorUpgradeActivityDirectorStrategyData", Q + "Frame", Q + "RuntimeActivityRef" }, isStatic: true);
CheckMethod(plugin, "TownEconomy.TownEconomyMod", "AfterEndOfFrame", "System.Void",
    new[] { Q + "Frame" }, isStatic: true);

// Ensure no forbidden cryptographic hash or process-launch references exist in the plugin PE.
foreach (string forbidden in new[] { "SHA256", "MD5", "ProcessStartInfo" })
{
    if (plugin.ReferencesType(forbidden))
        throw new InvalidOperationException("Forbidden type reference detected in plugin PE: " + forbidden);
    ++checks;
}

// 7. Scan every IL2CPP/Unity member reference in NRFWTownEconomy.dll for 'Method unstripping failed' stubs.
int stubScanned = ScanForUnstrippingStubs(pluginDll, generatedDir);
checks += 1;

Console.WriteLine($"PASS: TownEconomyHookAudit ({checks} PE metadata checks passed, {stubScanned} IL2CPP member refs scanned, 0 unstripping stubs for {plugin.AssemblyName})");
return 0;

static int ScanForUnstrippingStubs(string pluginPath, string genDir)
{
    // Scan every IL2CPP/Unity assembly referenced by NRFWTownEconomy.dll (plus UnityEngine.CoreModule).
    string[] targetDlls =
    {
        "Il2Cppmoon.quantum.forsaken.dll",
        "Il2CppQuantum.Engine.dll",
        "Il2CppQuantum.Deterministic.dll",
        "Il2Cppmoon.common.dll",
        "Il2Cpp__forsaken.dll",
        "Il2Cpp__moonCore.dll",
        "Il2Cpp__moonCoreCommon.dll",
        "UnityEngine.CoreModule.dll",
        "UnityEngine.ImageConversionModule.dll",
    };

    var stubMethods = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
    foreach (string file in targetDlls)
    {
        string dll = Path.Combine(genDir, file);
        if (!File.Exists(dll)) continue;
        using var gfs = File.OpenRead(dll);
        using var gpe = new PEReader(gfs);
        if (!gpe.HasMetadata) continue;
        var gmr = gpe.GetMetadataReader();
        foreach (var th in gmr.TypeDefinitions)
        {
            var td = gmr.GetTypeDefinition(th);
            string fullName = PeIndex.GetFullTypeName(gmr, th);
            foreach (var mh in td.GetMethods())
            {
                var m = gmr.GetMethodDefinition(mh);
                if (m.RelativeVirtualAddress == 0) continue;
                var body = gpe.GetMethodBody(m.RelativeVirtualAddress);
                var il = body.GetILBytes();
                if (il == null || il.Length == 0) continue;
                for (int i = 0; i + 4 < il.Length; ++i)
                {
                    if (il[i] == 0x72)
                    {
                        int tok = BitConverter.ToInt32(il, i + 1);
                        if ((tok >> 24) == 0x70)
                        {
                            var ush = System.Reflection.Metadata.Ecma335.MetadataTokens.UserStringHandle(tok & 0x00FFFFFF);
                            string s = gmr.GetUserString(ush);
                            if (s.Contains("Method unstripping failed", StringComparison.Ordinal))
                            {
                                if (!stubMethods.TryGetValue(fullName, out var set))
                                {
                                    set = new HashSet<string>(StringComparer.Ordinal);
                                    stubMethods[fullName] = set;
                                }
                                set.Add(gmr.GetString(m.Name));
                                break;
                            }
                        }
                    }
                }
            }
        }
    }

    // Self-check: verify the stub scanner detects a known unstripping stub in UnityEngine.CoreModule.dll.
    if (!stubMethods.TryGetValue("UnityEngine.Transform", out var transformStubs) || !transformStubs.Contains("SetParent"))
        throw new InvalidOperationException("Unstripping-stub scanner self-check failed (expected UnityEngine.Transform.SetParent)");

    int scanned = 0;
    using var pfs = File.OpenRead(pluginPath);
    using var ppe = new PEReader(pfs);
    var pmr = ppe.GetMetadataReader();
    foreach (var mrh in pmr.MemberReferences)
    {
        var mr = pmr.GetMemberReference(mrh);
        if (mr.Parent.Kind != HandleKind.TypeReference) continue;
        string parent = PeIndex.GetFullTypeRefName(pmr, (TypeReferenceHandle)mr.Parent);
        if (!parent.StartsWith("Il2Cpp", StringComparison.Ordinal) && !parent.StartsWith("UnityEngine.", StringComparison.Ordinal))
            continue;
        string mname = pmr.GetString(mr.Name);
        ++scanned;
        if (stubMethods.TryGetValue(parent, out var set) && set.Contains(mname))
            throw new InvalidOperationException($"Plugin calls IL2CPP unstripping stub: {parent}.{mname}");
    }
    if (scanned == 0)
        throw new InvalidOperationException("Expected > 0 IL2CPP/Unity member references in plugin PE");
    return scanned;
}

sealed class PeIndex
{
    internal record MethodInfoRec(bool IsStatic, string ReturnType, string[] Params);
    internal record PropInfoRec(string Type, bool HasGetter, bool HasSetter);
    internal record FieldInfoRec(string Type, int Offset);

    public string AssemblyName { get; private set; } = "";
    private readonly Dictionary<string, List<(string Name, MethodInfoRec Info)>> _methods = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, PropInfoRec>> _props = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, FieldInfoRec>> _fields = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, int>> _enums = new(StringComparer.Ordinal);
    private readonly HashSet<string> _asmAttrs = new(StringComparer.Ordinal);
    private readonly HashSet<string> _typeRefs = new(StringComparer.Ordinal);
    private readonly HashSet<string> _manifestResources = new(StringComparer.Ordinal);

    public static PeIndex Load(string path)
    {
        var idx = new PeIndex();
        using var fs = File.OpenRead(path);
        using var pe = new PEReader(fs);
        var mr = pe.GetMetadataReader();
        idx.AssemblyName = mr.GetString(mr.GetAssemblyDefinition().Name);
        var sp = new SigProvider(mr);

        foreach (var rsrcHandle in mr.ManifestResources)
            idx._manifestResources.Add(mr.GetString(mr.GetManifestResource(rsrcHandle).Name));

        foreach (var tr in mr.TypeReferences)
            idx._typeRefs.Add(mr.GetString(mr.GetTypeReference(tr).Name));

        foreach (var caHandle in mr.GetAssemblyDefinition().GetCustomAttributes())
        {
            var ca = mr.GetCustomAttribute(caHandle);
            if (ca.Constructor.Kind == HandleKind.MemberReference)
            {
                var mem = mr.GetMemberReference((MemberReferenceHandle)ca.Constructor);
                if (mem.Parent.Kind == HandleKind.TypeReference)
                    idx._asmAttrs.Add(mr.GetString(mr.GetTypeReference((TypeReferenceHandle)mem.Parent).Name));
            }
        }

        foreach (var th in mr.TypeDefinitions)
        {
            var td = mr.GetTypeDefinition(th);
            string fullName = GetFullTypeName(mr, th);

            var mlist = new List<(string, MethodInfoRec)>();
            foreach (var mh in td.GetMethods())
            {
                var m = mr.GetMethodDefinition(mh);
                string mn = mr.GetString(m.Name);
                var sig = m.DecodeSignature(sp, null);
                mlist.Add((mn, new MethodInfoRec((m.Attributes & MethodAttributes.Static) != 0, sig.ReturnType, sig.ParameterTypes.ToArray())));
            }
            idx._methods[fullName] = mlist;

            var pmap = new Dictionary<string, PropInfoRec>(StringComparer.Ordinal);
            foreach (var ph in td.GetProperties())
            {
                var p = mr.GetPropertyDefinition(ph);
                var sig = p.DecodeSignature(sp, null);
                var acc = p.GetAccessors();
                pmap[mr.GetString(p.Name)] = new PropInfoRec(sig.ReturnType, !acc.Getter.IsNil, !acc.Setter.IsNil);
            }
            idx._props[fullName] = pmap;

            var fmap = new Dictionary<string, FieldInfoRec>(StringComparer.Ordinal);
            var emap = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var fh in td.GetFields())
            {
                var f = mr.GetFieldDefinition(fh);
                string fn = mr.GetString(f.Name);
                string ft = f.DecodeSignature(sp, null);
                fmap[fn] = new FieldInfoRec(ft, f.GetOffset());
                var cv = f.GetDefaultValue();
                if (!cv.IsNil)
                {
                    var c = mr.GetConstant(cv);
                    var br = mr.GetBlobReader(c.Value);
                    if (c.TypeCode == ConstantTypeCode.Int32) emap[fn] = br.ReadInt32();
                    else if (c.TypeCode == ConstantTypeCode.Byte) emap[fn] = br.ReadByte();
                    else if (c.TypeCode == ConstantTypeCode.Int16) emap[fn] = br.ReadInt16();
                }
            }
            idx._fields[fullName] = fmap;
            if (emap.Count > 0) idx._enums[fullName] = emap;
        }
        return idx;
    }

    public List<MethodInfoRec> FindMethods(string type, string method) =>
        _methods.TryGetValue(type, out var list) ? list.Where(x => x.Name == method).Select(x => x.Info).ToList() : new();

    public bool TryGetProperty(string type, string prop, out PropInfoRec info)
    {
        info = default;
        return _props.TryGetValue(type, out var map) && map.TryGetValue(prop, out info);
    }

    public bool TryGetField(string type, string field, out FieldInfoRec info)
    {
        info = default;
        return _fields.TryGetValue(type, out var map) && map.TryGetValue(field, out info);
    }

    public bool TryGetEnumValue(string type, string member, out int value)
    {
        value = 0;
        return _enums.TryGetValue(type, out var map) && map.TryGetValue(member, out value);
    }

    public bool HasAssemblyAttribute(string attrName) => _asmAttrs.Contains(attrName);
    public bool ReferencesType(string typeName) => _typeRefs.Contains(typeName);
    public bool HasManifestResource(string resourceName) => _manifestResources.Contains(resourceName);

    internal static string GetFullTypeName(MetadataReader mr, TypeDefinitionHandle th)
    {
        var td = mr.GetTypeDefinition(th);
        string name = mr.GetString(td.Name);
        if (td.IsNested)
        {
            var decl = td.GetDeclaringType();
            if (!decl.IsNil)
                return GetFullTypeName(mr, decl) + "+" + name;
        }
        string ns = mr.GetString(td.Namespace);
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    internal static string GetFullTypeRefName(MetadataReader mr, TypeReferenceHandle trh)
    {
        var tr = mr.GetTypeReference(trh);
        string name = mr.GetString(tr.Name);
        if (tr.ResolutionScope.Kind == HandleKind.TypeReference)
            return GetFullTypeRefName(mr, (TypeReferenceHandle)tr.ResolutionScope) + "+" + name;
        string ns = mr.GetString(tr.Namespace);
        return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
    }

    sealed class SigProvider : ISignatureTypeProvider<string, object>
    {
        private readonly MetadataReader _mr;
        public SigProvider(MetadataReader mr) => _mr = mr;
        public string GetArrayType(string e, ArrayShape s) => e + "[]";
        public string GetByReferenceType(string e) => "ref " + e;
        public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
        public string GetGenericInstantiation(string g, ImmutableArray<string> a) => $"{g}<{string.Join(",", a)}>";
        public string GetGenericMethodParameter(object c, int i) => "!!" + i;
        public string GetGenericTypeParameter(object c, int i) => "!" + i;
        public string GetModifiedType(string m, string u, bool r) => u;
        public string GetPinnedType(string e) => e;
        public string GetPointerType(string e) => e + "*";
        public string GetSZArrayType(string e) => e + "[]";
        public string GetPrimitiveType(PrimitiveTypeCode t) => t switch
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
            PrimitiveTypeCode.Object => "System.Object",
            _ => t.ToString()
        };
        public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) => GetFullTypeName(r, h);
        public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) => GetFullTypeRefName(r, h);
        public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) => r.GetTypeSpecification(h).DecodeSignature(this, c);
    }
}
