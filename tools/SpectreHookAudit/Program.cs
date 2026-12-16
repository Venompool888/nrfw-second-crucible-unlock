using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Spectre;

// Pure System.Reflection.Metadata PE audit: never loads an inspected game or plugin assembly.
// args: <vendor/generated dir> <built NRFWSpectre.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: SpectreHookAudit <vendor/generated dir> <built NRFWSpectre.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginPath = args[1];

var p = new Names();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var layouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var bases = new Dictionary<string, string>();
var heroComponentFlags = new Dictionary<string, int>();
var damageResponseTypes = new Dictionary<string, int>();

const string Q = "Il2CppQuantum.";
const string Arrays = "Il2CppInterop.Runtime.InteropTypes.Arrays.";
const string Collections = "Il2CppSystem.Collections.Generic.";
const string Frame = Q + "Frame";
const string FrameBase = Q + "Core.FrameBase";
const string FP = "Il2CppPhoton.Deterministic.FP";
const string Guid = Q + "AssetGuid";
const string Entity = Q + "EntityRef";

var checkedFields = new[]
{
    (Type: Guid, Field: "Value", FieldType: "System.Int64", Offset: 0x00),
    (Type: FP, Field: "RawValue", FieldType: "System.Int64", Offset: 0x00),
    (Type: Entity, Field: "Raw", FieldType: "System.UInt64", Offset: 0x00),
    (Type: Q + "AssetRefHeroItemData", Field: "Id", FieldType: Guid, Offset: 0x00),
    (Type: Q + "AssetRefActionData", Field: "Id", FieldType: Guid, Offset: 0x00),
    (Type: Q + "RuneDataRef", Field: "m_index", FieldType: "System.Int32", Offset: 0x00),
    (Type: Q + "RuntimeActivityId", Field: "InternalId", FieldType: "System.Int64", Offset: 0x00),
    (Type: Q + "FocusComponent", Field: "m_amount", FieldType: FP, Offset: 0x08),
    (Type: Q + "FocusComponent", Field: "m_infiniteEnabled", FieldType: Q + "QBoolean", Offset: 0x00),
    (Type: Q + "HeroComponent", Field: "Flags", FieldType: Q + "HeroComponentFlags", Offset: 0x00),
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

        if (tn == Q + "HeroComponentFlags" || tn == Q + "DamagePayloadResponseType")
        {
            var targetDict = tn == Q + "HeroComponentFlags" ? heroComponentFlags : damageResponseTypes;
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

// 1. Audit all 16 Harmony hook target signatures declared in SpectrePolicy.Hooks
Check(SpectrePolicy.Hooks.Length == 16, "16 Harmony hooks registered in SpectrePolicy.Hooks");
foreach (var h in SpectrePolicy.Hooks)
{
    int n = methods.Count(m => m.Type == h.Type && m.Method == h.Method && m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(n == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique");
}

// 2. Audit native struct field layouts & offsets
foreach (var group in checkedFields)
    foreach (var f in group)
        Check(layouts.Contains(f), $"layout {f.Type}.{f.Field} : {f.FieldType} @0x{f.Offset:X}");

// 3. Audit enum constants against SpectrePolicy
Check(heroComponentFlags.TryGetValue("ExecutingWeaponSpecial", out int fSpec) && fSpec == SpectrePolicy.HeroFlagExecutingWeaponSpecial,
    $"HeroComponentFlags.ExecutingWeaponSpecial == 0x{SpectrePolicy.HeroFlagExecutingWeaponSpecial:X}");
Check(heroComponentFlags.TryGetValue("ExecutingWeaponAttack", out int fAtk) && fAtk == SpectrePolicy.HeroFlagExecutingWeaponAttack,
    $"HeroComponentFlags.ExecutingWeaponAttack == 0x{SpectrePolicy.HeroFlagExecutingWeaponAttack:X}");
Check(heroComponentFlags.TryGetValue("ExecutingWeaponChargeAttack", out int fChg) && fChg == SpectrePolicy.HeroFlagExecutingWeaponChargeAttack,
    $"HeroComponentFlags.ExecutingWeaponChargeAttack == 0x{SpectrePolicy.HeroFlagExecutingWeaponChargeAttack:X}");
Check(heroComponentFlags.TryGetValue("ExecutingRunAttack", out int fRun) && fRun == SpectrePolicy.HeroFlagExecutingRunAttack,
    $"HeroComponentFlags.ExecutingRunAttack == 0x{SpectrePolicy.HeroFlagExecutingRunAttack:X}");
Check(damageResponseTypes.TryGetValue("Taken", out int dmgTaken) && dmgTaken == SpectrePolicy.DamageResponseTaken,
    $"DamagePayloadResponseType.Taken == {SpectrePolicy.DamageResponseTaken}");

// 4. Audit runtime call contracts
CheckCall(Q + "InvisibilitySystem", ".ctor", "Void", false);
CheckCall(Q + "SystemBase", "IsEnabledInHierarchy", "System.Boolean", false, Frame);
CheckCall(Q + "SystemBase", "Enable", "Void", false, Frame);
CheckCall(Q + "SystemBase", "get__children", Arrays + "Il2CppReferenceArray`1<" + Q + "SystemBase>", false);
CheckCall(Frame, "get_DeltaTime", FP, false);
CheckCall(Q + "ComponentTypeId", "GetComponentIndex", "System.Int32", true, "System.String");
CheckCall(FrameBase, "Has", "System.Boolean", false, Entity, "System.Int32");
CheckCall(FrameBase, "GetPointer", "Void*", false, Entity, "System.Int32");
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
CheckCall(Q + "InventoryAPI", "TransferCount", "Il2CppSystem.ValueTuple`2<" + Entity + ",System.Int32>", true,
    Frame, Entity, Entity, "System.Int32", Q + "NewInventoryItemSource", "System.Boolean", "System.Boolean", "System.Boolean");
CheckCall(Q + "InventoryAPI", "GetItemMatchingCount", "System.Int32", true, Frame, Entity, Q + "AssetRefHeroItemData", "System.Boolean");
CheckCall(Q + "InventoryAPI", "GetInventoryEntity", Entity, true, Frame, Entity);

CheckCall(Frame, "get_Game", Q + "MoonQuantumGame", false);
CheckCall(Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", false);
CheckCall(Frame, "get_IsAuthoritativeVerified", "System.Boolean", false);
CheckCall("Il2CppPhoton.Deterministic.DeterministicFrame", "get_IsVerified", "System.Boolean", false);

// 5. Audit built NRFWSpectre.dll PE metadata (no assembly load)
Check(File.Exists(pluginPath), "built plugin exists: " + Path.GetFileName(pluginPath));
if (File.Exists(pluginPath))
{
    using var ps = File.OpenRead(pluginPath);
    using var ppe = new PEReader(ps);
    var pr = ppe.GetMetadataReader();
    string asmName = pr.GetString(pr.GetAssemblyDefinition().Name);
    Check(asmName == "NRFWSpectre" || asmName == "CrucibleUnlock",
        "AssemblyName == NRFWSpectre or CrucibleUnlock (actual: " + asmName + ")");

    var refs = pr.AssemblyReferences.Select(h => pr.GetString(pr.GetAssemblyReference(h).Name)).ToHashSet();
    Check(!refs.Contains("CrucibleUnlock") && !refs.Contains("NRFWNecromancy") &&
          (asmName == "CrucibleUnlock" || !refs.Contains("UnityEngine.IMGUIModule")),
        "NRFWSpectre has no dependency on CrucibleUnlock, NRFWNecromancy, or (when standalone) UnityEngine.IMGUIModule");
    Check(refs.Contains("0Harmony") && refs.Contains("MelonLoader"),
        "NRFWSpectre references 0Harmony and MelonLoader");

    bool hasSpectreMod = false;
    var spectreMethods = new HashSet<string>();
    foreach (var th in pr.TypeDefinitions)
    {
        string tn = p.GetTypeFromDefinition(pr, th, 0);
        if (tn == "Spectre.SpectreMod")
        {
            hasSpectreMod = true;
            foreach (var mh in pr.GetTypeDefinition(th).GetMethods())
                spectreMethods.Add(pr.GetString(pr.GetMethodDefinition(mh).Name));
        }
    }
    Check(hasSpectreMod, "Spectre.SpectreMod type present in NRFWSpectre.dll");
    string[] expectedCallbacks =
    {
        "AfterCreateSystems", "AfterInitializeContent", "AfterEndOfFrame",
        "BeforeActionDataCanExecute", "BeforeInvisibilityActionExecute", "AfterInvisibilityActionExecute",
        "AfterInvisibilityActionUpdate", "AfterInvisibilityHasFinished", "BeforeInvisibilityPerformCleanup",
        "AfterInvisibilityDamageResolved", "AfterInvisibilityPlayerDied",
        "AfterHeroViewOnEnable", "AfterHeroViewBoundToEntity",
        "BeforeInvisibilityActivated", "AfterInvisibilityActivated", "AfterInvisibilityDeactivated",
        "BeforeTimelineStartView", "BeforeTimelineUpdateView",
    };
    foreach (string cb in expectedCallbacks)
        Check(spectreMethods.Contains(cb), "Harmony callback exists on SpectreMod: " + cb);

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
    var spectreImguiRefs = new List<string>();
    var opcodes = typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(System.Reflection.Emit.OpCode))
        .Select(f => (System.Reflection.Emit.OpCode)f.GetValue(null)!)
        .ToDictionary(c => unchecked((ushort)c.Value));
    foreach (var th in pr.TypeDefinitions)
    {
        string tn = p.GetTypeFromDefinition(pr, th, 0);
        if (tn != "Spectre" && !tn.StartsWith("Spectre.", StringComparison.Ordinal)) continue;
        foreach (var mh in pr.GetTypeDefinition(th).GetMethods())
        {
            var md = pr.GetMethodDefinition(mh);
            if (md.RelativeVirtualAddress == 0) continue;
            var il = ppe.GetMethodBody(md.RelativeVirtualAddress).GetILBytes();
            for (int offset = 0; offset < il.Length;)
            {
                ushort code = il[offset++];
                if (code == 0xFE) code = (ushort)(0xFE00 | il[offset++]);
                var op = opcodes[code];
                int size = op.OperandType switch
                {
                    System.Reflection.Emit.OperandType.InlineNone => 0,
                    System.Reflection.Emit.OperandType.ShortInlineBrTarget or System.Reflection.Emit.OperandType.ShortInlineI or System.Reflection.Emit.OperandType.ShortInlineVar => 1,
                    System.Reflection.Emit.OperandType.InlineVar => 2,
                    System.Reflection.Emit.OperandType.InlineI8 or System.Reflection.Emit.OperandType.InlineR => 8,
                    System.Reflection.Emit.OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, offset),
                    _ => 4
                };
                if (op.OperandType is System.Reflection.Emit.OperandType.InlineMethod or System.Reflection.Emit.OperandType.InlineField or System.Reflection.Emit.OperandType.InlineType or System.Reflection.Emit.OperandType.InlineTok)
                {
                    var token = MetadataTokens.EntityHandle(BitConverter.ToInt32(il, offset));
                    if (token.Kind == HandleKind.MethodSpecification)
                    {
                        var ms = pr.GetMethodSpecification((MethodSpecificationHandle)token);
                        if (ms.Method.Kind == HandleKind.MemberReference)
                        {
                            var mr = pr.GetMemberReference((MemberReferenceHandle)ms.Method);
                            string callee = pr.GetString(mr.Name);
                            string parent = ResolveMemberParent(pr, p, mr.Parent, out _, out _) ?? "";
                            if ((parent == Q + "EntityRefExtensions" && callee is "Has" or "Get" or "GetData") ||
                                ((parent == Q + "Frame" || parent == FrameBase) &&
                                 callee is "Has" or "Get" or "TryGet" or "TryGetPointer" or "GetComponentIterator" or "FindAsset"))
                            {
                                var typeArgs = ms.DecodeSignature(p, null);
                                bannedGenerics.Add($"{parent}.{callee}<{string.Join(",", typeArgs)}>");
                            }
                        }
                    }
                    else if (token.Kind == HandleKind.MemberReference)
                    {
                        var mr = pr.GetMemberReference((MemberReferenceHandle)token);
                        string parent = ResolveMemberParent(pr, p, mr.Parent, out string scopeAsm, out _) ?? "";
                        if (scopeAsm == "UnityEngine.IMGUIModule")
                            spectreImguiRefs.Add($"{tn}: {parent}.{pr.GetString(mr.Name)}");
                    }
                    else if (token.Kind == HandleKind.TypeReference)
                    {
                        var tr = pr.GetTypeReference((TypeReferenceHandle)token);
                        if (ResolveAssemblyScope(pr, tr.ResolutionScope) == "UnityEngine.IMGUIModule")
                            spectreImguiRefs.Add($"{tn}: {p.GetTypeFromReference(pr, (TypeReferenceHandle)token, 0)}");
                    }
                }
                offset += size;
            }
        }
    }

    Check(spectreImguiRefs.Count == 0, "Spectre types have zero references to UnityEngine.IMGUIModule" +
        (spectreImguiRefs.Count > 0 ? ": " + string.Join("; ", spectreImguiRefs.Take(5)) : ""));

    Check(scannedInterop >= 30, $"IL unstripping-stub scan checked {scannedInterop} Unity/IL2CPP methods");
    Check(unresolvedInterop.Count == 0, "all referenced Unity/IL2CPP methods resolved" +
        (unresolvedInterop.Count > 0 ? ": " + string.Join("; ", unresolvedInterop.Take(5)) : ""));
    Check(foundStubs.Count == 0, "zero 'Method unstripping failed' stubs called" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));
    Check(bannedGenerics.Count == 0, "zero banned generic EntityRefExtensions/Frame calls" +
        (bannedGenerics.Count > 0 ? ": " + string.Join("; ", bannedGenerics) : ""));
}

Console.WriteLine($"SpectreHookAudit: {checks - failures}/{checks} passed, {failures} failed");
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
