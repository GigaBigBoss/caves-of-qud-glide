using System.Reflection;

namespace QudGlide.Tests;

[AttributeUsage(AttributeTargets.Method)]
public sealed class TestAttribute : Attribute { }

public sealed class AssertFailed : Exception { public AssertFailed(string m) : base(m) { } }

public static class Check
{
    public static void True(bool c, string msg) { if (!c) throw new AssertFailed(msg); }
    public static void Near(double a, double b, double eps, string msg) { if (Math.Abs(a - b) > eps) throw new AssertFailed($"{msg}: expected {b}, got {a}"); }
    public static void Eq<T>(T a, T b, string msg) { if (!EqualityComparer<T>.Default.Equals(a, b)) throw new AssertFailed($"{msg}: expected {b}, got {a}"); }
}

public static class Runner
{
    public static int Run(string filter)
    {
        var tests = typeof(Runner).Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<TestAttribute>() != null)
            .Where(m => filter == null || (m.DeclaringType.Name + "." + m.Name).Contains(filter, StringComparison.OrdinalIgnoreCase))
            .OrderBy(m => m.DeclaringType.Name).ThenBy(m => m.Name).ToList();
        int failed = 0;
        foreach (var m in tests)
        {
            string name = m.DeclaringType.Name + "." + m.Name;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                m.Invoke(null, null);
                Console.WriteLine($"PASS {name} ({sw.ElapsedMilliseconds}ms)");
            }
            catch (TargetInvocationException ex)
            {
                failed++;
                var inner = ex.InnerException;
                Console.WriteLine($"FAIL {name}: {(inner is AssertFailed ? inner.Message : inner.ToString())}");
            }
        }
        Console.WriteLine($"{tests.Count - failed}/{tests.Count} passed");
        return failed == 0 ? 0 : 1;
    }
}
