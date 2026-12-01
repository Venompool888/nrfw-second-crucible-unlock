using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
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
    (Type: Q + "PlayerControllerPluginInstanceData", Field: "DebugFlags", FieldType: Q + "PluginInstanceDebugFlags", Offset: 0x0C),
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
}.ToLookup(f => f.Type);

string[] assemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cpp__forsaken",
    "Il2Cpp__timeline",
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

        if (tn == Q + "WeaponClass" || tn == Q + "PluginInstanceDebugFlags" || tn == Q + "FinisherType")
        {
            var targetDict = tn == Q + "WeaponClass" ? weaponClasses
                : tn == Q + "PluginInstanceDebugFlags" ? debugFlags
                : finisherTypes;
            foreach (var fh in td.GetFields())
            {
                var field = r.GetFieldDefinition(fh);
                var dv = field.GetDefaultValue();
                if (!dv.IsNil)
                {
                    var constant = r.GetConstant(dv);
                    if (constant.TypeCode == ConstantTypeCode.Int32)
                        targetDict[r.GetString(field.Name)] = r.GetBlobReader(constant.Value).ReadInt32();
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
Check(StealthPolicy.Hooks.Length == 15, "15 Harmony hooks registered in StealthPolicy.Hooks");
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

const string InvisEffect = "Il2CppMoon.Forsaken.InvisibilityVisualEffect";
const string TimelineView = "Il2CppMoon.Forsaken.TimelineActionView";
CheckCall(InvisEffect, "get_m_entityView", "Il2CppMoon.Forsaken.EntityView", false);
CheckCall(InvisEffect, "set_m_entityView", "Void", false, "Il2CppMoon.Forsaken.EntityView");
CheckCall(InvisEffect, "get_m_renderers", Collections + "List`1<UnityEngine.Renderer>", false);
CheckCall(InvisEffect, "RefreshRenderers", "Void", false);
CheckCall(TimelineView, "get_Timeline", "Il2CppMoon.Timeline.MoonTimeline", false);
CheckCall(TimelineView, "get_EffectiveTimeline", "Il2CppMoon.Timeline.MoonTimeline", false);
CheckCall(TimelineView, "get_m_runningTimeline", "Il2CppMoon.Timeline.MoonTimeline", false);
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
        "AfterInvisibilityActionExecute", "AfterInvisibilityDamageResolved", "AfterInvisibilityPlayerDied",
        "AfterHeroViewOnEnable", "AfterHeroViewBoundToEntity", "BeforeInvisibilityActivated",
        "BeforeTimelineStartView", "BeforeTimelineUpdateView",
        "BeforePlayerControllerUpdate", "AfterWallTapPerformed", "BeforeAiCreateBehaviorTree",
        "BeforeFinisherGetAction",
    };
    foreach (string cb in expectedCallbacks)
        Check(stealthMethods.Contains(cb), "Harmony callback exists on StealthMod: " + cb);
}

Console.WriteLine($"StealthHookAudit: {checks - failures}/{checks} passed, {failures} failed");
return failures == 0 ? 0 : 1;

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
