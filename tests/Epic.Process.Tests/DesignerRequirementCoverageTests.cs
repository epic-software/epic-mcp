using Epic.Testing;
using Xunit;

namespace Epic.Process.Tests;

/// <summary>
/// Keeps published-host Designer acceptance rules tied to their compiled tests.
/// </summary>
public sealed class DesignerRequirementCoverageTests
{
    /// <summary>
    /// Verifies the module-selection and authorization requirements are covered.
    /// </summary>
    [Fact]
    public Task DesignerProcessTests_CoverTheAssignedRequirements() =>
        DesignerRequirementCoverage.VerifyAsync("process", TestContext.Current.CancellationToken,
            DesignerRequirementCoverage.TestCases(typeof(DesignerModuleTests)).Concat(
                DesignerRequirementCoverage.TestCases(typeof(EpicAppTests), typeof(WorkspaceContextTests)).Where(test => test.Name is
                    nameof(EpicAppTests.OpenEpic_UsesVisibleModulesAndAdvertisesOneThreadLauncher)
                    or nameof(EpicAppTests.OpenEpic_ToolOnlyDesignerAdvertisesItsBrowserLauncher)
                    or nameof(WorkspaceContextTests.OpenEpic_DesignerReceivesTheLinkedWorkspace))));
}
