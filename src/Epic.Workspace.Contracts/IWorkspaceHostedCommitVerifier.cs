namespace Epic.Workspace.Contracts;

/// <summary>
/// Supplies a provider observation for a commit reviewed in a registered checkout.
/// </summary>
public interface IWorkspaceHostedCommitVerifier
{
    /// <summary>
    /// Checks the checkout's origin against its retained hosted repository and verifies the exact commit there.
    /// </summary>
    /// <remarks>
    /// Use the authorized <paramref name="workspaceId"/> and its registered checkout's <paramref name="repositoryId"/>.
    /// The <paramref name="commit"/> must be a full hexadecimal Git object ID.
    /// An unsupported endpoint or other <see cref="WorkspaceProviderException"/> read failure yields
    /// <see cref="HostedCommitVerification.Unavailable"/>. The checkout path, origin and retained binding are
    /// sampled again after a provider observation to detect drift before returning it.
    /// </remarks>
    /// <returns>The verified source, an identity mismatch, or an unavailable source.</returns>
    /// <exception cref="ArgumentException">The commit is not a full Git object ID.</exception>
    /// <exception cref="OperationCanceledException">The supplied token was canceled.</exception>
    Task<HostedCommitVerification> VerifyAsync(Guid workspaceId, Guid repositoryId, string commit, CancellationToken cancellationToken);
}

/// <summary>
/// Tells a caller whether it can attribute a commit to the checkout's hosted repository.
/// </summary>
public enum HostedCommitStatus
{
    /// <summary>
    /// The checkout, hosted identity or exact commit could not be verified.
    /// </summary>
    Unavailable,

    /// <summary>
    /// The provider confirmed the origin under a different repository identity.
    /// </summary>
    IdentityMismatch,

    /// <summary>
    /// The provider confirmed the exact commit under the retained repository identity.
    /// </summary>
    Verified
}

/// <summary>
/// Holds the provider observation a caller can retain with the reviewed commit.
/// </summary>
/// <param name="Repository">The identity observed through the verified origin.</param>
/// <param name="ServiceUrl">The endpoint that scopes the native repository ID.</param>
/// <param name="Commit">The full commit SHA confirmed by the provider, in lowercase.</param>
/// <param name="CommitUrl">The validated browser URL for the commit, or null when unavailable.</param>
public sealed record VerifiedHostedCommit(ProviderRepositoryDto Repository, Uri ServiceUrl, string Commit, Uri? CommitUrl);

/// <summary>
/// Carries a source only when verification succeeded.
/// </summary>
public sealed class HostedCommitVerification
{
    private HostedCommitVerification(HostedCommitStatus status, VerifiedHostedCommit? source)
    {
        Status = status;
        Source = source;
    }

    /// <summary>
    /// Supplies a result for a checkout whose hosted source is unavailable.
    /// </summary>
    public static HostedCommitVerification Unavailable { get; } = new(HostedCommitStatus.Unavailable, null);

    /// <summary>
    /// Supplies a result for an origin with a different provider identity.
    /// </summary>
    public static HostedCommitVerification IdentityMismatch { get; } = new(HostedCommitStatus.IdentityMismatch, null);

    /// <summary>
    /// Indicates whether the caller can retain a hosted source.
    /// </summary>
    public HostedCommitStatus Status { get; }

    /// <summary>
    /// Supplies the provider observation when verified.
    /// </summary>
    public VerifiedHostedCommit? Source { get; }

    /// <summary>
    /// Creates a successful result that retains the provider observation.
    /// </summary>
    /// <exception cref="ArgumentNullException">The provider observation is absent.</exception>
    public static HostedCommitVerification Verified(VerifiedHostedCommit source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new(HostedCommitStatus.Verified, source);
    }
}
