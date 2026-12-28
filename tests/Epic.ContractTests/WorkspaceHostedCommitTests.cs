using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Infra.Git;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Designer;
using Epic.Modules.Reviews;
using Epic.Modules.Workspace;
using Epic.Providers.Http;
using Epic.Reviews;
using Epic.Reviews.Composition;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Flag;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Pins hosted checkout verification and Flag registration through production composition, controlled HTTP responses, and real SQLite.
/// </summary>
[Property("Requirement", "hosted-commit-verification")]
public sealed class WorkspaceHostedCommitTests
{
    private const string Commit = "a123456789012345678901234567890123456789";
    private const string OtherCommit = "b123456789012345678901234567890123456789";
    private const string AdoRepositoryId = "10000000-0000-0000-0000-000000000022";
    private const string BoundFlagId = "bound-flag";
    private const string BoundCommitUrl = "https://github.com/original/billing/commit/" + Commit;
    private const string GitHubMetadataApiUrl = "https://api.github.com/repos/original/billing";
    private const string GitHubCommitApiUrl = "https://api.github.com/repositories/42/git/commits/" + Commit;
    private static readonly DateTimeOffset s_raisedAt = new(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);
    private static readonly Uri s_gitHubEndpoint = new("https://github.com/");
    private static readonly Uri s_adoEndpoint = new("https://dev.azure.com/northwind/");
    private static readonly ProviderRepositoryDto s_pinned = new("github", "https://github.com/original", "42");
    private static readonly ProviderRepositoryDto s_transferred = new("github", "https://github.com/current", "42");
    private static readonly ProviderRepositoryDto s_ado = new("ado", "https://dev.azure.com/northwind", AdoRepositoryId);

    /// <summary>
    /// Main activity attributes links only to the retained native repository and the displayed history snapshot.
    /// </summary>
    [Test]
    [Arguments(42, false)]
    [Arguments(73, false)]
    [Arguments(42, true)]
    public async Task ResolveActivityLinks_UsesRetainedIdentityAndRejectsOriginDrift(int observedId, bool changeOrigin)
    {
        const string originUrl = "git@github.com:original/billing.git";
        const string pullApi = "https://api.github.com/repos/original/billing/commits/" + Commit + "/pulls?per_page=10";
        var origin = new CheckoutOrigin(originUrl, expectedCancellation: null, requireSameCancellation: false);
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, originUrl, s_pinned, s_gitHubEndpoint,
            request => request.AbsoluteUri switch
            {
                GitHubMetadataApiUrl => GitHubRepository(observedId, "original", "billing"),
                pullApi => CommitPullRequests(),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            }, originReader: origin);
        RepositoryMainActivityLinks activity = arranged.ActivityLinks(new WorkspaceWire.FixedHistoryReader
        {
            ActivityHistory = new("origin/trunk", "trunk",
                [new(Commit, Commit[..7], "Fix retry (#7)", "Author", "2026-01-01T10:00:00Z")])
        });
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;

        RepositoryActivityLinksRead renamed = await activity.ReadAsync(CatalogSeed.Workspace, CatalogSeed.Repository, "origin/main", Commit, token);
        await Assert.That(renamed.Links).IsEmpty();
        await Assert.That(renamed.Incomplete).IsTrue();
        await Assert.That(arranged.Requests).IsEmpty();

        RepositoryActivityLinksRead stale = await activity.ReadAsync(CatalogSeed.Workspace, CatalogSeed.Repository, "origin/trunk", OtherCommit, token);
        await Assert.That(stale.Links).IsEmpty();
        await Assert.That(stale.Incomplete).IsTrue();
        await Assert.That(arranged.Requests).IsEmpty();

        RepositoryActivityLinksRead result =
            await activity.ReadAsync(CatalogSeed.Workspace, CatalogSeed.Repository, "origin/trunk", Commit, token);
        IReadOnlyDictionary<string, RepositoryActivityLink> links = result.Links;

        if (observedId != 42 || changeOrigin)
        {
            await Assert.That(links).IsEmpty();
            await Assert.That(result.Incomplete).IsTrue();
            await Assert.That(arranged.Requests.Count).IsEqualTo(changeOrigin ? 2 : 1);
            return;
        }

        await Assert.That(result.Incomplete).IsFalse();
        await Assert.That(links[Commit].CommitUrl).IsEqualTo(new Uri(BoundCommitUrl));
        await Assert.That(links[Commit].PullRequestUrl).IsEqualTo(new Uri("https://github.com/original/billing/pull/42"));
        await Assert.That(arranged.Requests.Select(uri => uri.AbsoluteUri))
            .IsEquivalentTo([GitHubMetadataApiUrl, pullApi], CollectionOrdering.Matching);
        await WebPayload.MatchAsync("repository_main_activity_links", "verified",
            ToolResults.Ok(RepositoryMainActivityLinksResult.From(result)), token);

