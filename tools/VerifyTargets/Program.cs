using System.Collections.Immutable;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: VerifyTargets <assembly.dll> <targets.json>\n       VerifyTargets <assembly.dll> --dump <TypeFullName>\n       VerifyTargets <assembly.dll> --find <substring>");
    return 2;
}

using var fs = File.OpenRead(args[0]);
using var pe = new PEReader(fs);
var md = pe.GetMetadataReader();
var provider = new NameProvider(md);

string TypeName(TypeDefinition t)
{
    string name = md.GetString(t.Name);
    if (t.GetDeclaringType().IsNil)
    {
        string ns = md.GetString(t.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }
    return TypeName(md.GetTypeDefinition(t.GetDeclaringType())) + "+" + name;
}

var types = new Dictionary<string, TypeDefinition>();
foreach (var h in md.TypeDefinitions)
{
    var t = md.GetTypeDefinition(h);
    types[TypeName(t)] = t;
}

IEnumerable<(string name, string sig)> Methods(TypeDefinition t)
{
    foreach (var mh in t.GetMethods())
    {
        var m = md.GetMethodDefinition(mh);
        var s = m.DecodeSignature(provider, null);
        string stat = (m.Attributes & System.Reflection.MethodAttributes.Static) != 0 ? "static " : "";
        string vis = (m.Attributes & System.Reflection.MethodAttributes.MemberAccessMask) switch
        {
            System.Reflection.MethodAttributes.Public => "public ",
            System.Reflection.MethodAttributes.Private => "private ",
            System.Reflection.MethodAttributes.Family => "protected ",
            System.Reflection.MethodAttributes.Assembly => "internal ",
            _ => ""
        };
        yield return (md.GetString(m.Name), $"{vis}{stat}{s.ReturnType} {md.GetString(m.Name)}({string.Join(", ", s.ParameterTypes)})");
    }
}

if (args[1] == "--version")
{
    var a = md.GetAssemblyDefinition();
    Console.WriteLine($"{md.GetString(a.Name)} {a.Version}");
    return 0;
}

if (args[1] == "--dump")
{
    if (!types.TryGetValue(args[2], out var t)) { Console.Error.WriteLine("type not found"); return 1; }
    foreach (var fh in t.GetFields())
    {
        var f = md.GetFieldDefinition(fh);
        Console.WriteLine($"field {f.DecodeSignature(provider, null)} {md.GetString(f.Name)}");
    }
    foreach (var (_, sig) in Methods(t)) Console.WriteLine(sig);
    return 0;
}

if (args[1] == "--find")
{
    string needle = args[2];
    foreach (var (tn, t) in types)
    {
        if (tn.Contains(needle, StringComparison.OrdinalIgnoreCase)) Console.WriteLine("type " + tn);
        foreach (var (mn, sig) in Methods(t))
            if (mn.Contains(needle, StringComparison.OrdinalIgnoreCase)) Console.WriteLine($"  {tn} :: {sig}");
    }
    return 0;
}

using var doc = JsonDocument.Parse(File.ReadAllText(args[1]));
int missing = 0, total = 0;
foreach (var target in doc.RootElement.GetProperty("targets").EnumerateArray())
{
    total++;
    string tn = target.GetProperty("type").GetString();
    string mn = target.GetProperty("method").GetString();
    string[] ps = target.TryGetProperty("params", out var pe2) ? pe2.EnumerateArray().Select(x => x.GetString()).ToArray() : null;
    if (!types.TryGetValue(tn, out var t))
    {
        missing++;
        Console.WriteLine($"MISSING type {tn}");
        continue;
    }
    var candidates = t.GetMethods().Select(md.GetMethodDefinition).Where(m => md.GetString(m.Name) == mn).ToList();
    bool matched = candidates.Any(m => ps == null || m.DecodeSignature(provider, null).ParameterTypes.SequenceEqual(ps));
    if (!matched)
    {
        missing++;
        Console.WriteLine($"MISSING {tn}::{mn}({(ps == null ? "*" : string.Join(", ", ps))})");
        foreach (var c in candidates) Console.WriteLine("   candidate: " + string.Join(", ", c.DecodeSignature(provider, null).ParameterTypes));
        continue;
    }
    if (ps == null && candidates.Count > 1) Console.WriteLine($"AMBIGUOUS {tn}::{mn} has {candidates.Count} overloads; pin params");
    Console.WriteLine($"OK {tn}::{mn}");
}
Console.WriteLine($"{total - missing}/{total} targets present");
return missing == 0 ? 0 : 1;

sealed class NameProvider : ISignatureTypeProvider<string, object>
{
    readonly MetadataReader md;
    public NameProvider(MetadataReader md) { this.md = md; }
    public string GetPrimitiveType(PrimitiveTypeCode c) => c switch
    {
        PrimitiveTypeCode.Boolean => "System.Boolean", PrimitiveTypeCode.Byte => "System.Byte", PrimitiveTypeCode.Char => "System.Char",
        PrimitiveTypeCode.Double => "System.Double", PrimitiveTypeCode.Int16 => "System.Int16", PrimitiveTypeCode.Int32 => "System.Int32",
        PrimitiveTypeCode.Int64 => "System.Int64", PrimitiveTypeCode.IntPtr => "System.IntPtr", PrimitiveTypeCode.Object => "System.Object",
        PrimitiveTypeCode.SByte => "System.SByte", PrimitiveTypeCode.Single => "System.Single", PrimitiveTypeCode.String => "System.String",
        PrimitiveTypeCode.UInt16 => "System.UInt16", PrimitiveTypeCode.UInt32 => "System.UInt32", PrimitiveTypeCode.UInt64 => "System.UInt64",
        PrimitiveTypeCode.UIntPtr => "System.UIntPtr", PrimitiveTypeCode.Void => "System.Void", PrimitiveTypeCode.TypedReference => "System.TypedReference",
        _ => c.ToString()
    };
    public string GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k)
    {
        var t = r.GetTypeDefinition(h);
        string name = r.GetString(t.Name);
        if (!t.GetDeclaringType().IsNil) return GetTypeFromDefinition(r, t.GetDeclaringType(), k) + "+" + name;
        string ns = r.GetString(t.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }
    public string GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k)
    {
        var t = r.GetTypeReference(h);
        string name = r.GetString(t.Name);
        if (t.ResolutionScope.Kind == HandleKind.TypeReference) return GetTypeFromReference(r, (TypeReferenceHandle)t.ResolutionScope, k) + "+" + name;
        string ns = r.GetString(t.Namespace);
        return ns.Length == 0 ? name : ns + "." + name;
    }
    public string GetTypeFromSpecification(MetadataReader r, object c, TypeSpecificationHandle h, byte k) => r.GetTypeSpecification(h).DecodeSignature(this, c);
    public string GetSZArrayType(string e) => e + "[]";
    public string GetArrayType(string e, ArrayShape s) => e + "[" + new string(',', s.Rank - 1) + "]";
    public string GetByReferenceType(string e) => e + "&";
    public string GetPointerType(string e) => e + "*";
    public string GetGenericInstantiation(string g, ImmutableArray<string> a) => g + "<" + string.Join(",", a) + ">";
    public string GetGenericTypeParameter(object c, int i) => "!" + i;
    public string GetGenericMethodParameter(object c, int i) => "!!" + i;
    public string GetFunctionPointerType(MethodSignature<string> s) => "fnptr";
    public string GetModifiedType(string m, string u, bool req) => u;
    public string GetPinnedType(string e) => e;
}
