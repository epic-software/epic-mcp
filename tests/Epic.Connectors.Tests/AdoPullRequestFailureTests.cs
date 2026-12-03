using System.Net;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Tests;

/// <summary>
/// Pins how every Azure DevOps operation reports a failure: translated, unchanged or cancelled.
/// </summary>
[Property("Requirement", "ado-pull-request-adapters")]
public sealed class AdoPullRequestFailureTests : IDisposable
{
    private readonly AdoTestApi _api = new();
    private IPullRequestQueryService Sut => _api.CreateQueries();
    public void Dispose() => _api.Dispose();

    [Test]
    [Arguments(HttpStatusCode.Unauthorized, PullRequestFailureKind.Authentication)]
    [Arguments(HttpStatusCode.Forbidden, PullRequestFailureKind.Permission)]
    [Arguments(HttpStatusCode.ServiceUnavailable, PullRequestFailureKind.Unavailable)]
    public async Task GetAsync_ProviderRefusesRequest_ReportsTheRecoveryKind(HttpStatusCode status, PullRequestFailureKind expected, CancellationToken cancellationToken)
    {
        // Arrange
        _api.Signal = cancellationToken;
        _api.Git.FailureAt = "Read";
        _api.Git.Failure = new HttpRequestException("private provider response", null, status);

        // Act
        Func<Task> read = () => Sut.GetAsync(AdoTestApi.Origin, AdoTestApi.Identity, cancellationToken);

        // Assert
        PullRequestAccessException? failure = await Assert.That(read).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(failure!.Kind).IsEqualTo(expected);
        await Assert.That(failure.ToString()).DoesNotContain("private provider response");
        await Assert.That(_api.Connections.Single().IsDisposed).IsTrue();
    }
}

[Property("Requirement", "ado-pull-request-adapters")]
public sealed class AdoCommentFailureTests : IDisposable
{
    private readonly AdoTestApi _api = new();
    private IPullRequestCommentService Sut => _api.CreateComments();
    public void Dispose() => _api.Dispose();

    [Test]
    [Arguments("Read", PullRequestFailureKind.Unavailable, false)]
    [Arguments("Post", PullRequestFailureKind.Unavailable, true)]
    [Arguments("Post", PullRequestFailureKind.InvalidResponse, true)]
    public async Task PostAsync_ProviderAnswerCannotBeRead_ReportsWhetherTheWriteWasDispatched(
        string stage, PullRequestFailureKind expected, bool dispatched, CancellationToken cancellationToken)
    {
        // Arrange
        _api.Signal = cancellationToken;
        _api.Git.FailureAt = stage;
        _api.Git.Failure = expected == PullRequestFailureKind.InvalidResponse
            ? new Newtonsoft.Json.JsonReaderException("Truncated response")
            : new HttpRequestException("Lost connection");

        // Act
        Func<Task> post = () => Sut.PostAsync(AdoTestApi.Origin, AdoTestApi.Identity, "Review", null, cancellationToken);

        // Assert
        PullRequestAccessException? failure = await Assert.That(post).ThrowsExactly<PullRequestAccessException>();
        await Assert.That(failure!.Kind).IsEqualTo(expected);
        await Assert.That(failure.WriteMayHaveCompleted).IsEqualTo(dispatched);
        await Assert.That(_api.Git.CreatedThreads.Count).IsEqualTo(dispatched ? 1 : 0);
    }
}
