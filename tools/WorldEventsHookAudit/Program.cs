using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using WorldEvents;

// Metadata-only PE audit: never loads an inspected game or plugin assembly.
// Usage: WorldEventsHookAudit <vendor/generated dir> <built NRFWWorldEvents.dll>
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: WorldEventsHookAudit <vendor/generated> <NRFWWorldEvents.dll>");
    return 2;
}

string generatedDir = args[0];
string pluginPath = args[1];
var provider = new Names();
int passed = 0;
int failed = 0;

void Check(bool ok, string label)
{
    if (ok)
    {
        passed++;
        Console.WriteLine("PASS: " + label);
    }
    else
    {
        failed++;
        Console.WriteLine("FAIL: " + label);
    }
}

using var pluginStream = File.OpenRead(pluginPath);
using var pluginPe = new PEReader(pluginStream);
var plugin = pluginPe.GetMetadataReader();

// 1. Inspect every referenced generated assembly for throwing unstripping stubs and compiled-out empty stubs.
var unstripStubs = new HashSet<string>(StringComparer.Ordinal);
var emptyNativeStubs = new HashSet<string>(StringComparer.Ordinal);
var methods = new List<(string Assembly, string Type, string Method, string Return, string[] Args, bool Static, bool IsUnstripStub, bool IsNativeEmptyStub)>();
var fieldLayouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
var enumValues = new Dictionary<(string Type, string Member), int>();

string[] inspectedAssemblies =
{
    "Il2Cppmoon.quantum.forsaken",
    "Il2Cpp__forsaken",
    "Il2CppQuantum.Engine",
    "Il2CppQuantum.Deterministic",
    "Il2Cppmscorlib",
    "Il2CppInterop.Runtime",
    "UnityEngine.CoreModule",
    "UnityEngine.IMGUIModule",
};

var referencedGeneratedNames = plugin.AssemblyReferences
    .Select(h => plugin.GetString(plugin.GetAssemblyReference(h).Name))
    .Where(name => File.Exists(Path.Combine(generatedDir, name + ".dll")))
    .Distinct(StringComparer.Ordinal)
    .ToList();

Check(!referencedGeneratedNames.Contains("UnityEngine.InputLegacyModule"), "plugin does not depend on UnityEngine.InputLegacyModule");

foreach (string asm in inspectedAssemblies.Concat(referencedGeneratedNames).Distinct(StringComparer.Ordinal))
{
    string dllPath = Path.Combine(generatedDir, asm + ".dll");
    if (!File.Exists(dllPath)) continue;
    using var fs = File.OpenRead(dllPath);
    using var pe = new PEReader(fs);
    var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        TypeDefinition td;
        string tn;
        try { td = r.GetTypeDefinition(th); tn = provider.GetTypeFromDefinition(r, th, 0); }
        catch { continue; }

        foreach (var fh in td.GetFields())
        {
            var f = r.GetFieldDefinition(fh);
            string fn = r.GetString(f.Name);
            int off = f.GetOffset();
            if (off >= 0)
            {
                fieldLayouts.Add((tn, fn, f.DecodeSignature(provider, null), off));
            }
            var dv = f.GetDefaultValue();
            if (!dv.IsNil)
            {
                var c = r.GetConstant(dv);
                var br = r.GetBlobReader(c.Value);
                if (c.TypeCode == ConstantTypeCode.Int32) enumValues[(tn, fn)] = br.ReadInt32();
                else if (c.TypeCode == ConstantTypeCode.Byte) enumValues[(tn, fn)] = br.ReadByte();
            }
        }

        foreach (var mh in td.GetMethods())
        {
            var m = r.GetMethodDefinition(mh);
            string mn = r.GetString(m.Name);
            var sig = m.DecodeSignature(provider, null);
            bool unstrip = HasUnstrippingFailedStub(pe, r, m);
            bool nativeEmpty = IsKnownEmptyNativeStub(r, m, provider);
            string key = $"{tn}::{mn}({string.Join(",", sig.ParameterTypes)})";
            if (unstrip) unstripStubs.Add(key);
            if (nativeEmpty) emptyNativeStubs.Add(key);
            methods.Add((asm, tn, mn, sig.ReturnType, sig.ParameterTypes.ToArray(), m.Attributes.HasFlag(MethodAttributes.Static), unstrip, nativeEmpty));
        }
    }
}

