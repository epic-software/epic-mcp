using System.Globalization;
using System.Text.RegularExpressions;
using Epic.Connectors.GitHub.Comments.Dtos;
using Epic.Connectors.GitHub.PullRequests;
using Epic.Connectors.GitHub.PullRequests.Dtos;
using Epic.Connectors.GitHub.Transport;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;

namespace Epic.Connectors.GitHub.Comments;

/// <summary>
/// Implements Reviews comment intent using GitHub's distinct native comment APIs.
/// </summary>
internal sealed partial class GitHubPullRequestCommentService : IPullRequestCommentService
{
    private readonly GitHubApiConnection _connection;
    private readonly PullRequestLookup _lookup;

    /// <summary>
    /// Shares the transport and the pull request lookup with the connector's other operations.
    /// </summary>
    internal GitHubPullRequestCommentService(GitHubApiConnection connection, PullRequestLookup lookup)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(lookup);

        _connection = connection;
        _lookup = lookup;
    }

    /// <inheritdoc />
    public async Task<CommentReferenceDto> PostAsync(string origin, PullRequestLocatorDto identity, string content, CommentAnchorDto? anchor, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        cancellationToken.ThrowIfCancellationRequested();
        var address = GitHubRepositoryAddress.Require(origin);
        VerifiedPullRequest pull = await _lookup.ReadAsync(address, identity, cancellationToken);
        var path = address.ApiPath;
        CommentDto created;
        if (anchor is null)
        {
            created = await _connection.WriteAsync<CommentDto, CommentBody>(HttpMethod.Post, path + "/issues/" + pull.Number + "/comments", new(content), cancellationToken);
        }
        else
        {
            if (anchor.SourceRevision != pull.HeadRevision)
            {
                throw Stale();
            }

            IReadOnlyList<FileDto> files = await _connection.ListAsync<FileDto>(path + "/pulls/" + pull.Number + "/files", cancellationToken, pull.RepositoryId);
            FileDto? file = files.SingleOrDefault(file => file.Filename == anchor.Path);
            if (file?.Patch is null || !Commentable(file.Patch, anchor))
            {
                throw new PullRequestAccessException("GitHub cannot anchor this comment to the selected source lines.", PullRequestFailureKind.UnsupportedOperation);
            }

            VerifiedPullRequest current = await _lookup.ReadAsync(address, identity, cancellationToken);
            if (current.HeadRevision != anchor.SourceRevision)
            {
                throw Stale();
            }

            created = await _connection.WriteAsync<CommentDto, FileCommentBody>(HttpMethod.Post, path + "/pulls/" + pull.Number + "/comments",
                new(content, anchor.SourceRevision, anchor.Path, anchor.EndLine, "RIGHT",
                    anchor.EndLine == anchor.StartLine ? null : anchor.StartLine, anchor.EndLine == anchor.StartLine ? null : "RIGHT"), cancellationToken);
        }
        if (created.Id <= 0)
        {
            throw GitHubApiConnection.InvalidResponse(isWrite: true);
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
        if (target.Kind == CommentKind.General)
        {
            throw new PullRequestAccessException("GitHub general PR comments do not support native threaded replies.", PullRequestFailureKind.UnsupportedOperation);
        }

        (string path, VerifiedPullRequest pull) = await ValidateAsync(origin, target, cancellationToken);
        CommentDto created = await _connection.WriteAsync<CommentDto, CommentBody>(HttpMethod.Post,
            path + "/pulls/" + pull.Number + "/comments/" + target.ThreadId + "/replies", new(content), cancellationToken);
        if (created.Id <= 0)
        {
            throw GitHubApiConnection.InvalidResponse(isWrite: true);
        }

        return target with { CommentId = created.Id.ToString(CultureInfo.InvariantCulture) };
    }

    /// <inheritdoc />
    public async Task EditAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        (string path, _) = await ValidateAsync(origin, target, cancellationToken);
        await _connection.WriteAsync<CommentDto, CommentBody>(HttpMethod.Patch, CommentPath(path, target), new(content), cancellationToken);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken)
    {
        (string path, _) = await ValidateAsync(origin, target, cancellationToken);
        await _connection.DeleteAsync(CommentPath(path, target), cancellationToken);
    }

    /// <summary>
    /// Returns the pull request it verified, so a caller that needs it does not read it a second time.
    /// </summary>
    private async Task<(string Path, VerifiedPullRequest Pull)> ValidateAsync(string origin, CommentReferenceDto target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ValidateReference(target);
        var address = GitHubRepositoryAddress.Require(origin);
        VerifiedPullRequest pull = await _lookup.ReadAsync(address, target.PullRequest, token);
        var path = address.ApiPath;
        CommentDto original = await _connection.GetAsync<CommentDto>(CommentPath(path, target), token);
        Uri? url = target.Kind == CommentKind.File ? original.PullRequestUrl : original.IssueUrl;
        var expected = "https://api.github.com/" + path + (target.Kind == CommentKind.File ? "/pulls/" : "/issues/") + pull.Number;
        if (original.Id.ToString(CultureInfo.InvariantCulture) != target.CommentId ||
            url is not { IsAbsoluteUri: true } ||
            !string.Equals(url.AbsoluteUri, expected, StringComparison.OrdinalIgnoreCase) ||
            target.Kind == CommentKind.File && (original.InReplyToId ?? original.Id).ToString(CultureInfo.InvariantCulture) != target.ThreadId)
        {
            throw new PullRequestAccessException("The GitHub comment belongs to another pull request or thread.", PullRequestFailureKind.IdentityMismatch);
        }

        return (path, pull);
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

    private static string CommentPath(string path, CommentReferenceDto target) =>
        path + (target.Kind == CommentKind.File ? "/pulls/comments/" : "/issues/comments/") + target.CommentId;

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
