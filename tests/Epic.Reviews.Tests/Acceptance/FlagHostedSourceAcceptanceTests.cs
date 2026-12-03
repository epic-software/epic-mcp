using System.Text.Json;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Data.Sql;
using Epic.Reviews.Domain.Flag;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Epic.Reviews.Tests.Acceptance;

/// <summary>
/// Pins hosted Flag provenance through production Reviews workflows, with a controlled Workspace verifier and real SQLite.
/// </summary>
public sealed class FlagHostedSourceAcceptanceTests
{
    private readonly Verification _verifier = new(Verified());
    private Task<ReviewsScenario> Sut => ReviewsScenario.CreateAsync((services, _) => services.AddSingleton<IWorkspaceHostedCommitVerifier>(_verifier));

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
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_VerifiedHostedRepository_PersistsIdentityAndShaAcrossRestart()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;

        await scenario.RaiseAsync(FlagId);

        await scenario.RestartAsync();

        // Act
        FlagSource? actual = await LoadSourceAsync(scenario);

        // Assert
        await Assert.That(actual).IsEqualTo(s_expectedSource);
        (Guid workspaceId, Guid repositoryId, string commit, _) = await Assert.That(_verifier.Requests).HasSingleItem();
        await Assert.That((workspaceId, repositoryId, commit)).IsEqualTo((ReviewsScenario.Workspace, ReviewsScenario.Repository, ReviewTestData.Source.Commit));
        await using ReviewsDbContext db = scenario.OpenContext();
        string snapshot = await db.Database.SqlQueryRaw<string>("SELECT SourceHostedRepositoryJson AS Value FROM Flags")
            .SingleAsync(scenario.Token);
        await Assert.That(snapshot).IsEqualTo("""{"Provider":"github","Organization":"https://github.com/billing","NativeRepositoryId":"417","ServiceUrl":"https://github.com/"}""");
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
        // Arrange
        _verifier.Result = observedInitially ? Verified() : HostedCommitVerification.Unavailable;
        await using ReviewsScenario scenario = await Sut;
        RegisteredFlag original = await scenario.RaiseAsync(FlagId);
        _verifier.Result = observedInitially ? HostedCommitVerification.IdentityMismatch : Verified();
        await scenario.RestartAsync();

        // Act
        RegisteredFlag replay = await scenario.RaiseAsync(FlagId);

        // Assert
        await Assert.That(replay).IsEqualTo(original);
        await Assert.That(_verifier.Requests).HasSingleItem();
        await Assert.That(await LoadSourceAsync(scenario)).IsEqualTo(new FlagSource(ReviewTestData.Source.Branch, ReviewTestData.Source.Commit, observedInitially ? s_expectedRepository : null));
    }

    /// <summary>
    /// An origin that resolves to another hosted repository cannot establish a Flag or an evidence revision.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_OriginHasAnotherHostedIdentity_RejectsWithoutWriting()
    {
        // Arrange
        _verifier.Result = HostedCommitVerification.IdentityMismatch;
        await using ReviewsScenario scenario = await Sut;

        // Act
        Func<Task> act = () => scenario.RaiseAsync(FlagId);

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("different hosted repository", StringComparison.Ordinal);
        await Assert.That(_verifier.Requests).HasSingleItem();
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
        // Arrange
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<HostedCommitVerification>(TaskCreationOptions.RunContinuationsAsynchronously);
        _verifier.FirstRequest = token =>
        {
            entered.SetResult();
            return release.Task.WaitAsync(token);
        };
        await using ReviewsScenario scenario = await Sut;
        scenario.Clock.Now = ReviewsScenario.RaisedAt;
        var request = new RegisterFlag(FlagId, ReviewsScenario.Workspace, ReviewsScenario.Repository,
            "Queue drops a request", "The accepted request is lost.", "Flag raiser", ReviewTestData.Source.Commit,
            new EvidencePayload(), Branch: ReviewTestData.Source.Branch);

        Task<RegisteredFlag> pending = SubmitAsync();
        RegisteredFlag winner;
        RegisteredFlag replay;

        // Act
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

        // Assert
        await Assert.That(replay).IsEqualTo(winner);
        await Assert.That(_verifier.Requests.Count).IsEqualTo(2);
        await Assert.That((await LoadSourceAsync(scenario))?.HostedRepository).IsEqualTo(s_expectedRepository);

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
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync(FlagId);

        // Act
        RegisteredFlag revised = await ReviseAsync(scenario);

        // Assert
        await Assert.That(revised.RevisionId).IsEqualTo(RevisedId);
        await scenario.RestartAsync();
        Flag retained = await LoadFlagAsync(scenario);
        await Assert.That(retained.DraftContentRevisionId.RevisionId.Value).IsEqualTo(RevisedId);
        await Assert.That(retained.State).IsEqualTo(FlagState.Raised);
        await Assert.That(retained.Source).IsEqualTo(s_expectedSource);
    }

    /// <summary>
    /// A verdict on revised evidence preserves the provider observation from registration.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task DecideAsync_RevisedFlagHasVerifiedHostedSource_ReloadsWithItsOriginalSource()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync(FlagId);
        RegisteredFlag revised = await ReviseAsync(scenario);

        // Act
        FlagDecisionReceipt decision = await scenario.DecideAsync(FlagId, FlagVerdict.Accepted, expectedRevisionId: revised.RevisionId);

        // Assert
        await Assert.That(decision.Verdict).IsEqualTo(FlagVerdict.Accepted);
        await scenario.RestartAsync();
        Flag retained = await LoadFlagAsync(scenario);
        await Assert.That(retained.State).IsEqualTo(FlagState.Accepted);
        await Assert.That(retained.Decision!.AcceptedContentRevisionId!.RevisionId.Value).IsEqualTo(RevisedId);
        await Assert.That(retained.Decision.FindingId!.Value).IsEqualTo(decision.FindingId);
        await Assert.That(retained.Source).IsEqualTo(s_expectedSource);
    }

    /// <summary>
    /// A damaged hosted source fails as unavailable storage instead of silently appearing as a local Flag.
    /// </summary>
    [Test]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task LoadAsync_HostedSourceJsonIsMalformed_ReportsUnavailableStorageWithCause()
    {
        // Arrange
        await using ReviewsScenario scenario = await Sut;
        await scenario.RaiseAsync(FlagId);
        await using ReviewsDbContext db = scenario.OpenContext();
        const string malformed = "{";

        // Act
        var actual = await db.Database.ExecuteSqlAsync(
            $"UPDATE Flags SET SourceHostedRepositoryJson = {malformed} WHERE FlagId = {FlagId}", scenario.Token);

        // Assert
        await Assert.That(actual).IsEqualTo(1);

        ReviewStorageException error = (await Assert.That(() => LoadFlagAsync(scenario)).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(error.Message).Contains("invalid data", StringComparison.Ordinal);
        await Assert.That(error.InnerException).IsAssignableTo<JsonException>();
    }

    private static Task<RegisteredFlag> ReviseAsync(ReviewsScenario scenario) =>
        scenario.ExecuteAsync<IFlagRegistrationService, RegisteredFlag>((registration, token) =>
            registration.ReviseAsync(new(FlagId, ReviewsScenario.Workspace, RevisedId, "Revised concern", "Revised consequence.",
                new EvidencePayload()), token));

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
        internal Func<CancellationToken, Task<HostedCommitVerification>>? FirstRequest { get; set; }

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