// 2. Audit ALL MemberReferences in compiled NRFWWorldEvents.dll for 0 unstripping stubs and 0 empty native stubs.
int unstripHits = 0;
int nativeEmptyHits = 0;
int hashApiHits = 0;
foreach (var mrh in plugin.MemberReferences)
{
    var mr = plugin.GetMemberReference(mrh);
    if (mr.GetKind() != MemberReferenceKind.Method) continue;
    string mname = plugin.GetString(mr.Name);
    if (mr.Parent.Kind != HandleKind.TypeReference) continue;
    string ptype = provider.GetTypeFromReference(plugin, (TypeReferenceHandle)mr.Parent, 0);
    var sig = mr.DecodeMethodSignature(provider, null);
    string key = $"{ptype}::{mname}({string.Join(",", sig.ParameterTypes)})";

    if (unstripStubs.Contains(key))
    {
        unstripHits++;
        Console.WriteLine("FAIL: unstripping stub reference: " + key);
    }
    if (emptyNativeStubs.Contains(key) && mname != ".ctor")
    {
        nativeEmptyHits++;
        Console.WriteLine("FAIL: compiled-out native empty stub reference: " + key);
    }
    if (ptype.Contains("SHA256", StringComparison.OrdinalIgnoreCase) || ptype.Contains("MD5", StringComparison.OrdinalIgnoreCase) || ptype.Contains("HashAlgorithm", StringComparison.OrdinalIgnoreCase))
    {
        hashApiHits++;
        Console.WriteLine("FAIL: forbidden local hash API reference: " + key);
    }
}
Check(unstripHits == 0, $"0 throwing unstripping stub references across {referencedGeneratedNames.Count} generated dependencies");
Check(nativeEmptyHits == 0, "0 compiled-out native empty ret stub references");
Check(hashApiHits == 0, "0 forbidden local file hash API references");

// 3. Audit all Harmony hooks (target uniqueness, non-stub, callback signature ABI, NoInlining).
Check(WorldEventsPolicy.Hooks.Length == 11, "11 Harmony hooks declared in WorldEventsPolicy.Hooks");
foreach (var h in WorldEventsPolicy.Hooks)
{
    var matches = methods.Where(m =>
        m.Assembly == h.Assembly &&
        m.Type == h.Type &&
        m.Method == h.Method &&
        m.Return == h.Return &&
        m.Args.SequenceEqual(h.Args)).ToList();

    Check(matches.Count == 1, $"hook target unique: {h.Type}.{h.Method}({string.Join(", ", h.Args)}) -> {h.Return}");
    if (matches.Count == 1)
    {
        Check(!matches[0].IsUnstripStub && !matches[0].IsNativeEmptyStub, $"hook target live (non-stub): {h.Type}.{h.Method}");
    }

    var cbTypeHandle = plugin.TypeDefinitions.SingleOrDefault(t => provider.GetTypeFromDefinition(plugin, t, 0) == "WorldEvents." + h.CallbackType);
    Check(!cbTypeHandle.IsNil, $"callback declaring type exists: WorldEvents.{h.CallbackType}");
    if (cbTypeHandle.IsNil) continue;

    var cbHandles = plugin.GetTypeDefinition(cbTypeHandle).GetMethods()
        .Where(mh => plugin.GetString(plugin.GetMethodDefinition(mh).Name) == h.Callback)
        .ToList();
    Check(cbHandles.Count == 1, $"callback method unique: {h.CallbackType}.{h.Callback}");
    if (cbHandles.Count != 1) continue;

    var cbDef = plugin.GetMethodDefinition(cbHandles[0]);
    var cbSig = cbDef.DecodeSignature(provider, null);
    var body = pluginPe.GetMethodBody(cbDef.RelativeVirtualAddress);
    Check(body.ExceptionRegions.Any(region => region.Kind == ExceptionRegionKind.Catch && region.TryOffset == 0), $"entry catch starts at IL_0000: {h.Callback}");
    bool noInlining = (cbDef.ImplAttributes & MethodImplAttributes.NoInlining) != 0;
    Check(noInlining, $"callback has NoInlining: {h.Callback}");
    bool retOk = cbSig.ReturnType == "Void" || (h.IsPrefix && cbSig.ReturnType == "System.Boolean");
    Check(retOk, $"callback return type valid ({cbSig.ReturnType}): {h.Callback}");

    bool allParamsOk = true;
    foreach (var ph in cbDef.GetParameters())
    {
        var param = plugin.GetParameter(ph);
        if (param.SequenceNumber == 0) continue;
        string pname = plugin.GetString(param.Name);
        string actual = cbSig.ParameterTypes[param.SequenceNumber - 1];
        string expected;
        if (pname == "__instance") expected = h.Type;
        else if (pname == "__result") expected = h.Return + "&";
        else if (pname.StartsWith("__") && int.TryParse(pname.Substring(2), out int idx) && idx >= 0 && idx < h.Args.Length)
            expected = h.Args[idx];
        else
        {
            expected = "<unknown:" + pname + ">";
        }
        if (actual != expected)
        {
            allParamsOk = false;
            Console.WriteLine($"FAIL: callback ABI mismatch {h.Callback} {pname}: actual={actual} expected={expected}");
        }
    }
    Check(allParamsOk, $"callback Harmony parameter ABI matches target: {h.Callback}");
}

