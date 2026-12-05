using Epic.Reviews.Contracts;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Preserves the Reviews failure contract when a use case depends on the Workspace catalog.
/// </summary>
internal static class ReviewsWorkspaceReads
{
    /// <summary>
    /// Lists visible repository assignments with the Reviews read failure outcome.
    /// </summary>
    internal static IReadOnlyList<RepositoryCheckout> ListReviewCheckouts(this IWorkspaceRepositoryAssignments catalog,
        Guid workspaceId, Guid? organizationId = null, CancellationToken cancellationToken = default) =>
        Read(() => catalog.ListRepositories(workspaceId, organizationId, cancellationToken));

    /// <summary>
    /// Resolves a repository with the Reviews read failure outcome.
    /// </summary>
    internal static RepositoryRegistration? FindReviewRepository(this IWorkspaceCatalogQueryService catalog,
        Guid repositoryId, CancellationToken cancellationToken) =>
        Read(() => catalog.FindRepository(repositoryId, cancellationToken));

    /// <summary>
    /// Resolves metadata for an admitted assignment with the Reviews read failure outcome.
    /// </summary>
    internal static RepositoryRegistration? FindReviewRepository(this IWorkspaceCatalogQueryService catalog,
        RepositoryCheckout checkout, CancellationToken cancellationToken) =>
        Read(() => catalog.FindAssignedRepository(checkout, cancellationToken));

    private static T Read<T>(Func<T> query)
    {
        try
        {
            return query();
        }
        catch (Exception error) when (error is InvalidDataException or WorkspaceStorageException { OutcomeUnknown: false })
        {
            throw new ReviewStorageException(ReviewStorageFailure.Unavailable, "The workspace catalog is unavailable.", error);
        }
    }
}
