using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: GameCompile <modDir> <ManagedDir>");
    return 2;
}

string managed = args[^1];
var modDirs = args.Take(args.Length - 1).ToList();
string modDir = modDirs[0];
var parse = new CSharpParseOptions(LanguageVersion.Default);
var files = modDirs.SelectMany(d => Directory.GetFiles(d, "*.cs", SearchOption.AllDirectories)).OrderBy(f => f).ToList();
var trees = files.Select(f => CSharpSyntaxTree.ParseText(File.ReadAllText(f), parse, f)).ToList();
var refs = new List<MetadataReference>();
foreach (var dll in Directory.GetFiles(managed, "*.dll"))
{
    try
    {
        using var fs = File.OpenRead(dll);
        using var pe = new System.Reflection.PortableExecutable.PEReader(fs);
        if (!pe.HasMetadata) continue;
    }
    catch
    {
        continue;
    }
    refs.Add(MetadataReference.CreateFromFile(dll));
}
var compilation = CSharpCompilation.Create("QudGlideGameCompile", trees, refs,
    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Release, allowUnsafe: false));
using var ms = new MemoryStream();
var result = compilation.Emit(ms);
int errors = 0, warnings = 0;
foreach (var d in result.Diagnostics.Where(d => d.Severity >= DiagnosticSeverity.Warning).OrderBy(d => d.Severity))
{
    if (d.Severity == DiagnosticSeverity.Error) errors++; else warnings++;
    Console.WriteLine(d.ToString().Replace(Path.GetFullPath(modDir), ""));
}
Console.WriteLine($"compiler {typeof(CSharpCompilation).Assembly.GetName().Version}, language {parse.LanguageVersion} -> {parse.LanguageVersion.MapSpecifiedToEffectiveVersion()}, {files.Count} files, {refs.Count} references");
Console.WriteLine($"{(result.Success ? "SUCCESS" : "FAILED")}: {errors} errors, {warnings} warnings, {ms.Length} bytes");
return result.Success ? 0 : 1;
