using Epic.Workspace.Contracts;

namespace Epic.Workspace;

/// <summary>
/// Keeps the last workspace selection of a host account independent of its persistence adapter.
/// </summary>
public interface IWorkspaceRecentSelectionStorageService
{
    /// <summary>
    /// Reads the workspace selected most recently.
    /// </summary>
    /// <param name="organizationId">The required installation organization.</param>
    /// <param name="authority">The provider and account namespace, or null for a host that supplies no context.</param>
    /// <param name="cancellationToken">Cancels before the storage read.</param>
    /// <returns>The workspace, or null when none is retained or the retained one is outside the operator's limit.</returns>
    /// <exception cref="WorkspaceStorageException">The selection cannot be read.</exception>
    Guid? Read(Guid organizationId, string? authority, CancellationToken cancellationToken);

    /// <summary>
    /// Retains the workspace as the most recent selection and replaces the earlier one.
    /// </summary>
    /// <param name="organizationId">The required installation organization.</param>
    /// <param name="authority">The provider and account namespace, or null for a host that supplies no context.</param>
    /// <param name="workspaceId">The selected workspace of that organization.</param>
    /// <param name="cancellationToken">Cancels before the change commits.</param>
    /// <exception cref="Domain.WorkspaceRuleException">The workspace is outside the operator's limit.</exception>
    /// <exception cref="WorkspaceStorageException">
    /// The selection cannot be saved. <see cref="WorkspaceStorageException.OutcomeUnknown"/> is true only when
    /// the failure came after the commit was attempted.
    /// </exception>
    void Save(Guid organizationId, string? authority, Guid workspaceId, CancellationToken cancellationToken);
}
