using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Farming;

// Pure System.Reflection.Metadata PE audit: never loads inspected game or plugin assemblies.
// args: <vendor/generated dir> <built NRFWFarming.dll>
if (args.Length < 2)
{
    Console.WriteLine("Usage: FarmingHookAudit <vendor/generated dir> <built NRFWFarming.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginPath = args[1];

var provider = new SigNames();
var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
var layouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var explicitLayouts = new HashSet<string>();
var types = new HashSet<string>();
var enumValues = new Dictionary<(string Type, string Name), int>();

var checkedFields = FarmingPolicy.LayoutFields.ToLookup(f => f.Type);
string[] assemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cpp__forsaken",
    "Il2Cppmoon.common",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2CppInterop.Runtime",
    "Il2Cppmscorlib",
    "UnityEngine.CoreModule",
};

foreach (string asm in assemblies)
{
    string dllPath = Path.Combine(generatedDir, asm + ".dll");
    using var stream = File.OpenRead(dllPath);
    using var pe = new PEReader(stream);
    var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        string tn = provider.GetTypeFromDefinition(r, th, 0);
        types.Add(tn);
        var td = r.GetTypeDefinition(th);
        if ((td.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.ExplicitLayout)
            explicitLayouts.Add(tn);

        foreach (var mh in td.GetMethods())
        {
            var m = r.GetMethodDefinition(mh);
            var sg = m.DecodeSignature(provider, null);
            methods.Add((tn, r.GetString(m.Name), sg.ReturnType, sg.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(MethodAttributes.Static)));
        }

        if (tn is "Il2CppQuantum.ToolType" or "Il2CppQuantum.FarmToolActionData+FarmToolType" or "Il2CppQuantum.FarmableTileState" or "Il2CppQuantum.PhysicsColliderType")
        {
            foreach (var fh in td.GetFields())
            {
                var f = r.GetFieldDefinition(fh);
                var dv = f.GetDefaultValue();
                if (!dv.IsNil)
                {
                    var c = r.GetConstant(dv);
                    if (c.TypeCode == ConstantTypeCode.Int32)
                        enumValues[(tn, r.GetString(f.Name))] = r.GetBlobReader(c.Value).ReadInt32();
                }
            }
        }

        if (checkedFields.Contains(tn))
        {
            foreach (var fh in td.GetFields())
            {
                var f = r.GetFieldDefinition(fh);
                string fn = r.GetString(f.Name);
                foreach (var candidate in checkedFields[tn])
                {
                    if (fn == candidate.Field)
                        layouts.Add((tn, fn, f.DecodeSignature(provider, null), f.GetOffset()));
                }
            }
        }
    }
}

int failures = 0;
int passes = 0;
void Check(bool ok, string what)
{
    if (ok) { ++passes; Console.WriteLine("PASS: " + what); }
    else { ++failures; Console.WriteLine("FAIL: " + what); }
}

// 1. Audit all declared Harmony hooks (unique exact signature match).
Check(FarmingPolicy.Hooks.Length == 6, "6 Harmony hooks declared");
foreach (var h in FarmingPolicy.Hooks)
{
    int count = methods.Count(m => m.Type == h.Type && m.Method == h.Method && m.Return == h.Return && m.Args.SequenceEqual(h.Args));
    Check(count == 1, $"hook {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return} unique (found={count})");
}

// 2. Audit all native struct offsets & ExplicitLayout verification.
foreach (var f in FarmingPolicy.LayoutFields)
{
    Check(explicitLayouts.Contains(f.Type), $"struct {f.Type} has ExplicitLayout");
    Check(layouts.Contains((f.Type, f.Field, f.FieldType, f.Offset)),
        $"layout {f.Type}.{f.Field} : {f.FieldType} @ 0x{f.Offset:X}");
}

// 3. Audit critical enum values relied upon by FarmingPolicy.
Check(enumValues.TryGetValue(("Il2CppQuantum.ToolType", "WateringCan"), out int vWc) && vWc == FarmingPolicy.ToolTypeWateringCan, "ToolType.WateringCan == 5");
Check(enumValues.TryGetValue(("Il2CppQuantum.ToolType", "Hoe"), out int vHoe) && vHoe == FarmingPolicy.ToolTypeHoe, "ToolType.Hoe == 6");
Check(enumValues.TryGetValue(("Il2CppQuantum.FarmToolActionData+FarmToolType", "Hoe"), out int vFHoe) && vFHoe == FarmingPolicy.FarmToolTypeHoe, "FarmToolType.Hoe == 0");
Check(enumValues.TryGetValue(("Il2CppQuantum.FarmToolActionData+FarmToolType", "WateringCan"), out int vFWc) && vFWc == FarmingPolicy.FarmToolTypeWateringCan, "FarmToolType.WateringCan == 1");
Check(enumValues.TryGetValue(("Il2CppQuantum.FarmableTileState", "Untilled"), out int vUntilled) && vUntilled == 0, "FarmableTileState.Untilled == 0");
Check(enumValues.TryGetValue(("Il2CppQuantum.FarmableTileState", "Harvestable"), out int vHarv) && vHarv == 5, "FarmableTileState.Harvestable == 5");
Check(enumValues.TryGetValue(("Il2CppQuantum.PhysicsColliderType", "Box"), out int vBox) && vBox == 2, "PhysicsColliderType.Box == 2");

// 4. Audit key native runtime methods invoked by NRFWFarming.
const string Q = "Il2CppQuantum.";
const string FP = "Il2CppPhoton.Deterministic.FP";
const string FP3 = "Il2CppPhoton.Deterministic.FPVector3";
var requiredApis = new (string Type, string Method, string Return, bool Static, string[] Args)[]
{
    ("Il2CppMoon.TheLoop.ViewFrame", "get_SessionHandler", "Il2CppSystem.ValueTuple`2<Il2Cppframeworks.session.SessionHandlerState, Il2Cppframeworks.session.SessionHandlerAPI>", false, Array.Empty<string>()),
    ("Il2Cppframeworks.session.SessionHandlerState", "get_CurrentlyBoundHandle", "Il2Cppframeworks.session.Session", false, Array.Empty<string>()),
    ("Il2Cppframeworks.session.Session", "SessionHasManualDestructionInProgress", "System.Boolean", false, Array.Empty<string>()),
    ("Il2Cppframeworks.session.Session", "get_GameStarted", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppMoon.TheLoop.ViewFrame", "GetQtnVerified", Q + "Frame", false, Array.Empty<string>()),
    (Q + "InstantiationAPI", "Create", Q + "EntityRef", true,
        new[] { Q + "Frame", Q + "EntityRef", Q + "EntityData", FP3, FP, "Il2CppSystem.Nullable`1<System.Int64>", "System.Boolean", Q + "PredictedSpawnId" }),
    (Q + "Frame", "HeapAllocateAndClear", Q + "Ptr", false, new[] { "System.Int32" }),
    (Q + "Allocator.Heap", "Void", "System.Void*", false, new[] { Q + "Ptr" }),
    (Q + "InteractableComponent", "SyncTriggerPosition", "System.Void", false, new[] { Q + "Frame" }),
    (Q + "InteractableComponent", "SetTriggerShapeConfig", "System.Void", false, new[] { Q + "Frame", Q + "PhysicsShapeConfig&" }),
    (Q + "ToolItemData", "GetToolType", Q + "FarmToolActionData+FarmToolType", false, new[] { Q + "Frame" }),
    (Q + "WateringCanToolItemData", "CanBeUsed", "System.Boolean", false, new[] { Q + "Frame", Q + "EntityRef", Q + "EntityRef", Q + "ActionData" }),
    (Q + "WateringCanToolItemData", "Refill", "System.Void", false, new[] { Q + "Frame", Q + "EntityRef" }),
    (Q + "InfiniteDungeonAPI", "IsPlayerInsideCrucibleArea", "System.Boolean", true, new[] { Q + "Frame", Q + "RuntimeCharacterReference" }),
    (Q + "HeroComponent", "IsInCombat", "System.Boolean", false, Array.Empty<string>()),
    (Q + "ItemsAPI", "Create", Q + "EntityRef", true, new[] { Q + "Frame", Q + "HeroItemData", "System.Int32", Q + "ItemRarity", Q + "NewInventoryItemSource" }),
    (Q + "InventoryAPI", "DirectlyAddItemToInventoryOrDropAsBag", "System.Boolean", true, new[] { Q + "Frame", Q + "EntityRef", Q + "EntityRef", Q + "NewInventoryItemSource", "System.Boolean" }),
    (Q + "InventoryAPI", "TransferCount", "Il2CppSystem.ValueTuple`2<" + Q + "EntityRef, System.Int32>", true, new[] { Q + "Frame", Q + "EntityRef", Q + "EntityRef", "System.Int32", Q + "NewInventoryItemSource", "System.Boolean", "System.Boolean", "System.Boolean" }),
    ("Il2Cpp.FarmableCropView", "SetState", "System.Void", false, new[] { Q + "FarmableTileState", Q + "FarmableTileState" }),
    ("Il2Cpp.FarmableCropView", "Harvest", "System.Void", false, Array.Empty<string>()),
};

string FullyQualified(string t) => t.StartsWith("Il2Cpp", StringComparison.Ordinal) || (t.StartsWith("System.", StringComparison.Ordinal) || t.StartsWith('!')) ? t : Q + t;
foreach (var api in requiredApis.Concat(FarmingPolicy.RuntimeCalls.Select(c =>
    (Type: FullyQualified(c.Type), Method: c.Name, Return: FullyQualified(c.Result), c.Static, Args: c.Args.Select(FullyQualified).ToArray()))))
{
    int count = methods.Count(m => m.Type == api.Type && m.Method == api.Method && m.Return == api.Return &&
                                   m.Static == api.Static && m.Args.SequenceEqual(api.Args));
    Check(count == 1, $"api {api.Type}.{api.Method}({string.Join(", ", api.Args)}) -> {api.Return} exists");
}

// 5. Audit built NRFWFarming.dll metadata (without loading it).
Check(File.Exists(pluginPath), "built plugin DLL exists: " + Path.GetFileName(pluginPath));
if (File.Exists(pluginPath))
{
    using var ps = File.OpenRead(pluginPath);
    using var ppe = new PEReader(ps);
    var pr = ppe.GetMetadataReader();
    string asmName = pr.GetString(pr.GetAssemblyDefinition().Name);
    Check(asmName == "NRFWFarming", "plugin AssemblyName == NRFWFarming");

    var refs = pr.AssemblyReferences.Select(h => pr.GetString(pr.GetAssemblyReference(h).Name)).ToHashSet(StringComparer.OrdinalIgnoreCase);
    Check(!refs.Contains("CrucibleUnlock") && !refs.Contains("NRFWNecromancy"), "plugin has no cross-mod DLL dependency");

    var pluginMethods = new List<(string Name, string Return, string[] Args, bool Static)>();
    foreach (var th in pr.TypeDefinitions)
    {
        string tn = provider.GetTypeFromDefinition(pr, th, 0);
        if (tn != "Farming.FarmingMod") continue;
        foreach (var mh in pr.GetTypeDefinition(th).GetMethods())
        {
            var m = pr.GetMethodDefinition(mh);
            var sg = m.DecodeSignature(provider, null);
            pluginMethods.Add((pr.GetString(m.Name), sg.ReturnType, sg.ParameterTypes.ToArray(),
                m.Attributes.HasFlag(MethodAttributes.Static)));
        }
    }
    var expectedHandlers = new (string Name, string Return, string[] Args)[]
    {
        ("AfterCreateSystems", "System.Void", new[] { "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>&" }),
        ("AfterContentInit", "System.Void", new[] { Q + "Frame" }),
        ("AfterEndOfFrame", "System.Void", new[] { Q + "Frame" }),
        ("BeforeFarmableGroundUpdate", "System.Void", new[] { Q + "Frame", FP, Q + "EntityRef" }),
        ("AfterItemGetName", "System.Void", new[] { "Il2Cpp.HeroItemDataAsset", "System.String&" }),
        ("AfterItemGetDescription", "System.Void", new[] { "Il2Cpp.HeroItemDataAsset", "System.String&" }),
    };
    foreach (var eh in expectedHandlers)
    {
        bool ok = pluginMethods.Any(m => m.Static && m.Name == eh.Name && m.Return == eh.Return && m.Args.SequenceEqual(eh.Args));
        Check(ok, $"plugin Harmony handler {eh.Name}({string.Join(", ", eh.Args)}) -> {eh.Return} exact static signature");
    }

    // 6. Full IL unstripping-stub scan + zero generic EntityRefExtensions.Has/Get check.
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
            string tn = provider.GetTypeFromDefinition(dr, th, 0);
            var td = dr.GetTypeDefinition(th);
            var bt = td.BaseType;
            if (!bt.IsNil)
            {
                string bn = bt.Kind == HandleKind.TypeDefinition
                    ? provider.GetTypeFromDefinition(dr, (TypeDefinitionHandle)bt, 0)
                    : bt.Kind == HandleKind.TypeReference
                        ? provider.GetTypeFromReference(dr, (TypeReferenceHandle)bt, 0)
                        : null;
                if (bn != null) interopBases[tn] = StripGenericArgs(bn);
            }
            foreach (var mh in td.GetMethods())
            {
                var md = dr.GetMethodDefinition(mh);
                var sg = md.DecodeSignature(provider, null);
                interopStubs[(tn, dr.GetString(md.Name), sg.ReturnType, string.Join(",", sg.ParameterTypes))] =
                    HasUnstrippingFailedStub(dpe, dr, md);
            }
        }
    }

    Check(interopStubs.TryGetValue(("UnityEngine.Transform", "SetParent", "System.Void", "UnityEngine.Transform,System.Boolean"), out bool knownStub) && knownStub,
        "IL unstripping-stub self-check detects UnityEngine.Transform.SetParent(Transform, bool)");

    int scannedInterop = 0;
    var foundStubs = new List<string>();
    var unresolvedInterop = new List<string>();
    foreach (var mrh in pr.MemberReferences)
    {
        var mr = pr.GetMemberReference(mrh);
        if (mr.GetKind() != MemberReferenceKind.Method) continue;
        string targetType = ResolveMemberParent(pr, provider, mr.Parent, out string scopeAsm, out bool isGenericParent);
        if (targetType == null || scopeAsm == null) continue;
        if (!scopeAsm.StartsWith("UnityEngine", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Unity.", StringComparison.Ordinal) &&
            !scopeAsm.StartsWith("Il2Cpp", StringComparison.Ordinal))
            continue;
        string mName = pr.GetString(mr.Name);
        var sg = mr.DecodeMethodSignature(provider, null);
        string argSig = string.Join(",", sg.ParameterTypes);
        bool? stubState = LookupStub(interopStubs, interopBases, targetType, mName, sg.ReturnType, argSig, isGenericParent);
        if (stubState is null) unresolvedInterop.Add($"{scopeAsm}!{targetType}.{mName}({argSig})->{sg.ReturnType}");
        else
        {
            scannedInterop++;
            if (stubState.Value) foundStubs.Add($"{scopeAsm}!{targetType}.{mName}({argSig})");
        }
    }

    var genericEntityCalls = new List<string>();
    for (int i = 1; i <= pr.GetTableRowCount(TableIndex.MethodSpec); ++i)
    {
        var ms = pr.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(i));
        if (ms.Method.Kind != HandleKind.MemberReference) continue;
        var mr = pr.GetMemberReference((MemberReferenceHandle)ms.Method);
        string callee = pr.GetString(mr.Name);
        string parent = ResolveMemberParent(pr, provider, mr.Parent, out _, out _) ?? "";
        if ((parent == Q + "EntityRefExtensions" || parent == Q + "Frame" || parent == "Il2CppQuantum.Core.FrameBase") &&
            callee is "Has" or "Get" or "TryGet" or "TryGetPointer")
        {
            var typeArgs = ms.DecodeSignature(provider, null);
            genericEntityCalls.Add($"{parent}.{callee}<{string.Join(",", typeArgs)}>");
        }
    }

    Check(scannedInterop >= 50, $"IL unstripping-stub scan checked {scannedInterop} referenced Unity/IL2CPP methods");
    Check(unresolvedInterop.Count == 0, "all referenced Unity/IL2CPP methods resolved" +
        (unresolvedInterop.Count > 0 ? ": " + string.Join("; ", unresolvedInterop.Take(5)) : ""));
    Check(foundStubs.Count == 0, "compiled plugin calls zero 'Method unstripping failed' stubs" +
        (foundStubs.Count > 0 ? ": " + string.Join("; ", foundStubs) : ""));
    Check(genericEntityCalls.Count == 0, "compiled plugin has zero generic Frame/EntityRefExtensions Has/Get/TryGet calls" +
        (genericEntityCalls.Count > 0 ? ": " + string.Join("; ", genericEntityCalls) : ""));
}

