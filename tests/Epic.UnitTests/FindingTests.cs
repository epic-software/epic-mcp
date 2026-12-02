using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Domain.PullRequests;
using Epic.Reviews.Findings;
using Epic.Workspace.Contracts;
using Xunit;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.UnitTests;

[Trait("Boundary", "Unit")]
public sealed class FindingTests
{
    private static readonly Guid RepositoryId = new("10000000-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset RegisteredAt = new(2026, 10, 20, 9, 32, 14, TimeSpan.FromHours(2));
    private static readonly RegisterFindingRequest Request = new("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "", RepositoryId);

    [Fact, Trait("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_NewOperationKey_CommitsOneFindingWithClockTimeFingerprintAndToken()
    {
        using var caller = new CancellationTokenSource();
        var storage = new FindingStorageDouble();
        FindingService subject = Subject(storage);

        FindingResponse result = await subject.RegisterAsync(Request, caller.Token);

        FindingStorageDouble.Commit commit = Assert.Single(storage.Commits);
        Assert.Equal(Request.OperationKey, storage.BegunKey!.Value);
        Assert.Equal(RepositoryId, storage.BegunRepository);
        Assert.Equal(caller.Token, storage.BeginToken);
        Assert.Equal(caller.Token, commit.Token);
        Assert.Equal(Request.OwnerReference, commit.Finding.Owner.Value);
        Assert.Equal(Request.RepositoryKey, commit.Finding.Repository.Value);
        Assert.Equal(Request.RevisionId, commit.Finding.InitialContentRevisionId.RevisionId.Value);
        Assert.Null(commit.Finding.Origin.FlagId);
        Assert.True(RegisteredAt.EqualsExact(commit.Finding.CreatedAt));
        Assert.Equal(RegistrationFingerprint.ForFinding(FindingRequestMapper.Admit(Request)), commit.Fingerprint);
        Assert.Null(commit.PullRequest);
        Assert.Equal(new FindingResponse(commit.Finding.Id.Value, Request.OperationKey, Request.Title, Request.ShortDescription, RegisteredAt), result);
        Assert.Equal(1, storage.Disposals);
    }

    [Fact, Trait("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_TwoRegistrations_ReceiveDifferentIdentities()
    {
        var storage = new FindingStorageDouble();
        FindingService subject = Subject(storage);

        FindingResponse first = await subject.RegisterAsync(Request, CancellationToken.None);
        FindingResponse second = await subject.RegisterAsync(Request with { OperationKey = "operation-30" }, CancellationToken.None);

        Assert.NotEqual(first.Id, second.Id);
    }

    [Fact, Trait("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_PendingCommit_DoesNotCompleteBeforeCommitResult()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var storage = new FindingStorageDouble { CommitCompletion = completion.Task };

        ValueTask<FindingResponse> pending = Subject(storage).RegisterAsync(Request, CancellationToken.None);

        Assert.False(pending.IsCompleted);
        Assert.Equal(0, storage.Disposals);
        completion.SetResult();
        Assert.Equal(Request.Title, (await pending).Title);
        Assert.Equal(1, storage.Disposals);
    }

    [Fact, Trait("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_RetainedKeyWithSameRequest_ReturnsOriginalWithoutCommitOrCatalogLookup()
    {
        var original = DomainFinding.CreateDirect(new("retained-17"), FindingRequestMapper.Admit(Request).Owner, FindingRequestMapper.Admit(Request).Revision, RegisteredAt.AddDays(-1));
        var storage = new FindingStorageDouble { Retained = new(RegistrationFingerprint.ForFinding(FindingRequestMapper.Admit(Request)), original) };
        var catalog = new RepositoryCatalogDouble(RepositoryId);

        FindingResponse result = await new FindingService(storage, catalog, new FixedClock(RegisteredAt)).RegisterAsync(Request, CancellationToken.None);

        Assert.Equal("retained-17", result.Id);
        Assert.True(original.CreatedAt.EqualsExact(result.RegisteredAt));
        Assert.Empty(storage.Commits);
        Assert.Equal(0, catalog.Lookups);
        Assert.Equal(1, storage.Disposals);
    }

    [Fact, Trait("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_RetainedKeyWithOtherRequest_ReportsConflictWithoutCommit()
    {
        var original = DomainFinding.CreateDirect(new("retained-17"), FindingRequestMapper.Admit(Request).Owner, FindingRequestMapper.Admit(Request).Revision, RegisteredAt);
        var storage = new FindingStorageDouble { Retained = new(RegistrationFingerprint.ForFinding(FindingRequestMapper.Admit(Request)), original) };

        ReviewConflictException error = await Assert.ThrowsAsync<ReviewConflictException>(() =>
            Subject(storage).RegisterAsync(Request with { Title = "Another title" }, CancellationToken.None).AsTask());

        Assert.Contains("Operation key", error.Message, StringComparison.Ordinal);
        Assert.Empty(storage.Commits);
        Assert.Equal(1, storage.Disposals);
    }

    [Fact, Trait("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_RetainedFindingDiffersFromItsFingerprint_ReportsInvalidStore()
    {
        var other = DomainFinding.CreateDirect(new("retained-17"), new("another-owner"), FindingRequestMapper.Admit(Request).Revision, RegisteredAt);
        var storage = new FindingStorageDouble { Retained = new(RegistrationFingerprint.ForFinding(FindingRequestMapper.Admit(Request)), other) };

        ReviewStorageException error = await Assert.ThrowsAsync<ReviewStorageException>(() =>
            Subject(storage).RegisterAsync(Request, CancellationToken.None).AsTask());

        Assert.Equal(ReviewStorageFailure.Unavailable, error.Failure);
        Assert.IsType<InvalidDataException>(error.InnerException);
    }

    [Fact, Trait("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_UnregisteredRepository_ReportsValidationWithoutCommit()
    {
        var storage = new FindingStorageDouble();
        var subject = new FindingService(storage, new RepositoryCatalogDouble(Guid.NewGuid()), new FixedClock(RegisteredAt));

        ReviewValidationException error = await Assert.ThrowsAsync<ReviewValidationException>(() => subject.RegisterAsync(Request, CancellationToken.None).AsTask());

        Assert.Contains("registered in an Epic workspace", error.Message, StringComparison.Ordinal);
        Assert.Empty(storage.Commits);
        Assert.Equal(1, storage.Disposals);
    }

    [Theory, Trait("Requirement", "finding-registration-policy")]
    [InlineData("native-17", true)]
    [InlineData("another-repository", false)]
    public async Task RegisterAsync_PullRequest_IsAdmittedOnlyForTheHostedTargetOfTheRepository(string hostedIdentity, bool admitted)
    {
        var storage = new FindingStorageDouble();
        var hosted = new HostedRepository(Guid.NewGuid(), "acme/billing", new ProviderRepositoryDto("github", "acme", hostedIdentity));
        var subject = new FindingService(storage, new RepositoryCatalogDouble(RepositoryId, hosted), new FixedClock(RegisteredAt));
        var observation = new PullRequest(new PullRequestRepository("github", "acme", "native-17"), 42, null, null, null, null, "Change", "open", false,
            null, null, null, null, RegisteredAt);
        RegisterFindingRequest request = Request with { PullRequest = PullRequestPayloadMapper.FromDomain(observation) };

        Exception? error = await Record.ExceptionAsync(() => subject.RegisterAsync(request, CancellationToken.None).AsTask());

        Assert.Equal(admitted, error is null);
        Assert.Equal(admitted ? 1 : 0, storage.Commits.Count);
        if (!admitted)
        {
            Assert.Contains("does not match this repository", Assert.IsType<ReviewValidationException>(error).Message, StringComparison.Ordinal);
        }
        else
        {
            Assert.Equal(observation.Identity, Assert.Single(storage.Commits).PullRequest!.Identity);
        }
    }

    [Theory, Trait("Requirement", "finding-registration-policy")]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task RegisterAsync_InvalidOperationKey_ReportsValidationWithoutCallingStorage(string? key)
    {
        var storage = new FindingStorageDouble();

        ReviewValidationException error = await Assert.ThrowsAsync<ReviewValidationException>(() =>
            Subject(storage).RegisterAsync(Request with { OperationKey = key! }, CancellationToken.None).AsTask());

        Assert.IsAssignableFrom<ArgumentException>(error.InnerException);
        Assert.Equal(0, storage.Calls);
    }

    [Fact, Trait("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_StorageFailure_PreservesExceptionIdentity()
    {
        var expected = new IOException("store-17");
        var storage = new FindingStorageDouble { BeginFailure = expected };

        IOException error = await Assert.ThrowsAsync<IOException>(() => Subject(storage).RegisterAsync(Request, CancellationToken.None).AsTask());

        Assert.Same(expected, error);
        Assert.Equal(1, storage.Calls);
    }

    [Fact, Trait("Requirement", "finding-registration-policy")]
    public async Task GetAsync_UnknownIdentity_ForwardsIdentityAndReturnsNull()
    {
        using var caller = new CancellationTokenSource();
        var storage = new FindingStorageDouble
        {
            Find = (id, token) =>
            {
                Assert.Equal("missing-47", id);
                Assert.Equal(caller.Token, token);
                return Task.FromResult<RetainedFinding?>(null);
            }
        };

        FindingResponse? result = await Subject(storage).GetAsync("missing-47", caller.Token);

        Assert.Null(result);
        Assert.Equal(1, storage.Calls);
    }

    [Theory, Trait("Requirement", "finding-registration-policy")]
    [InlineData(null)]
    [InlineData(" ")]
    public async Task GetAsync_BlankIdentity_ReportsValidationWithoutCallingStorage(string? id)
    {
        var storage = new FindingStorageDouble();

        await Assert.ThrowsAsync<ReviewValidationException>(() => Subject(storage).GetAsync(id!, CancellationToken.None).AsTask());

        Assert.Equal(0, storage.Calls);
    }

    private static FindingService Subject(FindingStorageDouble storage) =>
        new(storage, new RepositoryCatalogDouble(RepositoryId), new FixedClock(RegisteredAt));
}
