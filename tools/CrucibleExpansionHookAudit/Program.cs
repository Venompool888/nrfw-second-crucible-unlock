using System.Collections.Immutable;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

// Offline PE metadata audit for T-050 Crucible expansion hooks, Keepers coordinator
// native members, ArenaF1/BoonData setters, and zero throwing interop stubs.
// Never loads or executes game assemblies.
if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: CrucibleExpansionHookAudit <vendor/generated dir> <CrucibleUnlock.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginPath = args[1];
var provider = new Names();
const string Q = "Il2CppQuantum.";

var hooks = new[]
{
    new Spec("Il2Cppmoon.quantum.forsaken", Q + "InfiniteDungeonDirector", "SelectNextPlaylist", Q + "InfiniteDungeonPlaylist", new[] { Q + "Frame" }, "FloorShufflerHeal", "AfterSelectNextPlaylist", false),
    new Spec("Il2Cppmoon.quantum.forsaken", Q + "InitializeContentSystem", "OnInit", "Void", new[] { Q + "Frame" }, "CrucibleExpansionRuntime", "AfterInit", false),
    new Spec("Il2Cppmoon.quantum.forsaken", Q + "InitializeContentSystem", "OnInit", "Void", new[] { Q + "Frame" }, "TrialSession", "Begin", true),
    new Spec("Il2Cppmoon.quantum.forsaken", Q + "EndOfFrameSystem", "Update", "Void", new[] { Q + "Frame" }, "CrucibleExpansionRuntime", "DeferredInit", false),
    new Spec("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.PlayerEquipmentHUD", "UpdateState", "Void", new[] { Q + "Frame", Q + "EntityRef" }, "BowgunInputRepair", "AfterHudState", false),
    new Spec("Il2Cppmoon.quantum.forsaken", Q + "QuestAPI", "IsQuestStepComplete", "System.Boolean", new[] { Q + "Frame", Q + "AssetRefGameQuestStepData" }, "FifthTrialEntry", "QuestPrefix", true),
    new Spec("Il2Cppmoon.quantum.forsaken", Q + "QuantumConditionQuestStepState", "ConditionPassedInternal", "System.Boolean", new[] { Q + "Frame", Q + "EntityRef" }, "FifthTrialEntry", "ConditionPrefix", true),
    new Spec("Il2Cppmoon.quantum.forsaken", Q + "InfiniteDungeonDirector", "SelectNextPlaylist", Q + "InfiniteDungeonPlaylist", new[] { Q + "Frame" }, "FifthTrialEntry", "AfterSelectNextPlaylist", false),
    new Spec("Il2Cppmoon.quantum.forsaken", Q + "InfiniteDungeonHordePlaylistRuleDirector", "OnCerimCryptFloorStarted", "Void", new[] { Q + "Frame", "System.Int32" }, "FifthTrialEntry", "AfterHordeFloorStarted", false),
    new Spec("Il2Cppmoon.quantum.forsaken", Q + "InfiniteDungeonHordePlaylistRuleDirector", "OnWaveSpawnCleared", "Void", new[] { Q + "Frame", Q + "EntityRef", "System.Int32", Q + "QBoolean" }, "FifthTrialEntry", "AfterHordeWaveCleared", false),
    new Spec("Il2Cppmoon.quantum.forsaken", Q + "InfiniteDungeonHordePlaylistRuleDirector", "OnWaveSpawnCleared", "Void", new[] { Q + "Frame", Q + "EntityRef", "System.Int32", Q + "QBoolean" }, "FifthTrialEntry", "BeforeHordeWaveCleared", true),
    new Spec("Il2Cppmoon.quantum.forsaken", Q + "BossBattleDirectorStrategyData", "IsBossAlreadyDefeated", "System.Boolean", new[] { Q + "Frame" }, "FifthTrialEntry", "AfterIsBossAlreadyDefeated", false),
    new Spec("Il2Cppmoon.quantum.forsaken", Q + "BossBattleDirector", "ActivateWaveBasedBoss", "Void", new[] { Q + "Frame", Q + "BossBattleDirectorStrategyData" }, "FifthTrialEntry", "AfterActivateWaveBasedBoss", false),
};

using var pluginFile = File.OpenRead(pluginPath);
using var pluginPe = new PEReader(pluginFile);
var plugin = pluginPe.GetMetadataReader();

// 1. Throwing interop stub scan across all referenced generated assemblies.
var stubs = new HashSet<string>();
var required = new Dictionary<string, int>();
void RequireCall(string type, string method, string result, params string[] args) =>
    required.Add(Q + type + "::" + method + "(" + string.Join(",", args) + ")->" + result, 0);
