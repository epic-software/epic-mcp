using Epic.Testing;
using Xunit;

namespace Epic.ContractTests;

/// <summary>
/// Keeps the compiled Designer contracts aligned with their acceptance rules.
/// </summary>
public sealed class DesignerRequirementCoverageTests
{
    /// <summary>
    /// Verifies the requirement annotations on Designer's application and provider tests.
    /// </summary>
    [Fact]
    public Task DesignerContractTests_CoverTheAssignedRequirements() =>
        DesignerRequirementCoverage.VerifyAsync("contract", TestContext.Current.CancellationToken, typeof(DesignerTests), typeof(DesignerProviderTests));
}
