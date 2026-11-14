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
        AdoPullRequestQueryService service = api.CreateQueries();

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
            AdoPullRequestQueryService service = api.CreateQueries();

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
        AdoPullRequestQueryService queries = api.CreateQueries();
        AdoPullRequestCommentService comments = api.CreateComments();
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
    /// Names the missing delegate when a service is built without its settings reader or token reader.
    /// </summary>
    [Fact]
    public void Constructors_RejectNullConfigurationDependencies()
    {
        Assert.Equal("readConfiguredOrganization", Assert.Throws<ArgumentNullException>(() =>
            new AdoPullRequestQueryService(null!, () => null)).ParamName);
        Assert.Equal("readToken", Assert.Throws<ArgumentNullException>(() =>
            new AdoPullRequestQueryService(_ => ValueTask.FromResult<Uri?>(null), null!)).ParamName);
        Assert.Equal("readConfiguredOrganization", Assert.Throws<ArgumentNullException>(() =>
            new AdoPullRequestCommentService(null!, () => null)).ParamName);
        Assert.Equal("readToken", Assert.Throws<ArgumentNullException>(() =>
            new AdoPullRequestCommentService(_ => ValueTask.FromResult<Uri?>(null), null!)).ParamName);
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
}
