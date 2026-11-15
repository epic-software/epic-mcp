using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Keeps publication separate from Finding evidence and delegates native placement to the selected provider.
/// </summary>
public sealed class FindingCommentService(IReviewQueryService query, IFindingStorageService findings,
    IWorkspaceCatalogQueryService catalog, IGitOriginQueryService origins, IPullRequestCommentService comments,
    IFindingCommentPublicationStorage publications, TimeProvider clock) : IFindingCommentService
{
    /// <inheritdoc />
    public async Task<FindingCommentReceipt> PostAsync(PostFindingComment command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        if (command.WorkspaceId == Guid.Empty || command.OperationKey == Guid.Empty)
        {
            throw new ArgumentException("A workspace and comment operation key are required.", nameof(command));
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(command.FindingId);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.RevisionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(command.Body);
        if (command.Body.Length > 65000)
        {
            throw new ArgumentException("A PR comment must contain at most 65000 characters.", nameof(command));
        }
        Contracts.FindingDetail detail = await query.FindFindingAsync(command.WorkspaceId, command.FindingId, cancellationToken)
            ?? throw new ArgumentException("The Finding is unavailable in this workspace.", nameof(command));
        EvidenceRevision revision = command.RevisionId == detail.CurrentRevision.Id ? detail.CurrentRevision
            : command.RevisionId == detail.InitialRevision.Id ? detail.InitialRevision
            : throw new ArgumentException("The selected Finding revision is no longer available. Refresh the Finding.", nameof(command));
        ValidatePlacement(command.Placement, revision);
        RepositoryCheckout checkout = catalog.ListRepositories(command.WorkspaceId, cancellationToken: cancellationToken)
            .SingleOrDefault(row => row.RepositoryId == detail.Summary.Scope.RepositoryId)
            ?? throw new ArgumentException("The repository is not registered in this workspace.", nameof(command));
        Finding finding = await findings.GetAsync(command.FindingId, cancellationToken)
            ?? throw new ArgumentException("The Finding is unavailable.", nameof(command));
        PullRequestPayload pull = finding.Detail?.PullRequest
            ?? throw new ArgumentException("This Finding has no retained pull request. Register its pull request before commenting.", nameof(command));
        var identity = new PullRequestLocatorDto(new(pull.TargetRepository.Provider, pull.TargetRepository.Organization,
            pull.TargetRepository.NativeRepositoryId), pull.Reference!);
        FindingCommentClaim claim = await publications.ClaimAsync(command, identity, cancellationToken);
        if (!claim.Dispatch)
        {
            return claim.Receipt;
        }

        FindingCommentReceipt outcome;
        bool dispatched = false;
        try
        {
            string origin = await origins.GetOriginAsync(checkout.CheckoutPath, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            dispatched = true;
            CommentReferenceDto posted = await comments.PostAsync(origin, identity, command.Body, command.Placement, cancellationToken);
            if (posted.PullRequest != identity || posted.Kind != (command.Placement is null ? CommentKind.General : CommentKind.File)
                || string.IsNullOrWhiteSpace(posted.CommentId))
            {
                // The provider accepted the comment, so a receipt that names something else leaves a comment behind.
                throw new PullRequestAccessException("The provider did not return a valid comment receipt.", PullRequestFailureKind.InvalidResponse)
                {
                    WriteMayHaveCompleted = true
                };
            }
            outcome = claim.Receipt with { Status = FindingCommentStatus.Posted, Comment = posted, Message = null, PostedAt = clock.GetUtcNow() };
        }
        catch (PullRequestAccessException error)
        {
            // The failure says itself whether the provider may have applied the write. Its kind cannot: an
            // unavailable pull request is a refusal after "not found" and an open question after a lost answer.
            bool uncertain = dispatched && error.WriteMayHaveCompleted;
            outcome = claim.Receipt with
            {
                Status = uncertain ? FindingCommentStatus.Uncertain : FindingCommentStatus.Rejected,
                Message = uncertain ? UncertainMessage : error.Message
            };
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or HttpRequestException)
        {
            outcome = claim.Receipt with
            {
                Status = dispatched ? FindingCommentStatus.Uncertain : FindingCommentStatus.Rejected,
                Message = dispatched ? UncertainMessage : "Could not reach the repository. The comment was not sent."
            };
        }
        // Acknowledged writes must survive caller cancellation, including a closed quickview.
        using var completion = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        return await publications.CompleteAsync(outcome, completion.Token);
    }

    private const string UncertainMessage = "Posting may have completed. Check the pull request before posting another comment. This operation will not send a duplicate.";

    private static void ValidatePlacement(CommentAnchorDto? placement, EvidenceRevision revision)
    {
        if (placement is null)
        {
            return;
        }
        bool captured = revision.Evidence.CodeExcerpts?.Any(excerpt => excerpt.Path == placement.Path
            && excerpt.RepositoryKey == revision.RepositoryKey && excerpt.Commit == placement.SourceRevision
            && excerpt.StartLine is { } start && placement.StartLine >= start
            && placement.EndLine < (long)start + excerpt.Text.ReplaceLineEndings("\n").Split('\n').Length) == true;
        if (!captured)
        {
            throw new ArgumentException("Choose a continuous line range from this revision's captured source code, or leave Lines blank for a general PR comment.", nameof(placement));
        }
    }
}

/// <summary>
/// Keeps a durable dispatch claim outside the Finding aggregate and outside provider transaction lifetimes.
/// </summary>
public sealed record FindingCommentClaim(bool Dispatch, FindingCommentReceipt Receipt);

/// <summary>
/// Serializes competing publishers before any provider write and retains its acknowledged result.
/// </summary>
public interface IFindingCommentPublicationStorage
{
    /// <summary>
    /// Allows one dispatch, replays a posted receipt and blocks uncertain duplicate writes across host restarts.
    /// </summary>
    Task<FindingCommentClaim> ClaimAsync(PostFindingComment command, PullRequestLocatorDto identity, CancellationToken cancellationToken);

    /// <summary>
    /// Records provider success or a failure without mutating immutable authored evidence.
    /// </summary>
    Task<FindingCommentReceipt> CompleteAsync(FindingCommentReceipt receipt, CancellationToken cancellationToken);
}
