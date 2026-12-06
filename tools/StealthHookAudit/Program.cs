using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Stealth;

// Pure System.Reflection.Metadata PE audit: never loads an inspected game or plugin assembly.
// args: <vendor/generated dir> <built NRFWStealth.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: StealthHookAudit <vendor/generated dir> <built NRFWStealth.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginPath = args[1];

var p = new Names();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var layouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var bases = new Dictionary<string, string>();
var types = new HashSet<string>();
var weaponClasses = new Dictionary<string, int>();
var debugFlags = new Dictionary<string, int>();
var finisherTypes = new Dictionary<string, int>();
var heroComponentFlags = new Dictionary<string, int>();
var damageResponseTypes = new Dictionary<string, int>();
var sneakingStates = new Dictionary<string, int>();
var meshTriangleFlags = new Dictionary<string, int>();

const string Q = "Il2CppQuantum.";
const string Arrays = "Il2CppInterop.Runtime.InteropTypes.Arrays.";
const string Collections = "Il2CppSystem.Collections.Generic.";
const string Frame = Q + "Frame";
const string FP = "Il2CppPhoton.Deterministic.FP";
const string Guid = Q + "AssetGuid";
const string Entity = Q + "EntityRef";
const string Asset = Q + "AssetObject";

var checkedFields = new[]
{
    (Type: Q + "PlayerControllerComponent", Field: "PluginInstanceData", FieldType: Q + "PlayerControllerPluginInstanceData", Offset: 0xA0),
    (Type: Q + "PlayerControllerComponent", Field: "Hero", FieldType: Entity, Offset: 0x38),
    (Type: Q + "PlayerControllerComponent", Field: "LockedTargetInternal", FieldType: Entity, Offset: 0x40),
    (Type: Q + "PlayerControllerPluginInstanceData", Field: "DebugFlags", FieldType: Q + "PluginInstanceDebugFlags", Offset: 0x0C),
    (Type: Q + "PlayerControllerPluginInstanceData", Field: "Sneaking", FieldType: Q + "SneakingPlayerControllerPluginInstanceData", Offset: 0x1B0),
    (Type: Q + "SneakingPlayerControllerPluginInstanceData", Field: "SneakSurface", FieldType: Q + "SneakSurfaceApproximation", Offset: 0x58),
    (Type: Q + "SneakSurfaceApproximation", Field: "valid", FieldType: Q + "QBoolean", Offset: 0x00),
    (Type: Q + "SneakSurfaceApproximation", Field: "normal", FieldType: "Il2CppPhoton.Deterministic.FPVector3", Offset: 0x08),
    (Type: Q + "SneakSurfaceApproximation", Field: "point", FieldType: "Il2CppPhoton.Deterministic.FPVector3", Offset: 0x20),
    (Type: Q + "TransformComponent", Field: "RawPosition", FieldType: "Il2CppPhoton.Deterministic.FPVector3", Offset: 0x08),
    (Type: "Il2CppPhoton.Deterministic.FPVector3", Field: "X", FieldType: FP, Offset: 0x00),
    (Type: "Il2CppPhoton.Deterministic.FPVector3", Field: "Z", FieldType: FP, Offset: 0x10),
    (Type: Q + "AiTargetableComponent", Field: "AttackersCount", FieldType: "System.Byte", Offset: 0x00),
    (Type: Q + "ActionComponent", Field: "ActionInstanceDataAllocation", FieldType: Q + "ActionComponent+_ActionInstanceDataAllocation_e__FixedBuffer", Offset: 0x04),
    (Type: Q + "ActionComponent", Field: "_ActionInstanceData_", FieldType: Q + "ActionComponent+__ActionInstanceData__e__FixedBuffer", Offset: 0x24),
    (Type: Q + "Input", Field: "Attack", FieldType: Q + "Button", Offset: 0x28),
    (Type: Q + "Button", Field: "_frameDown", FieldType: "System.Int32", Offset: 0x04),
    (Type: Q + "Button", Field: "_frameCurrent", FieldType: "System.Int32", Offset: 0x08),
    (Type: Q + "SneakingInstanceData", Field: "WantsTap", FieldType: Q + "QBoolean", Offset: 0x28),
    (Type: Q + "SneakingInstanceData", Field: "State", FieldType: Q + "SneakingState", Offset: 0x2C),
    (Type: Q + "SneakingInstanceData", Field: "DesiredMovementSpeed", FieldType: FP, Offset: 0x38),
    (Type: Q + "SneakingInstanceData", Field: "StateTime", FieldType: FP, Offset: 0x58),
    (Type: Q + "Perception", Field: "GroupAlertRadius", FieldType: FP, Offset: 0x38),
    (Type: Q + "Perception", Field: "HearingRadius", FieldType: FP, Offset: 0x10),
    (Type: Q + "Perception", Field: "HearingRadiusLoud", FieldType: FP, Offset: 0x18),
    (Type: Q + "AssetGuid", Field: "Value", FieldType: "System.Int64", Offset: 0x00),
    (Type: FP, Field: "RawValue", FieldType: "System.Int64", Offset: 0x00),
    (Type: Q + "EntityRef", Field: "Raw", FieldType: "System.UInt64", Offset: 0x00),
    (Type: Q + "AssetRefHeroItemData", Field: "Id", FieldType: Guid, Offset: 0x00),
    (Type: Q + "AssetRefActionData", Field: "Id", FieldType: Guid, Offset: 0x00),
    (Type: Q + "AssetRefFinisherPairedActionData", Field: "Id", FieldType: Guid, Offset: 0x00),
    (Type: Q + "RuneDataRef", Field: "m_index", FieldType: "System.Int32", Offset: 0x00),
    (Type: Q + "RuntimeActivityId", Field: "InternalId", FieldType: "System.Int64", Offset: 0x00),
    (Type: Q + "FocusComponent", Field: "m_amount", FieldType: FP, Offset: 0x08),
    (Type: Q + "FocusComponent", Field: "m_infiniteEnabled", FieldType: Q + "QBoolean", Offset: 0x00),
    (Type: Q + "HeroComponent", Field: "Flags", FieldType: Q + "HeroComponentFlags", Offset: 0x00),
    (Type: Q + "CharacterControllerComponent", Field: "WallCollisionsCount", FieldType: "System.Int32", Offset: 0x18),
    (Type: Q + "CharacterControllerComponent", Field: "_WallCollisions_", FieldType: Q + "CharacterControllerComponent+__WallCollisions__e__FixedBuffer", Offset: 0xB8),
    (Type: Q + "CharacterControllerWallCollision", Field: "SurfaceFlags", FieldType: "System.Int32", Offset: 0x00),
    (Type: Q + "Transform3D", Field: "Position", FieldType: "Il2CppPhoton.Deterministic.FPVector3", Offset: 0x00),
    (Type: Q + "Damage", Field: "HitEntity", FieldType: Entity, Offset: 0x28),
    (Type: Q + "DamageResponse", Field: "Type", FieldType: Q + "DamagePayloadResponseType", Offset: 0x08),
    (Type: Q + "DamageResponse", Field: "AmountTaken", FieldType: FP, Offset: 0x28),
    (Type: Q + "DamageResponse", Field: "PoiseDamageTaken", FieldType: FP, Offset: 0x38),
    (Type: Q + "DamageResponse", Field: "StaggerTaken", FieldType: FP, Offset: 0x40),
}.ToLookup(f => f.Type);