RequireCall("InfiniteDungeonAPI", "GetFloorShuffler", Q + "FloorTypeShuffler*", Q + "Frame");
RequireCall("InfiniteDungeonAPI", "GetState", Q + "InfiniteDungeonStateComponent*", Q + "Frame");
RequireCall("Core.FrameBase", "ResolveList", Q + "Collections.QListInternal*", Q + "Ptr");
RequireCall("InfiniteDungeonPlaylist", "get_Entries", "Il2CppSystem.Collections.Generic.List`1<" + Q + "InfiniteDungeonPlaylistEntry>");
RequireCall("InfiniteDungeonPlaylist", "get_RespiteRoomRange", Q + "MIntVector2");
RequireCall("InfiniteDungeonPlaylistEntry", "get_SpecificFloor", Q + "AssetRefInfiniteDungeonFloorData");
RequireCall("InfiniteDungeonPlaylistEntry", "get_RandomizedFromType", "System.Boolean");
RequireCall("InfiniteDungeonPlaylistEntry", "get_FloorType", Q + "InfiniteDungeonFloorType");
RequireCall("InfiniteDungeonFloorData", "get_FloorType", Q + "InfiniteDungeonFloorType");
RequireCall("DynamicAssetDB", "FindAsset", Q + "AssetObject", Q + "AssetGuid");
RequireCall("IResourceManager", "GetAsset", Q + "AssetObject", Q + "AssetGuid");
var referenced = new HashSet<string>();
var callTypes = required.Keys.Select(k => k.Split("::")[0]).ToHashSet();
// For boxed interop proxies only the native field handle is emitted. VerifyLayout checks
// those offsets against native metadata at installation; blittable fields also have PE offsets.
var checkedFields = new (string Type, string Field, int Offset)[] {
    ("FloorTypeShuffler", "FloorTypeShuffles", 0), ("FloorTypeShufflerEntry", "FloorType", 0),
    ("FloorTypeShufflerEntry", "ShuffledList", 4), ("ShuffledFloorTypeList", "FloorType", 0),
    ("ShuffledFloorTypeList", "ReadIndex", 4), ("ShuffledFloorTypeList", "ShuffledFloors", 8),
    ("Collections.QListInternal", "_count", 0), ("Collections.QListInternal", "_items", 4),
    ("Collections.QBuffer", "Length", 0), ("Collections.QBuffer", "Stride", 4), ("Collections.QBuffer", "Ptr", 8), ("Ptr", "Offset", 0)
};
var fieldTypes = checkedFields.ToLookup(f => Q + f.Type);
int fieldCount = 0;
int inspectedDependencies = 0;
foreach (var reference in plugin.AssemblyReferences)
{
    var dependencyPath = Path.Combine(generatedDir, plugin.GetString(plugin.GetAssemblyReference(reference).Name) + ".dll");
    if (!File.Exists(dependencyPath)) continue;
    using var depFile = File.OpenRead(dependencyPath);
    using var depPe = new PEReader(depFile);
    var dep = depPe.GetMetadataReader();
    ++inspectedDependencies;
    foreach (var th in dep.TypeDefinitions)
    {
        // All shuffler contracts are top-level types. Do not resolve declaring types for
        // unrelated generated nested proxies (some carry no NestedClass row).
        var td = dep.GetTypeDefinition(th);
        var typeName = td.IsNested ? "" : provider.GetTypeFromDefinition(dep, th, 0);
        foreach (var expected in fieldTypes[typeName])
        {
            var fields = dep.GetTypeDefinition(th).GetFields().Select(dep.GetFieldDefinition).ToArray();
            if (!fields.Any(f => dep.GetString(f.Name) == "NativeFieldInfoPtr_" + expected.Field) ||
                fields.Any(f => dep.GetString(f.Name) == expected.Field && f.GetOffset() != expected.Offset))
                throw new Exception("Shuffler layout mismatch: " + typeName + "." + expected.Field);
            ++fieldCount;
        }
        foreach (var mh in dep.GetTypeDefinition(th).GetMethods())
        {
            var m = dep.GetMethodDefinition(mh);
            if (callTypes.Contains(typeName))
            {
                var s = m.DecodeSignature(provider, (object)null);
                string key = typeName + "::" + dep.GetString(m.Name) + "(" + string.Join(",", s.ParameterTypes) + ")->" + s.ReturnType;
                if (required.ContainsKey(key)) ++required[key];
            }
            if (m.RelativeVirtualAddress == 0) continue;
            var il = depPe.GetMethodBody(m.RelativeVirtualAddress).GetILBytes();
            if (il.Length < 5 || il[0] != 0x72 || (BitConverter.ToInt32(il, 1) & unchecked((int)0xff000000)) != 0x70000000) continue;
            var msg = dep.GetUserString(MetadataTokens.UserStringHandle(BitConverter.ToInt32(il, 1) & 0xffffff));
            if (!msg.Contains("unstripping failed", StringComparison.Ordinal)) continue;
            var sig = m.DecodeSignature(provider, (object)null);
            stubs.Add(provider.GetTypeFromDefinition(dep, th, 0) + "::" + dep.GetString(m.Name) + "(" + string.Join(",", sig.ParameterTypes) + ")");
        }
    }
}

