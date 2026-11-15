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
public sealed partial class GitHubPullRequestCommentService : IPullRequestCommentService
{
    private readonly GitHubApiConnection _connection;
    private readonly GitHubPullRequestQueryService _pulls;

    /// <summary>
    /// Borrows the host-owned HTTP client, which must disable automatic redirects.
    /// </summary>
    public GitHubPullRequestCommentService(HttpClient httpClient, Func<string?> readToken) : this(new GitHubApiConnection(httpClient, readToken)) { }

    internal GitHubPullRequestCommentService(GitHubApiConnection connection)
    {
        _connection = connection;
        _pulls = new(connection);
    }

    /// <inheritdoc />
    public async Task<CommentReferenceDto> PostAsync(string origin, PullRequestLocatorDto identity, string content, CommentAnchorDto? anchor, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        PullDto pull = await _pulls.ReadAsync(origin, identity, cancellationToken);
        GitHubRepositoryAddress address = GitHubPullRequestQueryService.GetRepositoryAddress(origin, cancellationToken);
        var path = address.ApiPath;
        CommentDto created;
        if (anchor is null)
        {
            created = await _connection.WriteAsync<CommentDto, CommentBody>(HttpMethod.Post, path + "/issues/" + pull.Number + "/comments", new(content), cancellationToken);
        }
        else
        {
            if (anchor.SourceRevision != pull.Head.Sha)
            {
                throw Stale();
            }

            IReadOnlyList<FileDto> files = await _connection.ListAsync<FileDto>(path + "/pulls/" + pull.Number + "/files", cancellationToken, pull.Base.Repo!.Id);
            FileDto? file = files.SingleOrDefault(file => file.Filename == anchor.Path);
            if (file?.Patch is null || !Commentable(file.Patch, anchor))
            {
                throw new PullRequestAccessException("GitHub cannot anchor this comment to the selected source lines.", PullRequestFailureKind.UnsupportedOperation);
            }

            PullDto current = await _pulls.ReadAsync(origin, identity, cancellationToken);
            if (current.Head.Sha != anchor.SourceRevision)
            {
                throw Stale();
            }

            created = await _connection.WriteAsync<CommentDto, FileCommentBody>(HttpMethod.Post, path + "/pulls/" + pull.Number + "/comments",
                new(content, anchor.SourceRevision, anchor.Path, anchor.EndLine, "RIGHT",
                    anchor.EndLine == anchor.StartLine ? null : anchor.StartLine, anchor.EndLine == anchor.StartLine ? null : "RIGHT"), cancellationToken);
        }
        if (created.Id <= 0)
        {
            throw GitHubApiConnection.InvalidResponse();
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

        var path = await ValidateAsync(origin, target, cancellationToken);
        PullDto pull = await _pulls.ReadAsync(origin, target.PullRequest, cancellationToken);
        CommentDto created = await _connection.WriteAsync<CommentDto, CommentBody>(HttpMethod.Post,
            path + "/pulls/" + pull.Number + "/comments/" + target.ThreadId + "/replies", new(content), cancellationToken);
        if (created.Id <= 0)
        {
            throw GitHubApiConnection.InvalidResponse();
        }

        return target with { CommentId = created.Id.ToString(CultureInfo.InvariantCulture) };
    }

    /// <inheritdoc />
    public async Task EditAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        var path = await ValidateAsync(origin, target, cancellationToken);
        await _connection.WriteAsync<CommentDto, CommentBody>(HttpMethod.Patch, CommentPath(path, target), new(content), cancellationToken);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken)
    {
        var path = await ValidateAsync(origin, target, cancellationToken);
        await _connection.DeleteAsync(CommentPath(path, target), cancellationToken);
    }

    private async Task<string> ValidateAsync(string origin, CommentReferenceDto target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ValidateReference(target);
        PullDto pull = await _pulls.ReadAsync(origin, target.PullRequest, token);
        var path = GitHubPullRequestQueryService.GetRepositoryAddress(origin, token).ApiPath;
        CommentDto original = await _connection.GetAsync<CommentDto>(CommentPath(path, target), token);
        Uri? url = target.Kind == CommentKind.File ? original.PullRequestUrl : original.IssueUrl;
        var expected = "https://api.github.com/" + path + (target.Kind == CommentKind.File ? "/pulls/" : "/issues/") + pull.Number;
        if (original.Id.ToString(CultureInfo.InvariantCulture) != target.CommentId ||
            !string.Equals(url?.AbsoluteUri, expected, StringComparison.OrdinalIgnoreCase) ||
            target.Kind == CommentKind.File && (original.InReplyToId ?? original.Id).ToString(CultureInfo.InvariantCulture) != target.ThreadId)
        {
            throw new PullRequestAccessException("The GitHub comment belongs to another pull request or thread.", PullRequestFailureKind.IdentityMismatch);
        }

        return path;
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