        HttpResponseMessage CommitPullRequests()
        {
            if (changeOrigin)
            {
                origin.Url = "git@github.com:other/replacement.git";
            }

            return JsonResponse(new[]
            {
                new
                {
                    number = 42, merged_at = "2026-01-01T10:00:00Z",
                    @base = new { @ref = "trunk", repo = new { id = 42 } }
                }
            });
        }
    }

    /// <summary>
    /// A native ID mismatch remains visible even when the provider cannot serve refs for the other repository.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_OriginNamesAnotherRepositoryWithTheSameCommit_ReportsIdentityMismatch()
    {
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "https://github.com/current/replacement.git", s_pinned,
            s_gitHubEndpoint, request => request.AbsoluteUri switch
            {
                "https://api.github.com/repos/current/replacement" => GitHubRepository(73, "current", "replacement"),
                "https://api.github.com/repositories/73/branches?per_page=1" => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
                "https://api.github.com/repositories/73/git/commits/" + Commit => JsonResponse(new { sha = Commit }),
                GitHubCommitApiUrl => JsonResponse(new { sha = Commit }),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            });

        HostedCommitVerification result = await arranged.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.IdentityMismatch);
        await Assert.That(result.Source).IsNull();
        await Assert.That((await Assert.That(arranged.Requests).HasSingleItem())!.AbsoluteUri).IsEqualTo("https://api.github.com/repos/current/replacement");
        await Assert.That(arranged.Origin.Reads).IsEqualTo(2);
    }

    /// <summary>
    /// A transferred repository retains its stable ID and verification waits for its exact commit response.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_GitHubRepositoryTransfers_ReturnsTheCurrentIdentityForThePinnedId()
    {
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "git@github.com:current/billing.git", s_pinned, s_gitHubEndpoint,
            (request, token) => request.AbsoluteUri switch
            {
                "https://api.github.com/repos/current/billing" => Task.FromResult(GitHubRepository(42, "current", "billing")),
                "https://api.github.com/repositories/42/git/commits/" + Commit => ReadCommitAsync(token),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            }, credentials: new ProviderCredentials($"{CatalogSeed.Workspace:D}=https://github.com", _ => "fixture-token"),
            expectedAuthorization: "Bearer fixture-token", useProviderPipeline: true);

        Task<HostedCommitVerification> verification = arranged.VerifyAsync(Commit.ToUpperInvariant());
        try
        {
            await Task.WhenAny(verification, requested.Task).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current!.Execution.CancellationToken);
            await Assert.That(requested.Task.IsCompletedSuccessfully).IsTrue();
            await Assert.That(verification.IsCompleted).IsFalse();
        }
        finally
        {
            releaseCommit.TrySetResult();
            // The held provider response must drain before the transport is disposed, even after a failed check.
            await ((Task)verification).WaitAsync(TimeSpan.FromSeconds(5))
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }

        HostedCommitVerification result = await verification.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current!.Execution.CancellationToken);
        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Verified);
        var expectedUrl = new Uri("https://github.com/current/billing/commit/a123456789012345678901234567890123456789");
        await Assert.That(result.Source).IsEqualTo(new VerifiedHostedCommit(s_transferred, s_gitHubEndpoint, Commit, expectedUrl));
        await Assert.That(arranged.Requests.Select(uri => uri.AbsoluteUri)).IsEquivalentTo(["https://api.github.com/repos/current/billing", GitHubCommitApiUrl], CollectionOrdering.Matching);
        await Assert.That(arranged.ReadPinnedIdentity()).IsEqualTo(s_pinned);

        async Task<HttpResponseMessage> ReadCommitAsync(CancellationToken token)
        {
            requested.SetResult();
            await releaseCommit.Task.WaitAsync(token);
            return JsonResponse(new { sha = Commit, html_url = "https://github.com/current/billing/commit/" + Commit });
        }
    }

    /// <summary>
    /// Azure DevOps uses the approved organization and native repository ID to verify the exact commit.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/northwind/", "https://dev.azure.com/northwind/Sales/_git/Billing/commit/" + Commit)]
    [Arguments("https://dev.azure.com/northwind/", "https://dev.azure.com/northwind/_git/Billing/commit/" + Commit)]
    [Arguments("https://northwind.visualstudio.com/", "https://dev.azure.com/northwind/Sales/_git/Billing/commit/" + Commit)]
    [Arguments("https://northwind.visualstudio.com/", "https://dev.azure.com/northwind/_git/Billing/commit/" + Commit)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_AzureDevOpsOriginMatchesPin_ReturnsTheScopedIdentityForTheExactCommit(string registeredEndpoint, string remoteUrl)
    {
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "https://dev.azure.com/northwind/Sales/_git/Billing", s_ado, new Uri(registeredEndpoint),
            request => request.AbsoluteUri switch
            {
                "https://dev.azure.com/northwind/Sales/_apis/git/repositories/Billing?api-version=7.1&" =>
                    JsonResponse(new { id = AdoRepositoryId, name = "Billing", project = new { name = "Sales" } }),
                "https://dev.azure.com/northwind/_apis/git/repositories/" + AdoRepositoryId + "/commits/" + Commit + "?api-version=7.1&" =>
                    JsonResponse(new { commitId = Commit, remoteUrl }),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            });

        HostedCommitVerification result = await arranged.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Verified);
        var expectedUrl = new Uri("https://dev.azure.com/northwind/Sales/_git/Billing/commit/a123456789012345678901234567890123456789");
        await Assert.That(result.Source).IsEqualTo(new VerifiedHostedCommit(s_ado, s_adoEndpoint, Commit, expectedUrl));
        await Assert.That(arranged.Requests.Count).IsEqualTo(2);
    }

    /// <summary>
    /// An unusable browser URL leaves the verified commit and repository identity available.
    /// </summary>
    [Test]
    [Arguments(null)]
    [Arguments("https://elsewhere.example/current/billing/commit/" + Commit)]
    [Arguments("http://github.com/current/billing/commit/" + Commit)]
    [Arguments("https://github.com/original/billing/commit/" + OtherCommit)]
    [Arguments("https://github.com/original/billing/commit/" + Commit + "?redirect=elsewhere")]
    [Arguments("https://github.com/original/other/commit/" + Commit)]
    [Arguments("https://github.com/current/billing/commit/" + Commit)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_ProviderBrowserUrlCannotBeUsed_RetainsVerifiedSourceWithoutLink(string? suppliedUrl)
    {
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "https://github.com/original/billing.git", s_pinned, s_gitHubEndpoint,
            request => request.AbsoluteUri switch
            {
                "https://api.github.com/repos/original/billing" => GitHubRepository(42, "original", "billing"),
                "https://api.github.com/repositories/42/git/commits/" + Commit => JsonResponse(new { sha = Commit, html_url = suppliedUrl }),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            });

        HostedCommitVerification result = await arranged.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Verified);
        await Assert.That(result.Source).IsEqualTo(new VerifiedHostedCommit(s_pinned, s_gitHubEndpoint, Commit, CommitUrl: null));
    }

    /// <summary>
    /// Azure Repos keeps the verified source when the provider URL names another project or repository.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/northwind/Support/_git/Billing/commit/" + Commit)]
    [Arguments("https://dev.azure.com/northwind/_git/Support/commit/" + Commit)]
    [Arguments("https://dev.azure.com/another/Sales/_git/Billing/commit/" + Commit)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_AzureDevOpsBrowserUrlNamesAnotherRepository_KeepsVerifiedSourceWithoutLink(string remoteUrl)
    {
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "https://dev.azure.com/northwind/Sales/_git/Billing", s_ado, s_adoEndpoint,
            request => request.AbsoluteUri switch
            {
                "https://dev.azure.com/northwind/Sales/_apis/git/repositories/Billing?api-version=7.1&" =>
                    JsonResponse(new { id = AdoRepositoryId, name = "Billing", project = new { name = "Sales" } }),
                "https://dev.azure.com/northwind/_apis/git/repositories/" + AdoRepositoryId + "/commits/" + Commit + "?api-version=7.1&" =>
                    JsonResponse(new { commitId = Commit, remoteUrl }),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            });

        HostedCommitVerification result = await arranged.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Verified);
        await Assert.That(result.Source).IsEqualTo(new VerifiedHostedCommit(s_ado, s_adoEndpoint, Commit, CommitUrl: null));
    }

    /// <summary>
    /// An invalid Unicode escape in the optional browser URL does not invalidate the confirmed commit.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_BrowserUrlCannotBeDecoded_RetainsVerifiedSourceWithoutLink()
    {
        using var directory = new TemporaryDirectory();
        string response = $$"""{"sha":"{{Commit}}","html_url":"https://github.com/original/billing/commit/\uD800"}""";
        await using Arrangement arranged = await ArrangeAsync(directory, "https://github.com/original/billing.git", s_pinned, s_gitHubEndpoint,
            request => request.AbsoluteUri switch
            {
                GitHubMetadataApiUrl => GitHubRepository(42, "original", "billing"),
                GitHubCommitApiUrl =>
                    new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(response, Encoding.UTF8, "application/json") },
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            });

        HostedCommitVerification result = await arranged.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Verified);
        await Assert.That(result.Source).IsEqualTo(new VerifiedHostedCommit(s_pinned, s_gitHubEndpoint, Commit, CommitUrl: null));
    }

    /// <summary>
    /// Missing commits, partial responses and a different returned SHA leave the hosted source unavailable.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.NotFound, Commit)]
    [Arguments(HttpStatusCode.PartialContent, Commit)]
    [Arguments(HttpStatusCode.OK, OtherCommit)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_ProviderCannotConfirmExactCommit_LeavesHostedSourceUnavailable(HttpStatusCode status, string responseCommit)
    {
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "https://github.com/original/billing.git", s_pinned, s_gitHubEndpoint,
            request => request.AbsoluteUri switch
            {
                GitHubMetadataApiUrl => GitHubRepository(42, "original", "billing"),
                GitHubCommitApiUrl => JsonResponse(new { sha = responseCommit }, status),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            });

        HostedCommitVerification result = await arranged.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        await Assert.That(arranged.Requests.Select(uri => uri.AbsoluteUri)).IsEquivalentTo([GitHubMetadataApiUrl, GitHubCommitApiUrl], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Both adapters return an absent match for HTTP 404 without reporting a failed provider read.
    /// </summary>
    [Test]
    [Arguments("GitHub", "https://github.com/", "42", "https://api.github.com/repositories/42/git/commits/" + Commit)]
    [Arguments("AzureDevOps", "https://dev.azure.com/northwind/", AdoRepositoryId,
        "https://dev.azure.com/northwind/_apis/git/repositories/" + AdoRepositoryId + "/commits/" + Commit + "?api-version=7.1&")]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyCommitAsync_ProviderHasNoCommit_ReturnsAnAbsentMatch(string provider, string endpoint, string repositoryId, string route)
    {
        var connection = new WorkspaceProviderConnection(new Guid("10000000-0000-0000-0000-000000000033"), CatalogSeed.Workspace,
            provider, new Uri(endpoint));
        var transport = new ProviderTransport((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound)),
            expectedAuthorization: null);
        using var providers = new HostedTestServices(transport, new ProviderCredentials(null, _ => null),
            new UnexpectedProviderFailureLog());
        HostedRepositoryReader reader = providers.Reader;
        GitObjectId commit = CommitId();

        HostedCommitMatch? match = await reader.VerifyCommitAsync(connection, repositoryId, commit, TestContext.Current!.Execution.CancellationToken);

        await Assert.That(match).IsNull();
        await Assert.That(transport.Requests).IsEquivalentTo([new Uri(route)], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Pins the provider failure classification before Workspace translates it to an unavailable source.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.PartialContent, """{"sha":"a123456789012345678901234567890123456789"}""", WorkspaceProviderFailure.Unavailable, "complete the read")]
    [Arguments(HttpStatusCode.OK, """{"sha":"b123456789012345678901234567890123456789"}""", WorkspaceProviderFailure.Unavailable, "different commit")]
    [Arguments(HttpStatusCode.OK, """{"sha":"abbreviated"}""", WorkspaceProviderFailure.InvalidMetadata, "invalid Git object identity")]
    [Arguments(HttpStatusCode.OK, """{}""", WorkspaceProviderFailure.InvalidMetadata, "incomplete repository metadata")]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyCommitAsync_ProviderResponseCannotConfirmCommit_ClassifiesTheFailure(
        HttpStatusCode status, string response, WorkspaceProviderFailure failure, string diagnostic)
    {
        WorkspaceProviderConnection connection = GitHubConnection();
        var transport = new ProviderTransport((_, _) => Task.FromResult(new HttpResponseMessage(status)
        {
            Content = new StringContent(response, Encoding.UTF8, "application/json")
        }), expectedAuthorization: null);
        using var providers = new HostedTestServices(transport, new ProviderCredentials(null, _ => null));
        HostedRepositoryReader reader = providers.Reader;
        GitObjectId commit = CommitId();

        WorkspaceProviderException error = (await Assert.That(() =>
            reader.VerifyCommitAsync(connection, "42", commit, TestContext.Current!.Execution.CancellationToken)).ThrowsExactly<WorkspaceProviderException>())!;

        await Assert.That(error.Failure).IsEqualTo(failure);
        await Assert.That(error.Message).Contains(diagnostic, StringComparison.Ordinal);
        await Assert.That((await Assert.That(transport.Requests).HasSingleItem())!.AbsoluteUri).IsEqualTo(GitHubCommitApiUrl);
    }

    /// <summary>
    /// A transport fault preserves its original exception when the provider read reports unavailability.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyCommitAsync_TransportFails_RetainsTheOriginalCause()
    {
        WorkspaceProviderConnection connection = GitHubConnection();
        var fault = new HttpRequestException("Controlled transport failure.");
        var transport = new ProviderTransport((_, _) => Task.FromException<HttpResponseMessage>(fault), expectedAuthorization: null);
        using var providers = new HostedTestServices(transport, new ProviderCredentials(null, _ => null));
        HostedRepositoryReader reader = providers.Reader;
        GitObjectId commit = CommitId();

        WorkspaceProviderException error = (await Assert.That(() =>
            reader.VerifyCommitAsync(connection, "42", commit, TestContext.Current!.Execution.CancellationToken)).ThrowsExactly<WorkspaceProviderException>())!;

        await Assert.That(error.Failure).IsEqualTo(WorkspaceProviderFailure.Unavailable);
        await Assert.That(error.InnerException).IsNull();
        await Assert.That(error.ToString()).DoesNotContain(fault.Message, StringComparison.Ordinal);
        await Assert.That((await Assert.That(transport.Requests).HasSingleItem())!.AbsoluteUri).IsEqualTo(GitHubCommitApiUrl);
    }

    /// <summary>
    /// A slow metadata response and pending commit lookup share one deadline, after which the Flag retains its local source.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_SharedVerificationBudgetExpiresDuringCommitLookup_PersistsLocalSource()
    {
        const string originUrl = "https://github.com/original/billing.git";
        using var directory = new TemporaryDirectory();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current!.Execution.CancellationToken);
        var origin = new CheckoutOrigin(originUrl, null);
        var metadataRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseMetadata = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commitRequested = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingCommit = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Arrangement arranged = await ArrangeAsync(directory, originUrl, s_pinned, s_gitHubEndpoint,
            (request, token) => request.AbsoluteUri switch
            {
                GitHubMetadataApiUrl => ReadMetadataAsync(token),
                GitHubCommitApiUrl => WaitForCommitAsync(token),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            }, originReader: origin);
        var clock = new VerificationClock();
        var storage = new SqliteFlagStorageService(ReviewAdapters.UnitOfWork(Path.Combine(directory.Path, "epic.db")));
        var flags = new FlagRegistrationService(storage, new ReviewsWorkspaceAssignments(arranged.Catalog), clock, arranged.Verifier);
        var request = new RegisterFlag("slow-provider", CatalogSeed.Workspace, CatalogSeed.Repository, "Concern",
            "A local commit under review.", "Raiser", Commit, new EvidencePayload(), Branch: "topic");

        Task<RegisteredFlag> registration = flags.RegisterAsync(request, caller.Token);
        RegisteredFlag result;
        try
        {
            await metadataRequested.Task.WaitAsync(TimeSpan.FromSeconds(5), caller.Token);
            Action expire = clock.Expiration ?? throw new InvalidOperationException("The verification deadline was not started.");
            releaseMetadata.SetResult();

            CancellationToken commitToken = await commitRequested.Task.WaitAsync(TimeSpan.FromSeconds(5), caller.Token);
            await Assert.That(ReferenceEquals(clock.Expiration, expire)).IsTrue();
            await Assert.That(registration.IsCompleted).IsFalse();
            expire();

            result = await registration.WaitAsync(TimeSpan.FromSeconds(5), caller.Token);
            await Assert.That(commitToken.IsCancellationRequested).IsTrue();
            await Assert.That(caller.IsCancellationRequested).IsFalse();
        }
        finally
        {
            await caller.CancelAsync();
            // Preserve any original assertion failure while the canceled registration finishes.
            await ((Task)registration).WaitAsync(TimeSpan.FromSeconds(5))
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }

        await Assert.That(result.Id).IsEqualTo(request.FlagId);
        RetainedFlag retained = (await Assert.That(await storage.FindAsync(new(result.Id), TestContext.Current!.Execution.CancellationToken)).IsTypeOf<RetainedFlag>())!;
        await Assert.That(retained.Flag.Source).IsEqualTo(new FlagSource("topic", Commit));
        await Assert.That(arranged.Requests.Select(uri => uri.AbsoluteUri)).IsEquivalentTo([GitHubMetadataApiUrl, GitHubCommitApiUrl], CollectionOrdering.Matching);

        async Task<HttpResponseMessage> ReadMetadataAsync(CancellationToken token)
        {
            metadataRequested.SetResult();
            await releaseMetadata.Task.WaitAsync(token);
            return GitHubRepository(42, "original", "billing");
        }

        Task<HttpResponseMessage> WaitForCommitAsync(CancellationToken token)
        {
            commitRequested.SetResult(token);
            return pendingCommit.Task.WaitAsync(token);
        }
    }

    /// <summary>
    /// An approved workspace PAT qualifies both provider reads before the registered Flag tool persists the observation.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/northwind/", null)]
    [Arguments("https://northwind.visualstudio.com/", "https://dev.azure.com/northwind/Sales/_git/Billing/commit/" + Commit)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task InvokeAsync_PrivateHostedOriginWithScopedPat_PersistsVerifiedFlagSource(string endpoint, string? browserUrl)
    {
        using var directory = new TemporaryDirectory();
        var credentials = new ProviderCredentials($"{CatalogSeed.Workspace:D}=https://dev.azure.com/northwind",
            name => name == "EPIC_ADO_PAT" ? "synthetic-flag-pat" : null);
        const string metadataUrl = "https://dev.azure.com/northwind/Sales/_apis/git/repositories/Billing?api-version=7.1&";
        const string commitUrl = "https://dev.azure.com/northwind/_apis/git/repositories/" + AdoRepositoryId + "/commits/" + Commit + "?api-version=7.1&";
        var origin = new CheckoutOrigin("https://dev.azure.com/northwind/Sales/_git/Billing", null);
        await using Arrangement arranged = await ArrangeAsync(directory, origin.Url, s_ado, new Uri(endpoint),
            request => request.AbsoluteUri switch
            {
                metadataUrl => JsonResponse(new { id = AdoRepositoryId, name = "Billing", project = new { name = "Sales" } }),
                commitUrl => JsonResponse(new { commitId = Commit, remoteUrl = browserUrl }),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            }, originReader: origin, credentials: credentials, expectedAuthorization: "Basic OnN5bnRoZXRpYy1mbGFnLXBhdA==", useProviderPipeline: true);
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        string database = Path.Combine(directory.Path, "epic.db");
        const string flagId = "scoped-flag";
        var arguments = new
        {
            request = new
            {
                FlagId = flagId,
                WorkspaceId = CatalogSeed.Workspace,
                RepositoryId = CatalogSeed.Repository,
                Title = "Concern",
                ShortDescription = "A private commit under review.",
                RaisedBy = "Raiser",
                Commit,
                Branch = "topic",
                Evidence = new EvidencePayload()
            }
        };

        CallToolResult result = await RegisteredTools.InvokeAsync(new ReviewsModule(), services =>
        {
            services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
            services.AddSingleton(arranged.Catalog);
            services.AddSingleton(arranged.Verifier);
            services.AddSingleton<TimeProvider>(new VerificationClock());
            services.AddReviewsCore(database);
        }, "reviews_flag_register", arguments, token);

        await Assert.That(result.IsError == true).IsFalse();
        await Assert.That(result.StructuredContent!.Value.GetProperty("id").GetString()).IsEqualTo(flagId);
        await Assert.That(result.StructuredContent.Value.GetProperty("status").GetString()).IsEqualTo("Raised");
        await Assert.That(result.StructuredContent.Value.GetProperty("revisionId").GetString()).IsEqualTo("flag-scoped-flag");
        var flags = new SqliteFlagStorageService(ReviewAdapters.UnitOfWork(database));
        RetainedFlag retained = (await Assert.That(await flags.FindAsync(new(flagId), token)).IsTypeOf<RetainedFlag>())!;
        await Assert.That(retained.Flag.Source).IsEqualTo(new FlagSource("topic", Commit, new("ado", "https://dev.azure.com/northwind", AdoRepositoryId,
            s_adoEndpoint, browserUrl is null ? null : new Uri(browserUrl))));
        await Assert.That(retained.Flag.RaisedAt).IsEqualTo(s_raisedAt);
        await Assert.That(arranged.Requests.Select(uri => uri.AbsoluteUri)).IsEquivalentTo([metadataUrl, commitUrl], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Workspace owns the observed identity and retains a replacement reader's link only when it names that exact commit.
    /// </summary>
    [Test]
    [Arguments("current/billing/commit/" + Commit, null)]
    [Arguments("http://github.com/current/billing/commit/" + Commit, null)]
    [Arguments("https://example.test/current/billing/commit/" + Commit, null)]
    [Arguments("https://github.com/current/another/commit/" + Commit, null)]
    [Arguments("https://github.com/current/billing/commit/" + OtherCommit, null)]
    [Arguments("https://github.com/current/billing/commit/" + Commit, "https://github.com/current/billing/commit/" + Commit)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_ReplacementCommitReaderSuppliesLink_PersistsOnlyVerifiedSource(string suppliedLink, string? expectedLink)
    {
        const string originUrl = "https://github.com/current/billing.git";
        const string flagId = "replacement-reader";
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        using var directory = new TemporaryDirectory();
        var reader = new ReplacementCommitReader(new Uri(suppliedLink, UriKind.RelativeOrAbsolute));
        var origin = new CheckoutOrigin(originUrl, null);
        await using Arrangement arranged = await ArrangeAsync(directory, originUrl, s_pinned, s_gitHubEndpoint,
            request => request.AbsoluteUri == "https://api.github.com/repos/current/billing"
                ? GitHubRepository(42, "current", "billing")
                : throw new InvalidOperationException($"Unexpected provider route {request}."),
            originReader: origin, commitReader: reader);
        var storage = new SqliteFlagStorageService(ReviewAdapters.UnitOfWork(Path.Combine(directory.Path, "epic.db")));
        var flags = new FlagRegistrationService(storage, new ReviewsWorkspaceAssignments(arranged.Catalog), new VerificationClock(), arranged.Verifier);
        var request = new RegisterFlag(flagId, CatalogSeed.Workspace, CatalogSeed.Repository, "Concern",
            "A reviewed commit in the transferred repository.", "Raiser", Commit.ToUpperInvariant(), new EvidencePayload(), Branch: "topic");
        Uri? expectedUrl = expectedLink is null ? null : new Uri(expectedLink);

        RegisteredFlag result = await flags.RegisterAsync(request, token);

        RetainedFlag retained = (await Assert.That(await storage.FindAsync(new(result.Id), token)).IsTypeOf<RetainedFlag>())!;
        var expectedRepository = new FlagHostedRepository("github", "https://github.com/current", "42", s_gitHubEndpoint, expectedUrl);
        await Assert.That(retained.Flag.Source).IsEqualTo(new FlagSource("topic", Commit, expectedRepository));
        (WorkspaceProviderConnection connection, string nativeRepositoryId, string sha, CancellationToken verificationToken) = (await Assert.That(reader.Requests).HasSingleItem())!;
        HostedRepository pin = (await Assert.That(arranged.Catalog.FindRepository(CatalogSeed.Repository, token)!.HostedRepositories).HasSingleItem())!;
        await Assert.That(connection).IsEqualTo(new WorkspaceProviderConnection(pin.ConnectionId, CatalogSeed.Workspace, "GitHub", s_gitHubEndpoint));
        await Assert.That((nativeRepositoryId, sha)).IsEqualTo(("42", Commit));
        await Assert.That(verificationToken).IsEqualTo(origin.ObservedCancellation);
        await Assert.That((await Assert.That(arranged.Requests).HasSingleItem())!.AbsoluteUri).IsEqualTo("https://api.github.com/repos/current/billing");
    }

    /// <summary>
    /// Designer checks current code access before verifying or saving an origin binding.
    /// </summary>
    [Test]
    [EpicRequirement("designer-checkout-binding")]
    public async Task InvokeAsync_CheckoutBindLosesHostedCodeAccess_LeavesCheckoutUnbound()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        using var directory = new TemporaryDirectory();
        bool codeAvailable = true;
        await using Arrangement arranged = await ArrangeBindingWorkflowAsync(directory, null,
            () => codeAvailable ? GitHubBranches() : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        Guid sourceId = await RegisterHostedSourceAsync(arranged, token);
        codeAvailable = false;
        int setupRequests = arranged.Requests.Count;

        CallToolResult result = await RegisteredTools.InvokeAsync(new DesignerModule(), arranged.ConfigureDesigner, "designer_checkout_bind",
            new { WorkspaceId = CatalogSeed.Workspace, RepositoryId = CatalogSeed.Repository, SourceId = sourceId }, token);

        await Assert.That(result.IsError).IsTrue();
        TextContentBlock error = (await Assert.That((await Assert.That(result.Content).HasSingleItem())!).IsTypeOf<TextContentBlock>())!;
        await Assert.That(error.Text).Contains("could not complete the read", StringComparison.OrdinalIgnoreCase);
        await Assert.That(arranged.Catalog.FindRepository(CatalogSeed.Repository, token)!.HostedRepositories).IsEmpty();
        await Assert.That(arranged.Origin.Reads).IsEqualTo(0);
        await Assert.That(arranged.Requests.Skip(setupRequests).Select(uri => uri.AbsoluteUri)).IsEquivalentTo(["https://api.github.com/repositories/42", "https://api.github.com/repositories/42/branches?per_page=1"], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A checkout that changes during provider identity resolution cannot retain the previous origin.
    /// </summary>
    [Test]
    [EpicRequirement("designer-checkout-binding")]
    public async Task InvokeAsync_CheckoutOriginChangesDuringVerification_LeavesCheckoutUnbound()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        using var directory = new TemporaryDirectory();
        CheckoutOrigin? origin = null;
        await using Arrangement arranged = await ArrangeBindingWorkflowAsync(directory, null, onOriginLookup: () =>
        {
            if (origin is not null)
            {
                origin.Url = "https://github.com/different/billing.git";
            }
        });
        Guid sourceId = await RegisterHostedSourceAsync(arranged, token);
        origin = arranged.Origin;

        CallToolResult result = await RegisteredTools.InvokeAsync(new DesignerModule(), arranged.ConfigureDesigner, "designer_checkout_bind",
            new { WorkspaceId = CatalogSeed.Workspace, RepositoryId = CatalogSeed.Repository, SourceId = sourceId }, token);

        await Assert.That(result.IsError).IsTrue();
        await Assert.That(origin.Reads).IsEqualTo(2);
        await Assert.That(arranged.Catalog.FindRepository(CatalogSeed.Repository, token)!.HostedRepositories).IsEmpty();
    }

    /// <summary>
    /// The Flag detail wire response projects the URL retained after binding the checkout through Designer.
    /// </summary>
    [Test]
    [Arguments(BoundCommitUrl)]
    [Arguments(null)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task InvokeAsync_FlagDetailAfterDesignerCheckoutBind_ReturnsStoredSource(string? browserUrl)
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeBindingWorkflowAsync(directory, browserUrl);
        await BindAndRaiseAsync(arranged, token);
        int requestCount = arranged.Requests.Count;

        JsonElement detail = await ReadReviewsAsync(arranged, "reviews_flag_detail",
            new { WorkspaceId = CatalogSeed.Workspace, FlagId = BoundFlagId }, token);

        await AssertWireSourceAsync(detail.GetProperty("summary"), browserUrl);
        await Assert.That(arranged.Requests.Count).IsEqualTo(requestCount);
    }

    /// <summary>
    /// The Flag list wire response projects the same optional URL without repeating provider verification.
    /// </summary>
    [Test]
    [Arguments(BoundCommitUrl)]
    [Arguments(null)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task InvokeAsync_FlagListAfterDesignerCheckoutBind_ReturnsStoredSource(string? browserUrl)
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeBindingWorkflowAsync(directory, browserUrl);
        await BindAndRaiseAsync(arranged, token);
        int requestCount = arranged.Requests.Count;

        JsonElement list = await ReadReviewsAsync(arranged, "reviews_findings_list",
            new { WorkspaceId = CatalogSeed.Workspace }, token);

        JsonElement summary = (await Assert.That(list.GetProperty("flags").GetProperty("items").EnumerateArray()).HasSingleItem())!;
        await AssertWireSourceAsync(summary, browserUrl);
        await Assert.That(arranged.Requests.Count).IsEqualTo(requestCount);
    }

    /// <summary>
    /// A valid local SHA survives an unsupported Azure DevOps locator or stored connection endpoint.
    /// </summary>
    [Test]
    [Arguments("https://dev.azure.com/northwind/Sales/_git/Cost%2FEstimate", "https://dev.azure.com/northwind/")]
    [Arguments("https://dev.azure.com/northwind/Sales/_git/Billing", "https://dev.azure.com/northwind/extra")]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_HostedSourceCannotBeResolved_RetainsTheLocalSource(string originUrl, string endpoint)
    {
        using var directory = new TemporaryDirectory();
        var origin = new CheckoutOrigin(originUrl, null);
        await using Arrangement arranged = await ArrangeAsync(directory, origin.Url, s_ado, new Uri(endpoint),
            request => throw new InvalidOperationException($"Unexpected provider route {request}."), originReader: origin);
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        var storage = new SqliteFlagStorageService(ReviewAdapters.UnitOfWork(Path.Combine(directory.Path, "epic.db")));
        var flags = new FlagRegistrationService(storage, new ReviewsWorkspaceAssignments(arranged.Catalog), new VerificationClock(), arranged.Verifier);
        var request = new RegisterFlag("unsupported-origin", CatalogSeed.Workspace, CatalogSeed.Repository, "Concern",
            "A local commit under review.", "Raiser", Commit, new EvidencePayload(), Branch: "topic");

        RegisteredFlag receipt = await flags.RegisterAsync(request, token);

        RetainedFlag retained = (await Assert.That(await storage.FindAsync(new(receipt.Id), token)).IsTypeOf<RetainedFlag>())!;
        await Assert.That(retained.Flag.Source).IsEqualTo(new FlagSource("topic", Commit));
        await Assert.That(retained.Flag.RaisedAt).IsEqualTo(s_raisedAt);
        await Assert.That(arranged.Requests).IsEmpty();
        await Assert.That(arranged.Origin.Reads).IsEqualTo(1);
    }

    /// <summary>
    /// Workspace access prevents a hidden checkout from reaching Git or a provider.
    /// </summary>
    [Test]
    public async Task VerifyAsync_WorkspaceIsOutsideHostScope_LeavesHostedSourceUnavailableWithoutAccessingOrigin()
    {
        var access = WorkspaceAccess.Only(new Guid("10000000-0000-0000-0000-000000000011"));
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "https://github.com/original/billing.git", s_pinned, s_gitHubEndpoint,
            request => throw new InvalidOperationException($"Unexpected provider route {request}."), access);

        HostedCommitVerification result = await arranged.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        await Assert.That(arranged.Requests).IsEmpty();
        await Assert.That(arranged.Origin.Reads).IsEqualTo(0);
    }

    /// <summary>
    /// Origin, path and retained binding drift each invalidate an in-flight provider observation.
    /// </summary>
    [Test]
    [Arguments(CheckoutChange.Origin)]
    [Arguments(CheckoutChange.Path)]
    [Arguments(CheckoutChange.Binding)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_CheckoutChangesDuringCommitLookup_LeavesHostedSourceUnavailable(CheckoutChange change)
    {
        var origin = new CheckoutOrigin("https://github.com/original/billing.git", TestContext.Current!.Execution.CancellationToken);
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, origin.Url, s_pinned, s_gitHubEndpoint, async (request, token) =>
        {
            switch (request.AbsoluteUri)
            {
                case GitHubMetadataApiUrl:
                    return GitHubRepository(42, "original", "billing");
                case GitHubCommitApiUrl:
                    await ChangeCheckoutAsync(token);
                    return JsonResponse(new { sha = Commit });
                default:
                    throw new InvalidOperationException($"Unexpected provider route {request}.");
            }
        }, originReader: origin);

        HostedCommitVerification result = await arranged.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        await Assert.That(origin.Reads).IsEqualTo(2);

        async Task ChangeCheckoutAsync(CancellationToken token)
        {
            if (change == CheckoutChange.Origin)
            {
                origin.Url = "https://github.com/current/replacement.git";
                return;
            }

            await using EpicDbContext db = EpicDbContextFactory.Create(Path.Combine(directory.Path, "epic.db"));
            int updated = change switch
            {
                CheckoutChange.Path => await db.Database.ExecuteSqlAsync(
                    $"UPDATE WorkspaceRepositories SET CheckoutPath = {Path.Combine(directory.Path, "replacement")} WHERE RepositoryId = {CatalogSeed.Repository}", token),
                CheckoutChange.Binding => await db.Database.ExecuteSqlAsync(
                    $"UPDATE RepositoryRemotes SET RepositoryLocator = 'current/billing' WHERE RepositoryId = {CatalogSeed.Repository}", token),
                _ => throw new ArgumentOutOfRangeException(nameof(change), change, "The fixture cannot apply this checkout change.")
            };
            await Assert.That(updated).IsEqualTo(1);
        }
    }

    /// <summary>
    /// Identifies the checkout fact that changes while the provider response is pending.
    /// </summary>
    public enum CheckoutChange
    {
        /// <summary>
        /// Changes the Git origin.
        /// </summary>
        Origin,

        /// <summary>
        /// Changes the registered checkout path.
        /// </summary>
        Path,

        /// <summary>
        /// Changes the stored hosted binding.
        /// </summary>
        Binding
    }

    /// <summary>
    /// Caller cancellation reaches the pending HTTP request before the provider's own deadline.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task VerifyAsync_CallerCancelsDuringCommitLookup_PropagatesCancellation()
    {
        using var directory = new TemporaryDirectory();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current!.Execution.CancellationToken);
        var origin = new CheckoutOrigin("https://github.com/original/billing.git", caller.Token);
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commitResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var transportCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Arrangement arranged = await ArrangeAsync(directory, origin.Url, s_pinned, s_gitHubEndpoint,
            (request, token) => request.AbsoluteUri switch
            {
                GitHubMetadataApiUrl => Task.FromResult(GitHubRepository(42, "original", "billing")),
                GitHubCommitApiUrl => WaitForCommitAsync(token),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            }, originReader: origin);

        Task<HostedCommitVerification> verification = arranged.VerifyAsync(cancellationToken: caller.Token);
        bool commitWasPending;
        try
        {
            await Task.WhenAny(verification, requested.Task).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current!.Execution.CancellationToken);
            commitWasPending = requested.Task.IsCompletedSuccessfully && !verification.IsCompleted;
        }
        finally
        {
            await caller.CancelAsync();
        }

        await transportCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current!.Execution.CancellationToken);
        await Assert.That(() =>
            verification.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current!.Execution.CancellationToken)).Throws<OperationCanceledException>();
        await Assert.That(commitWasPending).IsTrue();
        await Assert.That(verification.IsCanceled).IsTrue();
        await Assert.That(origin.Reads).IsEqualTo(1);

        async Task<HttpResponseMessage> WaitForCommitAsync(CancellationToken token)
        {
            requested.SetResult();
            try
            {
                return await commitResponse.Task.WaitAsync(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                transportCanceled.SetResult();
                throw;
            }
        }
    }

    /// <summary>
    /// An unlinked checkout cannot select a provider, so its origin remains unread.
    /// </summary>
    [Test]
    public async Task VerifyAsync_CheckoutHasNoHostedBinding_LeavesSourceUnavailableWithoutAccessingOrigin()
    {
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "https://github.com/original/billing.git", null, s_gitHubEndpoint,
            request => throw new InvalidOperationException($"Unexpected provider route {request}."));

        HostedCommitVerification result = await arranged.VerifyAsync();

        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        await Assert.That(arranged.Origin.Reads).IsEqualTo(0);
        await Assert.That(arranged.Requests).IsEmpty();
    }

    /// <summary>
    /// A valid local SHA survives an Azure DevOps origin that cannot be used as a hosted locator.
    /// </summary>
    [Test]
    public async Task RegisterAsync_AzureDevOpsOriginCannotBeUsedAsHostedLocator_RetainsTheLocalSource(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        var origin = new CheckoutOrigin("https://dev.azure.com/northwind/Sales/_git/Cost%2FEstimate", expectedCancellation: null);
        await using Arrangement arranged = await ArrangeAsync(directory, origin.Url, s_ado, s_adoEndpoint,
            request => throw new InvalidOperationException($"Unexpected provider route {request}."), originReader: origin);
        var storage = new SqliteFlagStorageService(ReviewAdapters.UnitOfWork(Path.Combine(directory.Path, "epic.db")));
        var flags = new FlagRegistrationService(storage, new ReviewsWorkspaceAssignments(arranged.Catalog), new VerificationClock(), arranged.Verifier);
        var request = new RegisterFlag("unsupported-origin", CatalogSeed.Workspace, CatalogSeed.Repository, "Concern",
            "A local commit under review.", "Raiser", Commit, new EvidencePayload(), Branch: "topic");

        RegisteredFlag receipt = await flags.RegisterAsync(request, cancellationToken);

        // Act
        RetainedFlag? actual = await storage.FindAsync(new(receipt.Id), cancellationToken);

        // Assert
        RetainedFlag retained = (await Assert.That(actual).IsTypeOf<RetainedFlag>())!;
        await Assert.That(retained.Flag.Source).IsEqualTo(new FlagSource("topic", Commit));
        await Assert.That(retained.Flag.RaisedAt).IsEqualTo(s_raisedAt);
        await Assert.That(arranged.Requests).IsEmpty();
        await Assert.That(arranged.Origin.Reads).IsEqualTo(1);
    }


    /// <summary>
    /// Invalid commit IDs are rejected before checkout access.
    /// </summary>
    [Test]
    [Arguments("a123456")]
    [Arguments("z123456789012345678901234567890123456789")]
    public async Task VerifyAsync_CommitIsNotAFullObjectId_RejectsBeforeAccessingOrigin(string commit, CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "https://github.com/original/billing.git", s_pinned, s_gitHubEndpoint,
            request => throw new InvalidOperationException($"Unexpected provider route {request}."));

        // Act
        Func<Task> act = () => arranged.Verifier.VerifyAsync(CatalogSeed.Workspace, CatalogSeed.Repository, commit, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentOutOfRangeException>().WithParameterName(nameof(commit));

        await Assert.That(arranged.Origin.Reads).IsEqualTo(0);
        await Assert.That(arranged.Requests).IsEmpty();
    }


    private static WorkspaceProviderConnection GitHubConnection() =>
        new(new Guid("10000000-0000-0000-0000-000000000033"), CatalogSeed.Workspace, "GitHub", s_gitHubEndpoint);

    private static GitObjectId CommitId()
    {
        return GitObjectId.TryParse(Commit, out GitObjectId? commit)
            ? commit
            : throw new InvalidOperationException("The fixture commit must be a full Git object ID.");
    }

    private static Task<Arrangement> ArrangeBindingWorkflowAsync(TemporaryDirectory directory, string? browserUrl,
        Func<HttpResponseMessage>? readBranches = null, Action? onOriginLookup = null) =>
        ArrangeAsync(directory, "https://github.com/original/billing.git", null, s_gitHubEndpoint,
            request =>
            {
                if (request.AbsoluteUri == "https://api.github.com/repos/original/billing")
                {
                    onOriginLookup?.Invoke();
                }

                return request.AbsoluteUri switch
                {
                    "https://api.github.com/repos/original/billing" or "https://api.github.com/repositories/42" =>
                        GitHubRepository(42, "original", "billing"),
                    "https://api.github.com/repositories/42/branches?per_page=1" => readBranches?.Invoke() ?? GitHubBranches(),
                    "https://api.github.com/repositories/42/git/commits/" + Commit =>
                        JsonResponse(new { sha = Commit, html_url = browserUrl }),
                    _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
                };
            });

    private static HttpResponseMessage GitHubBranches() =>
        JsonResponse(new[] { new { name = "topic", commit = new { sha = Commit }, @protected = false } });

    private static async Task<Guid> RegisterHostedSourceAsync(Arrangement arranged, CancellationToken token)
    {
        var designer = new DesignerModule();
        JsonElement provider = await InvokeToolAsync(designer, arranged.ConfigureDesigner, "designer_provider_register",
            new { request = new { WorkspaceId = CatalogSeed.Workspace, Provider = "github", ServiceUrl = s_gitHubEndpoint } }, token);
        JsonElement source = await InvokeToolAsync(designer, arranged.ConfigureDesigner, "designer_git_source_register",
            new
            {
                request = new
                {
                    WorkspaceId = CatalogSeed.Workspace,
                    ProviderConnectionId = provider.GetProperty("id").GetGuid(),
                    RepositoryLocator = "original/billing"
                }
            }, token);
        return source.GetProperty("id").GetGuid();
    }

    private static async Task BindAndRaiseAsync(Arrangement arranged, CancellationToken token)
    {
        Guid sourceId = await RegisterHostedSourceAsync(arranged, token);
        JsonElement bound = await InvokeToolAsync(new DesignerModule(), arranged.ConfigureDesigner, "designer_checkout_bind",
            new { WorkspaceId = CatalogSeed.Workspace, RepositoryId = CatalogSeed.Repository, SourceId = sourceId }, token);
        await Assert.That(bound.GetProperty("saved").GetBoolean()).IsTrue();
        await Assert.That(arranged.ReadPinnedIdentity()).IsEqualTo(s_pinned);

        arranged.Origin.ExpectRegistrationCancellation();
        JsonElement flag = await InvokeToolAsync(new ReviewsModule(), arranged.ConfigureReviews, "reviews_flag_register",
            new
            {
                request = new
                {
                    FlagId = BoundFlagId,
                    WorkspaceId = CatalogSeed.Workspace,
                    RepositoryId = CatalogSeed.Repository,
                    Title = "Concern",
                    ShortDescription = "A commit in the linked repository.",
                    RaisedBy = "Raiser",
                    Commit,
                    Branch = "topic",
                    Evidence = new EvidencePayload()
                }
            }, token);
        await Assert.That(flag.GetProperty("id").GetString()).IsEqualTo(BoundFlagId);
    }

    private static Task<JsonElement> ReadReviewsAsync(Arrangement arranged, string tool, object arguments, CancellationToken token)
    {
        var reviews = new ReviewsModule();
        reviews.AttachToApp(new WorkspaceModule().AppResourceUri);
        return InvokeToolAsync(reviews, arranged.ConfigureReviews, tool, arguments, token);
    }

    private static async Task<JsonElement> InvokeToolAsync(IMcpModule module, Action<IServiceCollection> configure,
        string tool, object arguments, CancellationToken token)
    {
        CallToolResult result = await RegisteredTools.InvokeAsync(module, configure, tool, arguments, token);
        await Assert.That(result.IsError == true).IsFalse();
        return (await Assert.That(result.StructuredContent).IsTypeOf<JsonElement>())!;
    }

    private static async Task AssertWireSourceAsync(JsonElement summary, string? browserUrl)
    {
        await Assert.That(summary.GetProperty("id").GetString()).IsEqualTo(BoundFlagId);
        JsonElement source = summary.GetProperty("source");
        await Assert.That(source.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)).IsEquivalentTo(["branch", "commit", "commitUrl"], CollectionOrdering.Matching);
        await Assert.That(source.GetProperty("branch").GetString()).IsEqualTo("topic");
        await Assert.That(source.GetProperty("commit").GetString()).IsEqualTo(Commit);
        await Assert.That(source.GetProperty("commitUrl").GetString()).IsEqualTo(browserUrl);
    }

    private static HttpResponseMessage GitHubRepository(int id, string owner, string name) =>
        JsonResponse(new { id, owner = new { login = owner }, name });

    private static HttpResponseMessage JsonResponse(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };

    private static Task<Arrangement> ArrangeAsync(TemporaryDirectory directory, string origin, ProviderRepositoryDto? pinned, Uri endpoint,
        Func<Uri, HttpResponseMessage> respond, WorkspaceAccess? access = null, CheckoutOrigin? originReader = null,
        ProviderCredentials? credentials = null, string? expectedAuthorization = null, IWorkspaceHostedCommitReader? commitReader = null,
        bool useProviderPipeline = false) =>
        ArrangeAsync(directory, origin, pinned, endpoint, (request, _) => Task.FromResult(respond(request)), access, originReader,
            credentials, expectedAuthorization, commitReader, useProviderPipeline);

    private static async Task<Arrangement> ArrangeAsync(TemporaryDirectory directory, string origin, ProviderRepositoryDto? pinned, Uri endpoint,
        Func<Uri, CancellationToken, Task<HttpResponseMessage>> respond, WorkspaceAccess? access = null, CheckoutOrigin? originReader = null,
        ProviderCredentials? credentials = null, string? expectedAuthorization = null, IWorkspaceHostedCommitReader? commitReader = null,
        bool useProviderPipeline = false)
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        string database = Path.Combine(directory.Path, "epic.db");
        await TestDatabase.CreateAsync(database, cancellationToken: token);
        await CatalogSeed.EnsureRepositoryAsync(database, cancellationToken: token);
        string checkoutPath = Path.Combine(directory.Path, "checkout");
        Directory.CreateDirectory(checkoutPath);
        await using (EpicDbContext db = EpicDbContextFactory.Create(database))
        {
            await db.Database.ExecuteSqlAsync($"UPDATE WorkspaceRepositories SET CheckoutPath = {checkoutPath}", token);
        }

        if (pinned is not null)
        {
            await PinAsync(database, pinned, endpoint, token);
        }

        var storageRegistrations = new ServiceCollection();
        storageRegistrations.AddWorkspacePersistence(database, access ?? WorkspaceAccess.Unrestricted);
        ServiceProvider storage = storageRegistrations.BuildServiceProvider();
        var registrations = new ServiceCollection();
        if (commitReader is not null)
        {
            registrations.AddSingleton(commitReader);
        }

        new WorkspaceModule().ConfigureServices(registrations);
        registrations.AddSingleton(storage.GetRequiredService<IWorkspaceHostedRemoteStore>());
        registrations.AddSingleton(storage.GetRequiredService<IWorkspaceProviderConnections>());
        registrations.AddSingleton(storage.GetRequiredService<IWorkspaceProviderConnectionReader>());
        CheckoutOrigin checkoutOrigin = originReader ?? new CheckoutOrigin(origin, token);
        checkoutOrigin.ExpectedPath = checkoutPath;
        registrations.AddSingleton<IWorkspaceCheckoutOriginReader>(checkoutOrigin);
        var transport = new ProviderTransport(respond, expectedAuthorization);
        ProviderCredentials policy = credentials ?? new ProviderCredentials(null, _ => null);
        if (useProviderPipeline)
        {
            registrations.AddSingleton<IProviderCredentials>(policy);
            registrations.UseScriptedProvider(endpoint.Host == "github.com"
                ? ProviderEndpoint.GitHub : ProviderEndpoint.AzureDevOps, () => transport);
        }
        else
        {
            registrations.AddSingleton(_ => new HostedTestServices(transport, policy));
            registrations.AddSingleton(provider => provider.GetRequiredService<HostedTestServices>().Reader);
        }
        return new Arrangement(database, storage, registrations.BuildServiceProvider(), checkoutOrigin, transport.Requests);
    }

    private static async Task PinAsync(string database, ProviderRepositoryDto pinned, Uri endpoint, CancellationToken cancellationToken)
    {
        var registrations = new ServiceCollection();
        registrations.AddWorkspacePersistence(database, WorkspaceAccess.Unrestricted);
        await using ServiceProvider storage = registrations.BuildServiceProvider();
        IWorkspaceHostedRemoteStore pins = storage.GetRequiredService<IWorkspaceHostedRemoteStore>();
        bool gitHub = pinned.Provider == "github";
        WorkspaceProviderConnection connection = (await Assert.That(storage.GetRequiredService<IWorkspaceProviderConnections>()
            .Register(CatalogSeed.Workspace, gitHub ? "GitHub" : "AzureDevOps", endpoint, cancellationToken)).IsTypeOf<WorkspaceProviderConnection>())!;
        HostedCheckoutSnapshot checkout = (await Assert.That(pins.ReadCheckout(CatalogSeed.Workspace, CatalogSeed.Repository, cancellationToken)).IsTypeOf<HostedCheckoutSnapshot>())!;
        var remote = new HostedRemoteIdentity(pinned, gitHub ? "original/billing" : "Sales/Billing",
            new Uri(endpoint, gitHub ? "original/billing.git" : "Sales/_git/Billing"));
        await Assert.That(pins.TryBind(CatalogSeed.Workspace, CatalogSeed.Repository, checkout, connection.Id, remote, cancellationToken)).IsEqualTo(HostedBindOutcome.Bound);
    }

    private sealed class CheckoutOrigin(string url, CancellationToken? expectedCancellation, bool requireSameCancellation = true) : IWorkspaceCheckoutOriginReader
    {
        /// <summary>
        /// Supplies the origin visible to the verifier, including changes while a provider read is pending.
        /// </summary>
        internal string Url { get; set; } = url;

        /// <summary>
        /// Pins the checkout path the verifier may read.
        /// </summary>
        internal string? ExpectedPath { get; set; }

        /// <summary>
        /// Pins the forwarded token when the test supplies it directly.
        /// </summary>
        internal CancellationToken? ExpectedCancellation { get; private set; } = expectedCancellation;

        /// <summary>
        /// Records the token used by verification so other ports can be checked against it.
        /// </summary>
        internal CancellationToken? ObservedCancellation { get; private set; }

        /// <summary>
        /// Starts a new operation whose linked deadline token is assigned by registration.
        /// </summary>
        internal void ExpectRegistrationCancellation()
        {
            ExpectedCancellation = null;
            ObservedCancellation = null;
        }

        /// <summary>
        /// Counts origin reads so early exits and the final drift check are observable.
        /// </summary>
        internal int Reads { get; private set; }

        /// <summary>
        /// Returns the scenario's origin after checking the checkout path and forwarded token.
        /// </summary>
        public Task<string?> ReadAsync(string checkoutPath, CancellationToken cancellationToken)
        {
            if (checkoutPath != ExpectedPath || !cancellationToken.CanBeCanceled
                || (requireSameCancellation && (ExpectedCancellation ?? ObservedCancellation) is { } expected && cancellationToken != expected))
            {
                throw new InvalidOperationException("The origin read did not use the arranged checkout and token.");
            }
            ObservedCancellation = cancellationToken;
            cancellationToken.ThrowIfCancellationRequested();
            Reads++;
            return Task.FromResult<string?>(Url);
        }
    }

    /// <summary>
    /// Keeps the registration budget under test control while leaving the production transport timer in place.
    /// </summary>
    private sealed class VerificationClock : TimeProvider
    {
        /// <summary>
        /// Exposes the current expiration so the test can check that metadata and commit share it.
        /// </summary>
        internal Action? Expiration { get; private set; }

        /// <summary>
        /// Supplies a reproducible raising time while the test controls deadline expiry.
        /// </summary>
        public override DateTimeOffset GetUtcNow() => s_raisedAt;

        /// <summary>
        /// Captures the production deadline so a pending provider can be canceled without a wall-clock wait.
        /// </summary>
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime != TimeSpan.FromSeconds(5) || period != Timeout.InfiniteTimeSpan)
            {
                throw new InvalidOperationException("The verification budget must use a one-shot five-second timer.");
            }
            Expiration = () => callback(state);
            return base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, period);
        }
    }

    /// <summary>
    /// Confirms requests through the replacement reader port and supplies a URL for Workspace to verify.
    /// </summary>
    private sealed class ReplacementCommitReader(Uri? candidate) : IWorkspaceHostedCommitReader
    {
        /// <summary>
        /// Records the exact connection, repository, commit and token that Workspace asked the reader to check.
        /// </summary>
        internal List<(WorkspaceProviderConnection Connection, string NativeRepositoryId, string Commit, CancellationToken Token)> Requests { get; } = [];

        /// <inheritdoc />
        public Uri NormalizeServiceUrl(string provider, Uri serviceUrl) => HostedRepositoryReader.NormalizeEndpoint(provider, serviceUrl);

        /// <summary>
        /// Completes the controlled verification with its optional browser URL.
        /// </summary>
        public Task<HostedCommitMatch?> VerifyCommitAsync(WorkspaceProviderConnection connection, string nativeRepositoryId, GitObjectId commit,
            CancellationToken cancellationToken)
        {
            Requests.Add((connection, nativeRepositoryId, commit.Value, cancellationToken));
            return Task.FromResult<HostedCommitMatch?>(new HostedCommitMatch(candidate));
        }
    }

    // A missing hosted commit is common while a reviewer is working locally.
    private sealed class UnexpectedProviderFailureLog : ILogger
    {
        IDisposable? ILogger.BeginScope<TState>(TState state) => null;

        bool ILogger.IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        void ILogger.Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => throw new InvalidOperationException(formatter(state, exception), exception);
    }

    private sealed class ProviderTransport(Func<Uri, CancellationToken, Task<HttpResponseMessage>> respond, string? expectedAuthorization) : HttpMessageHandler
    {
        /// <summary>
        /// Captures the provider URLs in dispatch order.
        /// </summary>
        internal List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method != HttpMethod.Get || request.Headers.Authorization?.ToString() != expectedAuthorization)
            {
                throw new InvalidOperationException("The provider request did not use the arranged method and authorization.");
            }

            Uri uri = request.RequestUri ?? throw new InvalidOperationException("The provider request requires a URI.");
            Requests.Add(uri);
            return respond(uri, cancellationToken);
        }
    }

    /// <summary>
    /// Rejects any attempt to decide the Flag in a read or binding scenario.
    /// </summary>
    private sealed class UnusedDecisionActor : IHostActor
    {
        /// <summary>
        /// Fails if the tool attempts to attribute a decision.
        /// </summary>
        public string Name => throw new InvalidOperationException("The scenario does not decide a Flag.");
    }

    private sealed class Arrangement(string database, ServiceProvider storage, ServiceProvider host, CheckoutOrigin origin,
        IReadOnlyList<Uri> requests) : IAsyncDisposable
    {
        /// <summary>
        /// Exposes the provider request sequence for assertions on routing and request count.
        /// </summary>
        internal IReadOnlyList<Uri> Requests => requests;

        /// <summary>
        /// Exposes the controlled Git origin for assertions on checkout reads.
        /// </summary>
        internal CheckoutOrigin Origin => origin;

        /// <summary>
        /// Supplies the production catalog over the isolated scenario database.
        /// </summary>
        internal IWorkspaceCatalogQueryService Catalog => storage.GetRequiredService<IWorkspaceCatalogQueryService>();

        /// <summary>
        /// Resolves the verification port from the production Workspace registration.
        /// </summary>
        internal IWorkspaceHostedCommitVerifier Verifier => host.GetRequiredService<IWorkspaceHostedCommitVerifier>();

        /// <summary>
        /// Resolves Main activity links with the same provider registrations as the host.
        /// </summary>
        internal RepositoryMainActivityLinks ActivityLinks(IRepositoryHistoryReader reader) =>
            ActivatorUtilities.CreateInstance<RepositoryMainActivityLinks>(host, reader);

        /// <summary>
        /// Composes Designer tools with the production binding and repository readers over the scenario database.
        /// </summary>
        internal void ConfigureDesigner(IServiceCollection services)
        {
            DesignerModule.ConfigureServices(services, database);
            services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
            services.AddSingleton(Catalog);
            services.AddSingleton(storage.GetRequiredService<IWorkspaceProviderConnections>());
            services.AddSingleton(storage.GetRequiredService<IWorkspaceProviderConnectionReader>());
            services.AddSingleton(host.GetRequiredService<IWorkspaceHostedCheckoutBinding>());
            services.AddSingleton(host.GetRequiredService<IWorkspaceHostedRepositories>());
        }

        /// <summary>
        /// Composes Reviews registration and reads over the same database and controlled Workspace verifier.
        /// </summary>
        internal void ConfigureReviews(IServiceCollection services)
        {
            services.AddReviewsCore(database);
            services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
            services.AddSingleton<IGitOriginQueryService, GitOriginQueryService>();
            services.AddSingleton<IPullRequestCommentService>(new RoutingPullRequestServices([]));
            services.AddSingleton<IRepositoryIssueService>(new RoutingRepositoryIssueService([]));
            services.AddSingleton<IHostActor>(new UnusedDecisionActor());
            services.AddSingleton(Catalog);
            services.AddSingleton(Verifier);
            services.AddSingleton<TimeProvider>(new VerificationClock());
        }

        /// <summary>
        /// Reads the persisted repository identity to detect unintended binding changes.
        /// </summary>
        internal ProviderRepositoryDto? ReadPinnedIdentity() =>
            Catalog.FindRepository(CatalogSeed.Repository, TestContext.Current!.Execution.CancellationToken)!.HostedRepositories.Single().Identity;

        /// <summary>
        /// Verifies the requested commit for the fixture checkout with the supplied caller token.
        /// </summary>
        internal Task<HostedCommitVerification> VerifyAsync(string commit = Commit, CancellationToken? cancellationToken = null) =>
            Verifier.VerifyAsync(CatalogSeed.Workspace, CatalogSeed.Repository, commit, cancellationToken ?? TestContext.Current!.Execution.CancellationToken);

        /// <summary>
        /// Disposes the hosted services and storage before the scenario directory is removed.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            await host.DisposeAsync();
            await storage.DisposeAsync();
        }
    }
}
