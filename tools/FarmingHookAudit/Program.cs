using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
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

foreach (var api in requiredApis)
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
}

Console.WriteLine($"FarmingHookAudit summary: {passes} passed, {failures} failed.");
return failures == 0 ? 0 : 1;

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
