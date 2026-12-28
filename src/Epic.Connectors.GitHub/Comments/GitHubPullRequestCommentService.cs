using System.Globalization;
using Epic.Connectors.GitHub.Comments.Dtos;
using Epic.Connectors.GitHub.PullRequests;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.Rest;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using static Epic.Connectors.GitHub.PullRequests.GitHubVocabulary;

namespace Epic.Connectors.GitHub.Comments;

/// <summary>
/// Implements Reviews comment intent using GitHub's distinct native comment APIs.
/// </summary>
internal sealed class GitHubPullRequestCommentService : IPullRequestCommentService
{
    private readonly GitHubRestClient _rest;
    private readonly PullRequestLookup _lookup;

    /// <summary>
    /// Shares the REST client and the pull request lookup with the connector's other operations.
    /// </summary>
    internal GitHubPullRequestCommentService(GitHubRestClient rest, PullRequestLookup lookup)
    {
        ArgumentNullException.ThrowIfNull(rest);
        ArgumentNullException.ThrowIfNull(lookup);

        _rest = rest;
        _lookup = lookup;
    }

    /// <inheritdoc />
    public Task<CommentReferenceDto> PostAsync(
        string origin,
        PullRequestLocatorDto identity,
        string content,
        CommentAnchorDto? anchor,
        CancellationToken cancellationToken) => _rest.RunAsync(async () =>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        cancellationToken.ThrowIfCancellationRequested();

        var address = GitHubRepositoryAddress.Require(origin);
        VerifiedPullRequest pullRequest = await _lookup.ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);

        return anchor is null
            ? await PostGeneralAsync(address, identity, pullRequest, content, cancellationToken).ConfigureAwait(false)
            : await PostFileAsync(address, identity, pullRequest, content, anchor, cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    /// <summary>
    /// Posts a native reply and returns its identity only after GitHub confirms the requested pull request and thread.
    /// </summary>
    /// <inheritdoc />
    public Task<CommentReferenceDto> ReplyAsync(
        string origin,
        CommentReferenceDto target,
        string content,
        CancellationToken cancellationToken) => _rest.RunAsync(async () =>
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(content);

        // A valid reference to a comment in a thread always names that thread.
        if (!CommentEndpoint.Resolve(target).HasThreads || target.ThreadId is not { } threadId)
        {
            throw new PullRequestAccessException(
                "GitHub general PR comments do not support native threaded replies.",
                PullRequestFailureKind.UnsupportedOperation);
        }

        ValidatedComment comment = await ValidateAsync(origin, target, cancellationToken).ConfigureAwait(false);
        CommentDto created = await _rest.WriteAsync(
            HttpMethod.Post,
            GitHubRoutes.ReviewCommentReplies(comment.Address, comment.PullRequest.Number, threadId),
            ProviderAccessKind.Comment,
            new CommentBody(content),
            GitHubRestJsonContext.Default.CommentBody,
            GitHubRestJsonContext.Default.CommentDto,
            cancellationToken).ConfigureAwait(false);

        string id = ReadReceiptId(created, CommentEndpoint.File, comment.Address, comment.PullRequest.Number, threadId);
        if (id == threadId || id == target.CommentId)
        {
            throw GitHubFailure.InvalidResponse(isWrite: true);
        }

        return target with { CommentId = id };
    }, cancellationToken);

    /// <summary>
    /// Replaces the comment text and accepts the acknowledgement only for the same comment, thread and pull request.
    /// </summary>
    /// <inheritdoc />
    public Task EditAsync(
        string origin,
        CommentReferenceDto target,
        string content,
        CancellationToken cancellationToken) => _rest.RunAsync(async () =>
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);

