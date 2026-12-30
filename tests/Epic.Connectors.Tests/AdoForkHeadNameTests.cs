using Epic.Connectors.Ado.PullRequests;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins that the names of a fork go into the fetch address of a pull request only when each stays one segment.
/// </summary>
[Property("Requirement", "ado-pull-request-adapters")]
public sealed class AdoForkHeadNameTests : IDisposable
{
    private readonly AdoTestApi _api = new();

    public void Dispose() => _api.Dispose();

    /// <summary>
    /// Refuses a fork whose project or repository name would leave its segment of the fetch address.
    /// </summary>
    [Test]
    [Arguments("..", "Ledger")]
    [Arguments("Fork/Project", "Ledger")]
    [Arguments("Fork Project", "..")]
    [Arguments("Fork Project", "Led\\ger")]
    public async Task Head_OfAForkWithANameThatIsNoSegment_IsRefused(string project, string repository, CancellationToken cancellationToken)
    {
        // Arrange
        _api.Git.SourceHead = new string('a', 40);
        _api.Git.ForkRepository = new GitRepository
        {
            Id = new("7ed4f3cd-43bd-4af6-8849-52d66fc15a79"),
            ProjectReference = new() { Name = project },
            Name = repository
        };
        var heads = (IPullRequestHeadReader)_api.CreateQueries();

        // Act
        PullRequestAccessException? failure = await Assert.That(() =>
            heads.ReadHeadAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellationToken)).ThrowsExactly<PullRequestAccessException>();

        // Assert
        await Assert.That(failure!.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
    }
}
