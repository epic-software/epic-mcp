using System.Net;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.Tests;

/// <summary>
/// Puts one connector on its in-memory provider, which serves one open pull request and one general comment,
/// so that <see cref="PullRequestConnectorContract"/> can ask every connector the same questions.
/// </summary>
internal abstract class ConnectorHarness : IDisposable
{
    /// <summary>
    /// The text the in-memory provider puts into every refusal. It must never show up in a failure message.
    /// </summary>
    internal const string ProviderText = "provider-detail-that-must-stay-inside";

    internal abstract IPullRequestQueryService Queries { get; }

    internal abstract IPullRequestCommentService Comments { get; }

    /// <summary>
    /// Gets the origin of the repository the provider serves.
    /// </summary>
    internal abstract string Origin { get; }

    /// <summary>
    /// Gets a well-formed origin that belongs to another provider.
    /// </summary>
    internal abstract string ForeignOrigin { get; }

    /// <summary>
    /// Gets the identity of the pull request the provider serves.
    /// </summary>
    internal abstract PullRequestLocatorDto Identity { get; }

    /// <summary>
    /// Gets a well-formed identity whose repository belongs to another organization than the origin.
    /// </summary>
    internal abstract PullRequestLocatorDto IdentityOfAnotherOrganization { get; }

    /// <summary>
    /// Gets a valid reference to the general comment the provider serves.
    /// </summary>
    internal abstract CommentReferenceDto Comment { get; }

    internal abstract int CredentialReads { get; }

    /// <summary>
    /// Gets how often the connector reached the provider: a request, or an opened connection.
    /// </summary>
    internal abstract int ProviderCalls { get; }

    /// <summary>
    /// Gets how many writes reached the provider.
    /// </summary>
    internal abstract int Writes { get; }

    /// <summary>
    /// Names the token that every call to the provider must carry.
    /// </summary>
    internal abstract void Expect(CancellationToken cancellationToken);

    internal abstract void RemoveCredentials();

    /// <summary>
    /// Makes the provider answer the read of the pull request with a pull request of another repository.
    /// </summary>
    internal abstract void AnswerWithAnotherRepository();

    /// <summary>
    /// Makes the provider refuse the read of the pull request with a status and <see cref="ProviderText"/>.
    /// </summary>
    internal abstract void RefuseReads(HttpStatusCode status);

    /// <summary>
    /// Makes the provider refuse a new comment with a status and <see cref="ProviderText"/>, after it arrived.
    /// </summary>
    internal abstract void RefuseWrites(HttpStatusCode status);

    /// <summary>
    /// Makes the answer to a new comment get lost after the comment arrived.
    /// </summary>
    internal abstract void LoseAnswersToWrites();

    /// <summary>
    /// Makes the provider accept a new comment and answer with a receipt that has no usable id.
    /// </summary>
    internal abstract void AnswerWritesWithAnUnusableReceipt();

    /// <summary>
    /// Cancels the given source at the moment the provider is asked for the pull request.
    /// </summary>
    internal abstract void CancelDuringRead(CancellationTokenSource cancellation);

    /// <summary>
    /// Cancels the given source at the moment a new, changed or deleted comment arrives at the provider.
    /// </summary>
    internal abstract void CancelDuringWrite(CancellationTokenSource cancellation);

    public abstract void Dispose();
}
