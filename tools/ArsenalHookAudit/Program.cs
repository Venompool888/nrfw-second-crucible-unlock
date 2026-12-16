using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Arsenal;

// Pure System.Reflection.Metadata PE audit: never loads any inspected game or plugin assembly.
// Usage: ArsenalHookAudit <vendor/generated dir> <built NRFWArsenal.dll> [expectedVersion]
if (args.Length < 2)
{
    Console.WriteLine("Usage: ArsenalHookAudit <vendor/generated dir> <built NRFWArsenal.dll> [expectedVersion]");
    return 2;
}

string generatedDir = args[0];
string pluginDll = args[1];
string expectedVersion = args.Length >= 3 && !string.IsNullOrWhiteSpace(args[2]) ? args[2].Trim() : null;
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
    (Q + "AssetRefRewardVendorTableData", "Id", Guid, 0x00),
    (Q + "RuntimeActivityId", "InternalId", "System.Int64", 0x00),
    (ItemRef, "Id", Guid, 0x00),
    (Q + "AssetRefWeaponStaticData", "Id", Guid, 0x00),
    (Q + "ProjectileComponent", "DamageFlags", Q + "DamageFlags", 0x00),
    (Q + "ProjectileComponent", "DamageId", "System.Int32", 0x0C),
    (Q + "ProjectileComponent", "State", Q + "ProjectileState", 0x14),
    (Q + "ProjectileComponent", "Data", Q + "AssetRefProjectileData", 0x20),
    (Q + "ProjectileComponent", "FiringWeaponData", Entity, 0x28),
    (Q + "ProjectileComponent", "InstigatorRef", Entity, 0x30),
    (Q + "ProjectileComponent", "StateTime", FP, 0x60),
    (Q + "ProjectileComponent", "Velocity", "Il2CppPhoton.Deterministic.FPVector3", 0xB0),
    (Q + "TransformComponent", "RawPosition", "Il2CppPhoton.Deterministic.FPVector3", 0x08),
    (Q + "AssetRefProjectileData", "Id", Guid, 0x00),
    (Q + "AssetRefWeaponColliderID", "Id", Guid, 0x00),
    (Q + "AttackSections", "ActiveStartTime", FP, 0x00),
    (Q + "AttackSections", "RecoveryStartTime", FP, 0x08),
    (Q + "DamageBalanceData", "DamagePercentageModifier", FP, 0x08),
    (Q + "DamageBalanceData", "DamageCompoundingPercentageModifier", FP, 0x10),
    (Q + "DamageBalanceData", "BasePoiseOffset", FP, 0x20),
    (Q + "DamageBalanceData", "KickbackMulti", FP, 0x38),
    (Q + "DamageBalanceData", "DamageSchool", Q + "DamageSchool", 0x40),
    (Q + "DamageBalanceData", "Parryable", Q + "ParryableMode", 0x44),
    (Q + "DamageBalanceData", "KnockDown", "System.Boolean", 0x48),
    (Q + "DamageBalanceData", "DestroyDestructible", "System.Boolean", 0x49),
    (Q + "DamageBalanceData", "VisualType", Q + "DamageVisualType", 0x4C),
    (Q + "DamageBalanceData", "AttackDirection", Q + "AttackDirection", 0x50),
    // T-087 Round 3: native EntityData storage registration
    (Q + "EntityDataRef", "m_index", "System.Int32", 0x00),
    (Q + "EntityDataId", "InternalId", "System.Int64", 0x00),
    (Q + "AssetRefEntityViewData", "Id", Guid, 0x00),
    (Q + "AssetRefWeaponColliderData", "Id", Guid, 0x00),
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
    (Q + "QuantumActionSectionId", "InterruptibleByAll", 2),
    (Q + "QuantumActionSectionId", "InterruptibleByAction", 4),
    (Q + "QuantumActionSectionId", "InterruptibleByNextAttack", 6),
    (Q + "QuantumActionSectionId", "AllowActionQueueing", 10),
    (Q + "ActionType", "Everything", -1),
    (Q + "CharacterBoneId", "LeftHandWeaponSocket", 1003),
    ("Il2Cpp.ResourceType", "Focus", 3),
    ("Il2Cpp.CostMode", "Flat", 0),
    (Q + "ProjectileMode", "Linear", 1),
    (Q + "ProjectileState", "Released", 1),
    (Q + "ProjectileCollisionResponseType", "Stop", 0),
    (Q + "ProjectileCollisionResponseType", "Pierce", 1),
    (Q + "ProjectileStopReason", "StaticGeometry", 0),
    (Q + "ProjectileStopReason", "Entity", 1),
    (Q + "ProjectileStopReason", "Expired", 2),
    (Q + "DamageTargetGroup", "Enemies", 0),
    (Q + "ActionProjectileTargetMode", "ActionTarget", 0),
    (Q + "SpawnPositioningType", "PlayerPosition", 2),
    (Q + "SpawnOrientationType", "PlayerOrientation", 0),
    (Q + "CharacterBoneId", "RightHandWeaponSocket", 1000),
    (Q + "CharacterBoneId", "LeftHandWeaponSocket", 1003),
    (Q + "CharacterBoneId", "LeftHandShieldSocket", 1006),
    (Q + "QuantumActionSectionId", "InterruptibleByAll", 2),
    (Q + "QuantumActionSectionId", "InterruptibleByMovement", 3),
    (Q + "QuantumActionSectionId", "InterruptibleByAction", 4),
    (Q + "QuantumActionSectionId", "InterruptibleByNextAttack", 6),
    (Q + "QuantumActionSectionId", "Invincibility", 7),
    (Q + "QuantumActionSectionId", "AllowActionQueueing", 10),
    (Q + "QuantumActionSectionId", "LeapMovingUp", 28),
    (Q + "QuantumActionSectionId", "LeapMovingDown", 29),
    (Q + "QuantumActionSectionId", "Dodging", 31),
    (Q + "QuantumActionSectionId", "InAir", 36),
    (Q + "QuantumActionSectionId", "ImmunitySturdy", 45),
    (Q + "ActionType", "Everything", -1),
    (Q + "QuantumFPCurveId", "RotateToTargetMultiplier", 3),
    (Q + "DamageSchool", "Physical", 9),
    (Q + "DamageVisualType", "CrushLight", 4),
    (Q + "DamageVisualType", "CrushHeavy", 5),
    (Q + "BlockingItemSizeType", "Small", 1),
    (Q + "BlockingItemSizeType", "Medium", 2),
    (Q + "BlockingItemSizeType", "Great", 4),
    (Q + "ParryableMode", "Inherit", 0),
    (Q + "ParryableMode", "ForceParryable", 1),
    (Q + "ParryableMode", "ForceNonParryable", 2),
    (Q + "AttackDirection", "Omnidirectional", 0),
    (Q + "AttackDirection", "Thrust", 1),
    (Q + "AttackDirection", "Left", 2),
    (Q + "AttackDirection", "Right", 3),
    (Q + "AttackDirection", "Overhead", 4),
    (Q + "FPEasing", "Linear", 0),
    (Q + "FPEasing", "InOutQuad", 6),
    (Q + "DamageFlags", "IgnoreEntityBaseDamage", 0x100000),
    (Q + "ItemRarity", "White", 0),
    (Q + "ItemRarity", "Blue", 1),
    (Q + "ItemRarity", "Purple", 2),
    (Q + "ItemRarity", "Gold", 3),
};

