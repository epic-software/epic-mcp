using Epic.Reviews.Contracts;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Owns the registration policy of Flags: workspace membership, repository scope, replay and time.
/// </summary>
/// <remarks>Storage keeps the transaction open while this class decides. Instances are safe for concurrent calls.</remarks>
/// <param name="storage">Retains Flags as domain state.</param>
/// <param name="catalog">Resolves the repositories of a workspace.</param>
/// <param name="clock">Supplies the raising time of a new Flag.</param>
public sealed class FlagRegistrationService(IFlagRegistrationStorageService storage, IWorkspaceCatalogQueryService catalog, TimeProvider clock)
    : IFlagRegistrationService
{
    /// <inheritdoc />
    public async Task<RegisteredFlag> RegisterAsync(RegisterFlag request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        RepositoryCheckout checkout = catalog.ListRepositories(request.WorkspaceId, cancellationToken: cancellationToken)
            .SingleOrDefault(row => row.RepositoryId == request.RepositoryId)
            ?? throw new ReviewValidationException("Choose a repository registered in the selected workspace.");
        Flag flag = request.Raise(checkout.ShortName ?? checkout.RepositoryName, clock.GetUtcNow());
        await using IFlagWriteTransaction transaction = await storage.BeginAsync(flag.Id, cancellationToken);
        if (transaction.Retained is { } retained)
        {
            // A retry cannot establish source provenance that the original registration never recorded.
            bool same = retained.RepositoryId == request.RepositoryId
                && retained.Flag.Owner == flag.Owner
                && retained.Flag.RaisedBy == flag.RaisedBy
                && (retained.Flag.Source is null || retained.Flag.Source == flag.Source)
                && retained.Flag.DraftContentRevision.HasSameContent(flag.DraftContentRevision);
            return same
                ? Receipt(retained.Flag, retained.DisplayNumber)
                : throw new ReviewConflictException("This Flag ID already belongs to a different registration.");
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

    private static RegisteredFlag Receipt(Flag flag, long displayNumber) => new(
        Id: flag.Id.Value,
        DisplayId: ReviewDisplayIds.Flag(displayNumber),
        Status: flag.State.ToString(),
        Title: flag.DraftContentRevision.Content.Title,
        Severity: flag.DraftContentRevision.Content.Severity.DisplayValue,
        RevisionId: flag.DraftContentRevisionId.RevisionId.Value);
}