int stubFailures = 0;
foreach (var mh in plugin.MemberReferences)
{
    var m = plugin.GetMemberReference(mh);
    if (m.GetKind() != MemberReferenceKind.Method || m.Parent.Kind != HandleKind.TypeReference) continue;
    var sig = m.DecodeMethodSignature(provider, (object)null);
    var key = provider.GetTypeFromReference(plugin, (TypeReferenceHandle)m.Parent, 0) + "::" + plugin.GetString(m.Name) + "(" + string.Join(",", sig.ParameterTypes) + ")";
    referenced.Add(key + "->" + sig.ReturnType);
    if (stubs.Contains(key))
    {
        ++stubFailures;
        Console.WriteLine("FAIL: compiled plugin references throwing interop stub " + key);
    }
}
if (stubFailures != 0) return 1;
Console.WriteLine($"PASS: throwing interop stub references=0; generated dependencies inspected={inspectedDependencies}; PE metadata only.");

foreach (var (key, count) in required)
    if (count != 1 || !referenced.Contains(key)) throw new Exception("Missing or ambiguous shuffler call: " + key);
if (fieldCount != checkedFields.Length) throw new Exception("Missing shuffler field owner");
Console.WriteLine($"PASS: {required.Count} shuffler native calls and {fieldCount} layout fields verified.");

// 2. Verify expansion and shuffler Harmony targets and callback ABIs.
if (hooks.Length != 13) throw new Exception("Expected 12 expansion/runtime callbacks and the shuffler postfix.");
foreach (var hook in hooks)
{
    using var file = File.OpenRead(Path.Combine(generatedDir, hook.Assembly + ".dll"));
    using var pe = new PEReader(file);
    var reader = pe.GetMetadataReader();
    var type = reader.TypeDefinitions.Single(t => provider.GetTypeFromDefinition(reader, t, 0) == hook.Type);
    int matches = reader.GetTypeDefinition(type).GetMethods().Count(m =>
    {
        var d = reader.GetMethodDefinition(m);
        var s = d.DecodeSignature(provider, (object)null);
        return reader.GetString(d.Name) == hook.Method && s.ReturnType == hook.Return && s.ParameterTypes.SequenceEqual(hook.Args);
    });
    if (matches != 1) throw new Exception("Target ABI mismatch: " + hook.Type + "." + hook.Method);

    var callbackType = plugin.TypeDefinitions.Single(t => provider.GetTypeFromDefinition(plugin, t, 0) == "CrucibleUnlock." + hook.CallbackType);
    var callback = plugin.GetTypeDefinition(callbackType).GetMethods().Single(m => plugin.GetString(plugin.GetMethodDefinition(m).Name) == hook.Callback);
    var method = plugin.GetMethodDefinition(callback);
    var sig = method.DecodeSignature(provider, (object)null);
    foreach (var h in method.GetParameters())
    {
        var parameter = plugin.GetParameter(h);
        if (parameter.SequenceNumber == 0) continue;
        string name = plugin.GetString(parameter.Name);
        string actual = sig.ParameterTypes[parameter.SequenceNumber - 1];
        string expected;
        if (name == "__state" && hook.Callback == "BeforeHordeWaveCleared") expected = "System.Boolean&";
        else if (name == "__state" && hook.Callback is "AfterHudState" or "AfterHordeWaveCleared") expected = "System.Boolean";
        else if (name == "__instance") expected = hook.Type;
        else if (name == "__result") expected = hook.Return + "&";
        else if (name.StartsWith("__") && int.TryParse(name.Substring(2), out int idx) && idx < hook.Args.Length)
            expected = hook.Args[idx];
        else throw new Exception("Unknown callback parameter " + name);
        if (actual != expected) throw new Exception($"Callback ABI mismatch {hook.CallbackType}.{hook.Callback} {name}: {actual} != {expected}");
    }
    if (sig.ReturnType != "Void" && !(hook.Prefix && sig.ReturnType == "System.Boolean"))
        throw new Exception("Bad callback return type on " + hook.CallbackType + "." + hook.Callback);
    Console.WriteLine($"PASS: {hook.Type}.{hook.Method} / {hook.CallbackType}.{hook.Callback}");
}

