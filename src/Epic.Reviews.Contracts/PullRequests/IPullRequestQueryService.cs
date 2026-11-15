namespace Epic.Reviews.Contracts.PullRequests;

/// <summary>
/// Keeps provider access outside independently composed module use cases.
/// </summary>
/// <remarks>
/// Every operation fails in the same ways, whichever provider answers. Input is checked before credentials are
/// read: an origin of another provider and an unusable reference are <see cref="PullRequestFailureKind.Validation"/>,
/// an identity of another organization is <see cref="PullRequestFailureKind.IdentityMismatch"/>. A failure never
/// carries the provider's own text in its message.
/// </remarks>
public interface IPullRequestQueryService
{
    /// <summary>
    /// Browses active pull requests at the registered origin without a local write.
    /// </summary>
    /// <exception cref="PullRequestAccessException">
    /// The origin belongs to another provider, credentials are missing or refused, or the provider refuses,
    /// cannot be reached or answers with incomplete or malformed data. <see cref="PullRequestAccessException.Kind"/>
    /// tells which.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancelled. The exception carries the caller's token.</exception>
    Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(string origin, CancellationToken cancellationToken);

    /// <summary>
    /// Observes the exact provider repository and request selected from the checkout's catalog.
    /// </summary>
    /// <exception cref="PullRequestAccessException">
    /// The origin or the identity cannot be used, the provider answers with another pull request or repository
    /// (<see cref="PullRequestFailureKind.IdentityMismatch"/>), credentials are missing or refused, or the
    /// provider refuses, cannot be reached or answers with malformed data.
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancelled. The exception carries the caller's token.</exception>
    Task<PullRequestPreviewDto> GetAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken);

    /// <summary>
    /// Reads evidence only for the selected provider identity at the current checkout origin.
    /// </summary>
    /// <exception cref="PullRequestAccessException">
    /// As for <see cref="GetAsync"/>, and also when the pull request changes while its evidence is read
    /// (<see cref="PullRequestFailureKind.StaleRevision"/>) or the evidence is shorter than the provider announced
    /// (<see cref="PullRequestFailureKind.IncompleteDetail"/>).
    /// </exception>
    /// <exception cref="OperationCanceledException">The caller cancelled. The exception carries the caller's token.</exception>
    Task<PullRequestDetailsDto> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken);
}