Console.WriteLine($"FarmingHookAudit summary: {passes} passed, {failures} failed.");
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
static string ResolveMemberParent(MetadataReader r, SigNames p, EntityHandle parent, out string scopeAsm, out bool isGenericParent)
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

sealed class SigNames : ISignatureTypeProvider<string, object>
{
    public string GetPrimitiveType(PrimitiveTypeCode c) => c switch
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
        PrimitiveTypeCode.UIntPtr => "System.UIntPtr",
        PrimitiveTypeCode.Object => "System.Object",
        PrimitiveTypeCode.Char => "System.Char",
        _ => c.ToString(),
    };

    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte raw)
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

    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte raw)
    {
        var t = r.GetTypeReference(h);
        string n = r.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference)
            return GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + n;
        string ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? n : ns + "." + n;
    }

    public string GetTypeFromSpecification(MetadataReader r, object g, TypeSpecificationHandle h, byte raw) =>
        r.GetTypeSpecification(h).DecodeSignature(this, g);

    public string GetSZArrayType(string e) => e + "[]";
    public string GetArrayType(string e, ArrayShape s) => e + "[]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetPointerType(string e) => e + "*";
    public string GetPinnedType(string e) => e;
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g + "<" + string.Join(", ", a) + ">";
    public string GetGenericMethodParameter(object g, int i) => "!!" + i;
    public string GetGenericTypeParameter(object g, int i) => "!" + i;
    public string GetFunctionPointerType(MethodSignature<string> s) => "fn*";
    public string GetModifiedType(string m, string u, bool req) => u;
}