// 3. Verify ArenaF1, BoonData, KeepersBossAiCoordinatorData, and AiCoordinatorSystem.UpdateKeepers native members exist.
using (var qFile = File.OpenRead(Path.Combine(generatedDir, "Il2Cppmoon.quantum.forsaken.dll")))
using (var qPe = new PEReader(qFile))
{
    var qr = qPe.GetMetadataReader();
    RequireMethod(qr, Q + "WeaponStaticData", "get_Class");
    RequireMethod(qr, Q + "WeaponStaticData", "set_Class");
    RequireMethod(qr, Q + "Frame", "get_Game");
    RequireMethod(qr, Q + "AiControllerData", "set_ActionList");
    RequireMethod(qr, Q + "AiControllerData", "set_RangedRetaliationConfig");
    var identity = qr.TypeDefinitions.Single(t => provider.GetTypeFromDefinition(qr, t, 0) == Q + "IdentityComponent");
    if (!qr.GetTypeDefinition(identity).GetFields().Any(f => qr.GetString(qr.GetFieldDefinition(f).Name) == "Guid")) throw new Exception("Missing IdentityComponent.Guid");
    RequireMethod(qr, Q + "InfiniteDungeonFloorData", "set_FloorType");
    RequireMethod(qr, Q + "BoonData", "set_Weight");
    RequireMethod(qr, Q + "BoonData", "GetSelectionWeight");
    RequireMethod(qr, Q + "AiCoordinatorSystem", "UpdateKeepers");
    foreach (string prop in new[]
    {
        "KeeperSwordShield1", "KeeperSwordShield2", "KeeperGreatSword",
        "ArenaCenter", "ArenaRadius", "KeepersBlink", "GreatSwordDash",
        "SwordShieldDash", "DashCooldown", "DashDistFromTarget",
        "SwordShieldGrab", "SwordShieldGrabOffsetZ", "GreatSwordGrabReleaseWindow"
    })
    {
        RequireMethod(qr, Q + "KeepersBossAiCoordinatorData", "set_" + prop);
        RequireMethod(qr, Q + "KeepersBossAiCoordinatorData", "get_" + prop);
    }
    Console.WriteLine("PASS: ArenaF1.FloorType, BoonData.Weight, AiCoordinatorSystem.UpdateKeepers, and all 13 KeepersBossAiCoordinatorData getters/setters verified.");
}

// Check the compiled installation boundary (including the fifth-route remap), not just source order.
var opcodes = typeof(OpCodes).GetFields().Where(f => f.FieldType == typeof(OpCode))
    .Select(f => (OpCode)f.GetValue(null)).ToDictionary(op => unchecked((ushort)op.Value));
MethodDefinitionHandle Method(string owner, string name) => plugin.GetTypeDefinition(plugin.TypeDefinitions.Single(t =>
    provider.GetTypeFromDefinition(plugin, t, 0) == "CrucibleUnlock." + owner)).GetMethods().Single(m => plugin.GetString(plugin.GetMethodDefinition(m).Name) == name);
MethodBodyBlock Body(MethodDefinitionHandle m) => pluginPe.GetMethodBody(plugin.GetMethodDefinition(m).RelativeVirtualAddress);
IEnumerable<(int Offset, OpCode Op, int Token)> Instructions(MethodDefinitionHandle m)
{
    var il = Body(m).GetILBytes();
    for (int i = 0; i < il.Length;)
    {
        int start = i; ushort code = il[i++];
        if (code == 0xfe) code = (ushort)(0xfe00 | il[i++]);
        var op = opcodes[code];
        int size = op.OperandType switch {
            OperandType.InlineNone => 0, OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
            OperandType.InlineVar => 2, OperandType.InlineI8 or OperandType.InlineR => 8,
            OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i), _ => 4 };
        yield return (start, op, size == 4 ? BitConverter.ToInt32(il, i) : 0);
        i += size;
    }
}
var startup = Method("ModMain", "OnLateInitializeMelon");
int Site(string owner) => Instructions(startup).Single(i => i.Op == OpCodes.Call && i.Token == MetadataTokens.GetToken(Method(owner, "Install"))).Offset;
bool Inside(ExceptionRegion r, int offset) => r.TryOffset <= offset && offset < r.TryOffset + r.TryLength;
int heal = Site("FloorShufflerHeal"), ground = Site("BrokenVowGroundMark");
var scopes = Body(startup).ExceptionRegions.Where(r => Inside(r, heal)).ToArray();
if (heal <= ground || heal <= Site("FifthTrialEntry") || scopes.Any(r => Inside(r, ground)) ||
    !scopes.Any(r => r.Kind == ExceptionRegionKind.Catch)) throw new Exception("Shuffler install is not last and independently protected.");
