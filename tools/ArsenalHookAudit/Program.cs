using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Arsenal;

// Pure System.Reflection.Metadata PE audit: never loads any inspected game or plugin assembly.
// Usage: ArsenalHookAudit <vendor/generated dir> <built NRFWArsenal.dll>
if (args.Length < 2)
{
    Console.WriteLine("Usage: ArsenalHookAudit <vendor/generated dir> <built NRFWArsenal.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginDll = args[1];
var p = new TypeNames();
int failures = 0;
void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS: " : "FAIL: ") + what); if (!ok) failures++; }

const string Q = "Il2CppQuantum.";
const string Arrays = "Il2CppInterop.Runtime.InteropTypes.Arrays.";
const string Collections = "Il2CppSystem.Collections.Generic.";
const string Frame = Q + "Frame";
const string Entity = Q + "EntityRef";
const string Guid = Q + "AssetGuid";
const string FP = "Il2CppPhoton.Deterministic.FP";
const string ItemRef = Q + "AssetRefHeroItemData";

var checkedFields = new (string Type, string Field, string FieldType, int Offset)[]
{
    (Q + "WeaponComponent", "ArmamentIdx", Q + "RuntimeArmamentRef", 0x00),
    (Q + "WeaponComponent", "Class", Q + "WeaponClass", 0x04),
    (Q + "ItemComponent", "Data", ItemRef, 0x18),
    (Q + "ItemType", "ShieldType", Q + "ShieldType", 0x20),
    ("Il2Cpp.CostEntry", "Mode", "Il2Cpp.CostMode", 0x00),
    ("Il2Cpp.CostEntry", "Amount", FP, 0x08),
    (Guid, "Value", "System.Int64", 0x00),
    (Entity, "Raw", "System.UInt64", 0x00),
    (FP, "RawValue", "System.Int64", 0x00),
    (Q + "RuneDataRef", "m_index", "System.Int32", 0x00),
    (Q + "RuntimeActivityId", "InternalId", "System.Int64", 0x00),
    (ItemRef, "Id", Guid, 0x00),
    (Q + "AssetRefWeaponStaticData", "Id", Guid, 0x00),
};

var checkedEnums = new (string Type, string Member, int Value)[]
{
    (Q + "ShieldType", "None", 0),
    (Q + "ShieldType", "LightShield", 31),
    (Q + "ShieldType", "MediumShield", 33),
    (Q + "ShieldType", "GreatShield", 34),
    (Q + "WeaponClass", "None", 0),
    (Q + "WeaponClass", "Bow", 20),
    (Q + "WeaponClass", "Greatbow", 21),
    (Q + "EnchantableItemType", "Weapon", 2),
    (Q + "EnchantableItemType", "Bow", 4),
    (Q + "EnchantableItemType", "Gloves", 64),
    (Q + "EnchantableItemType", "Ring", 128),
    (Q + "EnchantableItemType", "Shield", 256),
    ("Il2Cpp.ResourceType", "Focus", 3),
    ("Il2Cpp.CostMode", "Flat", 0),
};

var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var layouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var enumValues = new Dictionary<(string Type, string Member), int>();

string[] assemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cpp__forsaken",
    "Il2Cpp__moonCore",
    "Il2Cpp__moonCoreCommon",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
};

var fieldLookup = checkedFields.ToLookup(f => f.Type);
var enumTypes = checkedEnums.Select(e => e.Type).ToHashSet();

foreach (string asm in assemblies)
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
            var sig = m.DecodeSignature(p, (object)null);
            methods.Add((tn, r.GetString(m.Name), sig.ReturnType, sig.ParameterTypes.ToArray(), m.Attributes.HasFlag(MethodAttributes.Static)));
        }
        if (enumTypes.Contains(tn))
        {
            foreach (var fh in td.GetFields())
            {
                var f = r.GetFieldDefinition(fh);
                var cv = f.GetDefaultValue();
                if (!cv.IsNil)
                {
                    var c = r.GetConstant(cv);
                    if (c.TypeCode == ConstantTypeCode.Int32)
                        enumValues[(tn, r.GetString(f.Name))] = r.GetBlobReader(c.Value).ReadInt32();
                }
            }
        }
        foreach (var cand in fieldLookup[tn])
        {
            foreach (var fh in td.GetFields())
            {
                var f = r.GetFieldDefinition(fh);
                if (r.GetString(f.Name) == cand.Field)
                    layouts.Add((tn, cand.Field, f.DecodeSignature(p, (object)null), f.GetOffset()));
            }
        }
    }
}

