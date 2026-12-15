using System.Reflection;
using System.Text.Json;

namespace Epic.Testing;

/// <summary>
/// A passing test in another suite cannot substitute for the evidence assigned to this boundary.
/// </summary>
public sealed class BacklogRequirementCoverageTests
{
    [Test]
    public async Task CompiledTests_CoverExactlyTheAssignedBacklogRequirements(CancellationToken cancellationToken)
    {
        // Arrange
        Assembly assembly = typeof(BacklogRequirementCoverageTests).Assembly;
        string suite = assembly.GetName().Name switch
        {
            "Epic.Architecture.Tests" => "architecture",
            "Epic.Domain.Tests" => "domain",
            "Epic.UnitTests" => "unit",
            "Epic.ContractTests" => "contract",
            "Epic.Process.Tests" => "process",
            _ => throw new InvalidOperationException("No Backlog suite is assigned to this assembly.")
        };
        string path = Path.Combine(RepositoryPaths.Root, "tests", "Epic.ContractTests", "Requirements", "backlog-acceptance.json");
        using var catalog = JsonDocument.Parse(await File.ReadAllTextAsync(path, cancellationToken));
        IEnumerable<string> assigned = catalog.RootElement.GetProperty("requirements").EnumerateObject()
            .Where(item => item.Value.GetProperty("suite").GetString() == suite).Select(item => item.Name);

        // Act
        IEnumerable<string> covered = assembly.GetTypes()
            .SelectMany(type => type.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(method => method.IsDefined(typeof(TestAttribute)))
            .SelectMany(method => method.GetCustomAttributes<EpicRequirementAttribute>())
            .Select(requirement => requirement.Id)
            .Where(id => id.StartsWith("backlog-", StringComparison.Ordinal) || id.StartsWith("REQ-BLG", StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal);

        // Assert
        await Assert.That(covered).IsEquivalentTo(assigned, CollectionOrdering.Any);
    }
}