        ValidatedComment comment = await ValidateAsync(origin, target, cancellationToken).ConfigureAwait(false);
        CommentDto updated = await _rest.WriteAsync(
            HttpMethod.Patch,
            comment.Route,
            ProviderAccessKind.Comment,
            new CommentBody(content),
            GitHubRestJsonContext.Default.CommentBody,
            GitHubRestJsonContext.Default.CommentDto,
            cancellationToken).ConfigureAwait(false);
        var endpoint = CommentEndpoint.Resolve(target);
        string? replyTo = endpoint.HasThreads && target.CommentId != target.ThreadId ? target.ThreadId : null;
        if (ReadReceiptId(updated, endpoint, comment.Address, comment.PullRequest.Number, replyTo) != target.CommentId)
        {
            throw GitHubFailure.InvalidResponse(isWrite: true);
        }
    }, cancellationToken);

    /// <inheritdoc />
    public Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken) => _rest.RunAsync(async () =>
    {
        ValidatedComment comment = await ValidateAsync(origin, target, cancellationToken).ConfigureAwait(false);
        await _rest.DeleteAsync(comment.Route, ProviderAccessKind.Comment, cancellationToken).ConfigureAwait(false);
    }, cancellationToken);

    private async Task<CommentReferenceDto> PostGeneralAsync(
        GitHubRepositoryAddress address,
        PullRequestLocatorDto identity,
        VerifiedPullRequest pullRequest,
        string content,
        CancellationToken cancellationToken)
    {
        CommentEndpoint endpoint = CommentEndpoint.General;
        CommentDto created = await _rest.WriteAsync(
            HttpMethod.Post,
            endpoint.GetCommentsRoute(address, pullRequest.Number),
            ProviderAccessKind.Comment,
            new CommentBody(content),
            GitHubRestJsonContext.Default.CommentBody,
            GitHubRestJsonContext.Default.CommentDto,
            cancellationToken).ConfigureAwait(false);

        return endpoint.CreateReference(identity, ReadReceiptId(created, endpoint, address, pullRequest.Number));
    }

    /// <summary>
    /// Posts on source lines only when the author saw the current head and GitHub can anchor the lines.
    /// </summary>
    private async Task<CommentReferenceDto> PostFileAsync(
        GitHubRepositoryAddress address,
        PullRequestLocatorDto identity,
        VerifiedPullRequest pullRequest,
        string content,
        CommentAnchorDto anchor,
        CancellationToken cancellationToken)
    {
        if (anchor.SourceRevision != pullRequest.HeadRevision)
        {
            throw CreateStaleFailure();
        }

        IReadOnlyList<FileDto> files = await _rest.ListAsync(
            GitHubRoutes.PullRequestFiles(address, pullRequest.Number),
            GitHubRestJsonContext.Default.FileDtoArray,
            pullRequest.RepositoryId,
            cancellationToken).ConfigureAwait(false);
        FileDto? file = files.SingleOrDefault(candidate => candidate.Filename == anchor.Path);

        if (file?.Patch is null
            || !UnifiedDiff.TryParse(file.Patch, out UnifiedDiff? diff)
            || !diff.HasNewSideRange(anchor.StartLine, anchor.EndLine))
        {
            throw new PullRequestAccessException(
                "GitHub cannot anchor this comment to the selected source lines.",
                PullRequestFailureKind.UnsupportedOperation);
        }

        // The head may have moved while the files were read; the same lines would then mean other code.
        VerifiedPullRequest current = await _lookup.ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);
        if (current.HeadRevision != anchor.SourceRevision)
        {
            throw CreateStaleFailure();
        }

        bool isRange = anchor.EndLine != anchor.StartLine;
        var body = new FileCommentBody(
            Body: content,
            CommitId: anchor.SourceRevision,
            Path: anchor.Path,
            Line: anchor.EndLine,
            Side: DiffSide.Right,
            StartLine: isRange ? anchor.StartLine : null,
            StartSide: isRange ? DiffSide.Right : null);

        CommentEndpoint endpoint = CommentEndpoint.File;
        CommentDto created = await _rest.WriteAsync(
            HttpMethod.Post,
            endpoint.GetCommentsRoute(address, pullRequest.Number),
            ProviderAccessKind.Comment,
            body,
            GitHubRestJsonContext.Default.FileCommentBody,
            GitHubRestJsonContext.Default.CommentDto,
            cancellationToken).ConfigureAwait(false);

        return endpoint.CreateReference(identity, ReadReceiptId(created, endpoint, address, pullRequest.Number));
    }

    /// <summary>
    /// Proves that a referenced comment exists and belongs to the pull request and the thread it names, before
    /// anything is written. It returns what it read, so a caller does not read it a second time.
    /// </summary>
    private async Task<ValidatedComment> ValidateAsync(
        string origin,
        CommentReferenceDto target,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var endpoint = CommentEndpoint.Resolve(target);
        var address = GitHubRepositoryAddress.Require(origin);
        VerifiedPullRequest pullRequest = await _lookup.ReadAsync(address, target.PullRequest, cancellationToken).ConfigureAwait(false);
        GitHubRoute route = endpoint.GetCommentRoute(address, target.CommentId);
        CommentDto original = await _rest.GetAsync(route, ProviderAccessKind.Reviews, GitHubRestJsonContext.Default.CommentDto, cancellationToken)
            .ConfigureAwait(false);

        bool isInThread = !endpoint.HasThreads || Text(original.InReplyToId ?? original.Id) == target.ThreadId;

        if (Text(original.Id) != target.CommentId || !endpoint.IsOn(original, address, pullRequest.Number) || !isInThread)
        {
            throw new PullRequestAccessException(
                "The GitHub comment belongs to another pull request or thread.",
                PullRequestFailureKind.IdentityMismatch);
        }

        return new ValidatedComment(address, pullRequest, route);
    }

    /// <summary>
    /// Accepts only an acknowledgement from the intended destination. An unusable response leaves the write in doubt.
    /// </summary>
    private static string ReadReceiptId(CommentDto receipt, CommentEndpoint endpoint, GitHubRepositoryAddress address,
        int number, string? replyTo = null)
    {
        string? parent = receipt.InReplyToId is { } id ? Text(id) : null;
        return receipt.Id > 0 && endpoint.IsOn(receipt, address, number) && parent == replyTo
            ? Text(receipt.Id)
            : throw GitHubFailure.InvalidResponse(isWrite: true);
    }

    private static string Text(long id) => id.ToString(CultureInfo.InvariantCulture);

    private static PullRequestAccessException CreateStaleFailure() =>
        new("The GitHub source revision changed. Reload before commenting.", PullRequestFailureKind.StaleRevision);

    private sealed record ValidatedComment(GitHubRepositoryAddress Address, VerifiedPullRequest PullRequest, GitHubRoute Route);
}
