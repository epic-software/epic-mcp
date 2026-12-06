using Epic.Workspace.Contracts;
using Epic.Workspace.Data.Sql.RowMappers;
using Epic.Workspace.Data.Sql.Rows;
using Epic.Workspace.Data.Sql.Stores;
using Epic.Workspace.Domain;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Retains the bindings of external chats and projects to workspaces in SQLite.
/// </summary>
/// <remarks>
/// An explicit link and the first project default it may initialize are committed together, under the
/// writer lock. Bindings to workspaces outside the operator's limit are not returned, replaced or removed.
/// Instances hold no mutable state and are safe for concurrent calls.
/// </remarks>
/// <param name="unitOfWork">Runs each operation with its own context.</param>
/// <param name="access">The operator's workspace limit.</param>
internal sealed class SqliteWorkspaceContextStorageService(WorkspaceUnitOfWork unitOfWork, WorkspaceAccess access) : IWorkspaceContextStorageService
{
    /// <inheritdoc />
    public WorkspaceContextBinding[] Read(Guid organizationId, WorkspaceContextReference[] references, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (references.Length == 0)
        {
            return [];
        }

        return unitOfWork.ReadWithStorageOutcome(
            db => new ContextBindingStore(db).List(organizationId, references)
                .Where(row => access.Allows(row.WorkspaceId))
                .Select(ContextBindingRowMapper.ToBinding)
                .ToArray(),
            cancellationToken);
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException">
    /// The project default does not belong to the link, the workspace is outside the operator's limit, or
    /// the context is already bound to a workspace outside that limit.
    /// </exception>
    public void Link(WorkspaceContextBinding binding, WorkspaceContextBinding? projectDefault, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (projectDefault is not null && (binding.Reference.Scope != "thread" || projectDefault.Reference.Scope != "project"
            || projectDefault.OrganizationId != binding.OrganizationId || projectDefault.WorkspaceId != binding.WorkspaceId
            || projectDefault.Reference.Authority != binding.Reference.Authority))
        {
            throw new ArgumentException("A chat link can initialize only its own project default.", nameof(projectDefault));
        }

        if (!access.Allows(binding.WorkspaceId))
        {
            throw new ArgumentException("The workspace is not available to this Epic host.", nameof(binding));
        }

        using WorkspaceDbContext db = unitOfWork.BeginWrite(cancellationToken);
        var bindings = new ContextBindingStore(db);
        Stage(bindings, binding, replace: true);
        if (projectDefault is not null)
        {
            Stage(bindings, projectDefault, replace: false);
        }

        WorkspaceUnitOfWork.SaveAndCommit(db, cancellationToken);
    }

    /// <inheritdoc />
    /// <exception cref="ArgumentException">The context is bound to a workspace outside the operator's limit.</exception>
    public void Unlink(Guid organizationId, WorkspaceContextReference reference, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using WorkspaceDbContext db = unitOfWork.BeginWrite(cancellationToken);
        var bindings = new ContextBindingStore(db);
        WorkspaceContextBindingRow? retained = bindings.Find(organizationId, reference);
        if (retained is null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return;
        }

        RequireAccess(retained);
        bindings.Remove(retained);
        WorkspaceUnitOfWork.SaveAndCommit(db, cancellationToken);
    }

    // Adds the binding of a context that has none. A retained binding is replaced only when the caller asked for this context itself.
    private void Stage(ContextBindingStore bindings, WorkspaceContextBinding candidate, bool replace)
    {
        WorkspaceContextBindingRow? retained = bindings.Find(candidate.OrganizationId, candidate.Reference);
        if (retained is null)
        {
            bindings.Add(candidate);
        }
        else if (replace)
        {
            RequireAccess(retained);
            retained.WorkspaceId = candidate.WorkspaceId;
        }
    }

    private void RequireAccess(WorkspaceContextBindingRow retained)
    {
        if (!access.Allows(retained.WorkspaceId))
        {
            // The retained row is not an argument of the caller, so the exception names no parameter.
            throw new ArgumentException("The existing workspace binding is not available to this Epic host.");
        }
    }
}
