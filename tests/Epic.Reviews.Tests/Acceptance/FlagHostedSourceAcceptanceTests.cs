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

namespace Epic.Reviews.Tests.Acceptance;

/// <summary>
/// Pins hosted Flag provenance through production Reviews workflows, with a controlled Workspace verifier and real SQLite.
/// </summary>
public sealed class FlagHostedSourceAcceptanceTests
{
    private const string FlagId = "hosted-source";
    private const string RevisedId = "revised-hosted-source";
    private const string MalformedHostedSnapshot = "{";
    private const string WrongShaHostedLink = """{"Provider":"github","Organization":"https://github.com/billing","NativeRepositoryId":"417","ServiceUrl":"https://github.com/","CommitUrl":"https://github.com/billing/queue/commit/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""";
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
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task CreateAsync_HostedVerifierRegistrationIsMissing_RejectsTheServiceGraph()
    {
        AggregateException error = (await Assert.That(async () =>
        {
            await using ReviewsScenario scenario = await ReviewsScenario.CreateAsync((services, _) =>
                services.RemoveAll<IWorkspaceHostedCommitVerifier>());
        }).ThrowsExactly<AggregateException>())!;

        InvalidOperationException failure = (await Assert.That((await Assert.That(error.InnerExceptions).HasSingleItem())!).IsTypeOf<InvalidOperationException>())!;
        await Assert.That(failure.Message).Contains(nameof(IFlagRegistrationService), StringComparison.Ordinal);
        await Assert.That(failure.Message).Contains(nameof(IWorkspaceHostedCommitVerifier), StringComparison.Ordinal);
    }

    /// <summary>
    /// A persisted observation must survive a new service root and retain its frozen storage names.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_VerifiedHostedRepository_PersistsIdentityAndShaAcrossRestart()
    {
        var verifier = new Verification(Verified());
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);

        await scenario.RaiseAsync(FlagId);