// 4. Audit explicit native struct field offsets used by unsafe/interop code.
const string Q = "Il2CppQuantum.";
const string FP = "Il2CppPhoton.Deterministic.FP";
var expectedLayouts = new[]
{
    (Q + "EntityRef", "Raw", "System.UInt64", 0),
    (Q + "GameData", "Flags", Q + "MoonGameFlags", 0x08),
    (Q + "GameData", "TimeOfDayType", Q + "TimeOfDay", 0x14),
    (Q + "GameData", "Weather", Q + "WeatherType", 0x18),
    (Q + "GameData", "DefaultTimeOfDaySpeedScale", FP, 0x28),
    (Q + "GameData", "TimeOfDayRange", FP, 0x38),
    (Q + "GameData", "TimeOfDaySeconds", FP, 0x48),
    (Q + "GameData", "TimeOfDaySpeed", FP, 0x50),
    (Q + "ExperiencePayloadRequest", "Amount", FP, 0x00),
    (Q + "AssetGuid", "Value", "System.Int64", 0x00),
    (Q + "AssetRefTimeOfDayPresetData", "Id", Q + "AssetGuid", 0x00),
    (FP, "RawValue", "System.Int64", 0x00),
    ("Il2CppMoon.Forsaken.Events.EventCalendarDatabase+DateSpec", "Year", "System.Int32", 0x00),
    ("Il2CppMoon.Forsaken.Events.EventCalendarDatabase+DateSpec", "Month", "System.Int32", 0x04),
    ("Il2CppMoon.Forsaken.Events.EventCalendarDatabase+DateSpec", "Day", "System.Int32", 0x08),
    ("Il2CppMoon.Forsaken.Events.EventCalendarDatabase+DateSpec", "Hour", "System.Int32", 0x0C),
    ("Il2CppMoon.Forsaken.Events.EventCalendarDatabase+DateSpec", "Minute", "System.Int32", 0x10),
};
foreach (var (type, field, ftype, offset) in expectedLayouts)
{
    Check(fieldLayouts.Contains((type, field, ftype, offset)), $"native offset {type}.{field} ({ftype}) @0x{offset:X}");
}

