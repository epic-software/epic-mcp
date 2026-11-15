using Epic.Reviews;
using Xunit;

namespace Epic.UnitTests;

[Trait("Boundary", "Unit")]
public sealed class FindingTests
{
    private static readonly Guid RepositoryId = new("10000000-0000-0000-0000-000000000001");
    private static readonly DateTimeOffset RegisteredAt = new(2026, 10, 20, 9, 32, 14, TimeSpan.Zero);

    [Fact, Trait("Requirement", "finding-forwarding")]
    public async Task RegisterAsync_ValidRequest_ForwardsAdmittedFactsAndLinkedToken()
    {
        using var caller = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(caller.Token);
        var request = new RegisterFinding("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "", RepositoryId);
        var expected = new Finding("finding-17", request.OperationKey, request.Title, request.ShortDescription, RegisteredAt);
        FindingRegistration? actualRequest = null;
        CancellationToken actualToken = default;
        var repository = new RepositoryDouble
        {
            Register = (received, token) =>
            {
                actualRequest = received;
                actualToken = token;
                return ValueTask.FromResult(expected);
            }
        };
        var subject = new FindingService(repository);

        Finding result = await subject.RegisterAsync(request, linked.Token);

        Assert.NotNull(actualRequest);
        Assert.Equal(request.OperationKey, actualRequest.OperationKey.Value);
        Assert.Equal(request.OwnerReference, actualRequest.Owner.Value);
        Assert.Equal(request.RepositoryKey, actualRequest.Revision.Reference.Scope.RepositoryKey.Value);
        Assert.Equal(RepositoryId, actualRequest.RepositoryId);
        Assert.Equal(request.RevisionId, actualRequest.Revision.Reference.RevisionId.Value);
        Assert.Equal(request.ShortDescription, actualRequest.Revision.Content.ShortDescription);
        Assert.Equal(linked.Token, actualToken);
        Assert.Same(expected, result);
        Assert.Equal(1, repository.Calls);
    }

    [Fact, Trait("Requirement", "finding-forwarding")]
    public async Task RegisterAsync_PendingRepository_DoesNotCompleteBeforeCommitResult()
    {
        var completion = new TaskCompletionSource<Finding>(TaskCreationOptions.RunContinuationsAsynchronously);
        var expected = new Finding("finding-17", "operation-29", "Title 31", "Description 43", RegisteredAt);
        var repository = new RepositoryDouble { Register = (_, _) => new(completion.Task) };
        var subject = new FindingService(repository);

        ValueTask<Finding> pending = subject.RegisterAsync(new("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "", RepositoryId), CancellationToken.None);

        Assert.False(pending.IsCompleted);
        completion.SetResult(expected);
        Assert.Same(expected, await pending);
    }

    [Theory, Trait("Requirement", "finding-forwarding")]
    [InlineData(null, typeof(ArgumentNullException))]
    [InlineData("", typeof(ArgumentException))]
    [InlineData(" ", typeof(ArgumentException))]
    public async Task RegisterAsync_InvalidOperationKey_DoesNotCallRepository(string? key, Type expectedType)
    {
        var repository = new RepositoryDouble();
        var subject = new FindingService(repository);

        Exception? error = await Record.ExceptionAsync(() => subject.RegisterAsync(new(key!, "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "", RepositoryId), CancellationToken.None).AsTask());
        Assert.Equal(expectedType, error!.GetType());

        Assert.Equal(0, repository.Calls);
    }

    [Fact, Trait("Requirement", "finding-forwarding")]
    public async Task RegisterAsync_RepositoryFailure_PreservesExceptionIdentity()
    {
        var expected = new IOException("store-17");
        var repository = new RepositoryDouble { Register = (_, _) => ValueTask.FromException<Finding>(expected) };
        var subject = new FindingService(repository);

        IOException error = await Assert.ThrowsAsync<IOException>(() => subject.RegisterAsync(new("operation-29", "Title 31", "Description 43", "owner-17", "repo-19", "revision-23", 1, "High", "", RepositoryId), CancellationToken.None).AsTask());

        Assert.Same(expected, error);
        Assert.Equal(1, repository.Calls);
    }

    [Fact, Trait("Requirement", "finding-forwarding")]
    public async Task GetAsync_UnknownIdentity_ForwardsIdentityAndReturnsNull()
    {
        using var caller = new CancellationTokenSource();
        var repository = new RepositoryDouble
        {
            Get = (id, token) =>
            {
                Assert.Equal("missing-47", id);
                Assert.Equal(caller.Token, token);
                return ValueTask.FromResult<Finding?>(null);
            }
        };
        var subject = new FindingService(repository);

        Finding? result = await subject.GetAsync("missing-47", caller.Token);

        Assert.Null(result);
        Assert.Equal(1, repository.Calls);
    }
}