        await scenario.RestartAsync();
        await Assert.That(await LoadSourceAsync(scenario)).IsEqualTo(s_expectedSource);
        (Guid workspaceId, Guid repositoryId, string commit, _) = (await Assert.That(verifier.Requests).HasSingleItem())!;
        await Assert.That((workspaceId, repositoryId, commit)).IsEqualTo((ReviewsScenario.Workspace, ReviewsScenario.Repository, ReviewTestData.Source.Commit));
        await using ReviewsDbContext db = scenario.OpenContext();
        string snapshot = await db.Database.SqlQueryRaw<string>("SELECT SourceHostedRepositoryJson AS Value FROM Flags")
            .SingleAsync(scenario.Token);
        await Assert.That(snapshot).IsEqualTo("""{"Provider":"github","Organization":"https://github.com/billing","NativeRepositoryId":"417","ServiceUrl":"https://github.com/","CommitUrl":"https://github.com/billing/queue/commit/4f8a2c17cfc14e1dad44cf103ebc2edc19c74207"}""");
    }

    /// <summary>
    /// A mismatched browser URL cannot make a verified Flag unusable after it is saved.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_VerifiedCommitWithAnotherLink_PreservesSourceAndAllowsDecision()
    {
        var otherCommitUrl = new Uri(s_commitUrl, new string('a', 40));
        var verifier = new Verification(HostedCommitVerification.Verified(new(s_repository, s_endpoint, ReviewTestData.Source.Commit, otherCommitUrl)));
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);

        await scenario.RaiseAsync(FlagId);
        await scenario.RestartAsync();

        var identity = new FlagHostedRepository(s_repository.Provider, s_repository.Organization, s_repository.NativeRepositoryId, s_endpoint, CommitUrl: null);
        var expected = new FlagSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, identity);
        await Assert.That(await LoadSourceAsync(scenario)).IsEqualTo(expected);
        FlagDetail? detail = await scenario.FlagAsync(FlagId);
        await Assert.That(detail!.Summary.Source).IsEqualTo(new FlagReviewSource(expected.Branch, expected.Commit, CommitUrl: null));

        FlagDecisionReceipt decided = await scenario.DecideAsync(FlagId, FlagVerdict.Accepted);
        await Assert.That(decided.FindingId).IsNotNull();
        await Assert.That(await LoadSourceAsync(scenario)).IsEqualTo(expected);
    }

    /// <summary>
    /// Reads the four-field hosted document written before browser URLs were stored.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task LoadAsync_OriginalHostedSourceDocument_PreservesIdentityAndShaWithoutLink()
    {
        const string originalSnapshot = """{"Provider":"github","Organization":"https://github.com/billing","NativeRepositoryId":"417","ServiceUrl":"https://github.com/"}""";
        await using ReviewsScenario scenario = await ScenarioAsync(new Verification(Verified()));
        await scenario.RaiseAsync(FlagId);
        await using (ReviewsDbContext db = scenario.OpenContext())
        {
            await Assert.That(await db.Database.ExecuteSqlAsync(
                $"UPDATE Flags SET SourceHostedRepositoryJson = {originalSnapshot} WHERE FlagId = {FlagId}", scenario.Token)).IsEqualTo(1);
        }
        await scenario.RestartAsync();

        FlagSource? result = await LoadSourceAsync(scenario);

        var repository = new FlagHostedRepository("github", "https://github.com/billing", "417", new("https://github.com/"), CommitUrl: null);
        await Assert.That(result).IsEqualTo(new FlagSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, repository));
    }

    /// <summary>
    /// The stored commit URL is available on the list after reopening the database without provider access.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task ReadAsync_StoredHostedSource_ReturnsCommitLinkWithoutVerifyingAgain()
    {
        var verifier = new Verification(Verified());
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);
        await scenario.RaiseAsync(FlagId);
        await scenario.RestartAsync();

        ReviewSnapshot result = await scenario.SnapshotAsync();

        FlagSummary summary = (await Assert.That(result.Flags.Items).HasSingleItem())!;
        await Assert.That(summary.Source).IsEqualTo(new FlagReviewSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, s_commitUrl));
        await Assert.That(verifier.Requests).HasSingleItem();
    }

    /// <summary>
    /// The Flag detail uses the source link from the original verification.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task FindFlagAsync_StoredHostedSource_ReturnsOriginalCommitLink()
    {
        await using ReviewsScenario scenario = await ScenarioAsync(new Verification(Verified()));
        await scenario.RaiseAsync(FlagId);

        FlagDetail? result = await scenario.FlagAsync(FlagId);

        await Assert.That(result).IsNotNull();
        await Assert.That(result.Summary.Source).IsEqualTo(new FlagReviewSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, s_commitUrl));
    }

    /// <summary>
    /// Replaying a retained registration leaves the original observation or absence intact.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_HostedSourceAvailabilityChanges_ReplaysWithoutVerifying(bool observedInitially)
    {
        var verifier = new Verification(observedInitially ? Verified() : HostedCommitVerification.Unavailable);
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);
        RegisteredFlag original = await scenario.RaiseAsync(FlagId);
        verifier.Result = observedInitially ? HostedCommitVerification.IdentityMismatch : Verified();
        await scenario.RestartAsync();

        RegisteredFlag replay = await scenario.RaiseAsync(FlagId);

        await Assert.That(replay).IsEqualTo(original);
        await Assert.That(verifier.Requests).HasSingleItem();
        await Assert.That(await LoadSourceAsync(scenario)).IsEqualTo(new FlagSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, observedInitially ? s_expectedRepository : null));
    }

    /// <summary>
    /// An origin that resolves to another hosted repository cannot establish a Flag or an evidence revision.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_OriginHasAnotherHostedIdentity_RejectsWithoutWriting()
    {
        var verifier = new Verification(HostedCommitVerification.IdentityMismatch);
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);

        ReviewConflictException error = (await Assert.That(() => scenario.RaiseAsync(FlagId)).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("different hosted repository", StringComparison.Ordinal);
        await Assert.That(verifier.Requests).HasSingleItem();
        await Assert.That(await scenario.FlagAsync(FlagId)).IsNull();
        await using ReviewsDbContext db = scenario.OpenContext();
        await Assert.That(await db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM ContentRevisions").SingleAsync(scenario.Token)).IsEqualTo(0);
    }

    /// <summary>
    /// A registration that commits during verification settles which observation survives the race.
    /// </summary>
    [Test]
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
            await Assert.That(pending.IsCompleted).IsFalse();
            await Assert.That(await scenario.FlagAsync(FlagId)).IsNull();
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
        await Assert.That(replay).IsEqualTo(winner);
        (Guid workspace, Guid repository, string commit) expected = (ReviewsScenario.Workspace, ReviewsScenario.Repository, ReviewTestData.Source.Commit);
        await Assert.That(verifier.Requests.Select(call => (call.WorkspaceId, call.RepositoryId, call.Commit))).IsEquivalentTo([expected, expected], CollectionOrdering.Matching);
        await Assert.That(await LoadSourceAsync(scenario)).IsEqualTo(s_expectedSource);

        Task<RegisteredFlag> SubmitAsync() => scenario.ExecuteAsync<IFlagRegistrationService, RegisteredFlag>(
            (registration, token) => registration.RegisterAsync(request, token));
    }

    /// <summary>
    /// A revised Flag keeps the provider observation from registration alongside its new evidence pointer.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task ReviseAsync_FlagHasVerifiedHostedSource_ReloadsWithItsOriginalSource()
    {
        var verifier = new Verification(Verified());
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);
        await scenario.RaiseAsync(FlagId);

        RegisteredFlag revised = await ReviseAsync(scenario);

        await Assert.That(revised.RevisionId).IsEqualTo(RevisedId);
        await scenario.RestartAsync();
        Flag retained = await LoadFlagAsync(scenario);
        await Assert.That(retained.DraftContentRevisionId.RevisionId.Value).IsEqualTo(RevisedId);
        await Assert.That(retained.State).IsEqualTo(FlagState.Raised);
        await Assert.That(retained.Source).IsEqualTo(s_expectedSource);
        await Assert.That(verifier.Requests).HasSingleItem();
    }

    /// <summary>
    /// A verdict on revised evidence preserves the provider observation from registration.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task DecideAsync_RevisedFlagHasVerifiedHostedSource_ReloadsWithItsOriginalSource()
    {
        var verifier = new Verification(Verified());
        await using ReviewsScenario scenario = await ScenarioAsync(verifier);
        await scenario.RaiseAsync(FlagId);
        RegisteredFlag revised = await ReviseAsync(scenario);

        FlagDecisionReceipt decision = await scenario.DecideAsync(FlagId, FlagVerdict.Accepted, expectedRevisionId: revised.RevisionId);

        await Assert.That(decision.Verdict).IsEqualTo(FlagVerdict.Accepted);
        await scenario.RestartAsync();
        Flag retained = await LoadFlagAsync(scenario);
        await Assert.That(retained.State).IsEqualTo(FlagState.Accepted);
        await Assert.That(retained.Decision!.AcceptedContentRevisionId!.RevisionId.Value).IsEqualTo(RevisedId);
        await Assert.That(retained.Decision.FindingId!.Value).IsEqualTo(decision.FindingId);
        await Assert.That(retained.Source).IsEqualTo(s_expectedSource);
        await Assert.That(verifier.Requests).HasSingleItem();
    }

    /// <summary>
    /// Exercises syntax corruption, an invalid link invariant and unreadable string data under both source read policies.
    /// </summary>
    public static IEnumerable<(string, Type)> DamagedSnapshots() =>
    [
        (MalformedHostedSnapshot, typeof(JsonException)),
        (InvalidHostedLink, typeof(InvalidDataException)),
        (UndecodableHostedLink, typeof(JsonException)),
        (WrongShaHostedLink, typeof(InvalidDataException))
    ];

    /// <summary>
    /// A damaged hosted document removes only its optional URL from the overview.
    /// </summary>
    [Test]
    [MethodDataSource(nameof(DamagedSnapshots))]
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

        await Assert.That((await Assert.That(result.Findings.Items).HasSingleItem())!.Id).IsEqualTo(decision.FindingId);
        await Assert.That(result.Flags.Items.Length).IsEqualTo(2);
        FlagSummary damaged = result.Flags.Items[0];
        await Assert.That(damaged.Id).IsEqualTo(FlagId);
        await Assert.That(damaged.Source).IsEqualTo(new FlagReviewSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, CommitUrl: null));
        FlagSummary healthy = result.Flags.Items[1];
        await Assert.That(healthy.Id).IsEqualTo(healthyFlagId);
        await Assert.That(healthy.Source).IsEqualTo(new FlagReviewSource(healthyBranch, healthyCommit, healthyUrl));
        await Assert.That(result.Flags.NextCursor).IsNull();
        await Assert.That((await Assert.That(log.Warnings).HasSingleItem())!).IsEqualTo((LogLevel.Warning, "HostedLinkUnreadable", FlagId, failureType.Name));
    }

    /// <summary>
    /// The Flag detail still exposes the local source and retained revision when its optional hosted document is damaged.
    /// </summary>
    [Test]
    [MethodDataSource(nameof(DamagedSnapshots))]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task FindFlagAsync_DamagedHostedDocument_ReturnsLocalSourceAndRevision(string damage, Type failureType)
    {
        var log = new SummaryLog();
        await using ReviewsScenario scenario = await ScenarioAsync(new Verification(Verified()), log);
        RegisteredFlag raised = await scenario.RaiseAsync(FlagId);
        await DamageHostedSnapshotAsync(scenario, damage);

        FlagDetail? result = await scenario.FlagAsync(FlagId);

        await Assert.That(result).IsNotNull();
        await Assert.That(result.Summary.Id).IsEqualTo(FlagId);
        await Assert.That(result.Summary.Source).IsEqualTo(new FlagReviewSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, CommitUrl: null));
        await Assert.That(result.Revision.Id).IsEqualTo(raised.RevisionId);
        await Assert.That((await Assert.That(log.Warnings).HasSingleItem())!).IsEqualTo((LogLevel.Warning, "HostedLinkUnreadable", FlagId, failureType.Name));
    }

    /// <summary>
    /// A damaged hosted source fails as unavailable storage instead of silently appearing as a local Flag.
    /// </summary>
    [Test]
    [MethodDataSource(nameof(DamagedSnapshots))]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task LoadAsync_HostedSourceIsDamaged_ReportsUnavailableStorageWithCause(string damage, Type failureType)
    {
        await using ReviewsScenario scenario = await ScenarioAsync(new Verification(Verified()));
        await scenario.RaiseAsync(FlagId);
        await DamageHostedSnapshotAsync(scenario, damage);

        ReviewStorageException error = (await Assert.That(() => LoadFlagAsync(scenario)).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(error.Message).Contains("invalid data", StringComparison.Ordinal);
        await Assert.That(failureType.IsInstanceOfType(error.InnerException)).IsTrue();
    }

    private static async Task DamageHostedSnapshotAsync(ReviewsScenario scenario, string damage)
    {
        await using ReviewsDbContext db = scenario.OpenContext();
        await Assert.That(await db.Database.ExecuteSqlAsync(
            $"UPDATE Flags SET SourceHostedRepositoryJson = {damage} WHERE FlagId = {FlagId}", scenario.Token)).IsEqualTo(1);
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
            var fields = ((IReadOnlyList<KeyValuePair<string, object?>>)state!)
                .ToDictionary(item => item.Key, item => item.Value);
            if (exception is not null || fields.Count != 3)
            {
                throw new InvalidOperationException("The summary warning must retain only its structured metadata.");
            }

            Warnings.Add((logLevel, eventId.Name, (string)fields["FlagId"]!, (string)fields["FailureType"]!));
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
