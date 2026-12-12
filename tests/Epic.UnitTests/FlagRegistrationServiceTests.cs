using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Flag;
using Epic.Testing;
using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

/// <summary>
/// Pins <see cref="FlagRegistrationService"/> admission, replay and lock ordering with a fixed clock and owned port doubles.
/// </summary>
[Property("Boundary", "Unit")]
[Property("Requirement", "flag-registration-policy")]
public sealed class FlagRegistrationServiceTests
{
    private static readonly Guid Workspace = new("10000000-0000-0000-0000-0000000000bb");
    private static readonly Guid Repository = new("10000000-0000-0000-0000-0000000000aa");
    private static readonly Guid s_foreignRepository = new("10000000-0000-0000-0000-0000000000cc");
    private static readonly DateTimeOffset RaisedAt = new(2026, 5, 6, 7, 8, 9, TimeSpan.FromHours(2));
    private static readonly RegisterFlag Request = new("flag-1", Workspace, Repository, "Queue drops a request", "The accepted request is lost.",
        "Flag raiser", "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207", new EvidencePayload(new("Evidence author")), SeverityLevel.High, "Report\nsecond line", Branch: "feature/retry");

    [Test]
    public async Task RegisterAsync_NewFlag_AddsOneRaisedFlagInTheRepositoryScopeAtClockTime()
    {
        using var caller = new CancellationTokenSource();
        var storage = new FlagStorageDouble { NextNumber = 7 };

        RegisteredFlag result = await Subject(storage).RegisterAsync(Request, caller.Token);

        (Guid repositoryId, Flag flag, CancellationToken token) = (await Assert.That(storage.Added).HasSingleItem())!;
        await Assert.That(repositoryId).IsEqualTo(Repository);
        await Assert.That(token).IsEqualTo(caller.Token);
        await Assert.That(flag.State).IsEqualTo(FlagState.Raised);
        await Assert.That(flag.Repository.Value).IsEqualTo("REPO");
        await Assert.That(flag.Owner.Value).IsEqualTo(Workspace.ToString("D"));
        await Assert.That(RaisedAt.EqualsExact(flag.RaisedAt)).IsTrue();
        await Assert.That(flag.Source).IsEqualTo(new FlagSource(Request.Branch, Request.Commit));
        await Assert.That(System.Text.Encoding.UTF8.GetString(flag.DraftContentRevision.GetReportBytes())).IsEqualTo("Report\r\nsecond line");
        await Assert.That(result).IsEqualTo(new RegisteredFlag("flag-1", "FLG-0007", "Raised", Request.Title, "High", "flag-flag-1"));
        await Assert.That(storage.Begun).IsEqualTo(new FlagId("flag-1"));
        await Assert.That(storage.Disposals).IsEqualTo(1);
    }

    /// <summary>
    /// Admission rejects a repository outside the workspace before acquiring the writer lock.
    /// </summary>
    [Test]
    public async Task RegisterAsync_RepositoryOutsideTheWorkspace_ReportsValidationBeforeTakingTheWriterLock()
    {
        var storage = new FlagStorageDouble();

        ReviewValidationException error = (await Assert.That(() =>
            Subject(storage).RegisterAsync(Request with { RepositoryId = s_foreignRepository }, CancellationToken.None)).ThrowsExactly<ReviewValidationException>())!;

        await Assert.That(error.Message).Contains("registered in the selected workspace", StringComparison.Ordinal);
        await Assert.That(storage.Begun).IsNull();
    }

    [Test]
    public async Task RegisterAsync_InvalidEvidence_ReportsValidationBeforeTakingTheWriterLock()
    {
        var storage = new FlagStorageDouble();

        ReviewValidationException error = (await Assert.That(() =>
            Subject(storage).RegisterAsync(Request with { Title = " " }, CancellationToken.None)).ThrowsExactly<ReviewValidationException>())!;

        // The caller reads the rule, not the name of the member that broke it.
        await Assert.That(error.Message).DoesNotContain("(Parameter", StringComparison.Ordinal);
        await Assert.That((await Assert.That(error.InnerException).IsTypeOf<ReviewRuleException>())!.Member).IsNotNull();
        await Assert.That(storage.Begun).IsNull();
    }

