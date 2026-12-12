using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.PullRequests;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Publishes a Finding comment to its retained pull request, at most once per operation key.
/// </summary>
/// <remarks>
/// Publication is kept apart from Finding evidence. The dispatch claim is committed before the provider is
/// called, so a restart cannot send the same comment twice. Native placement is left to the selected provider.
/// </remarks>
/// <param name="targets">Reads what may be published for a Finding.</param>
/// <param name="publications">Retains the dispatch claim and its outcome.</param>
/// <param name="catalog">Resolves hosted repository metadata.</param>
/// <param name="assignments">Resolves the checkout assigned in the selected workspace.</param>
/// <param name="origins">Reads the Git origin of that checkout.</param>
/// <param name="comments">Sends the comment to the provider.</param>
/// <param name="clock">Supplies the time an acknowledged comment was posted.</param>
/// <param name="activity">Coordinates provider dispatch with workspace deletion.</param>
public sealed class FindingCommentService(IFindingPublicationTargetReader targets, IFindingCommentPublicationStorage publications,
    IWorkspaceCatalogQueryService catalog, IWorkspaceRepositoryAssignments assignments, IGitOriginQueryService origins, IPullRequestCommentService comments,
    TimeProvider clock, IWorkspaceActivity? activity = null)
    : IFindingCommentService
{
    private const int MaximumBodyLength = 65000;
    private const string UncertainMessage = "Posting may have completed. Check the pull request before posting another comment. This operation will not send a duplicate.";
    private static readonly TimeSpan s_completionBudget = TimeSpan.FromSeconds(10);

    /// <inheritdoc />
    public async Task<FindingCommentReceipt> PostAsync(PostFindingComment command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        FindingId findingId = Validate(command);
        FindingPublicationTarget target = await targets.FindTargetAsync(command.WorkspaceId, findingId, cancellationToken)
            ?? throw new ReviewNotFoundException("The Finding is unavailable in this workspace.");
        RepositoryCheckout checkout = assignments.ListReviewCheckouts(command.WorkspaceId, cancellationToken: cancellationToken)
            .SingleOrDefault(row => row.RepositoryId == target.RepositoryId)
            ?? throw new ReviewValidationException("The repository is not registered in this workspace.");
        PullRequestIdentity pullRequest = target.PullRequest
            ?? throw new ReviewValidationException("This Finding has no retained pull request. Register its pull request before commenting.");
        PullRequestLocatorDto observed = PullRequestMapping.ToLocator(pullRequest);
        PullRequestLocatorDto identity = observed;
        if (observed.Repository.Provider == "github" && RepositoryAdmission.GitHubPin(catalog.FindReviewRepository(checkout, cancellationToken)) is { } pin
            && pin.NativeRepositoryId == observed.Repository.NativeRepositoryId)
        {
            identity = observed with { Repository = pin };
        }

        FindingCommentReceipt? replay = await publications.FindReplayAsync(command, identity, cancellationToken, observed);
        if (replay is not null)
        {
            return replay;
        }

        ConcernContentRevision revision = target.SelectRevision(command.RevisionId);
        RequirePlacementInsideCapturedCode(command.Placement, revision);
        Guid owner = target.OwnerWorkspaceId ?? command.WorkspaceId;
        using IDisposable? scope = PublicationActivity.Acquire(activity, owner);
        FindingCommentClaim claim = await publications.ClaimAsync(command, identity, cancellationToken, observed, owner);
        if (!claim.Dispatch)
        {
            return claim.Receipt;
        }

        FindingCommentReceipt outcome = await DispatchAsync(command, claim.Receipt, checkout, identity, cancellationToken);
        // An acknowledged write must survive caller cancellation, including a closed quickview.
        using var completion = new CancellationTokenSource(s_completionBudget);
        try
        {
            return await publications.CompleteAsync(outcome, completion.Token);
        }
        catch (Exception error) when (error is ReviewStorageException { Failure: ReviewStorageFailure.Unavailable }
            or OperationCanceledException)
        {
            // The durable claim is unresolved when the completion budget or storage fails.
            throw new ReviewStorageException(ReviewStorageFailure.OutcomeUnknown, UncertainMessage, error);
        }
    }

    private async Task<FindingCommentReceipt> DispatchAsync(PostFindingComment command, FindingCommentReceipt claimed,
        RepositoryCheckout checkout, PullRequestLocatorDto identity, CancellationToken cancellationToken)
    {
        bool dispatched = false;
        try
        {
            string origin = await origins.GetOriginAsync(checkout.CheckoutPath, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            dispatched = true;
            CommentReferenceDto posted = await comments.PostAsync(origin, identity, command.Body, command.Placement, cancellationToken);
            CommentKind expectedKind = command.Placement is null ? CommentKind.General : CommentKind.File;
            if (!comments.MatchesReceipt(origin, identity, posted.PullRequest) || posted.Kind != expectedKind || string.IsNullOrWhiteSpace(posted.CommentId))
            {
                // The provider accepted the comment, so a receipt that names something else leaves a comment behind.
                throw new PullRequestAccessException("The provider did not return a valid comment receipt.", PullRequestFailureKind.InvalidResponse)
                {
                    WriteMayHaveCompleted = true
                };
            }

            return claimed with { Status = FindingCommentStatus.Posted, Comment = posted, Message = null, PostedAt = clock.GetUtcNow() };
        }
        catch (PullRequestAccessException error)
        {
            // The failure says itself whether the provider may have applied the write. Its kind cannot: an
            // unavailable pull request is a refusal after "not found" and an open question after a lost answer.
            bool uncertain = dispatched && error.WriteMayHaveCompleted;
            return claimed with
            {
                Status = uncertain ? FindingCommentStatus.Uncertain : FindingCommentStatus.Rejected,
                Message = uncertain ? UncertainMessage : error.Message
            };
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or HttpRequestException)
        {
            return claimed with
            {
                Status = dispatched ? FindingCommentStatus.Uncertain : FindingCommentStatus.Rejected,
                Message = dispatched ? UncertainMessage : "Could not reach the repository. The comment was not sent."
            };
        }
    }

    private static FindingId Validate(PostFindingComment command)
    {
        if (command.WorkspaceId == Guid.Empty || command.OperationKey == Guid.Empty)
        {
            throw new ReviewValidationException("A workspace and comment operation key are required.");
        }

        if (string.IsNullOrWhiteSpace(command.FindingId) || string.IsNullOrWhiteSpace(command.RevisionId))
        {
            throw new ReviewValidationException("A Finding and one of its revisions are required.");
        }

        if (string.IsNullOrWhiteSpace(command.Body))
        {
            throw new ReviewValidationException("A PR comment needs text.");
        }

        if (command.Body.Length > MaximumBodyLength)
        {
            throw new ReviewValidationException($"A PR comment must contain at most {MaximumBodyLength} characters.");
        }

        return new FindingId(command.FindingId);
    }

    private static void RequirePlacementInsideCapturedCode(CommentAnchorDto? placement, ConcernContentRevision revision)
    {
        if (placement is null)
        {
            return;
        }

        RepositoryKey repository = revision.Reference.Scope.RepositoryKey;
        bool captured = revision.Content.CodeExcerpts?.Any(excerpt =>
            excerpt.Covers(repository, placement.SourceRevision, placement.Path, placement.StartLine, placement.EndLine)) == true;
        if (!captured)
        {
            throw new ReviewValidationException(
                "Choose a continuous line range from this revision's captured source code, or leave Lines blank for a general PR comment.");
        }
    }
}
