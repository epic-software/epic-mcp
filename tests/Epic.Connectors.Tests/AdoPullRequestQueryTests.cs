using System.Net;
using System.Text;
using Epic.Connectors.Ado;
using Epic.Connectors.Ado.Comments;
using Epic.Connectors.Ado.PullRequests;
using Epic.Connectors.Ado.Rest.Addresses;
using Epic.Connectors.Ado.Transport;
using Epic.Providers.Http;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.TeamFoundation.Policy.WebApi;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins the Azure DevOps read path: what the three queries project, and which inputs stop before settings,
/// credentials or a connection.
/// </summary>
[Property("Requirement", "ado-pull-request-adapters")]
public sealed class AdoPullRequestQueryTests : IDisposable
{
    private readonly AdoTestApi _api = new();
    private IPullRequestQueryService Sut => _api.CreateQueries();
    public void Dispose() => _api.Dispose();

    /// <summary>
    /// Reads the provider-reported source branch and commit, and for a fork resolves the source by native ID.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Head_UsesVerifiedSourceRepositoryAndFullRevision(bool fork, CancellationToken cancellationToken)
    {
        _api.Git.SourceHead = new string('a', 40);
        if (fork)
        {
            _api.Git.ForkRepository = new GitRepository
            {
                Id = new("7ed4f3cd-43bd-4af6-8849-52d66fc15a79"),
                ProjectReference = new() { Name = "Fork Project" },
                Name = "Fork Repository",
                RemoteUrl = "https://example.test/forged"
            };
        }

        var heads = (IPullRequestHeadReader)Sut;
        WorkspaceReviewHead head = await heads.ReadHeadAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellationToken);

