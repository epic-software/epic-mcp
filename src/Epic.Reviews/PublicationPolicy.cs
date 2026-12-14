using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Interprets verified provider identities locally, including owner changes after the original dispatch.
/// </summary>
public interface IPublicationIdentity
{
    /// <summary>
    /// Recovers the original repository scope from the verified link of an unresolved issue.
    /// </summary>
    ProviderRepositoryDto? Original(Uri? repositoryUrl, ProviderRepositoryDto current);

    /// <summary>
    /// Determines whether the provider preserves this repository identity across transfers.
    /// </summary>
    bool SameRepository(ProviderRepositoryDto original, ProviderRepositoryDto current);
}

/// <summary>
/// GitHub retains the native repository ID across owner transfers. An old name alone cannot identify a repository.
/// </summary>
public sealed class GitHubPublicationIdentity : IPublicationIdentity
{
    /// <inheritdoc />
    public ProviderRepositoryDto? Original(Uri? repositoryUrl, ProviderRepositoryDto current)
    {
        ArgumentNullException.ThrowIfNull(current);
        return current.Provider == "github"
            && repositoryUrl is { IsAbsoluteUri: true, Scheme: "https", Host: "github.com", IsDefaultPort: true, UserInfo.Length: 0 }
            && repositoryUrl.AbsolutePath.Trim('/').Split('/') is [var owner, _]
            ? current with { Organization = "https://github.com/" + owner.ToLowerInvariant() }
            : null;
    }

    /// <inheritdoc />
    public bool SameRepository(ProviderRepositoryDto original, ProviderRepositoryDto current)
    {
        ArgumentNullException.ThrowIfNull(original);
        ArgumentNullException.ThrowIfNull(current);
        return current.Provider == "github" && original.Provider == current.Provider
            && original.NativeRepositoryId == current.NativeRepositoryId;
    }
}

/// <summary>
/// Applies the same replay decision to preliminary reads and to claims under the writer lock.
/// Only definitive rejection permits dispatching the same request again.
/// </summary>
public sealed class PublicationPolicy(IPublicationIdentity identity)
{
    /// <summary>
    /// Replays an issue only for its original intent and repository, even when the owner changed.
    /// </summary>
    public FindingIssueReceipt? ReplayIssue(OpenFindingIssue command, ProviderRepositoryDto current,
        FindingIssueReceipt receipt, ReadOnlySpan<byte> fingerprint)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (!fingerprint.SequenceEqual(RegistrationFingerprint.ForIssue(command, current)))
        {
            ProviderRepositoryDto? original = receipt.Issue?.Repository ?? identity.Original(receipt.RepositoryUrl, current);
            if (original is null || !identity.SameRepository(original, current)
                || !fingerprint.SequenceEqual(RegistrationFingerprint.ForIssue(command, original)))
            {
                throw new ReviewConflictException("The issue operation key already belongs to a different issue.");
            }
        }

        return receipt.Status == FindingIssueStatus.Rejected ? null : receipt;
    }

    /// <summary>
    /// Replays a comment only for the same repository, pull request, placement and text.
    /// </summary>
    public FindingCommentReceipt? ReplayComment(PostFindingComment command, PullRequestLocatorDto target,
        FindingCommentReceipt receipt, ReadOnlySpan<byte> fingerprint, PullRequestLocatorDto? claimed, PullRequestLocatorDto? observed)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        ArgumentNullException.ThrowIfNull(target);
        if (!fingerprint.SequenceEqual(RegistrationFingerprint.ForComment(command, target)))
        {
            PullRequestLocatorDto? original = receipt.Comment?.PullRequest ?? claimed ?? observed;
            if (original is null || !identity.SameRepository(original.Repository, target.Repository)
                || original.Reference != target.Reference || !fingerprint.SequenceEqual(RegistrationFingerprint.ForComment(command, original)))
            {
                throw new ReviewConflictException("The comment operation key already belongs to different content or placement.");
            }
        }

        return receipt.Status == FindingCommentStatus.Rejected ? null : receipt;
    }

    /// <summary>
    /// One finding can have only one opened issue or unresolved attempt across all operation keys.
    /// </summary>
    public static void RequireUnclaimedIssue(bool hasActiveClaim)
    {
        if (hasActiveClaim)
        {
            throw new ReviewConflictException("This Finding already has an issue or an unresolved publication attempt. Check the Finding and repository.");
        }
    }

    /// <summary>
    /// Late completions cannot overwrite an acknowledged issue.
    /// </summary>
    public static bool IsFinal(FindingIssueStatus status) => status == FindingIssueStatus.Opened;

    /// <summary>
    /// Late completions cannot overwrite an acknowledged comment.
    /// </summary>
    public static bool IsFinal(FindingCommentStatus status) => status == FindingCommentStatus.Posted;
}