// 5. Audit Quantum enum values against WorldEventsPolicy constants.
var expectedEnums = new[]
{
    (Q + "RealmDifficulty", "EasyPathOfResolve", WorldEventsPolicy.RealmDifficultyMin),
    (Q + "RealmDifficulty", "MediumPathOfCinders", WorldEventsPolicy.RealmDifficultyDefault),
    (Q + "RealmDifficulty", "HardPathOfTorment", WorldEventsPolicy.RealmDifficultyMax),
    (Q + "TimeOfDay", "Day", WorldEventsPolicy.TimeOfDayDay),
    (Q + "TimeOfDay", "Dusk", WorldEventsPolicy.TimeOfDayDusk),
    (Q + "TimeOfDay", "Night", WorldEventsPolicy.TimeOfDayNight),
    (Q + "TimeOfDay", "Dawn", WorldEventsPolicy.TimeOfDayDawn),
    (Q + "WeatherType", "Clear", WorldEventsPolicy.WeatherClear),
    (Q + "WeatherType", "Overcast", WorldEventsPolicy.WeatherOvercast),
    (Q + "WeatherType", "LightRain", WorldEventsPolicy.WeatherLightRain),
    (Q + "WeatherType", "HeavyRain", WorldEventsPolicy.WeatherHeavyRain),
    (Q + "WeatherType", "Storm", WorldEventsPolicy.WeatherStorm),
    (Q + "WeatherType", "ThunderStorm", WorldEventsPolicy.WeatherThunderStorm),
    (Q + "WeatherType", "Snow", WorldEventsPolicy.WeatherSnow),
    (Q + "WeatherType", "Fog", WorldEventsPolicy.WeatherFog),
    (Q + "MoonGameFlags", "DisableHitReactions", WorldEventsPolicy.MoonGameFlagDisableHitReactions),
    (Q + "MoonGameFlags", "UseRealmDifficultyOverride", WorldEventsPolicy.MoonGameFlagUseRealmDifficultyOverride),
    (Q + "StreamingNodeKind", "Area", 2),
    (Q + "StreamingNodeKind", "Chunk", 3),
};
foreach (var (etype, emember, eval) in expectedEnums)
{
    Check(enumValues.TryGetValue((etype, emember), out int actual) && actual == eval, $"enum {etype}.{emember} == {eval}");
}

