using System.Reflection;

if (args.Length < 2)
{
    Console.Error.WriteLine("usage: PatchCheck <mod.dll> <ManagedDir>");
    return 2;
}

string modPath = Path.GetFullPath(args[0]);
string managed = args[1];
var paths = Directory.GetFiles(managed, "*.dll").ToList();
paths.Add(modPath);
using var mlc = new MetadataLoadContext(new PathAssemblyResolver(paths), "mscorlib");
var mod = mlc.LoadFromAssemblyPath(modPath);
var game = mlc.LoadFromAssemblyPath(Path.Combine(managed, "Assembly-CSharp.dll"));
Type exceptionType = mlc.CoreAssembly.GetType("System.Exception");
Type voidType = mlc.CoreAssembly.GetType("System.Void");
Type boolType = mlc.CoreAssembly.GetType("System.Boolean");
Type objectType = mlc.CoreAssembly.GetType("System.Object");
const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

int errors = 0, patches = 0;
void Err(string m) { errors++; Console.WriteLine("ERROR " + m); }

bool Assignable(Type target, Type source)
{
    if (target == objectType) return true;
    for (var t = source; t != null; t = t.BaseType) if (t == target) return true;
    return source.GetInterfaces().Contains(target);
}

foreach (var type in mod.GetTypes())
{
    var attrs = type.GetCustomAttributesData().Where(a => a.AttributeType.FullName == "HarmonyLib.HarmonyPatch").ToList();
    if (attrs.Count == 0) continue;
    patches++;
    Type declaring = null;
    string name = null;
    string methodType = "Normal";
    Type[] argTypes = null;
    foreach (var a in attrs)
        foreach (var arg in a.ConstructorArguments)
        {
            if (arg.ArgumentType.FullName == "System.Type") declaring = (Type)arg.Value;
            else if (arg.ArgumentType.FullName == "System.String") name = (string)arg.Value;
            else if (arg.ArgumentType.FullName == "HarmonyLib.MethodType") methodType = ((int)arg.Value) switch { 1 => "Getter", 2 => "Setter", 3 => "Constructor", 4 => "StaticConstructor", _ => "Normal" };
            else if (arg.ArgumentType.FullName == "System.Type[]") argTypes = ((IEnumerable<CustomAttributeTypedArgument>)arg.Value).Select(x => (Type)x.Value).ToArray();
        }
    if (declaring == null || name == null) { Err($"{type.Name}: incomplete [HarmonyPatch]"); continue; }

    MethodBase target = null;
    if (methodType == "Getter" || methodType == "Setter")
    {
        var prop = declaring.GetProperty(name, All);
        if (prop == null) { Err($"{type.Name}: property {declaring.FullName}.{name} not found"); continue; }
        target = methodType == "Getter" ? prop.GetGetMethod(true) : prop.GetSetMethod(true);
    }
    else
    {
        var candidates = declaring.GetMethods(All).Where(m => m.Name == name).ToList();
        if (argTypes != null) candidates = candidates.Where(m => m.GetParameters().Select(p => p.ParameterType).SequenceEqual(argTypes)).ToList();
        if (candidates.Count > 1) { Err($"{type.Name}: {declaring.FullName}.{name} is ambiguous ({candidates.Count} overloads); pin argument types"); continue; }
        target = candidates.FirstOrDefault();
    }
    if (target == null) { Err($"{type.Name}: target {declaring.FullName}.{name} ({methodType}) not found"); continue; }
    if (target.IsAbstract) { Err($"{type.Name}: target is abstract"); continue; }

    var targetParams = target.GetParameters();
    Type returnType = target is MethodInfo mi ? mi.ReturnType : voidType;
    string sig = $"{declaring.FullName}.{target.Name}({string.Join(", ", targetParams.Select(p => p.ParameterType.Name + " " + p.Name))})";
    Console.WriteLine($"OK   {type.Name} -> {sig}");

    Type prefixState = null, postfixState = null;
    foreach (var pm in type.GetMethods(All).Where(m => m.Name is "Prefix" or "Postfix" or "Finalizer" or "Transpiler"))
    {
        if (!pm.IsStatic) Err($"{type.Name}.{pm.Name} must be static");
        if (pm.Name == "Prefix" && pm.ReturnType != voidType && pm.ReturnType != boolType) Err($"{type.Name}.Prefix must return void or bool");
        if (pm.Name == "Finalizer" && pm.ReturnType != voidType && pm.ReturnType != exceptionType) Err($"{type.Name}.Finalizer must return void or Exception");
        if (pm.Name == "Postfix" && pm.ReturnType != voidType && pm.ReturnType != returnType) Err($"{type.Name}.Postfix return must be void or the target's return type");
        foreach (var p in pm.GetParameters())
        {
            Type pt = p.ParameterType.IsByRef ? p.ParameterType.GetElementType() : p.ParameterType;
            switch (p.Name)
            {
                case "__instance":
                    if (target.IsStatic) Err($"{type.Name}.{pm.Name}: __instance on static target");
                    else if (!Assignable(pt, declaring)) Err($"{type.Name}.{pm.Name}: __instance type {pt.Name} not compatible with {declaring.Name}");
                    break;
                case "__result":
                    if (returnType == voidType) Err($"{type.Name}.{pm.Name}: __result on void target");
                    else if (!Assignable(pt, returnType) && !Assignable(returnType, pt)) Err($"{type.Name}.{pm.Name}: __result type {pt.Name} vs {returnType.Name}");
                    if (pm.Name == "Prefix" && !p.ParameterType.IsByRef) Err($"{type.Name}.Prefix: __result must be ref in a prefix");
                    break;
                case "__state":
                    if (pm.Name == "Prefix") { prefixState = pt; if (!p.IsOut && !p.ParameterType.IsByRef) Err($"{type.Name}.Prefix: __state must be out/ref"); }
                    else postfixState = pt;
                    break;
                case "__exception":
                    if (pt != exceptionType) Err($"{type.Name}.{pm.Name}: __exception must be Exception");
                    break;
                case "__originalMethod":
                case "__args":
                case "__runOriginal":
                    break;
                default:
                    if (p.Name.StartsWith("___"))
                    {
                        string field = p.Name.Substring(3);
                        if (declaring.GetField(field, All) == null) Err($"{type.Name}.{pm.Name}: field {field} not found on {declaring.Name}");
                        break;
                    }
                    var match = targetParams.FirstOrDefault(tp => tp.Name == p.Name);
                    if (match == null) Err($"{type.Name}.{pm.Name}: parameter '{p.Name}' does not match any target parameter ({string.Join(", ", targetParams.Select(t => t.Name))})");
                    else
                    {
                        Type mt = match.ParameterType.IsByRef ? match.ParameterType.GetElementType() : match.ParameterType;
                        if (!Assignable(pt, mt)) Err($"{type.Name}.{pm.Name}: parameter '{p.Name}' type {pt.Name} not compatible with {mt.Name}");
                    }
                    break;
            }
        }
    }
    if (postfixState != null && prefixState != postfixState) Err($"{type.Name}: __state type differs between Prefix and Postfix");
}

Console.WriteLine($"{patches} patch classes, {errors} errors");
return errors == 0 && patches > 0 ? 0 : 1;
