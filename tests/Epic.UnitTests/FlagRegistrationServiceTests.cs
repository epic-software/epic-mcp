using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Flag;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.UnitTests;

/// <summary>
/// Pins <see cref="FlagRegistrationService"/> admission, replay and lock ordering with a fixed clock and owned port doubles.
/// </summary>
[Trait("Boundary", "Unit")]
[Trait("Requirement", "flag-registration-policy")]
public sealed class FlagRegistrationServiceTests
{
    private static readonly Guid Workspace = new("10000000-0000-0000-0000-0000000000bb");
    private static readonly Guid Repository = new("10000000-0000-0000-0000-0000000000aa");
    private static readonly Guid s_foreignRepository = new("10000000-0000-0000-0000-0000000000cc");
    private static readonly DateTimeOffset RaisedAt = new(2026, 5, 6, 7, 8, 9, TimeSpan.FromHours(2));
    private static readonly RegisterFlag Request = new("flag-1", Workspace, Repository, "Queue drops a request", "The accepted request is lost.",
        "Flag raiser", "4f8a2c17cfc14e1dad44cf103ebc2edc19c74207", new EvidencePayload(new("Evidence author")), SeverityLevel.High, "Report\nsecond line", Branch: "feature/retry");

    [Fact]
    public async Task RegisterAsync_NewFlag_AddsOneRaisedFlagInTheRepositoryScopeAtClockTime()
    {
        using var caller = new CancellationTokenSource();
        var storage = new FlagStorageDouble { NextNumber = 7 };

        RegisteredFlag result = await Subject(storage).RegisterAsync(Request, caller.Token);

        (Guid repositoryId, Flag flag, CancellationToken token) = Assert.Single(storage.Added);
        Assert.Equal(Repository, repositoryId);
        Assert.Equal(caller.Token, token);
        Assert.Equal(FlagState.Raised, flag.State);
        Assert.Equal("REPO", flag.Repository.Value);
        Assert.Equal(Workspace.ToString("D"), flag.Owner.Value);
        Assert.True(RaisedAt.EqualsExact(flag.RaisedAt));
        Assert.Equal(new FlagSource(Request.Branch, Request.Commit), flag.Source);
        Assert.Equal("Report\r\nsecond line", System.Text.Encoding.UTF8.GetString(flag.DraftContentRevision.GetReportBytes()));
        Assert.Equal(new RegisteredFlag("flag-1", "FLG-0007", "Raised", Request.Title, "High", "flag-flag-1"), result);
        Assert.Equal(new FlagId("flag-1"), storage.Begun);
        Assert.Equal(1, storage.Disposals);
    }

    /// <summary>
    /// Admission rejects a repository outside the workspace before acquiring the writer lock.
    /// </summary>
    [Fact]
    public async Task RegisterAsync_RepositoryOutsideTheWorkspace_ReportsValidationBeforeTakingTheWriterLock()
    {
        var storage = new FlagStorageDouble();

        ReviewValidationException error = await Assert.ThrowsAsync<ReviewValidationException>(() =>
            Subject(storage).RegisterAsync(Request with { RepositoryId = s_foreignRepository }, CancellationToken.None));

        Assert.Contains("registered in the selected workspace", error.Message, StringComparison.Ordinal);
        Assert.Null(storage.Begun);
    }

    [Fact]
    public async Task RegisterAsync_InvalidEvidence_ReportsValidationBeforeTakingTheWriterLock()
    {
        var storage = new FlagStorageDouble();

        ReviewValidationException error = await Assert.ThrowsAsync<ReviewValidationException>(() =>
            Subject(storage).RegisterAsync(Request with { Title = " " }, CancellationToken.None));

        // The caller reads the rule, not the name of the parameter that checks it.
        Assert.DoesNotContain("(Parameter", error.Message, StringComparison.Ordinal);
        Assert.NotNull(Assert.IsAssignableFrom<ArgumentException>(error.InnerException).ParamName);
        Assert.Null(storage.Begun);
    }

