using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Comments;
using Epic.Connectors.Ado.PullRequests;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.Policy.WebApi;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the Azure DevOps read path: what the three queries project, and which inputs stop before settings,
/// credentials or a connection.
/// </summary>
[Trait("Requirement", "ado-pull-request-adapters")]
public sealed class AdoPullRequestQueryTests
{
    /// <summary>
    /// Projects list, metadata and detail from the provider. Each call opens one connection, uses the Git
    /// client for metadata and both Git and policy clients for detail, then disposes the connection.
    /// </summary>
    [Fact]
    public async Task Queries_ProjectOverviewMetadataAndEvidenceThroughOwnedConnections()
    {
        using var api = new AdoTestApi();
        using var cancellation = new CancellationTokenSource();
        api.Signal = cancellation.Token;
        IPullRequestQueryService service = api.CreateQueries();

        PullRequestPreviewDto listed = Assert.Single(await service.ListActiveAsync(AdoTestApi.Origin, cancellation.Token));
        PullRequestPreviewDto selected = await service.GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellation.Token);
        (PullRequestSnapshotDto observation, PullRequestEvidenceDto evidence) =
            await service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellation.Token);

        Assert.Equal(AdoTestApi.Identity, listed.Observation.Identity);
        Assert.Equal(AdoTestApi.Identity, selected.Observation.Identity);
        Assert.Equal(AdoTestApi.Identity, observation.Identity);
        Assert.Equal("Provider description", selected.Description);
        Assert.Equal("refs/heads/topic", observation.SourceRefName);
        Assert.Equal("refs/heads/main", observation.TargetRefName);
        Assert.Equal("Author", evidence.CreatedBy);
        Assert.Equal("head", Assert.Single(evidence.Commits).Id);
        PullRequestChangeDto change = Assert.Single(evidence.Changes);
        Assert.Equal("/src/file.cs", change.Path);
        Assert.Equal(2, change.AddedLines);
        Assert.Equal("https://dev.azure.com/example/Project/_git/Repository/pullrequest/42?_a=files&path=%2Fsrc%2Ffile.cs", change.WebUrl);
        Assert.Equal(10, Assert.Single(evidence.Reviewers).Vote);
        Assert.True(evidence.Reviewers[0].IsRequired);
        Assert.True(Assert.Single(evidence.Policies).IsBlocking);
        Assert.Equal(2, evidence.RequiredApprovals);
        Assert.Equal(1, evidence.CommentCount);
        Assert.Equal(1, evidence.ActiveThreads);
        Assert.Equal(0, evidence.ResolvedThreads);
        Assert.Equal(3, api.Connections.Count);
        Assert.Equal(new[] { typeof(GitHttpClient) }, api.Connections[0].Clients);
        Assert.Equal(new[] { typeof(GitHttpClient) }, api.Connections[1].Clients);
        Assert.Equal(new[] { typeof(GitHttpClient), typeof(PolicyHttpClient) }, api.Connections[2].Clients);
        Assert.All(api.Connections, connection => Assert.True(connection.IsDisposed));
    }

    /// <summary>
    /// Stamps the list, the preview and the detail with the time of the connector's clock.
    /// </summary>
    [Fact]
    public async Task Queries_StampObservationsWithTheConnectorsClock()
    {
        var now = new DateTimeOffset(2026, 11, 15, 12, 30, 0, TimeSpan.Zero);
        using var api = new AdoTestApi { Clock = new FixedClock(now) };
        IPullRequestQueryService service = api.CreateQueries();

        PullRequestPreviewDto listed = Assert.Single(await service.ListActiveAsync(AdoTestApi.Origin, CancellationToken.None));
        PullRequestPreviewDto selected = await service.GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None);
        (PullRequestSnapshotDto observation, _) = await service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None);

        Assert.Equal(now, listed.Observation.ObservedAtUtc);
        Assert.Equal(now, selected.Observation.ObservedAtUtc);
        Assert.Equal(now, observation.ObservedAtUtc);
    }

    /// <summary>
    /// Refuses an identity whose organization is no Azure DevOps address as invalid input, before settings or
    /// the token are read.
    /// </summary>
    [Theory]
    [InlineData("https://github.com/example")]
    [InlineData("https://dev.azure.com/example/project")]
    [InlineData("http://dev.azure.com/example")]
    [InlineData("example")]
    public async Task Operations_RejectAnIdentityOfAnotherHostBeforeSettings(string organization)
    {
        using var api = new AdoTestApi();
        PullRequestLocatorDto identity = AdoTestApi.Identity with
        {
            Repository = AdoTestApi.Identity.Repository with { Organization = organization }
        };

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            api.CreateQueries().GetAsync(AdoTestApi.Origin, identity, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.Validation, failure.Kind);
        Assert.Equal(0, api.SettingsReads);
        Assert.Equal(0, api.TokenReads);
    }

    /// <summary>
    /// Accepts the repository GUID in D, N and B format and always answers with the canonical identity.
    /// </summary>
    [Theory]
    [InlineData("D")]
    [InlineData("N")]
    [InlineData("B")]
    public async Task Queries_AcceptEquivalentNativeEncodingsAndReturnCanonicalIdentity(string guidFormat)
    {
        using var api = new AdoTestApi();
        var identity = new PullRequestLocatorDto(
            new("ado", "https://example.visualstudio.com",
                AdoTestApi.RepositoryId.ToString(guidFormat).ToUpperInvariant()), "number:00042");

        PullRequestPreviewDto selected = await api.CreateQueries().GetAsync(
            AdoTestApi.Origin, identity, CancellationToken.None);
        (PullRequestSnapshotDto observation, _) = await api.CreateQueries().GetDetailsAsync(
            AdoTestApi.Origin, identity, CancellationToken.None);

        Assert.Equal(AdoTestApi.Identity, selected.Observation.Identity);
        Assert.Equal(AdoTestApi.Identity, observation.Identity);
    }

    /// <summary>
    /// Reports an identity mismatch when the provider answers with another repository or pull request number.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Queries_RejectAnotherRepositoryOrRequestWithIdentityMismatch(bool details)
    {
        foreach (string mismatch in new[] { "repository", "number" })
        {
            using var api = new AdoTestApi();
            api.Git.ReturnedRepositoryId = mismatch == "repository" ? Guid.NewGuid() : AdoTestApi.RepositoryId;
            api.Git.ReturnedNumber = mismatch == "number" ? 43 : 42;
            IPullRequestQueryService service = api.CreateQueries();

            PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
                details
                    ? service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)
                    : service.GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None));

            Assert.Equal(PullRequestFailureKind.IdentityMismatch, failure.Kind);
            Assert.True(Assert.Single(api.Connections).IsDisposed);
        }
    }

    /// <summary>
    /// Rejects a missing, non-positive, overflowing or non-numeric request reference before settings or the
    /// token are read.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("number:0")]
    [InlineData("number:2147483648")]
    [InlineData("external:42")]
    public async Task Operations_RejectInvalidRequestReferencesBeforeSettings(string? reference)
    {
        using var api = new AdoTestApi();
        PullRequestLocatorDto identity = AdoTestApi.Identity with { Reference = reference! };

        await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            api.CreateQueries().GetAsync(AdoTestApi.Origin, identity, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            api.CreateQueries().GetDetailsAsync(AdoTestApi.Origin, identity, CancellationToken.None));
        await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            api.CreateComments().PostAsync(AdoTestApi.Origin, identity, "Body", null, CancellationToken.None));

        Assert.Equal(0, api.SettingsReads);
        Assert.Equal(0, api.TokenReads);
    }

    /// <summary>
    /// Rejects a malformed repository id, and an organization that differs from the origin or from settings,
    /// before the token is read.
    /// </summary>
    [Fact]
    public async Task Operations_RejectInvalidRepositoryOrOrganizationBeforeCredentials()
    {
        foreach (string mismatch in new[] { "guid", "organization", "configured" })
        {
            using var api = new AdoTestApi();
            PullRequestLocatorDto identity = AdoTestApi.Identity with
            {
                Repository = AdoTestApi.Identity.Repository with
                {
                    NativeRepositoryId = mismatch == "guid" ? "invalid" : AdoTestApi.RepositoryId.ToString("D"),
                    Organization = mismatch == "organization" ? "https://dev.azure.com/other" : "https://dev.azure.com/example"
                }
            };
            api.ConfiguredOrganization = mismatch == "configured" ? new Uri("https://dev.azure.com/other") : null;

            await Assert.ThrowsAsync<PullRequestAccessException>(() =>
                api.CreateQueries().GetAsync(AdoTestApi.Origin, identity, CancellationToken.None));
            await Assert.ThrowsAsync<PullRequestAccessException>(() =>
                api.CreateComments().PostAsync(AdoTestApi.Origin, identity, "Body", null, CancellationToken.None));

            Assert.Equal(0, api.TokenReads);
            Assert.Empty(api.Connections);
        }
    }

    /// <summary>
    /// Refuses an origin on an untrusted host with a validation kind, before the token is read.
    /// </summary>
    [Fact]
    public async Task ListActiveAsync_OriginOutsideTrustedHosts_ThrowsBeforeCredentials()
    {
        using var api = new AdoTestApi();

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => api.CreateQueries().ListActiveAsync(
            "https://nested.example.visualstudio.com/Project/_git/Repository", CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.Validation, error.Kind);
        Assert.Equal(0, api.TokenReads);
        Assert.Empty(api.Connections);
    }

    /// <summary>
    /// Honors a cancelled call in all seven operations before settings, token or connection.
    /// </summary>
    [Fact]
    public async Task Operations_ObserveCancellationBeforeReadingSettingsOrCredentials()
    {
        using var api = new AdoTestApi();
        var cancelled = new CancellationToken(canceled: true);
        api.Signal = cancelled;
        var target = new CommentReferenceDto(AdoTestApi.Identity, CommentKind.General, "7", "10");
        IPullRequestQueryService queries = api.CreateQueries();
        IPullRequestCommentService comments = api.CreateComments();
        Func<Task>[] operations =
        [
            () => queries.ListActiveAsync(AdoTestApi.Origin, cancelled),
            () => queries.GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancelled),
            () => queries.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancelled),
            () => comments.PostAsync(AdoTestApi.Origin, AdoTestApi.Identity, "Body", null, cancelled),
            () => comments.ReplyAsync(AdoTestApi.Origin, target, "Reply", cancelled),
            () => comments.EditAsync(AdoTestApi.Origin, target, "Edit", cancelled),
            () => comments.DeleteAsync(AdoTestApi.Origin, target, cancelled)
        ];

        foreach (Func<Task> operation in operations)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(operation);
        }

        Assert.Equal(0, api.SettingsReads);
        Assert.Equal(0, api.TokenReads);
        Assert.Empty(api.Connections);
    }

    /// <summary>
    /// Names the missing delegate when a connector is built without its settings reader or token reader, and
    /// refuses an empty instruction for a missing token.
    /// </summary>
    [Fact]
    public void Create_RejectsMissingConfigurationDependencies()
    {
        Assert.Equal("readConfiguredOrganization", Assert.Throws<ArgumentNullException>(() =>
            AdoConnector.Create(null!, () => null)).ParamName);
        Assert.Equal("readToken", Assert.Throws<ArgumentNullException>(() =>
            AdoConnector.Create(_ => ValueTask.FromResult<Uri?>(null), null!)).ParamName);
        Assert.Equal("missingTokenMessage", Assert.Throws<ArgumentException>(() =>
            AdoConnector.Create(_ => ValueTask.FromResult<Uri?>(null), () => null, " ")).ParamName);
    }

    /// <summary>
    /// Builds every service once and shares one session between them.
    /// </summary>
    [Fact]
    public void Create_ReturnsOneServiceOfEachKind()
    {
        var connector = AdoConnector.Create(_ => ValueTask.FromResult<Uri?>(null), () => null);

        Assert.NotNull(connector.PullRequests);
        Assert.NotNull(connector.Comments);
        Assert.NotNull(connector.Repositories);
        Assert.NotNull(connector.WorkItems);
        Assert.Same(connector.PullRequests, connector.PullRequests);
    }

    /// <summary>
    /// Tells an Azure DevOps origin from any other without reading settings or credentials.
    /// </summary>
    [Theory]
    [InlineData("https://dev.azure.com/example/Project/_git/Repository", true)]
    [InlineData("git@ssh.dev.azure.com:v3/example/Project/Repository", true)]
    [InlineData("https://example.visualstudio.com/Project/_git/Repository", true)]
    [InlineData("https://github.com/team/repo", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Supports_TellsAzureDevOpsOriginsFromOthers(string? origin, bool expected) =>
        Assert.Equal(expected, AdoConnector.Supports(origin));

    /// <summary>
    /// Shows the host's own instruction when no token is configured, and a neutral sentence when the host
    /// gave none.
    /// </summary>
    [Theory]
    [InlineData("Set EPIC_ADO_PAT on the Epic host.", "Set EPIC_ADO_PAT on the Epic host.")]
    [InlineData(null, "No Azure DevOps token is configured.")]
    public async Task Operations_MissingToken_ShowTheHostsInstruction(string? instruction, string expected)
    {
        var connector = AdoConnector.Create(_ => ValueTask.FromResult<Uri?>(null), () => null, instruction);

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            connector.PullRequests.ListActiveAsync(AdoTestApi.Origin, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.MissingCredentials, failure.Kind);
        Assert.Equal(expected, failure.Message);
    }

    /// <summary>
    /// Reports missing credentials as their own kind and opens no connection.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Operations_ReportMissingCredentialsBeforeOpeningConnection(bool write)
    {
        using var api = new AdoTestApi { Token = null };

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            write
                ? api.CreateComments().PostAsync(AdoTestApi.Origin, AdoTestApi.Identity, "Body", null, CancellationToken.None)
                : api.CreateQueries().ListActiveAsync(AdoTestApi.Origin, CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.MissingCredentials, failure.Kind);
        Assert.Empty(api.Connections);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
