using Epic.Labs.Findings;
using Xunit;

namespace Epic.UnitTests;

[Trait("Boundary", "Unit")]
public sealed class FindingTests
{
    private static readonly DateTimeOffset RegisteredAt = new(2026, 10, 20, 9, 32, 14, TimeSpan.Zero);

    [Fact, Trait("Requirement", "finding-validation")]
    public void Constructor_ValidCallerFields_PreservesIdentityAndTrimsContent()
    {
        var result = new Finding("finding-17", "operation-29", "  Title 31  ", "  Description 43  ", RegisteredAt);

        Assert.Equal("finding-17", result.Id);
        Assert.Equal("operation-29", result.OperationKey);
        Assert.Equal("Title 31", result.Title);
        Assert.Equal("Description 43", result.Description);
        Assert.Equal(RegisteredAt, result.RegisteredAt);
    }

    [Theory, Trait("Requirement", "finding-validation")]
    [InlineData("id")] [InlineData("operationKey")] [InlineData("title")] [InlineData("description")]
    public void Constructor_WhitespaceRequiredField_ThrowsNamedArgument(string field)
    {
        var values = new Dictionary<string, string>
        {
            ["id"] = "finding-17", ["operationKey"] = "operation-29",
            ["title"] = "Title 31", ["description"] = "Description 43"
        };
        values[field] = " ";

        var error = Assert.Throws<ArgumentException>(() => new Finding(
            values["id"], values["operationKey"], values["title"], values["description"], RegisteredAt));

        Assert.Equal(field, error.ParamName);
    }

    [Theory, Trait("Requirement", "finding-validation")]
    [InlineData(200, 500, 100000)]
    public void Constructor_MaximumLengths_AcceptsFields(int keyLength, int titleLength, int descriptionLength)
    {
        var result = new Finding("finding-17", new('k', keyLength), new('t', titleLength), new('d', descriptionLength), RegisteredAt);

        Assert.Equal(keyLength, result.OperationKey.Length);
        Assert.Equal(titleLength, result.Title.Length);
        Assert.Equal(descriptionLength, result.Description.Length);
    }

    [Theory, Trait("Requirement", "finding-validation")]
    [InlineData(201, 13, 19)] [InlineData(11, 501, 19)] [InlineData(11, 13, 100001)]
    public void Constructor_OneFieldExceedsLimit_RejectsFinding(int keyLength, int titleLength, int descriptionLength)
    {
        var error = Assert.Throws<ArgumentException>(() => new Finding("finding-17",
            new('k', keyLength), new('t', titleLength), new('d', descriptionLength), RegisteredAt));

        Assert.Contains("input limits", error.Message, StringComparison.Ordinal);
    }

    [Fact, Trait("Requirement", "finding-forwarding")]
    public async Task RegisterAsync_ValidRequest_ForwardsOriginalRequestAndLinkedToken()
    {
        using var caller = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(caller.Token);
        var request = new RegisterFinding("operation-29", "Title 31", "Description 43");
        var expected = new Finding("finding-17", request.OperationKey, request.Title, request.Description, RegisteredAt);
        RegisterFinding? actualRequest = null;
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

        var result = await subject.RegisterAsync(request, linked.Token);

        Assert.Same(request, actualRequest);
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

        var pending = subject.RegisterAsync(new("operation-29", "Title 31", "Description 43"), CancellationToken.None);

        Assert.False(pending.IsCompleted);
        completion.SetResult(expected);
        Assert.Same(expected, await pending);
    }

    [Theory, Trait("Requirement", "finding-forwarding")]
    [InlineData(null, typeof(ArgumentNullException))] [InlineData("", typeof(ArgumentException))] [InlineData(" ", typeof(ArgumentException))]
    public async Task RegisterAsync_InvalidOperationKey_DoesNotCallRepository(string? key, Type expectedType)
    {
        var repository = new RepositoryDouble();
        var subject = new FindingService(repository);

        var error = await Record.ExceptionAsync(() => subject.RegisterAsync(new(key!, "Title 31", "Description 43"), CancellationToken.None).AsTask());
        Assert.Equal(expectedType, error!.GetType());

        Assert.Equal(0, repository.Calls);
    }

    [Fact, Trait("Requirement", "finding-forwarding")]
    public async Task RegisterAsync_RepositoryFailure_PreservesExceptionIdentity()
    {
        var expected = new IOException("store-17");
        var repository = new RepositoryDouble { Register = (_, _) => ValueTask.FromException<Finding>(expected) };
        var subject = new FindingService(repository);

        var error = await Assert.ThrowsAsync<IOException>(() => subject.RegisterAsync(new("operation-29", "Title 31", "Description 43"), CancellationToken.None).AsTask());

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

        var result = await subject.GetAsync("missing-47", caller.Token);

        Assert.Null(result);
        Assert.Equal(1, repository.Calls);
    }
}
