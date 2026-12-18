using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using TestRoom;

// Pure System.Reflection.Metadata PE audit for NRFWTestRoom.dll (never loads game or plugin assemblies).
if (args.Length < 2)
{
    Console.Error.WriteLine("Usage: TestRoomHookAudit <vendor/generated dir> <built NRFWTestRoom.dll>");
    return 2;
}

string referencesDir = args[0];
string pluginPath = args[1];
var provider = new SignatureNameProvider();

var methods = new List<(string Assembly, string Type, string Method, string Return, string[] Args, bool IsStatic)>();
var destroyResultValues = new Dictionary<string, long>(StringComparer.Ordinal);
string[] inspectedAssemblies =
{
    "Il2Cpp__forsaken",
    "Il2Cppmoon.quantum.forsaken",
    "Il2CppQuantum.Deterministic",
    "Il2CppQuantum.Engine",
    "UnityEngine.CoreModule",
};

foreach (string assembly in inspectedAssemblies)
{
    string dllPath = Path.Combine(referencesDir, assembly + ".dll");
    using var stream = File.OpenRead(dllPath);
    using var pe = new PEReader(stream);
    var reader = pe.GetMetadataReader();

    foreach (var th in reader.TypeDefinitions)
    {
        var type = reader.GetTypeDefinition(th);
        string typeName = provider.GetTypeFromDefinition(reader, th, 0);

        foreach (var mh in type.GetMethods())
        {
            var method = reader.GetMethodDefinition(mh);
            var sig = method.DecodeSignature(provider, (object)null);
            methods.Add((
                assembly,
                typeName,
                reader.GetString(method.Name),
                sig.ReturnType,
                sig.ParameterTypes.ToArray(),
                method.Attributes.HasFlag(MethodAttributes.Static)));
        }

        if (assembly == "Il2Cppmoon.quantum.forsaken" && typeName == "Il2CppQuantum.DestroyResult")
        {
            foreach (var fh in type.GetFields())
            {
                if (fh.IsNil) continue;
                var fd = reader.GetFieldDefinition(fh);
                if (!fd.Attributes.HasFlag(FieldAttributes.Literal)) continue;
                var ch = fd.GetDefaultValue();
                if (ch.IsNil) continue;
                var c = reader.GetConstant(ch);
                var br = reader.GetBlobReader(c.Value);
                long val = c.TypeCode switch
                {
                    ConstantTypeCode.SByte => br.ReadSByte(),
                    ConstantTypeCode.Byte => br.ReadByte(),
                    ConstantTypeCode.Int16 => br.ReadInt16(),
                    ConstantTypeCode.UInt16 => br.ReadUInt16(),
                    ConstantTypeCode.Int32 => br.ReadInt32(),
                    ConstantTypeCode.UInt32 => br.ReadUInt32(),
                    ConstantTypeCode.Int64 => br.ReadInt64(),
                    ConstantTypeCode.UInt64 => unchecked((long)br.ReadUInt64()),
                    _ => long.MinValue,
                };
                if (val != long.MinValue)
                    destroyResultValues[reader.GetString(fd.Name)] = val;
            }
        }
    }
}

int checks = 0;
int failures = 0;

void Check(bool ok, string message)
{
    checks++;
    Console.WriteLine((ok ? "PASS: " : "FAIL: ") + message);
    if (!ok) failures++;
}

int CountMethod(string assembly, string type, string method, string returnType, string[] parameters, bool isStatic) =>
    methods.Count(m =>
        m.Assembly == assembly &&
        m.Type == type &&
        m.Method == method &&
        m.Return == returnType &&
        m.IsStatic == isStatic &&
        m.Args.SequenceEqual(parameters));

// 1. Negative self-checks (ensure broken signatures and banned methods are caught).
Check(
    CountMethod("Il2Cpp__forsaken", "Il2CppMoon.Forsaken.FastTravelMenuScreen", "Teleport", "Void", new[] { "System.Int32" }, false) == 0,
    "negative gate rejects invalid FastTravelMenuScreen.Teleport(Int32)");
Check(
    CountMethod("Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.SpawningAPI", "SpawnEntity", "Il2CppQuantum.EntityRef", new[] { "Il2CppQuantum.Frame" }, true) == 0,
    "negative gate rejects truncated SpawningAPI.SpawnEntity");

// 2. Verify all planned Harmony hook targets exist uniquely in vendor/generated.
foreach (var spec in TestRoomHookPlan.Hooks)
{
    int count = CountMethod(spec.Assembly, spec.Type, spec.Method, spec.ReturnType, spec.Args, spec.IsStatic);
    Check(count == 1, $"hook target {spec.Type}.{spec.Method}({string.Join(", ", spec.Args)}) -> {spec.ReturnType} [static={spec.IsStatic}] unique (count={count})");
}

// 3. Verify all critical IL2CPP API dependencies match vendor/generated.
foreach (var dep in TestRoomHookPlan.ApiDependencies)
{
    int count = CountMethod(dep.Assembly, dep.Type, dep.Method, dep.ReturnType, dep.Args, dep.IsStatic);
    Check(count == 1, $"API dependency {dep.Type}.{dep.Method}({string.Join(", ", dep.Args)}) -> {dep.ReturnType} [static={dep.IsStatic}] unique (count={count})");
}