string[] assemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cpp__forsaken",
    "Il2Cpp__timeline",
    "Il2Cpp__wwise",
    "Il2CppAK.Wwise.Unity.API",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
};

foreach (string assembly in assemblies)
{
    using var s = File.OpenRead(Path.Combine(generatedDir, assembly + ".dll"));
    using var pe = new PEReader(s);
    var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        string tn = p.GetTypeFromDefinition(r, th, 0);
        types.Add(tn);
        var td = r.GetTypeDefinition(th);
        var bt = td.BaseType;
        if (!bt.IsNil)
        {
            bases[tn] = bt.Kind == HandleKind.TypeDefinition
                ? p.GetTypeFromDefinition(r, (TypeDefinitionHandle)bt, 0)
                : bt.Kind == HandleKind.TypeReference
                    ? p.GetTypeFromReference(r, (TypeReferenceHandle)bt, 0)
                    : "?";
        }

        foreach (var mh in td.GetMethods())
        {
            var m = r.GetMethodDefinition(mh);
            var sg = m.DecodeSignature(p, (object)null);
            methods.Add((tn, r.GetString(m.Name), sg.ReturnType, sg.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(MethodAttributes.Static)));
        }

        if (tn == Q + "WeaponClass" || tn == Q + "PluginInstanceDebugFlags" || tn == Q + "FinisherType" ||
            tn == Q + "HeroComponentFlags" || tn == Q + "DamagePayloadResponseType" || tn == Q + "SneakingState" ||
            tn == Q + "MeshTriangleFlags")
        {
            var targetDict = tn == Q + "WeaponClass" ? weaponClasses
                : tn == Q + "PluginInstanceDebugFlags" ? debugFlags
                : tn == Q + "FinisherType" ? finisherTypes
                : tn == Q + "HeroComponentFlags" ? heroComponentFlags
                : tn == Q + "DamagePayloadResponseType" ? damageResponseTypes
                : tn == Q + "SneakingState" ? sneakingStates
                : meshTriangleFlags;
            foreach (var fh in td.GetFields())
            {
                var field = r.GetFieldDefinition(fh);
                var dv = field.GetDefaultValue();
                if (!dv.IsNil)
                {
                    var constant = r.GetConstant(dv);
                    if (constant.TypeCode == ConstantTypeCode.Int32)
                        targetDict[r.GetString(field.Name)] = r.GetBlobReader(constant.Value).ReadInt32();
                    else if (constant.TypeCode == ConstantTypeCode.Byte)
                        targetDict[r.GetString(field.Name)] = r.GetBlobReader(constant.Value).ReadByte();
                }
            }
        }

        foreach (var candidate in checkedFields[tn])
        {
            foreach (var fh in td.GetFields())
            {
                var field = r.GetFieldDefinition(fh);
                if (r.GetString(field.Name) == candidate.Field)
                    layouts.Add((tn, candidate.Field, field.DecodeSignature(p, (object)null), field.GetOffset()));
            }
        }
    }
}

