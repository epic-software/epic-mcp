using System.Text.Json;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Flag;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Epic.Reviews.Tests.Acceptance;

/// <summary>
/// Pins hosted Flag provenance through production Reviews workflows, with a controlled Workspace verifier and real SQLite.
/// </summary>
public sealed class FlagHostedSourceAcceptanceTests
{
    private const string FlagId = "hosted-source";
    private const string RevisedId = "revised-hosted-source";
    private const string MalformedHostedSnapshot = "{";
    private const string InvalidHostedLink = """{"Provider":"github","Organization":"https://github.com/billing","NativeRepositoryId":"417","ServiceUrl":"https://github.com/","CommitUrl":"http://github.com/billing/queue"}""";
    private const string UndecodableHostedLink = """{"Provider":"github","Organization":"https://github.com/billing","NativeRepositoryId":"417","ServiceUrl":"https://github.com/","CommitUrl":"\uD800"}""";
    private static readonly Uri s_endpoint = new("https://github.com/");
    private static readonly ProviderRepositoryDto s_repository = new("github", "https://github.com/billing", "417");
    private static readonly Uri s_commitUrl = new("https://github.com/billing/queue/commit/" + ReviewTestData.Source.Commit);
    private static readonly FlagHostedRepository s_expectedRepository =
        new("github", "https://github.com/billing", "417", new("https://github.com/"), s_commitUrl);
    private static readonly FlagSource s_expectedSource = new(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, s_expectedRepository);