var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var layouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var enumValues = new Dictionary<(string Type, string Member), int>();

string[] assemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cpp__forsaken",
    "Il2Cpp__timeline",
    "Il2Cpp__moonCore",
    "Il2Cpp__moonCoreCommon",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "Il2CppPhoton.Realtime",
    "Il2CppPhotonClient",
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

// 1. Audit all 26 Harmony hooks + 14 buckler/boomerang Harmony hooks
Check(ArsenalPolicy.Hooks.Length == 26, "26 Harmony hooks in ArsenalPolicy.Hooks");
foreach (var h in ArsenalPolicy.Hooks)
{
    int n = methods.Count(m => m.Type == h.Type && m.Method == h.Method && m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(n == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique (matches={n})");
}

Check(ArsenalBucklerCatalog.BucklerHooks.Length == 14, "14 Harmony hooks in ArsenalBucklerCatalog.BucklerHooks");
foreach (var h in ArsenalBucklerCatalog.BucklerHooks)
{
    int n = methods.Count(m => m.Type == h.Type && m.Method == h.Method && m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(n == 1, $"buckler hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique (matches={n})");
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
RequireCall(Q + "HeroItemData", "get_DropLevel", "System.Int32", false);
RequireCall(Q + "HeroItemData", "set_DropLevel", "Void", false, "System.Int32");
RequireCall(Q + "HeroItemData", "get_ItemType", Q + "ItemType", false);
RequireCall(Q + "HeroItemData", "get_UniqueItemConfig", Q + "UniqueItemConfig", false);
RequireCall(Q + "UniqueItemConfig", "get_IsUnique", "System.Boolean", false);
RequireCall(Q + "UniqueItemConfig", "get_UniqueRarity", Q + "ItemRarity", false);
RequireCall(Q + "PersistentItemInstance", "set_Rarity", "Void", false, Q + "ItemRarity");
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
RequireCall(Q + "RewardVendorTableData", "get_AdditionalTables", Arrays + "Il2CppStructArray`1<" + Q + "AssetRefRewardVendorTableData>", false);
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
RequireCall(Q + "ComponentTypeId", "GetComponentIndex", "System.Int32", true, "System.String");
RequireCall(Q + "Core.FrameBase", "Has", "System.Boolean", false, Entity, "System.Int32");
RequireCall(Q + "Core.FrameBase", "GetPointer", "Void*", false, Entity, "System.Int32");
RequireCall(Q + "EntityRefExtensions", "ExistsAndNotPendingDestruction", "System.Boolean", true, Entity, Frame);
RequireCall("Il2Cpp.HeroItemDataAsset", "get_ItemNameMsg", "Il2CppMoon.Forsaken.LocalizedMessage", false);
RequireCall("Il2Cpp.HeroItemDataAsset", "set_ItemNameMsg", "Void", false, "Il2CppMoon.Forsaken.LocalizedMessage");
RequireCall("Il2Cpp.RuntimeAssetResolutionContext", "TryFindWrapperImpl", "System.Boolean", false, Guid, "Il2Cpp.AssetBase&", "System.Boolean");
RequireCall("Il2CppMoon.Forsaken.RuneScreen", "get_SelectedWeapon", "Il2CppMoon.Forsaken.ItemSlot", false);
RequireCall("Il2CppMoon.Forsaken.RuneScreen", "get_InspectingUtility", "System.Boolean", false);
RequireCall("Il2CppMoon.Forsaken.RuneScreen+__c__DisplayClass160_0", "get___4__this", "Il2CppMoon.Forsaken.RuneScreen", false);
RequireCall("Il2CppMoon.Forsaken.InventoryHelper", "get_s_hierarchicalItemTypeMap", Collections + "Dictionary`2<" + ItemRef + ",System.Int32>", true);
RequireCall("Il2CppMoon.TheLoop.ViewFrame", "get_Active", "Il2CppMoon.TheLoop.ViewFrame", true);
RequireCall(Q + "ActionData", "get_TimelineData", Q + "TimelineActionData", false);
RequireCall(Q + "ActionData", "get_Segments", Collections + "List`1<" + Q + "Timeline.ActionSegment>", false);
RequireCall(Q + "ActionData", "get_Animations", Collections + "List`1<" + Q + "Timeline.ActionAnimation>", false);
RequireCall(Q + "Timeline.ActionSegment", "set_FrameCount", "Void", false, "System.Int32");
RequireCall(Q + "Timeline.ActionSegment", "set_RetimingFrames", "Void", false, "System.Int32");
RequireCall(Q + "Timeline.ActionSegment", "set_DurationTime", "Void", false, FP);
RequireCall(Q + "Timeline.ActionAnimation", "set_FrameCount", "Void", false, "System.Int32");
RequireCall(Q + "TimelineActionData", "set_Duration", "Void", false, FP);
RequireCall(Q + "TimelineActionData", "get_StateInfos", Arrays + "Il2CppReferenceArray`1<" + Q + "ActionStateInfo>", false);
RequireCall(Q + "TimelineActionData", "set_AttackSections", "Void", false, Q + "AttackSections");
RequireCall(Q + "TimelineActionData", "get_Sections", Collections + "List`1<" + Q + "ActionSection2>", false);
RequireCall(Q + "TimelineActionData", "get_RmCurve", Q + "RootMotionCurve", false);
RequireCall(Q + "TimelineActionData", "get_WeaponColliders", Collections + "List`1<" + Q + "QuantumWeaponCollider>", false);
RequireCall(Q + "ActionStateInfo", "set_End", "Void", false, FP);
RequireCall(Q + "ActionSection2", ".ctor", "Void", false);
RequireCall(Q + "ActionSection2", "set_Id", "Void", false, Q + "QuantumActionSectionId");
RequireCall(Q + "ActionSection2", "set_Start", "Void", false, FP);
RequireCall(Q + "ActionSection2", "set_End", "Void", false, FP);
RequireCall(Q + "ActionSection2", "set_WindowsStartTime", "Void", false, FP);
RequireCall(Q + "ActionSection2", "set_WindowEndTime", "Void", false, FP);
RequireCall(Q + "ActionSection2", "set_Mask", "Void", false, Q + "ActionType");
RequireCall(Q + "QuantumAnimationData", "get_RootMotion", Q + "RootMotionCurve", false);
RequireCall(Q + "QuantumAnimationData", "GetBoneInfo", "System.Boolean", false, Q + "CharacterBoneId", Q + "QuantumAnimationData+BoneInfo&");
RequireCall(Q + "QuantumAnimationData+BoneInfo", "get_Positions", Q + "FPVector3Curve", false);
RequireCall(Q + "QuantumAnimationData+BoneInfo", "get_Rotations", Q + "FPQuaternionCurve", false);
RequireCall(Q + "QuantumWeaponCollider", ".ctor", "Void", false);
RequireCall(Q + "QuantumWeaponCollider", "set_BoneId", "Void", false, Q + "CharacterBoneId");
RequireCall(Q + "QuantumWeaponCollider", "set_ColliderIdRef", "Void", false, Q + "AssetRefWeaponColliderID");
RequireCall(Q + "QuantumWeaponCollider", "set_StartTime", "Void", false, FP);
RequireCall(Q + "QuantumWeaponCollider", "set_EndTime", "Void", false, FP);
RequireCall(Q + "QuantumWeaponCollider", "set_WindowsStartTime", "Void", false, FP);
RequireCall(Q + "QuantumWeaponCollider", "set_WindowEndTime", "Void", false, FP);
RequireCall(Q + "QuantumWeaponCollider", "set_SubDamageId", "Void", false, "System.Int32");
RequireCall(Q + "QuantumWeaponCollider", "set_UseAlternateStrikeData", "Void", false, "System.Boolean");
RequireCall(Q + "QuantumWeaponCollider", "set_IsProjectile", "Void", false, "System.Boolean");
RequireCall(Q + "QuantumWeaponCollider", "set_IsOptional", "Void", false, "System.Boolean");
RequireCall(Q + "QuantumWeaponCollider", "set_PositionCurve", "Void", false, Q + "FPVector3Curve");
RequireCall(Q + "QuantumWeaponCollider", "set_RotationCurve", "Void", false, Q + "FPQuaternionCurve");
RequireCall(Q + "QuantumWeaponCollider", "set_DirectionCurve", "Void", false, Q + "FPVector3Curve");
RequireCall(Q + "QuantumWeaponCollider", "set_StrikeData", "Void", false, Q + "DamageBalanceData");
RequireCall(Q + "FPVector3Curve", ".ctor", "Void", false);
RequireCall(Q + "FPQuaternionCurve", ".ctor", "Void", false);
RequireCall(Q + "DamageBalanceData", ".ctor", "Void", false);

RequireCall(Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", false);
RequireCall("Il2CppPhoton.Deterministic.DeterministicFrame", "get_IsVerified", "System.Boolean", false);
RequireCall("Il2CppMoon.Forsaken.LocalizedMessage", "get_Id", "System.String", false);

RequireCall("UnityEngine.Object", "Destroy", "Void", true, "UnityEngine.Object");
RequireCall("UnityEngine.Object", "op_Equality", "System.Boolean", true, "UnityEngine.Object", "UnityEngine.Object");

// Buckler & boomerang repair calls
RequireCall(Q + "ProjectileData", "StopProjectile", "Void", false, Frame, Entity, Q + "ProjectileStopReason", "Il2CppPhoton.Deterministic.FPVector3", "Il2CppPhoton.Deterministic.FPVector3");
RequireCall(Q + "Core.FrameBase", "AddAsset", "Void", false, Q + "AssetObject", Guid);
RequireCall(Q + "DynamicAssetDB", "FindAsset", Q + "AssetObject", false, Guid);
RequireCall(Q + "QuantumAnimationData", "GetBoneInfo", "System.Boolean", false, Q + "CharacterBoneId", Q + "QuantumAnimationData+BoneInfo&");
RequireCall(Q + "ActionData", "get_TimelineData", Q + "TimelineActionData", false);
RequireCall(Q + "TimelineActionData", "set_Duration", "Void", false, FP);
RequireCall(Q + "TimelineActionData", "get_Sections", Collections + "List`1<" + Q + "ActionSection2>", false);
RequireCall(Q + "TimelineActionData", "get_WeaponColliders", Collections + "List`1<" + Q + "QuantumWeaponCollider>", false);
RequireCall(Q + "TimelineActionData", "get_ProjectileEvents", Collections + "List`1<" + Q + "ActionProjectileEvent>", false);
RequireCall("Il2CppMoon.Forsaken.HeroShieldView", "get_Shield", "UnityEngine.GameObject", false);
RequireCall("Il2CppMoon.Forsaken.ProjectileView", "get_IsReleased", "System.Boolean", false);
RequireCall("Il2CppMoon.Forsaken.ProjectileView", "get_PhysicalModel", "UnityEngine.GameObject", false);
RequireCall(Q + "EquipmentAPI", "GetEquippedMainhand", Entity, true, Frame, Entity);

// T-087 Round 3: register the clone in InstanceDataStorageSystem (OnInit postfix) + GetProjectileData guard
string storageOfEntityData = Q + "InstanceDataStorageSystem+Storage`1<" + Q + "EntityData>";
RequireCall(Q + "InstanceDataStorageSystem", "Add", Q + "EntityDataRef", false, Q + "EntityData");
RequireCall(Q + "InstanceDataStorageSystem", "Resolve", Q + "EntityDataRef", false, Q + "EntityDataId");
RequireCall(Q + "InstanceDataStorageSystem", "get_m_storageEntityData", storageOfEntityData, false);
RequireCall(Q + "InstanceDataStorageSystem+Storage`1", "get_m_lookup", Collections + "Dictionary`2<System.Int64,System.Int32>", false);
RequireCall(Q + "InstanceDataStorageSystem+Storage`1", "get_m_storage", Collections + "List`1<!0>", false);
RequireCall(Q + "EntityDataRef", "Get", Q + "EntityData", false, Frame);
RequireCall(Q + "EntityDataWithViewData", "get_ViewData", Q + "AssetRefEntityViewData", false);
RequireCall(Q + "ActionProjectileEvent", "get_OverrideProjectile", Q + "AssetRefProjectileData", false);
RequireCall(Q + "ActionData", "GetProjectileData", Q + "ProjectileData", false, Frame, Entity, Q + "ActionProjectileEvent");

// T-131: Shield rune polish calls (TimeScaleRegions, steering Curves, Shockwave spawns, HasBlock/PowerArmour, View feedback)
RequireCall(Q + "TimelineActionData", "get_TimeScaleRegions", Collections + "List`1<" + Q + "QuantumTimeScaleRegion>", false);
RequireCall(Q + "TimelineActionData", "get_Curves", Collections + "List`1<" + Q + "FPCurveSection>", false);
RequireCall(Q + "TimelineActionData", "get_SpawnEntityEvents", Collections + "List`1<" + Q + "ActionSpawnEntityEvent>", false);
RequireCall(Q + "QuantumTimeScaleRegion", ".ctor", "Void", false);
RequireCall(Q + "QuantumTimeScaleRegion", "set_BaseLine", "Void", false, FP);
RequireCall(Q + "QuantumTimeScaleRegion", "set_StartTime", "Void", false, FP);
RequireCall(Q + "QuantumTimeScaleRegion", "set_EndTime", "Void", false, FP);
RequireCall(Q + "QuantumTimeScaleRegion", "set_EaseIn", "Void", false, Q + "FPEasing");
RequireCall(Q + "QuantumTimeScaleRegion", "set_EaseInDuration", "Void", false, FP);
RequireCall(Q + "QuantumTimeScaleRegion", "set_EaseOut", "Void", false, Q + "FPEasing");
RequireCall(Q + "QuantumTimeScaleRegion", "set_EaseOutDuration", "Void", false, FP);
RequireCall(Q + "FPCurveSection", ".ctor", "Void", false);
RequireCall(Q + "FPCurveSection", "set_Id", "Void", false, Q + "QuantumFPCurveId");
RequireCall(Q + "FPCurveSection", "set_Start", "Void", false, FP);
RequireCall(Q + "FPCurveSection", "set_End", "Void", false, FP);
RequireCall(Q + "FPCurveSection", "set_WindowsStartTime", "Void", false, FP);
RequireCall(Q + "FPCurveSection", "set_WindowEndTime", "Void", false, FP);
RequireCall(Q + "FPCurveSection", "set_Curve", "Void", false, Q + "FPCurve");
RequireCall(Q + "FPCurve", ".ctor", "Void", false);
RequireCall(Q + "ActionSpawnEntityEvent", ".ctor", "Void", false);
RequireCall(Q + "ActionSpawnEntityEvent", "set_WindowsStartTime", "Void", false, FP);
RequireCall(Q + "ActionSpawnEntityEvent", "set_WindowEndTime", "Void", false, FP);
RequireCall(Q + "ActionSpawnEntityEvent", "set_spawnTime", "Void", false, FP);
RequireCall(Q + "ActionSpawnEntityEvent", "set_unspawnTime", "Void", false, FP);
RequireCall(Q + "ActionSpawnEntityEvent", "set_fireAndForget", "Void", false, "System.Boolean");
RequireCall(Q + "ActionSpawnEntityEvent", "set_TerrainCheckHeight", "Void", false, "Il2CppPhoton.Deterministic.FPVector2");
RequireCall(Q + "ActionSpawnEntityEvent", "set_SpawnInSafePosition", "Void", false, "System.Boolean");
RequireCall(Q + "ActionSpawnEntityEvent", "set_IgnoreTriggersForSafePosition", "Void", false, "System.Boolean");
RequireCall(Q + "ActionSpawnEntityEvent", "set_entityToSpawn", "Void", false, Q + "AssetRefEntityData");
RequireCall(Q + "ActionSpawnEntityEvent", "set_SpawnParams", "Void", false, Q + "SpawnTransformParams");
RequireCall(Q + "SpawnTransformParams", ".ctor", "Void", false);
RequireCall(Q + "SpawnTransformParams", "set_BoneId", "Void", false, Q + "CharacterBoneId");
RequireCall(Q + "SpawnTransformParams", "set_PosType", "Void", false, Q + "SpawnPositioningType");
RequireCall(Q + "SpawnTransformParams", "set_OrientationType", "Void", false, Q + "SpawnOrientationType");
RequireCall(Q + "SpawnTransformParams", "set_LocalPos", "Void", false, "Il2CppPhoton.Deterministic.FPVector3");
RequireCall(Q + "SpawnTransformParams", "set_LocalRot", "Void", false, "Il2CppPhoton.Deterministic.FPQuaternion");
RequireCall(Q + "MeleeAttackDataBase", "set_HasBlock", "Void", false, "System.Boolean");
RequireCall(Q + "MeleeAttackDataBase", "set_BlockingItemSize", "Void", false, Q + "BlockingItemSizeType");
RequireCall(Q + "MeleeAttackDataBase", "set_BlockHalfAngle", "Void", false, FP);
RequireCall(Q + "ActionData", "set_PowerArmour", "Void", false, FP);
RequireCall(Q + "ActionData", "get_DamageConfig", Q + "ActionDamageConfig", false);
RequireCall(Q + "ActionDamageConfig", "set_BreaksBlock", "Void", false, "System.Boolean");
RequireCall(Q + "ActionDamageConfig", "set_Parryable", "Void", false, "System.Boolean");
RequireCall(Q + "ActionDamageConfig", "get_Damage", Q + "DamageBalanceData", false);
RequireCall(Q + "ActionDamageConfig", "set_Damage", "Void", false, Q + "DamageBalanceData");
RequireCall("Il2CppMoon.Forsaken.EntityView", "get_CurrentActionLayerActionView", "Il2CppMoon.Forsaken.ActionView", false);
RequireCall("Il2CppMoon.Forsaken.ActionView", "get_ActionViewTime", "System.Single", false);
RequireCall("Il2CppMoon.Forsaken.ActionView", "get_QuantumAsset", "Il2Cpp.ActionDataAsset", false);
RequireCall("Il2Cpp.AssetBase", "get_AssetGuid", Guid, false);
RequireCall("Il2CppMoon.Forsaken.HeroShieldView", "get_AudioCompanion", "Il2Cpp.WwiseWeaponCompanion", false);
RequireCall("Il2Cpp.WwiseWeaponCompanion", "PlayBlockerImpactSound", "Void", false);
RequireCall("Il2CppMoon.Forsaken.PlayerCameraShake", "set_Strength", "Void", false, "System.Single");
RequireCall("Il2CppMoon.Forsaken.PlayerCameraShake", "SetCurrentShakeTime", "Void", false, "System.Single");
RequireCall("Il2CppMoon.Forsaken.PlayerCameraShake", "OnStartPlayback", "Void", false);
RequireCall("Il2CppMoon.Forsaken.PlayerCameraShake", "OnStopPlayback", "Void", false);
RequireCall(Q + "WeaponStaticData", "get_WeaponCollider", Q + "AssetRefWeaponColliderData", false);
RequireCall(Q + "WeaponStaticData", "set_WeaponCollider", "Void", false, Q + "AssetRefWeaponColliderData");
RequireCall(Q + "ActionData", "set_UseProceduralInterrupts", "Void", false, "System.Boolean");
RequireCall(Q + "ActionData", "set_UseProceduralRTTMForPlayer", "Void", false, "System.Boolean");
RequireCall(Q + "ActionData", "set_UseProceduralAttackSections", "Void", false, "System.Boolean");
RequireCall(Q + "Core.FrameBase", "GetAllEntityRefs", "Void", false, Collections + "List`1<" + Entity + ">");
RequireCall(Q + "AiUtils", "ExistsAlive", "System.Boolean", true, Frame, Entity);
RequireCall(Q + "AiUtils", "AreEnemies", "System.Boolean", true, Frame, Entity, Entity);

// 5. Audit compiled plugin PE metadata (read-only)
Check(File.Exists(pluginDll), "built plugin DLL exists: " + Path.GetFileName(pluginDll));
if (File.Exists(pluginDll))
{
    using var ps = File.OpenRead(pluginDll);
    using var ppe = new PEReader(ps);
    var pr = ppe.GetMetadataReader();
    string asmName = pr.GetString(pr.GetAssemblyDefinition().Name);
    Check(asmName == "NRFWArsenal" || asmName == "CrucibleUnlock",
        $"plugin AssemblyName == NRFWArsenal or CrucibleUnlock (actual={asmName})");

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
                if (!string.IsNullOrEmpty(ver))
                {
                    hasInfoVersion = !string.IsNullOrEmpty(expectedVersion)
                        ? string.Equals(ver, expectedVersion, StringComparison.Ordinal) ||
                          ver.StartsWith(expectedVersion + "-", StringComparison.Ordinal)
                        : System.Text.RegularExpressions.Regex.IsMatch(ver, @"^\d+\.\d+\.\d+(-.+)?$");
                }
            }
        }
    }
    Check(hasMelonInfo, "MelonInfoAttribute present on NRFWArsenal.dll");
    Check(hasInfoVersion, !string.IsNullOrEmpty(expectedVersion)
        ? $"AssemblyInformationalVersion matches {expectedVersion} (or {expectedVersion}-*)"
        : "AssemblyInformationalVersion matches X.Y.Z (or X.Y.Z-*)");

    var embeddedResources = new HashSet<string>(StringComparer.Ordinal);
    foreach (var mrh in pr.ManifestResources)
    {
        var mr = pr.GetManifestResource(mrh);
        embeddedResources.Add(pr.GetString(mr.Name));
    }
    foreach (var spec in ArsenalRuneIconCatalog.AllSpecs)
        Check(embeddedResources.Contains(spec.ResourceName), "embedded rune icon PNG: " + spec.ResourceName);
    Check(embeddedResources.Contains(ArsenalCatalog.PlagueWhipIconResourceName),
        "embedded Plague Whip icon PNG: " + ArsenalCatalog.PlagueWhipIconResourceName);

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
            string tn = p.GetTypeFromDefinition(dr, th, 0);
            var td = dr.GetTypeDefinition(th);
            var bt = td.BaseType;
            if (!bt.IsNil)
            {
                string bn = bt.Kind == HandleKind.TypeDefinition
                    ? p.GetTypeFromDefinition(dr, (TypeDefinitionHandle)bt, 0)
                    : bt.Kind == HandleKind.TypeReference
                        ? p.GetTypeFromReference(dr, (TypeReferenceHandle)bt, 0)
                        : null;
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

    int scannedInterop = 0;
    var foundStubs = new List<string>();
    var unresolvedInterop = new List<string>();
    var referencedCalls = new HashSet<string>(StringComparer.Ordinal);
    foreach (var mrh in pr.MemberReferences)
    {
        var mr = pr.GetMemberReference(mrh);
        if (mr.GetKind() != MemberReferenceKind.Method) continue;
        string targetType = ResolveMemberParent(pr, p, mr.Parent, out string scopeAsm, out bool isGenericParent);
        if (targetType == null || scopeAsm == null) continue;
        {
            var rs = mr.DecodeMethodSignature(p, null);
            referencedCalls.Add($"{targetType}.{pr.GetString(mr.Name)}({string.Join(",", rs.ParameterTypes)})");
        }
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

    var bannedGenerics = new List<string>();
    var arsenalReferencedCalls = new HashSet<string>(StringComparer.Ordinal);
    var arsenalTypes = new HashSet<string>(StringComparer.Ordinal);
    foreach (var th in pr.TypeDefinitions)
    {
        string tn = p.GetTypeFromDefinition(pr, th, 0);
        if (tn != "Arsenal" && !tn.StartsWith("Arsenal.", StringComparison.Ordinal)) continue;
        foreach (var mh in pr.GetTypeDefinition(th).GetMethods())
        {
            var md = pr.GetMethodDefinition(mh);
            var msig = md.DecodeSignature(p, null);
            arsenalTypes.Add(msig.ReturnType);
            foreach (var pt in msig.ParameterTypes) arsenalTypes.Add(pt);
            if (md.RelativeVirtualAddress == 0) continue;
            var body = ppe.GetMethodBody(md.RelativeVirtualAddress);
            if (!body.LocalSignature.IsNil)
            {
                foreach (var lt in pr.GetStandaloneSignature(body.LocalSignature).DecodeLocalSignature(p, null))
                    arsenalTypes.Add(lt);
            }
            foreach (var ins in GetCilInstructions(ppe, md))
            {
                if (ins.Handle.Kind == HandleKind.MethodSpecification)
                {
                    var ms = pr.GetMethodSpecification((MethodSpecificationHandle)ins.Handle);
                    if (ms.Method.Kind == HandleKind.MemberReference)
                    {
                        var mr = pr.GetMemberReference((MemberReferenceHandle)ms.Method);
                        string callee = pr.GetString(mr.Name);
                        string parent = ResolveMemberParent(pr, p, mr.Parent, out _, out _) ?? "";
                        if ((parent == Q + "EntityRefExtensions" && callee is "Has" or "Get" or "GetData") ||
                            ((parent == Q + "Frame" || parent == "Il2CppQuantum.Core.FrameBase") &&
                             callee is "Has" or "Get" or "TryGet" or "TryGetPointer" or "GetComponentIterator" or "FindAsset"))
                        {
                            var typeArgs = ms.DecodeSignature(p, null);
                            bannedGenerics.Add($"{parent}.{callee}<{string.Join(",", typeArgs)}>");
                        }
                    }
                }
                else if (ins.Handle.Kind == HandleKind.MemberReference)
                {
                    var mr = pr.GetMemberReference((MemberReferenceHandle)ins.Handle);
                    if (mr.GetKind() == MemberReferenceKind.Method)
                    {
                        string parent = ResolveMemberParent(pr, p, mr.Parent, out _, out _);
                        if (parent != null)
                        {
                            var rs = mr.DecodeMethodSignature(p, null);
                            arsenalReferencedCalls.Add($"{parent}.{pr.GetString(mr.Name)}({string.Join(",", rs.ParameterTypes)})");
                        }
                    }
                    else
                    {
                        string parent = ResolveMemberParent(pr, p, mr.Parent, out _, out _);
                        if (parent != null) arsenalTypes.Add(parent);
                    }
                }
                else if (ins.Handle.Kind == HandleKind.TypeReference)
                {
                    arsenalTypes.Add(p.GetTypeFromReference(pr, (TypeReferenceHandle)ins.Handle, 0));
                }
            }
        }
        foreach (var fh in pr.GetTypeDefinition(th).GetFields())
            arsenalTypes.Add(pr.GetFieldDefinition(fh).DecodeSignature(p, null));
    }

    // T-087 Round 3 regression gate: the 2026-12-02 crash was a DynamicAssetDB-only clone that never
    // reached InstanceDataStorage. The built plugin must contain the native registration and the
    // Resolve readback, not only f.AddAsset.
    foreach (string needed in new[]
    {
        Q + "InstanceDataStorageSystem.Add(" + Q + "EntityData)",
        Q + "InstanceDataStorageSystem.Resolve(" + Q + "EntityDataId)",
        Q + "EntityDataRef.Get(" + Frame + ")",
    })
        Check(arsenalReferencedCalls.Contains(needed), "plugin IL calls " + needed);

    Check(!arsenalReferencedCalls.Contains(Q + "Timeline.ActionSegment.set_DurationTime(" + FP + ")"),
        "Arsenal IL never calls ActionSegment.set_DurationTime (avoids 1-frame truncation)");

    bool referencesTransform3D = arsenalTypes.Any(t => t == Q + "Transform3D" || t.Contains(Q + "Transform3D", StringComparison.Ordinal));
    Check(!referencesTransform3D, "Arsenal IL never references Il2CppQuantum.Transform3D (must use TransformComponent)");

    Check(scannedInterop >= 40, $"IL unstripping-stub scan checked {scannedInterop} Unity/IL2CPP methods");
    Check(unresolvedInterop.Count == 0, "all referenced Unity/IL2CPP methods resolved" +
        (unresolvedInterop.Count > 0 ? ": " + string.Join("; ", unresolvedInterop.Take(5)) : ""));
    Check(foundStubs.Count == 0, "zero 'Method unstripping failed' stubs called" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));
    Check(bannedGenerics.Count == 0, "zero banned generic EntityRefExtensions/Frame calls" +
        (bannedGenerics.Count > 0 ? ": " + string.Join("; ", bannedGenerics) : ""));

    // 7. T-163 CoreCLR startup crash regression gate (coreclr.dll+0x9685a):
    // All recursive subclasses of virtual-hooked base types (TimelineActionView, HeroShieldView,
    // HeroWeaponView, ProjectileView, ProjectileData) plus Arsenal-referenced EntityView subclasses
    // (HeroView, ProjectileView) MUST be preloaded in OnInitializeMelon before ANY Harmony hook runs.
    var preloadRequired = new HashSet<string>(StringComparer.Ordinal)
    {
        "Il2CppMoon.Forsaken.HeroView",
        "Il2CppMoon.Forsaken.ProjectileView",
    };
    var virtualHookRoots = new HashSet<string>(StringComparer.Ordinal)
    {
        "Il2CppMoon.Forsaken.TimelineActionView",
        "Il2CppMoon.Forsaken.HeroShieldView",
        "Il2CppMoon.Forsaken.HeroWeaponView",
        "Il2CppMoon.Forsaken.ProjectileView",
        "Il2CppQuantum.ProjectileData",
    };
    var frontier = new HashSet<string>(virtualHookRoots, StringComparer.Ordinal);
    bool added;
    do
    {
        added = false;
        foreach (var kv in interopBases)
        {
            if (frontier.Contains(kv.Value) && frontier.Add(kv.Key))
            {
                preloadRequired.Add(kv.Key);
                added = true;
            }
        }
    } while (added);

    MethodDefinitionHandle FindPluginMethod(string typeFullName, string methodName)
    {
        foreach (var th in pr.TypeDefinitions)
        {
            if (p.GetTypeFromDefinition(pr, th, 0) != typeFullName) continue;
            var td = pr.GetTypeDefinition(th);
            var matches = td.GetMethods()
                .Where(mh => pr.GetString(pr.GetMethodDefinition(mh).Name) == methodName)
                .ToList();
            if (matches.Count == 1) return matches[0];
        }
        return default;
    }

    var onInitHandle = FindPluginMethod("Arsenal.ArsenalMod", "OnInitializeMelon");
    var preloadHandle = FindPluginMethod("Arsenal.ArsenalMod", "PreloadVirtualHookMetadata");
    var installBucklerHandle = FindPluginMethod("Arsenal.ArsenalBucklerRepair", "InstallHooks");
    var patchPrefixHandle = FindPluginMethod("Arsenal.ArsenalMod", "PatchPrefix");
    var patchPostfixHandle = FindPluginMethod("Arsenal.ArsenalMod", "PatchPostfix");

    Check(!onInitHandle.IsNil, "ArsenalMod.OnInitializeMelon exists uniquely");
    Check(!preloadHandle.IsNil, "ArsenalMod.PreloadVirtualHookMetadata exists uniquely");
    Check(!installBucklerHandle.IsNil, "ArsenalBucklerRepair.InstallHooks exists uniquely");

    if (!preloadHandle.IsNil)
    {
        var preloadMd = pr.GetMethodDefinition(preloadHandle);
        Check(preloadMd.Attributes.HasFlag(MethodAttributes.Static), "PreloadVirtualHookMetadata is static");

        var preloadedTokens = new HashSet<string>(StringComparer.Ordinal);
        foreach (var ins in GetCilInstructions(ppe, preloadMd))
        {
            if (ins.Opcode == 0xD0 && ins.Handle.Kind == HandleKind.TypeReference)
                preloadedTokens.Add(p.GetTypeFromReference(pr, (TypeReferenceHandle)ins.Handle, 0));
        }
        var missingPreloads = preloadRequired.Where(t => !preloadedTokens.Contains(t)).OrderBy(t => t, StringComparer.Ordinal).ToList();
        Check(missingPreloads.Count == 0,
            $"PreloadVirtualHookMetadata preloads all {preloadRequired.Count} required subclasses via ldtoken" +
            (missingPreloads.Count > 0 ? " (missing: " + string.Join(", ", missingPreloads) + ")" : ""));
    }

    if (!onInitHandle.IsNil && !preloadHandle.IsNil && !installBucklerHandle.IsNil)
    {
        var initInsns = GetCilInstructions(ppe, pr.GetMethodDefinition(onInitHandle));
        int preloadOffset = initInsns
            .Where(ins => ins.Opcode == 0x28 && ins.Handle == preloadHandle)
            .Select(ins => ins.Offset)
            .DefaultIfEmpty(-1)
            .First();
        int bucklerOffset = initInsns
            .Where(ins => ins.Opcode == 0x28 && ins.Handle == installBucklerHandle)
            .Select(ins => ins.Offset)
            .DefaultIfEmpty(-1)
            .First();
        int firstPatchOffset = initInsns
            .Where(ins => ins.Opcode == 0x28 && (ins.Handle == patchPrefixHandle || ins.Handle == patchPostfixHandle))
            .Select(ins => ins.Offset)
            .DefaultIfEmpty(-1)
            .Min();
        Check(preloadOffset >= 0 && bucklerOffset > preloadOffset && firstPatchOffset > preloadOffset,
            $"OnInitializeMelon calls PreloadVirtualHookMetadata (IL {preloadOffset}) before PatchPrefix/Postfix (IL {firstPatchOffset}) and InstallHooks (IL {bucklerOffset})");
    }

    if (asmName == "CrucibleUnlock")
    {
        var initBundledHandle = FindPluginMethod("CrucibleUnlock.ModMain", "InitializeBundledModules");
        var arsenalInitHandle = FindPluginMethod("Arsenal.ArsenalMod", "OnInitializeMelon");
        Check(!initBundledHandle.IsNil, "CrucibleUnlock.ModMain.InitializeBundledModules exists uniquely");
        if (!initBundledHandle.IsNil && !arsenalInitHandle.IsNil)
        {
            var bundledInsns = GetCilInstructions(ppe, pr.GetMethodDefinition(initBundledHandle));
            int arsenalOffset = bundledInsns
                .Where(ins => (ins.Opcode is 0x28 or 0x6F) && ins.Handle == arsenalInitHandle)
                .Select(ins => ins.Offset)
                .DefaultIfEmpty(-1)
                .First();
            var otherInitHandles = new HashSet<EntityHandle>
            {
                FindPluginMethod("BowgunRepair.Repair", "OnInitializeMelon"),
                FindPluginMethod("EchoCombo.EchoComboMod", "OnInitializeMelon"),
                FindPluginMethod("Necromancy.NecromancyMod", "OnInitializeMelon"),
                FindPluginMethod("Spectre.SpectreMod", "OnInitializeMelon"),
                FindPluginMethod("TieShanKao.TieMod", "OnInitializeMelon"),
            };
            Check(otherInitHandles.All(h => !h.IsNil), "All 5 other bundled OnInitializeMelon methods exist");
            int earliestOther = bundledInsns
                .Where(ins => (ins.Opcode is 0x28 or 0x6F) && otherInitHandles.Contains(ins.Handle))
                .Select(ins => ins.Offset)
                .DefaultIfEmpty(-1)
                .Min();
            Check(arsenalOffset >= 0 && earliestOther > arsenalOffset,
                $"InitializeBundledModules calls ArsenalMod.OnInitializeMelon (IL {arsenalOffset}) before other bundled modules (earliest IL {earliestOther})");
        }
    }
}

Console.WriteLine(failures == 0 ? "ALL PASS (ArsenalHookAudit)" : $"FAILED: {failures} check(s)");
return failures == 0 ? 0 : 1;

static List<(int Offset, ushort Opcode, EntityHandle Handle)> GetCilInstructions(PEReader pe, MethodDefinition md)
{
    var list = new List<(int, ushort, EntityHandle)>();
    if (md.RelativeVirtualAddress == 0) return list;
    var cilOpcodes = typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(System.Reflection.Emit.OpCode))
        .Select(f => (System.Reflection.Emit.OpCode)f.GetValue(null)!)
        .ToDictionary(c => unchecked((ushort)c.Value));
    byte[] il = pe.GetMethodBody(md.RelativeVirtualAddress).GetILBytes();
    int i = 0;
    while (i < il.Length)
    {
        int offset = i;
        ushort code = il[i++];
        if (code == 0xFE)
        {
            if (i >= il.Length) break;
            code = (ushort)(0xFE00 | il[i++]);
        }
        var op = cilOpcodes[code];
        int size = op.OperandType switch
        {
            System.Reflection.Emit.OperandType.InlineNone => 0,
            System.Reflection.Emit.OperandType.ShortInlineBrTarget or System.Reflection.Emit.OperandType.ShortInlineI or System.Reflection.Emit.OperandType.ShortInlineVar => 1,
            System.Reflection.Emit.OperandType.InlineVar => 2,
            System.Reflection.Emit.OperandType.InlineI8 or System.Reflection.Emit.OperandType.InlineR => 8,
            System.Reflection.Emit.OperandType.InlineSwitch => 4 + 4 * Math.Max(0, BitConverter.ToInt32(il, i)),
            _ => 4
        };
        EntityHandle handle = default;
        if (op.OperandType is System.Reflection.Emit.OperandType.InlineMethod or System.Reflection.Emit.OperandType.InlineField
            or System.Reflection.Emit.OperandType.InlineType or System.Reflection.Emit.OperandType.InlineTok)
        {
            if (i + 4 <= il.Length)
            {
                try { handle = MetadataTokens.EntityHandle(BitConverter.ToInt32(il, i)); }
                catch (ArgumentException) { }
            }
        }
        i += size;
        list.Add((offset, code, handle));
    }
    return list;
}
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
static string ResolveMemberParent(MetadataReader r, TypeNames p, EntityHandle parent, out string scopeAsm, out bool isGenericParent)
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
