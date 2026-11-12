using System.Globalization;
using Epic.Connectors.Ado.PullRequests;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.PullRequests;
using Microsoft.TeamFoundation.SourceControl.WebApi;

namespace Epic.Connectors.Ado.Comments;

/// <summary>
/// Translates Reviews comment intent without exposing SDK clients or native ID types.
/// </summary>
public sealed class AdoPullRequestCommentService : IPullRequestCommentService
{
    private readonly AdoPullRequestAccess access;
    private readonly GitHttpClient? suppliedGit;

    /// <summary>
    /// Keeps provider configuration outside Reviews use cases.
    /// </summary>
    public AdoPullRequestCommentService(Func<CancellationToken, ValueTask<Uri?>> readConfiguredOrganization, Func<string?> readToken) =>
        access = new(readConfiguredOrganization, readToken);

    internal AdoPullRequestCommentService(GitHttpClient git) : this(_ => ValueTask.FromResult<Uri?>(null), () => null) => suppliedGit = git;

    /// <inheritdoc />
    public Task<CommentReferenceDto> PostAsync(string origin, PullRequestLocatorDto identity, string content, CommentAnchorDto? anchor, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        return ExecuteAsync(origin, identity, async (git, address, number) =>
        {
            var pull = await MatchAsync(git, address, number, identity, cancellationToken);
            GitPullRequestCommentThreadContext? context = null;
            if (anchor is not null)
            {
                if (pull.LastMergeSourceCommit?.CommitId != anchor.SourceRevision) throw Stale();
                var iterations = await git.GetPullRequestIterationsAsync(address.Project, address.Repository, number, cancellationToken: cancellationToken);
                var iteration = iterations.OrderByDescending(item => item.Id).FirstOrDefault();
                if (iteration?.SourceRefCommit?.CommitId != anchor.SourceRevision || iteration.Id is null) throw Stale();
                context = new() { IterationContext = new() { FirstComparingIteration = 0, SecondComparingIteration = checked((short)iteration.Id.Value) } };
            }
            var thread = await git.CreateThreadAsync(new GitPullRequestCommentThread
            {
                Status = CommentThreadStatus.Active,
                Comments = [new Comment { Content = content, CommentType = CommentType.Text }],
                PullRequestThreadContext = context,
                ThreadContext = anchor is null ? null : new()
                {
                    FilePath = "/" + anchor.Path,
                    RightFileStart = new() { Line = anchor.StartLine, Offset = 1 },
                    RightFileEnd = new() { Line = anchor.EndLine, Offset = 1 }
                }
            }, address.Project, address.Repository, number, cancellationToken: cancellationToken);
            return new CommentReferenceDto(identity, anchor is null ? CommentKind.General : CommentKind.File,
                thread.Comments.Single().Id.ToString(CultureInfo.InvariantCulture), thread.Id.ToString(CultureInfo.InvariantCulture));
        }, cancellationToken);
    }

    /// <inheritdoc />
    public Task<CommentReferenceDto> ReplyAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        var (threadId, _) = Native(target);
        return ExecuteAsync(origin, target.PullRequest, async (git, address, number) =>
        {
            await ValidateAsync(git, address, number, target, cancellationToken);
            var created = await git.CreateCommentAsync(new Comment { Content = content, CommentType = CommentType.Text },
                address.Project, address.Repository, number, threadId, cancellationToken: cancellationToken);
            return target with { CommentId = created.Id.ToString(CultureInfo.InvariantCulture) };
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task EditAsync(string origin, CommentReferenceDto target, string content, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        var (threadId, commentId) = Native(target);
        await ExecuteAsync(origin, target.PullRequest, async (git, address, number) =>
        {
            await ValidateAsync(git, address, number, target, cancellationToken);
            await git.UpdateCommentAsync(new Comment { Content = content }, address.Project, address.Repository, number, threadId, commentId, cancellationToken: cancellationToken);
            return true;
        }, cancellationToken);
    }

    /// <inheritdoc />
    public async Task DeleteAsync(string origin, CommentReferenceDto target, CancellationToken cancellationToken)
    {
        var (threadId, commentId) = Native(target);
        await ExecuteAsync(origin, target.PullRequest, async (git, address, number) =>
        {
            await ValidateAsync(git, address, number, target, cancellationToken);
            await git.DeleteCommentAsync(address.Project, address.Repository, number, threadId, commentId, cancellationToken: cancellationToken);
            return true;
        }, cancellationToken);
    }

    private async Task<T> ExecuteAsync<T>(string origin, PullRequestLocatorDto identity, Func<GitHttpClient, AdoRepositoryAddress, int, Task<T>> action, CancellationToken token)
    {
        var number = AdoPullRequestAccess.Number(identity, token);
        var address = await access.AddressAsync(origin, token);
        AdoPullRequestAccess.MatchOrganization(address, identity);
        try
        {
            using var connection = suppliedGit is null ? access.Open(address) : null;
            var git = suppliedGit ?? await connection!.GetClientAsync<GitHttpClient>(token);
            return await action(git, address, number);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (PullRequestAccessException) { throw; }
        catch (Exception)
        {
            throw new PullRequestAccessException("Azure DevOps could not complete the comment operation. A dispatched write may have completed.");
        }
    }

    private static async Task<GitPullRequest> MatchAsync(GitHttpClient git, AdoRepositoryAddress address, int number, PullRequestLocatorDto identity, CancellationToken token)
    {
        var pull = await git.GetPullRequestAsync(address.Project, address.Repository, number, cancellationToken: token);
        if (pull.PullRequestId != number || pull.Repository?.Id.ToString("D") != identity.Repository.NativeRepositoryId)
            throw new PullRequestAccessException("Azure DevOps returned another PR or repository.", PullRequestFailureKind.IdentityMismatch);
        return pull;
    }

    private static async Task ValidateAsync(GitHttpClient git, AdoRepositoryAddress address, int number, CommentReferenceDto target, CancellationToken token)
    {
        await MatchAsync(git, address, number, target.PullRequest, token);
        var (threadId, commentId) = Native(target);
        var thread = await git.GetPullRequestThreadAsync(address.Project, address.Repository, number, threadId, cancellationToken: token);
        if (thread.Id != threadId || thread.Comments.All(comment => comment.Id != commentId || comment.IsDeleted) ||
            (thread.ThreadContext is null ? CommentKind.General : CommentKind.File) != target.Kind)
            throw new PullRequestAccessException("The Azure DevOps comment belongs to another thread or is unavailable.", PullRequestFailureKind.IdentityMismatch);
    }

    private static (int Thread, int Comment) Native(CommentReferenceDto target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!Enum.IsDefined(target.Kind) || !int.TryParse(target.ThreadId, NumberStyles.None, CultureInfo.InvariantCulture, out var thread) || thread <= 0 ||
            !int.TryParse(target.CommentId, NumberStyles.None, CultureInfo.InvariantCulture, out var comment) || comment <= 0)
            throw new ArgumentException("Choose a valid Azure DevOps comment reference.", nameof(target));
        return (thread, comment);
    }

    private static PullRequestAccessException Stale() => new("The Azure DevOps source revision changed. Reload before commenting.", PullRequestFailureKind.StaleRevision);
}
