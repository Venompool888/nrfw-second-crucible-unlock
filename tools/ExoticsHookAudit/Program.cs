using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using NRFWExotics;

// Pure System.Reflection.Metadata audit: never loads any inspected game or plugin assembly.
// args: <vendor/generated dir> <built NRFWExotics.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: ExoticsHookAudit <vendor/generated dir> <NRFWExotics.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginDll = args[1];

var p = new Names();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var fields = new Dictionary<(string Type, string Field), (string FieldType, int Offset, int? EnumInt)>();
var interopStubs = new Dictionary<(string Type, string Method, string Return, string Args), bool>();
var interopBases = new Dictionary<string, string>();

string[] coreAssemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cppmoon.common",
    "Il2Cpp__forsaken",
    "Il2Cpp__animation",
    "Il2Cpp__moonCore",
    "Il2Cpp__moonCoreCommon",
    "Il2Cpp__moonType",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
    "UnityEngine.ImageConversionModule",
    "UnityEngine.ParticleSystemModule",
};
var coreSet = new HashSet<string>(coreAssemblies, StringComparer.Ordinal);

// Inspect all generated Unity/IL2CPP assemblies for unstripping-stub scanning, and collect full method/field tables for core assemblies.
foreach (string dllPath in Directory.GetFiles(generatedDir, "*.dll"))
{
    string asmName = Path.GetFileNameWithoutExtension(dllPath);
    bool isInterop = asmName.StartsWith("UnityEngine", StringComparison.Ordinal) ||
                     asmName.StartsWith("Unity.", StringComparison.Ordinal) ||
                     asmName.StartsWith("Il2Cpp", StringComparison.Ordinal);
    if (!isInterop && !coreSet.Contains(asmName)) continue;

    using var stream = File.OpenRead(dllPath);
    using var pe = new PEReader(stream);
    if (!pe.HasMetadata) continue;
    var r = pe.GetMetadataReader();
    bool isCore = coreSet.Contains(asmName);

    foreach (var th in r.TypeDefinitions)
    {
        string tn;
        try { tn = p.GetTypeFromDefinition(r, th, 0); }
        catch { continue; }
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
            var sg = m.DecodeSignature(p, null);
            string mn = r.GetString(m.Name);
            if (isCore)
            {
                methods.Add((tn, mn, sg.ReturnType, sg.ParameterTypes.ToArray(),
                    m.Attributes.HasFlag(MethodAttributes.Static)));
            }
            if (isInterop)
            {
                bool isStub = HasUnstrippingFailedStub(pe, r, m);
                interopStubs[(tn, mn, sg.ReturnType, string.Join(",", sg.ParameterTypes))] = isStub;
            }
        }

        if (isCore)
        {
            foreach (var fh in td.GetFields())
            {
                var f = r.GetFieldDefinition(fh);
                string fn = r.GetString(f.Name);
                string ft = f.DecodeSignature(p, null);
                int off = f.GetOffset();
                int? enumInt = null;
                var dv = f.GetDefaultValue();
                if (!dv.IsNil)
                {
                    var c = r.GetConstant(dv);
                    if (c.TypeCode == ConstantTypeCode.Int32)
                        enumInt = r.GetBlobReader(c.Value).ReadInt32();
                }
                fields[(tn, fn)] = (ft, off, enumInt);
            }
        }
    }
}

int passed = 0, failures = 0;
void Check(bool ok, string what)
{
    if (ok) { ++passed; Console.WriteLine("PASS: " + what); }
    else { ++failures; Console.WriteLine("FAIL: " + what); }
}

const string Q = "Il2CppQuantum.";
const string Arrays = "Il2CppInterop.Runtime.InteropTypes.Arrays.";
const string Collections = "Il2CppSystem.Collections.Generic.";
const string Frame = Q + "Frame";
const string AssetGuidType = Q + "AssetGuid";
const string Entity = Q + "EntityRef";
const string Asset = Q + "AssetObject";
const string FP = "Il2CppPhoton.Deterministic.FP";
const string Storage = Q + "InstanceDataStorageSystem";
const string Resolver = "Il2Cpp.RuntimeAssetResolutionContext";

