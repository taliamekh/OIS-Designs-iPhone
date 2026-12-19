using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

// Execute the exact Scan EditMode assertions without loading Unity or its project data.
internal static class ScanFixtureRunner
{
    static int Main()
    {
        int passed = 0, failed = 0;
        var tests = Assembly.GetExecutingAssembly().GetTypes().Where(t => t.Namespace == "Ois.Rooms.Tests" &&
            t.Name.StartsWith("Scan", StringComparison.Ordinal)).OrderBy(t => t.FullName);
        foreach (var type in tests)
        foreach (var method in type.GetMethods().Where(m => m.GetCustomAttributes(typeof(TestAttribute), true).Length > 0)
            .OrderBy(m => m.Name))
        {
            try
            {
                method.Invoke(Activator.CreateInstance(type), null);
                Console.WriteLine("PASS " + method.Name);
                passed++;
            }
            catch (Exception exception)
            {
                Console.WriteLine("FAIL " + method.Name + ": " + (exception.InnerException ?? exception));
                failed++;
            }
        }
        Console.WriteLine($"Scan C# checks: {passed} passed, {failed} failed. Unity and native execution not performed.");
        return failed == 0 && passed > 0 ? 0 : 1;
    }
}
