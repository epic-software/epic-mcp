using System.Reflection;
using System.Text.Json;

namespace Epic.Testing;

/// <summary>
/// Keeps the Designer acceptance catalog and the compiled behavioral tests in sync.
/// </summary>
internal static class DesignerRequirementCoverage
{
    /// <summary>
    /// Selects compiled TUnit cases so mixed fixtures can contribute only Designer cases.
    /// </summary>
    internal static IEnumerable<MethodInfo> TestCases(params Type[] fixtures) =>
        fixtures.SelectMany(fixture => fixture.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            .Where(method => method.GetCustomAttribute<TestAttribute>() is not null);

    internal static async Task<string[]> AssignedAsync(string suite, CancellationToken cancellationToken)
    {
        string path = Path.Combine(RepositoryPaths.Root, "tests", "Epic.ContractTests", "Requirements", "designer-business-acceptance.json");
        using var catalog = JsonDocument.Parse(await File.ReadAllTextAsync(path, cancellationToken));
        string[] expected = catalog.RootElement.GetProperty("requirements").EnumerateObject()
            .Where(rule => rule.Value.GetProperty("suite").GetString() == suite).Select(rule => rule.Name).Order(StringComparer.Ordinal).ToArray();
        return expected;
    }
}
