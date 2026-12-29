using System.Reflection;

namespace CommonTool.Tests;

[AttributeUsage(AttributeTargets.Method)]
internal sealed class TestAttribute : Attribute;

internal static class Assert
{
    public static void True(bool condition, string? message = null)
    {
        if (!condition)
            throw new InvalidOperationException(message ?? "Expected condition to be true.");
    }

    public static void False(bool condition, string? message = null)
    {
        if (condition)
            throw new InvalidOperationException(message ?? "Expected condition to be false.");
    }

    public static void Equal<T>(T expected, T actual, string? message = null)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException(message ?? $"Expected '{expected}', but got '{actual}'.");
    }

    public static void NotNull(object? value, string? message = null)
    {
        if (value is null)
            throw new InvalidOperationException(message ?? "Expected value not to be null.");
    }

    public static void Null(object? value, string? message = null)
    {
        if (value is not null)
            throw new InvalidOperationException(message ?? $"Expected null, but got '{value}'.");
    }

    public static void Contains(string expectedSubstring, string actual, string? message = null)
    {
        if (actual is null || !actual.Contains(expectedSubstring, StringComparison.Ordinal))
            throw new InvalidOperationException(message ?? $"Expected '{actual}' to contain '{expectedSubstring}'.");
    }
}

internal static class Program
{
    public static async Task<int> Main()
    {
        var testMethods = Assembly.GetExecutingAssembly()
            .GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            .Where(m => m.GetCustomAttribute<TestAttribute>() is not null)
            .OrderBy(m => m.DeclaringType?.Name, StringComparer.Ordinal)
            .ThenBy(m => m.Name, StringComparer.Ordinal)
            .ToList();

        int passed = 0;
        int failed = 0;

        foreach (var method in testMethods)
        {
            var testName = $"{method.DeclaringType?.Name}.{method.Name}";
            try
            {
                object? instance = method.IsStatic ? null : Activator.CreateInstance(method.DeclaringType!);
                var result = method.Invoke(instance, null);
                if (result is Task task)
                {
                    await task;
                }

                Console.WriteLine($"[PASS] {testName}");
                passed++;
            }
            catch (TargetInvocationException ex) when (ex.InnerException is not null)
            {
                Console.Error.WriteLine($"[FAIL] {testName}: {ex.InnerException.Message}");
                failed++;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"[FAIL] {testName}: {ex.Message}");
                failed++;
            }
        }

        Console.WriteLine($"Test Summary: {passed} passed, {failed} failed, {testMethods.Count} total.");
        return failed == 0 ? 0 : 1;
    }
}
