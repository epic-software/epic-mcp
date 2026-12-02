using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews.Contracts.Issues;

/// <summary>
/// Lets Reviews open an issue in a repository without depending on a provider's API.
/// </summary>
/// <remarks>
/// An issue leaves Epic: the provider notifies people about it, and everyone who can read the repository can
/// read the issue. The caller therefore names the repository by its stable identity and states the visibility
/// that was shown to the person who decided. An implementation checks both against the provider right before
/// the write.
/// A write is dispatched at most once. When its outcome is unknown, because the answer was lost, the provider
/// failed while handling it or its answer cannot be used, the failure sets
/// <see cref="PullRequestAccessException.WriteMayHaveCompleted"/>. A refusal of the write leaves it unset,
/// whatever its kind. Input is checked before credentials are read, and a failure never carries the provider's
/// own text in its message. Implementations are safe for concurrent calls.
/// </remarks>
public interface IRepositoryIssueService
{
    /// <summary>Verifies a new checkout's repository and audience without publishing anything.</summary>
    Task<IssueTargetDto> ResolveTargetAsync(string origin, CancellationToken cancellationToken) =>
        throw new PullRequestAccessException("Opening issues is not available for the provider of this checkout.",
            PullRequestFailureKind.UnsupportedOperation);

    /// <summary>
    /// Reads where an issue would be opened and who could read it there. Nothing is written.
    /// </summary>
    /// <param name="origin">The Git origin of the checkout the repository is registered with.</param>
    /// <param name="repository">The stable identity of the repository the issue is meant for.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The repository as the provider describes it at this moment.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="repository"/> is <see langword="null"/>.</exception>
    /// <exception cref="PullRequestAccessException">
    /// The origin or the identity cannot be used (<see cref="PullRequestFailureKind.Validation"/>), the origin
    /// now names another repository than <paramref name="repository"/>
    /// (<see cref="PullRequestFailureKind.IdentityMismatch"/>), the provider leaves the readers of the
    /// repository unclear (<see cref="PullRequestFailureKind.InvalidResponse"/>), credentials are missing or
    /// refused, or the provider refuses or cannot be reached.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancelled. The exception carries the caller's token.</exception>
    Task<IssueTargetDto> GetTargetAsync(string origin, ProviderRepositoryDto repository, CancellationToken cancellationToken);

    /// <summary>
    /// Opens one issue with exactly the given title and text.
    /// </summary>
    /// <param name="origin">The Git origin of the checkout the repository is registered with.</param>
    /// <param name="repository">The stable identity of the repository the issue is meant for.</param>
    /// <param name="confirmedVisibility">
    /// The visibility of the repository as <see cref="GetTargetAsync"/> reported it and as the author of the
    /// issue accepted it.
    /// </param>
    /// <param name="draft">The title and the text, sent as they are.</param>
    /// <param name="cancellationToken">Cancels before dispatch. A dispatched issue is never recalled.</param>
    /// <returns>The issue the provider created, in the repository the caller named.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="repository"/> or <paramref name="draft"/> is <see langword="null"/>.
    /// </exception>
    /// <exception cref="PullRequestAccessException">
    /// Any failure of <see cref="GetTargetAsync"/>, a title or text the provider cannot hold
    /// (<see cref="PullRequestFailureKind.Validation"/>), a repository whose visibility is not
    /// <paramref name="confirmedVisibility"/> (<see cref="PullRequestFailureKind.StaleRevision"/>), or a
    /// repository that takes no issues (<see cref="PullRequestFailureKind.UnsupportedOperation"/>). Nothing was
    /// written in these cases.
    /// </exception>
    /// <exception cref="OperationCanceledException">
    /// The caller cancelled before dispatch. The exception carries the caller's token. Cancellation after dispatch
    /// reports a <see cref="PullRequestAccessException"/> whose <see cref="PullRequestAccessException.WriteMayHaveCompleted"/> is set.
    /// </exception>
    Task<IssueReferenceDto> CreateAsync(string origin, ProviderRepositoryDto repository, RepositoryVisibility confirmedVisibility,
        IssueDraftDto draft, CancellationToken cancellationToken);
}