        await Assert.That(head.Number).IsEqualTo(42);
        await Assert.That(head.Origin).IsEqualTo(AdoTestApi.Origin);
        await Assert.That(head.FetchUrl.AbsoluteUri).IsEqualTo(fork
            ? "https://dev.azure.com/example/Fork%20Project/_git/Fork%20Repository"
            : AdoTestApi.Origin);
        await Assert.That(head.RefName).IsEqualTo("refs/heads/topic");
        await Assert.That(head.Commit.Value).IsEqualTo(_api.Git.SourceHead);
        string[] calls = fork ? ["Read", "ForkRepository"] : ["Read"];
        await Assert.That(_api.Git.Calls).IsEquivalentTo(calls, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Projects list, metadata and detail from the provider. Each call opens one connection, uses the Git
    /// client for metadata and both Git and policy clients for detail, then disposes the connection.
    /// </summary>
    [Test]
    public async Task Queries_ProjectOverviewMetadataAndEvidenceThroughOwnedConnections()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        _api.Signal = cancellation.Token;
        IPullRequestQueryService service = Sut;

        // Act
        IReadOnlyList<PullRequestPreviewDto> actual = await service.ListActiveAsync(AdoTestApi.Origin, cancellation.Token);

        // Assert
        PullRequestPreviewDto listed = await Assert.That(actual).HasSingleItem();
        PullRequestPreviewDto selected = await service.GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellation.Token);
        (PullRequestSnapshotDto observation, PullRequestEvidenceDto evidence) =
            await service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellation.Token);

        await Assert.That(listed.Observation.Identity).IsEqualTo(AdoTestApi.Identity);
        await Assert.That(selected.Observation.Identity).IsEqualTo(AdoTestApi.Identity);
        await Assert.That(observation.Identity).IsEqualTo(AdoTestApi.Identity);
        await Assert.That(selected.Description).IsEqualTo("Provider description");
        await Assert.That(observation.SourceRefName).IsEqualTo("refs/heads/topic");
        await Assert.That(observation.TargetRefName).IsEqualTo("refs/heads/main");
        await Assert.That(evidence.CreatedBy).IsEqualTo("Author");
        await Assert.That((evidence.Commits.Single()).Id).IsEqualTo("head");
        PullRequestChangeDto change = await Assert.That(evidence.Changes).HasSingleItem();
        await Assert.That(change.Path).IsEqualTo("/src/file.cs");
        await Assert.That(change.AddedLines).IsEqualTo(2);
        await Assert.That(change.WebUrl).IsEqualTo("https://dev.azure.com/example/Project/_git/Repository/pullrequest/42?_a=files&path=%2Fsrc%2Ffile.cs");
        await Assert.That((evidence.Reviewers.Single()).Vote).IsEqualTo(10);
        await Assert.That(evidence.Reviewers[0].IsRequired).IsTrue();
        await Assert.That((evidence.Policies.Single()).IsBlocking).IsTrue();
        await Assert.That(evidence.RequiredApprovals).IsEqualTo(2);
        await Assert.That(evidence.CommentCount).IsEqualTo(1);
        await Assert.That(evidence.ActiveThreads).IsEqualTo(1);
        await Assert.That(evidence.ResolvedThreads).IsEqualTo(0);
        await Assert.That(_api.Connections.Count).IsEqualTo(3);
        await Assert.That(_api.Connections[0].Clients).IsEquivalentTo(new[] { typeof(GitHttpClient) }, CollectionOrdering.Matching);
        await Assert.That(_api.Connections[1].Clients).IsEquivalentTo(new[] { typeof(GitHttpClient) }, CollectionOrdering.Matching);
        await Assert.That(_api.Connections[2].Clients).IsEquivalentTo(new[] { typeof(GitHttpClient), typeof(PolicyHttpClient) }, CollectionOrdering.Matching);
        foreach (AdoTestApi.Connection connection in _api.Connections)
        {
            await Assert.That(connection.IsDisposed).IsTrue();
        }
    }

    /// <summary>
    /// Keeps provider continuation pages in commit evidence and rejects a repeated token.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Details_ReadsCommitPagesOrRejectsRepeatedContinuation(bool repeated)
    {
        _api.CommitPages = token => token is null
            ? new([new("head", "Author", "")], "next")
            : new([new("previous", "Author", "")], repeated ? "next" : null);

        if (repeated)
        {
            PullRequestAccessException? failure = await Assert.That(() =>
                Sut.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
            await Assert.That(failure!.Kind).IsEqualTo(PullRequestFailureKind.InvalidResponse);
        }
        else
        {
            (_, PullRequestEvidenceDto evidence) = await Sut.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None);
            await Assert.That(evidence.Commits.Select(commit => commit.Id)).IsEquivalentTo(new[] { "head", "previous" }, CollectionOrdering.Matching);
        }

        await Assert.That(_api.Connections.Single().CommitContinuations).IsEquivalentTo(new string?[] { null, "next" }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Uses the production HTTP decoder for both pages and projects only the evidence the review needs.
    /// </summary>
    [Test]
    public async Task Details_ProductionCommitTransport_ReadsOptionalMetadataAndEscapedContinuation()
    {
        const string continuation = "next /+?=";
        const string token = "fixture-token";
        using var handler = new CommitPagesHandler(continuation);
        using var transport = new AdoTransport(handler, TimeProvider.System);
        using var operation = new ProviderOperation(TimeProvider.System, TimeSpan.FromSeconds(10), CancellationToken.None);
        AdoOrganizationUrl.TryCreate(new Uri("https://dev.azure.com/example"), out AdoOrganizationUrl? organization);
        _api.CommitTransport = new AdoCommitReader(transport, organization!, new ProviderCredential("AzureDevOps", ProviderGrant.Host, token), new(operation));

        (_, PullRequestEvidenceDto evidence) = await Sut.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None);

        await Assert.That(evidence.Commits).IsEquivalentTo(
            new[] { new PullRequestCommitDto("old", "Alice", "First"), new PullRequestCommitDto("head", "Bob", "") },
            CollectionOrdering.Matching);
        const string route = "https://dev.azure.com/example/Project/_apis/git/repositories/Repository/pullRequests/42/commits?api-version=7.1&$top=100";
        await Assert.That(handler.Requests.Select(request => request.Address)).IsEquivalentTo(
            new[] { route, route + "&continuationToken=next%20%2F%2B%3F%3D" }, CollectionOrdering.Matching);
        string authorization = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(":" + token));
        await Assert.That(handler.Requests.Select(request => request.Authorization)).IsEquivalentTo(
            new string?[] { authorization, authorization }, CollectionOrdering.Matching);
    }

    /// <summary>
    /// Reports a sign-in answer to the commit read, a 203 or a redirect, as rejected credentials, as a 401 is. It is
    /// neither followed nor read. The statuses beside those keep their own kinds.
    /// </summary>
    [Test]
    [Arguments(203, PullRequestFailureKind.Authentication)]
    [Arguments(300, PullRequestFailureKind.Authentication)]
    [Arguments(302, PullRequestFailureKind.Authentication)]
    [Arguments(399, PullRequestFailureKind.Authentication)]
    [Arguments(401, PullRequestFailureKind.Authentication)]
    [Arguments(202, PullRequestFailureKind.InvalidResponse)]
    [Arguments(299, PullRequestFailureKind.InvalidResponse)]
    [Arguments(400, PullRequestFailureKind.Validation)]
    public async Task Details_SignInAnswerToTheCommitRead_IsARejectedCredential(int status, PullRequestFailureKind kind,
        CancellationToken cancellationToken)
    {
        // Arrange
        using var handler = new SignInHandler(status);
        using var transport = new AdoTransport(handler, TimeProvider.System);
        using var operation = new ProviderOperation(TimeProvider.System, TimeSpan.FromSeconds(10), cancellationToken);
        AdoOrganizationUrl.TryCreate(new Uri("https://dev.azure.com/example"), out AdoOrganizationUrl? organization);
        _api.CommitTransport = new AdoCommitReader(transport, organization!,
            new ProviderCredential("AzureDevOps", ProviderGrant.Host, "fixture-token"), new(operation));

        // Act
        PullRequestAccessException? failure = await Assert.That(() =>
            Sut.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellationToken)).ThrowsExactly<PullRequestAccessException>();

        // Assert
        await Assert.That(failure!.Kind).IsEqualTo(kind);
        await Assert.That(failure.ToString()).DoesNotContain("sign-in.example", StringComparison.Ordinal);
        await Assert.That(handler.Requests).IsEqualTo(1);
    }

    private sealed class SignInHandler(int status) : HttpMessageHandler
    {
        internal int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            var response = new HttpResponseMessage((HttpStatusCode)status)
            {
                Content = new StringContent("<html>Sign in</html>", Encoding.UTF8, "text/html")
            };
            response.Headers.Location = new Uri("https://sign-in.example/page");
            return Task.FromResult(response);
        }
    }

    private sealed class CommitPagesHandler(string continuation) : HttpMessageHandler
    {
        internal List<(string Address, string? Authorization)> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Requests.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization?.ToString()));
            bool first = Requests.Count == 1;
            string body = first
                ? """{"count":1,"value":[{"commitId":"old","author":{"name":"Alice","date":"optional"},"comment":"First","statuses":[{"state":"succeeded","context":{"name":"build"}}],"changeCounts":{"Edit":2},"changes":[{"changeType":"edit"}]}]}"""
                : """{"count":1,"value":[{"commitId":"head","author":{"name":"Bob"},"comment":null,"statuses":null}]}""";
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            if (first)
            {
                response.Headers.Add("x-ms-continuationtoken", continuation);
            }
            return Task.FromResult(response);
        }
    }

    /// <summary>
    /// Stamps the list, the preview and the detail with the time of the connector's clock.
    /// </summary>
    [Test]
    public async Task Queries_StampObservationsWithTheConnectorsClock()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 11, 15, 12, 30, 0, TimeSpan.Zero);
        _api.Clock = new FixedClock(now);
        IPullRequestQueryService service = Sut;

        // Act
        IReadOnlyList<PullRequestPreviewDto> actual = await service.ListActiveAsync(AdoTestApi.Origin, CancellationToken.None);

        // Assert
        PullRequestPreviewDto listed = await Assert.That(actual).HasSingleItem();
        PullRequestPreviewDto selected = await service.GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None);
        (PullRequestSnapshotDto observation, _) = await service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None);

        await Assert.That(listed.Observation.ObservedAtUtc).IsEqualTo(now);
        await Assert.That(selected.Observation.ObservedAtUtc).IsEqualTo(now);
        await Assert.That(observation.ObservedAtUtc).IsEqualTo(now);
    }

    /// <summary>
    /// Refuses an identity whose organization is no Azure DevOps address as invalid input, before settings or
    /// the token are read.
    /// </summary>
    [Test]
    [Arguments("https://github.com/example")]
    [Arguments("https://dev.azure.com/example/project")]
    [Arguments("http://dev.azure.com/example")]
    [Arguments("example")]
    public async Task Operations_RejectAnIdentityOfAnotherHostBeforeSettings(string organization)
    {
        // Arrange
        PullRequestLocatorDto identity = AdoTestApi.Identity with
        {
            Repository = AdoTestApi.Identity.Repository with { Organization = organization }
        };

        // Act
        Func<Task> act = () =>
            Sut.GetAsync(AdoTestApi.Origin, identity, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.Validation);
        await Assert.That(_api.SettingsReads).IsEqualTo(0);
        await Assert.That(_api.TokenReads).IsEqualTo(0);
    }

    /// <summary>
    /// Accepts the repository GUID in D, N and B format and always answers with the canonical identity.
    /// </summary>
    [Test]
    [Arguments("D")]
    [Arguments("N")]
    [Arguments("B")]
    public async Task Queries_AcceptEquivalentNativeEncodingsAndReturnCanonicalIdentity(string guidFormat)
    {
        // Arrange
        var identity = new PullRequestLocatorDto(
            new("ado", "https://example.visualstudio.com",
                AdoTestApi.RepositoryId.ToString(guidFormat).ToUpperInvariant()), "number:00042");

        PullRequestPreviewDto selected = await Sut.GetAsync(
            AdoTestApi.Origin, identity, CancellationToken.None);

        // Act
        (PullRequestSnapshotDto observation, _) = await Sut.GetDetailsAsync(
            AdoTestApi.Origin, identity, CancellationToken.None);

        // Assert
        await Assert.That(selected.Observation.Identity).IsEqualTo(AdoTestApi.Identity);
        await Assert.That(observation.Identity).IsEqualTo(AdoTestApi.Identity);
    }

    /// <summary>
    /// Reports an identity mismatch when the provider answers with another repository or pull request number.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Queries_RejectAnotherRepositoryOrRequestWithIdentityMismatch(bool details)
    {
        // Arrange

        // Act
        var entries = new[] { "repository", "number" };

        // Assert
        foreach (string mismatch in entries)
        {
            using var api = new AdoTestApi();
            api.Git.ReturnedRepositoryId = mismatch == "repository" ? Guid.NewGuid() : AdoTestApi.RepositoryId;
            api.Git.ReturnedNumber = mismatch == "number" ? 43 : 42;
            IPullRequestQueryService service = api.CreateQueries();

            PullRequestAccessException failure = (await Assert.That(() =>
                details
                    ? service.GetDetailsAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)
                    : service.GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>())!;

            await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.IdentityMismatch);
            await Assert.That((api.Connections.Single()).IsDisposed).IsTrue();
        }
    }

    /// <summary>
    /// Rejects a missing, non-positive, overflowing or non-numeric request reference before settings or the
    /// token are read.
    /// </summary>
    [Test]
    [Arguments(null)]
    [Arguments("number:0")]
    [Arguments("number:2147483648")]
    [Arguments("external:42")]
    public async Task Operations_RejectInvalidRequestReferencesBeforeSettings(string? reference)
    {
        // Arrange
        PullRequestLocatorDto identity = AdoTestApi.Identity with { Reference = reference! };

        // Act
        Func<Task> act = () =>
            Sut.GetAsync(AdoTestApi.Origin, identity, CancellationToken.None);

        // Assert
        await Assert.That(act).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(() =>
            Sut.GetDetailsAsync(AdoTestApi.Origin, identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(() =>
            _api.CreateComments().PostAsync(AdoTestApi.Origin, identity, "Body", null, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();

        await Assert.That(_api.SettingsReads).IsEqualTo(0);
        await Assert.That(_api.TokenReads).IsEqualTo(0);
    }

    /// <summary>
    /// Rejects a malformed repository id, and an organization that differs from the origin or from settings,
    /// before the token is read.
    /// </summary>
    [Test]
    public async Task Operations_RejectInvalidRepositoryOrOrganizationBeforeCredentials()
    {
        // Arrange

        // Act
        var entries = new[] { "guid", "organization", "configured" };

        // Assert
        foreach (string mismatch in entries)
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

            await Assert.That(() =>
                api.CreateQueries().GetAsync(AdoTestApi.Origin, identity, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();
            await Assert.That(() =>
                api.CreateComments().PostAsync(AdoTestApi.Origin, identity, "Body", null, CancellationToken.None)).ThrowsExactly<PullRequestAccessException>();

            await Assert.That(api.TokenReads).IsEqualTo(0);
            await Assert.That(api.Connections).IsEmpty();
        }
    }

    /// <summary>
    /// Refuses an origin on an untrusted host with a validation kind, before the token is read.
    /// </summary>
    [Test]
    public async Task ListActiveAsync_OriginOutsideTrustedHosts_ThrowsBeforeCredentials()
    {
        // Arrange

        // Act
        Func<Task> act = () => Sut.ListActiveAsync(
            "https://nested.example.visualstudio.com/Project/_git/Repository", CancellationToken.None);

        // Assert
        PullRequestAccessException error = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(error.Kind).IsEqualTo(PullRequestFailureKind.Validation);
        await Assert.That(_api.TokenReads).IsEqualTo(0);
        await Assert.That(_api.Connections).IsEmpty();
    }

    /// <summary>
    /// Honors a cancelled call in all seven operations before settings, token or connection.
    /// </summary>
    [Test]
    public async Task Operations_ObserveCancellationBeforeReadingSettingsOrCredentials()
    {
        // Arrange
        var cancelled = new CancellationToken(canceled: true);
        _api.Signal = cancelled;
        var target = new CommentReferenceDto(AdoTestApi.Identity, CommentKind.General, "7", "10");
        IPullRequestQueryService queries = Sut;
        IPullRequestCommentService comments = _api.CreateComments();

        // Act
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

        // Assert
        foreach (Func<Task> operation in operations)
        {
            await Assert.That(operation).Throws<OperationCanceledException>();
        }

        await Assert.That(_api.SettingsReads).IsEqualTo(0);
        await Assert.That(_api.TokenReads).IsEqualTo(0);
        await Assert.That(_api.Connections).IsEmpty();
    }

    /// <summary>
    /// Names the missing delegate when a connector is built without its settings reader or token reader, and
    /// refuses an empty instruction for a missing token.
    /// </summary>
    [Test]
    public async Task Create_RejectsMissingConfigurationDependencies()
    {

        // Act
        // Arrange
        // Assert
        using SocketsHttpHandler handler = AdoTransport.CreatePrimaryHandler();
        using var transport = new AdoTransport(handler, TimeProvider.System);
        var credentials = new FixedProviderCredentials(() => null);
        static ValueTask<Uri?> ReadOrganization(CancellationToken _) => ValueTask.FromResult<Uri?>(null);

        await Assert.That(((await Assert.That(() =>
            AdoConnector.Create(null!, transport, credentials)).ThrowsExactly<ArgumentNullException>())!).ParamName)
            .IsEqualTo("readConfiguredOrganization");
        await Assert.That(((await Assert.That(() =>
            AdoConnector.Create(ReadOrganization, null!, credentials)).ThrowsExactly<ArgumentNullException>())!).ParamName)
            .IsEqualTo("transport");
        await Assert.That(((await Assert.That(() =>
            AdoConnector.Create(ReadOrganization, transport, null!)).ThrowsExactly<ArgumentNullException>())!).ParamName)
            .IsEqualTo("credentials");
        await Assert.That(((await Assert.That(() =>
            AdoConnector.Create(ReadOrganization, transport, credentials, " ")).ThrowsExactly<ArgumentException>())!).ParamName)
            .IsEqualTo("missingTokenMessage");
    }

    /// <summary>
    /// Builds every service once and shares one session between them.
    /// </summary>
    [Test]
    public async Task Create_ReturnsOneServiceOfEachKind()
    {
        // Arrange

        // Act
        AdoConnector connector = FixedProviderCredentials.CreateAdo(_ => ValueTask.FromResult<Uri?>(null), () => null);

        // Assert
        await Assert.That(connector.PullRequests).IsNotNull();
        await Assert.That(connector.Comments).IsNotNull();
        await Assert.That(connector.Repositories).IsNotNull();
        await Assert.That(connector.WorkItems).IsNotNull();
        await Assert.That(connector.PullRequests).IsSameReferenceAs(connector.PullRequests);
    }

    /// <summary>
    /// Tells an Azure DevOps origin from any other without reading settings or credentials.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/example/Project/_git/Repository", true)]
    [Arguments("git@ssh.dev.azure.com:v3/example/Project/Repository", true)]
    [Arguments("https://example.visualstudio.com/Project/_git/Repository", true)]
    [Arguments("https://github.com/team/repo", false)]
    [Arguments("", false)]
    [Arguments(null, false)]
    public async Task Supports_TellsAzureDevOpsOriginsFromOthers(string? origin, bool expected)
    {
        // Arrange

        // Act
        var actual = AdoConnector.Supports(origin);

        // Assert
        await Assert.That(actual).IsEqualTo(expected);
    }

    /// <summary>
    /// Shows the host's own instruction when no token is configured, and a neutral sentence when the host
    /// gave none.
    /// </summary>
    [Test]
    [Arguments("Set EPIC_ADO_PAT on the Epic host.", "Set EPIC_ADO_PAT on the Epic host.")]
    [Arguments(null, "No Azure DevOps token is configured.")]
    public async Task Operations_MissingToken_ShowTheHostsInstruction(string? instruction, string expected)
    {
        // Arrange
        AdoConnector connector = FixedProviderCredentials.CreateAdo(_ => ValueTask.FromResult<Uri?>(null), () => null, instruction);

        // Act
        Func<Task> act = () =>
            connector.PullRequests.ListActiveAsync(AdoTestApi.Origin, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.MissingCredentials);
        await Assert.That(failure.Message).IsEqualTo(expected);
    }

    /// <summary>
    /// Reports missing credentials as their own kind and opens no connection.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Operations_ReportMissingCredentialsBeforeOpeningConnection(bool write)
    {
        // Arrange
        _api.Token = null;

        // Act
        Func<Task> act = () =>
            write
                ? _api.CreateComments().PostAsync(AdoTestApi.Origin, AdoTestApi.Identity, "Body", null, CancellationToken.None)
                : Sut.ListActiveAsync(AdoTestApi.Origin, CancellationToken.None);

        // Assert
        PullRequestAccessException failure = (await Assert.That(act).ThrowsExactly<PullRequestAccessException>())!;

        await Assert.That(failure.Kind).IsEqualTo(PullRequestFailureKind.MissingCredentials);
        await Assert.That(_api.Connections).IsEmpty();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
