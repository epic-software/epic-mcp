using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Modules.Reviews;

/// <summary>
/// Applies the same credential-free provider selection to Reviews reads and comment writes.
/// </summary>
public sealed class RoutingPullRequestServices(IEnumerable<PullRequestProviderRegistration> providers)
    : IPullRequestQueryService, IPullRequestHeadReader, IPullRequestCommentService
{
    /// <inheritdoc />
    public Task<IReadOnlyList<PullRequestPreviewDto>> ListActiveAsync(string origin, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).Queries.ListActiveAsync(origin, cancellationToken);
    /// <inheritdoc />
    public Task<PullRequestPreviewDto> GetAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).Queries.GetAsync(origin, identity, cancellationToken);
    /// <inheritdoc />
    public Task<PullRequestDetailsDto> GetDetailsAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).Queries.GetDetailsAsync(origin, identity, cancellationToken);
    /// <inheritdoc />
    public bool SupportsOrigin(string origin) => Matching(origin) is [{ CanReadHead: true }];

    /// <summary>
    /// Reads the checkout head through the selected provider when it supports opening worktrees.
    /// </summary>
    public Task<WorkspaceReviewHead> ReadHeadAsync(string origin, PullRequestLocatorDto identity, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).Heads is { } heads
            ? heads.ReadHeadAsync(origin, identity, cancellationToken)
            : throw new PullRequestAccessException("This pull request provider cannot open worktrees.", PullRequestFailureKind.UnsupportedOperation);

    /// <summary>
    /// Checks whether a write acknowledgement identifies the requested pull request using the rules of the provider selected for the origin.
    /// </summary>
    /// <exception cref="PullRequestAccessException">No provider, or more than one provider, handles the origin.</exception>
    public bool MatchesReceipt(string origin, PullRequestLocatorDto expected, PullRequestLocatorDto actual) =>
        Select(origin, CancellationToken.None).Comments.MatchesReceipt(origin, expected, actual);
    /// <inheritdoc />
    public Task<CommentReferenceDto> PostAsync(string origin, PullRequestLocatorDto identity, string content, CommentAnchorDto? anchor, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).Comments.PostAsync(origin, identity, content, anchor, cancellationToken);
    /// <inheritdoc />
    public Task<CommentReferenceDto> ReplyAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).Comments.ReplyAsync(origin, target, content, cancellationToken);
    /// <inheritdoc />
    public Task EditAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).Comments.EditAsync(origin, target, content, cancellationToken);
    /// <inheritdoc />
    public Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken) =>
        Select(origin, cancellationToken).Comments.DeleteAsync(origin, target, cancellationToken);

    private PullRequestProviderRegistration[] Matching(string origin) =>
        providers.Where(provider => provider.HandlesOrigin(origin)).Take(2).ToArray();

    private PullRequestProviderRegistration Select(string origin, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        PullRequestProviderRegistration[] matches = Matching(origin);
        return matches.Length switch
        {
            1 => matches[0],
            0 => throw new PullRequestAccessException("No pull request provider supports this checkout's Git origin.", PullRequestFailureKind.Validation),
            _ => throw new PullRequestAccessException("More than one pull request provider supports this checkout's Git origin.", PullRequestFailureKind.Validation)
        };
    }
}