    /// <summary>
    /// A case-only SHA change can replay the committed receipt without acquiring the writer.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [EpicRequirement("BR-REVIEW-PROVENANCE")]
    public async Task RegisterAsync_RepeatWithDifferentCommitCasing_ReturnsTheRetainedRegistrationWithoutWriter(bool uppercase)
    {
        Flag original = Request.Raise("REPO", RaisedAt.AddDays(-1));
        var storage = new FlagStorageDouble { Retained = new(original, Repository, 3) };
        CancellationToken token = TestContext.Current.CancellationToken;
        string commit = uppercase ? Request.Commit.ToUpperInvariant() : Request.Commit;

        RegisteredFlag result = await Subject(storage).RegisterAsync(Request with { Commit = commit }, token);

        Assert.Equal("FLG-0003", result.DisplayId);
        Assert.Equal((new FlagId(Request.FlagId), token), Assert.Single(storage.Lookups));
        Assert.Null(storage.Begun);
        Assert.Empty(storage.Added);
    }

    /// <summary>
    /// Reusing an identity with different admission facts conflicts without saving evidence.
    /// </summary>
    [Theory]
    [InlineData("repository")]
    [InlineData("raiser")]
    [InlineData("content")]
    [InlineData("branch")]
    [InlineData("branch-case")]
    [InlineData("commit")]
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

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() => Subject(storage).RegisterAsync(repeat, CancellationToken.None));

        Assert.Contains("different registration", error.Message, StringComparison.Ordinal);
        Assert.Empty(storage.Added);
    }

    [Fact]
    public async Task ReviseAsync_RaisedFlagWithNewRevision_ReplacesTheRevisionAndKeepsRaisingProvenance()
    {
        Flag original = Request.Raise("REPO", RaisedAt);
        var storage = new FlagStorageDouble { Retained = new(original, Repository, 3) };

        RegisteredFlag result = await Subject(storage).ReviseAsync(Revision("revision-B", "Edited title"), CancellationToken.None);

        Flag revised = Assert.Single(storage.Replaced);
        Assert.Equal("revision-B", revised.DraftContentRevisionId.RevisionId.Value);
        Assert.Equal("REPO", revised.Repository.Value);
        Assert.Equal(original.RaisedBy, revised.RaisedBy);
        Assert.Equal(original.Source, revised.Source);
        Assert.True(original.RaisedAt.EqualsExact(revised.RaisedAt));
        Assert.Equal(new RegisteredFlag("flag-1", "FLG-0003", "Raised", "Edited title", "Low", "revision-B"), result);
    }

    [Fact]
    public async Task ReviseAsync_IdenticalRepeatOfTheCurrentRevision_WritesNothing()
    {
        Flag original = Request.Raise("REPO", RaisedAt);
        var storage = new FlagStorageDouble { Retained = new(original, Repository, 3) };
        var same = new ReviseFlag("flag-1", Workspace, "flag-flag-1", Request.Title, Request.ShortDescription, Request.Evidence, Request.Severity, Request.ReportMarkdown);

        RegisteredFlag result = await Subject(storage).ReviseAsync(same, CancellationToken.None);

        Assert.Equal("flag-flag-1", result.RevisionId);
        Assert.Empty(storage.Replaced);
    }

    /// <summary>
    /// Missing and out-of-scope flags share the same outcome to preserve workspace isolation.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReviseAsync_AbsentOrForeignFlag_IsReportedAsNotFound(bool retainedElsewhere)
    {
        var storage = new FlagStorageDouble { Retained = retainedElsewhere ? new(Request.Raise("REPO", RaisedAt), s_foreignRepository, 3) : null };

        FlagNotFoundException error = await Assert.ThrowsAsync<FlagNotFoundException>(() =>
            Subject(storage).ReviseAsync(Revision("revision-B", "Edited title"), CancellationToken.None));

        Assert.Equal("flag-1", error.FlagId);
        Assert.Empty(storage.Replaced);
    }

    [Fact]
    public async Task ReviseAsync_FlagWithVerdict_ReportsConflict()
    {
        Flag dismissed = Request.Raise("REPO", RaisedAt).Dismiss(new("operation"), "decider", RaisedAt.AddHours(1));
        var storage = new FlagStorageDouble { Retained = new(dismissed, Repository, 3) };

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() =>
            Subject(storage).ReviseAsync(Revision("revision-B", "Edited title"), CancellationToken.None));

        Assert.Contains("Terminal Flag", error.Message, StringComparison.Ordinal);
        Assert.IsType<InvalidOperationException>(error.InnerException);
        Assert.Empty(storage.Replaced);
    }

    [Fact]
    public async Task ReviseAsync_CurrentRevisionIdentityWithOtherEvidence_ReportsConflict()
    {
        var storage = new FlagStorageDouble { Retained = new(Request.Raise("REPO", RaisedAt), Repository, 3) };

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() =>
            Subject(storage).ReviseAsync(Revision("flag-flag-1", "Rewritten title"), CancellationToken.None));

        Assert.Equal("A revision identity cannot be rewritten.", error.Message);
        Assert.Equal("content", Assert.IsType<ArgumentException>(error.InnerException).ParamName);
        Assert.Empty(storage.Replaced);
    }

    /// <summary>
    /// A replay returns the retained registration from the read path without verifying or taking the writer lock.
    /// </summary>
    [Fact]
    public async Task RegisterAsync_HostedReplayMatches_ReturnsReceiptWithoutProviderOrWriter()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var storage = new FlagStorageDouble { Retained = new(Request.Raise("REPO", RaisedAt), Repository, 3) };
        var verifier = new HostedVerifier(_ => throw new InvalidOperationException("Replays cannot reach the provider."));

        RegisteredFlag result = await Subject(storage, verifier).RegisterAsync(Request with { Commit = Request.Commit.ToUpperInvariant() }, token);

        Assert.Equal(new RegisteredFlag("flag-1", "FLG-0003", "Raised", Request.Title, "High", "flag-flag-1"), result);
        Assert.Equal((new FlagId(Request.FlagId), token), Assert.Single(storage.Lookups));
        Assert.Null(storage.Begun);
        Assert.Empty(storage.Added);
        Assert.Empty(verifier.Requests);
    }

    /// <summary>
    /// A different commit with the same Flag ID conflicts before provider access or writer acquisition.
    /// </summary>
    [Fact]
    public async Task RegisterAsync_HostedReplayChangesCommit_ReportsConflictWithoutProviderOrWriter()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var storage = new FlagStorageDouble { Retained = new(Request.Raise("REPO", RaisedAt), Repository, 3) };
        var verifier = new HostedVerifier(_ => throw new InvalidOperationException("Conflicting replays cannot reach the provider."));

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() =>
            Subject(storage, verifier).RegisterAsync(Request with { Commit = new string('b', 40) }, token));

        Assert.Contains("different registration", error.Message, StringComparison.Ordinal);
        Assert.Equal((new FlagId(Request.FlagId), token), Assert.Single(storage.Lookups));
        Assert.Null(storage.Begun);
        Assert.Empty(storage.Added);
        Assert.Empty(verifier.Requests);
    }

    /// <summary>
    /// A verifier registered on the host cannot observe a command that fails initial admission.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RegisterAsync_InvalidCommandWithHostedVerifier_RejectsBeforeStorageOrProvider(bool foreignRepository)
    {
        var storage = new FlagStorageDouble();
        var verifier = new HostedVerifier(_ => throw new InvalidOperationException("Invalid requests cannot reach the provider."));
        RegisterFlag invalid = foreignRepository ? Request with { RepositoryId = s_foreignRepository } : Request with { Title = " " };

        await Assert.ThrowsAsync<ReviewValidationException>(() =>
            Subject(storage, verifier).RegisterAsync(invalid, TestContext.Current.CancellationToken));

        Assert.Empty(storage.Lookups);
        Assert.Null(storage.Begun);
        Assert.Empty(storage.Added);
        Assert.Empty(verifier.Requests);
    }

    /// <summary>
    /// A provider observation cannot qualify a different commit even when the verifier labels it successful.
    /// </summary>
    [Fact]
    public async Task RegisterAsync_VerifierReturnsDifferentSha_RejectsWithoutWriting()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        var storage = new FlagStorageDouble();
        string differentCommit = new('b', 40);
        var observed = new VerifiedHostedCommit(new("github", "https://github.com/team", "784"),
            new("https://github.com/"), differentCommit, CommitUrl: null);
        var verification = HostedCommitVerification.Verified(observed);
        var verifier = new HostedVerifier(_ => Task.FromResult(verification));

        InvalidOperationException error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Subject(storage, verifier).RegisterAsync(Request, token));

        Assert.Contains("different commit", error.Message, StringComparison.Ordinal);
        (Guid workspaceId, Guid repositoryId, string commit, _) = Assert.Single(verifier.Requests);
        Assert.Equal((Workspace, Repository, Request.Commit), (workspaceId, repositoryId, commit));
        Assert.Empty(storage.Added);
        Assert.Equal(1, storage.Disposals);
    }

    /// <summary>
    /// A pending provider read delays writer acquisition, and the eventual write uses the original caller token.
    /// </summary>
    [Fact]
    public async Task RegisterAsync_HostedVerificationIsPending_AcquiresWriterOnlyAfterTheReadCompletes()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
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
            Assert.True(entered.Task.IsCompletedSuccessfully);
            Assert.False(registration.IsCompleted);
            Assert.Null(storage.Begun);
        }
        finally
        {
            release.SetResult(HostedCommitVerification.Unavailable);
            // Drain the operation before releasing the fixture without replacing a failed ordering assertion.
            await ((Task)registration).WaitAsync(TimeSpan.FromSeconds(5))
                .ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
        }

        await registration.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        Assert.Equal((new FlagId(Request.FlagId), caller.Token), Assert.Single(storage.Lookups));
        (Guid workspaceId, Guid repositoryId, string commit, CancellationToken verificationToken) = Assert.Single(verifier.Requests);
        Assert.Equal((Workspace, Repository, Request.Commit), (workspaceId, repositoryId, commit));
        Assert.True(verificationToken.CanBeCanceled);
        Assert.NotEqual(caller.Token, verificationToken);
        (Guid repository, Flag flag, CancellationToken writeToken) = Assert.Single(storage.Added);
        Assert.Equal((Repository, new FlagId(Request.FlagId), caller.Token), (repository, flag.Id, writeToken));
    }

    /// <summary>
    /// Canceling the caller while verification waits stops the read and propagates the caller token before any write.
    /// </summary>
    [Fact]
    public async Task RegisterAsync_CallerCancelsDuringVerification_PropagatesCancellationWithoutWriter()
    {
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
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
            verificationToken = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
        finally
        {
            await caller.CancelAsync();
        }

        OperationCanceledException error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            registration.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken));

        Assert.Equal(caller.Token, error.CancellationToken);
        Assert.True(verificationToken.IsCancellationRequested);
        Assert.NotEqual(caller.Token, verificationToken);
        Assert.Equal((Workspace, Repository, Request.Commit, verificationToken), Assert.Single(verifier.Requests));
        Assert.Null(storage.Begun);
        Assert.Empty(storage.Added);
    }

    private static ReviseFlag Revision(string revisionId, string title) =>
        new("flag-1", Workspace, revisionId, title, "Edited consequence.", new EvidencePayload(new("Evidence author")), SeverityLevel.Low, "Edited report");

    private static FlagRegistrationService Subject(FlagStorageDouble storage, IWorkspaceHostedCommitVerifier? verifier = null) =>
        new(storage, new WorkspaceCatalog(), new FixedClock(RaisedAt), verifier ?? LocalOnlyHostedCommitVerifier.Instance);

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

        public Task<IFlagWriteTransaction> BeginAsync(FlagId flagId, CancellationToken cancellationToken)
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

    private sealed class WorkspaceCatalog : IWorkspaceCatalogQueryService
    {
        public IReadOnlyList<RepositoryCheckout> ListRepositories(Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default) =>
            workspaceId == Workspace ? [new(workspaceId, "Workspace", Repository, "Repository", "REPO", null)] : [];

        public IReadOnlyList<WorkspaceSummary> ListWorkspaces(Guid? organizationId = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public WorkspaceSummary? FindWorkspace(Guid workspaceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public RepositoryRegistration? FindRepository(Guid repositoryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