    /// <summary>
    /// Production Reviews composition requires an explicit hosted or local-only verification policy.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task CreateAsync_HostedVerifierRegistrationIsMissing_RejectsTheServiceGraph()
    {
        AggregateException error = await Assert.ThrowsAsync<AggregateException>(async () =>
        {
            await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync((services, _) =>
                services.RemoveAll<IWorkspaceHostedCommitVerifier>());
        });

        InvalidOperationException failure = Assert.IsType<InvalidOperationException>(Assert.Single(error.InnerExceptions));
        Assert.Contains(nameof(IFlagRegistrationService), failure.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(IWorkspaceHostedCommitVerifier), failure.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// A persisted observation must survive a new service root and retain its frozen storage names.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_VerifiedHostedRepository_PersistsIdentityAndShaAcrossRestart()
    {
        var verifier = new Verification(Verified());
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);

        await scenario.RaiseAsync(FlagId);

        await scenario.RestartAsync();
        Assert.Equal(s_expectedSource, await LoadSourceAsync(scenario));
        (Guid workspaceId, Guid repositoryId, string commit, _) = Assert.Single(verifier.Requests);
        Assert.Equal((ReviewsScenario.Workspace, ReviewsScenario.Repository, ReviewTestData.Source.Commit), (workspaceId, repositoryId, commit));
        await using ReviewsDbContext db = scenario.OpenContext();
        string snapshot = await db.Database.SqlQueryRaw<string>("SELECT SourceHostedRepositoryJson AS Value FROM Flags")
            .SingleAsync(scenario.Token);
        Assert.Equal("""{"Provider":"github","Organization":"https://github.com/billing","NativeRepositoryId":"417","ServiceUrl":"https://github.com/","CommitUrl":"https://github.com/billing/queue/commit/4f8a2c17cfc14e1dad44cf103ebc2edc19c74207"}""",
            snapshot);
    }

    /// <summary>
    /// Reads the four-field hosted document written before browser URLs were stored.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task LoadAsync_OriginalHostedSourceDocument_PreservesIdentityAndShaWithoutLink()
    {
        const string originalSnapshot = """{"Provider":"github","Organization":"https://github.com/billing","NativeRepositoryId":"417","ServiceUrl":"https://github.com/"}""";
        await using ReviewsScenario scenario = await ScenarioAsync(new Verification(Verified()));
        await scenario.RaiseAsync(FlagId);
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            Assert.Equal(1, await db.Database.ExecuteSqlAsync(
                $"UPDATE Flags SET SourceHostedRepositoryJson = {originalSnapshot} WHERE FlagId = {FlagId}", scenario.Token));
        }
        await scenario.RestartAsync();

        FlagSource? result = await LoadSourceAsync(scenario);

        var repository = new FlagHostedRepository("github", "https://github.com/billing", "417", new("https://github.com/"), CommitUrl: null);
        Assert.Equal(new FlagSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, repository), result);
    }

    /// <summary>
    /// The stored commit URL is available on the list after reopening the database without provider access.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task ReadAsync_StoredHostedSource_ReturnsCommitLinkWithoutVerifyingAgain()
    {
        var verifier = new Verification(Verified());
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);
        await scenario.RaiseAsync(FlagId);
        await scenario.RestartAsync();

        ReviewSnapshot result = await scenario.SnapshotAsync();

        FlagSummary summary = Assert.Single(result.Flags.Items);
        Assert.Equal(new FlagReviewSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, s_commitUrl), summary.Source);
        Assert.Single(verifier.Requests);
    }

    /// <summary>
    /// The Flag detail uses the source link from the original verification.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task FindFlagAsync_StoredHostedSource_ReturnsOriginalCommitLink()
    {
        await using ReviewsScenario scenario = await ScenarioAsync(new Verification(Verified()));
        await scenario.RaiseAsync(FlagId);

        FlagDetail? result = await scenario.FlagAsync(FlagId);

        Assert.NotNull(result);
        Assert.Equal(new FlagReviewSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, s_commitUrl), result.Summary.Source);
    }

    /// <summary>
    /// Replaying a retained registration leaves the original observation or absence intact.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_HostedSourceAvailabilityChanges_ReplaysWithoutVerifying(bool observedInitially)
    {
        var verifier = new Verification(observedInitially ? Verified() : HostedCommitVerification.Unavailable);
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);
        RegisteredFlag original = await scenario.RaiseAsync(FlagId);
        verifier.Result = observedInitially ? HostedCommitVerification.IdentityMismatch : Verified();
        await scenario.RestartAsync();

        RegisteredFlag replay = await scenario.RaiseAsync(FlagId);

        Assert.Equal(original, replay);
        Assert.Single(verifier.Requests);
        Assert.Equal(new FlagSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, observedInitially ? s_expectedRepository : null),
            await LoadSourceAsync(scenario));
    }

    /// <summary>
    /// An origin that resolves to another hosted repository cannot establish a Flag or an evidence revision.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_OriginHasAnotherHostedIdentity_RejectsWithoutWriting()
    {
        var verifier = new Verification(HostedCommitVerification.IdentityMismatch);
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() => scenario.RaiseAsync(FlagId));

        Assert.Contains("different hosted repository", error.Message, StringComparison.Ordinal);
        Assert.Single(verifier.Requests);
        Assert.Null(await scenario.FlagAsync(FlagId));
        await using ReviewsDbContext db = scenario.OpenContext();
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM ContentRevisions").SingleAsync(scenario.Token));
    }

    /// <summary>
    /// A registration that commits during verification settles which observation survives the race.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_CompetingRegistrationCommitsDuringVerification_ReplaysTheWinner()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<HostedCommitVerification>(TaskCreationOptions.RunContinuationsAsynchronously);
        var verifier = new Verification(Verified())
        {
            FirstRequest = token =>
            {
                entered.SetResult();
                return release.Task.WaitAsync(token);
            }
        };
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);
        scenario.Clock.Now = ReviewsScenario.RaisedAt;
        var request = new RegisterFlag(FlagId, ReviewsScenario.Workspace, ReviewsScenario.Repository,
            "Queue drops a request", "The accepted request is lost.", "Flag raiser", ReviewTestData.Source.Commit,
            new EvidencePayload(), Branch: ReviewTestData.Source.Branch);

        Task<RegisteredFlag> pending = SubmitAsync();
        RegisteredFlag winner;
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), scenario.Token);
            Assert.False(pending.IsCompleted);
            Assert.Null(await scenario.FlagAsync(FlagId));
            winner = await SubmitAsync();
        }
        finally
        {
            release.TrySetResult(HostedCommitVerification.IdentityMismatch);
            // Drain independently of test cancellation without masking a failure in the competing operation.
            await ((Task)pending).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None)
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }

        RegisteredFlag replay = await pending.WaitAsync(TimeSpan.FromSeconds(5), scenario.Token);
        Assert.Equal(winner, replay);
        (Guid workspace, Guid repository, string commit) expected = (ReviewsScenario.Workspace, ReviewsScenario.Repository, ReviewTestData.Source.Commit);
        Assert.Equal([expected, expected], verifier.Requests.Select(call => (call.WorkspaceId, call.RepositoryId, call.Commit)));
        Assert.Equal(s_expectedSource, await LoadSourceAsync(scenario));

        Task<RegisteredFlag> SubmitAsync() => scenario.ExecuteAsync<IFlagRegistrationService, RegisteredFlag>(
            (registration, token) => registration.RegisterAsync(request, token));
    }

    /// <summary>
    /// A revised Flag keeps the provider observation from registration alongside its new evidence pointer.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task ReviseAsync_FlagHasVerifiedHostedSource_ReloadsWithItsOriginalSource()
    {
        var verifier = new Verification(Verified());
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);
        await scenario.RaiseAsync(FlagId);

        RegisteredFlag revised = await ReviseAsync(scenario);

        Assert.Equal(RevisedId, revised.RevisionId);
        await scenario.RestartAsync();
        Flag retained = await LoadFlagAsync(scenario);
        Assert.Equal(RevisedId, retained.DraftContentRevisionId.RevisionId.Value);
        Assert.Equal(FlagState.Raised, retained.State);
        Assert.Equal(s_expectedSource, retained.Source);
        Assert.Single(verifier.Requests);
    }

    /// <summary>
    /// A verdict on revised evidence preserves the provider observation from registration.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task DecideAsync_RevisedFlagHasVerifiedHostedSource_ReloadsWithItsOriginalSource()
    {
        var verifier = new Verification(Verified());
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);
        await scenario.RaiseAsync(FlagId);
        RegisteredFlag revised = await ReviseAsync(scenario);

        FlagDecisionReceipt decision = await scenario.DecideAsync(FlagId, FlagVerdict.Accepted, expectedRevisionId: revised.RevisionId);

        Assert.Equal(FlagVerdict.Accepted, decision.Verdict);
        await scenario.RestartAsync();
        Flag retained = await LoadFlagAsync(scenario);
        Assert.Equal(FlagState.Accepted, retained.State);
        Assert.Equal(RevisedId, retained.Decision!.AcceptedContentRevisionId!.RevisionId.Value);
        Assert.Equal(decision.FindingId, retained.Decision.FindingId!.Value);
        Assert.Equal(s_expectedSource, retained.Source);
        Assert.Single(verifier.Requests);
    }

    /// <summary>
    /// Exercises syntax corruption, an invalid link invariant and unreadable string data under both source read policies.
    /// </summary>
    public static TheoryData<string, Type> DamagedSnapshots => new()
    {
        { MalformedHostedSnapshot, typeof(JsonException) },
        { InvalidHostedLink, typeof(InvalidDataException) },
        { UndecodableHostedLink, typeof(JsonException) }
    };

    /// <summary>
    /// A damaged hosted document removes only its optional URL from the overview.
    /// </summary>
    [Theory]
    [MemberData(nameof(DamagedSnapshots))]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task ReadAsync_DamagedHostedDocument_ReturnsCompletePageWithLocalSource(string damage, Type failureType)
    {
        const string healthyFlagId = "healthy-flag";
        const string healthyBranch = "hotfix/reconcile";
        const string healthyCommit = "b123456789012345678901234567890123456789";
        var healthyUrl = new Uri("https://github.com/billing/queue/commit/b123456789012345678901234567890123456789");
        var log = new SummaryLog();
        var verifier = new Verification(HostedCommitVerification.Verified(new(s_repository, s_endpoint, healthyCommit, healthyUrl)));
        await using ReviewsScenario scenario = await ScenarioAsync(verifier, log);
        scenario.Clock.Now = ReviewsScenario.RaisedAt;
        await scenario.ExecuteAsync<IFlagRegistrationService, RegisteredFlag>((registration, token) =>
            registration.RegisterAsync(new(healthyFlagId, ReviewsScenario.Workspace, ReviewsScenario.Repository, "Retried request duplicates a job",
                "The reconciliation run creates a duplicate job.", "Healthy Flag raiser", healthyCommit, new EvidencePayload(), Branch: healthyBranch), token));
        scenario.Clock.Now = ReviewsScenario.DecidedAt;
        FlagDecisionReceipt decision = await scenario.DecideAsync(healthyFlagId, FlagVerdict.Accepted);
        verifier.Result = Verified();
        await scenario.RaiseAsync(FlagId);
        await DamageHostedSnapshotAsync(scenario, damage);

        ReviewSnapshot result = await scenario.SnapshotAsync();

        Assert.Equal(decision.FindingId, Assert.Single(result.Findings.Items).Id);
        Assert.Collection(result.Flags.Items,
            damaged =>
            {
                Assert.Equal(FlagId, damaged.Id);
                Assert.Equal(new FlagReviewSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, CommitUrl: null), damaged.Source);
            },
            healthy =>
            {
                Assert.Equal(healthyFlagId, healthy.Id);
                Assert.Equal(new FlagReviewSource(healthyBranch, healthyCommit, healthyUrl), healthy.Source);
            });
        Assert.Null(result.Flags.NextCursor);
        Assert.Equal((LogLevel.Warning, "HostedLinkUnreadable", FlagId, failureType.Name), Assert.Single(log.Warnings));
    }

    /// <summary>
    /// The Flag detail still exposes the local source and retained revision when its optional hosted document is damaged.
    /// </summary>
    [Theory]
    [MemberData(nameof(DamagedSnapshots))]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task FindFlagAsync_DamagedHostedDocument_ReturnsLocalSourceAndRevision(string damage, Type failureType)
    {
        var log = new SummaryLog();
        await using ReviewsScenario scenario = await ScenarioAsync(new Verification(Verified()), log);
        RegisteredFlag raised = await scenario.RaiseAsync(FlagId);
        await DamageHostedSnapshotAsync(scenario, damage);

        FlagDetail? result = await scenario.FlagAsync(FlagId);

        Assert.NotNull(result);
        Assert.Equal(FlagId, result.Summary.Id);
        Assert.Equal(new FlagReviewSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, CommitUrl: null), result.Summary.Source);
        Assert.Equal(raised.RevisionId, result.Revision.Id);
        Assert.Equal((LogLevel.Warning, "HostedLinkUnreadable", FlagId, failureType.Name), Assert.Single(log.Warnings));
    }

    /// <summary>
    /// A damaged hosted source fails as unavailable storage instead of silently appearing as a local Flag.
    /// </summary>
    [Theory]
    [MemberData(nameof(DamagedSnapshots))]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task LoadAsync_HostedSourceIsDamaged_ReportsUnavailableStorageWithCause(string damage, Type failureType)
    {
        await using ReviewsScenario scenario = await ScenarioAsync(new Verification(Verified()));
        await scenario.RaiseAsync(FlagId);
        await DamageHostedSnapshotAsync(scenario, damage);

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => LoadFlagAsync(scenario));

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        Assert.Contains("invalid data", error.Message, StringComparison.Ordinal);
        Assert.IsAssignableFrom(failureType, error.InnerException);
    }

    private static async Task DamageHostedSnapshotAsync(ReviewsScenario scenario, string damage)
    {
        await using ReviewsDbContext db = scenario.OpenContext();
        Assert.Equal(1, await db.Database.ExecuteSqlAsync(
            $"UPDATE Flags SET SourceHostedRepositoryJson = {damage} WHERE FlagId = {FlagId}", scenario.Token));
    }

    private static Task<RegisteredFlag> ReviseAsync(ReviewsScenario scenario) =>
        scenario.ExecuteAsync<IFlagRegistrationService, RegisteredFlag>((registration, token) =>
            registration.ReviseAsync(new(FlagId, ReviewsScenario.Workspace, RevisedId, "Revised concern", "Revised consequence.",
                new EvidencePayload()), token));

    private static Task<ReviewsScenario> ScenarioAsync(Verification verifier, SummaryLog? log = null) =>
        ReviewsScenario.CreateAsync((services, _) =>
        {
            services.AddSingleton<IWorkspaceHostedCommitVerifier>(verifier);
            if (log is not null)
            {
                services.AddSingleton<ILogger<SqliteReviewQueryService>>(log);
            }
        });

    private static HostedCommitVerification Verified() =>
        HostedCommitVerification.Verified(new(s_repository, s_endpoint, ReviewTestData.Source.Commit, s_commitUrl));

    private static async Task<FlagSource?> LoadSourceAsync(ReviewsScenario scenario) => (await LoadFlagAsync(scenario)).Source;

    private static Task<Flag> LoadFlagAsync(ReviewsScenario scenario) =>
        scenario.ExecuteAsync<IFlagDecisionStorageService, Flag>((storage, token) =>
            ReviewTestData.LoadFlagAsync(storage, ReviewsScenario.Workspace, new(FlagId), token));

    /// <summary>
    /// Captures the structured warning emitted by the production read adapter.
    /// </summary>
    private sealed class SummaryLog : ILogger<SqliteReviewQueryService>
    {
        /// <summary>
        /// Records the stable fields exposed to a host when optional source decoding fails.
        /// </summary>
        internal List<(LogLevel Level, string? Event, string FlagId, string FailureType)> Warnings { get; } = [];

        IDisposable? ILogger.BeginScope<TState>(TState state) => null;

        bool ILogger.IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;

        void ILogger.Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var fields = Assert.IsAssignableFrom<IReadOnlyList<KeyValuePair<string, object?>>>(state)
                .ToDictionary(item => item.Key, item => item.Value);
            Assert.Null(exception);
            Assert.Equal(3, fields.Count);
            Warnings.Add((logLevel, eventId.Name, Assert.IsType<string>(fields["FlagId"]), Assert.IsType<string>(fields["FailureType"])));
        }
    }

    private sealed class Verification(HostedCommitVerification result) : IWorkspaceHostedCommitVerifier
    {
        /// <summary>
        /// Supplies the outcome seen by new verifications after the scenario changes provider state.
        /// </summary>
        internal HostedCommitVerification Result { get; set; } = result;

        /// <summary>
        /// Allows the first verification to remain pending while another registration commits.
        /// </summary>
        internal Func<CancellationToken, Task<HostedCommitVerification>>? FirstRequest { get; init; }

        /// <summary>
        /// Records the identities and caller tokens that reached verification.
        /// </summary>
        internal List<(Guid WorkspaceId, Guid RepositoryId, string Commit, CancellationToken Token)> Requests { get; } = [];

        /// <summary>
        /// Records the call and returns the controlled provider outcome.
        /// </summary>
        public Task<HostedCommitVerification> VerifyAsync(Guid workspaceId, Guid repositoryId, string commit, CancellationToken cancellationToken)
        {
            Requests.Add((workspaceId, repositoryId, commit, cancellationToken));
            return Requests.Count == 1 && FirstRequest is { } first ? first(cancellationToken) : Task.FromResult(Result);
        }
    }
}
