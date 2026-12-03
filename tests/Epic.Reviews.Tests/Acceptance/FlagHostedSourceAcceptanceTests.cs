using System.Text.Json;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Flag;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Epic.Reviews.Tests.Acceptance;

/// <summary>
/// Pins hosted Flag provenance through production Reviews workflows, with a controlled Workspace verifier and real SQLite.
/// </summary>
public sealed class FlagHostedSourceAcceptanceTests
{
    private const string FlagId = "hosted-source";
    private const string RevisedId = "revised-hosted-source";
    private static readonly Uri s_endpoint = new("https://github.com/");
    private static readonly ProviderRepositoryDto s_repository = new("github", "https://github.com/billing", "417");
    private static readonly FlagHostedRepository s_expectedRepository =
        new("github", "https://github.com/billing", "417", new("https://github.com/"));
    private static readonly FlagSource s_expectedSource = new(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, s_expectedRepository);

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
        Assert.Equal("""{"Provider":"github","Organization":"https://github.com/billing","NativeRepositoryId":"417","ServiceUrl":"https://github.com/"}""",
            snapshot);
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
        RegisteredFlag replay;
        try
        {
            await entered.Task.WaitAsync(scenario.Token);
            winner = await SubmitAsync();
        }
        finally
        {
            release.SetResult(HostedCommitVerification.IdentityMismatch);
            replay = await pending;
        }

        Assert.Equal(winner, replay);
        Assert.Equal(2, verifier.Requests.Count);
        Assert.Equal(s_expectedRepository, (await LoadSourceAsync(scenario))?.HostedRepository);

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
        await using ReviewsScenario scenario = await ScenarioAsync(new Verification(Verified()));
        await scenario.RaiseAsync(FlagId);

        RegisteredFlag revised = await ReviseAsync(scenario);

        Assert.Equal(RevisedId, revised.RevisionId);
        await scenario.RestartAsync();
        Flag retained = await LoadFlagAsync(scenario);
        Assert.Equal(RevisedId, retained.DraftContentRevisionId.RevisionId.Value);
        Assert.Equal(FlagState.Raised, retained.State);
        Assert.Equal(s_expectedSource, retained.Source);
    }

    /// <summary>
    /// A verdict on revised evidence preserves the provider observation from registration.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task DecideAsync_RevisedFlagHasVerifiedHostedSource_ReloadsWithItsOriginalSource()
    {
        await using ReviewsScenario scenario = await ScenarioAsync(new Verification(Verified()));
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
    }

    /// <summary>
    /// A damaged hosted source fails as unavailable storage instead of silently appearing as a local Flag.
    /// </summary>
    [Fact]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task LoadAsync_HostedSourceJsonIsMalformed_ReportsUnavailableStorageWithCause()
    {
        await using ReviewsScenario scenario = await ScenarioAsync(new Verification(Verified()));
        await scenario.RaiseAsync(FlagId);
        await using ReviewsDbContext db = scenario.OpenContext();
        const string malformed = "{";
        Assert.Equal(1, await db.Database.ExecuteSqlAsync(
            $"UPDATE Flags SET SourceHostedRepositoryJson = {malformed} WHERE FlagId = {FlagId}", scenario.Token));

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() => LoadFlagAsync(scenario));

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        Assert.Contains("invalid data", error.Message, StringComparison.Ordinal);
        Assert.IsAssignableFrom<JsonException>(error.InnerException);
    }

    private static Task<RegisteredFlag> ReviseAsync(ReviewsScenario scenario) =>
        scenario.ExecuteAsync<IFlagRegistrationService, RegisteredFlag>((registration, token) =>
            registration.ReviseAsync(new(FlagId, ReviewsScenario.Workspace, RevisedId, "Revised concern", "Revised consequence.",
                new EvidencePayload()), token));

    private static Task<ReviewsScenario> ScenarioAsync(Verification verifier) =>
        ReviewsScenario.CreateAsync((services, _) => services.AddSingleton<IWorkspaceHostedCommitVerifier>(verifier));

    private static HostedCommitVerification Verified() =>
        HostedCommitVerification.Verified(new(s_repository, s_endpoint, ReviewTestData.Source.Commit));

    private static async Task<FlagSource?> LoadSourceAsync(ReviewsScenario scenario) => (await LoadFlagAsync(scenario)).Source;

    private static Task<Flag> LoadFlagAsync(ReviewsScenario scenario) =>
        scenario.ExecuteAsync<IFlagDecisionStorageService, Flag>((storage, token) =>
            ReviewTestData.LoadFlagAsync(storage, ReviewsScenario.Workspace, new(FlagId), token));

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