// 1. Audit all 7 Harmony hooks
Check(ArsenalPolicy.Hooks.Length == 7, "7 Harmony hooks in ArsenalPolicy.Hooks");
foreach (var h in ArsenalPolicy.Hooks)
{
    int n = methods.Count(m => m.Type == h.Type && m.Method == h.Method && m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(n == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique (matches={n})");
}

// 2. Audit all field offsets
foreach (var f in checkedFields)
    Check(layouts.Contains(f), $"field {f.Type}.{f.Field} : {f.FieldType} @0x{f.Offset:X}");

// 3. Audit all enum integer values
foreach (var e in checkedEnums)
    Check(enumValues.TryGetValue((e.Type, e.Member), out int actual) && actual == e.Value,
        $"enum {e.Type}.{e.Member} == {e.Value}");

// 4. Audit runtime IL2CPP calls used by ArsenalMod
void RequireCall(string type, string name, string ret, bool isStatic, params string[] parms)
{
    int n = methods.Count(m => m.Type == type && m.Method == name && m.Return == ret && m.Static == isStatic && m.Args.SequenceEqual(parms));
    Check(n == 1, $"call {type}.{name}({string.Join(", ", parms)}) -> {ret} (static={isStatic})");
}

string weaponClassesArr = Arrays + "Il2CppStructArray`1<" + Q + "WeaponClass>";
string vendorItemArr = Arrays + "Il2CppReferenceArray`1<" + Q + "VendorTableData+VendorTableItem>";
string costHelperArr = Arrays + "Il2CppReferenceArray`1<Il2Cpp.HeroActionCostHelper>";

RequireCall(Q + "HeroItemData", "set_ThomasApproved", "Void", false, "System.Boolean");
RequireCall(Q + "HeroItemData", "set_CanBeDropped", "Void", false, "System.Boolean");
RequireCall(Q + "HeroItemData", "set_CanBeSold", "Void", false, "System.Boolean");
RequireCall(Q + "HeroItemData", "get_ItemType", Q + "ItemType", false);
RequireCall(Q + "HeroRuneData", "set_CompatibleClasses", "Void", false, weaponClassesArr);
RequireCall(Q + "RuneData", "set_CompatibleClasses", "Void", false, weaponClassesArr);
RequireCall(Q + "ActionData", "get_Cost", "Il2Cpp.MultiHeroActionCostHelper", false);
RequireCall(Q + "ActionData", "set_Cost", "Void", false, "Il2Cpp.MultiHeroActionCostHelper");
RequireCall(Q + "ActionData", "get_AdditionalCost", "Il2Cpp.MultiHeroActionCostHelper", false);
RequireCall(Q + "ActionData", "set_AdditionalCost", "Void", false, "Il2Cpp.MultiHeroActionCostHelper");
RequireCall("Il2Cpp.MultiHeroActionCostHelper", ".ctor", "Void", false);
RequireCall("Il2Cpp.MultiHeroActionCostHelper", "get_Costs", costHelperArr, false);
RequireCall("Il2Cpp.MultiHeroActionCostHelper", "set_Costs", "Void", false, costHelperArr);
RequireCall("Il2Cpp.HeroActionCostHelper", "set_Resource", "Void", false, "Il2Cpp.ResourceType");
RequireCall("Il2Cpp.HeroActionCostHelper", "get_Entries", Collections + "List`1<Il2Cpp.CostEntry>", false);
RequireCall(Q + "EnchantmentData", "set_ItemType", "Void", false, Q + "EnchantableItemType");
RequireCall(Q + "EnchantmentData", "set_DropLevel", "Void", false, "System.Int32");
RequireCall(Q + "EnchantmentData", "set_DropFrequency", "Void", false, FP);
RequireCall(Q + "VendorTableData", "get_Items", vendorItemArr, false);
RequireCall(Q + "VendorTableData", "set_Items", "Void", false, vendorItemArr);
RequireCall(Q + "RuntimeActivity", "GetInventoryEntity", Entity, false, Frame);
RequireCall(Q + "InstanceDataStorageSystem", "Resolve", Q + "RuntimeActivityRef", false, Q + "RuntimeActivityId");
RequireCall(Q + "RuntimeActivityRef", "Get", Q + "RuntimeActivity", false, Frame);
RequireCall(Q + "RunesAPI", "GetRune", Q + "RuneDataRef", true, Frame, ItemRef);
RequireCall(Q + "RunesAPI+Weapon", "TryFindRune", "System.Boolean", true, Frame, Entity, Q + "RuneDataRef", "System.Int32&");
RequireCall(Q + "RuntimeArmamentRef", "Get", Q + "RuntimeArmament", false, Frame);
RequireCall(Q + "RuntimeArmament", "get_Weapons", Collections + "List`1<" + Q + "AssetRefWeaponStaticData>", false);
RequireCall(Q + "InventoryAPI", "GetInventoryEntity", Entity, true, Frame, Entity);
RequireCall(Q + "InventoryAPI", "GetItemMatchingCount", "System.Int32", true, Frame, Entity, ItemRef, "System.Boolean");
RequireCall(Q + "InventoryAPI", "TransferCount", "Il2CppSystem.ValueTuple`2<" + Entity + ",System.Int32>", true, Frame, Entity, Entity, "System.Int32", Q + "NewInventoryItemSource", "System.Boolean", "System.Boolean", "System.Boolean");
RequireCall(Q + "ItemsAPI", "Create", Entity, true, Frame, Q + "HeroItemData", "System.Int32", Q + "ItemRarity", Q + "NewInventoryItemSource");
RequireCall(Q + "ItemsAPI", "GetAttachments", Q + "ItemAttachments", true, Frame, Entity);
RequireCall(Q + "EntityRefExtensions", "Has", "System.Boolean", true, Entity, Frame);
RequireCall(Q + "EntityRefExtensions", "Get", "!!0*", true, Entity, Frame);
RequireCall(Q + "EntityRefExtensions", "ExistsAndNotPendingDestruction", "System.Boolean", true, Entity, Frame);
RequireCall("Il2Cpp.HeroItemDataAsset", "get_ItemNameMsg", "Il2CppMoon.Forsaken.LocalizedMessage", false);
RequireCall("Il2Cpp.HeroItemDataAsset", "set_ItemNameMsg", "Void", false, "Il2CppMoon.Forsaken.LocalizedMessage");
RequireCall("Il2Cpp.RuntimeAssetResolutionContext", "TryFindWrapperImpl", "System.Boolean", false, Guid, "Il2Cpp.AssetBase&", "System.Boolean");
RequireCall("Il2CppMoon.Forsaken.RuneScreen", "get_SelectedWeapon", "Il2CppMoon.Forsaken.ItemSlot", false);
RequireCall("Il2CppMoon.Forsaken.RuneScreen", "get_InspectingUtility", "System.Boolean", false);
RequireCall("Il2CppMoon.Forsaken.RuneScreen+__c__DisplayClass160_0", "get___4__this", "Il2CppMoon.Forsaken.RuneScreen", false);
RequireCall("Il2CppMoon.Forsaken.InventoryHelper", "get_s_hierarchicalItemTypeMap", Collections + "Dictionary`2<" + ItemRef + ",System.Int32>", true);
RequireCall("Il2CppMoon.TheLoop.ViewFrame", "get_Active", "Il2CppMoon.TheLoop.ViewFrame", true);

// 5. Audit compiled plugin PE metadata (read-only)
Check(File.Exists(pluginDll), "built plugin DLL exists: " + Path.GetFileName(pluginDll));
if (File.Exists(pluginDll))
{
    using var ps = File.OpenRead(pluginDll);
    using var ppe = new PEReader(ps);
    var pr = ppe.GetMetadataReader();
    string asmName = pr.GetString(pr.GetAssemblyDefinition().Name);
    Check(asmName == "NRFWArsenal", $"plugin AssemblyName == NRFWArsenal (actual={asmName})");

    var refs = pr.AssemblyReferences.Select(h => pr.GetString(pr.GetAssemblyReference(h).Name)).ToHashSet();
    Check(!refs.Contains("CrucibleUnlock") && !refs.Contains("NRFWNecromancy"),
        "plugin has zero dependency on CrucibleUnlock or NRFWNecromancy");

    bool hasMelonInfo = false;
    bool hasInfoVersion = false;
    foreach (var cah in pr.CustomAttributes)
    {
        var ca = pr.GetCustomAttribute(cah);
        string attrType = "";
        if (ca.Constructor.Kind == HandleKind.MemberReference)
        {
            var mr = pr.GetMemberReference((MemberReferenceHandle)ca.Constructor);
            if (mr.Parent.Kind == HandleKind.TypeReference)
            {
                var tr = pr.GetTypeReference((TypeReferenceHandle)mr.Parent);
                attrType = pr.GetString(tr.Name);
            }
        }
        if (attrType == "MelonInfoAttribute") hasMelonInfo = true;
        if (attrType == "AssemblyInformationalVersionAttribute")
        {
            var br = pr.GetBlobReader(ca.Value);
            if (br.ReadUInt16() == 1)
            {
                string ver = br.ReadSerializedString();
                if (ver != null && ver.StartsWith(ArsenalCatalog.Version, StringComparison.Ordinal))
                    hasInfoVersion = true;
            }
        }
    }
    Check(hasMelonInfo, "MelonInfoAttribute present on NRFWArsenal.dll");
    Check(hasInfoVersion, $"AssemblyInformationalVersion starts with {ArsenalCatalog.Version}");
}

Console.WriteLine(failures == 0 ? "ALL PASS (ArsenalHookAudit)" : $"FAILED: {failures} check(s)");
return failures == 0 ? 0 : 1;

sealed class TypeNames : ISignatureTypeProvider<string, object>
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
        PrimitiveTypeCode.IntPtr => "System.IntPtr",
        PrimitiveTypeCode.UIntPtr => "System.UIntPtr",
        PrimitiveTypeCode.Object => "System.Object",
        _ => c.ToString(),
    };
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte _)
    {
        var t = r.GetTypeDefinition(h);
        string n = r.GetString(t.Name);
        if (t.IsNested)
        {
            var decl = t.GetDeclaringType();
            if (!decl.IsNil) return GetTypeFromDefinition(r, decl, 0) + "+" + n;
        }
        string ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? n : ns + "." + n;
    }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte _)
    {
        var t = r.GetTypeReference(h);
        string n = r.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference) return GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + n;
        string ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? n : ns + "." + n;
    }
    public string GetTypeFromSpecification(MetadataReader r, object _, TypeSpecificationHandle h, byte __) => r.GetTypeSpecification(h).DecodeSignature(this, null);
    public string GetSZArrayType(string e) => e + "[]";
    public string GetArrayType(string e, ArrayShape s) => e + "[,]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetPointerType(string e) => e + "*";
    public string GetPinnedType(string e) => e;
    public string GetModifiedType(string _, string u, bool __) => u;
    public string GetFunctionPointerType(MethodSignature<string> _) => "fn*";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g + "<" + string.Join(",", a) + ">";
    public string GetGenericMethodParameter(object _, int i) => "!!" + i;
    public string GetGenericTypeParameter(object _, int i) => "!" + i;
}
