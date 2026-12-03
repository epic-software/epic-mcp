using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Flag;
using Epic.Workspace.Contracts;

namespace Epic.UnitTests;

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
    private readonly FlagStorageDouble _storage = new();
    private FlagRegistrationService Sut => new(_storage, new WorkspaceCatalog(), new FixedClock(RaisedAt));

    [Test]
    public async Task RegisterAsync_NewFlag_AddsOneRaisedFlagInTheRepositoryScopeAtClockTime()
    {
        // Arrange
        using var caller = new CancellationTokenSource();
        _storage.NextNumber = 7;

        // Act
        RegisteredFlag result = await Sut.RegisterAsync(Request, caller.Token);

        // Assert
        (Guid repositoryId, Flag flag, CancellationToken token) = await Assert.That(_storage.Added).HasSingleItem();
        await Assert.That(repositoryId).IsEqualTo(Repository);
        await Assert.That(token).IsEqualTo(caller.Token);
        await Assert.That(flag.State).IsEqualTo(FlagState.Raised);
        await Assert.That(flag.Repository.Value).IsEqualTo("REPO");
        await Assert.That(flag.Owner.Value).IsEqualTo(Workspace.ToString("D"));
        await Assert.That(RaisedAt.EqualsExact(flag.RaisedAt)).IsTrue();
        await Assert.That(flag.Source).IsEqualTo(new FlagSource(Request.Branch, Request.Commit));
        await Assert.That(System.Text.Encoding.UTF8.GetString(flag.DraftContentRevision.GetReportBytes())).IsEqualTo("Report\r\nsecond line");
        await Assert.That(result).IsEqualTo(new RegisteredFlag("flag-1", "FLG-0007", "Raised", Request.Title, "High", "flag-flag-1"));
        await Assert.That(_storage.Begun).IsEqualTo(new FlagId("flag-1"));
        await Assert.That(_storage.Disposals).IsEqualTo(1);
    }

    [Test]
    public async Task RegisterAsync_RepositoryOutsideTheWorkspace_ReportsValidationBeforeTakingTheWriterLock()
    {
        // Arrange

        // Act
        Func<Task> act = () =>
            Sut.RegisterAsync(Request with { RepositoryId = s_foreignRepository }, CancellationToken.None);

        // Assert
        ReviewValidationException error = (await Assert.That(act).ThrowsExactly<ReviewValidationException>())!;

        await Assert.That(error.Message).Contains("registered in the selected workspace", StringComparison.Ordinal);
        await Assert.That(_storage.Begun).IsNull();
    }

    [Test]
    public async Task RegisterAsync_InvalidEvidence_ReportsValidationBeforeTakingTheWriterLock()
    {
        // Arrange

        // Act
        Func<Task> act = () =>
            Sut.RegisterAsync(Request with { Title = " " }, CancellationToken.None);

        // Assert
        ReviewValidationException error = (await Assert.That(act).ThrowsExactly<ReviewValidationException>())!;

        // The caller reads the rule, not the name of the parameter that checks it.
        await Assert.That(error.Message).DoesNotContain("(Parameter", StringComparison.Ordinal);
        await Assert.That(((await Assert.That(error.InnerException).IsAssignableTo<ArgumentException>())!).ParamName).IsNotNull();
        await Assert.That(_storage.Begun).IsNull();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task RegisterAsync_RepeatWithDifferentCommitCasing_ReturnsTheRetainedRegistrationWithoutWriting(bool uppercase)
    {
        // Arrange
        Flag original = Request.Raise("REPO", RaisedAt.AddDays(-1));
        _storage.Retained = new(original, Repository, 3);

        string commit = uppercase ? Request.Commit.ToUpperInvariant() : Request.Commit;

        // Act
        RegisteredFlag result = await Sut.RegisterAsync(Request with { Commit = commit }, CancellationToken.None);

        // Assert
        await Assert.That(result.DisplayId).IsEqualTo("FLG-0003");
        await Assert.That(_storage.Added).IsEmpty();
        await Assert.That(_storage.Disposals).IsEqualTo(1);
    }

    [Test]
    [Arguments("repository")]
    [Arguments("raiser")]
    [Arguments("content")]
    [Arguments("branch")]
    [Arguments("branch-case")]
    [Arguments("commit")]
    public async Task RegisterAsync_SameIdentityWithAnotherRegistration_ReportsConflictWithoutWriting(string difference)
    {
        // Arrange
        Flag original = Request.Raise("REPO", RaisedAt);
        _storage.Retained = new(original, difference == "repository" ? s_foreignRepository : Repository, 3);
        RegisterFlag repeat = difference switch
        {
            "raiser" => Request with { RaisedBy = "Somebody else" },
            "content" => Request with { ShortDescription = "Another consequence." },
            "branch" => Request with { Branch = "release" },
            "branch-case" => Request with { Branch = Request.Branch!.ToUpperInvariant() },
            "commit" => Request with { Commit = new string('a', 40) },
            _ => Request
        };

        // Act
        Func<Task> act = () => Sut.RegisterAsync(repeat, CancellationToken.None);

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("different registration", StringComparison.Ordinal);
        await Assert.That(_storage.Added).IsEmpty();
    }

    [Test]
    public async Task ReviseAsync_RaisedFlagWithNewRevision_ReplacesTheRevisionAndKeepsRaisingProvenance()
    {
        // Arrange
        Flag original = Request.Raise("REPO", RaisedAt);
        _storage.Retained = new(original, Repository, 3);

        // Act
        RegisteredFlag result = await Sut.ReviseAsync(Revision("revision-B", "Edited title"), CancellationToken.None);

        // Assert
        Flag revised = await Assert.That(_storage.Replaced).HasSingleItem();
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
        // Arrange
        Flag original = Request.Raise("REPO", RaisedAt);
        _storage.Retained = new(original, Repository, 3);
        var same = new ReviseFlag("flag-1", Workspace, "flag-flag-1", Request.Title, Request.ShortDescription, Request.Evidence, Request.Severity, Request.ReportMarkdown);

        // Act
        RegisteredFlag result = await Sut.ReviseAsync(same, CancellationToken.None);

        // Assert
        await Assert.That(result.RevisionId).IsEqualTo("flag-flag-1");
        await Assert.That(_storage.Replaced).IsEmpty();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ReviseAsync_AbsentOrForeignFlag_IsReportedAsNotFound(bool retainedElsewhere)
    {
        // Arrange
        _storage.Retained = retainedElsewhere ? new(Request.Raise("REPO", RaisedAt), s_foreignRepository, 3) : null;

        // Act
        Func<Task> act = () =>
            Sut.ReviseAsync(Revision("revision-B", "Edited title"), CancellationToken.None);

        // Assert
        FlagNotFoundException error = (await Assert.That(act).ThrowsExactly<FlagNotFoundException>())!;

        await Assert.That(error.FlagId).IsEqualTo("flag-1");
        await Assert.That(_storage.Replaced).IsEmpty();
    }

    [Test]
    public async Task ReviseAsync_FlagWithVerdict_ReportsConflict()
    {
        // Arrange
        Flag dismissed = Request.Raise("REPO", RaisedAt).Dismiss(new("operation"), "decider", RaisedAt.AddHours(1));
        _storage.Retained = new(dismissed, Repository, 3);

        // Act
        Func<Task> act = () =>
            Sut.ReviseAsync(Revision("revision-B", "Edited title"), CancellationToken.None);

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("Terminal Flag", StringComparison.Ordinal);
        await Assert.That(error.InnerException).IsTypeOf<InvalidOperationException>();
        await Assert.That(_storage.Replaced).IsEmpty();
    }

    [Test]
    public async Task ReviseAsync_CurrentRevisionIdentityWithOtherEvidence_ReportsConflict()
    {
        // Arrange
        _storage.Retained = new(Request.Raise("REPO", RaisedAt), Repository, 3);

        // Act
        Func<Task> act = () =>
            Sut.ReviseAsync(Revision("flag-flag-1", "Rewritten title"), CancellationToken.None);

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).IsEqualTo("A revision identity cannot be rewritten.");
        await Assert.That(((await Assert.That(error.InnerException).IsTypeOf<ArgumentException>())!).ParamName).IsEqualTo("content");
        await Assert.That(_storage.Replaced).IsEmpty();
    }

    [Property("Boundary", "Unit")]
    [Property("Requirement", "flag-registration-policy")]
    public sealed class HostedRegistrationTests
    {
        private readonly FlagStorageDouble _storage = new();
        private readonly HostedVerifier _verifier = new();
        private FlagRegistrationService Sut => new(_storage, new WorkspaceCatalog(), new FixedClock(RaisedAt), _verifier);

        /// <summary>
        /// A replay returns the retained registration from the read path without verifying or taking the writer lock.
        /// </summary>
        [Test]
        public async Task RegisterAsync_HostedReplayMatches_ReturnsReceiptWithoutProviderOrWriter(CancellationToken cancellationToken)
        {
            // Arrange
            _storage.Retained = new(Request.Raise("REPO", RaisedAt), Repository, 3);

            // Act
            RegisteredFlag result = await Sut.RegisterAsync(Request with { Commit = Request.Commit.ToUpperInvariant() }, cancellationToken);

            // Assert
            await Assert.That(result).IsEqualTo(new RegisteredFlag("flag-1", "FLG-0003", "Raised", Request.Title, "High", "flag-flag-1"));
            await Assert.That(_storage.Lookups.Single()).IsEqualTo((new FlagId(Request.FlagId), cancellationToken));
            await Assert.That(_storage.Begun).IsNull();
            await Assert.That(_storage.Added).IsEmpty();
            await Assert.That(_verifier.Requests).IsEmpty();
        }

        /// <summary>
        /// A different commit with the same Flag ID conflicts before provider access or writer acquisition.
        /// </summary>
        [Test]
        public async Task RegisterAsync_HostedReplayChangesCommit_ReportsConflictWithoutProviderOrWriter(CancellationToken cancellationToken)
        {
            // Arrange
            _storage.Retained = new(Request.Raise("REPO", RaisedAt), Repository, 3);

            // Act
            Func<Task> act = () =>
                Sut.RegisterAsync(Request with { Commit = new string('b', 40) }, cancellationToken);

            // Assert
            ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

            await Assert.That(error.Message).Contains("different registration", StringComparison.Ordinal);
            await Assert.That(_storage.Lookups.Single()).IsEqualTo((new FlagId(Request.FlagId), cancellationToken));
            await Assert.That(_storage.Begun).IsNull();
            await Assert.That(_storage.Added).IsEmpty();
            await Assert.That(_verifier.Requests).IsEmpty();
        }

        /// <summary>
        /// A verifier registered on the host cannot observe a command that fails initial admission.
        /// </summary>
        [Test]
        [Arguments(true)]
        [Arguments(false)]
        public async Task RegisterAsync_InvalidCommandWithHostedVerifier_RejectsBeforeStorageOrProvider(bool foreignRepository, CancellationToken cancellationToken)
        {
            // Arrange
            RegisterFlag invalid = foreignRepository ? Request with { RepositoryId = s_foreignRepository } : Request with { Title = " " };

            // Act
            Func<Task> act = () =>
                Sut.RegisterAsync(invalid, cancellationToken);

            // Assert
            await Assert.That(act).ThrowsExactly<ReviewValidationException>();

            await Assert.That(_storage.Lookups).IsEmpty();
            await Assert.That(_storage.Begun).IsNull();
            await Assert.That(_storage.Added).IsEmpty();
            await Assert.That(_verifier.Requests).IsEmpty();
        }

        /// <summary>
        /// A provider observation cannot qualify a different commit even when the verifier labels it successful.
        /// </summary>
        [Test]
        public async Task RegisterAsync_VerifierReturnsDifferentSha_RejectsWithoutWriting(CancellationToken cancellationToken)
        {
            // Arrange
            string differentCommit = new('b', 40);
            var observed = new VerifiedHostedCommit(new("github", "https://github.com/team", "784"),
                new("https://github.com/"), differentCommit);
            var verification = HostedCommitVerification.Verified(observed);
            _verifier.Respond = _ => Task.FromResult(verification);

            // Act
            Func<Task> act = () =>
                Sut.RegisterAsync(Request, cancellationToken);

            // Assert
            InvalidOperationException error = (await Assert.That(act).ThrowsExactly<InvalidOperationException>())!;

            await Assert.That(error.Message).Contains("different commit", StringComparison.Ordinal);
            (Guid workspaceId, Guid repositoryId, string commit, _) = await Assert.That(_verifier.Requests).HasSingleItem();
            await Assert.That((workspaceId, repositoryId, commit)).IsEqualTo((Workspace, Repository, Request.Commit));
            await Assert.That(_storage.Added).IsEmpty();
            await Assert.That(_storage.Disposals).IsEqualTo(1);
        }

        /// <summary>
        /// A pending provider read keeps the SQLite writer available and the eventual write uses the original caller token.
        /// </summary>
        [Test]
        public async Task RegisterAsync_HostedVerificationIsPending_AcquiresWriterOnlyAfterTheReadCompletes(CancellationToken cancellationToken)
        {
            // Arrange
            using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            caller.CancelAfter(TimeSpan.FromSeconds(5));
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource<HostedCommitVerification>(TaskCreationOptions.RunContinuationsAsynchronously);
            _verifier.Respond = token =>
            {
                entered.SetResult();
                return release.Task.WaitAsync(token);
            };

            Task<RegisteredFlag> registration = Sut.RegisterAsync(Request, caller.Token);
            bool readPrecededWrite;

            // Act
            try
            {
                await Task.WhenAny(registration, entered.Task).WaitAsync(caller.Token);
                readPrecededWrite = entered.Task.IsCompletedSuccessfully && !registration.IsCompleted && _storage.Begun is null;
            }
            finally
            {
                release.SetResult(HostedCommitVerification.Unavailable);
                await registration;
            }

            // Assert
            await Assert.That(readPrecededWrite).IsTrue();
            await Assert.That(_storage.Lookups.Single()).IsEqualTo((new FlagId(Request.FlagId), caller.Token));
            (Guid workspaceId, Guid repositoryId, string commit, CancellationToken verificationToken) = await Assert.That(_verifier.Requests).HasSingleItem();
            await Assert.That((workspaceId, repositoryId, commit)).IsEqualTo((Workspace, Repository, Request.Commit));
            await Assert.That(verificationToken.CanBeCanceled).IsTrue();
            await Assert.That(verificationToken).IsNotEqualTo(caller.Token);
            await Assert.That((_storage.Added.Single()).Token).IsEqualTo(caller.Token);
        }

        /// <summary>
        /// Canceling the caller while verification waits stops the read and propagates the caller token before any write.
        /// </summary>
        [Test]
        public async Task RegisterAsync_CallerCancelsDuringVerification_PropagatesCancellationWithoutWriter(CancellationToken cancellationToken)
        {
            // Arrange
            using var caller = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var pendingProvider = new TaskCompletionSource<HostedCommitVerification>(TaskCreationOptions.RunContinuationsAsynchronously);
            var entered = new TaskCompletionSource<CancellationToken>(TaskCreationOptions.RunContinuationsAsynchronously);
            _verifier.Respond = token =>
            {
                entered.SetResult(token);
                return pendingProvider.Task.WaitAsync(token);
            };
            Task<RegisteredFlag> registration = Sut.RegisterAsync(Request, caller.Token);
            CancellationToken verificationToken;
            try
            {
                verificationToken = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            }
            finally
            {
                await caller.CancelAsync();
            }

            // Act
            Func<Task> act = () =>
                registration.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

            // Assert
            OperationCanceledException error = (await Assert.That(act).Throws<OperationCanceledException>())!;

            await Assert.That(error.CancellationToken).IsEqualTo(caller.Token);
            await Assert.That(verificationToken.IsCancellationRequested).IsTrue();
            await Assert.That(verificationToken).IsNotEqualTo(caller.Token);
            await Assert.That(_storage.Begun).IsNull();
            await Assert.That(_storage.Added).IsEmpty();
        }
    }

    private static ReviseFlag Revision(string revisionId, string title) =>
        new("flag-1", Workspace, revisionId, title, "Edited consequence.", new EvidencePayload(new("Evidence author")), SeverityLevel.Low, "Edited report");

    private sealed class HostedVerifier : IWorkspaceHostedCommitVerifier
    {
        internal Func<CancellationToken, Task<HostedCommitVerification>> Respond { get; set; } =
            _ => throw new InvalidOperationException("Unexpected hosted commit verification.");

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
            return Respond(cancellationToken);
        }
    }

    private sealed class FlagStorageDouble : IFlagRegistrationStorageService
    {
        internal RetainedFlag? Retained { get; set; }
        internal long NextNumber { get; set; } = 1;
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
