using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Flag;
using Epic.Workspace.Contracts;
using Xunit;

namespace Epic.UnitTests;

[Trait("Boundary", "Unit")]
[Trait("Requirement", "flag-registration-policy")]
public sealed class FlagRegistrationServiceTests
{
    private static readonly Guid Workspace = new("10000000-0000-0000-0000-0000000000bb");
    private static readonly Guid Repository = new("10000000-0000-0000-0000-0000000000aa");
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

    [Fact]
    public async Task RegisterAsync_RepositoryOutsideTheWorkspace_ReportsValidationBeforeTakingTheWriterLock()
    {
        var storage = new FlagStorageDouble();

        ReviewValidationException error = await Assert.ThrowsAsync<ReviewValidationException>(() =>
            Subject(storage).RegisterAsync(Request with { RepositoryId = Guid.NewGuid() }, CancellationToken.None));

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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegisterAsync_RepeatWithDifferentCommitCasing_ReturnsTheRetainedRegistrationWithoutWriting(bool uppercase)
    {
        Flag original = Request.Raise("REPO", RaisedAt.AddDays(-1));
        var storage = new FlagStorageDouble { Retained = new(original, Repository, 3) };

        string commit = uppercase ? Request.Commit.ToUpperInvariant() : Request.Commit;
        RegisteredFlag result = await Subject(storage).RegisterAsync(Request with { Commit = commit }, CancellationToken.None);

        Assert.Equal("FLG-0003", result.DisplayId);
        Assert.Empty(storage.Added);
        Assert.Equal(1, storage.Disposals);
    }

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
        var storage = new FlagStorageDouble { Retained = new(original, difference == "repository" ? Guid.NewGuid() : Repository, 3) };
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReviseAsync_AbsentOrForeignFlag_IsReportedAsNotFound(bool retainedElsewhere)
    {
        var storage = new FlagStorageDouble { Retained = retainedElsewhere ? new(Request.Raise("REPO", RaisedAt), Guid.NewGuid(), 3) : null };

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

    private static ReviseFlag Revision(string revisionId, string title) =>
        new("flag-1", Workspace, revisionId, title, "Edited consequence.", new EvidencePayload(new("Evidence author")), SeverityLevel.Low, "Edited report");

    private static FlagRegistrationService Subject(FlagStorageDouble storage) => new(storage, new WorkspaceCatalog(), new FixedClock(RaisedAt));

    private sealed class FlagStorageDouble : IFlagRegistrationStorageService
    {
        internal RetainedFlag? Retained { get; init; }
        internal long NextNumber { get; init; } = 1;
        internal List<(Guid RepositoryId, Flag Flag, CancellationToken Token)> Added { get; } = [];
        internal List<Flag> Replaced { get; } = [];
        internal FlagId? Begun { get; private set; }
        internal int Disposals { get; private set; }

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
