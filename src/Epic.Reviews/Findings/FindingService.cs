using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Domain;
using Epic.Workspace.Contracts;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Findings;

/// <summary>
/// Owns the registration policy of Findings: admission, replay, identity and time.
/// </summary>
/// <remarks>Storage keeps the transaction open while this class decides. Instances are safe for concurrent calls.</remarks>
/// <param name="storage">Retains and reads Findings as domain state.</param>
/// <param name="catalog">Resolves the catalog registration of a repository.</param>
/// <param name="clock">Supplies the creation time of a new Finding.</param>
public sealed class FindingService(IFindingStorageService storage, IWorkspaceCatalogQueryService catalog, TimeProvider clock) : IFindingService
{
    /// <inheritdoc />
    public async ValueTask<FindingResponse> RegisterAsync(RegisterFindingRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        FindingRegistration registration = FindingRequestMapper.Admit(request);
        byte[] fingerprint = RegistrationFingerprint.ForFinding(registration);
        string operationKey = registration.OperationKey.Value;
        await using IFindingRegistrationTransaction transaction =
            await storage.BeginRegistrationAsync(registration.OperationKey, registration.RepositoryId, cancellationToken);
        if (transaction.Retained is { } retained)
        {
            return Replay(retained, registration, fingerprint, operationKey);
        }

        Admit(registration, cancellationToken);
        var identity = new FindingId(Guid.NewGuid().ToString("N"));
        var finding = DomainFinding.CreateDirect(identity, registration.Owner, registration.Revision, clock.GetUtcNow());
        await transaction.CommitAsync(finding, fingerprint, registration.PullRequest, cancellationToken);
        return FindingResponseMapper.Summary(finding, operationKey, registration.Revision);
    }

    /// <inheritdoc />
    public async ValueTask<FindingResponse> GetAsync(string id, CancellationToken cancellationToken)
    {
        _ = ReviewAdmission.Admit(() => new FindingId(id));
        RetainedFinding retained = await storage.FindAsync(id, cancellationToken)
            ?? throw new ReviewNotFoundException($"Finding '{id}' does not exist.");
        return FindingResponseMapper.Detail(retained);
    }

    /// <inheritdoc />
    public async ValueTask<IReadOnlyList<FindingResponse>> QueryAsync(string? text, CancellationToken cancellationToken)
    {
        IReadOnlyList<FindingListing> listings = await storage.QueryAsync(text, cancellationToken);
        return listings.Select(FindingResponseMapper.Summary).ToArray();
    }

    private static FindingResponse Replay(RetainedRegistration retained, FindingRegistration registration, byte[] fingerprint, string operationKey)
    {
        if (!retained.Fingerprint.Span.SequenceEqual(fingerprint))
        {
            throw new ReviewConflictException("Operation key already belongs to different Finding content.");
        }

        DomainFinding finding = retained.Finding;
        bool matches = finding.InitialContentRevision.Reference == registration.Revision.Reference
            && finding.InitialContentRevision.HasSameContent(registration.Revision)
            && finding.Owner == registration.Owner;
        if (!matches)
        {
            // Equal fingerprints over different retained facts mean the stored receipt no longer describes its Finding.
            throw new ReviewStorageException(ReviewStorageFailure.Unavailable,
                "The review store is unavailable or contains invalid data.",
                new InvalidDataException("Registration receipt does not match the retained Finding."));
        }

        return FindingResponseMapper.Summary(finding, operationKey, finding.InitialContentRevision);
    }

    private void Admit(FindingRegistration registration, CancellationToken cancellationToken)
    {
        // The Findings table keeps no foreign key into the Workspace tables, so admission needs the catalog.
        RepositoryRegistration repository = catalog.FindReviewRepository(registration.RepositoryId, cancellationToken)
            ?? throw new ReviewValidationException("Choose a repository registered in an Epic workspace.");
        if (registration.PullRequest is { } pullRequest && !RepositoryAdmission.Admits(repository, pullRequest))
        {
            throw new ReviewValidationException("The pull request target does not match this repository.");
        }
    }
}