// 1. Audit all declared Harmony hook targets against generated IL2CPP assemblies
Check(ExoticsPolicy.Hooks.Length == 16, "16 unique Harmony hook targets declared in ExoticsPolicy.Hooks");
foreach (var h in ExoticsPolicy.Hooks)
{
    int count = methods.Count(m => m.Type == h.Type && m.Method == h.Method && m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(count == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique");
}

// 2. Audit enum constants relied upon by ExoticsPolicy
var expectedEnums = new[]
{
    (Q + "HandType", "OneHandedMeleeWeapon", ExoticsPolicy.HandTypeOneHandedMelee),
    (Q + "HandType", "OffHandWeapon", ExoticsPolicy.HandTypeOffHandWeapon),
    (Q + "WeaponClass", "StraightSword", ExoticsPolicy.WeaponClassStraightSword),
    (Q + "WeaponClass", "Orb", ExoticsPolicy.WeaponClassOrb),
    (Q + "WeaponClass", "Whip", ExoticsPolicy.WeaponClassWhip),
    (Q + "WeaponClass", "Pipe", ExoticsPolicy.WeaponClassPipe),
    (Q + "WeaponType", "CurvedSword", ExoticsPolicy.WeaponTypeCurvedSword),
    (Q + "WeaponType", "Orb", ExoticsPolicy.WeaponTypeOrb),
    (Q + "WeaponType", "Whip", ExoticsPolicy.WeaponTypeWhip),
    (Q + "WeaponType", "Tome", ExoticsPolicy.WeaponTypeTome),
    (Q + "WeaponType", "Pipe", ExoticsPolicy.WeaponTypePipe),
    (Q + "DamageSchool", "Cold", ExoticsPolicy.DamageSchoolCold),
    (Q + "DamageSchool", "Plague", ExoticsPolicy.DamageSchoolPlague),
    (Q + "DamageSchool", "Physical", ExoticsPolicy.DamageSchoolPhysical),
    (Q + "DamageFlags", "Continuous", ExoticsPolicy.DamageFlagContinuous),
    (Q + "DamageFlags", "RangedAction", ExoticsPolicy.DamageFlagRangedAction),
    (Q + "DamageFlags", "Backstab", ExoticsPolicy.DamageFlagBackstab),
    (Q + "DamageVisualType", "SlashLight", ExoticsPolicy.DamageVisualSlashLight),
    (Q + "DamageVisualType", "SlashHeavy", JawGutterPolicy.DamageVisualSlashHeavy),
    (Q + "DamageVisualType", "Plague", JawGutterPolicy.DamageVisualPlague),
    (Q + "EnemyType", "Normal", JawGutterPolicy.EnemyTypeNormal),
    (Q + "EnemyType", "Giant", JawGutterPolicy.EnemyTypeGiant),
    (Q + "EnemyType", "Elite", JawGutterPolicy.EnemyTypeElite),
    (Q + "EnemyType", "Boss", JawGutterPolicy.EnemyTypeBoss),
    (Q + "EnemyType", "Critters", JawGutterPolicy.EnemyTypeCritters),
    (Q + "EnemyType", "PlotEnemy", JawGutterPolicy.EnemyTypePlotEnemy),
    (Q + "ProjectileState", "Released", JawGutterPolicy.ProjectileStateReleased),
    (Q + "DamageTargetGroup", "Enemies", JawGutterPolicy.DamageTargetGroupEnemies),
    ("Il2Cpp.WeaponStaticDataAsset+MovesetLabel", "Katana", ExoticsPolicy.MovesetKatana),
    ("Il2CppMoon.OffsetSpace", "Local", 1),
    (Q + "AttributeMask", "Strength", ExoticsPolicy.AttrStrength),
    (Q + "AttributeMask", "Dexterity", ExoticsPolicy.AttrDexterity),
    (Q + "AttributeMask", "Faith", ExoticsPolicy.AttrFaith),
    (Q + "AttributeMask", "Intelligence", ExoticsPolicy.AttrIntelligence),
    (Q + "ActionType", "Ranged", ExoticsPolicy.ActionTypeRanged),
    (Q + "ActionArchetype", "None", ExoticsPolicy.ActionArchetypeNone),
    (Q + "ActionArchetype", "AoE", ExoticsPolicy.ActionArchetypeAoE),
    (Q + "ActionArchetype", "Combo", ExoticsPolicy.ActionArchetypeCombo),
    (Q + "ActionArchetype", "Basic", ExoticsPolicy.ActionArchetypeBasic),
    (Q + "ArmamentActionType", "Specials", ExoticsPolicy.ArmamentActionSpecials),
    (Q + "ArmamentActionType", "NormalCombos", ExoticsPolicy.ArmamentActionNormalCombos),
    (Q + "ArmamentActionType", "Parries", ExoticsPolicy.ArmamentActionParries),
    ("Il2Cpp.ResourceType", "Energy", ExoticsPolicy.ResourceTypeEnergy),
    ("Il2Cpp.ResourceType", "Stamina", ExoticsPolicy.ResourceTypeStamina),
    ("Il2Cpp.ResourceType", "Focus", ExoticsPolicy.ResourceTypeFocus),
    (Q + "ItemRarity", "White", 0),
};
foreach (var (t, f, val) in expectedEnums)
    Check(fields.TryGetValue((t, f), out var info) && info.EnumInt == val, $"enum {t}.{f} == {val}");

// 3. Audit native struct field offsets & types
var expectedLayouts = new[]
{
    (AssetGuidType, "Value", "System.Int64", 0x0),
    (Entity, "Raw", "System.UInt64", 0x0),
    (FP, "RawValue", "System.Int64", 0x0),
    (Q + "ItemType", "WeaponType", Q + "WeaponType", 0x1C),
    ("Il2CppMoon.SerializableGuid", "m_data1", "System.UInt64", 0x0),
    ("Il2CppMoon.SerializableGuid", "m_data2", "System.UInt64", 0x8),
    ("Il2CppMoon.Pooling.PooledPrefabRef", "Guid", "Il2CppMoon.SerializableGuid", 0x0),
    (Q + "WeaponDataId", "InternalId", "System.Int64", 0x0),
    (Q + "EquipmentDataId", "InternalId", "System.Int64", 0x0),
    (Q + "ItemDataId", "InternalId", "System.Int64", 0x0),
    (Q + "CommodityDataId", "InternalId", "System.Int64", 0x0),
    (Q + "ItemAttachmentsId", "InternalId", "System.Int64", 0x0),
    (Q + "RuntimeArmamentId", "InternalId", "System.Int64", 0x0),
    (Q + "RuntimeActivityId", "InternalId", "System.Int64", 0x0),
    (Q + "RuneDataId", "InternalId", "System.Int64", 0x0),
    (Q + "AssetRefHeroItemData", "Id", AssetGuidType, 0x0),
    (Q + "AssetRefWeaponStaticData", "Id", AssetGuidType, 0x0),
    (Q + "AssetRefWeaponColliderData", "Id", AssetGuidType, 0x0),
    (Q + "AssetRefWeaponColliderID", "Id", AssetGuidType, 0x0),
    (Q + "AssetRefArmamentData", "Id", AssetGuidType, 0x0),
    ("UnityEngine.Matrix4x4", "m00", "System.Single", 0x0),
    (Q + "AssetRefActionData", "Id", AssetGuidType, 0x0),
    (Q + "AssetRefArmamentActionSelectionData", "Id", AssetGuidType, 0x0),
    (Q + "AssetRefEntityData", "Id", AssetGuidType, 0x0),
    (Q + "AssetRefProjectileData", "Id", AssetGuidType, 0x0),
    (Q + "Damage", "Flags", Q + "DamageFlags", 0x8),
    (Q + "Damage", "HitEntity", Entity, 0x28),
    (Q + "Damage", "Amount", FP, 0x30),
    (Q + "Damage", "HitPosition", "Il2CppPhoton.Deterministic.FPVector3", 0xA0),
    (Q + "Damage", "Proxy", Q + "PayloadProxyGroup", 0xB8),
    (Q + "Transform3D", "Position", "Il2CppPhoton.Deterministic.FPVector3", 0x0),
    (Q + "ItemComponent", "Data", Q + "AssetRefHeroItemData", 0x18),
    (Q + "WeaponComponent", "_RuneSlots_", Q + "WeaponComponent+__RuneSlots__e__FixedBuffer", 0x8),
    (Q + "HeroRuneSlot", "IsStaticSlot", Q + "QBoolean", 0x0),
    (Q + "HeroRuneSlot", "SlotOverwritten", Q + "QBoolean", 0x4),
    (Q + "HeroRuneSlot", "Unlocked", Q + "QBoolean", 0x8),
    (Q + "HeroRuneSlot", "Rune", Q + "RuneDataRef", 0xC),
};
foreach (var (t, f, ft, off) in expectedLayouts)
    Check(fields.TryGetValue((t, f), out var info) && info.FieldType == ft && info.Offset == off,
        $"layout {t}.{f} ({ft}) @ 0x{off:X}");

// 4. Audit critical runtime IL2CPP API calls used by NRFWExotics
const string ProjectileEvents = Collections + "List`1<" + Q + "ActionProjectileEvent>";
var expectedCalls = new[]
{
    (Q + "Core.FrameBase", "AddAsset", "Void", false, new[] { Asset, AssetGuidType }),
    (Frame, "get_Game", Q + "MoonQuantumGame", false, Array.Empty<string>()),
    (Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_SessionHandler", "Il2CppSystem.ValueTuple`2<Il2Cppframeworks.session.SessionHandlerState,Il2Cppframeworks.session.SessionHandlerAPI>", false, Array.Empty<string>()),
    ("Il2Cppframeworks.session.SessionHandlerState", "get_CurrentlyBoundHandle", "Il2Cppframeworks.session.Session", false, Array.Empty<string>()),
    ("Il2Cppframeworks.session.Session", "SessionHasManualDestructionInProgress", "System.Boolean", false, Array.Empty<string>()),
    ("Il2Cppframeworks.session.Session", "get_GameStarted", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.TheLoop.ViewFrame", "GetQtnVerified", Frame, false, Array.Empty<string>()),
    (Collections + "List`1", "RemoveAt", "Void", false, new[] { "System.Int32" }),
    (Q + "DynamicAssetDB", "DisposeAsset", "System.Boolean", false, new[] { AssetGuidType }),
    (Q + "InstanceDataStorageSystem+Storage`1", "get_m_storage", Collections + "List`1<!0>", false, Array.Empty<string>()),
    (Q + "DynamicAssetDB", "FindAsset", Asset, false, new[] { AssetGuidType }),
    (Q + "IAssetSerializerExtensions", "AssetToByteArray", Arrays + "Il2CppStructArray`1<System.Byte>", true, new[] { Q + "IAssetSerializer", Asset }),
    (Q + "IAssetSerializerExtensions", "AssetsFromByteArray", Arrays + "Il2CppReferenceArray`1<" + Asset + ">", true, new[] { Q + "IAssetSerializer", Arrays + "Il2CppStructArray`1<System.Byte>" }),
    (Q + "IResourceManager", "GetAsset", Asset, false, new[] { AssetGuidType }),
    (Q + "ActionData", "get_TimelineData", Q + "TimelineActionData", false, Array.Empty<string>()),
    (Q + "TimelineActionData", "get_SpawnEntityEvents", Collections + "List`1<" + Q + "ActionSpawnEntityEvent>", false, Array.Empty<string>()),
    (Q + "ActionSpawnEntityEvent", "get_entityToSpawn", Q + "AssetRefEntityData", false, Array.Empty<string>()),
    (Collections + "List`1", "get_Count", "System.Int32", false, Array.Empty<string>()),
    (Collections + "List`1", "get_Item", "!0", false, new[] { "System.Int32" }),
    (Q + "TimelineActionData", "get_ProjectileEvents", ProjectileEvents, false, Array.Empty<string>()),
    (Q + "TimelineActionData", "set_ProjectileEvents", "Void", false, new[] { ProjectileEvents }),
    (Q + "ActionProjectileEvent", "get_OverrideProjectile", Q + "AssetRefProjectileData", false, Array.Empty<string>()),
    (Q + "RangedAttackData", "get_ProjectileData", Q + "AssetRefProjectileData", false, Array.Empty<string>()),
    (Q + "RangedAttackData", "set_ProjectileData", "Void", false, new[] { Q + "AssetRefProjectileData" }),
    ("Il2CppMoon.Forsaken.ActionView", "get_QuantumAsset", "Il2Cpp.ActionDataAsset", false, Array.Empty<string>()),
    ("UnityEngine.Component", "get_transform", "UnityEngine.Transform", false, Array.Empty<string>()),
    ("UnityEngine.Transform", "get_parent", "UnityEngine.Transform", false, Array.Empty<string>()),
    ("UnityEngine.Object", "get_name", "System.String", false, Array.Empty<string>()),
    (Q + "ActionData", "set_ActionType", "Void", false, new[] { Q + "ActionType" }),
    (Q + "ActionData", "set_ActionArchetype", "Void", false, new[] { Q + "ActionArchetype" }),
    (Q + "ActionData", "get_Animations", Collections + "List`1<" + Q + "Timeline.ActionAnimation>", false, Array.Empty<string>()),
    (Q + "ActionData", "set_Animations", "Void", false, new[] { Collections + "List`1<" + Q + "Timeline.ActionAnimation>" }),
    (Q + "ActionData", "set_Segments", "Void", false, new[] { Collections + "List`1<" + Q + "Timeline.ActionSegment>" }),
    (Q + "ActionData", "set_Actors", "Void", false, new[] { Collections + "List`1<" + Q + "Timeline.ActionActor>" }),
    (Q + "ActionData", "get_Cost", "Il2Cpp.MultiHeroActionCostHelper", false, Array.Empty<string>()),
    (Q + "ActionData", "set_Cost", "Void", false, new[] { "Il2Cpp.MultiHeroActionCostHelper" }),
    (Q + "ActionData", "get_AdditionalCost", "Il2Cpp.MultiHeroActionCostHelper", false, Array.Empty<string>()),
    (Q + "ActionData", "set_AdditionalCost", "Void", false, new[] { "Il2Cpp.MultiHeroActionCostHelper" }),
    (Q + "ChargedMagicActionData", "set_ChargeTime", "Void", false, new[] { FP }),
    (Q + "ChargedMagicActionData", "set_ChargeLevels", "Void", false, new[] { "System.Int32" }),
    (Storage, "Add", Q + "WeaponDataRef", false, new[] { Q + "WeaponData" }),
    (Storage, "Add", Q + "EquipmentDataRef", false, new[] { Q + "EquipmentData" }),
    (Storage, "Add", Q + "ItemDataRef", false, new[] { Q + "ItemData" }),
    (Storage, "Add", Q + "CommodityDataRef", false, new[] { Q + "CommodityData" }),
    (Storage, "Add", Q + "ItemAttachmentsRef", false, new[] { Q + "ItemAttachments" }),
    (Storage, "Add", Q + "RuntimeArmamentRef", false, new[] { Q + "RuntimeArmament" }),
    (Storage, "Resolve", Q + "ItemAttachmentsRef", false, new[] { Q + "ItemAttachmentsId" }),
    (Storage, "Resolve", Q + "RuntimeActivityRef", false, new[] { Q + "RuntimeActivityId" }),
    (Storage, "Resolve", Q + "RuneDataRef", false, new[] { Q + "RuneDataId" }),
    (Q + "ArmamentSystem", "OnInit", "Void", false, new[] { Frame }),
    (Q + "ArmamentSystem", "RebuildWeaponToArmamentLookup", "Void", false, new[] { Frame }),
    (Q + "ArmamentSystem", "TryGetArmamentRef", "System.Boolean", false, new[] { Q + "AssetRefWeaponStaticData", Q + "RuntimeArmamentRef&" }),
    (Q + "WeaponStaticData", "set_Block", "Void", false, new[] { Q + "AssetRefWeaponBlockData" }),
    (Q + "WeaponStaticData", "set_WeaponCollider", "Void", false, new[] { Q + "AssetRefWeaponColliderData" }),
    (Q + "WeaponStaticData", "set_DefaultDamageVisualType", "Void", false, new[] { Q + "DamageVisualType" }),
    (Q + "WeaponStaticData", "set_DamageSchool", "Void", false, new[] { Q + "DamageSchool" }),
    (Q + "HeroRuneData", "set_Actions", "Void", false, new[] { Arrays + "Il2CppStructArray`1<" + Q + "AssetRefActionData>" }),
    (Q + "RuneData", "set_Actions", "Void", false, new[] { Arrays + "Il2CppStructArray`1<" + Q + "AssetRefActionData>" }),
    (Q + "RuntimeArmament", ".ctor", "Void", false, new[] { Frame, Q + "SerializedArmament", Q + "RuntimeArmamentFilter", "System.Int64&" }),
    (Q + "RuntimeArmament", "GetCombo", Arrays + "Il2CppReferenceArray`1<" + Q + "RuntimeActionInfo>", false, new[] { Q + "IAssetResolutionContext", Q + "ArmamentActionType" }),
    (Q + "ActionAndOverride", "New", Arrays + "Il2CppReferenceArray`1<" + Q + "ActionAndOverride>", true, new[] { Arrays + "Il2CppStructArray`1<" + Q + "AssetRefActionData>" }),
    (Q + "BalanceConfigData", "get_Weapon", Q + "BalanceConfigData+WeaponConfig", false, Array.Empty<string>()),
    (Q + "BalanceConfigData+WeaponConfig", "get_CoreStatModifiers", Q + "WeaponTypeCoreStatsModifiers", false, Array.Empty<string>()),
    (Q + "VendorTableData", "set_Items", "Void", false, new[] { Arrays + "Il2CppReferenceArray`1<" + Q + "VendorTableData+VendorTableItem>" }),
    (Q + "ItemsAPI", "Create", Entity, true, new[] { Frame, Q + "HeroItemData", "System.Int32", Q + "ItemRarity", Q + "NewInventoryItemSource" }),
    (Q + "InventoryAPI", "TransferCount", "Il2CppSystem.ValueTuple`2<" + Entity + ",System.Int32>", true,
        new[] { Frame, Entity, Entity, "System.Int32", Q + "NewInventoryItemSource", "System.Boolean", "System.Boolean", "System.Boolean" }),
    (Q + "InventoryAPI", "GetInventoryEntity", Entity, true, new[] { Frame, Entity }),
    (Q + "InventoryAPI", "GetItemMatchingCount", "System.Int32", true, new[] { Frame, Entity, Q + "AssetRefHeroItemData", "System.Boolean" }),
    ("Il2CppMoon.Forsaken.InventoryHelper", "get_s_hierarchicalItemTypeMap", Collections + "Dictionary`2<" + Q + "AssetRefHeroItemData,System.Int32>", true, Array.Empty<string>()),
    (Resolver, "TryFindWrapperImpl", "System.Boolean", false, new[] { AssetGuidType, "Il2Cpp.AssetBase&", "System.Boolean" }),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_Active", "Il2CppMoon.TheLoop.ViewFrame", true, Array.Empty<string>()),
    ("Il2CppMoon.SerializableGuid", ".ctor", "Void", false, new[] { "System.UInt64", "System.UInt64" }),
    ("UnityEngine.ImageConversion", "LoadImage", "System.Boolean", true, new[] { "UnityEngine.Texture2D", Arrays + "Il2CppStructArray`1<System.Byte>", "System.Boolean" }),
    ("Il2Cpp.HeroItemDataAsset", "set_PrefabRef", "Void", false, new[] { "Il2CppMoon.Pooling.PooledPrefabRef" }),
    ("Il2Cpp.HeroItemDataAsset", "set_ItemNameMsg", "Void", false, new[] { "Il2CppMoon.Forsaken.LocalizedMessage" }),
    ("Il2Cpp.HeroItemDataAsset", "set_ItemIcon", "Void", false, new[] { "UnityEngine.Sprite" }),
    ("Il2Cpp.HeroItemDataAsset", "set_ItemTexture", "Void", false, new[] { "UnityEngine.Sprite" }),
    ("Il2Cpp.WeaponStaticDataAsset", "set_Moveset", "Void", false, new[] { "Il2Cpp.WeaponStaticDataAsset+MovesetLabel" }),
    (Q + "WeaponStaticData", "set_BackstabClass", "Void", false, new[] { Q + "WeaponClass" }),
    (Q + "WeaponStaticData", "set_DefaultDamageVisualType", "Void", false, new[] { Q + "DamageVisualType" }),
    (Q + "WeaponStaticData", "set_WeaponCollider", "Void", false, new[] { Q + "AssetRefWeaponColliderData" }),
    (Q + "WeaponColliderData", "get_Colliders", Arrays + "Il2CppReferenceArray`1<" + Q + "WeaponColliderData+WeaponCollider>", false, Array.Empty<string>()),
    (Q + "WeaponColliderData+WeaponCollider", "set_Extents", "Void", false, new[] { "Il2CppPhoton.Deterministic.FPVector3" }),
    (Q + "WeaponColliderData+WeaponCollider", "set_Offset", "Void", false, new[] { "Il2CppPhoton.Deterministic.FPVector3" }),
    (Q + "FinisherWeaponConfig", "get_FinisherPairs", Arrays + "Il2CppReferenceArray`1<" + Q + "FinisherWeaponConfig+WeaponFinisherPair>", false, Array.Empty<string>()),
    (Q + "FinisherWeaponConfig", "set_FinisherPairs", "Void", false, new[] { Arrays + "Il2CppReferenceArray`1<" + Q + "FinisherWeaponConfig+WeaponFinisherPair>" }),
    ("Il2CppMoon.Forsaken.HeroItemView", "get_IsSheated", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "get_WeaponData", Q + "AssetRefWeaponStaticData", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "set_WeaponData", "Void", false, new[] { Q + "AssetRefWeaponStaticData" }),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "get_RightHandWeapon", "Il2CppMoon.Forsaken.CharacterWeapon", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "get_LeftHandWeapon", "Il2CppMoon.Forsaken.CharacterWeapon", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect", "get_ElementsRoot", "UnityEngine.Transform", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect", "get_ElementsRootFollow", "Il2CppMoon.UberTransformFollow", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect", "get_Elements", Arrays + "Il2CppReferenceArray`1<Il2CppMoon.Forsaken.Effects.EnchantmentEffectElement>", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect", "get_m_meleeEffects", "Il2CppMoon.Forsaken.Effects.MeleeEffects", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect", "get_m_isAttached", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.UberTransformFollow", "ClearTargets", "Void", false, Array.Empty<string>()),
    ("Il2CppMoon.UberTransformFollow", "AddTarget", "Void", false, new[] { "UnityEngine.Transform" }),
    ("UnityEngine.SkinnedMeshRenderer", "set_sharedMesh", "Void", false, new[] { "UnityEngine.Mesh" }),
    ("UnityEngine.SkinnedMeshRenderer", "set_bones", "Void", false, new[] { Arrays + "Il2CppReferenceArray`1<UnityEngine.Transform>" }),
    ("UnityEngine.SkinnedMeshRenderer", "set_rootBone", "Void", false, new[] { "UnityEngine.Transform" }),
    ("UnityEngine.SkinnedMeshRenderer", "set_updateWhenOffscreen", "Void", false, new[] { "System.Boolean" }),
    ("UnityEngine.Mesh", "get_isReadable", "System.Boolean", false, Array.Empty<string>()),
    ("UnityEngine.Mesh", "get_bindposes", Arrays + "Il2CppStructArray`1<UnityEngine.Matrix4x4>", false, Array.Empty<string>()),
    ("UnityEngine.Mesh", "set_colors32", "Void", false, new[] { Arrays + "Il2CppStructArray`1<UnityEngine.Color32>" }),
    ("UnityEngine.Mesh", "RecalculateBounds", "Void", false, Array.Empty<string>()),
    ("UnityEngine.Renderer", "HasPropertyBlock", "System.Boolean", false, Array.Empty<string>()),
    ("UnityEngine.Renderer", "GetPropertyBlock", "Void", false, new[] { "UnityEngine.MaterialPropertyBlock" }),
    ("UnityEngine.Renderer", "SetPropertyBlock", "Void", false, new[] { "UnityEngine.MaterialPropertyBlock" }),
    ("UnityEngine.Renderer", "set_sharedMaterials", "Void", false, new[] { Arrays + "Il2CppReferenceArray`1<UnityEngine.Material>" }),
    ("UnityEngine.Renderer", "set_shadowCastingMode", "Void", false, new[] { "UnityEngine.Rendering.ShadowCastingMode" }),
    ("UnityEngine.Renderer", "set_receiveShadows", "Void", false, new[] { "System.Boolean" }),
    ("UnityEngine.Renderer", "set_renderingLayerMaskExt", "Void", false, new[] { "System.UInt32" }),
    ("UnityEngine.ParticleSystem+ShapeModule", "set_mesh", "Void", false, new[] { "UnityEngine.Mesh" }),
    ("UnityEngine.ImageConversion", "LoadImage", "System.Boolean", true, new[] { "UnityEngine.Texture2D", Arrays + "Il2CppStructArray`1<System.Byte>", "System.Boolean" }),
    ("UnityEngine.Sprite", "Create", "UnityEngine.Sprite", true, new[] { "UnityEngine.Texture2D", "UnityEngine.Rect", "UnityEngine.Vector2", "System.Single" }),
    ("Il2Cpp.WeaponEnchantments", "get_m_itemRef", Entity, false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.MeleeEffects", "get_m_heroWeaponView", "Il2CppMoon.Forsaken.HeroWeaponView", false, Array.Empty<string>()),
    (Q + "DamageResolverSystem", "ResolveDamage", "Void", true, new[] { Frame, Q + "Damage&", Q + "DamageResponse&" }),
    (Q + "PayloadProxyGroup", "TryGetProxyOfType", "System.Boolean", false, new[] { Q + "ProxyTypeFlags", Entity + "&" }),
    (Q + "ComponentTypeId", "GetComponentIndex", "System.Int32", true, new[] { "System.String" }),
    (Q + "Core.FrameBase", "Has", "System.Boolean", false, new[] { Entity, "System.Int32" }),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "get_HeroPelvisJoint", "UnityEngine.Transform", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "get_PredictedFrame", Frame, false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "get_VerifiedFrame", Frame, false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "get_OwnerEntity", Entity, false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "get_MeleeEffects", "Il2CppMoon.Forsaken.Effects.MeleeEffects", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.MeleeEffects", "get_AttackActive", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.MeleeEffects", "get_CollisionActive", "System.Boolean", false, Array.Empty<string>()),
};
foreach (var (t, m, ret, st, par) in expectedCalls)
    Check(methods.Count(x => x.Type == t && x.Method == m && x.Return == ret && x.Static == st && x.Args.SequenceEqual(par)) == 1,
        $"call {t}.{m}({string.Join(", ", par)}) -> {ret}");

// 5. Inspect built NRFWExotics.dll PE metadata, patch surface, and IL unstripping-stub scan
Check(File.Exists(pluginDll), "built NRFWExotics.dll exists");
using (var ps = File.OpenRead(pluginDll))
using (var ppe = new PEReader(ps))
{
    var pr = ppe.GetMetadataReader();
    string asmName = pr.GetString(pr.GetAssemblyDefinition().Name);
    Check(asmName == "NRFWExotics", $"AssemblyName == NRFWExotics (actual={asmName})");

    var asmRefs = pr.AssemblyReferences.Select(rh => pr.GetString(pr.GetAssemblyReference(rh).Name)).ToHashSet();
    Check(!asmRefs.Contains("CrucibleUnlock"), "no reference to CrucibleUnlock");
    Check(!asmRefs.Contains("NRFWNecromancy"), "no reference to NRFWNecromancy");
    Check(!asmRefs.Contains("NRFWArsenal"), "no reference to NRFWArsenal");
    Check(!asmRefs.Contains("NRFWWeapons"), "no reference to NRFWWeapons");
    Check(asmRefs.Contains("0Harmony") && asmRefs.Contains("MelonLoader"), "references 0Harmony & MelonLoader");

    bool hasMelonInfo = false;
    bool hasInfoVersion = false;
    int harmonyAttrCount = 0;
    foreach (var cah in pr.CustomAttributes)
    {
        var ca = pr.GetCustomAttribute(cah);
        if (ca.Constructor.Kind != HandleKind.MemberReference) continue;
        var mr = pr.GetMemberReference((MemberReferenceHandle)ca.Constructor);
        if (mr.Parent.Kind != HandleKind.TypeReference) continue;
        string attrType = pr.GetString(pr.GetTypeReference((TypeReferenceHandle)mr.Parent).Name);
        if (attrType.Contains("HarmonyPatch", StringComparison.Ordinal)) ++harmonyAttrCount;
        if (attrType == "MelonInfoAttribute") hasMelonInfo = true;
        if (attrType == "AssemblyInformationalVersionAttribute")
        {
            var br = pr.GetBlobReader(ca.Value);
            if (br.ReadUInt16() == 1)
            {
                string ver = br.ReadSerializedString();
                if (ver != null && ver.StartsWith(ExoticsPolicy.Version, StringComparison.Ordinal))
                    hasInfoVersion = true;
            }
        }
    }
    Check(hasMelonInfo, "MelonInfoAttribute present");
    Check(hasInfoVersion, $"AssemblyInformationalVersion starts with {ExoticsPolicy.Version}");
    Check(harmonyAttrCount == 0, "no un-audited [HarmonyPatch] attributes (all hooks use PatchPrefix/PatchPostfix)");

    // Verify exact PatchPrefix/PatchPostfix IL call sites in ExoticsMod (15 sim/view patches on 14 targets + 2 deferred text patches = 17)
    int patchHelperCalls = 0;
    foreach (var th in pr.TypeDefinitions)
    {
        var td = pr.GetTypeDefinition(th);
        if (pr.GetString(td.Name) != "ExoticsMod") continue;
        foreach (var mh in td.GetMethods())
        {
            var md = pr.GetMethodDefinition(mh);
            string mn = pr.GetString(md.Name);
            if (mn is not ("OnInitializeMelon" or "TryInstallDeferredTextHooks")) continue;
            if (md.RelativeVirtualAddress == 0) continue;
            var il = ppe.GetMethodBody(md.RelativeVirtualAddress).GetILBytes();
            for (int i = 0; i + 4 < il.Length; ++i)
            {
                if (il[i] == 0x28)
                {
                    int token = BitConverter.ToInt32(il, i + 1);
                    if ((token >> 24) == 0x06)
                    {
                        var targetHandle = MetadataTokens.MethodDefinitionHandle(token & 0x00FFFFFF);
                        if (targetHandle.IsNil) continue;
                        string targetName = pr.GetString(pr.GetMethodDefinition(targetHandle).Name);
                        if (targetName is "PatchPostfix" or "PatchPrefix")
                            ++patchHelperCalls;
                    }
                }
            }
        }
    }
    Check(patchHelperCalls == 17, $"ExoticsMod IL PatchPrefix/PatchPostfix call sites ({patchHelperCalls}) == 17 (15 sim/view + 2 text across 16 hook targets)");

    var manifestResources = pr.ManifestResources.Select(mrh => pr.GetString(pr.GetManifestResource(mrh).Name)).ToHashSet(StringComparer.Ordinal);
    Check(manifestResources.Contains(ExoticsPolicy.PlagueWhipIconResourceName),
        $"embedded resource {ExoticsPolicy.PlagueWhipIconResourceName} present in NRFWExotics.dll");
    Check(manifestResources.Contains(JawGutterPolicy.HookshotIconResourceName),
        $"embedded resource {JawGutterPolicy.HookshotIconResourceName} present in NRFWExotics.dll");
    Check(manifestResources.Contains(JawGutterPolicy.SpinIconResourceName),
        $"embedded resource {JawGutterPolicy.SpinIconResourceName} present in NRFWExotics.dll");
    foreach (var pipe in ExoticsPolicy.CustomPipes)
        Check(manifestResources.Contains(pipe.IconResourceName), $"embedded PNG resource present: {pipe.IconResourceName}");

    // IL unstripping-stub scanner with negative self-check
    Check(interopStubs.TryGetValue(("UnityEngine.Transform", "SetParent", "Void", "UnityEngine.Transform,System.Boolean"), out bool knownStub) && knownStub,
        "IL unstripping-stub scanner self-check detects known stub UnityEngine.Transform.SetParent(Transform, bool)");

    int scannedInteropCalls = 0;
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
            !scopeAsm.StartsWith("Il2Cpp", StringComparison.Ordinal)) continue;
        string methodName = pr.GetString(mr.Name);
        var sg = mr.DecodeMethodSignature(p, null);
        string argSig = string.Join(",", sg.ParameterTypes);
        bool? stubState = LookupStub(interopStubs, interopBases, targetType, methodName, sg.ReturnType, argSig, isGenericParent);
        if (stubState is null)
        {
            unresolvedInterop.Add($"{scopeAsm}!{targetType}.{methodName}({argSig}) -> {sg.ReturnType}");
            continue;
        }
        ++scannedInteropCalls;
        if (stubState.Value) foundStubs.Add($"{scopeAsm}!{targetType}.{methodName}({argSig})");
    }
    Check(scannedInteropCalls > 50, $"IL unstripping-stub scanner checked {scannedInteropCalls} referenced Unity/IL2CPP methods");
    Check(unresolvedInterop.Count == 0, "all referenced Unity/IL2CPP methods resolved in vendor/generated" +
        (unresolvedInterop.Count > 0 ? ": " + string.Join("; ", unresolvedInterop.Take(5)) : ""));
    Check(foundStubs.Count == 0, "compiled NRFWExotics.dll calls zero 'Method unstripping failed' stubs" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));
}

Console.WriteLine($"ExoticsHookAudit: passed={passed} failures={failures}");
return failures == 0 ? 0 : 1;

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
