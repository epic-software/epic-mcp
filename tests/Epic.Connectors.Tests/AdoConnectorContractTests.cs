using System.Net;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Tests;

/// <summary>
/// Holds the Azure DevOps connector to the promises every pull request connector keeps.
/// </summary>
[Property("Requirement", "ado-pull-request-adapters")]
[InheritsTests]
public sealed class AdoConnectorContractTests : PullRequestConnectorContract
{
    internal override ConnectorHarness Sut => new AdoConnectorHarness();
}

/// <summary>
/// Serves pull request 42 and comment 7 of thread 10 from the in-memory Azure DevOps SDK clients.
/// </summary>
internal sealed class AdoConnectorHarness : ConnectorHarness
{
    private readonly AdoTestApi _api = new();

    internal AdoConnectorHarness()
    {
        Queries = _api.CreateQueries();
        Comments = _api.CreateComments();
    }

    internal override IPullRequestQueryService Queries { get; }

    internal override IPullRequestCommentService Comments { get; }

    internal override string Origin => AdoTestApi.Origin;

    internal override string ForeignOrigin => "https://github.com/team/repo";

    internal override PullRequestLocatorDto Identity => AdoTestApi.Identity;

    internal override PullRequestLocatorDto IdentityOfAnotherOrganization =>
        Identity with { Repository = Identity.Repository with { Organization = "https://dev.azure.com/other" } };

    internal override CommentReferenceDto Comment => new(AdoTestApi.Identity, CommentKind.General, "7", "10");

    internal override int CredentialReads => _api.TokenReads;

    internal override int ProviderCalls => _api.Connections.Count;

    internal override int Writes => _api.Git.CreatedThreads.Count + _api.Git.CreatedComments.Count
        + _api.Git.UpdatedComments.Count + _api.Git.DeletedComments.Count;

    internal override void Expect(CancellationToken cancellationToken) => _api.Signal = cancellationToken;

    internal override void RemoveCredentials() => _api.Token = null;

    internal override void AnswerWithAnotherRepository() => _api.Git.ReturnedRepositoryId = Guid.NewGuid();

    internal override void RefuseReads(HttpStatusCode status) => FailAt("Read", new HttpRequestException(ProviderText, null, status));

    internal override void RefuseWrites(HttpStatusCode status) => FailAt("Post", new HttpRequestException(ProviderText, null, status));

    internal override void LoseAnswersToWrites() => FailAt("Post", new HttpRequestException(ProviderText));

    internal override void AnswerWritesWithAnUnusableReceipt() => _api.Git.ThreadResponse = thread =>
    {
        thread.Id = 0;
        return thread;
    };

    internal override void CancelDuringRead(CancellationTokenSource cancellation) => _api.Git.OnCall = operation =>
    {
        if (operation == "Read")
        {
            cancellation.Cancel();
        }
    };

    internal override void CancelDuringWrite(CancellationTokenSource cancellation) => _api.Git.OnCall = operation =>
    {
        if (operation is "Post" or "Reply" or "Edit" or "Delete")
        {
            cancellation.Cancel();
        }
    };

    public override void Dispose() => _api.Dispose();

    private void FailAt(string operation, Exception failure)
    {
        _api.Git.FailureAt = operation;
        _api.Git.Failure = failure;
    }
}
