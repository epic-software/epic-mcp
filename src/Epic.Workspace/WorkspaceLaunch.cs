using Epic.Workspace.Contracts;

namespace Epic.Workspace;

/// <summary>
/// Resolves the workspace a launch can open without changing a binding or remembering a selection.
/// </summary>
public sealed class WorkspaceLaunch(WorkspaceContextLinks links, IWorkspaceRecentSelectionStorageService recent, WorkspaceRegistration registration)
{
    /// <summary>
    /// Reads the preference before taking the catalog snapshot so a newly linked workspace is included in the entry.
    /// </summary>
    public (WorkspaceEntry Entry, WorkspaceLaunchSelection Selection) ReadEntry(Guid? requested, WorkspaceContextInput? context,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (requested is not null && context is not null)
        {
            WorkspaceContextLinks.References(context);
        }
        WorkspaceLaunchSelection.Selected? preferred = ReadPreference(requested, context, cancellationToken);
        WorkspaceEntry entry = registration.Entry(cancellationToken: cancellationToken);
        WorkspaceLaunchSelection selection = Complete(preferred, context?.Authority, entry.Workspaces.Select(workspace => workspace.Id).ToArray(), cancellationToken);
        RegisteredWorkspace? workspace = selection is WorkspaceLaunchSelection.Selected selected
            ? entry.Workspaces.Single(item => item.Id == selected.WorkspaceId) : null;
        return (entry with { Workspace = workspace }, selection);
    }

    /// <summary>
    /// Honors deliberate and inherited choices before considering an implicit or recent workspace.
    /// </summary>
    /// <param name="requested">The workspace named for this opening.</param>
    /// <param name="context">Stable host identities, when available.</param>
    /// <param name="available">The access-filtered workspace IDs, or null when the view has no catalog.</param>
    /// <param name="cancellationToken">Cancels resolution and its storage reads.</param>
    public WorkspaceLaunchSelection Resolve(Guid? requested, WorkspaceContextInput? context, IReadOnlyList<Guid>? available,
        CancellationToken cancellationToken) => Complete(ReadPreference(requested, context, cancellationToken), context?.Authority, available, cancellationToken);

    private WorkspaceLaunchSelection.Selected? ReadPreference(Guid? requested, WorkspaceContextInput? context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (requested is { } explicitId)
        {
            return new(explicitId, WorkspaceLaunchSource.Explicit);
        }

        WorkspaceContextSelection binding = links.Resolve(context, cancellationToken);
        if (binding.WorkspaceId is { } linked)
        {
            WorkspaceLaunchSource source = binding.Source == "thread"
                ? WorkspaceLaunchSource.Thread : WorkspaceLaunchSource.Project;
            return new(linked, source);
        }
        return null;
    }

    private WorkspaceLaunchSelection Complete(WorkspaceLaunchSelection.Selected? preferred, string? authority,
        IReadOnlyList<Guid>? available, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (preferred is not null)
        {
            return available is null || available.Contains(preferred.WorkspaceId)
                ? preferred : new WorkspaceLaunchSelection.Unavailable(preferred.WorkspaceId, preferred.Source);
        }

        if (available is { Count: 1 })
        {
            return new WorkspaceLaunchSelection.Selected(available[0], WorkspaceLaunchSource.Sole);
        }

        if (available is { Count: > 1 })
        {
            try
            {
                Guid? remembered = recent.Read(WorkspaceCatalogScope.OrganizationId, authority, cancellationToken);
                if (remembered is { } id && available.Contains(id))
                {
                    return new WorkspaceLaunchSelection.Selected(id, WorkspaceLaunchSource.Recent);
                }
            }
            catch (WorkspaceStorageException error)
            {
                return new WorkspaceLaunchSelection.Unselected(error);
            }
        }

        return new WorkspaceLaunchSelection.Unselected();
    }
}

/// <summary>
/// Gives all launch views the same explanation for a workspace choice.
/// </summary>
public enum WorkspaceLaunchSource
{
    /// <summary>
    /// The caller named the workspace for this opening.
    /// </summary>
    Explicit,

    /// <summary>
    /// The chat is linked to the workspace.
    /// </summary>
    Thread,

    /// <summary>
    /// The chat inherits the project's default.
    /// </summary>
    Project,

    /// <summary>
    /// The workspace was restored from the host account's last choice.
    /// </summary>
    Recent,

    /// <summary>
    /// The catalog offers only one workspace.
    /// </summary>
    Sole
}

/// <summary>
/// Preserves a requested or linked workspace even when the catalog cannot open it.
/// </summary>
public closed record class WorkspaceLaunchSelection
{
    private WorkspaceLaunchSelection() { }

    /// <summary>
    /// Carries the workspace that the view should open and the reason it was chosen.
    /// </summary>
    public sealed record Selected(Guid WorkspaceId, WorkspaceLaunchSource Source) : WorkspaceLaunchSelection;

    /// <summary>
    /// Gives launch adapters a diagnostic when an optional recent selection could not be read.
    /// </summary>
    public sealed record Unselected(WorkspaceStorageException? RecentReadFailure = null) : WorkspaceLaunchSelection;

    /// <summary>
    /// Preserves a deliberate or inherited choice that is outside the accessible catalog.
    /// </summary>
    public sealed record Unavailable(Guid WorkspaceId, WorkspaceLaunchSource Source) : WorkspaceLaunchSelection;
}
