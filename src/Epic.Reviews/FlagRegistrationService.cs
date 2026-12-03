using Epic.Reviews.Contracts;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Owns the registration policy of Flags: workspace membership, repository scope, replay and time.
/// </summary>
/// <remarks>Provider reads finish before the writer lock is acquired. Instances are safe for concurrent calls.</remarks>
/// <param name="storage">Retains Flags as domain state.</param>
/// <param name="catalog">Resolves the repositories of a workspace.</param>
/// <param name="clock">Supplies the raising time and measures the budget for hosted verification.</param>
/// <param name="hostedCommits">Verifies checkout provenance when hosted reads are composed.</param>
public sealed class FlagRegistrationService(IFlagRegistrationStorageService storage, IWorkspaceCatalogQueryService catalog, TimeProvider clock,
    IWorkspaceHostedCommitVerifier? hostedCommits = null)
    : IFlagRegistrationService
{
    private static readonly TimeSpan s_hostedVerificationBudget = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Raises a Flag with hosted provenance when verification finishes within budget, or replays its committed registration without contacting the provider.
    /// </summary>
    /// <exception cref="OperationCanceledException">The caller canceled the registration.</exception>
    /// <exception cref="ReviewValidationException">The request or workspace repository is inadmissible.</exception>
    /// <exception cref="ReviewConflictException">The flag ID belongs to another request or the checkout resolves to a different hosted repository.</exception>
    /// <exception cref="InvalidOperationException">The hosted verifier reports a different commit than requested.</exception>
    public async Task<RegisteredFlag> RegisterAsync(RegisterFlag request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RepositoryCheckout checkout = catalog.ListRepositories(request.WorkspaceId, cancellationToken: cancellationToken)
            .SingleOrDefault(row => row.RepositoryId == request.RepositoryId)
            ?? throw new ReviewValidationException("Choose a repository registered in the selected workspace.");
        Flag flag = request.Raise(checkout.ShortName ?? checkout.RepositoryName, clock.GetUtcNow());
        HostedCommitVerification? verification = null;
        if (hostedCommits is not null)
        {
            if (await storage.FindAsync(flag.Id, cancellationToken) is { } committed)
            {
                return Replay(committed, request.RepositoryId, flag);
            }

            verification = await VerifyWithinBudgetAsync(hostedCommits, request, flag.Source!.Commit, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        await using IFlagWriteTransaction transaction = await storage.BeginAsync(flag.Id, cancellationToken);
        if (transaction.Retained is { } retained)
        {
            return Replay(retained, request.RepositoryId, flag);
        }

        if (verification?.Status == HostedCommitStatus.IdentityMismatch)
        {
            throw new ReviewConflictException("The checkout origin resolves to a different hosted repository than the one linked in Workspace.");
        }

        if (verification?.Source is { } observed)
        {
            FlagSource source = flag.Source!;
            if (observed.Commit != source.Commit)
            {
                throw new InvalidOperationException("Hosted verification returned a different commit.");
            }

            var hosted = new FlagHostedRepository(observed.Repository.Provider, observed.Repository.Organization,
                observed.Repository.NativeRepositoryId, observed.ServiceUrl);
            flag = Flag.Raise(flag.Id, flag.Owner, flag.DraftContentRevision, flag.RaisedAt, flag.RaisedBy,
                new FlagSource(source.Branch, source.Commit, hosted));
        }

        long displayNumber = await transaction.AddAsync(request.RepositoryId, flag, cancellationToken);
        return Receipt(flag, displayNumber);
    }

    /// <inheritdoc />
    public async Task<RegisteredFlag> ReviseAsync(ReviseFlag request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        FlagId identity = ReviewAdmission.Admit(() => new FlagId(request.FlagId));
        Guid[] repositories = catalog.ListRepositories(request.WorkspaceId, cancellationToken: cancellationToken)
            .Select(row => row.RepositoryId).ToArray();
        await using IFlagWriteTransaction transaction = await storage.BeginAsync(identity, cancellationToken);
        if (transaction.Retained is not { } retained || !repositories.Contains(retained.RepositoryId))
        {
            throw new FlagNotFoundException(request.FlagId);
        }

        ConcernContentRevision revision = request.ToRevision(retained.Flag.Repository.Value);
        Flag revised = Revise(retained.Flag, revision);
        if (!ReferenceEquals(revised, retained.Flag))
        {
            await transaction.ReplaceRevisionAsync(revised, cancellationToken);
        }

        return Receipt(revised, retained.DisplayNumber);
    }

    private async Task<HostedCommitVerification> VerifyWithinBudgetAsync(IWorkspaceHostedCommitVerifier verifier, RegisterFlag request,
        string commit, CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(s_hostedVerificationBudget, clock);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            return await verifier.VerifyAsync(request.WorkspaceId, request.RepositoryId, commit, budget.Token);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested || deadline.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return HostedCommitVerification.Unavailable;
        }
    }

    private static Flag Revise(Flag flag, ConcernContentRevision revision)
    {
        try
        {
            return flag.Revise(revision);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            // The aggregate refuses an edit after a verdict and a rewrite of a revision identity.
            throw new ReviewConflictException(ReviewAdmission.Describe(error), error);
        }
    }

    private static RegisteredFlag Replay(RetainedFlag retained, Guid repositoryId, Flag candidate)
    {
        Flag original = retained.Flag;
        FlagSource source = candidate.Source!;
        // The request can match the recorded commit and branch. The hosted observation belongs to the original write.
        bool matchesSource = original.Source is not { } recorded
            || (recorded.Commit == source.Commit && recorded.Branch == source.Branch);
        bool isSameRegistration = retained.RepositoryId == repositoryId
            && original.Owner == candidate.Owner
            && original.RaisedBy == candidate.RaisedBy
            && matchesSource
            && original.DraftContentRevision.HasSameContent(candidate.DraftContentRevision);
        return isSameRegistration
            ? Receipt(original, retained.DisplayNumber)
            : throw new ReviewConflictException("This Flag ID already belongs to a different registration.");
    }

    private static RegisteredFlag Receipt(Flag flag, long displayNumber) => new(
        Id: flag.Id.Value,
        DisplayId: ReviewDisplayIds.Flag(displayNumber),
        Status: flag.State.ToString(),
        Title: flag.DraftContentRevision.Content.Title,
        Severity: flag.DraftContentRevision.Content.Severity.DisplayValue,
        RevisionId: flag.DraftContentRevisionId.RevisionId.Value);
}
