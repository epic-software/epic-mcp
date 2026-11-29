using System.Reflection;
using System.Text.Json;
using Xunit;

namespace Epic.Testing;

/// <summary>
/// Keeps the Designer acceptance catalog and the compiled behavioral tests in sync.
/// </summary>
internal static class DesignerRequirementCoverage
{
    /// <summary>
    /// Requires every Designer test case to name a rule and every assigned rule to have a test.
    /// </summary>
    internal static Task VerifyAsync(string suite, CancellationToken cancellationToken, params Type[] fixtures) =>
        VerifyAsync(suite, cancellationToken, TestCases(fixtures));

    /// <summary>
    /// Selects compiled facts and theories so mixed fixtures can contribute only Designer cases.
    /// </summary>
    internal static IEnumerable<MethodInfo> TestCases(params Type[] fixtures) =>
        fixtures.SelectMany(fixture => fixture.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            .Where(method => method.GetCustomAttribute<FactAttribute>() is not null);

    /// <summary>
    /// Checks the canonical suite against the actual compiled test cases.
    /// </summary>
    internal static async Task VerifyAsync(string suite, CancellationToken cancellationToken, IEnumerable<MethodInfo> cases)
    {
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Epic.slnx")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        string path = Path.Combine(root.FullName, "tests", "Epic.ContractTests", "Requirements", "designer-business-acceptance.json");
        using var catalog = JsonDocument.Parse(await File.ReadAllTextAsync(path, cancellationToken));
        string[] expected = catalog.RootElement.GetProperty("requirements").EnumerateObject()
            .Where(rule => rule.Value.GetProperty("suite").GetString() == suite).Select(rule => rule.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(expected);

        var covered = new HashSet<string>(StringComparer.Ordinal);
        foreach (MethodInfo test in cases)
        {
            EpicRequirementAttribute[] rules = test.GetCustomAttributes<EpicRequirementAttribute>().ToArray();
            Assert.NotEmpty(rules);
            foreach (EpicRequirementAttribute rule in rules)
            {
                Assert.Contains(rule.Id, expected);
                covered.Add(rule.Id);
            }
        }

        Assert.Equal(expected, covered.Order(StringComparer.Ordinal));
    }
}
