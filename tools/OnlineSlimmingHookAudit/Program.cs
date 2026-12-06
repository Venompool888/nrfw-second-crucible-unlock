using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Nrfw;

// Pure System.Reflection.Metadata PE audit (never loads inspected game or plugin DLLs).
// Usage: OnlineSlimmingHookAudit <vendor/generated dir> <pluginDll1> [pluginDll2 ...]
internal static class Program
{
    public static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: OnlineSlimmingHookAudit <vendor/generated dir> <pluginDll1> [pluginDll2 ...]");
            return 2;
        }

        string genDir = args[0];
        var p = new Names();
        var methods = new List<(string Assembly, string Type, string Method, string Return, string[] Args, bool IsStub)>();
        var stubMap = new Dictionary<(string Type, string Method, string Return, string Args), bool>();

        foreach (string asmName in new[] { "Il2CppPhoton.Realtime", "Il2CppPhotonClient", "Il2Cpp__forsaken", "Il2Cppmscorlib" })
        {
            string asmPath = Path.Combine(genDir, asmName + ".dll");
            if (!File.Exists(asmPath))
            {
                Console.Error.WriteLine("FAIL: Missing reference assembly: " + asmPath);
                return 1;
            }
            using var fs = File.OpenRead(asmPath);
            using var pe = new PEReader(fs);
            var reader = pe.GetMetadataReader();
            foreach (var th in reader.TypeDefinitions)
            {
                var td = reader.GetTypeDefinition(th);
                string tn = p.GetTypeFromDefinition(reader, th, 0);
                foreach (var mh in td.GetMethods())
                {
                    var md = reader.GetMethodDefinition(mh);
                    var sig = md.DecodeSignature(p, (object)null);
                    bool isStub = false;
                    if (md.RelativeVirtualAddress != 0)
                    {
                        var il = pe.GetMethodBody(md.RelativeVirtualAddress).GetILBytes();
                        for (int i = 0; i + 4 < il.Length; ++i)
                        {
                            if (il[i] == 0x72 && il[i + 4] == 0x70)
                            {
                                int token = BitConverter.ToInt32(il, i + 1);
                                try
                                {
                                    if (reader.GetUserString(MetadataTokens.UserStringHandle(token & 0x00FFFFFF))
                                        .Contains("Method unstripping failed", StringComparison.Ordinal))
                                    {
                                        isStub = true;
                                        break;
                                    }
                                }
                                catch { }
                            }
                        }
                    }

                    string methodName = reader.GetString(md.Name);
                    string[] argArr = sig.ParameterTypes.ToArray();
                    methods.Add((asmName, tn, methodName, sig.ReturnType, argArr, isStub));
                    stubMap[(tn, methodName, sig.ReturnType, string.Join(",", argArr))] = isStub;
                }
            }
        }

        int failures = 0;
        void Check(bool ok, string msg)
        {
            Console.WriteLine((ok ? "PASS: " : "FAIL: ") + msg);
            if (!ok) failures++;
        }

        foreach (var spec in OnlineSlimmingPolicy.HookSpecs)
        {
            var matches = methods.Where(m =>
                m.Assembly == spec.AssemblyName &&
                m.Type == spec.TypeName &&
                m.Method == spec.MethodName &&
                m.Return == spec.ReturnType &&
                m.Args.SequenceEqual(spec.ParamTypes)).ToArray();

            Check(matches.Length == 1,
                $"Hook target unique ({matches.Length}): {spec.TypeName}.{spec.MethodName}({string.Join(", ", spec.ParamTypes)}) -> {spec.ReturnType}");
            if (matches.Length == 1)
                Check(!matches[0].IsStub, $"Hook target non-stub: {spec.TypeName}.{spec.MethodName}");
        }

        for (int a = 1; a < args.Length; ++a)
        {
            string modDll = args[a];
            if (!File.Exists(modDll))
            {
                Check(false, "Missing plugin DLL: " + modDll);
                continue;
            }

            using var modFs = File.OpenRead(modDll);
            using var modPe = new PEReader(modFs);
            var mr = modPe.GetMetadataReader();

            var coordType = mr.TypeDefinitions.FirstOrDefault(t =>
                p.GetTypeFromDefinition(mr, t, 0) == "Nrfw.OnlineSlimmingCoordinator");
            Check(!coordType.IsNil, Path.GetFileName(modDll) + " embeds Nrfw.OnlineSlimmingCoordinator");

            if (!coordType.IsNil)
            {
                var coordDef = mr.GetTypeDefinition(coordType);
                foreach (var spec in OnlineSlimmingPolicy.HookSpecs)
                {
                    bool hasCb = coordDef.GetMethods().Any(m => mr.GetString(mr.GetMethodDefinition(m).Name) == spec.CallbackMethod);
                    Check(hasCb, Path.GetFileName(modDll) + " coordinator defines " + spec.CallbackMethod);
                }
            }

            int checkedCalls = 0;
            int stubHits = 0;
            foreach (var mrh in mr.MemberReferences)
            {
                var mref = mr.GetMemberReference(mrh);
                if (mref.GetKind() != MemberReferenceKind.Method) continue;
                string targetType = mref.Parent.Kind == HandleKind.TypeReference
                    ? p.GetTypeFromReference(mr, (TypeReferenceHandle)mref.Parent, 0)
                    : null;
                if (targetType == null ||
                    (!targetType.StartsWith("Il2CppPhoton.", StringComparison.Ordinal) &&
                     !targetType.StartsWith("Il2Cppframeworks.session.", StringComparison.Ordinal)))
                    continue;

                var msig = mref.DecodeMethodSignature(p, (object)null);
                string keyMethod = mr.GetString(mref.Name);
                string keyArgs = string.Join(",", msig.ParameterTypes);
                if (stubMap.TryGetValue((targetType, keyMethod, msig.ReturnType, keyArgs), out bool isStub))
                {
                    checkedCalls++;
                    if (isStub)
                    {
                        stubHits++;
                        Console.WriteLine($"FAIL: {Path.GetFileName(modDll)} calls unstripping stub {targetType}.{keyMethod}({keyArgs})");
                    }
                }
            }

            Check(checkedCalls >= 10 && stubHits == 0,
                $"{Path.GetFileName(modDll)}: zero Photon/session unstripping stubs among {checkedCalls} checked calls");
        }

        if (failures > 0)
        {
            Console.Error.WriteLine($"FAIL: {failures} OnlineSlimmingHookAudit check(s) failed.");
            return 1;
        }
        Console.WriteLine($"PASS: OnlineSlimmingHookAudit verified {OnlineSlimmingPolicy.HookSpecs.Length} Photon/session hooks across {args.Length - 1} plugin(s).");
        return 0;
    }

    private sealed class Names : ISignatureTypeProvider<string, object>
    {
        public string GetPrimitiveType(PrimitiveTypeCode typeCode) => typeCode switch
        {
            PrimitiveTypeCode.Void => "Void",
            PrimitiveTypeCode.Boolean => "System.Boolean",
            PrimitiveTypeCode.Int32 => "System.Int32",
            PrimitiveTypeCode.UInt32 => "System.UInt32",
            PrimitiveTypeCode.Int64 => "System.Int64",
            PrimitiveTypeCode.UInt64 => "System.UInt64",
            PrimitiveTypeCode.Single => "System.Single",
            PrimitiveTypeCode.Double => "System.Double",
            PrimitiveTypeCode.String => "System.String",
            PrimitiveTypeCode.IntPtr => "System.IntPtr",
            PrimitiveTypeCode.Byte => "System.Byte",
            PrimitiveTypeCode.Object => "System.Object",
            _ => typeCode.ToString()
        };
        public string GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind)
        {
            var type = reader.GetTypeDefinition(handle);
            string name = reader.GetString(type.Name);
            if (type.IsNested) return GetTypeFromDefinition(reader, type.GetDeclaringType(), 0) + "+" + name;
            string ns = reader.GetString(type.Namespace);
            return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
        }
        public string GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind)
        {
            var type = reader.GetTypeReference(handle);
            string name = reader.GetString(type.Name);
            if (type.ResolutionScope.Kind == HandleKind.TypeReference)
                return GetTypeFromReference(reader, (TypeReferenceHandle)type.ResolutionScope, 0) + "+" + name;
            string ns = reader.GetString(type.Namespace);
            return string.IsNullOrEmpty(ns) ? name : ns + "." + name;
        }
        public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) => r.GetTypeSpecification(h).DecodeSignature(this, c);
        public string GetSZArrayType(string elementType) => elementType + "[]";
        public string GetArrayType(string elementType, ArrayShape shape) => elementType + "[]";
        public string GetPointerType(string elementType) => elementType + "*";
        public string GetByReferenceType(string elementType) => elementType + "&";
        public string GetGenericInstantiation(string genericType, ImmutableArray<string> args) => genericType + "<" + string.Join(",", args) + ">";
        public string GetGenericMethodParameter(object c, int i) => "!!" + i;
        public string GetGenericTypeParameter(object c, int i) => "!" + i;
        public string GetFunctionPointerType(MethodSignature<string> s) => "fn*";
        public string GetModifiedType(string mod, string unmodified, bool isReq) => unmodified;
        public string GetPinnedType(string elementType) => elementType;
    }
}
