using Epic.Reviews;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.PullRequests;
using Epic.Reviews.Findings;
using Epic.Workspace.Contracts;
using TUnit.Mocks.Arguments;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.UnitTests;

[Property("Boundary", "Unit")]
public sealed class FindingTests
{
    private static readonly Guid RepositoryId = new("10000000-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset RegisteredAt = new(2026, 10, 20, 9, 32, 14, TimeSpan.FromHours(2));
    private static readonly RegisterFindingRequest Request = new("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "", RepositoryId);
    private readonly FindingStorageDouble _storage = new();
    private FindingService Sut => RegisteredSubject(CancellationToken.None);

    private FindingService RegisteredSubject(CancellationToken cancellationToken, params HostedRepository[] hosted)
    {
        IWorkspaceCatalogQueryServiceMock catalog = IWorkspaceCatalogQueryService.Mock();
        catalog.FindRepository(RepositoryId, cancellationToken).Returns(new RepositoryRegistration(RepositoryId, hosted));
        return new FindingService(_storage, catalog, new FixedClock(RegisteredAt));
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_NewOperationKey_CommitsOneFindingWithClockTimeFingerprintAndToken()
    {
        // Arrange
        using var caller = new CancellationTokenSource();
        FindingService subject = RegisteredSubject(caller.Token);

        // Act
        FindingResponse result = await subject.RegisterAsync(Request, caller.Token);

        // Assert
        FindingStorageDouble.Commit commit = await Assert.That(_storage.Commits).HasSingleItem();
        await Assert.That(_storage.BegunKey!.Value).IsEqualTo(Request.OperationKey);
        await Assert.That(_storage.BegunRepository).IsEqualTo(RepositoryId);
        await Assert.That(_storage.BeginToken).IsEqualTo(caller.Token);
        await Assert.That(commit.Token).IsEqualTo(caller.Token);
        await Assert.That(commit.Finding.Owner.Value).IsEqualTo(Request.OwnerReference);
        await Assert.That(commit.Finding.Repository.Value).IsEqualTo(Request.RepositoryKey);
        await Assert.That(commit.Finding.InitialContentRevisionId.RevisionId.Value).IsEqualTo(Request.RevisionId);
        await Assert.That(commit.Finding.Origin.FlagId).IsNull();
        await Assert.That(RegisteredAt.EqualsExact(commit.Finding.CreatedAt)).IsTrue();
        await Assert.That(commit.Fingerprint).IsEquivalentTo(RegistrationFingerprint.ForFinding(FindingRequestMapper.Admit(Request)), CollectionOrdering.Matching);
        await Assert.That(commit.PullRequest).IsNull();
        await Assert.That(result).IsEqualTo(new FindingResponse(commit.Finding.Id.Value, Request.OperationKey, Request.Title, Request.ShortDescription, RegisteredAt));
        await Assert.That(_storage.Disposals).IsEqualTo(1);
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_TwoRegistrations_ReceiveDifferentIdentities()
    {
        // Arrange
        FindingService subject = Sut;

        FindingResponse first = await subject.RegisterAsync(Request, CancellationToken.None);

        // Act
        FindingResponse second = await subject.RegisterAsync(Request with { OperationKey = "operation-30" }, CancellationToken.None);

        // Assert
        await Assert.That(second.Id).IsNotEqualTo(first.Id);
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_PendingCommit_DoesNotCompleteBeforeCommitResult()
    {
        // Arrange
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _storage.CommitCompletion = completion.Task;

        // Act
        ValueTask<FindingResponse> pending = Sut.RegisterAsync(Request, CancellationToken.None);

        // Assert
        await Assert.That(pending.IsCompleted).IsFalse();
        await Assert.That(_storage.Disposals).IsEqualTo(0);
        completion.SetResult();
        await Assert.That((await pending).Title).IsEqualTo(Request.Title);
        await Assert.That(_storage.Disposals).IsEqualTo(1);
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_RetainedKeyWithSameRequest_ReturnsOriginalWithoutCommitOrCatalogLookup()
    {
        // Arrange
        var original = DomainFinding.CreateDirect(new("retained-17"), FindingRequestMapper.Admit(Request).Owner, FindingRequestMapper.Admit(Request).Revision, RegisteredAt.AddDays(-1));
        _storage.Retained = new(RegistrationFingerprint.ForFinding(FindingRequestMapper.Admit(Request)), original);
        IWorkspaceCatalogQueryServiceMock catalog = IWorkspaceCatalogQueryService.Mock();

        // Act
        FindingResponse result = await new FindingService(_storage, catalog, new FixedClock(RegisteredAt)).RegisterAsync(Request, CancellationToken.None);

        // Assert
        await Assert.That(result.Id).IsEqualTo("retained-17");
        await Assert.That(original.CreatedAt.EqualsExact(result.RegisteredAt)).IsTrue();
        await Assert.That(_storage.Commits).IsEmpty();
        catalog.FindRepository(Arg.AnyArgs()).WasNeverCalled();
        await Assert.That(_storage.Disposals).IsEqualTo(1);
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_RetainedKeyWithOtherRequest_ReportsConflictWithoutCommit()
    {
        // Arrange
        var original = DomainFinding.CreateDirect(new("retained-17"), FindingRequestMapper.Admit(Request).Owner, FindingRequestMapper.Admit(Request).Revision, RegisteredAt);
        _storage.Retained = new(RegistrationFingerprint.ForFinding(FindingRequestMapper.Admit(Request)), original);

        // Act
        Func<Task> act = () =>
            Sut.RegisterAsync(Request with { Title = "Another title" }, CancellationToken.None).AsTask();

        // Assert
        ReviewConflictException error = (await Assert.That(act).ThrowsExactly<ReviewConflictException>())!;

        await Assert.That(error.Message).Contains("Operation key", StringComparison.Ordinal);
        await Assert.That(_storage.Commits).IsEmpty();
        await Assert.That(_storage.Disposals).IsEqualTo(1);
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_RetainedFindingDiffersFromItsFingerprint_ReportsInvalidStore()
    {
        // Arrange
        var other = DomainFinding.CreateDirect(new("retained-17"), new("another-owner"), FindingRequestMapper.Admit(Request).Revision, RegisteredAt);
        _storage.Retained = new(RegistrationFingerprint.ForFinding(FindingRequestMapper.Admit(Request)), other);

        // Act
        Func<Task> act = () =>
            Sut.RegisterAsync(Request, CancellationToken.None).AsTask();

        // Assert
        ReviewStorageException error = (await Assert.That(act).ThrowsExactly<ReviewStorageException>())!;

        await Assert.That(error.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(error.InnerException).IsTypeOf<InvalidDataException>();
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_InvalidCatalogData_ReportsUnavailableWithoutCommit(CancellationToken cancellationToken)
    {
        // Arrange
        var expected = new InvalidDataException("A retained provider identity is invalid.");
        IWorkspaceCatalogQueryServiceMock catalog = IWorkspaceCatalogQueryService.Mock();
        catalog.FindRepository(RepositoryId, cancellationToken).Throws(expected);
        var subject = new FindingService(_storage, catalog, new FixedClock(RegisteredAt));

        // Act
        Func<Task> register = () => subject.RegisterAsync(Request, cancellationToken).AsTask();

        // Assert
        ReviewStorageException failure = (await Assert.That(register).ThrowsExactly<ReviewStorageException>())!;
        await Assert.That(failure.Failure).IsEqualTo(ReviewStorageFailure.Unavailable);
        await Assert.That(failure.InnerException).IsSameReferenceAs(expected);
        await Assert.That(_storage.Commits).IsEmpty();
        await Assert.That(_storage.Disposals).IsEqualTo(1);
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_UnregisteredRepository_ReportsValidationWithoutCommit()
    {
        // Arrange
        IWorkspaceCatalogQueryServiceMock catalog = IWorkspaceCatalogQueryService.Mock();
        catalog.FindRepository(RepositoryId, CancellationToken.None).Returns((RepositoryRegistration?)null);
        var subject = new FindingService(_storage, catalog, new FixedClock(RegisteredAt));

        // Act
        Func<Task> act = () => subject.RegisterAsync(Request, CancellationToken.None).AsTask();

        // Assert
        ReviewValidationException error = (await Assert.That(act).ThrowsExactly<ReviewValidationException>())!;

        await Assert.That(error.Message).Contains("registered in an Epic workspace", StringComparison.Ordinal);
        await Assert.That(_storage.Commits).IsEmpty();
        await Assert.That(_storage.Disposals).IsEqualTo(1);
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    [Arguments("native-17", true)]
    [Arguments("another-repository", false)]
    public async Task RegisterAsync_PullRequest_IsAdmittedOnlyForTheHostedTargetOfTheRepository(string hostedIdentity, bool admitted)
    {
        // Arrange
        var hosted = new HostedRepository(Guid.NewGuid(), "acme/billing", new ProviderRepositoryDto("github", "acme", hostedIdentity));
        FindingService subject = RegisteredSubject(CancellationToken.None, hosted);
        var observation = new PullRequest(new PullRequestRepository("github", "acme", "native-17"), 42, null, null, null, null, "Change", "open", false,
            null, null, null, null, RegisteredAt);
        RegisterFindingRequest request = Request with { PullRequest = PullRequestPayloadMapper.FromDomain(observation) };

        // Act
        Func<Task> register = () => subject.RegisterAsync(request, CancellationToken.None).AsTask();

        // Assert
        if (admitted)
        {
            await register();
            await Assert.That(_storage.Commits.Single().PullRequest!.Identity).IsEqualTo(observation.Identity);
        }
        else
        {
            await Assert.That(register).Throws<ReviewValidationException>();
            await Assert.That(_storage.Commits).IsEmpty();
        }
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task RegisterAsync_InvalidOperationKey_ReportsValidationWithoutCallingStorage(string? key)
    {
        // Arrange

        // Act
        Func<Task> act = () =>
            Sut.RegisterAsync(Request with { OperationKey = key! }, CancellationToken.None).AsTask();

        // Assert
        ReviewValidationException error = (await Assert.That(act).ThrowsExactly<ReviewValidationException>())!;

        await Assert.That(error.InnerException).IsTypeOf<ReviewRuleException>();
        await Assert.That(_storage.Calls).IsEqualTo(0);
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task RegisterAsync_NonPositiveEvidenceSchemaVersion_ReportsValidationWithoutCallingStorage(int version)
    {
        // Arrange

        // Act
        Func<Task> act = () =>
            Sut.RegisterAsync(Request with { EvidenceSchemaVersion = version }, CancellationToken.None).AsTask();

        // Assert
        ReviewValidationException error = (await Assert.That(act).ThrowsExactly<ReviewValidationException>())!;

        await Assert.That(error.Message).IsEqualTo("The evidence schema version must be positive.");
        await Assert.That(((await Assert.That(error.InnerException).IsTypeOf<ReviewRuleException>())!).Member).IsEqualTo("schemaVersion");
        await Assert.That(_storage.Calls).IsEqualTo(0);
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_PullRequestWithoutTargetRepository_ReportsValidationWithoutCallingStorage()
    {
        // Arrange
        var pullRequest = new PullRequestPayload(null!, 42, null, null, null, null, "Change", "open", false, null, null, null, null, RegisteredAt);

        // Act
        Func<Task> act = () =>
            Sut.RegisterAsync(Request with { PullRequest = pullRequest }, CancellationToken.None).AsTask();

        // Assert
        ReviewValidationException error = (await Assert.That(act).ThrowsExactly<ReviewValidationException>())!;

        await Assert.That(error.Message).IsEqualTo("A pull request requires a target repository.");
        await Assert.That(_storage.Calls).IsEqualTo(0);
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_UnknownExecutionOutcome_ReportsValidationWithoutCallingStorage()
    {
        // Arrange
        var evidence = new EvidencePayload(ReproductionReport: new("Run the queue test.", [new ExecutionPayload("Passed")]));

        // Act
        Func<Task> act = () =>
            Sut.RegisterAsync(Request with { OptionalEvidence = evidence }, CancellationToken.None).AsTask();

        // Assert
        ReviewValidationException error = (await Assert.That(act).ThrowsExactly<ReviewValidationException>())!;

        await Assert.That(error.Message).IsEqualTo("Invalid execution outcome.");
        await Assert.That(_storage.Calls).IsEqualTo(0);
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    public async Task RegisterAsync_StorageFailure_PreservesExceptionIdentity()
    {
        // Arrange
        var expected = new IOException("store-17");
        _storage.BeginFailure = expected;

        // Act
        Func<Task> act = () => Sut.RegisterAsync(Request, CancellationToken.None).AsTask();

        // Assert
        IOException error = (await Assert.That(act).ThrowsExactly<IOException>())!;

        await Assert.That(error).IsSameReferenceAs(expected);
        await Assert.That(_storage.Calls).IsEqualTo(1);
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    public async Task GetAsync_UnknownIdentity_ForwardsIdentityAndReportsNotFound()
    {
        // Arrange
        using var caller = new CancellationTokenSource();
        _storage.Find = async (id, token) =>
        {
            await Assert.That(id).IsEqualTo("missing-47");
            await Assert.That(token).IsEqualTo(caller.Token);
            return null;
        };

        // Act
        Func<Task> act = () => Sut.GetAsync("missing-47", caller.Token).AsTask();

        // Assert
        ReviewNotFoundException failure = (await Assert.That(act).ThrowsExactly<ReviewNotFoundException>())!;
        await Assert.That(failure.Message).Contains("missing-47");
        await Assert.That(_storage.Calls).IsEqualTo(1);
    }

    [Test, Property("Requirement", "finding-registration-policy")]
    [Arguments(null)]
    [Arguments(" ")]
    public async Task GetAsync_BlankIdentity_ReportsValidationWithoutCallingStorage(string? id)
    {
        // Arrange

        // Act
        Func<Task> act = () => Sut.GetAsync(id!, CancellationToken.None).AsTask();

        // Assert
        await Assert.That(act).ThrowsExactly<ReviewValidationException>();

        await Assert.That(_storage.Calls).IsEqualTo(0);
    }
}
