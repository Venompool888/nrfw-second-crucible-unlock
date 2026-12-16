using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using NRFWJadeStaff;

// Pure System.Reflection.Metadata audit: never loads an inspected game or plugin assembly.
// args: <vendor/generated dir> <built NRFWJadeStaff.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: JadeStaffHookAudit <vendor/generated dir> <NRFWJadeStaff.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginDll = args[1];

var p = new Names();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var fields = new Dictionary<(string Type, string Field), (string FieldType, int Offset, int? EnumInt)>();

string[] assemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cppmoon.common",
    "Il2Cpp__forsaken",
    "Il2Cpp__moonCore",
    "Il2Cpp__moonCoreCommon",
    "Il2Cpp__moonType",
    "Il2Cpp__animation",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
    "UnityEngine.AnimationModule",
    "UnityEngine.ImageConversionModule",
    "UnityEngine.ParticleSystemModule",
    "UnityEngine.PhysicsModule",
};

foreach (string asm in assemblies)
{
    string dllPath = Path.Combine(generatedDir, asm + ".dll");
    if (!File.Exists(dllPath)) continue;
    using var stream = File.OpenRead(dllPath);
    using var pe = new PEReader(stream);
    var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        string tn;
        try { tn = p.GetTypeFromDefinition(r, th, 0); }
        catch { continue; }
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
const string FP = "Il2CppPhoton.Deterministic.FP";

// 1. Audit all 22 declared Harmony hook targets against generated game assemblies.
Check(JadeStaffPolicy.Hooks.Length == 22, $"22 Harmony hooks declared in JadeStaffPolicy.Hooks (actual={JadeStaffPolicy.Hooks.Length})");
foreach (var h in JadeStaffPolicy.Hooks)
{
    int count = methods.Count(m => m.Type == h.Type && m.Method == h.Method && m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(count == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique");
}

// 2. Audit enum constants relied upon by JadeStaffPolicy.
var expectedEnums = new[]
{
    (Q + "WeaponClass", "BoStaff", JadeStaffPolicy.WeaponClassBoStaff),
    (Q + "WeaponClass", "Spear", JadeStaffPolicy.WeaponClassSpear),
    (Q + "WeaponClass", "Halberd", JadeStaffPolicy.WeaponClassHalberd),
    (Q + "WeaponClass", "StraightSword", JadeStaffPolicy.WeaponClassStraightSword),
    (Q + "WeaponType", "BoStaff", JadeStaffPolicy.WeaponTypeBoStaff),
    (Q + "WeaponType", "Spear", JadeStaffPolicy.WeaponTypeSpear),
    (Q + "WeaponType", "Halberd", JadeStaffPolicy.WeaponTypeHalberd),
    (Q + "WeaponType", "Staff", JadeStaffPolicy.WeaponTypeStaff),
    (Q + "HandType", "TwoHandedMeleeWeapon", JadeStaffPolicy.HandTypeTwoHandedMelee),
    ("Il2Cpp.WeaponStaticDataAsset+MovesetLabel", "Polearm", JadeStaffPolicy.MovesetLabelPolearm),
    ("Il2Cpp.ResourceType", "Stamina", JadeStaffPolicy.ResourceTypeStamina),
    ("Il2Cpp.ResourceType", "Focus", JadeStaffPolicy.ResourceTypeFocus),
    ("Il2Cpp.CostMode", "Flat", JadeStaffPolicy.CostModeFlat),
    (Q + "ActionCostType", "Unspecified", JadeStaffPolicy.ActionCostTypeUnspecified),
    (Q + "ActionCostType", "MeleeAttack", JadeStaffPolicy.ActionCostTypeMeleeAttack),
    (Q + "ActionCostType", "Special", JadeStaffPolicy.ActionCostTypeSpecial),
    (Q + "ActionType", "Melee", JadeStaffPolicy.ActionTypeMelee),
    (Q + "ActionType", "Special", JadeStaffPolicy.ActionTypeSpecial),
    (Q + "ActionType", "Dodge", JadeStaffPolicy.ActionTypeDodge),
    (Q + "ActionType", "QuickDodge", JadeStaffPolicy.ActionTypeQuickDodge),
    (Q + "ActionType", "Everything", JadeStaffPolicy.ActionTypeEverything),
    (Q + "ActionArchetype", "AoE", JadeStaffPolicy.ActionArchetypeAoE),
    (Q + "ActionArchetype", "Combo", JadeStaffPolicy.ActionArchetypeCombo),
    (Q + "ActionArchetype", "PowerStrike", JadeStaffPolicy.ActionArchetypePowerStrike),
    (Q + "ActionArchetype", "Knockdown", JadeStaffPolicy.ActionArchetypeKnockdown),
    (Q + "ActionArchetype", "GapCloser", JadeStaffPolicy.ActionArchetypeGapCloser),
    (Q + "ActionArchetype", "Utility", JadeStaffPolicy.ActionArchetypeUtility),
    (Q + "ActionArchetype", "Ranged", JadeStaffPolicy.ActionArchetypeRanged),
    (Q + "ArmamentActionType", "Specials", JadeStaffPolicy.ArmamentActionTypeSpecials),
    (Q + "ArmamentActionType", "NormalCombos", JadeStaffPolicy.ArmamentActionTypeNormalCombos),
    (Q + "ArmamentActionType", "RunCombos", JadeStaffPolicy.ArmamentActionTypeRunCombos),
    (Q + "ArmamentActionType", "QuickstepCombos", JadeStaffPolicy.ArmamentActionTypeQuickstepCombos),
    (Q + "ArmamentActionType", "RollCombos", JadeStaffPolicy.ArmamentActionTypeRollCombos),
    (Q + "ArmamentActionType", "PlungeAttacks", JadeStaffPolicy.ArmamentActionTypePlungeAttacks),
    (Q + "ArmamentActionType", "Parries", JadeStaffPolicy.ArmamentActionTypeParries),
    (Q + "DamageSchool", "Physical", JadeStaffPolicy.DamageSchoolPhysical),
    (Q + "DamageVisualType", "CrushLight", JadeStaffPolicy.DamageVisualCrushLight),
    (Q + "DamageVisualType", "CrushHeavy", JadeStaffPolicy.DamageVisualCrushHeavy),
    (Q + "DamageVisualType", "SlashLight", JadeStaffPolicy.DamageVisualSlashLight),
    (Q + "DamageVisualType", "SlashHeavy", JadeStaffPolicy.DamageVisualSlashHeavy),
    (Q + "CharacterBoneId", "RightHandWeaponSocket", JadeStaffPolicy.CharacterBoneRightHandWeaponSocket),
    (Q + "CharacterBoneId", "LeftHandWeaponSocket", JadeStaffPolicy.CharacterBoneLeftHandWeaponSocket),
    (Q + "QuantumActionSectionId", "InterruptibleByAll", JadeStaffPolicy.SectionInterruptibleByAll),
    (Q + "QuantumActionSectionId", "InterruptibleByMovement", JadeStaffPolicy.SectionInterruptibleByMovement),
    (Q + "QuantumActionSectionId", "InterruptibleByAction", JadeStaffPolicy.SectionInterruptibleByAction),
    (Q + "QuantumActionSectionId", "InterruptibleByNextAttack", JadeStaffPolicy.SectionInterruptibleByNextAttack),
    (Q + "QuantumActionSectionId", "AllowActionQueueing", JadeStaffPolicy.SectionAllowActionQueueing),
    (Q + "QuantumActionSectionId", "AllowNormalAttack", JadeStaffPolicy.SectionAllowNormalAttack),
    (Q + "QuantumActionSectionId", "AllowChargeAttack", JadeStaffPolicy.SectionAllowChargeAttack),
    (Q + "QuantumActionSectionId", "ParryWindow", JadeStaffPolicy.SectionParryWindow),
    (Q + "QuantumActionSectionId", "Impact", JadeStaffPolicy.SectionImpact),
    (Q + "QuantumActionSectionId", "Windup", JadeStaffPolicy.SectionWindup),
    (Q + "QuantumActionSectionId", "ImmunitySturdy", JadeStaffPolicy.SectionImmunitySturdy),
    (Q + "FPEasing", "Linear", JadeStaffPolicy.FPEasingLinear),
    (Q + "FPEasing", "InOutSine", JadeStaffPolicy.FPEasingInOutSine),
    (Q + "FPEasing", "OutQuad", JadeStaffPolicy.FPEasingOutQuad),
    (Q + "ItemRarity", "Gold", JadeStaffPolicy.ItemRarityGold),
    (Q + "EnchantmentType", "Golden", JadeStaffPolicy.EnchantmentTypeGolden),
    (Q + "EnchantableItemType", "Weapon", JadeStaffPolicy.EnchantableItemTypeWeapon),
    (Q + "InputModifier", "Special", JadeStaffPolicy.InputModifierSpecial),
    (Q + "ProjectileMode", "Linear", JadeStaffPolicy.ProjectileModeLinear),
    (Q + "ProjectileCollisionResponseType", "Pierce", JadeStaffPolicy.ProjectileCollisionPierce),
    (Q + "ProjectileCollisionResponseType", "Stop", JadeStaffPolicy.ProjectileCollisionStop),
    (Q + "ProjectileStopReason", "Expired", JadeStaffPolicy.ProjectileStopReasonExpired),
    (Q + "DamageTargetGroup", "Enemies", JadeStaffPolicy.DamageTargetGroupEnemies),
    (Q + "ActionProjectileTargetMode", "ActionTarget", JadeStaffPolicy.ProjectileTargetModeActionTarget),
    (Q + "WeaponColliderData+WeaponColliderType", "Sphere", JadeStaffPolicy.WeaponColliderTypeSphere),
};
foreach (var (t, f, val) in expectedEnums)
    Check(fields.TryGetValue((t, f), out var info) && info.EnumInt == val, $"enum {t}.{f} == {val}");

// 3. Audit native Quantum struct field offsets relied upon by unsafe simulation code.
var expectedOffsets = new[]
{
    (Q + "ActionComponent", "CurrentExecutionRequestId", JadeStaffPolicy.ActionComponentCurrentRequestIdOffset),
    (Q + "ActionComponent", "ActionCtx", JadeStaffPolicy.ActionComponentActionCtxOffset),
    (Q + "ActionRuntime", "HoldingInput", JadeStaffPolicy.ActionRuntimeHoldingInputOffset),
    (Q + "ActionRuntime", "TargetHit", JadeStaffPolicy.ActionRuntimeTargetHitOffset),
    (Q + "CharacterControllerComponent", "Radius", JadeStaffPolicy.ControllerRadiusOffset),
    (Q + "ActionRuntime", "Target", JadeStaffPolicy.ActionRuntimeTargetOffset),
    (Q + "ActionRuntime", "Time", JadeStaffPolicy.ActionRuntimeTimeOffset),
    (Q + "FocusComponent", "m_amount", JadeStaffPolicy.FocusComponentAmountOffset),
    (Q + "FocusComponent", "m_maxAmount", JadeStaffPolicy.FocusComponentMaxAmountOffset),
    (Q + "PawnComponent", "ControllerRef", JadeStaffPolicy.PawnControllerRefOffset),
    (Q + "PlayerControllerComponent", "Player", JadeStaffPolicy.PlayerControllerPlayerOffset),
    (Q + "PlayerControllerComponent", "LockedTargetInternal", JadeStaffPolicy.PlayerControllerLockedTargetOffset),
    (Q + "PlayerControllerComponent", "SoftLockTargetInternal", JadeStaffPolicy.PlayerControllerSoftLockTargetOffset),
    (Q + "PlayerControllerComponent", "CurrentActionInfo", JadeStaffPolicy.PlayerControllerCurrentActionInfoOffset),
    (Q + "PlayerControllerComponent", "QueuedPluginIndex", JadeStaffPolicy.PlayerControllerQueuedPluginIndexOffset),
    (Q + "PlayerControllerComponent", "PluginInstanceData", JadeStaffPolicy.PlayerControllerPluginInstanceDataOffset),
    (Q + "PlayerControllerPluginInstanceData", "Mainhand", JadeStaffPolicy.PluginInstanceDataMainhandOffset),
    (Q + "MainhandPlayerControllerPluginInstanceData", "HeroAttackType", JadeStaffPolicy.MainhandHeroAttackTypeOffset),
    (Q + "MainhandPlayerControllerPluginInstanceData", "AttackType", JadeStaffPolicy.MainhandAttackTypeOffset),
    (Q + "MainhandPlayerControllerPluginInstanceData", "ShouldUpdateCombo", JadeStaffPolicy.MainhandShouldUpdateComboOffset),
    (Q + "MainhandPlayerControllerPluginInstanceData", "WasAttackReleased", JadeStaffPolicy.MainhandWasAttackReleasedOffset),
    (Q + "ComboComponent", "CurrentLength", JadeStaffPolicy.ComboComponentCurrentLengthOffset),
    (Q + "ProjectileComponent", "DamageFlags", JadeStaffPolicy.ProjectileDamageFlagsOffset),
    (Q + "ProjectileComponent", "DamageId", JadeStaffPolicy.ProjectileDamageIdOffset),
    (Q + "ProjectileComponent", "State", JadeStaffPolicy.ProjectileStateOffset),
    (Q + "ProjectileComponent", "Data", JadeStaffPolicy.ProjectileDataOffset),
    (Q + "ProjectileComponent", "FiringWeaponData", JadeStaffPolicy.ProjectileFiringWeaponOffset),
    (Q + "ProjectileComponent", "InstigatorRef", JadeStaffPolicy.ProjectileInstigatorOffset),
    (Q + "ProjectileComponent", "StateTime", JadeStaffPolicy.ProjectileStateTimeOffset),
    (Q + "ProjectileComponent", "Velocity", JadeStaffPolicy.ProjectileVelocityOffset),
    (Q + "TransformComponent", "RawPosition", JadeStaffPolicy.TransformRawPositionOffset),
    (Q + "WeaponComponent", "_RuneSlots_", JadeStaffPolicy.WeaponComponentRuneSlotsOffset),
    (FP, "RawValue", 0x0),
};
foreach (var (t, f, off) in expectedOffsets)
    Check(fields.TryGetValue((t, f), out var info) && info.Offset == off, $"offset {t}.{f} == 0x{off:X}");

// 4. Audit built plugin PE: assembly name, zero embedded third-party assets, and assembly-wide PatchPrefix/PatchPostfix call parity.
Check(File.Exists(pluginDll), "plugin DLL exists");
if (File.Exists(pluginDll))
{
    using var ps = File.OpenRead(pluginDll);
    using var ppe = new PEReader(ps);
    var pr = ppe.GetMetadataReader();

    string asmName = pr.GetString(pr.GetAssemblyDefinition().Name);
    Check(asmName == "NRFWJadeStaff", $"assembly name == NRFWJadeStaff (actual={asmName})");

    int embeddedCount = pr.ManifestResources.Count;
    Check(embeddedCount == 0, $"zero embedded binary assets in NRFWJadeStaff.dll (actual={embeddedCount})");

    var patchTokens = new HashSet<int>();
    foreach (var th in pr.TypeDefinitions)
    {
        var td = pr.GetTypeDefinition(th);
        if (pr.GetString(td.Name) != "JadeStaffMod") continue;
        foreach (var mh in td.GetMethods())
        {
            string mn = pr.GetString(pr.GetMethodDefinition(mh).Name);
            if (mn is "PatchPrefix" or "PatchPostfix")
                patchTokens.Add(System.Reflection.Metadata.Ecma335.MetadataTokens.GetToken(mh));
        }
    }

    int patchHelperCalls = 0;
    foreach (var th in pr.TypeDefinitions)
    {
        var td = pr.GetTypeDefinition(th);
        foreach (var mh in td.GetMethods())
        {
            var md = pr.GetMethodDefinition(mh);
            if (md.RelativeVirtualAddress == 0) continue;
            var body = ppe.GetMethodBody(md.RelativeVirtualAddress);
            var il = body.GetILBytes();
            if (il == null) continue;
            for (int i = 0; i + 4 < il.Length; ++i)
            {
                if (il[i] == 0x28 && patchTokens.Contains(BitConverter.ToInt32(il, i + 1)))
                    ++patchHelperCalls;
            }
        }
    }
    Check(patchHelperCalls == JadeStaffPolicy.Hooks.Length,
        $"assembly-wide JadeStaffMod.PatchPrefix/PatchPostfix call sites ({patchHelperCalls}) == JadeStaffPolicy.Hooks.Length ({JadeStaffPolicy.Hooks.Length})");
}

Console.WriteLine($"JadeStaffHookAudit: passed={passed} failures={failures}");
return failures == 0 ? 0 : 1;

sealed class Names : ISignatureTypeProvider<string, object?>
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

    public string GetTypeFromSpecification(MetadataReader r, object? _, TypeSpecificationHandle h, byte __) =>
        r.GetTypeSpecification(h).DecodeSignature(this, null);
    public string GetSZArrayType(string e) => e + "[]";
    public string GetArrayType(string e, ArrayShape s) => e + "[,]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetPointerType(string e) => e + "*";
    public string GetPinnedType(string e) => e;
    public string GetModifiedType(string m, string u, bool _) => u;
    public string GetFunctionPointerType(MethodSignature<string> s) => "fn*";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => $"{g}<{string.Join(",", a)}>";
    public string GetGenericMethodParameter(object? _, int i) => $"!!{i}";
    public string GetGenericTypeParameter(object? _, int i) => $"!{i}";
}
