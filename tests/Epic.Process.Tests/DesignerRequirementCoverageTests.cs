using System.Reflection;
using Epic.Testing;

namespace Epic.Process.Tests;

/// <summary>
/// Keeps published-host Designer acceptance rules tied to their compiled tests.
/// </summary>
public sealed class DesignerRequirementCoverageTests
{
    private static IEnumerable<MethodInfo> Sut =>
        DesignerRequirementCoverage.TestCases(typeof(DesignerModuleTests), typeof(DesignerWorkflowTests), typeof(EpicAppTests), typeof(AppDisplayTests))
            .Concat(DesignerRequirementCoverage.TestCases(typeof(WorkspaceWorkflowTests))
                .Where(test => test.Name == nameof(WorkspaceWorkflowTests.OpenEpic_UsesTheWorkspaceLinkedToTheThread)));

    [Test]
    public async Task CompiledTests_CoverEveryAssignedDesignerRequirement(CancellationToken cancellationToken)
    {
        // Arrange
        string[] assigned = await DesignerRequirementCoverage.AssignedAsync("process", cancellationToken);

        // Act
        string[][] coverage = Sut.Select(test => test.GetCustomAttributes<EpicRequirementAttribute>().Select(rule => rule.Id)
            .Where(id => id.StartsWith("designer-", StringComparison.Ordinal)).ToArray()).ToArray();

        // Assert
        await Assert.That(coverage).DoesNotContain(ids => ids.Length == 0);
        await Assert.That(coverage.SelectMany(ids => ids).Distinct()).IsEquivalentTo(assigned, CollectionOrdering.Any);
    }
}
