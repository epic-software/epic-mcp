using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Epic.Connectors.Ado;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;
using Xunit;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins repository discovery: what it returns, what it leaves unread until the organization is trusted, and how
/// it reports a failure.
/// </summary>
[Trait("Requirement", "repository-discovery")]
public sealed class AdoRepositoryTests
{
    private const string ProviderText = "provider-detail-that-must-stay-inside";
    private static readonly Uri s_organization = new("https://dev.azure.com/example");

    /// <summary>
    /// Returns the provider's repository id and default branch, and null for a repository without branches.
    /// It opens one connection for the organization from Settings and disposes it.
    /// </summary>
    [Fact]
    public async Task Discovery_PreservesProviderIdentityAndEmptyRepositoryBranches()
    {
        using var git = new DiscoveryGit();
        using var cancellation = new CancellationTokenSource();
        var connections = new List<AdoTestConnection>();
        IRepositoryService service = AdoConnector.Create(
            _ => ValueTask.FromResult<Uri?>(s_organization), () => "test-token",
            createConnection: (organization, token) =>
            {
                Assert.Equal(s_organization, organization);
                Assert.Equal("test-token", token);
                var connection = new AdoTestConnection(git);
                connections.Add(connection);
                return connection;
            }).Repositories;

        IReadOnlyList<RepositoryInfoDto> repositories = await service.ListAsync("Project", cancellation.Token);

        Assert.Equal("Project", git.Project);
        Assert.Equal(cancellation.Token, git.Signal);
        Assert.Equal(git.RepositoryId.ToString("D"), repositories[0].Id);
        Assert.Equal("main", repositories[0].DefaultBranch);
        Assert.Null(repositories[1].DefaultBranch);
        Assert.True(Assert.Single(connections).IsDisposed);
    }

    /// <summary>
    /// Asks for an organization when Settings has none, before the token is read.
    /// </summary>
    [Fact]
    public async Task Discovery_WithoutAnOrganizationInSettings_AsksForOneBeforeCredentials()
    {
        IRepositoryService service = AdoConnector.Create(_ => ValueTask.FromResult<Uri?>(null),
            () => throw new InvalidOperationException("Credentials must remain unread.")).Repositories;

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ListAsync("Project", CancellationToken.None));

        Assert.Contains("organization in Settings", error.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Fails with a validation kind on an untrusted configured organization, before the token is read.
    /// </summary>
    [Fact]
    public async Task Discovery_RejectsUntrustedConfigurationBeforeCredentials()
    {
        IRepositoryService service = AdoConnector.Create(_ => ValueTask.FromResult<Uri?>(new("https://untrusted.example")),
            () => throw new InvalidOperationException("Credentials must remain unread.")).Repositories;

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ListAsync("Project", CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.Validation, error.Kind);
    }

    /// <summary>
    /// Reports a missing token with the host's instruction and opens no connection.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Discovery_WithoutAToken_ShowsTheHostsInstructionAndOpensNoConnection(string? token)
    {
        IRepositoryService service = AdoConnector.Create(_ => ValueTask.FromResult<Uri?>(s_organization), () => token,
            "Set the token on the host.",
            createConnection: (_, _) => throw new InvalidOperationException("No connection may be opened.")).Repositories;

        PullRequestAccessException error = await Assert.ThrowsAsync<PullRequestAccessException>(() => service.ListAsync("Project", CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.MissingCredentials, error.Kind);
        Assert.Equal("Set the token on the host.", error.Message);
    }

    /// <summary>
    /// Honors a cancelled call before settings are read.
    /// </summary>
    [Fact]
    public async Task Discovery_PropagatesCancellationBeforeConfigurationAccess()
    {
        IRepositoryService service = AdoConnector.Create(
            _ => throw new InvalidOperationException("Configuration must remain unread."), () => null).Repositories;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.ListAsync("Project", new CancellationToken(true)));
    }

    /// <summary>
    /// Rejects an empty project name as an argument error.
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Discovery_RejectsAnEmptyScope(string scope)
    {
        using var git = new DiscoveryGit();

        await Assert.ThrowsAsync<ArgumentException>(() => CreateService(git).ListAsync(scope, CancellationToken.None));

        Assert.Null(git.Project);
    }

    /// <summary>
    /// Lets an <see cref="InvalidOperationException"/> from the client surface unchanged.
    /// </summary>
    [Fact]
    public async Task Discovery_DoesNotHideProgrammingErrorsAsProviderFailures()
    {
        var bug = new InvalidOperationException("Programming error.");
        using var git = new DiscoveryGit { Failure = bug };

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            CreateService(git).ListAsync("Project", CancellationToken.None));

        Assert.Same(bug, error);
    }

