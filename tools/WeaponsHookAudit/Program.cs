using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using NRFWWeapons;

// Pure System.Reflection.Metadata audit: never loads an inspected game or plugin assembly.
// args: <vendor/generated dir> <built NRFWWeapons.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: WeaponsHookAudit <vendor/generated dir> <NRFWWeapons.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginDll = args[1];

var p = new Names();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var fields = new Dictionary<(string Type, string Field), (string FieldType, int Offset, int? EnumInt)>();
var types = new HashSet<string>();

string[] assemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cppmoon.common",
    "Il2Cpp__forsaken",
    "Il2Cpp__animation",
    "Il2Cpp__timeline",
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

foreach (string asm in assemblies)
{
    string dllPath = Path.Combine(generatedDir, asm + ".dll");
    using var stream = File.OpenRead(dllPath);
    using var pe = new PEReader(stream);
    var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        string tn;
        try { tn = p.GetTypeFromDefinition(r, th, 0); }
        catch { continue; }
        types.Add(tn);
        var td = r.GetTypeDefinition(th);
        foreach (var mh in td.GetMethods())
        {
            var m = r.GetMethodDefinition(mh);
            var sg = m.DecodeSignature(p, null);
            methods.Add((tn, r.GetString(m.Name), sg.ReturnType, sg.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(MethodAttributes.Static)));
        }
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

// 1. Audit all declared Harmony hook targets against generated game assemblies
Check(WeaponsPolicy.Hooks.Length == 19, "19 Harmony hooks declared in WeaponsPolicy.Hooks");
foreach (var h in WeaponsPolicy.Hooks)
{
    int count = methods.Count(m => m.Type == h.Type && m.Method == h.Method && m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(count == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique");
}

// 2. Audit enum constants relied upon by WeaponsPolicy
var expectedEnums = new[]
{
    (Q + "WeaponClass", "DoubleDagger", WeaponsPolicy.WeaponClassDoubleDagger),
    (Q + "WeaponClass", "Bow", WeaponsPolicy.WeaponClassBow),
    (Q + "WeaponClass", "Greatbow", WeaponsPolicy.WeaponClassGreatbow),
    (Q + "WeaponClass", "Crossbow", WeaponsPolicy.WeaponClassCrossbow),
    (Q + "WeaponClass", "Nunchaku", WeaponsPolicy.WeaponClassNunchaku),
    (Q + "WeaponClass", "Katana", WeaponsPolicy.WeaponClassKatana),
    (Q + "WeaponType", "Crossbow", WeaponsPolicy.WeaponTypeCrossbow),
    (Q + "WeaponType", "CurvedGreatsword", WeaponsPolicy.WeaponTypeCurvedGreatsword),
    (Q + "WeaponType", "GreatBow", WeaponsPolicy.WeaponTypeGreatBow),
    (Q + "WeaponType", "DoubleDagger", WeaponsPolicy.WeaponTypeDoubleDagger),
    (Q + "WeaponType", "Nunchaku", WeaponsPolicy.WeaponTypeNunchaku),
    (Q + "WeaponType", "Katana", WeaponsPolicy.WeaponTypeKatana),
    (Q + "HandType", "TwoHandedMeleeWeapon", WeaponsPolicy.HandTypeTwoHandedMelee),
    (Q + "HandType", "RangedMainHandWeapon", WeaponsPolicy.HandTypeRangedMainHand),
    ("Il2Cpp.WeaponStaticDataAsset+MovesetLabel", "Katana", WeaponsPolicy.MovesetKatana),
    ("Il2Cpp.WeaponStaticDataAsset+MovesetLabel", "HandToHand", WeaponsPolicy.MovesetHandToHand),
    ("Il2Cpp.WeaponStaticDataAsset+MovesetLabel", "Crossbow", WeaponsPolicy.MovesetCrossbow),
    (Q + "ArmamentActionType", "Specials", WeaponsPolicy.ActionTypeSpecials),
    (Q + "ArmamentActionType", "NormalCombos", WeaponsPolicy.ActionTypeNormalCombos),
    (Q + "ArmamentActionType", "RunCombos", WeaponsPolicy.ActionTypeRunCombos),
    (Q + "ArmamentActionType", "QuickstepCombos", WeaponsPolicy.ActionTypeQuickstepCombos),
    (Q + "ArmamentActionType", "RollCombos", WeaponsPolicy.ActionTypeRollCombos),
    (Q + "ArmamentActionType", "Knockdowns", WeaponsPolicy.ActionTypeKnockdowns),
    (Q + "ArmamentActionType", "PlungeAttacks", WeaponsPolicy.ActionTypePlungeAttacks),
    (Q + "ArmamentActionType", "Parries", WeaponsPolicy.ActionTypeParries),
    (Q + "ItemStatType", "Damage", 1),
    (Q + "ItemStatType", "AttackStaminaCost", 3),
    (Q + "AttributeMask", "Strength", WeaponsPolicy.AttrStrength),
    (Q + "AttributeMask", "Dexterity", WeaponsPolicy.AttrDexterity),
    (Q + "DamageVisualType", "Pierce", WeaponsPolicy.DamageVisualTypePierce),
    (Q + "DamageVisualType", "SlashLight", WeaponsPolicy.DamageVisualTypeSlashLight),
    (Q + "DamageVisualType", "CrushLight", WeaponsPolicy.DamageVisualTypeCrushLight),
    (Q + "ItemRarity", "White", WeaponsPolicy.GrantedWeaponRarity),
    ("Il2CppMoon.OffsetSpace", "Local", 1),
    (Q + "CharacterBoneId", "RightHandWeaponSocket", WeaponsPolicy.CharacterBoneRightHandSocket),
    (Q + "CharacterBoneId", "LeftHandWeaponSocket", WeaponsPolicy.CharacterBoneLeftHandSocket),
    (Q + "QuantumActionSectionId", "InterruptibleByAll", WeaponsPolicy.ActionSectionInterruptibleByAll),
    (Q + "QuantumActionSectionId", "InterruptibleByMovement", WeaponsPolicy.ActionSectionInterruptibleByMovement),
    (Q + "QuantumActionSectionId", "InterruptibleByAction", WeaponsPolicy.ActionSectionInterruptibleByAction),
    (Q + "QuantumActionSectionId", "InterruptibleByNextAttack", WeaponsPolicy.ActionSectionInterruptibleByNextAttack),
    (Q + "QuantumActionSectionId", "AllowActionQueueing", WeaponsPolicy.ActionSectionAllowActionQueueing),
    (Q + "DamageSchool", "Heat", NunchakuDualThrowPolicy.DamageSchoolHeat),
    (Q + "DamageVisualType", "Fire", NunchakuDualThrowPolicy.DamageVisualTypeFire),
    (Q + "ProjectileMode", "Linear", NunchakuDualThrowPolicy.ProjectileModeLinear),
    (Q + "ProjectileCollisionResponseType", "Pierce", NunchakuDualThrowPolicy.ProjectileResponsePierce),
    (Q + "ProjectileCollisionResponseType", "Stop", NunchakuDualThrowPolicy.ProjectileResponseStop),
    ("UnityEngine.LightType", "Point", 2),
    ("UnityEngine.LightShadows", "None", 0),
};
foreach (var (t, f, val) in expectedEnums)
    Check(fields.TryGetValue((t, f), out var info) && info.EnumInt == val, $"enum {t}.{f} == {val}");

// 3. Audit native struct field offsets & types
var expectedLayouts = new[]
{
    (AssetGuidType, "Value", "System.Int64", 0x0),
    (Entity, "Raw", "System.UInt64", 0x0),
    (FP, "RawValue", "System.Int64", 0x0),
    ("Il2CppPhoton.Deterministic.FPVector3", "X", FP, 0x0),
    ("Il2CppPhoton.Deterministic.FPVector3", "Y", FP, 0x8),
    ("Il2CppPhoton.Deterministic.FPVector3", "Z", FP, 0x10),
    (Q + "ItemType", "WeaponType", Q + "WeaponType", 0x1C),
    ("Il2CppMoon.SerializableGuid", "m_data1", "System.UInt64", 0x0),
    ("Il2CppMoon.SerializableGuid", "m_data2", "System.UInt64", 0x8),
    ("Il2CppMoon.Pooling.PooledPrefabRef", "Guid", "Il2CppMoon.SerializableGuid", 0x0),
    (Q + "ItemCoreStatScalingModifier", "ValueMultiplier", FP, 0x10),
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
    (Q + "AssetRefArmamentData", "Id", AssetGuidType, 0x0),
    (Q + "AssetRefActionData", "Id", AssetGuidType, 0x0),
    (Q + "AssetRefArmamentActionSelectionData", "Id", AssetGuidType, 0x0),
    (Q + "AssetRefWeaponColliderData", "Id", AssetGuidType, 0x0),
    (Q + "AssetRefWeaponColliderID", "Id", AssetGuidType, 0x0),
    (Q + "AssetRefArmamentFilterData", "Id", AssetGuidType, 0x0),
    (Q + "DamageBalanceData", "DamageSchool", Q + "DamageSchool", 0x40),
    (Q + "DamageBalanceData", "VisualType", Q + "DamageVisualType", 0x4C),
    (Q + "EntityDataId", "InternalId", "System.Int64", 0x0),
    (Q + "AssetRefProjectileData", "Id", AssetGuidType, 0x0),
    (Q + "AssetRefHeroRuneData", "Id", AssetGuidType, 0x0),
    (Q + "ProjectileComponent", "DamageId", "System.Int32", 0x0C),
    (Q + "ProjectileComponent", "State", Q + "ProjectileState", 0x14),
    (Q + "ProjectileComponent", "Data", Q + "AssetRefProjectileData", 0x20),
    (Q + "ProjectileComponent", "InstigatorRef", Entity, 0x30),
    (Q + "ProjectileComponent", "StateTime", FP, 0x60),
    (Q + "ProjectileComponent", "Velocity", "Il2CppPhoton.Deterministic.FPVector3", 0xB0),
    (Q + "TransformComponent", "RawPosition", "Il2CppPhoton.Deterministic.FPVector3", 0x08),
    (Q + "ActionComponent", "CurrentExecutionRequestId", Q + "ActionComponent+_CurrentExecutionRequestId_e__FixedBuffer", 0x14),
};
foreach (var (t, f, ft, off) in expectedLayouts)
    Check(fields.TryGetValue((t, f), out var info) && info.FieldType == ft && info.Offset == off,
        $"layout {t}.{f} ({ft}) @ 0x{off:X}");

// 4. Audit critical runtime methods called by NRFWWeapons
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
    (Storage, "Add", Q + "WeaponDataRef", false, new[] { Q + "WeaponData" }),
    (Storage, "Add", Q + "EquipmentDataRef", false, new[] { Q + "EquipmentData" }),
    (Storage, "Add", Q + "ItemDataRef", false, new[] { Q + "ItemData" }),
    (Storage, "Add", Q + "CommodityDataRef", false, new[] { Q + "CommodityData" }),
    (Storage, "Add", Q + "ItemAttachmentsRef", false, new[] { Q + "ItemAttachments" }),
    (Storage, "Add", Q + "RuntimeArmamentRef", false, new[] { Q + "RuntimeArmament" }),
    (Storage, "Resolve", Q + "ItemAttachmentsRef", false, new[] { Q + "ItemAttachmentsId" }),
    (Storage, "Resolve", Q + "RuntimeActivityRef", false, new[] { Q + "RuntimeActivityId" }),
    (Q + "ArmamentSystem", "RebuildWeaponToArmamentLookup", "Void", false, new[] { Frame }),
    (Q + "ArmamentSystem", "TryGetArmamentRef", "System.Boolean", false, new[] { Q + "AssetRefWeaponStaticData", Q + "RuntimeArmamentRef&" }),
    (Q + "RuntimeArmament", ".ctor", "Void", false, new[] { Frame, Q + "SerializedArmament", Q + "RuntimeArmamentFilter", "System.Int64&" }),
    (Q + "RuntimeArmament", "GetCombo", Arrays + "Il2CppReferenceArray`1<" + Q + "RuntimeActionInfo>", false, new[] { Q + "IAssetResolutionContext", Q + "ArmamentActionType" }),
    (Q + "ActionAndOverride", "New", Arrays + "Il2CppReferenceArray`1<" + Q + "ActionAndOverride>", true, new[] { Arrays + "Il2CppStructArray`1<" + Q + "AssetRefActionData>" }),
    (Q + "BalanceConfigData", "get_Weapon", Q + "BalanceConfigData+WeaponConfig", false, Array.Empty<string>()),
    (Q + "BalanceConfigData+WeaponConfig", "get_CoreStatModifiers", Q + "WeaponTypeCoreStatsModifiers", false, Array.Empty<string>()),
    (Q + "InstanceDataStorageSystem+Storage`1", "get_m_lookup", Collections + "Dictionary`2<System.Int64,System.Int32>", false, Array.Empty<string>()),
    (Storage, "Resolve", Q + "RuneDataRef", false, new[] { Q + "RuneDataId" }),
    (Q + "WeaponStaticData", "set_BackstabClass", "Void", false, new[] { Q + "WeaponClass" }),
    (Q + "WeaponStaticData", "set_DefaultDamageVisualType", "Void", false, new[] { Q + "DamageVisualType" }),
    (Q + "WeaponStaticData", "set_WeaponCollider", "Void", false, new[] { Q + "AssetRefWeaponColliderData" }),
    (Q + "ActionData", "get_DamageConfig", Q + "ActionDamageConfig", false, Array.Empty<string>()),
    (Q + "ActionDamageConfig", "get_Damage", Q + "DamageBalanceData", false, Array.Empty<string>()),
    (Q + "ActionDamageConfig", "set_Damage", "Void", false, new[] { Q + "DamageBalanceData" }),
    (Q + "ItemAttachments", "get_UpgradesData", Q + "UpgradesDataRef", false, Array.Empty<string>()),
    (Q + "ItemAttachments", "set_UpgradesData", "Void", false, new[] { Q + "UpgradesDataRef" }),
    (Q + "UpgradesDataRef", "get_IsDefault", "System.Boolean", false, Array.Empty<string>()),
    (Q + "ArmamentSystem", "get_Filters", Arrays + "Il2CppReferenceArray`1<" + Q + "RuntimeArmamentFilter>", false, Array.Empty<string>()),
    (Q + "RuntimeArmamentFilter", "get_Data", Q + "AssetRefArmamentFilterData", false, Array.Empty<string>()),
    (Q + "RuntimeArmamentFilter", "get_Parent", Q + "RuntimeArmamentFilter", false, Array.Empty<string>()),
    (Q + "RuntimeArmamentFilter", "get_Children", Collections + "List`1<" + Q + "RuntimeArmamentFilter>", false, Array.Empty<string>()),
    (Q + "FinisherWeaponConfig", "get_FinisherPairs", Arrays + "Il2CppReferenceArray`1<" + Q + "FinisherWeaponConfig+WeaponFinisherPair>", false, Array.Empty<string>()),
    (Q + "FinisherWeaponConfig", "set_FinisherPairs", "Void", false, new[] { Arrays + "Il2CppReferenceArray`1<" + Q + "FinisherWeaponConfig+WeaponFinisherPair>" }),
    (Q + "FinisherWeaponConfig+WeaponFinisherPair", ".ctor", "Void", false, Array.Empty<string>()),
    (Q + "FinisherWeaponConfig+WeaponFinisherPair", "get_Class", Q + "WeaponClass", false, Array.Empty<string>()),
    (Q + "FinisherWeaponConfig+WeaponFinisherPair", "set_Class", "Void", false, new[] { Q + "WeaponClass" }),
    (Q + "FinisherWeaponConfig+WeaponFinisherPair", "get_PairedAction", Q + "AssetRefFinisherPairedActionData", false, Array.Empty<string>()),
    (Q + "FinisherWeaponConfig+WeaponFinisherPair", "set_PairedAction", "Void", false, new[] { Q + "AssetRefFinisherPairedActionData" }),
    (Q + "ItemsAPI", "GetAttachments", Q + "ItemAttachments", true, new[] { Frame, Entity }),
    ("Il2Cppframeworks.armaments.RuntimeArmamentView", ".ctor", "Void", false, Array.Empty<string>()),
    ("Il2Cppframeworks.armaments.RuntimeArmamentView", "get_Parent", "Il2Cppframeworks.armaments.RuntimeArmamentViewFilter", false, Array.Empty<string>()),
    ("Il2Cppframeworks.armaments.RuntimeArmamentView", "set_Data", "Void", false, new[] { Q + "AssetRefArmamentData" }),
    ("Il2Cppframeworks.armaments.RuntimeArmamentView", "set_Filter", "Void", false, new[] { Q + "AssetRefArmamentFilterData" }),
    ("Il2Cppframeworks.armaments.RuntimeArmamentView", "set_Weapon", "Void", false, new[] { Q + "AssetRefWeaponStaticData" }),
    ("Il2Cppframeworks.armaments.RuntimeArmamentView", "set_Parent", "Void", false, new[] { "Il2Cppframeworks.armaments.RuntimeArmamentViewFilter" }),
    ("Il2Cppframeworks.armaments.RuntimeArmamentView", "set_ParentViewFilterIndex", "Void", false, new[] { "System.Int32" }),
    ("Il2Cppframeworks.armaments.RuntimeArmamentViewFilter", "get_Data", Q + "AssetRefArmamentFilterData", false, Array.Empty<string>()),
    ("Il2Cppframeworks.armaments.RuntimeArmamentViewFilter", "get_Parent", "Il2Cppframeworks.armaments.RuntimeArmamentViewFilter", false, Array.Empty<string>()),
    ("Il2Cppframeworks.armaments.RuntimeArmamentViewFilter", "get_Children", Collections + "List`1<Il2Cppframeworks.armaments.RuntimeArmamentViewFilter>", false, Array.Empty<string>()),
    (Q + "WeaponColliderData", "get_Colliders", Arrays + "Il2CppReferenceArray`1<" + Q + "WeaponColliderData+WeaponCollider>", false, Array.Empty<string>()),
    (Q + "ActionData", "get_TimelineData", Q + "TimelineActionData", false, Array.Empty<string>()),
    (Q + "ActionData", "get_Animations", Collections + "List`1<" + Q + "Timeline.ActionAnimation>", false, Array.Empty<string>()),
    (Q + "Timeline.ActionAnimation", "get_Animation", Q + "AssetRefQuantumAnimationData", false, Array.Empty<string>()),
    (Q + "TimelineActionData", "set_Duration", "Void", false, new[] { FP }),
    (Q + "TimelineActionData", "get_RmCurve", Q + "RootMotionCurve", false, Array.Empty<string>()),
    (Q + "ActionSection2", ".ctor", "Void", false, Array.Empty<string>()),
    (Q + "QuantumAnimationData", "get_RootMotion", Q + "RootMotionCurve", false, Array.Empty<string>()),
    (Q + "QuantumAnimationData", "GetBoneInfo", "System.Boolean", false, new[] { Q + "CharacterBoneId", Q + "QuantumAnimationData+BoneInfo&" }),
    (Q + "FPVector3Curve", ".ctor", "Void", false, Array.Empty<string>()),
    (Q + "FPQuaternionCurve", ".ctor", "Void", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.HeroItemView", "get_IsSheated", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.HeroItemView", "get_ItemEntity", Entity, false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "get_WeaponData", Q + "AssetRefWeaponStaticData", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "set_WeaponData", "Void", false, new[] { Q + "AssetRefWeaponStaticData" }),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "get_RightHandWeapon", "Il2CppMoon.Forsaken.CharacterWeapon", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "get_LeftHandWeapon", "Il2CppMoon.Forsaken.CharacterWeapon", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.HeroWeaponView", "get_MeleeEffects", "Il2CppMoon.Forsaken.Effects.MeleeEffects", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.MeleeEffects", "get_m_all", Collections + "List`1<Il2CppMoon.Forsaken.Effects.MeleeEffects>", true, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.MeleeEffects", "get_m_heroWeaponView", "Il2CppMoon.Forsaken.HeroWeaponView", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.MeleeEffects", "get_WeaponRenderer", "UnityEngine.Renderer", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.MeleeEffects", "get_IsBlunt", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.MeleeEffects", "set_IsBlunt", "Void", false, new[] { "System.Boolean" }),
    ("Il2CppMoon.Forsaken.Effects.MeleeEffects", "get_m_enchantmentEffects", Collections + "List`1<Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect>", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect", "get_m_isAttached", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect", "get_m_meleeEffects", "Il2CppMoon.Forsaken.Effects.MeleeEffects", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect", "get_Elements", Arrays + "Il2CppReferenceArray`1<Il2CppMoon.Forsaken.Effects.EnchantmentEffectElement>", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect", "get_ElementsRoot", "UnityEngine.Transform", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect", "get_ElementsRootFollow", "Il2CppMoon.UberTransformFollow", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.WeaponEnchantmentEffect", "get_ElementsRootVerticalSizeOffset", "System.Single", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.EnchantmentEffectElement", "get_IsMeshParticles", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.EnchantmentEffectElement", "get_Particles", "UnityEngine.ParticleSystem", false, Array.Empty<string>()),
    ("Il2CppMoon.Forsaken.Effects.EnchantmentEffectElement", "get_FollowWeaponRoot", "Il2CppMoon.UberTransformFollow", false, Array.Empty<string>()),
    ("Il2CppMoon.UberTransformFollow", "ClearTargets", "Void", false, Array.Empty<string>()),
    ("Il2CppMoon.UberTransformFollow", "AddTarget", "Void", false, new[] { "UnityEngine.Transform" }),
    ("Il2CppMoon.UberTransformFollow", "get_m_targets", Collections + "List`1<UnityEngine.Transform>", false, Array.Empty<string>()),
    ("Il2CppMoon.UberTransformFollow", "set_OffsetSpace", "Void", false, new[] { "Il2CppMoon.OffsetSpace" }),
    ("Il2CppMoon.UberTransformFollow", "set_PositionOffset", "Void", false, new[] { "UnityEngine.Vector3" }),
    ("Il2CppMoon.UberTransformFollow", "set_RotationOffset", "Void", false, new[] { "UnityEngine.Vector3" }),
    ("Il2Cpp.WorldLUTAsset", "get_ArmamentViewsFilters", Arrays + "Il2CppReferenceArray`1<Il2Cppframeworks.armaments.RuntimeArmamentViewFilter>", false, Array.Empty<string>()),
    ("UnityEngine.ParticleSystem", "get_shape", "UnityEngine.ParticleSystem+ShapeModule", false, Array.Empty<string>()),
    ("UnityEngine.ParticleSystem+ShapeModule", "set_mesh", "Void", false, new[] { "UnityEngine.Mesh" }),
    ("UnityEngine.MaterialPropertyBlock", ".ctor", "Void", false, Array.Empty<string>()),
    ("UnityEngine.Transform", "get_lossyScale", "UnityEngine.Vector3", false, Array.Empty<string>()),
    ("UnityEngine.Transform", "Find", "UnityEngine.Transform", false, new[] { "System.String" }),
    ("UnityEngine.Transform", "set_localPosition", "Void", false, new[] { "UnityEngine.Vector3" }),
    ("UnityEngine.Transform", "set_localRotation", "Void", false, new[] { "UnityEngine.Quaternion" }),
    ("UnityEngine.Transform", "set_localScale", "Void", false, new[] { "UnityEngine.Vector3" }),
    ("UnityEngine.Transform", "get_localScale", "UnityEngine.Vector3", false, Array.Empty<string>()),
    ("UnityEngine.Transform", "set_position", "Void", false, new[] { "UnityEngine.Vector3" }),
    ("UnityEngine.Transform", "get_rotation", "UnityEngine.Quaternion", false, Array.Empty<string>()),
    ("UnityEngine.Transform", "set_rotation", "Void", false, new[] { "UnityEngine.Quaternion" }),
    ("UnityEngine.Transform", "SetParent", "Void", false, new[] { "UnityEngine.Transform" }),
    ("UnityEngine.Transform", "TransformPoint", "UnityEngine.Vector3", false, new[] { "UnityEngine.Vector3" }),
    ("UnityEngine.Transform", "InverseTransformPoint", "UnityEngine.Vector3", false, new[] { "UnityEngine.Vector3" }),
    ("UnityEngine.Transform", "InverseTransformDirection", "UnityEngine.Vector3", false, new[] { "UnityEngine.Vector3" }),
    ("UnityEngine.Mesh", ".ctor", "Void", false, Array.Empty<string>()),
    ("UnityEngine.Mesh", "get_isReadable", "System.Boolean", false, Array.Empty<string>()),
    ("UnityEngine.Mesh", "get_vertices", Arrays + "Il2CppStructArray`1<UnityEngine.Vector3>", false, Array.Empty<string>()),
    ("UnityEngine.Mesh", "set_vertices", "Void", false, new[] { Arrays + "Il2CppStructArray`1<UnityEngine.Vector3>" }),
    ("UnityEngine.Mesh", "get_normals", Arrays + "Il2CppStructArray`1<UnityEngine.Vector3>", false, Array.Empty<string>()),
    ("UnityEngine.Mesh", "set_normals", "Void", false, new[] { Arrays + "Il2CppStructArray`1<UnityEngine.Vector3>" }),
    ("UnityEngine.Mesh", "get_tangents", Arrays + "Il2CppStructArray`1<UnityEngine.Vector4>", false, Array.Empty<string>()),
    ("UnityEngine.Mesh", "set_tangents", "Void", false, new[] { Arrays + "Il2CppStructArray`1<UnityEngine.Vector4>" }),
    ("UnityEngine.Mesh", "GetUVs", "Void", false, new[] { "System.Int32", Collections + "List`1<UnityEngine.Vector2>" }),
    ("UnityEngine.Mesh", "SetUVs", "Void", false, new[] { "System.Int32", Arrays + "Il2CppStructArray`1<UnityEngine.Vector2>" }),
    ("UnityEngine.Mesh", "get_colors32", Arrays + "Il2CppStructArray`1<UnityEngine.Color32>", false, Array.Empty<string>()),
    ("UnityEngine.Mesh", "set_colors32", "Void", false, new[] { Arrays + "Il2CppStructArray`1<UnityEngine.Color32>" }),
    ("UnityEngine.Mesh", "get_triangles", Arrays + "Il2CppStructArray`1<System.Int32>", false, Array.Empty<string>()),
    ("UnityEngine.Mesh", "set_triangles", "Void", false, new[] { Arrays + "Il2CppStructArray`1<System.Int32>" }),
    ("UnityEngine.Mesh", "RecalculateBounds", "Void", false, Array.Empty<string>()),
    ("UnityEngine.MeshFilter", "get_sharedMesh", "UnityEngine.Mesh", false, Array.Empty<string>()),
    ("UnityEngine.MeshFilter", "set_sharedMesh", "Void", false, new[] { "UnityEngine.Mesh" }),
    ("UnityEngine.Renderer", "get_enabled", "System.Boolean", false, Array.Empty<string>()),
    ("UnityEngine.Renderer", "set_enabled", "Void", false, new[] { "System.Boolean" }),
    ("UnityEngine.Renderer", "get_sharedMaterials", Arrays + "Il2CppReferenceArray`1<UnityEngine.Material>", false, Array.Empty<string>()),
    ("UnityEngine.Renderer", "set_sharedMaterials", "Void", false, new[] { Arrays + "Il2CppReferenceArray`1<UnityEngine.Material>" }),
    ("UnityEngine.Renderer", "get_shadowCastingMode", "UnityEngine.Rendering.ShadowCastingMode", false, Array.Empty<string>()),
    ("UnityEngine.Renderer", "set_shadowCastingMode", "Void", false, new[] { "UnityEngine.Rendering.ShadowCastingMode" }),
    ("UnityEngine.Renderer", "set_receiveShadows", "Void", false, new[] { "System.Boolean" }),
    ("UnityEngine.Renderer", "get_renderingLayerMaskExt", "System.UInt32", false, Array.Empty<string>()),
    ("UnityEngine.Renderer", "set_renderingLayerMaskExt", "Void", false, new[] { "System.UInt32" }),
    ("UnityEngine.Renderer", "HasPropertyBlock", "System.Boolean", false, Array.Empty<string>()),
    ("UnityEngine.Renderer", "GetPropertyBlock", "Void", false, new[] { "UnityEngine.MaterialPropertyBlock" }),
    ("UnityEngine.Renderer", "SetPropertyBlock", "Void", false, new[] { "UnityEngine.MaterialPropertyBlock" }),
    ("UnityEngine.GameObject", "GetComponent", "UnityEngine.Component", false, new[] { "Il2CppSystem.Type" }),
    ("UnityEngine.GameObject", "AddComponent", "UnityEngine.Component", false, new[] { "Il2CppSystem.Type" }),
    ("UnityEngine.GameObject", "SetActive", "Void", false, new[] { "System.Boolean" }),
    ("UnityEngine.GameObject", "get_layer", "System.Int32", false, Array.Empty<string>()),
    ("UnityEngine.GameObject", "set_layer", "Void", false, new[] { "System.Int32" }),
    (Q + "ItemsAPI", "Create", Entity, true, new[] { Frame, Q + "HeroItemData", "System.Int32", Q + "ItemRarity", Q + "NewInventoryItemSource" }),
    (Q + "InventoryAPI", "TransferCount", "Il2CppSystem.ValueTuple`2<" + Entity + ",System.Int32>", true,
        new[] { Frame, Entity, Entity, "System.Int32", Q + "NewInventoryItemSource", "System.Boolean", "System.Boolean", "System.Boolean" }),
    (Q + "InventoryAPI", "DirectlyAddItemToInventoryOrDropAsBag", "System.Boolean", true,
        new[] { Frame, Entity, Entity, Q + "NewInventoryItemSource", "System.Boolean" }),
    (Q + "InventoryAPI", "GetInventoryEntity", Entity, true, new[] { Frame, Entity }),
    (Q + "InventoryAPI", "GetItemMatchingCount", "System.Int32", true, new[] { Frame, Entity, Q + "AssetRefHeroItemData", "System.Boolean" }),
    ("Il2CppMoon.Forsaken.InventoryHelper", "get_s_hierarchicalItemTypeMap", Collections + "Dictionary`2<" + Q + "AssetRefHeroItemData,System.Int32>", true, Array.Empty<string>()),
    (Resolver, "TryFindWrapperImpl", "System.Boolean", false, new[] { AssetGuidType, "Il2Cpp.AssetBase&", "System.Boolean" }),
    (Q + "RuntimeCharacterDataAPI", "TryGetCharacterRef", "System.Boolean", true, new[] { Frame, Entity, Q + "RuntimeCharacterReference&" }),
    (Q + "SavesAPIReferenceExtensions", "GetName", "System.String", true, new[] { Q + "RuntimeCharacterReference", Frame }),
    ("Il2CppMoon.TheLoop.ViewFrame", "get_Active", "Il2CppMoon.TheLoop.ViewFrame", true, Array.Empty<string>()),
    ("Il2CppMoon.SerializableGuid", ".ctor", "Void", false, new[] { "System.UInt64", "System.UInt64" }),
    ("UnityEngine.ImageConversion", "LoadImage", "System.Boolean", true, new[] { "UnityEngine.Texture2D", Arrays + "Il2CppStructArray`1<System.Byte>", "System.Boolean" }),
    ("Il2Cpp.HeroItemDataAsset", "set_PrefabRef", "Void", false, new[] { "Il2CppMoon.Pooling.PooledPrefabRef" }),
    ("Il2Cpp.HeroItemDataAsset", "set_ItemNameMsg", "Void", false, new[] { "Il2CppMoon.Forsaken.LocalizedMessage" }),
    ("Il2Cpp.HeroItemDataAsset", "set_ItemIcon", "Void", false, new[] { "UnityEngine.Sprite" }),
    ("Il2Cpp.HeroItemDataAsset", "set_ItemTexture", "Void", false, new[] { "UnityEngine.Sprite" }),
    ("Il2Cpp.WeaponStaticDataAsset", "set_Moveset", "Void", false, new[] { "Il2Cpp.WeaponStaticDataAsset+MovesetLabel" }),
    ("Il2Cpp.MeleeAttackDataBaseAsset", "set_Icon", "Void", false, new[] { "UnityEngine.Sprite" }),
    (Storage, "Add", Q + "RuneDataRef", false, new[] { Q + "RuneData" }),
    (Storage, "Add", Q + "EntityDataRef", false, new[] { Q + "EntityData" }),
    (Storage, "Resolve", Q + "EntityDataRef", false, new[] { Q + "EntityDataId" }),
    (Q + "RunesAPI", "GetRune", Q + "RuneDataRef", true, new[] { Frame, Q + "AssetRefHeroItemData" }),
    (Q + "ProjectileData", "StopProjectile", "Void", false, new[] { Frame, Entity, Q + "ProjectileStopReason", "Il2CppPhoton.Deterministic.FPVector3", "Il2CppPhoton.Deterministic.FPVector3" }),
    (Q + "TransformComponent", "get_Forward", "Il2CppPhoton.Deterministic.FPVector3", false, Array.Empty<string>()),
    (Q + "ActionComponent", "get_ActionLayerData", Q + "AssetRefActionData", false, Array.Empty<string>()),
    (Q + "ActionComponent", "GetData", Q + "ActionData", false, new[] { Frame, "System.Int32" }),
    ("Il2CppMoon.MoonAnimator", "GetActiveAnimation", "Il2CppMoon.IActiveAnimation", false, new[] { "Il2CppMoon.IAnimation" }),
    ("Il2CppMoon.Forsaken.PlayerCameraShake", "set_Strength", "Void", false, new[] { "System.Single" }),
    ("Il2CppMoon.Forsaken.PlayerCameraShake", "SetCurrentShakeTime", "Void", false, new[] { "System.Single" }),
    ("Il2CppMoon.Forsaken.PlayerCameraShake", "OnStartPlayback", "Void", false, Array.Empty<string>()),
    ("UnityEngine.Light", "set_type", "Void", false, new[] { "UnityEngine.LightType" }),
    ("UnityEngine.Light", "set_shadows", "Void", false, new[] { "UnityEngine.LightShadows" }),
    ("UnityEngine.Light", "set_color", "Void", false, new[] { "UnityEngine.Color" }),
    ("UnityEngine.Light", "set_range", "Void", false, new[] { "System.Single" }),
    ("UnityEngine.Light", "set_intensity", "Void", false, new[] { "System.Single" }),
    ("UnityEngine.MaterialPropertyBlock", "Clear", "Void", false, Array.Empty<string>()),
    ("UnityEngine.MaterialPropertyBlock", "SetColor", "Void", false, new[] { "System.Int32", "UnityEngine.Color" }),
    ("UnityEngine.Shader", "PropertyToID", "System.Int32", true, new[] { "System.String" }),
    ("UnityEngine.Shader", "Find", "UnityEngine.Shader", true, new[] { "System.String" }),
    ("UnityEngine.Mesh", "MarkDynamic", "Void", false, Array.Empty<string>()),
    ("UnityEngine.Mesh", "Clear", "Void", false, Array.Empty<string>()),
};
foreach (var (t, m, ret, st, par) in expectedCalls)
    Check(methods.Count(x => x.Type == t && x.Method == m && x.Return == ret && x.Static == st && x.Args.SequenceEqual(par)) == 1,
        $"call {t}.{m}({string.Join(", ", par)}) -> {ret}");

// 5. Inspect built NRFWWeapons.dll metadata: standalone refs, version, and Harmony patch surface
Check(File.Exists(pluginDll), "built NRFWWeapons.dll exists");
using (var ps = File.OpenRead(pluginDll))
using (var ppe = new PEReader(ps))
{
    var pr = ppe.GetMetadataReader();
    var asmRefs = new HashSet<string>();
    foreach (var rh in pr.AssemblyReferences)
        asmRefs.Add(pr.GetString(pr.GetAssemblyReference(rh).Name));

    Check(!asmRefs.Contains("CrucibleUnlock"), "NRFWWeapons does not reference CrucibleUnlock");
    Check(!asmRefs.Contains("NRFWNecromancy"), "NRFWWeapons does not reference NRFWNecromancy");
    Check(asmRefs.Contains("0Harmony") && asmRefs.Contains("MelonLoader"), "NRFWWeapons references 0Harmony & MelonLoader");

    var manifestResources = new HashSet<string>();
    foreach (var mrh in pr.ManifestResources)
        manifestResources.Add(pr.GetString(pr.GetManifestResource(mrh).Name));
    foreach (var w in WeaponsPolicy.Weapons)
    {
        string iconRes = WeaponsPolicy.GetEmbeddedIconResourceName(w);
        if (!string.IsNullOrEmpty(iconRes))
            Check(manifestResources.Contains(iconRes), $"embedded icon resource present: {iconRes}");
    }
    Check(manifestResources.Contains(NunchakuDualThrowPolicy.RuneIconResourceName),
        $"embedded rune icon resource present: {NunchakuDualThrowPolicy.RuneIconResourceName}");

    // Verify no un-audited [HarmonyPatch] custom attributes exist in the plugin
    int harmonyAttrCount = 0;
    foreach (var cah in pr.CustomAttributes)
    {
        var ca = pr.GetCustomAttribute(cah);
        if (ca.Constructor.Kind == HandleKind.MemberReference)
        {
            var mr = pr.GetMemberReference((MemberReferenceHandle)ca.Constructor);
            if (mr.Parent.Kind == HandleKind.TypeReference)
            {
                var tr = pr.GetTypeReference((TypeReferenceHandle)mr.Parent);
                if (pr.GetString(tr.Name).Contains("HarmonyPatch", StringComparison.Ordinal))
                    ++harmonyAttrCount;
            }
        }
    }
    Check(harmonyAttrCount == 0, "no un-audited [HarmonyPatch] attributes (all hooks go through PatchPrefix/PatchPostfix)");

    // Verify exact PatchPrefix/PatchPostfix call sites in WeaponsMod IL match WeaponsPolicy.Hooks count
    int patchHelperCalls = 0;
    foreach (var th in pr.TypeDefinitions)
    {
        var td = pr.GetTypeDefinition(th);
        if (pr.GetString(td.Name) != "WeaponsMod") continue;
        foreach (var mh in td.GetMethods())
        {
            var md = pr.GetMethodDefinition(mh);
            string mn = pr.GetString(md.Name);
            if (mn is not ("OnInitializeMelon" or "InstallDualThrowSimHooks" or "TryInstallDeferredTextHooks")) continue;
            if (md.RelativeVirtualAddress == 0) continue;
            var body = ppe.GetMethodBody(md.RelativeVirtualAddress);
            var il = body.GetILBytes();
            for (int i = 0; i + 4 < il.Length; ++i)
            {
                if (il[i] == 0x28) // call
                {
                    int token = BitConverter.ToInt32(il, i + 1);
                    if ((token >> 24) == 0x06) // MethodDef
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
    Check(patchHelperCalls == WeaponsPolicy.Hooks.Length,
        $"WeaponsMod IL PatchPrefix/PatchPostfix call sites ({patchHelperCalls}) == WeaponsPolicy.Hooks.Length ({WeaponsPolicy.Hooks.Length})");
}

Console.WriteLine($"WeaponsHookAudit: passed={passed} failures={failures}");
return failures == 0 ? 0 : 1;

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
