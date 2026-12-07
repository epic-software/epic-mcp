using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using Epic.Connectors.Ado;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Contracts.Repositories;
using Epic.Testing;
using Microsoft.TeamFoundation.SourceControl.WebApi;
using Microsoft.VisualStudio.Services.Common;
using Microsoft.VisualStudio.Services.WebApi;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins repository discovery: what it returns, what it leaves unread until the organization is trusted, and how
/// it reports a failure.
/// </summary>
[Property("Requirement", "repository-discovery")]
public sealed class AdoRepositoryTests : IDisposable
{
    private const string ProviderText = "provider-detail-that-must-stay-inside";
    private static readonly Uri s_organization = new("https://dev.azure.com/example");
    private readonly DiscoveryGit _git = new();
    private IRepositoryService Sut => CreateService(_git);

    public void Dispose() => _git.Dispose();

    /// <summary>
    /// Returns the provider's repository id and default branch, and null for a repository without branches.
    /// It opens one connection for the organization from Settings and disposes it.
    /// </summary>
    [Test]
    public async Task Discovery_PreservesProviderIdentityAndEmptyRepositoryBranches()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        var connections = new List<AdoTestConnection>();
        (Uri?, string?) credentials = default;
        IRepositoryService service = FixedProviderCredentials.CreateAdo(
            _ => ValueTask.FromResult<Uri?>(s_organization), () => "test-token",
            createConnection: (organization, token) =>
            {
                credentials = (organization, token);
                var connection = new AdoTestConnection(_git);
                connections.Add(connection);
                return connection;
            }).Repositories;

        // Act
        IReadOnlyList<RepositoryInfoDto> repositories = await service.ListAsync("Project", cancellation.Token);

