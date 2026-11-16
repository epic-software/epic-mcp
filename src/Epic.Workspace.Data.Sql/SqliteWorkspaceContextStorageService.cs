using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Domain;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Epic.Workspace.Data.Sql;

/// <summary>
/// Serializes explicit links with first-project-default admission in one owner transaction.
/// </summary>
/// <param name="databasePath">The deployed SQLite database path.</param>
/// <param name="access">The operator's workspace limit. Bindings to other workspaces are not returned or created.</param>
internal sealed class SqliteWorkspaceContextStorageService(string databasePath, WorkspaceAccess access) : IWorkspaceContextStorageService
{
    /// <inheritdoc />
    public WorkspaceContextBinding[] Read(Guid organizationId, WorkspaceContextReference[] references, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (references.Length == 0)
        {
            return [];
        }
        using var db = WorkspaceDbContext.Create(databasePath, SqliteOpenMode.ReadOnly);
        var organization = organizationId.ToString("D");
        var authorities = references.Select(reference => reference.Authority).Distinct(StringComparer.Ordinal).ToArray();
        var ids = references.Select(reference => reference.ExternalId).Distinct(StringComparer.Ordinal).ToArray();
        WorkspaceContextBindingRow[] rows = db.Set<WorkspaceContextBindingRow>().AsNoTracking()
            .Where(row => row.OrganizationId == organization && authorities.Contains(row.Authority) && ids.Contains(row.ExternalId)).ToArray();
        cancellationToken.ThrowIfCancellationRequested();
        return rows.Select(row => new WorkspaceContextBinding(organizationId, Guid.Parse(row.WorkspaceId),
                new(row.Authority, row.Scope, row.ExternalId)))
            .Where(binding => references.Contains(binding.Reference) && access.Allows(binding.WorkspaceId)).ToArray();
    }

    /// <inheritdoc />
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
        using var db = WorkspaceDbContext.Create(databasePath);
        using IDbContextTransaction transaction = db.Database.BeginTransaction();
        Stage(binding, onlyIfMissing: false);
        if (projectDefault is not null)
        {
            Stage(projectDefault, onlyIfMissing: true);
        }
        cancellationToken.ThrowIfCancellationRequested();
        db.SaveChanges();
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();

        void Stage(WorkspaceContextBinding candidate, bool onlyIfMissing)
        {
            var organization = candidate.OrganizationId.ToString("D");
            WorkspaceContextReference reference = candidate.Reference;
            WorkspaceContextBindingRow? retained = db.Set<WorkspaceContextBindingRow>().SingleOrDefault(row => row.OrganizationId == organization
                && row.Authority == reference.Authority && row.Scope == reference.Scope && row.ExternalId == reference.ExternalId);
            var workspace = candidate.WorkspaceId.ToString("D");
            if (retained is null)
            {
                db.Add(new WorkspaceContextBindingRow(organization, reference.Authority, reference.Scope, reference.ExternalId, workspace));
            }
            else if (!onlyIfMissing)
            {
                RequireAccess(retained);
                db.Entry(retained).Property(row => row.WorkspaceId).CurrentValue = workspace;
            }
        }
    }

    /// <inheritdoc />
    public void Unlink(Guid organizationId, WorkspaceContextReference reference, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var db = WorkspaceDbContext.Create(databasePath);
        using IDbContextTransaction transaction = db.Database.BeginTransaction();
        var organization = organizationId.ToString("D");
        WorkspaceContextBindingRow? row = db.Set<WorkspaceContextBindingRow>().SingleOrDefault(row => row.OrganizationId == organization
            && row.Authority == reference.Authority && row.Scope == reference.Scope && row.ExternalId == reference.ExternalId);
        if (row is not null)
        {
            RequireAccess(row);
            db.Remove(row);
            db.SaveChanges();
        }
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }

    private void RequireAccess(WorkspaceContextBindingRow binding)
    {
        if (!access.Allows(Guid.Parse(binding.WorkspaceId)))
        {
            throw new ArgumentException("The existing workspace binding is not available to this Epic host.", nameof(binding));
        }
    }
}
