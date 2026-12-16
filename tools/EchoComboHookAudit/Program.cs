using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using EchoCombo;

// Metadata-only PE audit (never loads inspected game or plugin DLLs).
// args: <vendor/generated dir> <built NRFWEchoCombo.dll> <expected version>
internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length != 3 || string.IsNullOrWhiteSpace(args[2]))
        {
            Console.Error.WriteLine("Usage: EchoComboHookAudit <vendor/generated dir> <NRFWEchoCombo.dll> <expected version>");
            return 2;
        }

        string genDir = args[0];
        string modDll = args[1];
        string expectedVersion = args[2];

        var p = new Names();
        var methods = new List<(string Type, string Method, string Return, string[] Args, bool Static)>();
        var layouts = new HashSet<(string Type, string Field, string FieldType, int Offset)>();
        var explicitLayouts = new HashSet<string>();

        const string Q = "Il2CppQuantum.";
        const string FP = "Il2CppPhoton.Deterministic.FP";
        const string FPV3 = "Il2CppPhoton.Deterministic.FPVector3";
        const string FPQ = "Il2CppPhoton.Deterministic.FPQuaternion";

        var requiredFields = new[]
        {
            (Type: Q + "NpcAttachmentComponent", Field: "NpcData", FieldType: Q + "NpcDataRef", Offset: 0x18),
            (Type: Q + "NpcDataRef", Field: "m_index", FieldType: "System.Int32", Offset: 0x0),
            (Type: Q + "AssetGuid", Field: "Value", FieldType: "System.Int64", Offset: 0x0),
            (Type: Q + "AiControllerComponent", Field: "IsDisabled", FieldType: Q + "QBoolean", Offset: 0x14),
            (Type: Q + "AiControllerComponent", Field: "AttackTargetRef", FieldType: Q + "EntityRef", Offset: 0x30),
            // Boss AI lives on PawnComponent.ControllerRef's entity; AiUtils.TryGetAiControllerComponentFromPawn reads offset 0.
            (Type: Q + "PawnComponent", Field: "ControllerRef", FieldType: Q + "EntityRef", Offset: 0x0),
            (Type: Q + "ActionComponent", Field: "CurrentExecutionRequestId", FieldType: Q + "ActionComponent+_CurrentExecutionRequestId_e__FixedBuffer", Offset: 0x14),
            (Type: Q + "ActionComponent+_CurrentExecutionRequestId_e__FixedBuffer", Field: "FixedElementField", FieldType: "System.Int32", Offset: 0),
            (Type: Q + "ActionComponent", Field: "BlockActionExecution", FieldType: Q + "QBoolean", Offset: 0x2C),
            (Type: Q + "DamageResolverComponent", Field: "IgnoreDamage", FieldType: Q + "QBoolean", Offset: 0x0),
            (Type: Q + "TransformComponent", Field: "RawPosition", FieldType: FPV3, Offset: 0x8),
            (Type: Q + "TransformComponent", Field: "RawRotation", FieldType: FPQ, Offset: 0x20),
            (Type: Q + "QBoolean", Field: "Value", FieldType: "System.Int32", Offset: 0x0),
            (Type: Q + "EntityRef", Field: "Raw", FieldType: "System.UInt64", Offset: 0x0),
            (Type: "Il2CppPhoton.Deterministic.FP", Field: "RawValue", FieldType: "System.Int64", Offset: 0x0),
        };
        var fieldLookup = requiredFields.ToLookup(x => x.Type);

        foreach (string asm in new[] { "Il2Cppmoon.quantum.forsaken", "Il2CppQuantum.Deterministic", "Il2CppQuantum.Engine", "Il2Cpp__forsaken", "UnityEngine.CoreModule", "UnityEngine.ParticleSystemModule", "Unity.Addressables", "Unity.ResourceManager" })
        {
            using var fs = File.OpenRead(Path.Combine(genDir, asm + ".dll"));
            using var pe = new PEReader(fs);
            var r = pe.GetMetadataReader();
            foreach (var th in r.TypeDefinitions)
            {
                var td = r.GetTypeDefinition(th);
                string tn = p.GetTypeFromDefinition(r, th, 0);
                if ((td.Attributes & TypeAttributes.LayoutMask) == TypeAttributes.ExplicitLayout)
                    explicitLayouts.Add(tn);
                foreach (var mh in td.GetMethods())
                {
                    var m = r.GetMethodDefinition(mh);
                    var sig = m.DecodeSignature(p, (object)null);
                    methods.Add((tn, r.GetString(m.Name), sig.ReturnType, sig.ParameterTypes.ToArray(), m.Attributes.HasFlag(MethodAttributes.Static)));
                }
                foreach (var req in fieldLookup[tn])
                {
                    foreach (var fh in td.GetFields())
                    {
                        var f = r.GetFieldDefinition(fh);
                        if (r.GetString(f.Name) == req.Field)
                            layouts.Add((tn, req.Field, f.DecodeSignature(p, (object)null), f.GetOffset()));
                    }
                }
            }
        }

        int failures = 0;
        void Check(bool ok, string msg)
        {
            Console.WriteLine((ok ? "PASS: " : "FAIL: ") + msg);
            if (!ok) failures++;
        }

        // 1. Audit all 3 Harmony hooks declared in EchoComboPolicy
        Check(EchoComboPolicy.Hooks.Length == 3, "3 Harmony hooks declared");
        foreach (var h in EchoComboPolicy.Hooks)
        {
            bool match = methods.Any(m =>
                m.Type == h.TypeName && m.Method == h.MethodName && m.Return == h.ReturnType &&
                m.Args.SequenceEqual(h.ParamTypes));
            Check(match, $"Hook signature: {h.TypeName}.{h.MethodName}({string.Join(", ", h.ParamTypes)}) -> {h.ReturnType}");
        }

        // 2. Audit required Quantum component field offsets & explicit layouts
        foreach (var req in requiredFields)
        {
            Check(explicitLayouts.Contains(req.Type), $"ExplicitLayout: {req.Type}");
            Check(layouts.Contains(req), $"Field layout: {req.Type}.{req.Field} ({req.FieldType}) @0x{req.Offset:X}");
        }

        // 3. Audit runtime helper method signatures used by EchoComboMod
        bool HasMethod(string t, string name, string ret, params string[] argsList) =>
            methods.Any(m => m.Type == t && m.Method == name && m.Return == ret && m.Args.SequenceEqual(argsList));

        Check(HasMethod(Q + "Frame", "get_Game", Q + "MoonQuantumGame"), "Frame.Game");
        Check(HasMethod(Q + "MoonQuantumGame", "get_IsOffline", "System.Boolean"), "MoonQuantumGame.IsOffline");
        Check(HasMethod(Q + "ActionComponent", "get_ActionLayerData", Q + "AssetRefActionData"), "ActionComponent.ActionLayerData");
        Check(HasMethod(Q + "ActionComponent", "Execute", "System.Int32",
            Q + "Frame", Q + "ActionData", Q + "ActionComponent+BeforeActionExecutedDelegate", "System.Boolean", FP, "System.Int32", "System.Boolean", "System.Boolean", Q + "RuntimeActionAndOverrideRef"),
            "ActionComponent.Execute 9-arg overload");
        Check(HasMethod(Q + "ActionComponent", "Abort", "System.Void", Q + "Frame", "System.Int32"),
            "ActionComponent.Abort(Frame, Int32)");
        Check(HasMethod(Q + "ActionComponent", "IsExecutingAction", "System.Boolean", Q + "Frame", Q + "ActionData"),
            "ActionComponent.IsExecutingAction(Frame, ActionData)");
        Check(HasMethod(Q + "AiUtils", "ExistsAlive", "System.Boolean", Q + "Frame", Q + "EntityRef"),
            "AiUtils.ExistsAlive(Frame, EntityRef)");
        Check(HasMethod(Q + "AiUtils", "TryGetTarget", "System.Boolean", Q + "Frame", Q + "EntityRef", Q + "EntityRef&"),
            "AiUtils.TryGetTarget(Frame, EntityRef, out EntityRef)");
        Check(HasMethod(Q + "NavMeshAPI", "TryGetNavMeshPosition", "System.Boolean", Q + "Frame", FPV3, FPV3 + "&", "Il2CppSystem.Nullable`1<" + FP + ">"),
            "NavMeshAPI.TryGetNavMeshPosition(Frame, FPVector3, out FPVector3, Nullable<FP>)");
        Check(HasMethod(Q + "NpcDataRef", "Get", Q + "NpcData", Q + "Frame"),
            "NpcDataRef.Get(Frame)");
        Check(HasMethod(Q + "TransformComponent", "SetHasDiscontinuousMovement", "System.Void"),
            "TransformComponent.SetHasDiscontinuousMovement()");
        Check(HasMethod(Q + "TransformComponent", "GetForward2D", "Il2CppPhoton.Deterministic.FPVector2"),
            "TransformComponent.GetForward2D()");
        Check(HasMethod(Q + "AiUtils", "TryGetAiControllerComponentFromPawn", "System.Boolean", Q + "Frame", Q + "EntityRef", Q + "AiControllerComponent*&"),
            "AiUtils.TryGetAiControllerComponentFromPawn(Frame, EntityRef, out AiControllerComponent*)");
        Check(HasMethod(Q + "AiUtils", "TryGetNearestValidTarget", "System.Boolean", Q + "Frame", Q + "EntityRef", Q + "EntityRef&"),
            "AiUtils.TryGetNearestValidTarget(Frame, EntityRef, out EntityRef)");
        Check(HasMethod(Q + "CharacterControllerComponent", "get_Enabled", "System.Boolean"),
            "CharacterControllerComponent.get_Enabled()");
        Check(HasMethod(Q + "CharacterControllerComponent", "set_Enabled", "System.Void", "System.Boolean"),
            "CharacterControllerComponent.set_Enabled(bool)");
        Check(HasMethod("UnityEngine.ParticleSystem", "Play", "System.Void", "System.Boolean"),
            "UnityEngine.ParticleSystem.Play(bool)");
        Check(HasMethod("UnityEngine.ParticleSystem", "Clear", "System.Void", "System.Boolean"),
            "UnityEngine.ParticleSystem.Clear(bool)");

        // 4. Audit built plugin PE metadata, user strings, & zero unstripping stubs
        var stubMap = new Dictionary<(string Type, string Method, string Return, string Args), bool>();
        foreach (string asmFile in Directory.GetFiles(genDir, "*.dll"))
        {
            using var s = File.OpenRead(asmFile);
            using var pe = new PEReader(s);
            var r = pe.GetMetadataReader();
            foreach (var th in r.TypeDefinitions)
            {
                var td = r.GetTypeDefinition(th);
                string tn = p.GetTypeFromDefinition(r, th, 0);
                foreach (var mh in td.GetMethods())
                {
                    var md = r.GetMethodDefinition(mh);
                    var sig = md.DecodeSignature(p, (object)null);
                    bool isStub = false;
                    if (md.RelativeVirtualAddress != 0)
                    {
                        var il = pe.GetMethodBody(md.RelativeVirtualAddress).GetILBytes();
                        for (int i = 0; i + 4 < il.Length; i++)
                        {
                            if (il[i] == 0x72 && il[i + 4] == 0x70)
                            {
                                int token = BitConverter.ToInt32(il, i + 1);
                                try
                                {
                                    if (r.GetUserString(MetadataTokens.UserStringHandle(token & 0x00FFFFFF))
                                        .Contains("Method unstripping failed", StringComparison.Ordinal))
                                    { isStub = true; break; }
                                }
                                catch { }
                            }
                        }
                    }
                    stubMap[(tn, r.GetString(md.Name), sig.ReturnType, string.Join(",", sig.ParameterTypes))] = isStub;
                }
            }
        }

        byte[] modBytes = File.ReadAllBytes(modDll);
        using (var modFs = File.OpenRead(modDll))
        using (var modPe = new PEReader(modFs))
        {
            var mr = modPe.GetMetadataReader();
            var asmDef = mr.GetAssemblyDefinition();
            string asmName = mr.GetString(asmDef.Name);
            Check(asmName == "NRFWEchoCombo" || asmName == "CrucibleUnlock",
                $"Built assembly name is NRFWEchoCombo or CrucibleUnlock (actual: {asmName})");
            var userStrings = new List<string>();
            var us = MetadataTokens.UserStringHandle(1);
            while (!us.IsNil) { userStrings.Add(mr.GetUserString(us)); us = mr.GetNextHandle(us); }
            var build = Nrfw.NrfwBuildInfo.ReadPluginMetadata(modDll);
            Check(build.Version == expectedVersion || (build.Version?.StartsWith(expectedVersion + "-", StringComparison.Ordinal) ?? false),
                "Informational version matches " + expectedVersion);
            Check(userStrings.Any(s => s.Contains("combo START", StringComparison.Ordinal)), "Built DLL embeds combo START log marker");
            Check(userStrings.Any(s => s.Contains("combo BLINK_OUT", StringComparison.Ordinal)), "Built DLL embeds combo BLINK_OUT log marker");
            Check(userStrings.Any(s => s.Contains("combo BLINK_IN", StringComparison.Ordinal)), "Built DLL embeds combo BLINK_IN log marker");
            Check(userStrings.Any(s => s.Contains("blink-vfx", StringComparison.Ordinal)), "Built DLL embeds blink-vfx log marker");

            var opcodes = typeof(System.Reflection.Emit.OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(System.Reflection.Emit.OpCode))
                .Select(f => (System.Reflection.Emit.OpCode)f.GetValue(null)!)
                .ToDictionary(c => unchecked((ushort)c.Value));
            foreach (var th in mr.TypeDefinitions)
            {
                string typeFullName = p.GetTypeFromDefinition(mr, th, 0);
                if (typeFullName != "EchoCombo" && !typeFullName.StartsWith("EchoCombo.", StringComparison.Ordinal)) continue;
                foreach (var mh in mr.GetTypeDefinition(th).GetMethods())
                {
                    var md = mr.GetMethodDefinition(mh);
                    if (md.RelativeVirtualAddress == 0) continue;
                    var il = modPe.GetMethodBody(md.RelativeVirtualAddress).GetILBytes();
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
                        if (op.OperandType == System.Reflection.Emit.OperandType.InlineMethod)
                        {
                            var token = MetadataTokens.EntityHandle(BitConverter.ToInt32(il, offset));
                            if (token.Kind == HandleKind.MemberReference)
                            {
                                var mref = mr.GetMemberReference((MemberReferenceHandle)token);
                                string targetType = mref.Parent.Kind == HandleKind.TypeReference
                                    ? p.GetTypeFromReference(mr, (TypeReferenceHandle)mref.Parent, 0) : null;
                                string keyMethod = mr.GetString(mref.Name);
                                if (targetType == Q + "QuantumGame+FramesContainer" && keyMethod == "get_Verified")
                                    Check(false, "EchoCombo must use only the offline verified Frame supplied to the simulation hook");
                            }
                        }
                        offset += size;
                    }
                }
            }

            int checkedCalls = 0, stubHits = 0;
            foreach (var mrh in mr.MemberReferences)
            {
                var mref = mr.GetMemberReference(mrh);
                if (mref.GetKind() != MemberReferenceKind.Method) continue;
                string targetType = mref.Parent.Kind == HandleKind.TypeReference
                    ? p.GetTypeFromReference(mr, (TypeReferenceHandle)mref.Parent, 0)
                    : null;
                if (targetType == null || (!targetType.StartsWith("Il2Cpp", StringComparison.Ordinal) && !targetType.StartsWith("UnityEngine", StringComparison.Ordinal)))
                    continue;
                var msig = mref.DecodeMethodSignature(p, (object)null);
                string keyMethod = mr.GetString(mref.Name);
                string keyArgs = string.Join(",", msig.ParameterTypes);
                if (stubMap.TryGetValue((targetType, keyMethod, msig.ReturnType, keyArgs), out bool isStub))
                {
                    checkedCalls++;
                    if (isStub) { stubHits++; Console.WriteLine($"FAIL: Unstripping stub called: {targetType}.{keyMethod}({keyArgs})"); }
                }
            }
            Check(checkedCalls >= 10 && stubHits == 0, $"Zero unstripping stubs among {checkedCalls} checked Il2Cpp/Unity method calls");
        }

        if (failures > 0)
        {
            Console.Error.WriteLine($"FAIL: {failures} audit check(s) failed.");
            return 1;
        }
        Console.WriteLine("PASS: EchoComboHookAudit all checks passed.");
        return 0;
    }

    private sealed class Names : ISignatureTypeProvider<string, object>
    {
        public string GetPrimitiveType(PrimitiveTypeCode t) => t switch
        {
            PrimitiveTypeCode.Void => "System.Void",
            PrimitiveTypeCode.Boolean => "System.Boolean",
            PrimitiveTypeCode.Int32 => "System.Int32",
            PrimitiveTypeCode.Int64 => "System.Int64",
            PrimitiveTypeCode.UInt64 => "System.UInt64",
            PrimitiveTypeCode.Single => "System.Single",
            PrimitiveTypeCode.Double => "System.Double",
            PrimitiveTypeCode.String => "System.String",
            PrimitiveTypeCode.IntPtr => "System.IntPtr",
            _ => t.ToString()
        };

        public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte raw)
        {
            var t = r.GetTypeDefinition(h);
            string n = r.GetString(t.Name), ns = r.GetString(t.Namespace);
            var decl = t.GetDeclaringType();
            return !decl.IsNil ? GetTypeFromDefinition(r, decl, 0) + "+" + n : (ns == "" ? n : ns + "." + n);
        }

        public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte raw)
        {
            var t = r.GetTypeReference(h);
            string n = r.GetString(t.Name), ns = r.GetString(t.Namespace);
            return t.ResolutionScope.Kind == HandleKind.TypeReference
                ? GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + n
                : (ns == "" ? n : ns + "." + n);
        }

        public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte raw) =>
            r.GetTypeSpecification(h).DecodeSignature(this, c);
        public string GetByReferenceType(string e) => e + "&";
        public string GetPointerType(string e) => e + "*";
        public string GetSZArrayType(string e) => e + "[]";
        public string GetArrayType(string e, ArrayShape s) => e + "[]";
        public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g + "<" + string.Join(",", a) + ">";
        public string GetFunctionPointerType(MethodSignature<string> s) => "fn*";
        public string GetGenericMethodParameter(object c, int i) => "!!" + i;
        public string GetGenericTypeParameter(object c, int i) => "!" + i;
        public string GetModifiedType(string m, string u, bool req) => u;
        public string GetPinnedType(string e) => e;
    }
}
