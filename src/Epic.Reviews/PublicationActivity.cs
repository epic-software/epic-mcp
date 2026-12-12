using Epic.Reviews.Contracts;
using Epic.Workspace.Contracts;

namespace Epic.Reviews;

/// <summary>
/// Classifies workspace exclusion before a publication can acquire its durable claim.
/// </summary>
internal static class PublicationActivity
{
    /// <summary>
    /// Holds the requested workspace across claim, provider dispatch, and receipt settlement.
    /// </summary>
    internal static IDisposable? Acquire(IWorkspaceActivity? activity, Guid workspaceId)
    {
        try
        {
            return activity?.Acquire(workspaceId);
        }
        catch (WorkspaceActivityBusyException)
        {
            throw new ReviewConflictException("Workspace deletion or recovery is running. Try again when it finishes.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ReviewStorageException(ReviewStorageFailure.Unavailable, "Epic could not coordinate publication with workspace deletion.", error);
        }
    }
}
