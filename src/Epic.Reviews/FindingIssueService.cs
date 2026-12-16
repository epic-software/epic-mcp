using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Git;
using Epic.Reviews.Contracts.Issues;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Reviews.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Opens an issue for a Finding in the repository it belongs to, with one outstanding or acknowledged issue per Finding.
/// </summary>
/// <remarks>
/// The issue is kept apart from Finding evidence. The dispatch claim is committed before the provider is
/// called, so a restart cannot open the same issue twice. The selected provider proves right before the write
/// that the repository is the one the catalog names and that its visibility is the one the author confirmed.
/// </remarks>
/// <param name="targets">Reads what may be published for a Finding.</param>
/// <param name="publications">Retains the dispatch claim and its outcome.</param>
/// <param name="catalog">Resolves hosted repository metadata.</param>
/// <param name="assignments">Resolves the checkout assigned in the selected workspace.</param>
/// <param name="origins">Reads the Git origin of that checkout.</param>
/// <param name="issues">Reads the repository at the provider and sends the issue to it.</param>
/// <param name="clock">Supplies the time an acknowledged issue was opened.</param>
/// <param name="identityStore">Pins the verified identity of a previously local-only checkout.</param>
/// <param name="activity">Coordinates provider dispatch with workspace deletion.</param>
public sealed class FindingIssueService(IFindingPublicationTargetReader targets, IFindingIssuePublicationStorage publications,
    IWorkspaceCatalogQueryService catalog, IWorkspaceRepositoryAssignments assignments, IGitOriginQueryService origins, IRepositoryIssueService issues, TimeProvider clock,
    IWorkspaceRepositoryIdentityStore? identityStore = null, IWorkspaceActivity? activity = null)
    : IFindingIssueService
{
    private const int MaximumTitleLength = 256;
    private const int MaximumBodyLength = 65536;
    private const string UncertainMessage = "The issue may have been opened. Check the repository before opening another issue. This operation will not send a duplicate.";
    private static readonly TimeSpan s_completionBudget = TimeSpan.FromSeconds(10);

    /// <inheritdoc />
    public async Task<FindingIssueTarget> GetTargetAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken,
        string? expectedRepositoryId = null, RepositoryVisibility? expectedVisibility = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (workspaceId == Guid.Empty || string.IsNullOrWhiteSpace(findingId))
        {
            throw new ReviewValidationException("A workspace and a Finding are required.");
        }

        if ((expectedRepositoryId is not null || expectedVisibility is not null)
            && (string.IsNullOrWhiteSpace(expectedRepositoryId) || expectedVisibility is not { } audience || !Enum.IsDefined(audience)))
        {
            throw new ReviewValidationException("Verify a retry with its saved repository ID and visibility.");
        }

        FindingPublicationTarget target = await targets.FindTargetAsync(workspaceId, new FindingId(findingId), cancellationToken)
            ?? throw new ReviewNotFoundException("The Finding is unavailable in this workspace.");
        RepositoryCheckout checkout = FindCheckout(workspaceId, target, cancellationToken);
        RepositoryRegistration registration = FindRegistration(checkout, cancellationToken);
        IWorkspaceRepositoryIdentityStore? pinWriter = registration.HostedRepositories.Count == 0 ? identityStore : null;
        if (pinWriter is not null && !catalog.ListReviewCheckouts(workspaceId, cancellationToken: cancellationToken)
            .Any(registered => registered.RepositoryId == checkout.RepositoryId))
        {
            throw new ReviewValidationException("Resolve the hosted identity in the checkout's registered workspace before opening an issue from this assignment.");
        }

        string origin = await origins.GetOriginAsync(checkout.CheckoutPath, cancellationToken);
        IssueTargetDto observed = pinWriter is not null
            ? await issues.ResolveTargetAsync(origin, cancellationToken)
            : await issues.GetTargetAsync(origin, RequirePinnedIdentity(registration), cancellationToken);
        if (expectedRepositoryId is not null && expectedVisibility is { } retryVisibility)
        {
            // A retry can restore its own pin. A changed origin or audience must leave the checkout unlinked.
            VerifyRetryTarget(observed, expectedRepositoryId, retryVisibility);
        }

        if (pinWriter is not null)
        {
            try
            {
                if (!pinWriter.TryPin(workspaceId, checkout.RepositoryId, observed.Repository, observed.WebUrl, cancellationToken))
                {
                    throw new ReviewValidationException("The workspace repository changed. Reload before opening an issue.");
                }
            }
            catch (WorkspaceStorageException error)
            {
                throw new ReviewStorageException(
                    error.OutcomeUnknown ? ReviewStorageFailure.OutcomeUnknown : ReviewStorageFailure.Unavailable,
                    error.OutcomeUnknown
                        ? $"The hosted identity pin for workspace {workspaceId} and repository {checkout.RepositoryId} could not be confirmed. Reload the issue target before opening an issue."
                        : error.Message, error);
            }
        }

        return new FindingIssueTarget(observed.WebUrl.AbsolutePath.Trim('/'), observed.WebUrl, observed.Visibility, observed.AcceptsIssues,
            observed.Repository.NativeRepositoryId);
    }

    private static void VerifyRetryTarget(IssueTargetDto observed, string expectedRepositoryId, RepositoryVisibility expectedVisibility)
    {
        if (!string.Equals(observed.Repository.NativeRepositoryId, expectedRepositoryId, StringComparison.Ordinal))
        {
            throw new ReviewValidationException("Repository changed since this attempt.");
        }

        if (!observed.AcceptsIssues)
        {
            throw new ReviewValidationException("This repository does not accept issues.");
        }

        if (observed.Visibility != expectedVisibility)
        {
            throw new ReviewValidationException("Repository visibility changed since this attempt.");
        }
    }

    /// <inheritdoc />
    public async Task<FindingIssueReceipt> OpenAsync(OpenFindingIssue command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        cancellationToken.ThrowIfCancellationRequested();
        FindingId findingId = Validate(command);
        FindingPublicationTarget target = await targets.FindTargetAsync(command.WorkspaceId, findingId, cancellationToken)
            ?? throw new ReviewNotFoundException("The Finding is unavailable in this workspace.");
        RepositoryCheckout checkout = FindCheckout(command.WorkspaceId, target, cancellationToken);
        var destination = new IssueDestination(checkout, RequirePinnedIdentity(FindRegistration(checkout, cancellationToken)));
        if (!string.Equals(command.ConfirmedRepositoryId, destination.Repository.NativeRepositoryId, StringComparison.Ordinal))
        {
            throw new ReviewValidationException("The repository has changed since this issue was prepared.");
        }

        FindingIssueReceipt? retained = await publications.FindReplayAsync(command, destination.Repository, cancellationToken);
        if (retained is not null)
        {
            return retained;
        }

        _ = target.SelectRevision(command.RevisionId);
        string origin = await origins.GetOriginAsync(destination.Checkout.CheckoutPath, cancellationToken);
        IssueTargetDto verified = await issues.GetTargetAsync(origin, destination.Repository, cancellationToken);
        using IDisposable? scope = PublicationActivity.Acquire(activity, command.WorkspaceId);
        FindingIssueClaim claim = await publications.ClaimAsync(command, destination.Repository, cancellationToken, verified.WebUrl);
        if (!claim.Dispatch)
        {
            return claim.Receipt;
        }

        FindingIssueReceipt outcome = await DispatchAsync(command, claim.Receipt, destination, origin, cancellationToken);
        // An acknowledged write must survive caller cancellation, including a closed dialog.
        using var completion = new CancellationTokenSource(s_completionBudget);
        try
        {
            return await publications.CompleteAsync(outcome, completion.Token);
        }
        catch (Exception error) when (error is ReviewStorageException { Failure: ReviewStorageFailure.Unavailable }
            or OperationCanceledException)
        {
            // Failure to record the result cannot undo a write already sent to GitHub.
            throw new ReviewStorageException(ReviewStorageFailure.OutcomeUnknown, UncertainMessage, error);
        }
    }

    private async Task<FindingIssueReceipt> DispatchAsync(OpenFindingIssue command, FindingIssueReceipt claimed,
        IssueDestination destination, string origin, CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var draft = new IssueDraftDto(command.Title, command.Body);
            IssueReferenceDto opened = await issues.CreateAsync(origin, destination.Repository, command.ConfirmedVisibility, draft, cancellationToken);
            if (opened.Repository != destination.Repository || opened.Number <= 0 || string.IsNullOrWhiteSpace(opened.IssueId)
                || opened.WebUrl is not { IsAbsoluteUri: true })
            {
                // The provider accepted the issue, so a receipt that names something else leaves an issue behind.
                throw new PullRequestAccessException("The provider did not return a valid issue receipt.", PullRequestFailureKind.InvalidResponse)
                {
                    WriteMayHaveCompleted = true
                };
            }

            return claimed with { Status = FindingIssueStatus.Opened, Issue = opened, Message = null, OpenedAt = clock.GetUtcNow() };
        }
        catch (PullRequestAccessException error)
        {
            // The failure says itself whether the provider may have applied the write. Its kind cannot.
            bool uncertain = error.WriteMayHaveCompleted;
            return claimed with
            {
                Status = uncertain ? FindingIssueStatus.Uncertain : FindingIssueStatus.Rejected,
                Message = uncertain ? UncertainMessage : error.Message
            };
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or HttpRequestException)
        {
            return claimed with
            {
                Status = FindingIssueStatus.Rejected,
                Message = "Could not reach the repository. The issue was not sent."
            };
        }
    }

    /// <summary>
    /// Finds where the issue goes: the checkout that leads to the provider, and the provider identity that
    /// the provider must confirm. Unlike a comment, an issue has no retained pull request to take it from.
    /// </summary>
    private RepositoryCheckout FindCheckout(Guid workspaceId, FindingPublicationTarget target, CancellationToken cancellationToken) =>
        assignments.ListReviewCheckouts(workspaceId, cancellationToken: cancellationToken)
            .SingleOrDefault(row => row.RepositoryId == target.RepositoryId)
            ?? throw new ReviewValidationException("The repository is not registered in this workspace.");

    private RepositoryRegistration FindRegistration(RepositoryCheckout checkout, CancellationToken cancellationToken) =>
        catalog.FindReviewRepository(checkout, cancellationToken)
            ?? throw new ReviewValidationException("The repository is not registered in this workspace.");

    private static ProviderRepositoryDto RequirePinnedIdentity(RepositoryRegistration registration) =>
        RepositoryAdmission.SingleHostedIdentity(registration)
        ?? throw new ReviewValidationException(
            "This repository has no single resolved provider identity. Resolve its hosted repository before opening an issue.");

    private static FindingId Validate(OpenFindingIssue command)
    {
        if (command.WorkspaceId == Guid.Empty || command.OperationKey == Guid.Empty)
        {
            throw new ReviewValidationException("A workspace and an issue operation key are required.");
        }

        if (string.IsNullOrWhiteSpace(command.FindingId) || string.IsNullOrWhiteSpace(command.RevisionId))
        {
            throw new ReviewValidationException("A Finding and one of its revisions are required.");
        }

        if (string.IsNullOrWhiteSpace(command.Title) || string.IsNullOrWhiteSpace(command.Body))
        {
            throw new ReviewValidationException("An issue needs a title and a text.");
        }

        if (command.Title.Any(char.IsControl))
        {
            throw new ReviewValidationException("An issue title is one line without control characters.");
        }

        if (command.Title.Length > MaximumTitleLength)
        {
            throw new ReviewValidationException($"An issue title must contain at most {MaximumTitleLength} characters.");
        }

        if (command.Body.Length > MaximumBodyLength)
        {
            throw new ReviewValidationException($"An issue text must contain at most {MaximumBodyLength} characters.");
        }

        if (!Enum.IsDefined(command.ConfirmedVisibility))
        {
            throw new ReviewValidationException("Confirm the visibility of the repository as it was shown.");
        }

        if (string.IsNullOrWhiteSpace(command.ConfirmedRepositoryId))
        {
            throw new ReviewValidationException("Confirm the repository as it was shown.");
        }

        return new FindingId(command.FindingId);
    }

    private sealed record IssueDestination(RepositoryCheckout Checkout, ProviderRepositoryDto Repository);
}