    /// <summary>
    /// Reports refused credentials with their recovery kind and without the provider's text. The SDK reports
    /// two of them with exceptions that are no service exception.
    /// </summary>
    [Theory]
    [InlineData("unauthorized", PullRequestFailureKind.Authentication)]
    [InlineData("authentication", PullRequestFailureKind.Authentication)]
    [InlineData("forbidden", PullRequestFailureKind.Permission)]
    [InlineData("unavailable", PullRequestFailureKind.Unavailable)]
    [InlineData("timeout", PullRequestFailureKind.Unavailable)]
    public async Task Discovery_RefusedByTheProvider_ReportsTheRecoveryKindWithoutProviderText(string refusal, PullRequestFailureKind expected)
    {
        using var git = new DiscoveryGit
        {
            Failure = refusal switch
            {
                "unauthorized" => new VssUnauthorizedException(ProviderText),
                "authentication" => new VssAuthenticationException(ProviderText),
                "forbidden" => new VssServiceResponseException(HttpStatusCode.Forbidden, ProviderText, null!),
                "timeout" => new OperationCanceledException(ProviderText),
                _ => new VssServiceException(ProviderText)
            }
        };

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            CreateService(git).ListAsync("Project", CancellationToken.None));

        Assert.Equal(expected, failure.Kind);
        Assert.False(failure.WriteMayHaveCompleted);
        Assert.Null(failure.InnerException);
        Assert.DoesNotContain(ProviderText, failure.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Reports a repository without an identity, a name or a usable address as an invalid response.
    /// </summary>
    [Theory]
    [InlineData("id")]
    [InlineData("name")]
    [InlineData("address")]
    [InlineData("entry")]
    [InlineData("list")]
    public async Task Discovery_MalformedRepository_ReportsInvalidResponse(string defect)
    {
        using var git = new DiscoveryGit { Defect = defect };

        PullRequestAccessException failure = await Assert.ThrowsAsync<PullRequestAccessException>(() =>
            CreateService(git).ListAsync("Project", CancellationToken.None));

        Assert.Equal(PullRequestFailureKind.InvalidResponse, failure.Kind);
    }

    /// <summary>
    /// Reports a failed discovery to the connector's activity source with its failure kind and the type of its
    /// cause.
    /// </summary>
    [Fact]
    public async Task Discovery_ReportsAFailureToTheActivitySource()
    {
        var reported = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == AdoConnector.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = reported.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        using Activity trace = new Activity("test").Start();
        using var git = new DiscoveryGit { Failure = new VssUnauthorizedException(ProviderText) };

        await Assert.ThrowsAsync<PullRequestAccessException>(() => CreateService(git).ListAsync("Project", CancellationToken.None));

        Activity operation = Assert.Single(reported, activity => activity.TraceId == trace.TraceId);
        Assert.Equal("ListAsync", operation.DisplayName);
        Assert.Equal(false, operation.GetTagItem("epic.write"));
        Assert.Equal("Authentication", operation.GetTagItem("epic.failure.kind"));
        Assert.Equal(typeof(VssUnauthorizedException).FullName, operation.GetTagItem("error.type"));
    }

    private static IRepositoryService CreateService(DiscoveryGit git) => AdoConnector.Create(
        _ => ValueTask.FromResult<Uri?>(s_organization), () => "test-token",
        createConnection: (_, _) => new AdoTestConnection(git)).Repositories;

    private sealed class DiscoveryGit() : GitHttpClient(new Uri("https://dev.azure.com/example"), new VssBasicCredential("", "test"))
    {
        internal Guid RepositoryId { get; } = Guid.NewGuid();
        internal string? Project { get; private set; }
        internal CancellationToken Signal { get; private set; }
        internal Exception? Failure { get; init; }

        /// <summary>
        /// Names the one thing this provider answers in a shape that cannot be read.
        /// </summary>
        internal string? Defect { get; init; }

        public override Task<List<GitRepository>> GetRepositoriesAsync(string project, bool? includeLinks = null,
            bool? includeAllUrls = null, bool? includeHidden = null, object? userState = null, CancellationToken cancellationToken = default)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            Project = project;
            Signal = cancellationToken;
            if (Defect == "list")
            {
                return Task.FromResult<List<GitRepository>>(null!);
            }

            return Task.FromResult(new List<GitRepository>
            {
                new()
                {
                    Id = Defect == "id" ? Guid.Empty : RepositoryId,
                    Name = Defect == "name" ? " " : "main repository",
                    DefaultBranch = "refs/heads/main",
                    WebUrl = Defect == "address" ? "not an address" : "https://dev.azure.com/example/Project/_git/main"
                },
                Defect == "entry" ? null! : new() { Id = Guid.NewGuid(), Name = "empty repository", WebUrl = "https://dev.azure.com/example/Project/_git/empty" }
            });
        }
    }
}
