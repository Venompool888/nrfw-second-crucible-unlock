using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
// T-122: read-only IL2CPP interop metadata query (types, base types, field offsets, method signatures).
// Usage: MetaQuery <vendor/generated dir> <typeRegex> [memberRegex]. Reads PE metadata only; never loads or runs assemblies.
if (args.Length < 2) { Console.Error.WriteLine("Usage: MetaQuery <vendor/generated dir> <typeRegex> [memberRegex]"); Environment.ExitCode = 2; return; }
var p = new TypeNames();
var typeRx = new Regex(args[1]); var memRx = new Regex(args.Length > 2 ? args[2] : ".");
foreach (var dll in Directory.EnumerateFiles(args[0], "*.dll"))
{
    using var s = File.OpenRead(dll); using var pe = new PEReader(s); if (!pe.HasMetadata) continue; var r = pe.GetMetadataReader();
    foreach (var th in r.TypeDefinitions)
    {
        string tn = p.GetTypeFromDefinition(r, th, 0); if (!typeRx.IsMatch(tn)) continue; var td = r.GetTypeDefinition(th);
        string bt = td.BaseType.IsNil ? "" : td.BaseType.Kind == HandleKind.TypeReference ? p.GetTypeFromReference(r, (TypeReferenceHandle)td.BaseType, 0) : td.BaseType.Kind == HandleKind.TypeDefinition ? p.GetTypeFromDefinition(r, (TypeDefinitionHandle)td.BaseType, 0) : "spec";
        Console.WriteLine("TYPE " + tn + " : " + bt + "  [" + Path.GetFileName(dll) + "] " + td.Attributes);
        foreach (var fh in td.GetFields()) { var f = r.GetFieldDefinition(fh); string n = r.GetString(f.Name); if (!memRx.IsMatch(n)) continue; Console.WriteLine("  F " + f.DecodeSignature(p, null) + " " + n + " @" + (f.GetOffset() < 0 ? "no-offset" : "0x" + f.GetOffset().ToString("X"))); }
        foreach (var mh in td.GetMethods()) { var m = r.GetMethodDefinition(mh); string n = r.GetString(m.Name); if (!memRx.IsMatch(n)) continue; var sg = m.DecodeSignature(p, null); Console.WriteLine("  M " + (m.Attributes.HasFlag(MethodAttributes.Static) ? "static " : "") + sg.ReturnType + " " + n + "(" + string.Join(", ", sg.ParameterTypes) + ")"); }
    }
}
sealed class TypeNames : ISignatureTypeProvider<string, object>
{
    public string GetPrimitiveType(PrimitiveTypeCode c) => c switch
    {
        PrimitiveTypeCode.Void => "Void",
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
        _ => c.ToString(),
    };
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte _)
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
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte _)
    {
        var t = r.GetTypeReference(h);
        string n = r.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference) return GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, 0) + "+" + n;
        string ns = r.GetString(t.Namespace);
        return string.IsNullOrEmpty(ns) ? n : ns + "." + n;
    }
    public string GetTypeFromSpecification(MetadataReader r, object _, TypeSpecificationHandle h, byte __) => r.GetTypeSpecification(h).DecodeSignature(this, null);
    public string GetSZArrayType(string e) => e + "[]";
    public string GetArrayType(string e, ArrayShape s) => e + "[,]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetPointerType(string e) => e + "*";
    public string GetPinnedType(string e) => e;
    public string GetModifiedType(string _, string u, bool __) => u;
    public string GetFunctionPointerType(MethodSignature<string> _) => "fn*";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g + "<" + string.Join(",", a) + ">";
    public string GetGenericMethodParameter(object _, int i) => "!!" + i;
    public string GetGenericTypeParameter(object _, int i) => "!" + i;
}