    /// <summary>
    /// Supplies evidence a caller can send that the model cannot hold, with the rule the caller must read.
    /// </summary>
    /// <value>An unknown execution outcome, an excerpt without a source location and a null array entry.</value>
    public static IEnumerable<Func<(EvidencePayload, string)>> UnadmittableEvidence() =>
    [
        () => (new EvidencePayload(ReproductionReport: new("Run the queue test.", [new ExecutionPayload("Passed")])), "Invalid execution outcome."),
        () => (new EvidencePayload(CodeExcerpts: [new CodeExcerptPayload(null!, "retry();")]), "An excerpt requires a source location."),
        () => (new EvidencePayload(Citations: [null!]), "Evidence arrays require non-null entries.")
    ];

    /// <summary>
    /// Evidence the payload mapper refuses is a validation failure of the caller, not an internal error.
    /// </summary>
    [Test]
    [MethodDataSource(nameof(UnadmittableEvidence))]
    public async Task RegisterAsync_EvidenceTheMapperRefuses_ReportsTheRuleBeforeTakingTheWriterLock(EvidencePayload evidence, string rule)
    {
        var storage = new FlagStorageDouble();

        ReviewValidationException error = (await Assert.That(() =>
            Subject(storage).RegisterAsync(Request with { Evidence = evidence }, CancellationToken.None)).ThrowsExactly<ReviewValidationException>())!;

        await Assert.That(error.Message).IsEqualTo(rule);
        await Assert.That(error.InnerException).IsTypeOf<ReviewRuleException>();
        await Assert.That(storage.Begun).IsNull();
    }

    /// <summary>
    /// A case-only SHA change can replay the committed receipt without acquiring the writer.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_RepeatWithDifferentCommitCasing_ReturnsTheRetainedRegistrationWithoutWriter(bool uppercase)
    {
        Flag original = Request.Raise("REPO", RaisedAt.AddDays(-1));
        var storage = new FlagStorageDouble { Retained = new(original, Repository, 3) };
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        string commit = uppercase ? Request.Commit.ToUpperInvariant() : Request.Commit;

        RegisteredFlag result = await Subject(storage).RegisterAsync(Request with { Commit = commit }, token);

        await Assert.That(result.DisplayId).IsEqualTo("FLG-0003");
        await Assert.That((await Assert.That(storage.Lookups).HasSingleItem())!).IsEqualTo((new FlagId(Request.FlagId), token));
        await Assert.That(storage.Begun).IsNull();
        await Assert.That(storage.Added).IsEmpty();
    }