// 4. Inspect built NRFWTestRoom.dll PE metadata without loading it.
using (var pluginStream = File.OpenRead(pluginPath))
using (var pluginPe = new PEReader(pluginStream))
{
    var plugin = pluginPe.GetMetadataReader();
    var asmDef = plugin.GetAssemblyDefinition();
    string asmName = plugin.GetString(asmDef.Name);
    Check(asmName == "NRFWTestRoom", "built AssemblyName == NRFWTestRoom (actual=" + asmName + ")");

    // Check NrfwLine=excavation metadata attribute
    bool hasExcavationLineMeta = false;
    foreach (var cah in asmDef.GetCustomAttributes())
    {
        var ca = plugin.GetCustomAttribute(cah);
        if (ca.Constructor.Kind == HandleKind.MemberReference)
        {
            var mr = plugin.GetMemberReference((MemberReferenceHandle)ca.Constructor);
            if (mr.Parent.Kind == HandleKind.TypeReference)
            {
                string attrType = provider.GetTypeFromReference(plugin, (TypeReferenceHandle)mr.Parent, 0);
                if (attrType == "System.Reflection.AssemblyMetadataAttribute")
                {
                    var br = plugin.GetBlobReader(ca.Value);
                    if (br.Length >= 4 && br.ReadUInt16() == 1)
                    {
                        string k = br.ReadSerializedString();
                        string v = br.ReadSerializedString();
                        if (k == "NrfwLine" && v == "excavation")
                            hasExcavationLineMeta = true;
                    }
                }
            }
        }
    }
    Check(hasExcavationLineMeta, "built plugin declares AssemblyMetadata(NrfwLine=excavation)");

    bool refsImgui = false;
    bool refsCrypto = false;
    bool refsCoupledMods = false;
    bool refsUiElements = false;
    foreach (var rh in plugin.AssemblyReferences)
    {
        string refName = plugin.GetString(plugin.GetAssemblyReference(rh).Name);
        if (refName.Contains("IMGUIModule", StringComparison.OrdinalIgnoreCase)) refsImgui = true;
        if (refName.Contains("UIElementsModule", StringComparison.OrdinalIgnoreCase)) refsUiElements = true;
        if (refName.Contains("Cryptography", StringComparison.OrdinalIgnoreCase)) refsCrypto = true;
        if (refName.Contains("CrucibleUnlock", StringComparison.OrdinalIgnoreCase) ||
            refName.Contains("Necromancy", StringComparison.OrdinalIgnoreCase) ||
            refName.Contains("WingedMother", StringComparison.OrdinalIgnoreCase) ||
            refName.Contains("SandboxTools", StringComparison.OrdinalIgnoreCase))
            refsCoupledMods = true;
    }
    Check(!refsImgui, "built plugin has zero UnityEngine.IMGUIModule dependency (uGUI-only)");
    Check(!refsUiElements, "built plugin has zero UnityEngine.UIElementsModule dependency");
    Check(!refsCrypto, "built plugin has zero Cryptography/file-hashing dependency");
    Check(!refsCoupledMods, "built plugin is standalone (zero cross-plugin DLL dependency)");

    // Scan MemberReferences for banned APIs / P0 regressions
    bool callsSetEnabledProp = false;
    bool refsRecentEventsLog = false;
    bool callsBoxedHealthCtor = false;
    bool callsBoxedStaminaCtor = false;
    foreach (var mrh in plugin.MemberReferences)
    {
        var mr = plugin.GetMemberReference(mrh);
        string memberName = plugin.GetString(mr.Name);
        string parentType = mr.Parent.Kind == HandleKind.TypeReference
            ? provider.GetTypeFromReference(plugin, (TypeReferenceHandle)mr.Parent, 0)
            : "";

        if (parentType == "Il2CppQuantum.PhysicsFlagsComponent" && memberName == "set_Enabled")
            callsSetEnabledProp = true;
        if (parentType == "Il2CppQuantum.RecentEventsLog")
            refsRecentEventsLog = true;
        if (parentType == "Il2CppQuantum.HealthComponent" && memberName == ".ctor")
            callsBoxedHealthCtor = true;
        if (parentType == "Il2CppQuantum.StaminaComponent" && memberName == ".ctor")
            callsBoxedStaminaCtor = true;
    }
    Check(!callsSetEnabledProp, "never calls stripped PhysicsFlagsComponent.set_Enabled");
    Check(!refsRecentEventsLog, "never hooks or references RecentEventsLog (avoids WingedMother detour conflict)");
    Check(!callsBoxedHealthCtor, "never calls boxed HealthComponent..ctor(IntPtr) on raw native pointers");
    Check(!callsBoxedStaminaCtor, "never calls boxed StaminaComponent..ctor(IntPtr) on raw native pointers");

    // Verify all Harmony callbacks exist with exact signatures on declared owners
    var typeByName = new Dictionary<string, TypeDefinitionHandle>(StringComparer.Ordinal);
    foreach (var th in plugin.TypeDefinitions)
    {
        typeByName[provider.GetTypeFromDefinition(plugin, th, 0)] = th;
    }

    // Validate explicit required Harmony callback contracts (parameter names, types, multiplicity, by-ref, return type, R21-P2-04).
    bool completeOk = TestRoomHookPlan.ValidateHookContractCompleteness(
        TestRoomHookPlan.Hooks,
        TestRoomHookPlan.CallbackContracts,
        out string completeFail);
    Check(completeOk, $"hook-to-contract 1-to-1 completeness ({(completeOk ? "ok" : completeFail)})");

    foreach (var contract in TestRoomHookPlan.CallbackContracts)
    {
        Check(typeByName.TryGetValue(contract.OwnerType, out var ownerHandle), $"contract owner type exists: {contract.OwnerType}");
        if (ownerHandle.IsNil) continue;

        var ownerTd = plugin.GetTypeDefinition(ownerHandle);
        var matches = ownerTd.GetMethods()
            .Select(mh => plugin.GetMethodDefinition(mh))
            .Where(m => plugin.GetString(m.Name) == contract.CallbackName)
            .ToList();
        Check(matches.Count == 1, $"callback {contract.OwnerType}.{contract.CallbackName} exists uniquely");
        if (matches.Count != 1) continue;

        var cb = matches[0];
        Check(cb.Attributes.HasFlag(MethodAttributes.Static), $"callback {contract.CallbackName} is static");
        var sig = cb.DecodeSignature(provider, (object)null);
        var paramPairs = new List<(string Name, string Type)>();
        foreach (var ph in cb.GetParameters())
        {
            var param = plugin.GetParameter(ph);
            if (param.SequenceNumber == 0) continue;
            string pname = plugin.GetString(param.Name);
            string actual = sig.ParameterTypes[param.SequenceNumber - 1];
            paramPairs.Add((pname, actual));
        }

        bool contractOk = TestRoomHookPlan.ValidateCallbackContract(contract, sig.ReturnType, paramPairs, out string contractFail);
        Check(contractOk, $"callback contract {contract.OwnerType}.{contract.CallbackName} ({(contractOk ? "ok" : contractFail)})");
    }

    // R22-T12: Negative completeness fixtures verifying missing/orphan/role-mismatched hook contracts fail.
    var subsetContracts = TestRoomHookPlan.CallbackContracts.Take(TestRoomHookPlan.CallbackContracts.Length - 1).ToArray();
    Check(
        !TestRoomHookPlan.ValidateHookContractCompleteness(TestRoomHookPlan.Hooks, subsetContracts, out _),
        "negative completeness rejects hook missing CallbackContract (R22-T12)");
    var withOrphanContract = TestRoomHookPlan.CallbackContracts
        .Append(new TestRoomCallbackContract("TestRoom.TestRoomSimulation", "NonExistentCallback", isPrefix: false, "Void", Array.Empty<TestRoomCallbackParamSpec>()))
        .ToArray();
    Check(
        !TestRoomHookPlan.ValidateHookContractCompleteness(TestRoomHookPlan.Hooks, withOrphanContract, out _),
        "negative completeness rejects orphan CallbackContract with no HookSpec (R22-T12)");
    var wrongRoleContracts = TestRoomHookPlan.CallbackContracts
        .Select(c => c.CallbackName == "AfterCreateSystems"
            ? new TestRoomCallbackContract(c.OwnerType, c.CallbackName, isPrefix: true, c.ReturnType, c.RequiredParams)
            : c)
        .ToArray();
    Check(
        !TestRoomHookPlan.ValidateHookContractCompleteness(TestRoomHookPlan.Hooks, wrongRoleContracts, out _),
        "negative completeness rejects prefix/postfix role mismatch (R22-T12)");
    var duplicateConsumerHooks = TestRoomHookPlan.Hooks
        .Append(TestRoomHookPlan.Hooks[0])
        .ToArray();
    Check(
        !TestRoomHookPlan.ValidateHookContractCompleteness(duplicateConsumerHooks, TestRoomHookPlan.CallbackContracts, out _),
        "negative completeness rejects two hooks consuming the same CallbackContract (R23-T17)");

    // R21-T16: Negative contract fixtures verifying missing/duplicate/non-byref/parameterless interceptors are rejected.
    var saveContract = TestRoomHookPlan.CallbackContracts.First(c => c.CallbackName == "BeforeStoreEntitySaveData");
    var createSystemsContract = TestRoomHookPlan.CallbackContracts.First(c => c.CallbackName == "AfterCreateSystems");
    Check(
        !TestRoomHookPlan.ValidateCallbackContract(
            saveContract,
            "System.Boolean",
            new[] { ("__0", "Il2CppQuantum.Frame"), ("__2", "Il2CppQuantum.AssetGuid") },
            out _),
        "negative contract rejects missing save entity arg (__1)");
    Check(
        !TestRoomHookPlan.ValidateCallbackContract(
            saveContract,
            "System.Boolean",
            new[] { ("__1", "Il2CppQuantum.EntityRef"), ("__2", "Il2CppQuantum.AssetGuid") },
            out _),
        "negative contract rejects missing frame arg (__0)");
    Check(
        !TestRoomHookPlan.ValidateCallbackContract(
            saveContract,
            "System.Boolean",
            new[] { ("__0", "Il2CppQuantum.Frame"), ("__0", "Il2CppQuantum.EntityRef"), ("__2", "Il2CppQuantum.AssetGuid") },
            out _),
        "negative contract rejects duplicate indexed args");
    Check(
        !TestRoomHookPlan.ValidateCallbackContract(
            createSystemsContract,
            "Void",
            new[] { ("__result", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<Il2CppQuantum.SystemBase>") },
            out _),
        "negative contract rejects wrong __result by-ref modifier");
    Check(
        !TestRoomHookPlan.ValidateCallbackContract(
            saveContract,
            "System.Boolean",
            Array.Empty<(string, string)>(),
            out _),
        "negative contract rejects parameterless Boolean interceptor");

    // Verify interceptor prefixes return System.Boolean specifically, never Void
    foreach (var spec in TestRoomHookPlan.Hooks)
    {
        if (spec.Prefix is "BeforeUpdateWhisperPreview" or "BeforeTeleport" or "BeforeStoreEntitySaveData")
        {
            var ownerTd = plugin.GetTypeDefinition(typeByName[spec.OwnerType]);
            var cb = ownerTd.GetMethods().Select(mh => plugin.GetMethodDefinition(mh)).First(m => plugin.GetString(m.Name) == spec.Prefix);
            var sig = cb.DecodeSignature(provider, (object)null);
            Check(sig.ReturnType == "System.Boolean", $"interceptor prefix {spec.Prefix} strictly returns System.Boolean");
        }
    }

    // Verify plugin never calls generic GameObject.AddComponent<T>() directly (P2-01; must use UguiCanvasHelper.AddComp<T>(go))
    bool callsGenericAddComponent = false;
    int methodSpecCount = plugin.GetTableRowCount(TableIndex.MethodSpec);
    for (int row = 1; row <= methodSpecCount; row++)
    {
        var ms = plugin.GetMethodSpecification(MetadataTokens.MethodSpecificationHandle(row));
        if (ms.Method.Kind == HandleKind.MemberReference)
        {
            var mr = plugin.GetMemberReference((MemberReferenceHandle)ms.Method);
            string memberName = plugin.GetString(mr.Name);
            string parentType = mr.Parent.Kind == HandleKind.TypeReference
                ? provider.GetTypeFromReference(plugin, (TypeReferenceHandle)mr.Parent, 0)
                : "";
            if (parentType == "UnityEngine.GameObject" && memberName == "AddComponent")
                callsGenericAddComponent = true;
        }
    }
    Check(!callsGenericAddComponent, "never uses generic UnityEngine.GameObject.AddComponent<T>() on IL2CPP objects (uses UguiCanvasHelper.AddComp<T>)");

    // Verify TestRoomMod.InstallHooks calls Patch() with the EXACT 1:1 target+prefix+postfix tuples from TestRoomHookPlan.Hooks (decoded CIL instructions, R2-P1-09)
    bool hasModType = typeByName.TryGetValue("TestRoom.TestRoomMod", out var modHandle);
    Check(hasModType, "TestRoom.TestRoomMod type exists in compiled assembly");
    if (hasModType)
    {
        var modTd = plugin.GetTypeDefinition(modHandle);
        var installHandles = modTd.GetMethods()
            .Where(mh => plugin.GetString(plugin.GetMethodDefinition(mh).Name) == "InstallHooks")
            .ToList();
        Check(installHandles.Count == 1, $"TestRoomMod.InstallHooks exists uniquely (count={installHandles.Count})");
        if (installHandles.Count == 1)
        {
            var install = plugin.GetMethodDefinition(installHandles[0]);
            Check(install.RelativeVirtualAddress != 0, "TestRoomMod.InstallHooks has non-zero IL body RVA");
            if (install.RelativeVirtualAddress != 0)
        {
            var body = pluginPe.GetMethodBody(install.RelativeVirtualAddress);
            var il = body.GetILBytes();
            var ldtokenOperandOffsets = new List<int>();
            var decodedCalls = DecodeInstallHookPatches(plugin, il, provider, ldtokenOperandOffsets);
            Check(decodedCalls.Count == TestRoomHookPlan.Hooks.Length,
                $"InstallHooks decoded Patch() call count ({decodedCalls.Count}) == planned hooks ({TestRoomHookPlan.Hooks.Length})");

            static string ExpectedHarmonyField(TestRoom.TestRoomHookSpec s) =>
                (s.Type == "Il2CppQuantum.GameSaveData" && s.Method == "StoreEntitySaveData")
                    ? "_harmonySaveGuard"
                    : "_harmonyGameplay";

            // Negative self-tests for 7-tuple CIL matcher (Harmony field, target, method, overload Type[], owner, prefix, postfix).
            var firstSpec = TestRoomHookPlan.Hooks[0];
            var saveSpec = TestRoomHookPlan.Hooks[TestRoomHookPlan.Hooks.Length - 1];
            Check(!MatchesHookTuple(decodedCalls, "_harmonyGameplay", saveSpec.Type, saveSpec.Method, saveSpec.Args, saveSpec.OwnerType, saveSpec.Prefix, "<null>"),
                "negative decoder check rejects wrong Harmony instance (_harmonyGameplay on StoreEntitySaveData)");
            Check(!MatchesHookTuple(decodedCalls, ExpectedHarmonyField(firstSpec), firstSpec.Type, firstSpec.Method, firstSpec.Args, "TestRoom.WrongOwner", firstSpec.Prefix, firstSpec.Postfix),
                "negative decoder check rejects mismatched Hook OwnerType");
            Check(!MatchesHookTuple(decodedCalls, ExpectedHarmonyField(firstSpec), "Il2CppMoon.Forsaken.WrongScreen", firstSpec.Method, firstSpec.Args, firstSpec.OwnerType, firstSpec.Prefix, firstSpec.Postfix),
                "negative decoder check rejects mismatched TargetType");
            Check(!MatchesHookTuple(decodedCalls, ExpectedHarmonyField(firstSpec), firstSpec.Type, firstSpec.Method, new[] { "System.Int32" }, firstSpec.OwnerType, firstSpec.Prefix, firstSpec.Postfix),
                "negative decoder check rejects mismatched OverloadArgs[]");
            Check(!MatchesHookTuple(decodedCalls, ExpectedHarmonyField(firstSpec), firstSpec.Type, firstSpec.Method, firstSpec.Args, firstSpec.OwnerType, "WrongPrefix", firstSpec.Postfix),
                "negative decoder check rejects mismatched Prefix");

            // Instruction-boundary compiled-IL mutation negative fixture: mutate first decoded ldtoken operand using a distinct Type token;
            // verify Hooks[0] fails to match while Hooks[1..N-1] remain unaffected.
            byte[] mutatedIl = (byte[])il.Clone();
            int firstTok = ldtokenOperandOffsets.Count > 0 ? BitConverter.ToInt32(il, ldtokenOperandOffsets[0]) : 0;
            int replacementTok = 0;
            for (int i = ldtokenOperandOffsets.Count - 1; i >= 1; i--)
            {
                int candidate = BitConverter.ToInt32(il, ldtokenOperandOffsets[i]);
                if (candidate != firstTok)
                {
                    replacementTok = candidate;
                    break;
                }
            }
            if (ldtokenOperandOffsets.Count > 0 && replacementTok != 0)
            {
                Array.Copy(BitConverter.GetBytes(replacementTok), 0, mutatedIl, ldtokenOperandOffsets[0], 4);
                var mutatedDecoded = DecodeInstallHookPatches(plugin, mutatedIl, provider);
                Check(!MatchesHookTuple(mutatedDecoded, ExpectedHarmonyField(firstSpec), firstSpec.Type, firstSpec.Method, firstSpec.Args, firstSpec.OwnerType, firstSpec.Prefix, firstSpec.Postfix),
                    "negative decoder check rejects instruction-decoded mutated first ldtoken operand");
                bool restPreserved = true;
                for (int i = 1; i < TestRoomHookPlan.Hooks.Length; i++)
                {
                    var sp = TestRoomHookPlan.Hooks[i];
                    string expPre = string.IsNullOrEmpty(sp.Prefix) ? "<null>" : sp.Prefix;
                    string expPost = string.IsNullOrEmpty(sp.Postfix) ? "<null>" : sp.Postfix;
                    if (!MatchesHookTuple(mutatedDecoded, ExpectedHarmonyField(sp), sp.Type, sp.Method, sp.Args, sp.OwnerType, expPre, expPost))
                        restPreserved = false;
                }
                Check(restPreserved, "instruction-decoded mutated first ldtoken preserves all remaining 6 hook 7-tuple mappings");
            }
            else
            {
                Check(false, "negative decoder check found distinct instruction-decoded ldtoken Type operands");
            }

            foreach (var spec in TestRoomHookPlan.Hooks)
            {
                string expectedHarmony = ExpectedHarmonyField(spec);
                string expectedPrefix = string.IsNullOrEmpty(spec.Prefix) ? "<null>" : spec.Prefix;
                string expectedPostfix = string.IsNullOrEmpty(spec.Postfix) ? "<null>" : spec.Postfix;
                bool matched = MatchesHookTuple(decodedCalls, expectedHarmony, spec.Type, spec.Method, spec.Args, spec.OwnerType, expectedPrefix, expectedPostfix);
                Check(matched, $"InstallHooks 7-tuple [{expectedHarmony}] matches {spec.Type}.{spec.Method}({string.Join(", ", spec.Args)}) -> {spec.OwnerType}.({expectedPrefix}, {expectedPostfix})");
            }
        }
        }
    }

    // Verify ExcavationModeGate & FrameWriteGate exist + T-162 NoInlining on UpdateTimeScaleSafety
    Check(typeByName.ContainsKey("Nrfw.ExcavationModeGate"), "ExcavationModeGate compiled into plugin");
    Check(typeByName.ContainsKey("Nrfw.FrameWriteGate"), "FrameWriteGate compiled into plugin");
    Check(typeByName.ContainsKey("Nrfw.Ui.UguiCanvasHelper"), "UguiCanvasHelper compiled into plugin");

    if (typeByName.TryGetValue("TestRoom.TestRoomViews", out var viewsHandle))
    {
        var viewsTd = plugin.GetTypeDefinition(viewsHandle);
        var safety = viewsTd.GetMethods()
            .Select(mh => plugin.GetMethodDefinition(mh))
            .FirstOrDefault(m => plugin.GetString(m.Name) == "UpdateTimeScaleSafety");
        Check(safety.ImplAttributes.HasFlag(MethodImplAttributes.NoInlining), "TestRoomViews.UpdateTimeScaleSafety has MethodImplOptions.NoInlining (T-162)");
    }
    else
    {
        Check(false, "TestRoom.TestRoomViews type missing");
    }

    // R6-P2-03: Certify exact numeric enum literals for Il2CppQuantum.DestroyResult against metadata blobs.
    Check(destroyResultValues.TryGetValue("EntityDoesNotExist", out long dr0) && dr0 == 0,
        $"Il2CppQuantum.DestroyResult.EntityDoesNotExist literal == 0 (actual={(destroyResultValues.TryGetValue("EntityDoesNotExist", out var a0) ? a0.ToString() : "missing")})");
    Check(destroyResultValues.TryGetValue("DestructionAlreadyPending", out long dr1) && dr1 == 1,
        $"Il2CppQuantum.DestroyResult.DestructionAlreadyPending literal == 1 (actual={(destroyResultValues.TryGetValue("DestructionAlreadyPending", out var a1) ? a1.ToString() : "missing")})");
    Check(destroyResultValues.TryGetValue("DestructionQueued", out long dr2) && dr2 == 2,
        $"Il2CppQuantum.DestroyResult.DestructionQueued literal == 2 (actual={(destroyResultValues.TryGetValue("DestructionQueued", out var a2) ? a2.ToString() : "missing")})");
}

Console.WriteLine($"TestRoomHookAudit summary: {checks} checks, {failures} failures.");
return failures == 0 ? 0 : 1;

static bool MatchesHookTuple(
    List<(string HarmonyField, string TargetType, string TargetMethod, string[] OverloadArgs, string OwnerType, string PrefixName, string PostfixName)> decodedCalls,
    string harmonyField,
    string targetType,
    string targetMethod,
    string[] overloadArgs,
    string ownerType,
    string prefixName,
    string postfixName)
{
    return decodedCalls.Any(c =>
        c.HarmonyField == harmonyField &&
        c.TargetType == targetType &&
        c.TargetMethod == targetMethod &&
        c.OverloadArgs.SequenceEqual(overloadArgs ?? Array.Empty<string>()) &&
        c.OwnerType == ownerType &&
        c.PrefixName == prefixName &&
        c.PostfixName == postfixName);
}

static List<(string HarmonyField, string TargetType, string TargetMethod, string[] OverloadArgs, string OwnerType, string PrefixName, string PostfixName)> DecodeInstallHookPatches(
    MetadataReader reader,
    byte[] il,
    SignatureNameProvider prov,
    List<int> ldtokenOperandOffsets = null)
{
    var results = new List<(string, string, string, string[], string, string, string)>();
    var stack = new List<DecodedCilStackVal>();
    int pos = 0;

    void Push(DecodedCilStackVal v) => stack.Add(v);
    void PushTag(string tag, int intVal = 0) => stack.Add(new DecodedCilStackVal(tag, intVal));
    void Pop(int count)
    {
        for (int i = 0; i < count && stack.Count > 0; i++)
            stack.RemoveAt(stack.Count - 1);
    }

    while (pos < il.Length)
    {
        byte op = il[pos++];
        if (op == 0xFE)
        {
            if (pos >= il.Length) break;
            byte op2 = il[pos++];
            switch (op2)
            {
                case 0x09: case 0x0A: // FE 09 ldarg, FE 0A ldarga (2-byte var, push)
                    pos += 2;
                    PushTag("<arg>");
                    break;
                case 0x0C: case 0x0D: // FE 0C ldloc, FE 0D ldloca (2-byte var, push)
                    pos += 2;
                    PushTag("<loc>");
                    break;
                case 0x0B: case 0x0E: // FE 0B starg, FE 0E stloc (2-byte var, pop)
                    pos += 2;
                    Pop(1);
                    break;
                case 0x06: case 0x07: // ldftn, ldvirtftn
                    pos += 4;
                    PushTag("<fnptr>");
                    break;
                case 0x12: // unaligned. (1-byte alignment)
                    pos += 1;
                    break;
                case 0x15: case 0x16: case 0x1C: // initobj, constrained., sizeof (4-byte token)
                    pos += 4;
                    if (op2 == 0x15) Pop(1);
                    else if (op2 == 0x1C) PushTag("<int>");
                    break;
                case 0x01: case 0x02: case 0x03: case 0x04: case 0x05: // ceq..clt.un
                    Pop(2);
                    PushTag("<int>");
                    break;
            }
            continue;
        }

        if (op == 0x72 && pos + 4 <= il.Length) // ldstr
        {
            int tok = BitConverter.ToInt32(il, pos);
            pos += 4;
            string s = (tok & 0xFF000000) == 0x70000000
                ? reader.GetUserString(MetadataTokens.UserStringHandle(tok & 0x00FFFFFF))
                : "<str>";
            PushTag("str:" + s);
            continue;
        }

        if (op == 0xD0 && pos + 4 <= il.Length) // ldtoken
        {
            int operandOffset = pos;
            int tok = BitConverter.ToInt32(il, pos);
            pos += 4;
            var handle = MetadataTokens.EntityHandle(tok);
            if (ldtokenOperandOffsets != null && (handle.Kind == HandleKind.TypeDefinition || handle.Kind == HandleKind.TypeReference))
                ldtokenOperandOffsets.Add(operandOffset);
            PushTag("type:" + ResolveTypeToken(reader, tok, prov));
            continue;
        }

        if (op == 0x14) // ldnull
        {
            PushTag("null");
            continue;
        }

        if (op == 0x25) // dup
        {
            Push(stack.Count > 0 ? stack[stack.Count - 1] : new DecodedCilStackVal("<dup>"));
            continue;
        }

        if (op == 0x26) // pop
        {
            Pop(1);
            continue;
        }

        if ((op >= 0x02 && op <= 0x09) || op == 0x0E || op == 0x0F || op == 0x11 || op == 0x12) // ldarg* / ldloc*
        {
            pos += GetSingleByteOperandLength(op);
            PushTag("<val>");
            continue;
        }

        if ((op >= 0x0A && op <= 0x0D) || op == 0x10 || op == 0x13) // starg* / stloc*
        {
            pos += GetSingleByteOperandLength(op);
            Pop(1);
            continue;
        }

        if (op >= 0x15 && op <= 0x23) // ldc.*
        {
            int intVal = 0;
            if (op >= 0x16 && op <= 0x1E) intVal = op - 0x16;
            else if (op == 0x15) intVal = -1;
            else if (op == 0x1F && pos + 1 <= il.Length) intVal = (sbyte)il[pos];
            else if (op == 0x20 && pos + 4 <= il.Length) intVal = BitConverter.ToInt32(il, pos);
            pos += GetSingleByteOperandLength(op);
            PushTag("<num>", intVal);
            continue;
        }

        if (op == 0x7E && pos + 4 <= il.Length) // ldsfld
        {
            int tok = BitConverter.ToInt32(il, pos);
            pos += 4;
            PushTag("field:" + ResolveFieldName(reader, tok));
            continue;
        }

        if (op == 0x80 && pos + 4 <= il.Length) // stsfld
        {
            pos += 4;
            Pop(1);
            continue;
        }

        if (op == 0x8D && pos + 4 <= il.Length) // newarr
        {
            pos += 4;
            int len = stack.Count > 0 ? Math.Max(0, stack[stack.Count - 1].IntVal) : 0;
            Pop(1);
            var list = new List<string>(len);
            for (int i = 0; i < len; i++) list.Add("<unset>");
            Push(new DecodedCilStackVal("<arr>", len, list));
            continue;
        }

        if (op == 0xA2) // stelem.ref
        {
            if (stack.Count >= 3)
            {
                int n = stack.Count;
                var arr = stack[n - 3];
                int idx = stack[n - 2].IntVal;
                string elem = StripPrefix(stack[n - 1].Tag, "type:");
                if (arr.ArrayElements != null && idx >= 0 && idx < arr.ArrayElements.Count)
                    arr.ArrayElements[idx] = elem;
            }
            Pop(3);
            continue;
        }

        if (op == 0x73 && pos + 4 <= il.Length) // newobj (consumes RequiredParameterCount ONLY, never IsInstance receiver)
        {
            int tok = BitConverter.ToInt32(il, pos);
            pos += 4;
            var (_, _, paramCount, _, _) = ResolveCalledMethodInfo(reader, tok, prov);
            Pop(paramCount);
            PushTag("<obj>");
            continue;
        }

        if ((op == 0x28 || op == 0x6F) && pos + 4 <= il.Length) // call / callvirt
        {
            int tok = BitConverter.ToInt32(il, pos);
            pos += 4;
            var (declType, calledName, paramCount, hasReturn, isInstance) = ResolveCalledMethodInfo(reader, tok, prov);
            if (calledName == "GetTypeFromHandle" && stack.Count >= 1)
            {
                continue;
            }
            if (declType == "TestRoom.TestRoomMod" && calledName == "Patch" && stack.Count >= 7)
            {
                int n = stack.Count;
                string harmonyField = StripPrefix(stack[n - 7].Tag, "field:");
                string targetType = StripPrefix(stack[n - 6].Tag, "type:");
                string targetMethod = StripPrefix(stack[n - 5].Tag, "str:");
                string[] overloadArgs = stack[n - 4].ArrayElements?.ToArray() ?? Array.Empty<string>();
                string ownerType = StripPrefix(stack[n - 3].Tag, "type:");
                string prefixName = stack[n - 2].Tag == "null" ? "<null>" : StripPrefix(stack[n - 2].Tag, "str:");
                string postfixName = stack[n - 1].Tag == "null" ? "<null>" : StripPrefix(stack[n - 1].Tag, "str:");
                results.Add((harmonyField, targetType, targetMethod, overloadArgs, ownerType, prefixName, postfixName));
            }
            Pop(paramCount + (isInstance ? 1 : 0));
            if (hasReturn) PushTag("<ret>");
            continue;
        }

        if (op == 0x45 && pos + 4 <= il.Length) // switch
        {
            int count = BitConverter.ToInt32(il, pos);
            pos += 4 + Math.Max(0, count) * 4;
            Pop(1);
            continue;
        }

        pos += GetSingleByteOperandLength(op);
    }
    return results;

    static string StripPrefix(string val, string prefix) =>
        val.StartsWith(prefix, StringComparison.Ordinal) ? val.Substring(prefix.Length) : val;

    static string ResolveTypeToken(MetadataReader r, int token, SignatureNameProvider p)
    {
        var handle = MetadataTokens.EntityHandle(token);
        return handle.Kind switch
        {
            HandleKind.TypeDefinition => p.GetTypeFromDefinition(r, (TypeDefinitionHandle)handle, 0),
            HandleKind.TypeReference => p.GetTypeFromReference(r, (TypeReferenceHandle)handle, 0),
            HandleKind.TypeSpecification => p.GetTypeFromSpecification(r, null, (TypeSpecificationHandle)handle, 0),
            _ => "<unknown-type>",
        };
    }

    static string ResolveFieldName(MetadataReader r, int token)
    {
        var handle = MetadataTokens.EntityHandle(token);
        if (handle.Kind == HandleKind.FieldDefinition)
            return r.GetString(r.GetFieldDefinition((FieldDefinitionHandle)handle).Name);
        if (handle.Kind == HandleKind.MemberReference)
            return r.GetString(r.GetMemberReference((MemberReferenceHandle)handle).Name);
        return "<sfld>";
    }

    static (string DeclaringType, string Name, int ParamCount, bool HasReturn, bool IsInstance) ResolveCalledMethodInfo(MetadataReader r, int token, SignatureNameProvider p)
    {
        var handle = MetadataTokens.EntityHandle(token);
        if (handle.Kind == HandleKind.MethodDefinition)
        {
            var md = r.GetMethodDefinition((MethodDefinitionHandle)handle);
            var sig = md.DecodeSignature(p, (object)null);
            string dt = !md.GetDeclaringType().IsNil ? p.GetTypeFromDefinition(r, md.GetDeclaringType(), 0) : "";
            return (dt, r.GetString(md.Name), sig.RequiredParameterCount, sig.ReturnType != "Void", sig.Header.IsInstance);
        }
        if (handle.Kind == HandleKind.MemberReference)
        {
            var mr = r.GetMemberReference((MemberReferenceHandle)handle);
            if (mr.GetKind() == MemberReferenceKind.Method)
            {
                var sig = mr.DecodeMethodSignature(p, (object)null);
                string dt = mr.Parent.Kind switch
                {
                    HandleKind.TypeDefinition => p.GetTypeFromDefinition(r, (TypeDefinitionHandle)mr.Parent, 0),
                    HandleKind.TypeReference => p.GetTypeFromReference(r, (TypeReferenceHandle)mr.Parent, 0),
                    HandleKind.TypeSpecification => p.GetTypeFromSpecification(r, null, (TypeSpecificationHandle)mr.Parent, 0),
                    _ => "",
                };
                return (dt, r.GetString(mr.Name), sig.RequiredParameterCount, sig.ReturnType != "Void", sig.Header.IsInstance);
            }
        }
        return ("", "", 0, false, false);
    }

    // Verified ECMA-335 single-byte operand lengths (R4+R5 audit fixes: 0x2C/0x2D=1, 0xDD=4, 0x6D/0x7A=0, 0x79/0x80/0x8F=4).
    static int GetSingleByteOperandLength(byte opcode) => opcode switch
    {
        0x0E or 0x0F or 0x10 or 0x11 or 0x12 or 0x13 => 1, // ldarg.s..stloc.s
        0x1F or 0x2B or 0x2C or 0x2D or >= 0x2E and <= 0x37 or 0xDE => 1, // ldc.i4.s / br.s..blt.un.s / leave.s
        0x20 or 0x22 or >= 0x38 and <= 0x44 or 0xDD => 4, // ldc.i4 / ldc.r4 / br..blt.un / leave
        0x21 or 0x23 => 8, // ldc.i8 / ldc.r8
        0x27 or 0x28 or 0x29 or 0x6F or >= 0x70 and <= 0x75 or 0x79 or >= 0x7B and <= 0x81 or 0x8C or 0x8D or 0x8F or 0xA3 or 0xA4 or 0xA5 or 0xC2 or 0xC6 or 0xD0 => 4,
        _ => 0,
    };
}

sealed class DecodedCilStackVal
{
    public string Tag;
    public List<string> ArrayElements;
    public int IntVal;

    public DecodedCilStackVal(string tag, int intVal = 0, List<string> arrayElements = null)
    {
        Tag = tag;
        IntVal = intVal;
        ArrayElements = arrayElements;
    }
}

sealed class SignatureNameProvider : ISignatureTypeProvider<string, object>
{
    public string GetArrayType(string elementType, ArrayShape shape) =>
        elementType + "[" + new string(',', shape.Rank - 1) + "]";
    public string GetByReferenceType(string elementType) => elementType + "&";
    public string GetFunctionPointerType(MethodSignature<string> signature) => "fnptr";
    public string GetGenericInstantiation(string genericType, ImmutableArray<string> typeArguments)
    {
        int tick = genericType.IndexOf('`');
        string cleanGeneric = tick >= 0 ? genericType.Substring(0, tick) : genericType;
        return cleanGeneric + "<" + string.Join(", ", typeArguments) + ">";
    }
    public string GetGenericMethodParameter(object genericContext, int index) => "!!" + index;
    public string GetGenericTypeParameter(object genericContext, int index) => "!" + index;
    public string GetModifiedType(string modifier, string unmodifiedType, bool isRequired) => unmodifiedType;
    public string GetPinnedType(string elementType) => elementType;
    public string GetPointerType(string elementType) => elementType + "*";
    public string GetPrimitiveType(PrimitiveTypeCode typeCode) =>
        typeCode == PrimitiveTypeCode.Void ? "Void" : "System." + typeCode;
    public string GetSZArrayType(string elementType) => elementType + "[]";
    public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
    {
        var type = reader.GetTypeDefinition(handle);
        var parent = type.GetDeclaringType();
        if (!parent.IsNil)
            return GetTypeFromDefinition(reader, parent, 0) + "+" + reader.GetString(type.Name);
        string ns = reader.GetString(type.Namespace);
        return string.IsNullOrEmpty(ns) ? reader.GetString(type.Name) : ns + "." + reader.GetString(type.Name);
    }
    public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
    {
        var type = reader.GetTypeReference(handle);
        if (type.ResolutionScope.Kind == HandleKind.TypeReference)
            return GetTypeFromReference(reader, (TypeReferenceHandle)type.ResolutionScope, 0) + "+" + reader.GetString(type.Name);
        string ns = reader.GetString(type.Namespace);
        return string.IsNullOrEmpty(ns) ? reader.GetString(type.Name) : ns + "." + reader.GetString(type.Name);
    }
    public string GetTypeFromSpecification(MetadataReader reader, object genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
        reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
}
