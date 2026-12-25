using System.Reflection;
using Epic.Testing;

namespace Epic.ContractTests;

/// <summary>
/// Keeps the compiled Designer contracts aligned with their acceptance rules.
/// </summary>
public sealed class DesignerRequirementCoverageTests
{
    private static IEnumerable<MethodInfo> Sut =>
        DesignerRequirementCoverage.TestCases(typeof(DesignerTests), typeof(DesignerProviderTests), typeof(DesignerScenarioCreationTests),
                typeof(DesignerEnvelopeTests), typeof(Requests.DesignerRequestStoreTests), typeof(DesignerReading.DesignerReadingTests),
                typeof(DesignerRequests.DesignerRequestConformanceTests), typeof(DesignerRequests.DesignerChangeTests),
                typeof(ConnectedMode.ConnectedDesignerTests), typeof(ConnectedMode.ConnectedDesignerStorageTests),
                typeof(ConnectedMode.ConnectedDesignerModelReadTests),
                typeof(ConnectedMode.ConnectedEvidenceTests), typeof(ConnectedMode.RecordedEvidenceTests),
                typeof(ConnectedMode.RecordedEvidenceRulesTests), typeof(ConnectedMode.ConnectedEvidenceRulesTests))
            .Append(DesignerRequirementCoverage.TestCases(typeof(WorkspaceAccessTests))
                .Single(test => test.Name == nameof(WorkspaceAccessTests.Designer_LimitedHost_ReadsAndWritesOnlyInPermittedWorkspacesWithoutContactingAProvider)))
            .Append(DesignerRequirementCoverage.TestCases(typeof(WorkspaceHostedCommitTests))
                .Single(test => test.Name == nameof(WorkspaceHostedCommitTests.InvokeAsync_CheckoutBindLosesHostedCodeAccess_LeavesCheckoutUnbound)))
            .Append(DesignerRequirementCoverage.TestCases(typeof(WorkspaceHostedCommitTests))
                .Single(test => test.Name == nameof(WorkspaceHostedCommitTests.InvokeAsync_CheckoutOriginChangesDuringVerification_LeavesCheckoutUnbound)));

    [Test]
    public async Task CompiledTests_CoverEveryAssignedDesignerRequirement(CancellationToken cancellationToken)
    {
        // Arrange
        string[] assigned = await DesignerRequirementCoverage.AssignedAsync("contract", cancellationToken);

        // Act
        string[][] coverage = Sut.Select(test => test.GetCustomAttributes<EpicRequirementAttribute>().Select(rule => rule.Id).ToArray()).ToArray();

        // Assert
        await Assert.That(coverage).DoesNotContain(ids => ids.Length == 0);
        await Assert.That(coverage.SelectMany(ids => ids).Distinct()).IsEquivalentTo(assigned, CollectionOrdering.Any);
    }
}
