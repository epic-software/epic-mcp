using System.Reflection;
using Epic.Connectors.GitHub;
using Epic.Reviews.Contracts.PullRequests;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins how the GitHub connector is put together: its public surface, its arguments and the clock it is given.
/// </summary>
[Trait("Requirement", "github-pull-requests")]
public sealed class GitHubConnectorTests
{
    private const string Origin = "https://github.com/team/repo.git";

    /// <summary>
    /// Exposes the entry point and the repository address and nothing else, with no public constructor on
    /// either, and depends on the platform and on Epic contracts only.
    /// </summary>
    [Fact]
    public void Connector_ExposesOnlyTheEntryPointAndTheRepositoryAddress()
    {
        Assembly connector = typeof(GitHubConnector).Assembly;

        Assert.Equal(new[] { typeof(GitHubConnector), typeof(GitHubRepositoryAddress) },
            connector.GetExportedTypes().OrderBy(type => type.Name, StringComparer.Ordinal));
        Assert.Empty(typeof(GitHubConnector).GetConstructors());
        Assert.Empty(typeof(GitHubRepositoryAddress).GetConstructors());
        Assert.All(connector.GetReferencedAssemblies(), reference => Assert.True(
            reference.Name!.StartsWith("System.", StringComparison.Ordinal) || reference.Name.EndsWith(".Contracts", StringComparison.Ordinal),
            $"The connector references {reference.Name}."));
    }

    /// <summary>
    /// Refuses a missing client, a missing token reader and an empty instruction when the connector is built.
    /// </summary>
    [Fact]
    public void Connector_RejectsMissingArgumentsWhenItIsBuilt()
    {
        using var http = new HttpClient();

        Assert.Throws<ArgumentNullException>(() => GitHubConnector.Create(null!, () => "token"));
        Assert.Throws<ArgumentNullException>(() => GitHubConnector.Create(http, null!));
        Assert.Throws<ArgumentException>(() => GitHubConnector.Create(http, () => "token", " "));
    }

    /// <summary>
    /// Stamps list, preview and detail observations with the clock the connector was given.
    /// </summary>
    [Fact]
    public async Task Connector_StampsObservationsWithItsClock()
    {
        var now = new DateTimeOffset(2026, 11, 15, 9, 30, 0, TimeSpan.Zero);
        using var api = new GitHubTestApi
        {
            Respond = (path, body) => path.Contains("/pulls?state=open", StringComparison.Ordinal)
                ? new[] { GitHubTestApi.Pull() }
                : GitHubTestApi.Detail(path, body)
        };
        using GitHubTestConnection connection = api.Connect(clock: new FixedClock(now));

        IReadOnlyList<PullRequestPreviewDto> listed = await connection.PullRequests.ListActiveAsync(Origin, CancellationToken.None);
        PullRequestPreviewDto preview = await connection.PullRequests.GetAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);
        (PullRequestSnapshotDto Observation, PullRequestEvidenceDto Evidence) detail =
            await connection.PullRequests.GetDetailsAsync(Origin, GitHubTestApi.Identity(), CancellationToken.None);

        Assert.Equal(now, Assert.Single(listed).Observation.ObservedAtUtc);
        Assert.Equal(now, preview.Observation.ObservedAtUtc);
        Assert.Equal(now, detail.Observation.ObservedAtUtc);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
