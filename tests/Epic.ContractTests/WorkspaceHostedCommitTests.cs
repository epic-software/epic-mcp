using System.Net;
using System.Net.Http.Json;
using Epic.Database.Migrations;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Reviews;
using Epic.Modules.Workspace;
using Epic.Reviews;
using Epic.Reviews.Composition;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Flag;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Providers;
using Epic.Workspace.Data.Sql;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Pins hosted checkout verification and Flag registration through production composition, controlled HTTP responses, and real SQLite.
/// </summary>
[Property("Requirement", "hosted-commit-verification")]
public sealed class WorkspaceHostedCommitTests
{
    private IWorkspaceHostedCommitVerifier Sut { get; set; } = null!;

    private const string Commit = "a123456789012345678901234567890123456789";
    private const string OtherCommit = "b123456789012345678901234567890123456789";
    private const string AdoRepositoryId = "10000000-0000-0000-0000-000000000022";
    private static readonly DateTimeOffset s_raisedAt = new(2026, 5, 6, 7, 8, 9, TimeSpan.Zero);
    private static readonly Uri s_gitHubEndpoint = new("https://github.com/");
    private static readonly Uri s_adoEndpoint = new("https://dev.azure.com/northwind/");
    private static readonly ProviderRepositoryDto s_pinned = new("github", "https://github.com/original", "42");
    private static readonly ProviderRepositoryDto s_transferred = new("github", "https://github.com/current", "42");
    private static readonly ProviderRepositoryDto s_ado = new("ado", "https://dev.azure.com/northwind", AdoRepositoryId);

    /// <summary>
    /// A native ID mismatch remains visible even when the provider cannot serve refs for the other repository.
    /// </summary>
    [Test]
    public async Task VerifyAsync_OriginNamesAnotherRepositoryWithTheSameCommit_ReportsIdentityMismatch(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "https://github.com/current/replacement.git", s_pinned,
            s_gitHubEndpoint, request => request.AbsolutePath switch
            {
                "/repos/current/replacement" => GitHubRepository(73, "current", "replacement"),
                "/repositories/73/branches" => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
                "/repositories/73/git/commits/" + Commit => JsonResponse(new { sha = Commit }),
                "/repositories/42/git/commits/" + Commit => JsonResponse(new { sha = Commit }),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            });

        // Act
        HostedCommitVerification result = await Sut.VerifyAsync(CatalogSeed.Workspace, CatalogSeed.Repository, Commit, cancellationToken);