        // Assert
        await Assert.That(credentials).IsEqualTo((s_organization, "test-token"));
        await Assert.That(_git.Project).IsEqualTo("Project");
        await Assert.That(_git.Signal.CanBeCanceled).IsTrue();
        await Assert.That(repositories[0].Id).IsEqualTo(_git.RepositoryId.ToString("D"));
        await Assert.That(repositories[0].DefaultBranch).IsEqualTo("main");
        await Assert.That(repositories[1].DefaultBranch).IsNull();
        await Assert.That((connections.Single()).IsDisposed).IsTrue();
    }

    /// <summary>
    /// Asks for an organization when Settings has none, before the token is read.
    /// </summary>
    [Test]
    public async Task Discovery_WithoutAnOrganizationInSettings_AsksForOneBeforeCredentials()
    {
        // Arrange
        IRepositoryService service = FixedProviderCredentials.CreateAdo(_ => ValueTask.FromResult<Uri?>(null),
            () => throw new InvalidOperationException("Credentials must remain unread.")).Repositories;

        // Act
        Func<Task> act = () => service.ListAsync("Project", CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Message).Contains("organization in Settings", StringComparison.Ordinal);
    }

    /// <summary>
    /// Fails with a validation kind on an untrusted configured organization, before the token is read.
    /// </summary>
    [Test]
    public async Task Discovery_RejectsUntrustedConfigurationBeforeCredentials()
    {
        // Arrange
        IRepositoryService service = FixedProviderCredentials.CreateAdo(_ => ValueTask.FromResult<Uri?>(new("https://untrusted.example")),
            () => throw new InvalidOperationException("Credentials must remain unread.")).Repositories;

        // Act
        Func<Task> act = () => service.ListAsync("Project", CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.Validation);
    }

    /// <summary>
    /// Reports a missing token with the host's instruction and opens no connection.
    /// </summary>
    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task Discovery_WithoutAToken_ShowsTheHostsInstructionAndOpensNoConnection(string? token)
    {
        // Arrange
        IRepositoryService service = FixedProviderCredentials.CreateAdo(_ => ValueTask.FromResult<Uri?>(s_organization), () => token,
            "Set the token on the host.",
            createConnection: (_, _) => throw new InvalidOperationException("No connection may be opened.")).Repositories;

        // Act
        Func<Task> act = () => service.ListAsync("Project", CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.MissingCredentials);
        await Assert.That(error.Message).IsEqualTo("Set the token on the host.");
    }

    /// <summary>
    /// Honors a cancelled call before settings are read.
    /// </summary>
    [Test]
    public async Task Discovery_PropagatesCancellationBeforeConfigurationAccess()
    {
        // Arrange
        IRepositoryService service = FixedProviderCredentials.CreateAdo(
            _ => throw new InvalidOperationException("Configuration must remain unread."), () => null).Repositories;

        // Act
        Func<Task> act = () => service.ListAsync("Project", new CancellationToken(true));

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
    }

    /// <summary>
    /// Rejects an empty project name as an argument error.
    /// </summary>
    [Test]
    [Arguments("")]
    [Arguments(" ")]
    public async Task Discovery_RejectsAnEmptyScope(string scope)
    {
        // Arrange

        // Act
        Func<Task> act = () => Sut.ListAsync(scope, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>();

        await Assert.That(_git.Project).IsNull();
    }

    /// <summary>
    /// Lets an <see cref="InvalidOperationException"/> from the client surface unchanged.
    /// </summary>
    [Test]
    public async Task Discovery_DoesNotHideProgrammingErrorsAsProviderFailures()
    {
        // Arrange
        var bug = new InvalidOperationException("Programming error.");
        _git.Failure = bug;

        // Act
        Func<Task> act = () =>
            Sut.ListAsync("Project", CancellationToken.None);

        // Assert
        InvalidOperationException error = (await Assert.That(act).ThrowsExactly<InvalidOperationException>())!;

        await Assert.That(error).IsSameReferenceAs(bug);
    }

    /// <summary>
    /// Reports refused credentials with their recovery kind and without the provider's text. The SDK reports
    /// two of them with exceptions that are no service exception.
    /// </summary>
    [Test]
    [Arguments("unauthorized", PullRequestFailureKind.Authentication)]
    [Arguments("authentication", PullRequestFailureKind.Authentication)]
    [Arguments("forbidden", PullRequestFailureKind.Permission)]
    [Arguments("unavailable", PullRequestFailureKind.Unavailable)]
    [Arguments("timeout", PullRequestFailureKind.Unavailable)]
    public async Task Discovery_RefusedByTheProvider_ReportsTheRecoveryKindWithoutProviderText(string refusal, PullRequestFailureKind expected)
    {
        // Arrange
        _git.Failure = refusal switch
        {
            "unauthorized" => new VssUnauthorizedException(ProviderText),
            "authentication" => new VssAuthenticationException(ProviderText),
            "forbidden" => new VssServiceResponseException(HttpStatusCode.Forbidden, ProviderText, null!),
            "timeout" => new OperationCanceledException(ProviderText),
            _ => new VssServiceException(ProviderText)
        };

        // Act
        Func<Task> act = () =>
            Sut.ListAsync("Project", CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(expected);
        await Assert.That(failure.WriteMayHaveCompleted).IsFalse();
        await Assert.That(failure.InnerException).IsNull();
        await Assert.That(failure.ToString()).DoesNotContain(ProviderText, StringComparison.Ordinal);
    }

    /// <summary>
    /// Reports a repository without an identity, a name or a usable address as an invalid response.
    /// </summary>
    [Test]
    [Arguments("id")]
    [Arguments("name")]
    [Arguments("address")]
    [Arguments("entry")]
    [Arguments("list")]
    public async Task Discovery_MalformedRepository_ReportsInvalidResponse(string defect)
    {
        // Arrange
        _git.Defect = defect;

        // Act
        Func<Task> act = () =>
            Sut.ListAsync("Project", CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
    }

    /// <summary>
    /// Reports a failed discovery to the connector's activity source with its failure kind and the type of its
    /// cause.
    /// </summary>
    [Test]
    public async Task Discovery_ReportsAFailureToTheActivitySource()
    {
        // Arrange
        var reported = new ConcurrentQueue<Activity>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == AdoConnector.ActivitySourceName,
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = reported.Enqueue
        };
        ActivitySource.AddActivityListener(listener);
        using Activity trace = new Activity("test").Start();
        _git.Failure = new VssUnauthorizedException(ProviderText);

        // Act
        Func<Task> act = () => Sut.ListAsync("Project", CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<PullRequestAccessException>();

        Activity operation = await Assert.That(reported.Where(activity => activity.TraceId == trace.TraceId)).HasSingleItem();
        await Assert.That(operation.DisplayName).IsEqualTo("ListAsync");
        await Assert.That(operation.GetTagItem("epic.write") is false).IsTrue();
        await Assert.That(operation.GetTagItem("epic.failure.kind")).IsEqualTo("Authentication");
        await Assert.That(operation.GetTagItem("error.type")).IsEqualTo(typeof(VssUnauthorizedException).FullName);
    }

    private static IRepositoryService CreateService(DiscoveryGit git) => FixedProviderCredentials.CreateAdo(
        _ => ValueTask.FromResult<Uri?>(s_organization), () => "test-token",
        createConnection: (_, _) => new AdoTestConnection(git)).Repositories;

    private sealed class DiscoveryGit() : GitHttpClient(new Uri("https://dev.azure.com/example"), new VssBasicCredential("", "test"))
    {
        internal Guid RepositoryId { get; } = Guid.NewGuid();
        internal string? Project { get; private set; }
        internal CancellationToken Signal { get; private set; }
        internal Exception? Failure { get; set; }

        /// <summary>
        /// Names the one thing this provider answers in a shape that cannot be read.
        /// </summary>
        internal string? Defect { get; set; }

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