// 6. Audit all direct Quantum/Forsaken APIs invoked by WorldEventsRuntime.
var requiredApis = new[]
{
    (Q + "RealmDifficultyAPI", "GetRealmDifficulty", Q + "RealmDifficulty", true, new[] { Q + "Frame" }),
    (Q + "RealmDifficultyAPI", "SetRealmDifficulty", "Void", true, new[] { Q + "Frame", Q + "RealmDifficulty" }),
    (Q + "GameSystem", "EvaluateStartTime", FP, false, new[] { Q + "Frame", Q + "TimeOfDay" }),
    (Q + "GameSystem", "EvaluateTimeOfDay", Q + "TimeOfDay", true, new[] { Q + "Frame", FP }),
    (Q + "GameSystem", "ApplyTimeOfDayPreset", "Void", false, new[] { Q + "Frame", Q + "TimeOfDayPresetData", "System.String" }),
    (Q + "TimeAPI", "GetCurrentTime", Q + "FPDateTime", true, new[] { Q + "Frame" }),
    (Q + "StreamingAPI", "GetNodeContainingEntity", Q + "StreamingGraph.RuntimeStreamingNode", true, new[] { Q + "Frame", Q + "EntityRef", Q + "StreamingNodeKind" }),
    (Q + "AmbienceStateAPI", "ForceEvaluateAmbienceState", "Void", true, new[] { Q + "Frame", Q + "StreamingGraph.RuntimeStreamingNode" }),
    (Q + "AssetRefTimeOfDayPresetData", "Get", Q + "TimeOfDayPresetData", false, new[] { Q + "IAssetResolutionContext" }),
    ("Il2CppPhoton.Deterministic.DeterministicFrame", "get_IsVerified", "System.Boolean", false, Array.Empty<string>()),
    ("Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase", "get_Pointer", "System.IntPtr", false, Array.Empty<string>()),
    (Q + "Frame", "get__globals", Q + "_globals_*", false, Array.Empty<string>()),
    (Q + "RuntimeConfigUserData", "get_RealmDifficultyOverride", Q + "RealmDifficulty", false, Array.Empty<string>()),
    (Q + "Frame", "get_GameComponent", Q + "GameData*", false, Array.Empty<string>()),
    (Q + "Frame", "get_Game", Q + "MoonQuantumGame", false, Array.Empty<string>()),
    (Q + "Frame", "get_SimulationConfig", Q + "SimulationConfig", false, Array.Empty<string>()),
    (Q + "Frame", "get_RuntimeConfig", Q + "RuntimeConfig", false, Array.Empty<string>()),
    (Q + "Frame", "get_Signals", Q + "Frame+FrameSignals", false, Array.Empty<string>()),
    (Q + "QuantumGame", "get_Frames", Q + "QuantumGame+FramesContainer", false, Array.Empty<string>()),
    (Q + "QuantumGame+FramesContainer", "get_Verified", Q + "Frame", false, Array.Empty<string>()),
    (Q + "Frame", "GetPlayerHero", Q + "EntityRef", false, new[] { Q + "PlayerRef" }),
    (Q + "Frame+FrameSignals", "TimeOfDayTypeChanged", "Void", false, new[] { Q + "TimeOfDay", Q + "TimeOfDay" }),
    (Q + "Frame+FrameSignals", "WeatherTypeChanged", "Void", false, new[] { Q + "WeatherType", Q + "WeatherType" }),
    (Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean", false, Array.Empty<string>()),
    (Q + "MoonQuantumGame", "get_AssetResolver", Q + "IAssetResolutionContext", false, Array.Empty<string>()),
    (Q + "RuntimeConfig", "get_User", Q + "RuntimeConfigUserData", false, Array.Empty<string>()),
    (Q + "RuntimeConfigUserData", "set_RealmDifficultyOverride", "Void", false, new[] { Q + "RealmDifficulty" }),
    (Q + "SimulationConfig+GameConfig", "set_EnableDeathItemDrop", "Void", false, new[] { "System.Boolean" }),
    (Q + "SimulationConfig+FarmableResourcesConfig", "set_DestroyBrokenTools", "Void", false, new[] { "System.Boolean" }),
    (Q + "SimulationConfig+StatsConfig", "set_AllowNegativeStamina", "Void", false, new[] { "System.Boolean" }),
    ("Il2CppMoon.Forsaken.Events.EventCalendarService", "get_ActiveDatabase", "Il2CppMoon.Forsaken.Events.EventCalendarDatabase", true, Array.Empty<string>()),
    ("Il2Cppframeworks.weather.WeatherManager", "UpdateWeatherParameters", "Void", false, Array.Empty<string>()),
};
foreach (string field in new[] { "WindStrength", "Fogginess", "Precipitation", "CloudCover", "Thunderness", "Plagued", "Temperature" })
    Check(methods.Any(m => m.Type.EndsWith(".WeatherSnapshot") && m.Method == "get_" + field && m.Return == "System.Single" && !m.IsUnstripStub && !m.IsNativeEmptyStub), "weather baseline getter: " + field);
foreach (var (type, name, ret, isStatic, argsArr) in requiredApis)
{
    var found = methods.Where(m => m.Type == type && m.Method == name && m.Return == ret && m.Static == isStatic && m.Args.SequenceEqual(argsArr)).ToList();
    if (found.Count == 0) Console.WriteLine("  available: " + string.Join(", ", methods.Where(m => m.Method == name).Select(m => m.Type + " -> " + m.Return).Take(8)));
    Check(found.Count == 1 && !found[0].IsUnstripStub && !found[0].IsNativeEmptyStub, $"API verified live: {type}.{name}({string.Join(", ", argsArr)}) -> {ret}");
}

// 7. Audit plugin IL safety invariants (build guard before install, offline check, Win32 focus gate).
var initCalls = GetCalledMethods(pluginPe, plugin, provider, "WorldEvents.WorldEventsMod", "OnInitializeMelon");
int guardIdx = initCalls.FindIndex(c => c == "WorldEvents.WorldEventsBuildGuard.Verify");
int installIdx = initCalls.FindIndex(c => c == "WorldEvents.WorldEventsRuntime.Install");
Check(guardIdx >= 0 && installIdx > guardIdx, "OnInitializeMelon runs WorldEventsBuildGuard.Verify before WorldEventsRuntime.Install");

var offlineCalls = GetCalledMethods(pluginPe, plugin, provider, "WorldEvents.WorldEventsRuntime", "IsFrameOffline");
Check(offlineCalls.Contains(Q + "MoonQuantumGame.get_IsOffline"), "WorldEventsRuntime checks MoonQuantumGame.IsOffline for single-player safety");

var focusCalls = GetCalledMethods(pluginPe, plugin, provider, "WorldEvents.WorldEventsPanel", "IsGameWindowFocused");
Check(focusCalls.Contains("WorldEvents.WorldEventsPanel.GetForegroundWindow") && focusCalls.Contains("WorldEvents.WorldEventsPanel.GetWindowThreadProcessId"),
    "WorldEventsPanel uses Win32 GetForegroundWindow + GetWindowThreadProcessId focus gate");

var installCalls = GetCalledMethods(pluginPe, plugin, provider, "WorldEvents.WorldEventsRuntime", "Install");
Check(installCalls.Count(c => c == "WorldEvents.WorldEventsRuntime.Patch") == 10,
    "WorldEventsRuntime.Install invokes Patch 10 times (covering all 11 prefix/postfix hooks)");

string asmNameActual = plugin.GetString(plugin.GetAssemblyDefinition().Name);
Check(asmNameActual == "NRFWWorldEvents", $"assembly name is NRFWWorldEvents (actual={asmNameActual})");

Console.WriteLine($"WorldEventsHookAudit: {passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

static bool HasUnstrippingFailedStub(PEReader pe, MetadataReader r, MethodDefinition md)
{
    if (md.RelativeVirtualAddress == 0) return false;
    var il = pe.GetMethodBody(md.RelativeVirtualAddress).GetILBytes();
    for (int i = 0; i + 4 < il.Length; i++)
    {
        if (il[i] == 0x72 && il[i + 4] == 0x70)
        {
            int token = BitConverter.ToInt32(il, i + 1);
            try
            {
                if (r.GetUserString(MetadataTokens.UserStringHandle(token & 0x00FFFFFF))
                    .Contains("unstripping failed", StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            catch { }
        }
    }
    return false;
}

static bool IsKnownEmptyNativeStub(MetadataReader mr, MethodDefinition md, Names p)
{
    // Public build 22928553 folds all stripped void ret stubs onto 0x9d7000 (CC=287, XrefRange 0..0x11F).
    bool has287 = false;
    bool has0To11F = false;
    foreach (var cah in md.GetCustomAttributes())
    {
        var ca = mr.GetCustomAttribute(cah);
        if (ca.Constructor.Kind != HandleKind.MemberReference) continue;
        var mref = mr.GetMemberReference((MemberReferenceHandle)ca.Constructor);
        if (mref.Parent.Kind != HandleKind.TypeReference) continue;
        string an = p.GetTypeFromReference(mr, (TypeReferenceHandle)mref.Parent, 0);
        var br = mr.GetBlobReader(ca.Value);
        if (an.Contains("CallerCount") && br.Length >= 6)
        {
            br.ReadUInt16();
            if (br.ReadInt32() == 287) has287 = true;
        }
        else if (an.Contains("CachedScanResults") && br.Length >= 4)
        {
            br.ReadUInt16();
            ushort nc = br.ReadUInt16();
            int xrStart = -1, xrEnd = -1;
            for (int i = 0; i < nc && br.RemainingBytes > 0; i++)
            {
                br.ReadByte();
                byte t = br.ReadByte();
                string n = br.ReadSerializedString() ?? "";
                if (t == 0x08)
                {
                    int v = br.ReadInt32();
                    if (n == "XrefRangeStart") xrStart = v;
                    else if (n == "XrefRangeEnd") xrEnd = v;
                }
                else if (t == 0x09)
                {
                    uint v = br.ReadUInt32();
                    if (n == "XrefRangeStart") xrStart = (int)v;
                    else if (n == "XrefRangeEnd") xrEnd = (int)v;
                }
                else break;
            }
            if (xrStart == 0 && xrEnd == 0x11F) has0To11F = true;
        }
    }
    return has287 && has0To11F;
}

static List<string> GetCalledMethods(PEReader pe, MetadataReader r, Names p, string typeName, string methodName)
{
    var result = new List<string>();
    var th = r.TypeDefinitions.SingleOrDefault(t => p.GetTypeFromDefinition(r, t, 0) == typeName);
    if (th.IsNil) return result;
    var mh = r.GetTypeDefinition(th).GetMethods().SingleOrDefault(m => r.GetString(r.GetMethodDefinition(m).Name) == methodName);
    if (mh.IsNil) return result;
    var md = r.GetMethodDefinition(mh);
    if (md.RelativeVirtualAddress == 0) return result;
    var il = pe.GetMethodBody(md.RelativeVirtualAddress).GetILBytes();
    int i = 0;
    while (i < il.Length)
    {
        ushort opVal = il[i++];
        if (opVal == 0xFE && i < il.Length) opVal = (ushort)(0xFE00 | il[i++]);
        if (!AuditOpcodes.ByValue.TryGetValue(opVal, out var op)) break;
        if (op.OperandType == OperandType.InlineMethod && i + 4 <= il.Length)
        {
            int token = BitConverter.ToInt32(il, i);
            var h = MetadataTokens.EntityHandle(token);
            if (h.Kind == HandleKind.MethodDefinition)
            {
                var targetDef = r.GetMethodDefinition((MethodDefinitionHandle)h);
                result.Add(p.GetTypeFromDefinition(r, targetDef.GetDeclaringType(), 0) + "." + r.GetString(targetDef.Name));
            }
            else if (h.Kind == HandleKind.MemberReference)
            {
                var targetRef = r.GetMemberReference((MemberReferenceHandle)h);
                if (targetRef.Parent.Kind == HandleKind.TypeReference)
                    result.Add(p.GetTypeFromReference(r, (TypeReferenceHandle)targetRef.Parent, 0) + "." + r.GetString(targetRef.Name));
            }
        }
        i += op.OperandType switch
        {
            OperandType.InlineNone => 0,
            OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
            OperandType.InlineVar => 2,
            OperandType.InlineI8 or OperandType.InlineR => 8,
            OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
            _ => 4,
        };
    }
    return result;
}

sealed class Names : ISignatureTypeProvider<string, object>
{
    public string GetArrayType(string t, ArrayShape s) => t + "[" + new string(',', s.Rank - 1) + "]";
    public string GetByReferenceType(string t) => t + "&";
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
    public string GetGenericInstantiation(string t, ImmutableArray<string> a) => t + "<" + string.Join(",", a) + ">";
    public string GetGenericMethodParameter(object c, int i) => "!!" + i;
    public string GetGenericTypeParameter(object c, int i) => "!" + i;
    public string GetModifiedType(string m, string t, bool r) => t;
    public string GetPinnedType(string t) => t;
    public string GetPointerType(string t) => t + "*";
    public string GetPrimitiveType(PrimitiveTypeCode c) => c == PrimitiveTypeCode.Void ? "Void" : "System." + c;
    public string GetSZArrayType(string t) => t + "[]";
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k)
    {
        var t = r.GetTypeDefinition(h);
        var parent = t.GetDeclaringType();
        if (!parent.IsNil) return GetTypeFromDefinition(r, parent, 0) + "+" + r.GetString(t.Name);
        string ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? r.GetString(t.Name) : ns + "." + r.GetString(t.Name);
    }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k)
    {
        var t = r.GetTypeReference(h);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference)
            return GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + r.GetString(t.Name);
        string ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? r.GetString(t.Name) : ns + "." + r.GetString(t.Name);
    }
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k)
        => r.GetTypeSpecification(h).DecodeSignature(this, c);
}

static class AuditOpcodes
{
    public static readonly Dictionary<ushort, OpCode> ByValue =
        typeof(OpCodes).GetFields()
        .Where(f => f.FieldType == typeof(OpCode))
        .Select(f => (OpCode)f.GetValue(null))
        .ToDictionary(op => unchecked((ushort)op.Value));
}
