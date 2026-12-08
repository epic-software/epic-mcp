using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;

namespace Epic.Workspace;

/// <summary>
/// Resolves chat overrides before project defaults without recording inherited choices.
/// </summary>
public sealed class WorkspaceContextLinks(IWorkspaceContextStorageService store, IWorkspaceCatalogQueryService catalog,
    IWorkspaceRecentSelectionStorageService recent)
{
    /// <summary>
    /// Preserves inheritance by reading without creating a chat binding.
    /// </summary>
    /// <param name="context">Host-supplied stable identities, or null when unavailable.</param>
    /// <param name="cancellationToken">Cancels context resolution.</param>
    /// <returns>The chat override, project default, or an unlinked selection.</returns>
    public WorkspaceContextSelection Resolve(WorkspaceContextInput? context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (context is null)
        {
            return new(null, null, null);
        }
        WorkspaceContextReference[] references = References(context);
        WorkspaceContextBinding[] bindings = store.Read(WorkspaceCatalogScope.OrganizationId, references, cancellationToken);
        WorkspaceContextBinding? selected = references.Select(reference => bindings.SingleOrDefault(binding => binding.Reference == reference))
            .FirstOrDefault(binding => binding is not null);
        return new(selected?.WorkspaceId, selected?.Reference.Scope, context);
    }

    /// <summary>
    /// Retains the workspace the person selected as the fallback of later launches on the same host account.
    /// </summary>
    /// <param name="workspaceId">An existing workspace in this installation.</param>
    /// <param name="context">Stable identities of the current context, or null when the host supplies none.</param>
    /// <param name="cancellationToken">Cancels validation and persistence.</param>
    /// <remarks>
    /// A supplied context passes the admission of a link, so nothing is retained under an identity that no
    /// launch resolves. Without a context the selection is retained for the installation. No binding changes.
    /// </remarks>
    /// <exception cref="WorkspaceSetupException">The context has no thread or project, or the workspace is not registered.</exception>
    /// <exception cref="WorkspaceRuleException">The context holds an identifier the domain does not admit.</exception>
    /// <exception cref="WorkspaceStorageException">The selection cannot be saved.</exception>
    public void Remember(Guid workspaceId, WorkspaceContextInput? context, CancellationToken cancellationToken)
    {
        string? authority = context is null ? null : References(context)[0].Authority;
        RequireRegistered(workspaceId, cancellationToken);
        recent.Save(WorkspaceCatalogScope.OrganizationId, authority, workspaceId, cancellationToken);
    }

    /// <summary>
    /// Initializes the first project default while preserving defaults when later chats make exceptions.
    /// </summary>
    /// <param name="workspaceId">An existing workspace in this installation.</param>
    /// <param name="context">Stable external thread and project identities.</param>
    /// <param name="scope">Thread for an override, or project to explicitly change the default.</param>
    /// <param name="cancellationToken">Cancels validation and persistence.</param>
    /// <returns>The current context selection after the link commits.</returns>
    public WorkspaceContextSelection Link(Guid workspaceId, WorkspaceContextInput context, string scope, CancellationToken cancellationToken)
    {
        WorkspaceContextReference[] references = References(context);
        WorkspaceContextReference reference = references.SingleOrDefault(item => item.Scope == scope)
            ?? throw new WorkspaceSetupException("The selected scope requires its external identifier.");
        RequireRegistered(workspaceId, cancellationToken);
        var binding = new WorkspaceContextBinding(WorkspaceCatalogScope.OrganizationId, workspaceId, reference);
        WorkspaceContextReference? project = scope == "thread" ? references.SingleOrDefault(item => item.Scope == "project") : null;
        store.Link(binding, project is null ? null : new(binding.OrganizationId, workspaceId, project), cancellationToken);
        return Resolve(context, CancellationToken.None);
    }

    /// <summary>
    /// Lets a chat inherit again without changing its project's default.
    /// </summary>
    /// <param name="context">Stable external identities for the current context.</param>
    /// <param name="scope">The exact thread or project binding to remove.</param>
    /// <param name="cancellationToken">Cancels the unlink operation.</param>
    /// <returns>The remaining override or inherited default.</returns>
    public WorkspaceContextSelection Unlink(WorkspaceContextInput context, string scope, CancellationToken cancellationToken)
    {
        WorkspaceContextReference reference = References(context).SingleOrDefault(item => item.Scope == scope)
            ?? throw new WorkspaceSetupException("The selected scope requires its external identifier.");
        store.Unlink(WorkspaceCatalogScope.OrganizationId, reference, cancellationToken);
        return Resolve(context, CancellationToken.None);
    }

    private void RequireRegistered(Guid workspaceId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        WorkspaceSummary? workspace;
        try
        {
            workspace = catalog.FindWorkspace(workspaceId, cancellationToken);
        }
        catch (WorkspaceStorageException error) when (error.ReadFailure)
        {
            // This read is part of admission. A failure means the write could not have happened.
            throw new WorkspaceStorageException(false, error.InnerException ?? error);
        }
        if (workspace?.OrganizationId != WorkspaceCatalogScope.OrganizationId)
        {
            throw new WorkspaceSetupException("The workspace is not registered in this installation.");
        }
    }

    /// <summary>
    /// Applies the same identity validation to launch and binding operations.
    /// </summary>
    internal static WorkspaceContextReference[] References(WorkspaceContextInput context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var references = new List<WorkspaceContextReference>();
        if (context.ThreadId is not null)
        {
            references.Add(new(context.Authority, "thread", context.ThreadId));
        }
        if (context.ProjectId is not null)
        {
            references.Add(new(context.Authority, "project", context.ProjectId));
        }
        if (references.Count == 0)
        {
            throw new WorkspaceSetupException("Provide a stable thread or project identifier.");
        }
        return references.ToArray();
    }
}

/// <summary>
/// Carries stable identities from a host adapter without introducing provider-specific domain types.
/// </summary>
/// <param name="Authority">The provider and account namespace.</param>
/// <param name="ThreadId">The current chat's stable opaque identity, when available.</param>
/// <param name="ProjectId">The containing project's stable opaque identity, when available.</param>
public sealed record WorkspaceContextInput(string Authority, string? ThreadId = null, string? ProjectId = null);

/// <summary>
/// Explains whether an opened workspace came from an override or an inherited default.
/// </summary>
/// <param name="WorkspaceId">The selected workspace, or null when nothing selects one.</param>
/// <param name="Source">Thread or project for a link, or null when there is no binding.</param>
/// <param name="Context">The stable context needed for a later explicit choice.</param>
public sealed record WorkspaceContextSelection(Guid? WorkspaceId, string? Source, WorkspaceContextInput? Context);