var callbackHandle = Method("FloorShufflerHeal", "AfterSelectNextPlaylist");
var guards = Instructions(callbackHandle).Where(i => i.Op == OpCodes.Ldsfld).Select(i => i.Token).ToHashSet();
var helper = plugin.GetTypeDefinition(plugin.GetMethodDefinition(callbackHandle).GetDeclaringType());
if (guards.Count == 0 || helper.GetMethods().Where(m => plugin.GetString(plugin.GetMethodDefinition(m).Name) is not ("Install" or "StopWithoutNativeReads"))
    .SelectMany(Instructions).Any(i => i.Op == OpCodes.Stsfld && guards.Contains(i.Token))) throw new Exception("Shuffler guard missing or latched during play.");
Console.WriteLine($"PASS: {hooks.Length} expansion/shuffler callbacks; independent shuffler install after fifth remap and no per-call latch; PE metadata only.");
using (var vf = File.OpenRead(Path.Combine(generatedDir, "Il2Cpp__forsaken.dll")))
using (var vp = new PEReader(vf))
{
    var vr = vp.GetMetadataReader();
    var t = vr.TypeDefinitions.Single(h => provider.GetTypeFromDefinition(vr,h,0) == "Il2CppMoon.Forsaken.ProjectileView");
    if (!vr.GetTypeDefinition(t).GetMethods().Any(h => { var m=vr.GetMethodDefinition(h); var sig=m.DecodeSignature(provider,(object)null);
        return vr.GetString(m.Name)=="OnBoundToEntity" && sig.ReturnType=="Void" && sig.ParameterTypes.SequenceEqual(new[]{Q+"Frame",Q+"EntityRef"}); })) throw new Exception("Bowgun projectile binding ABI mismatch");
}
Console.WriteLine($"PASS: {hooks.Length} T-050/T-105 callbacks verified on native targets; PE metadata only.");
return 0;

void RequireMethod(MetadataReader reader, string fullType, string methodName)
{
    var type = reader.TypeDefinitions.Single(t => provider.GetTypeFromDefinition(reader, t, 0) == fullType);
    bool exists = reader.GetTypeDefinition(type).GetMethods().Any(m => reader.GetString(reader.GetMethodDefinition(m).Name) == methodName);
    if (!exists) throw new Exception("Missing expected native member: " + fullType + "." + methodName);
}

sealed record Spec(string Assembly, string Type, string Method, string Return, string[] Args, string CallbackType, string Callback, bool Prefix);

sealed class Names : ISignatureTypeProvider<string, object>
{
    public string GetArrayType(string e, ArrayShape s) => e + "[]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g + "<" + string.Join(",", a) + ">";
    public string GetGenericMethodParameter(object c, int i) => "!!" + i;
    public string GetGenericTypeParameter(object c, int i) => "!" + i;
    public string GetModifiedType(string m, string u, bool r) => u;
    public string GetPinnedType(string e) => e;
    public string GetPointerType(string e) => e + "*";
    public string GetSZArrayType(string e) => e + "[]";
    public string GetPrimitiveType(PrimitiveTypeCode c) => c == PrimitiveTypeCode.Void ? "Void" : "System." + c;
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k)
    {
        var t = r.GetTypeDefinition(h);
        var n = r.GetString(t.Name);
        if (t.IsNested) return GetTypeFromDefinition(r, t.GetDeclaringType(), 0) + "+" + n;
        var ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? n : ns + "." + n;
    }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k)
    {
        var t = r.GetTypeReference(h);
        var n = r.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference)
            return GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + n;
        var ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? n : ns + "." + n;
    }
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) =>
        r.GetTypeSpecification(h).DecodeSignature(this, c);
}
