using System.Globalization;
using System.Text.RegularExpressions;
using Epic.Connectors.GitHub.Comments.Dtos;
using Epic.Connectors.GitHub.PullRequests;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Connectors.GitHub.Transport.Rest;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Comments;

/// <summary>
/// Implements Reviews comment intent using GitHub's distinct native comment APIs.
/// </summary>
internal sealed partial class GitHubPullRequestCommentService : IPullRequestCommentService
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
    public async Task<CommentReferenceDto> PostAsync(string origin, PullRequestLocatorDto identity, string content, CommentAnchorDto? anchor, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        cancellationToken.ThrowIfCancellationRequested();
        var address = GitHubRepositoryAddress.Require(origin);
        VerifiedPullRequest pull = await _lookup.ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);
        CommentDto created;
        if (anchor is null)
        {
            created = await _rest.WriteAsync(
                HttpMethod.Post, GitHubRoutes.IssueComments(address, pull.Number), new CommentBody(content),
                GitHubRestJsonContext.Default.CommentBody, GitHubRestJsonContext.Default.CommentDto, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            if (anchor.SourceRevision != pull.HeadRevision)
            {
                throw Stale();
            }

            IReadOnlyList<FileDto> files = await _rest.ListAsync(
                GitHubRoutes.PullRequestFiles(address, pull.Number), GitHubRestJsonContext.Default.FileDtoArray,
                pull.RepositoryId, cancellationToken).ConfigureAwait(false);
            FileDto? file = files.SingleOrDefault(file => file.Filename == anchor.Path);
            if (file?.Patch is null || !Commentable(file.Patch, anchor))
            {
                throw new PullRequestAccessException("GitHub cannot anchor this comment to the selected source lines.", PullRequestFailureKind.UnsupportedOperation);
            }

            VerifiedPullRequest current = await _lookup.ReadAsync(address, identity, cancellationToken).ConfigureAwait(false);
            if (current.HeadRevision != anchor.SourceRevision)
            {
                throw Stale();
            }

            created = await _rest.WriteAsync(
                HttpMethod.Post, GitHubRoutes.ReviewComments(address, pull.Number),
                new FileCommentBody(content, anchor.SourceRevision, anchor.Path, anchor.EndLine, "RIGHT",
                    anchor.EndLine == anchor.StartLine ? null : anchor.StartLine, anchor.EndLine == anchor.StartLine ? null : "RIGHT"),
                GitHubRestJsonContext.Default.FileCommentBody, GitHubRestJsonContext.Default.CommentDto, cancellationToken).ConfigureAwait(false);
        }
        if (created.Id <= 0)
        {
            throw GitHubFailure.InvalidResponse(isWrite: true);
        }

        var id = created.Id.ToString(CultureInfo.InvariantCulture);
        return new(identity, anchor is null ? CommentKind.General : CommentKind.File, id, anchor is null ? null : id);
    }

    /// <inheritdoc />
    public async Task<CommentReferenceDto> ReplyAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        ValidateReference(target);

        // A valid file reference always names its thread, so a missing thread means a general comment.
        if (target.Kind == CommentKind.General || target.ThreadId is not { } threadId)
        {
            throw new PullRequestAccessException("GitHub general PR comments do not support native threaded replies.", PullRequestFailureKind.UnsupportedOperation);
        }

        (GitHubRepositoryAddress address, VerifiedPullRequest pull) = await ValidateAsync(origin, target, cancellationToken).ConfigureAwait(false);
        CommentDto created = await _rest.WriteAsync(
            HttpMethod.Post, GitHubRoutes.ReviewCommentReplies(address, pull.Number, threadId), new CommentBody(content),
            GitHubRestJsonContext.Default.CommentBody, GitHubRestJsonContext.Default.CommentDto, cancellationToken).ConfigureAwait(false);
        if (created.Id <= 0)
        {
            throw GitHubFailure.InvalidResponse(isWrite: true);
        }

        return target with { CommentId = created.Id.ToString(CultureInfo.InvariantCulture) };
    }

    /// <inheritdoc />
    public async Task EditAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        (GitHubRepositoryAddress address, _) = await ValidateAsync(origin, target, cancellationToken).ConfigureAwait(false);
        await _rest.WriteAsync(
            HttpMethod.Patch, CommentRoute(address, target), new CommentBody(content),
            GitHubRestJsonContext.Default.CommentBody, GitHubRestJsonContext.Default.CommentDto, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken)
    {
        (GitHubRepositoryAddress address, _) = await ValidateAsync(origin, target, cancellationToken).ConfigureAwait(false);
        await _rest.DeleteAsync(CommentRoute(address, target), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Returns the pull request it verified, so a caller that needs it does not read it a second time.
    /// </summary>
    private async Task<(GitHubRepositoryAddress Address, VerifiedPullRequest Pull)> ValidateAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ValidateReference(target);
        var address = GitHubRepositoryAddress.Require(origin);
        VerifiedPullRequest pull = await _lookup.ReadAsync(address, target.PullRequest, cancellationToken).ConfigureAwait(false);
        CommentDto original = await _rest.GetAsync(
            CommentRoute(address, target), GitHubRestJsonContext.Default.CommentDto, cancellationToken).ConfigureAwait(false);
        Uri? url = target.Kind == CommentKind.File ? original.PullRequestUrl : original.IssueUrl;
        string expected = GitHubRoutes.Absolute(target.Kind == CommentKind.File
            ? GitHubRoutes.PullRequest(address, pull.Number)
            : GitHubRoutes.Issue(address, pull.Number));
        if (original.Id.ToString(CultureInfo.InvariantCulture) != target.CommentId ||
            url is not { IsAbsoluteUri: true } ||
            !string.Equals(url.AbsoluteUri, expected, StringComparison.OrdinalIgnoreCase) ||
            target.Kind == CommentKind.File && (original.InReplyToId ?? original.Id).ToString(CultureInfo.InvariantCulture) != target.ThreadId)
        {
            throw new PullRequestAccessException("The GitHub comment belongs to another pull request or thread.", PullRequestFailureKind.IdentityMismatch);
        }

        return (address, pull);
    }

    private static void ValidateReference(CommentReferenceDto target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!Enum.IsDefined(target.Kind) || !long.TryParse(target.CommentId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0 ||
            target.Kind == CommentKind.File && (!long.TryParse(target.ThreadId, NumberStyles.None, CultureInfo.InvariantCulture, out var root) || root <= 0) ||
            target.Kind == CommentKind.General && target.ThreadId is not null)
        {
            throw new ArgumentException("Choose a valid comment reference.", nameof(target));
        }
    }

    private static GitHubRoute CommentRoute(GitHubRepositoryAddress address, CommentReferenceDto target) =>
        target.Kind == CommentKind.File
            ? GitHubRoutes.ReviewComment(address, target.CommentId)
            : GitHubRoutes.IssueComment(address, target.CommentId);

    private static PullRequestAccessException Stale() => new("The GitHub source revision changed. Reload before commenting.", PullRequestFailureKind.StaleRevision);

    private static bool Commentable(string patch, CommentAnchorDto anchor)
    {
        var lineNumber = 0;
        var startHunk = -1;
        var hunk = 0;
        var start = false;
        using var lines = new StringReader(patch);
        while (lines.ReadLine() is { } line)
        {
            Match match = Hunk().Match(line);
            if (match.Success) { lineNumber = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture); hunk++; continue; }
            if (hunk == 0 || line.Length == 0 || line[0] is not (' ' or '+'))
            {
                continue;
            }

            if (lineNumber == anchor.StartLine) { start = true; startHunk = hunk; }
            if (lineNumber == anchor.EndLine)
            {
                return start && startHunk == hunk;
            }

            lineNumber++;
        }
        return false;
    }

    [GeneratedRegex("^@@ -[0-9]+(?:,[0-9]+)? \\+([0-9]+)(?:,[0-9]+)? @@", RegexOptions.CultureInvariant)]
    private static partial Regex Hunk();
}