        // Assert
        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.IdentityMismatch);
        await Assert.That(result.Source).IsNull();
        await Assert.That(arranged.Requests.Single().AbsolutePath).IsEqualTo("/repos/current/replacement");
        await Assert.That(arranged.Origin.Reads).IsEqualTo(2);
    }

    /// <summary>
    /// A transferred repository retains its stable ID and verification waits for its exact commit response.
    /// </summary>
    [Test]
    public async Task VerifyAsync_GitHubRepositoryTransfers_ReturnsTheCurrentIdentityForThePinnedId(CancellationToken cancellationToken)
    {
        // Arrange
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseCommit = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "git@github.com:current/billing.git", s_pinned, s_gitHubEndpoint,
            (request, token) => request.AbsoluteUri switch
            {
                "https://api.github.com/repos/current/billing" => Task.FromResult(GitHubRepository(42, "current", "billing")),
                "https://api.github.com/repositories/42/git/commits/" + Commit => ReadCommitAsync(token),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            });

        Task<HostedCommitVerification> verification = Sut.VerifyAsync(CatalogSeed.Workspace, CatalogSeed.Repository, Commit.ToUpperInvariant(), cancellationToken);
        bool commitWasPending;
        try
        {
            await Task.WhenAny(verification, requested.Task).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            commitWasPending = requested.Task.IsCompletedSuccessfully && !verification.IsCompleted;
        }
        finally
        {
            releaseCommit.SetResult();
        }

        // Act
        HostedCommitVerification result = await verification;

        // Assert
        await Assert.That(commitWasPending).IsTrue();
        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Verified);
        await Assert.That(result.Source).IsEqualTo(new VerifiedHostedCommit(s_transferred, s_gitHubEndpoint, Commit));
        await Assert.That(arranged.Requests.Count).IsEqualTo(2);
        await Assert.That(arranged.ReadPinnedIdentity()).IsEqualTo(s_pinned);

        async Task<HttpResponseMessage> ReadCommitAsync(CancellationToken token)
        {
            requested.SetResult();
            await releaseCommit.Task.WaitAsync(token);
            return JsonResponse(new { sha = Commit });
        }
    }

    /// <summary>
    /// Azure DevOps uses the approved organization and native repository ID to verify the exact commit.
    /// </summary>
    [Test]
    public async Task VerifyAsync_AzureDevOpsOriginMatchesPin_ReturnsTheScopedIdentityForTheExactCommit(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "https://dev.azure.com/northwind/Sales/_git/Billing", s_ado, s_adoEndpoint,
            request => request.AbsoluteUri switch
            {
                "https://dev.azure.com/northwind/Sales/_apis/git/repositories/Billing?api-version=7.1&" =>
                    JsonResponse(new { id = AdoRepositoryId, name = "Billing", project = new { name = "Sales" } }),
                "https://dev.azure.com/northwind/_apis/git/repositories/" + AdoRepositoryId + "/commits/" + Commit + "?api-version=7.1&" =>
                    JsonResponse(new { commitId = Commit }),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            });

        // Act
        HostedCommitVerification result = await Sut.VerifyAsync(CatalogSeed.Workspace, CatalogSeed.Repository, Commit, cancellationToken);

        // Assert
        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Verified);
        await Assert.That(result.Source).IsEqualTo(new VerifiedHostedCommit(s_ado, s_adoEndpoint, Commit));
        await Assert.That(arranged.Requests.Count).IsEqualTo(2);
    }

    /// <summary>
    /// Missing commits, partial responses and a different returned SHA leave the hosted source unavailable.
    /// </summary>
    [Test]
    [Arguments(HttpStatusCode.NotFound, Commit)]
    [Arguments(HttpStatusCode.PartialContent, Commit)]
    [Arguments(HttpStatusCode.OK, OtherCommit)]
    public async Task VerifyAsync_ProviderCannotConfirmExactCommit_LeavesHostedSourceUnavailable(HttpStatusCode status, string responseCommit, CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "https://github.com/original/billing.git", s_pinned, s_gitHubEndpoint,
            request => request.AbsolutePath switch
            {
                "/repos/original/billing" => GitHubRepository(42, "original", "billing"),
                "/repositories/42/git/commits/" + Commit => JsonResponse(new { sha = responseCommit }, status),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            });

        // Act
        HostedCommitVerification result = await Sut.VerifyAsync(CatalogSeed.Workspace, CatalogSeed.Repository, Commit, cancellationToken);

        // Assert
        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        await Assert.That(arranged.Requests.Select(uri => uri.AbsolutePath)).IsEquivalentTo(["/repos/original/billing", "/repositories/42/git/commits/" + Commit], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A slow metadata response and pending commit lookup share one deadline, after which the Flag retains its local source.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_SharedVerificationBudgetExpiresDuringCommitLookup_PersistsLocalSource(CancellationToken cancellationToken)
    {
        // Arrange
        const string originUrl = "https://github.com/original/billing.git";
        const string metadataPath = "/repos/original/billing";
        const string commitPath = "/repositories/42/git/commits/" + Commit;
        using var directory = new TemporaryDirectory();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var origin = new CheckoutOrigin(originUrl) { ExpectedCancellation = null };
        var metadataRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseMetadata = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commitRequested = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var pendingCommit = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Arrangement arranged = await ArrangeAsync(directory, originUrl, s_pinned, s_gitHubEndpoint,
            (request, token) => request.AbsolutePath switch
            {
                metadataPath => ReadMetadataAsync(token),
                commitPath => WaitForCommitAsync(token),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            }, originReader: origin);
        var clock = new VerificationClock();
        var storage = new SqliteFlagStorageService(ReviewAdapters.UnitOfWork(Path.Combine(directory.Path, "epic.db")));
        var flags = new FlagRegistrationService(storage, arranged.Catalog, clock, Sut);
        var request = new RegisterFlag("slow-provider", CatalogSeed.Workspace, CatalogSeed.Repository, "Concern",
            "A local commit under review.", "Raiser", Commit, new EvidencePayload(), Branch: "topic");

        // Act
        Task<RegisteredFlag> registration = flags.RegisterAsync(request, caller.Token);
        RegisteredFlag result;
        try
        {
            await metadataRequested.Task.WaitAsync(TimeSpan.FromSeconds(5), caller.Token);
            Action expire = clock.Expiration ?? throw new InvalidOperationException("Verification did not schedule its deadline.");
            await Assert.That(clock.Schedule).IsEqualTo((TimeSpan.FromSeconds(5), Timeout.InfiniteTimeSpan));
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

        // Assert
        await Assert.That(result.Id).IsEqualTo(request.FlagId);
        RetainedFlag retained = (await Assert.That(await storage.FindAsync(new(result.Id), cancellationToken)).IsTypeOf<RetainedFlag>())!;
        await Assert.That(retained.Flag.Source).IsEqualTo(new FlagSource("topic", Commit));
        await Assert.That(arranged.Requests.Select(uri => uri.AbsolutePath)).IsEquivalentTo([metadataPath, commitPath], CollectionOrdering.Matching);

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
    public async Task InvokeAsync_PrivateHostedOriginWithScopedPat_PersistsVerifiedFlagSource(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        var credentials = new ProviderCredentialScopes($"{CatalogSeed.Workspace:D}=https://dev.azure.com/northwind",
            name => name == "EPIC_ADO_PAT" ? "synthetic-flag-pat" : null);
        const string metadataUrl = "https://dev.azure.com/northwind/Sales/_apis/git/repositories/Billing?api-version=7.1&";
        const string commitUrl = "https://dev.azure.com/northwind/_apis/git/repositories/" + AdoRepositoryId + "/commits/" + Commit + "?api-version=7.1&";
        var origin = new CheckoutOrigin("https://dev.azure.com/northwind/Sales/_git/Billing") { ExpectedCancellation = null };
        await using Arrangement arranged = await ArrangeAsync(directory, origin.Url, s_ado, s_adoEndpoint,
            request => request.AbsoluteUri switch
            {
                metadataUrl => JsonResponse(new { id = AdoRepositoryId, name = "Billing", project = new { name = "Sales" } }),
                commitUrl => JsonResponse(new { commitId = Commit }),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            }, originReader: origin, credentials: credentials, expectedAuthorization: "Basic OnN5bnRoZXRpYy1mbGFnLXBhdA==");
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

        // Act
        CallToolResult result = await RegisteredTools.InvokeAsync(new ReviewsModule(), services =>
        {
            services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
            services.AddSingleton(arranged.Catalog);
            services.AddSingleton(Sut);
            services.AddSingleton<TimeProvider>(new FixedClock());
            services.AddReviewsCore(database);
        }, "flags_register", arguments, cancellationToken);

        // Assert
        await Assert.That(result.IsError == true).IsFalse();
        await Assert.That(result.StructuredContent!.Value.GetProperty("id").GetString()).IsEqualTo(flagId);
        await Assert.That(result.StructuredContent.Value.GetProperty("status").GetString()).IsEqualTo("Raised");
        await Assert.That(result.StructuredContent.Value.GetProperty("revisionId").GetString()).IsEqualTo("flag-scoped-flag");
        var flags = new SqliteFlagStorageService(ReviewAdapters.UnitOfWork(database));
        RetainedFlag retained = (await Assert.That(await flags.FindAsync(new(flagId), cancellationToken)).IsTypeOf<RetainedFlag>())!;
        await Assert.That(retained.Flag.Source).IsEqualTo(new FlagSource("topic", Commit, new("ado", "https://dev.azure.com/northwind", AdoRepositoryId,
            new("https://dev.azure.com/northwind/"))));
        await Assert.That(retained.Flag.RaisedAt).IsEqualTo(s_raisedAt);
        await Assert.That(arranged.Requests.Select(uri => uri.AbsoluteUri)).IsEquivalentTo([metadataUrl, commitUrl], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A valid local SHA survives an Azure DevOps origin that cannot be used as a hosted locator.
    /// </summary>
    [Test]
    public async Task RegisterAsync_AzureDevOpsOriginCannotBeUsedAsHostedLocator_RetainsTheLocalSource(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        var origin = new CheckoutOrigin("https://dev.azure.com/northwind/Sales/_git/Cost%2FEstimate") { ExpectedCancellation = null };
        await using Arrangement arranged = await ArrangeAsync(directory, origin.Url, s_ado, s_adoEndpoint,
            request => throw new InvalidOperationException($"Unexpected provider route {request}."), originReader: origin);
        var storage = new SqliteFlagStorageService(ReviewAdapters.UnitOfWork(Path.Combine(directory.Path, "epic.db")));
        var flags = new FlagRegistrationService(storage, arranged.Catalog, new FixedClock(), Sut);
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
    /// Workspace access prevents a hidden checkout from reaching Git or a provider.
    /// </summary>
    [Test]
    public async Task VerifyAsync_WorkspaceIsOutsideHostScope_LeavesHostedSourceUnavailableWithoutAccessingOrigin(CancellationToken cancellationToken)
    {
        // Arrange
        var access = WorkspaceAccess.Only(new Guid("10000000-0000-0000-0000-000000000011"));
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "https://github.com/original/billing.git", s_pinned, s_gitHubEndpoint,
            request => throw new InvalidOperationException($"Unexpected provider route {request}."), access);

        // Act
        HostedCommitVerification result = await Sut.VerifyAsync(CatalogSeed.Workspace, CatalogSeed.Repository, Commit, cancellationToken);

        // Assert
        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        await Assert.That(arranged.Requests).IsEmpty();
        await Assert.That(arranged.Origin.Reads).IsEqualTo(0);
    }

    /// <summary>
    /// Origin, path and retained binding drift each invalidate an in-flight provider observation.
    /// </summary>
    [Test]
    [Arguments("origin")]
    [Arguments("path")]
    [Arguments("binding")]
    public async Task VerifyAsync_CheckoutChangesDuringCommitLookup_LeavesHostedSourceUnavailable(string change, CancellationToken cancellationToken)
    {
        // Arrange
        var origin = new CheckoutOrigin("https://github.com/original/billing.git");
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, origin.Url, s_pinned, s_gitHubEndpoint, async (request, token) =>
        {
            switch (request.AbsolutePath)
            {
                case "/repos/original/billing":
                    return GitHubRepository(42, "original", "billing");
                case "/repositories/42/git/commits/" + Commit:
                    await ChangeCheckoutAsync(token);
                    return JsonResponse(new { sha = Commit });
                default:
                    throw new InvalidOperationException($"Unexpected provider route {request}.");
            }
        }, originReader: origin);

        // Act
        HostedCommitVerification result = await Sut.VerifyAsync(CatalogSeed.Workspace, CatalogSeed.Repository, Commit, cancellationToken);

        // Assert
        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        await Assert.That(origin.Reads).IsEqualTo(2);

        async Task ChangeCheckoutAsync(CancellationToken token)
        {
            if (change == "origin")
            {
                origin.Url = "https://github.com/current/replacement.git";
                return;
            }

            await using EpicDbContext db = EpicDbContextFactory.Create(Path.Combine(directory.Path, "epic.db"));
            int updated = change switch
            {
                "path" => await db.Database.ExecuteSqlAsync(
                    $"UPDATE WorkspaceRepositories SET CheckoutPath = {Path.Combine(directory.Path, "replacement")} WHERE RepositoryId = {CatalogSeed.Repository}", token),
                "binding" => await db.Database.ExecuteSqlAsync(
                    $"UPDATE RepositoryRemotes SET RepositoryLocator = 'current/billing' WHERE RepositoryId = {CatalogSeed.Repository}", token),
                _ => throw new InvalidOperationException($"Unexpected checkout change {change}.")
            };
            await Assert.That(updated).IsEqualTo(1);
        }
    }

    /// <summary>
    /// Caller cancellation reaches the pending HTTP request before the provider's own deadline.
    /// </summary>
    [Test]
    public async Task VerifyAsync_CallerCancelsDuringCommitLookup_PropagatesCancellation(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var origin = new CheckoutOrigin("https://github.com/original/billing.git") { ExpectedCancellation = caller.Token };
        var requested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var commitResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var transportCanceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using Arrangement arranged = await ArrangeAsync(directory, origin.Url, s_pinned, s_gitHubEndpoint,
            (request, token) => request.AbsolutePath switch
            {
                "/repos/original/billing" => Task.FromResult(GitHubRepository(42, "original", "billing")),
                "/repositories/42/git/commits/" + Commit => WaitForCommitAsync(token),
                _ => throw new InvalidOperationException($"Unexpected provider route {request}.")
            }, originReader: origin);

        Task<HostedCommitVerification> verification = Sut.VerifyAsync(CatalogSeed.Workspace, CatalogSeed.Repository, Commit, caller.Token);
        bool commitWasPending;
        try
        {
            await Task.WhenAny(verification, requested.Task).WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            commitWasPending = requested.Task.IsCompletedSuccessfully && !verification.IsCompleted;
        }
        finally
        {
            await caller.CancelAsync();
        }

        await transportCanceled.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        // Act
        Func<Task> act = () =>
            verification.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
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
    public async Task VerifyAsync_CheckoutHasNoHostedBinding_LeavesSourceUnavailableWithoutAccessingOrigin(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        await using Arrangement arranged = await ArrangeAsync(directory, "https://github.com/original/billing.git", null, s_gitHubEndpoint,
            request => throw new InvalidOperationException($"Unexpected provider route {request}."));

        // Act
        HostedCommitVerification result = await Sut.VerifyAsync(CatalogSeed.Workspace, CatalogSeed.Repository, Commit, cancellationToken);

        // Assert
        await Assert.That(result.Status).IsEqualTo(HostedCommitStatus.Unavailable);
        await Assert.That(result.Source).IsNull();
        await Assert.That(arranged.Origin.Reads).IsEqualTo(0);
        await Assert.That(arranged.Requests).IsEmpty();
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
        Func<Task> act = () => Sut.VerifyAsync(CatalogSeed.Workspace, CatalogSeed.Repository, commit, cancellationToken);

        // Assert
        await Assert.That(act).ThrowsExactly<ArgumentException>().WithParameterName(nameof(commit));

        await Assert.That(arranged.Origin.Reads).IsEqualTo(0);
        await Assert.That(arranged.Requests).IsEmpty();
    }

    private static HttpResponseMessage GitHubRepository(int id, string owner, string name) =>
        JsonResponse(new { id, owner = new { login = owner }, name });

    private static HttpResponseMessage JsonResponse(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = JsonContent.Create(body) };

    private Task<Arrangement> ArrangeAsync(TemporaryDirectory directory, string origin, ProviderRepositoryDto? pinned, Uri endpoint,
        Func<Uri, HttpResponseMessage> respond, WorkspaceAccess? access = null, CheckoutOrigin? originReader = null,
        ProviderCredentialScopes? credentials = null, string? expectedAuthorization = null) =>
        ArrangeAsync(directory, origin, pinned, endpoint, (request, _) => Task.FromResult(respond(request)), access, originReader,
            credentials, expectedAuthorization);

    private async Task<Arrangement> ArrangeAsync(TemporaryDirectory directory, string origin, ProviderRepositoryDto? pinned, Uri endpoint,
        Func<Uri, CancellationToken, Task<HttpResponseMessage>> respond, WorkspaceAccess? access = null, CheckoutOrigin? originReader = null,
        ProviderCredentialScopes? credentials = null, string? expectedAuthorization = null)
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        string database = Path.Combine(directory.Path, "epic.db");
        await TestDatabase.CreateAsync(database, token);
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
        new WorkspaceModule().ConfigureServices(registrations);
        registrations.AddSingleton(storage.GetRequiredService<IWorkspaceHostedRemoteStore>());
        registrations.AddSingleton(storage.GetRequiredService<IWorkspaceProviderConnections>());
        CheckoutOrigin checkoutOrigin = originReader ?? new CheckoutOrigin(origin);
        checkoutOrigin.ExpectedPath = checkoutPath;
        registrations.AddSingleton<IWorkspaceCheckoutOriginReader>(checkoutOrigin);
        var transport = new ProviderTransport(respond, expectedAuthorization);
        registrations.AddSingleton(_ => new HostedRepositoryReader(new HttpClient(transport), credentials ?? new ProviderCredentialScopes(null, _ => null)));
        var arrangement = new Arrangement(storage, registrations.BuildServiceProvider(), checkoutOrigin, transport.Requests);
        Sut = arrangement.Verifier;
        return arrangement;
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

    private sealed class CheckoutOrigin(string url) : IWorkspaceCheckoutOriginReader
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
        internal CancellationToken? ExpectedCancellation { get; init; } = TestContext.Current!.Execution.CancellationToken;

        private CancellationToken? _observedCancellation;

        /// <summary>
        /// Counts origin reads so early exits and the final drift check are observable.
        /// </summary>
        internal int Reads { get; private set; }

        /// <summary>
        /// Returns the scenario's origin after checking the checkout path and forwarded token.
        /// </summary>
        public async Task<string?> ReadAsync(string checkoutPath, CancellationToken cancellationToken)
        {
            await Assert.That(checkoutPath).IsEqualTo(ExpectedPath);
            await Assert.That(cancellationToken.CanBeCanceled).IsTrue();
            await Assert.That(cancellationToken).IsEqualTo(ExpectedCancellation ?? _observedCancellation ?? cancellationToken);
            _observedCancellation = cancellationToken;
            cancellationToken.ThrowIfCancellationRequested();
            Reads++;
            return Url;
        }
    }

    private sealed class FixedClock : TimeProvider
    {
        /// <summary>
        /// Supplies a reproducible raising time for the production registration composition.
        /// </summary>
        public override DateTimeOffset GetUtcNow() => s_raisedAt;
    }

    /// <summary>
    /// Exercises the registration deadline on demand while leaving the production transport timer in place.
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
        internal (TimeSpan DueTime, TimeSpan Period) Schedule { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Schedule = (dueTime, period);
            Expiration = () => callback(state);
            return base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, period);
        }
    }

    private sealed class ProviderTransport(Func<Uri, CancellationToken, Task<HttpResponseMessage>> respond, string? expectedAuthorization) : HttpMessageHandler
    {
        /// <summary>
        /// Captures the provider URLs in dispatch order.
        /// </summary>
        internal List<Uri> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Assert.That(request.Method).IsEqualTo(HttpMethod.Get);
            await Assert.That(request.Headers.Authorization?.ToString()).IsEqualTo(expectedAuthorization);
            Uri uri = (await Assert.That(request.RequestUri).IsTypeOf<Uri>())!;
            Requests.Add(uri);
            return await respond(uri, cancellationToken);
        }
    }

    private sealed class Arrangement(ServiceProvider storage, ServiceProvider host, CheckoutOrigin origin,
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
        /// Reads the persisted repository identity to detect unintended binding changes.
        /// </summary>
        internal ProviderRepositoryDto? ReadPinnedIdentity() =>
            Catalog.FindRepository(CatalogSeed.Repository, TestContext.Current!.Execution.CancellationToken)!.HostedRepositories.Single().Identity;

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