    /// <summary>
    /// Reusing an identity with different admission facts conflicts without saving evidence.
    /// </summary>
    [Test]
    [Arguments("repository")]
    [Arguments("raiser")]
    [Arguments("content")]
    [Arguments("branch")]
    [Arguments("branch-case")]
    [Arguments("commit")]
    public async Task RegisterAsync_SameIdentityWithAnotherRegistration_ReportsConflictWithoutWriting(string difference)
    {
        Flag original = Request.Raise("REPO", RaisedAt);
        var storage = new FlagStorageDouble { Retained = new(original, difference == "repository" ? s_foreignRepository : Repository, 3) };
        RegisterFlag repeat = difference switch
        {
            "raiser" => Request with { RaisedBy = "Somebody else" },
            "content" => Request with { ShortDescription = "Another consequence." },
            "branch" => Request with { Branch = "release" },
            "branch-case" => Request with { Branch = Request.Branch!.ToUpperInvariant() },
            "commit" => Request with { Commit = new string('a', 40) },
            _ => Request
        };

        ReviewConflictException error = (await Assert.That(() => Subject(storage).RegisterAsync(repeat, CancellationToken.None)).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("different registration", StringComparison.Ordinal);
        await Assert.That(storage.Added).IsEmpty();
    }

    [Test]
    public async Task ReviseAsync_RaisedFlagWithNewRevision_ReplacesTheRevisionAndKeepsRaisingProvenance()
    {
        Flag original = Request.Raise("REPO", RaisedAt);
        var storage = new FlagStorageDouble { Retained = new(original, Repository, 3) };

        RegisteredFlag result = await Subject(storage).ReviseAsync(Revision("revision-B", "Edited title"), CancellationToken.None);

        Flag revised = (await Assert.That(storage.Replaced).HasSingleItem())!;
        await Assert.That(revised.DraftContentRevisionId.RevisionId.Value).IsEqualTo("revision-B");
        await Assert.That(revised.Repository.Value).IsEqualTo("REPO");
        await Assert.That(revised.RaisedBy).IsEqualTo(original.RaisedBy);
        await Assert.That(revised.Source).IsEqualTo(original.Source);
        await Assert.That(original.RaisedAt.EqualsExact(revised.RaisedAt)).IsTrue();
        await Assert.That(result).IsEqualTo(new RegisteredFlag("flag-1", "FLG-0003", "Raised", "Edited title", "Low", "revision-B"));
    }

    [Test]
    public async Task ReviseAsync_IdenticalRepeatOfTheCurrentRevision_WritesNothing()
    {
        Flag original = Request.Raise("REPO", RaisedAt);
        var storage = new FlagStorageDouble { Retained = new(original, Repository, 3) };
        var same = new ReviseFlag("flag-1", Workspace, "flag-flag-1", Request.Title, Request.ShortDescription, Request.Evidence, Request.Severity, Request.ReportMarkdown);

        RegisteredFlag result = await Subject(storage).ReviseAsync(same, CancellationToken.None);

        await Assert.That(result.RevisionId).IsEqualTo("flag-flag-1");
        await Assert.That(storage.Replaced).IsEmpty();
    }

    /// <summary>
    /// Missing and out-of-scope flags share the same outcome to preserve workspace isolation.
    /// </summary>
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ReviseAsync_AbsentOrForeignFlag_IsReportedAsNotFound(bool retainedElsewhere)
    {
        var storage = new FlagStorageDouble { Retained = retainedElsewhere ? new(Request.Raise("REPO", RaisedAt), s_foreignRepository, 3) : null };

        FlagNotFoundException error = (await Assert.That(() =>
            Subject(storage).ReviseAsync(Revision("revision-B", "Edited title"), CancellationToken.None)).ThrowsExactly<FlagNotFoundException>())!;

        await Assert.That(error.FlagId).IsEqualTo("flag-1");
        await Assert.That(storage.Replaced).IsEmpty();
    }

    [Test]
    public async Task ReviseAsync_FlagWithVerdict_ReportsConflict()
    {
        Flag dismissed = Request.Raise("REPO", RaisedAt).Dismiss(new("operation"), "decider", RaisedAt.AddHours(1));
        var storage = new FlagStorageDouble { Retained = new(dismissed, Repository, 3) };

        ReviewConflictException error = (await Assert.That(() =>
            Subject(storage).ReviseAsync(Revision("revision-B", "Edited title"), CancellationToken.None)).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("Terminal Flag", StringComparison.Ordinal);
        await Assert.That(error.InnerException).IsTypeOf<InvalidOperationException>();
        await Assert.That(storage.Replaced).IsEmpty();
    }

    [Test]
    public async Task ReviseAsync_CurrentRevisionIdentityWithOtherEvidence_ReportsConflict()
    {
        var storage = new FlagStorageDouble { Retained = new(Request.Raise("REPO", RaisedAt), Repository, 3) };

        ReviewConflictException error = (await Assert.That(() =>
            Subject(storage).ReviseAsync(Revision("flag-flag-1", "Rewritten title"), CancellationToken.None)).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).IsEqualTo("A revision identity cannot be rewritten.");
        await Assert.That((await Assert.That(error.InnerException).IsTypeOf<ReviewRuleException>())!.Member).IsEqualTo("content");
        await Assert.That(storage.Replaced).IsEmpty();
    }

    /// <summary>
    /// A replay returns the retained registration from the read path without verifying or taking the writer lock.
    /// </summary>
    [Test]
    public async Task RegisterAsync_HostedReplayMatches_ReturnsReceiptWithoutProviderOrWriter()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        var storage = new FlagStorageDouble { Retained = new(Request.Raise("REPO", RaisedAt), Repository, 3) };
        var verifier = new HostedVerifier(_ => throw new InvalidOperationException("Replays cannot reach the provider."));

        RegisteredFlag result = await Subject(storage, verifier).RegisterAsync(Request with { Commit = Request.Commit.ToUpperInvariant() }, token);

        await Assert.That(result).IsEqualTo(new RegisteredFlag("flag-1", "FLG-0003", "Raised", Request.Title, "High", "flag-flag-1"));
        await Assert.That((await Assert.That(storage.Lookups).HasSingleItem())!).IsEqualTo((new FlagId(Request.FlagId), token));
        await Assert.That(storage.Begun).IsNull();
        await Assert.That(storage.Added).IsEmpty();
        await Assert.That(verifier.Requests).IsEmpty();
    }

    /// <summary>
    /// A different commit with the same Flag ID conflicts before provider access or writer acquisition.
    /// </summary>
    [Test]
    public async Task RegisterAsync_HostedReplayChangesCommit_ReportsConflictWithoutProviderOrWriter()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        var storage = new FlagStorageDouble { Retained = new(Request.Raise("REPO", RaisedAt), Repository, 3) };
        var verifier = new HostedVerifier(_ => throw new InvalidOperationException("Conflicting replays cannot reach the provider."));

        ReviewConflictException error = (await Assert.That(() =>
            Subject(storage, verifier).RegisterAsync(Request with { Commit = new string('b', 40) }, token)).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("different registration", StringComparison.Ordinal);
        await Assert.That((await Assert.That(storage.Lookups).HasSingleItem())!).IsEqualTo((new FlagId(Request.FlagId), token));
        await Assert.That(storage.Begun).IsNull();
        await Assert.That(storage.Added).IsEmpty();
        await Assert.That(verifier.Requests).IsEmpty();
    }

    /// <summary>
    /// A verifier registered on the host cannot observe a command that fails initial admission.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task RegisterAsync_InvalidCommandWithHostedVerifier_RejectsBeforeStorageOrProvider(bool foreignRepository)
    {
        var storage = new FlagStorageDouble();
        var verifier = new HostedVerifier(_ => throw new InvalidOperationException("Invalid requests cannot reach the provider."));
        RegisterFlag invalid = foreignRepository ? Request with { RepositoryId = s_foreignRepository } : Request with { Title = " " };

        await Assert.That(() =>
            Subject(storage, verifier).RegisterAsync(invalid, TestContext.Current!.Execution.CancellationToken)).ThrowsExactly<ReviewValidationException>();

        await Assert.That(storage.Lookups).IsEmpty();
        await Assert.That(storage.Begun).IsNull();
        await Assert.That(storage.Added).IsEmpty();
        await Assert.That(verifier.Requests).IsEmpty();
    }

    /// <summary>
    /// A provider observation cannot qualify a different commit even when the verifier labels it successful.
    /// </summary>
    [Test]
    public async Task RegisterAsync_VerifierReturnsDifferentSha_RejectsWithoutWriting()
    {
        CancellationToken token = TestContext.Current!.Execution.CancellationToken;
        var storage = new FlagStorageDouble();
        string differentCommit = new('b', 40);
        var observed = new VerifiedHostedCommit(new("github", "https://github.com/team", "784"),
            new("https://github.com/"), differentCommit, CommitUrl: null);
        var verification = HostedCommitVerification.Verified(observed);
        var verifier = new HostedVerifier(_ => Task.FromResult(verification));

        InvalidOperationException error = (await Assert.That(() =>
            Subject(storage, verifier).RegisterAsync(Request, token)).ThrowsExactly<InvalidOperationException>())!;

        await Assert.That(error.Message).Contains("different commit", StringComparison.Ordinal);
        (Guid workspaceId, Guid repositoryId, string commit, _) = (await Assert.That(verifier.Requests).HasSingleItem())!;
        await Assert.That((workspaceId, repositoryId, commit)).IsEqualTo((Workspace, Repository, Request.Commit));
        await Assert.That(storage.Added).IsEmpty();
        await Assert.That(storage.Disposals).IsEqualTo(1);
    }

    /// <summary>
    /// A pending provider read delays writer acquisition, and the eventual write uses the original caller token.
    /// </summary>
    [Test]
    public async Task RegisterAsync_HostedVerificationIsPending_AcquiresWriterOnlyAfterTheReadCompletes()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current!.Execution.CancellationToken);
        caller.CancelAfter(TimeSpan.FromSeconds(5));
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<HostedCommitVerification>(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = new FlagStorageDouble();
        var verifier = new HostedVerifier(token =>
        {
            entered.SetResult();
            return release.Task.WaitAsync(token);
        });

        Task<RegisteredFlag> registration = Subject(storage, verifier).RegisterAsync(Request, caller.Token);
        try
        {
            await Task.WhenAny(registration, entered.Task).WaitAsync(caller.Token);
            await Assert.That(entered.Task.IsCompletedSuccessfully).IsTrue();
            await Assert.That(registration.IsCompleted).IsFalse();
            await Assert.That(storage.Begun).IsNull();
        }
        finally
        {
            release.SetResult(HostedCommitVerification.Unavailable);
            // Drain the operation before releasing the fixture without replacing a failed ordering assertion.
            await ((Task)registration).WaitAsync(TimeSpan.FromSeconds(5))
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }

        await registration.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current!.Execution.CancellationToken);
        await Assert.That((await Assert.That(storage.Lookups).HasSingleItem())!).IsEqualTo((new FlagId(Request.FlagId), caller.Token));
        (Guid workspaceId, Guid repositoryId, string commit, CancellationToken verificationToken) = (await Assert.That(verifier.Requests).HasSingleItem())!;
        await Assert.That((workspaceId, repositoryId, commit)).IsEqualTo((Workspace, Repository, Request.Commit));
        await Assert.That(verificationToken.CanBeCanceled).IsTrue();
        await Assert.That(verificationToken).IsNotEqualTo(caller.Token);
        (Guid repository, Flag flag, CancellationToken writeToken) = (await Assert.That(storage.Added).HasSingleItem())!;
        await Assert.That((repository, flag.Id, writeToken)).IsEqualTo((Repository, new FlagId(Request.FlagId), caller.Token));
    }

    /// <summary>
    /// Canceling the caller while verification waits stops the read and propagates the caller token before any write.
    /// </summary>
    [Test]
    public async Task RegisterAsync_CallerCancelsDuringVerification_PropagatesCancellationWithoutWriter()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current!.Execution.CancellationToken);
        var pendingProvider = new TaskCompletionSource<HostedCommitVerification>(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = new FlagStorageDouble();
        var verifier = new HostedVerifier(token =>
        {
            entered.SetResult(token);
            return pendingProvider.Task.WaitAsync(token);
        });
        Task<RegisteredFlag> registration = Subject(storage, verifier).RegisterAsync(Request, caller.Token);
        CancellationToken verificationToken;
        try
        {
            verificationToken = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current!.Execution.CancellationToken);
        }
        finally
        {
            await caller.CancelAsync();
        }

        OperationCanceledException error = (await Assert.That(() =>
            registration.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current!.Execution.CancellationToken)).Throws<OperationCanceledException>())!;

        await Assert.That(error.CancellationToken).IsEqualTo(caller.Token);
        await Assert.That(verificationToken.IsCancellationRequested).IsTrue();
        await Assert.That(verificationToken).IsNotEqualTo(caller.Token);
        await Assert.That((await Assert.That(verifier.Requests).HasSingleItem())!).IsEqualTo((Workspace, Repository, Request.Commit, verificationToken));
        await Assert.That(storage.Begun).IsNull();
        await Assert.That(storage.Added).IsEmpty();
    }

    private static ReviseFlag Revision(string revisionId, string title) =>
        new("flag-1", Workspace, revisionId, title, "Edited consequence.", new EvidencePayload(new("Evidence author")), SeverityLevel.Low, "Edited report");

    private static FlagRegistrationService Subject(FlagStorageDouble storage, IWorkspaceHostedCommitVerifier? verifier = null) =>
        new(storage, new ReviewsWorkspaceAssignments(() => WorkspaceAccess.Unrestricted, new WorkspaceCatalog()), new FixedClock(RaisedAt), verifier ?? LocalOnlyHostedCommitVerifier.Instance);

    private sealed class HostedVerifier(Func<CancellationToken, Task<HostedCommitVerification>> verify) : IWorkspaceHostedCommitVerifier
    {
        /// <summary>
        /// Records the requests and caller tokens that reached verification.
        /// </summary>
        internal List<(Guid WorkspaceId, Guid RepositoryId, string Commit, CancellationToken Token)> Requests { get; } = [];

        /// <summary>
        /// Captures the verification request before returning the scenario's outcome.
        /// </summary>
        public Task<HostedCommitVerification> VerifyAsync(Guid workspaceId, Guid repositoryId, string commit, CancellationToken cancellationToken)
        {
            Requests.Add((workspaceId, repositoryId, commit, cancellationToken));
            return verify(cancellationToken);
        }
    }

    private sealed class FlagStorageDouble : IFlagRegistrationStorageService
    {
        internal RetainedFlag? Retained { get; init; }
        internal long NextNumber { get; init; } = 1;
        internal List<(Guid RepositoryId, Flag Flag, CancellationToken Token)> Added { get; } = [];
        internal List<Flag> Replaced { get; } = [];
        internal FlagId? Begun { get; private set; }
        internal int Disposals { get; private set; }

        /// <summary>
        /// Records which committed registration the application tried to replay.
        /// </summary>
        internal List<(FlagId Id, CancellationToken Token)> Lookups { get; } = [];

        /// <summary>
        /// Captures a read before returning the fixture's committed registration.
        /// </summary>
        public Task<RetainedFlag?> FindAsync(FlagId flagId, CancellationToken cancellationToken)
        {
            Lookups.Add((flagId, cancellationToken));
            return Task.FromResult(Retained);
        }

        public Task<IFlagWriteTransaction> BeginAsync(FlagId flagId, CancellationToken cancellationToken, Guid? workspaceId = null)
        {
            Begun = flagId;
            return Task.FromResult<IFlagWriteTransaction>(new Transaction(this));
        }

        private sealed class Transaction(FlagStorageDouble owner) : IFlagWriteTransaction
        {
            public RetainedFlag? Retained => owner.Retained;

            public Task<long> AddAsync(Guid repositoryId, Flag flag, CancellationToken cancellationToken)
            {
                owner.Added.Add((repositoryId, flag, cancellationToken));
                return Task.FromResult(owner.NextNumber);
            }

            public Task ReplaceRevisionAsync(Flag revised, CancellationToken cancellationToken)
            {
                owner.Replaced.Add(revised);
                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync()
            {
                owner.Disposals++;
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class WorkspaceCatalog : IWorkspaceRepositoryAssignments
    {
        public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default) =>
            workspaceId == Workspace ? [new(workspaceId, "Workspace", Repository, "Repository", "REPO", null)] : [];
    }
}