int failures = 0;
int checks = 0;
void Check(bool ok, string what)
{
    ++checks;
    Console.WriteLine((ok ? "PASS: " : "FAIL: ") + what);
    if (!ok) ++failures;
}

void CheckCall(string type, string name, string result, bool isStatic, params string[] parameters)
{
    int count = methods.Count(m => m.Type == type && m.Method == name && m.Return == result && m.Static == isStatic &&
        m.Args.SequenceEqual(parameters));
    Check(count == 1, $"call {type}.{name}({string.Join(", ", parameters)}) -> {result}");
}

// 1. Audit all Harmony hook target signatures declared in StealthPolicy.Hooks
Check(StealthPolicy.Hooks.Length == 22, "22 Harmony hooks registered in StealthPolicy.Hooks");
foreach (var h in StealthPolicy.Hooks)
{
    int n = methods.Count(m => m.Type == h.Type && m.Method == h.Method && m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(n == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique");
}

// 2. Audit native struct field layouts & offsets
foreach (var group in checkedFields)
    foreach (var f in group)
        Check(layouts.Contains(f), $"layout {f.Type}.{f.Field} : {f.FieldType} @0x{f.Offset:X}");

// 3. Audit enum constants against StealthPolicy
Check(debugFlags.TryGetValue("AutoSneaking", out int autoSneakVal) && autoSneakVal == StealthPolicy.DebugFlagAutoSneaking,
    $"PluginInstanceDebugFlags.AutoSneaking == 0x{StealthPolicy.DebugFlagAutoSneaking:X}");
Check(debugFlags.TryGetValue("Sidling", out int sidlingVal) && sidlingVal == StealthPolicy.DebugFlagSidling,
    $"PluginInstanceDebugFlags.Sidling == 0x{StealthPolicy.DebugFlagSidling:X}");
Check(finisherTypes.TryGetValue("Riposte", out int riposteVal) && riposteVal == 2,
    "FinisherType.Riposte == 2");
Check(heroComponentFlags.TryGetValue("ExecutingWeaponSpecial", out int fSpec) && fSpec == StealthPolicy.HeroFlagExecutingWeaponSpecial,
    $"HeroComponentFlags.ExecutingWeaponSpecial == 0x{StealthPolicy.HeroFlagExecutingWeaponSpecial:X}");
Check(heroComponentFlags.TryGetValue("ExecutingWeaponAttack", out int fAtk) && fAtk == StealthPolicy.HeroFlagExecutingWeaponAttack,
    $"HeroComponentFlags.ExecutingWeaponAttack == 0x{StealthPolicy.HeroFlagExecutingWeaponAttack:X}");
Check(heroComponentFlags.TryGetValue("ExecutingWeaponChargeAttack", out int fChg) && fChg == StealthPolicy.HeroFlagExecutingWeaponChargeAttack,
    $"HeroComponentFlags.ExecutingWeaponChargeAttack == 0x{StealthPolicy.HeroFlagExecutingWeaponChargeAttack:X}");
Check(heroComponentFlags.TryGetValue("ExecutingRunAttack", out int fRun) && fRun == StealthPolicy.HeroFlagExecutingRunAttack,
    $"HeroComponentFlags.ExecutingRunAttack == 0x{StealthPolicy.HeroFlagExecutingRunAttack:X}");
Check(heroComponentFlags.TryGetValue("SelfInCombat", out int fSelfCombat) && fSelfCombat == StealthPolicy.HeroFlagSelfInCombat,
    $"HeroComponentFlags.SelfInCombat == 0x{StealthPolicy.HeroFlagSelfInCombat:X}");
Check(sneakingStates.TryGetValue("Starting", out int sStart) && sStart == StealthPolicy.SneakingStateStarting &&
      sneakingStates.TryGetValue("Idle", out int sIdle) && sIdle == StealthPolicy.SneakingStateIdle &&
      sneakingStates.TryGetValue("MovingLeft", out int sLeft) && sLeft == StealthPolicy.SneakingStateMovingLeft &&
      sneakingStates.TryGetValue("MovingRight", out int sRight) && sRight == StealthPolicy.SneakingStateMovingRight &&
      sneakingStates.TryGetValue("Tap", out int sTap) && sTap == StealthPolicy.SneakingStateTap &&
      sneakingStates.TryGetValue("Exiting", out int sExit) && sExit == StealthPolicy.SneakingStateExiting,
    "SneakingState enum values match StealthPolicy (Starting=0..Exiting=5)");
Check(damageResponseTypes.TryGetValue("Taken", out int dmgTaken) && dmgTaken == StealthPolicy.DamageResponseTaken,
    $"DamagePayloadResponseType.Taken == {StealthPolicy.DamageResponseTaken}");
Check(meshTriangleFlags.TryGetValue("DamageSurface", out int mtfDmg) && mtfDmg == StealthPolicy.MeshTriangleFlagDamageSurface &&
      meshTriangleFlags.TryGetValue("NotSneakable", out int mtfNoSidle) && mtfNoSidle == StealthPolicy.MeshTriangleFlagNotSneakable &&
      meshTriangleFlags.TryGetValue("WallClimbable", out int mtfClimb) && mtfClimb == StealthPolicy.MeshTriangleFlagWallClimbable,
    "MeshTriangleFlags constants match StealthPolicy (DamageSurface=0x2, NotSneakable=0x20, WallClimbable=0x40)");

var il2cppWeaponValues = weaponClasses.Values.ToHashSet();
var policyAllWeapons = StealthPolicy.MeleeRiposteClassification.Select(x => x.WeaponClass)
    .Concat(StealthPolicy.ExcludedNonMeleeWeaponClasses).ToHashSet();
Check(il2cppWeaponValues.SetEquals(policyAllWeapons),
    $"StealthPolicy weapon partition ({policyAllWeapons.Count}) matches Il2CppQuantum.WeaponClass ({il2cppWeaponValues.Count})");

// 4. Audit Module A/B/C runtime call contracts
CheckCall(Q + "InvisibilitySystem", ".ctor", "Void", false);
CheckCall(Q + "SystemBase", "IsEnabledInHierarchy", "System.Boolean", false, Frame);
CheckCall(Q + "SystemBase", "Enable", "Void", false, Frame);
CheckCall(Q + "SystemBase", "get__children", Arrays + "Il2CppReferenceArray`1<" + Q + "SystemBase>", false);
CheckCall(Frame, "get_DeltaTime", FP, false);
CheckCall(Q + "InvisibilityActionData", "IsCurrentlyInvisible", "System.Boolean", false, Frame, Entity);
CheckCall(Q + "InvisibilityActionData", "SetInvisible", "Void", false, Frame, Entity, "System.Boolean");
CheckCall(Q + "InvisibilityActionData", "get_FocusDrainPerSecond", FP, false);
CheckCall(Q + "InvisibilityActionData", "get_ActivationDelay", FP, false);
CheckCall(Q + "InvisibilityActionData", "set_ActivationDelay", "Void", false, FP);
CheckCall(Q + "InvisibilityActionData", "get_MinimumDuration", FP, false);
CheckCall(Q + "InvisibilityActionData", "get_BreakOnDamage", "System.Boolean", false);
CheckCall(Q + "InvisibilityActionData", "get_BreakOnAttack", "System.Boolean", false);
CheckCall(Q + "AiTargetableComponent", "IsInvisible", "System.Boolean", true, Frame, Entity);
CheckCall(Q + "FocusComponent", "get_Amount", FP, false);
CheckCall(Q + "FocusComponent", "get_InfiniteEnabled", "System.Boolean", false);
CheckCall(Q + "FocusComponent", "Drain", FP, false, Frame, Q + "PayloadProxyGroup", Entity, FP);
CheckCall(Q + "PayloadProxyAPI", "GetEmpty", Q + "PayloadProxyGroup", true);
CheckCall(Frame + "+FrameEvents", "InvisibilityDeactivated", Q + "EventInvisibilityDeactivated", false, Entity, Guid, "Il2CppPhoton.Deterministic.FPVector3");

const string InvisEffect = "Il2CppMoon.Forsaken.InvisibilityVisualEffect";
const string TimelineView = "Il2CppMoon.Forsaken.TimelineActionView";
CheckCall(InvisEffect, "get_m_entityView", "Il2CppMoon.Forsaken.EntityView", false);
CheckCall(InvisEffect, "set_m_entityView", "Void", false, "Il2CppMoon.Forsaken.EntityView");
CheckCall(InvisEffect, "get_m_renderers", Collections + "List`1<UnityEngine.Renderer>", false);
CheckCall(InvisEffect, "get_m_isInvisible", "System.Boolean", false);
CheckCall(InvisEffect, "get_m_currentAlpha", "System.Single", false);
CheckCall(InvisEffect, "set_m_currentAlpha", "Void", false, "System.Single");
CheckCall(InvisEffect, "set_m_targetAlpha", "Void", false, "System.Single");
CheckCall(InvisEffect, "set_m_fadeSpeed", "Void", false, "System.Single");
CheckCall(InvisEffect, "RefreshRenderers", "Void", false);
CheckCall(InvisEffect, "SetInvisible", "Void", false, "System.Boolean", "System.Single", "System.Single");
CheckCall(InvisEffect, "ApplyAlphaToRenderers", "Void", false, "System.Single");
CheckCall("Il2CppMoon.Forsaken.EntityViewTracker", "TryGetByEntityRef", "System.Boolean", true, Entity, "Il2CppMoon.Forsaken.EntityView&");
CheckCall("Il2CppMoon.Forsaken.ShaderApi", "HasProperty", "System.Boolean", true, "UnityEngine.Renderer", "Il2CppMoon.Forsaken.ShaderPropertyIdFloat");
CheckCall("UnityEngine.GameObject", "GetComponentsInChildren", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<UnityEngine.Component>", false, "Il2CppSystem.Type", "System.Boolean");
CheckCall("UnityEngine.GameObject", "GetComponentInChildren", "UnityEngine.Component", false, "Il2CppSystem.Type", "System.Boolean");
CheckCall(TimelineView, "get_Timeline", "Il2CppMoon.Timeline.MoonTimeline", false);
CheckCall(TimelineView, "get_EffectiveTimeline", "Il2CppMoon.Timeline.MoonTimeline", false);
CheckCall(TimelineView, "get_m_runningTimeline", "Il2CppMoon.Timeline.MoonTimeline", false);
CheckCall("Il2CppMoon.Forsaken.ActionView", "get_UseAsQAction", "System.Boolean", false);
CheckCall("Il2CppMoon.Forsaken.ActionView", "get_OwningEntityView", "Il2CppMoon.Forsaken.EntityView", false);
CheckCall("Il2CppMoon.Forsaken.EntityView", "get_PrimarySoundHost", "Il2CppMoon.Wwise.SoundHost", false);
CheckCall("Il2CppMoon.Wwise.SoundHost", "get_IsActive", "System.Boolean", false);
CheckCall("Il2CppMoon.Wwise.SoundHost", "get_Id", "System.UInt64", false);
CheckCall("Il2CppMoon.Wwise.SoundHost", "get_GameObject", "System.UInt64", false);
CheckCall("Il2Cpp.AkSoundEngine", "PostEvent", "System.UInt32", true, "System.UInt32", "System.UInt64");
CheckCall("UnityEngine.Time", "get_deltaTime", "System.Single", true);
Check(bases.TryGetValue("Il2CppMoon.Forsaken.InvisibilityActionView", out var iavBase) && iavBase == TimelineView,
    "InvisibilityActionView derives from TimelineActionView");
CheckCall("UnityEngine.GameObject", "GetComponent", "UnityEngine.Component", false, "Il2CppSystem.Type");
CheckCall("UnityEngine.GameObject", "AddComponent", "UnityEngine.Component", false, "Il2CppSystem.Type");

CheckCall(Q + "HeroRuneData", "get_IsUtility", "System.Boolean", false);
CheckCall(Q + "HeroRuneData", "get_Actions", Arrays + "Il2CppStructArray`1<" + Q + "AssetRefActionData>", false);
CheckCall(Q + "HeroItemData", "get_CanBeDropped", "System.Boolean", false);
CheckCall(Q + "HeroItemData", "set_CanBeDropped", "Void", false, "System.Boolean");
CheckCall(Q + "RunesAPI", "GetRune", Q + "RuneDataRef", true, Frame, Q + "AssetRefHeroItemData");
CheckCall(Q + "VendorTableData", "get_Items", Arrays + "Il2CppReferenceArray`1<" + Q + "VendorTableData+VendorTableItem>", false);
CheckCall(Q + "VendorTableData", "set_Items", "Void", false, Arrays + "Il2CppReferenceArray`1<" + Q + "VendorTableData+VendorTableItem>");
CheckCall(Q + "ItemsAPI", "Create", Entity, true, Frame, Q + "HeroItemData", "System.Int32", Q + "ItemRarity", Q + "NewInventoryItemSource");
CheckCall(Q + "InventoryAPI", "DirectlyAddItemToInventoryOrDropAsBag", "System.Boolean", true, Frame, Entity, Entity, Q + "NewInventoryItemSource", "System.Boolean");
CheckCall(Q + "InventoryAPI", "TransferCount", "Il2CppSystem.ValueTuple`2<" + Entity + ",System.Int32>", true,
    Frame, Entity, Entity, "System.Int32", Q + "NewInventoryItemSource", "System.Boolean", "System.Boolean", "System.Boolean");
CheckCall(Q + "InventoryAPI", "GetItemMatchingCount", "System.Int32", true, Frame, Entity, Q + "AssetRefHeroItemData", "System.Boolean");
CheckCall(Q + "InventoryAPI", "GetInventoryEntity", Entity, true, Frame, Entity);

CheckCall(Q + "AiControllerData", "get_PerceptionData", Q + "PerceptionData", false);
CheckCall(Q + "PerceptionData", "get_GroupAlertRadius", FP, false);
CheckCall(Q + "PerceptionData", "set_GroupAlertRadius", "Void", false, FP);
CheckCall(Q + "PerceptionData", "get_HearingRadius", FP, false);
CheckCall(Q + "PerceptionData", "get_HearingRadiusLoud", FP, false);
CheckCall(Q + "PerceptionData", "get_VisionRadius", FP, false);
Check(bases.TryGetValue(Q + "CritterAiControllerData", out var critterBase) && critterBase == Q + "AiControllerData",
    "CritterAiControllerData derives from AiControllerData");
CheckCall("Il2CppMoon.Forsaken.Core", "get_AssetCtx", "Il2Cpp.IAssetWrapperResolver", true);
CheckCall("Il2Cpp.RuntimeAssetResolutionContext", "get_m_allAssets", Collections + "List`1<" + Asset + ">", false);

CheckCall(Q + "FinisherWeaponConfig", "get_FinisherPairs",
    Arrays + "Il2CppReferenceArray`1<" + Q + "FinisherWeaponConfig+WeaponFinisherPair>", false);
CheckCall(Q + "FinisherWeaponConfig", "set_FinisherPairs", "Void", false,
    Arrays + "Il2CppReferenceArray`1<" + Q + "FinisherWeaponConfig+WeaponFinisherPair>");
CheckCall(Q + "FinisherWeaponConfig+WeaponFinisherPair", ".ctor", "Void", false);
CheckCall(Q + "FinisherWeaponConfig+WeaponFinisherPair", "set_Class", "Void", false, Q + "WeaponClass");
CheckCall(Q + "FinisherWeaponConfig+WeaponFinisherPair", "set_PairedAction", "Void", false, Q + "AssetRefFinisherPairedActionData");
CheckCall(Q + "FinisherPairedActionData", "get_Type", Q + "FinisherType", false);

CheckCall(Frame, "get_Game", Q + "MoonQuantumGame", false);
CheckCall(Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", false);
CheckCall(Frame, "get_IsAuthoritativeVerified", "System.Boolean", false);
CheckCall("Il2CppPhoton.Deterministic.DeterministicFrame", "get_IsVerified", "System.Boolean", false);

CheckCall(Q + "PlayerControllerComponent", "HasLockedTarget", "System.Boolean", false, Frame);
CheckCall(Q + "ActionComponent", "GetData", Q + "ActionData", false, Frame, "System.Int32");
CheckCall(Q + "Core.FrameBase", "get_Heap", Q + "Allocator.FrameHeap", false);
CheckCall(Q + "Allocator.FrameHeap", "Void", "Void*", false, Q + "Ptr");
CheckCall(Q + "HeroData", "get_SneakingMinWallHeight", FP, false);
CheckCall(Q + "HeroData", "set_SneakingMinWallHeight", "Void", false, FP);
CheckCall(Q + "HeroData", "get_SneakingMaxWallDistance", FP, false);
CheckCall(Q + "HeroData", "set_SneakingMaxWallDistance", "Void", false, FP);
CheckCall(Q + "HeroData", "get_SneakingWallMinWidth", FP, false);
CheckCall(Q + "HeroData", "set_SneakingWallMinWidth", "Void", false, FP);
CheckCall(Q + "SneakingPlayerControllerPlugin", "get_EnterStickyDelay", FP, false);
CheckCall(Q + "SneakingPlayerControllerPlugin", "set_EnterStickyDelay", "Void", false, FP);
CheckCall(Q + "SneakingPlayerControllerPlugin", "get_EnterStickyAngleThreshold", FP, false);
CheckCall(Q + "SneakingPlayerControllerPlugin", "set_EnterStickyAngleThreshold", "Void", false, FP);
CheckCall(Q + "SneakingPlayerControllerPlugin", "get_StartDelay", FP, false);
CheckCall(Q + "SneakingPlayerControllerPlugin", "set_StartDelay", "Void", false, FP);
CheckCall(Q + "SneakingPlayerControllerPlugin", "get_StartAngleThreshold", FP, false);
CheckCall(Q + "SneakingPlayerControllerPlugin", "set_StartAngleThreshold", "Void", false, FP);
CheckCall(Q + "SneakingData", "get_MinWallAngleCosine", FP, false);
CheckCall(Q + "SneakingData", "set_MinWallAngleCosine", "Void", false, FP);

// 5. Audit built NRFWStealth.dll PE metadata (no assembly load)
Check(File.Exists(pluginPath), "built plugin exists: " + Path.GetFileName(pluginPath));
if (File.Exists(pluginPath))
{
    using var ps = File.OpenRead(pluginPath);
    using var ppe = new PEReader(ps);
    var pr = ppe.GetMetadataReader();
    string asmName = pr.GetString(pr.GetAssemblyDefinition().Name);
    Check(asmName == "NRFWStealth", "AssemblyName == NRFWStealth (actual: " + asmName + ")");

    var refs = pr.AssemblyReferences.Select(h => pr.GetString(pr.GetAssemblyReference(h).Name)).ToHashSet();
    Check(!refs.Contains("CrucibleUnlock") && !refs.Contains("NRFWNecromancy"),
        "NRFWStealth has no dependency on CrucibleUnlock or NRFWNecromancy");
    Check(refs.Contains("0Harmony") && refs.Contains("MelonLoader"),
        "NRFWStealth references 0Harmony and MelonLoader");

    bool hasStealthMod = false;
    var stealthMethods = new HashSet<string>();
    foreach (var th in pr.TypeDefinitions)
    {
        string tn = p.GetTypeFromDefinition(pr, th, 0);
        if (tn == "Stealth.StealthMod")
        {
            hasStealthMod = true;
            foreach (var mh in pr.GetTypeDefinition(th).GetMethods())
                stealthMethods.Add(pr.GetString(pr.GetMethodDefinition(mh).Name));
        }
    }
    Check(hasStealthMod, "Stealth.StealthMod type present in NRFWStealth.dll");
    string[] expectedCallbacks =
    {
        "AfterCreateSystems", "AfterInitializeContent", "AfterEndOfFrame",
        "BeforeActionDataCanExecute", "BeforeInvisibilityActionExecute", "AfterInvisibilityActionExecute",
        "AfterInvisibilityActionUpdate", "AfterInvisibilityHasFinished", "BeforeInvisibilityPerformCleanup",
        "AfterInvisibilityDamageResolved", "AfterInvisibilityPlayerDied",
        "AfterHeroViewOnEnable", "AfterHeroViewBoundToEntity",
        "BeforeInvisibilityActivated", "AfterInvisibilityActivated", "AfterInvisibilityDeactivated",
        "BeforeTimelineStartView", "BeforeTimelineUpdateView",
        "BeforePlayerControllerUpdate", "AfterSneakingExecute", "AfterSneakingOnPlayerControllerUpdate",
        "AfterWallTapPerformed", "BeforeAiCreateBehaviorTree",
        "BeforeFinisherGetAction",
    };
    foreach (string cb in expectedCallbacks)
        Check(stealthMethods.Contains(cb), "Harmony callback exists on StealthMod: " + cb);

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
    for (int i = 1; i <= pr.GetTableRowCount(TableIndex.MethodSpec); ++i)
    {
        var ms = pr.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(i));
        if (ms.Method.Kind != HandleKind.MemberReference) continue;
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

    Check(scannedInterop >= 40, $"IL unstripping-stub scan checked {scannedInterop} Unity/IL2CPP methods");
    Check(unresolvedInterop.Count == 0, "all referenced Unity/IL2CPP methods resolved" +
        (unresolvedInterop.Count > 0 ? ": " + string.Join("; ", unresolvedInterop.Take(5)) : ""));
    Check(foundStubs.Count == 0, "zero 'Method unstripping failed' stubs called" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));
    Check(bannedGenerics.Count == 0, "zero banned generic EntityRefExtensions/Frame calls" +
        (bannedGenerics.Count > 0 ? ": " + string.Join("; ", bannedGenerics) : ""));
}

Console.WriteLine($"StealthHookAudit: {checks - failures}/{checks} passed, {failures} failed");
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
static string ResolveMemberParent(MetadataReader r, Names p, EntityHandle parent, out string scopeAsm, out bool isGenericParent)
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

sealed class Names : ISignatureTypeProvider<string, object>
{
    public string GetPrimitiveType(PrimitiveTypeCode c) => c == PrimitiveTypeCode.Void ? "Void" : "System." + c;
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte _)
    {
        var t = r.GetTypeDefinition(h); string n = r.GetString(t.Name);
        if (t.IsNested)
        {
            var decl = t.GetDeclaringType();
            if (!decl.IsNil) return GetTypeFromDefinition(r, decl, 0) + "+" + n;
        }
        string ns = r.GetString(t.Namespace); return ns.Length > 0 ? ns + "." + n : n;
    }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte _)
    {
        var t = r.GetTypeReference(h); string n = r.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference) return GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + n;
        string ns = r.GetString(t.Namespace); return ns.Length > 0 ? ns + "." + n : n;
    }
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte _) => r.GetTypeSpecification(h).DecodeSignature(this, c);
    public string GetSZArrayType(string e) => e + "[]";
    public string GetArrayType(string e, ArrayShape s) => e + "[,]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetPointerType(string e) => e + "*";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g + "<" + string.Join(",", a) + ">";
    public string GetGenericMethodParameter(object c, int i) => "!!" + i;
    public string GetGenericTypeParameter(object c, int i) => "!" + i;
    public string GetModifiedType(string m, string u, bool req) => u;
    public string GetPinnedType(string e) => e;
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
}
