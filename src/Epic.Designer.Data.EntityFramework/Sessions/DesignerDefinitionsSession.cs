using Epic.Designer.Data.EntityFramework.RowMappers;
using Epic.Designer.Data.EntityFramework.Rows;
using Epic.Designer.Domain;
using Microsoft.EntityFrameworkCore;
using Model = Epic.Designer.Domain.Domain;

namespace Epic.Designer.Data.EntityFramework.Sessions;

/// <summary>
/// Serves the definitions port inside one operation context.
/// </summary>
/// <param name="db">The operation-owned context.</param>
public sealed class DesignerDefinitionsSession(DbContext db) : IDesignerDefinitionWriter
{
    /// <inheritdoc />
    public async Task<DomainDefinition[]> DomainsAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        List<DomainRow> rows = await DomainRows(workspaceId, null).ToListAsync(cancellationToken).ConfigureAwait(false);
        return rows.Select(DesignerRows.ToDomain).ToArray();
    }

    /// <summary>
    /// Selects the domains of a workspace in the order of the list, or only one of them. A link needs only its own
    /// domain while the plan holds the writer lock.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the domains.</param>
    /// <param name="domainId">The one domain to select, or null for all of them.</param>
    /// <returns>The query, for a caller that decides how it runs.</returns>
    internal IQueryable<DomainRow> DomainRows(Guid workspaceId, string? domainId) => db.Set<DomainRow>()
        .Where(row => row.WorkspaceId == workspaceId && (domainId == null || row.Id == domainId)).OrderBy(row => row.Name).ThenBy(row => row.Id);

    /// <inheritdoc />
    public async Task<Model?> DomainAsync(Guid workspaceId, string id, CancellationToken cancellationToken)
    {
        DomainRow? domain = await db.Set<DomainRow>().SingleOrDefaultAsync(row => row.WorkspaceId == workspaceId && row.Id == id, cancellationToken)
            .ConfigureAwait(false);
        if (domain is null)
        {
            return null;
        }

        List<ConceptRow> concepts = await db.Set<ConceptRow>().Where(row => row.DomainId == id).ToListAsync(cancellationToken).ConfigureAwait(false);
        List<FieldRow> fields = await db.Set<FieldRow>().Where(row => row.DomainId == id).ToListAsync(cancellationToken).ConfigureAwait(false);
        List<RelationshipRow> relationships = await db.Set<RelationshipRow>().Where(row => row.DomainId == id).ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        return Model.Restore(DesignerRows.ToDomain(domain),
            concepts.Select(row => new ConceptDefinition(row.Id, id,
                row.Name, row.Definition, row.Kind, row.Notes, row.ReviewStatus, row.Version)),
            fields.Select(row => new FieldDefinition(row.Id, id,
                row.ConceptId, row.Name, row.DataType, row.Required, row.Notes, row.Version)),
            relationships.Select(row =>
                new ConceptRelationship(id, row.SourceId, row.Role, row.TargetId, row.Kind, row.Version)));
    }

    /// <inheritdoc />
    public async Task SaveAsync(Model value, CancellationToken cancellationToken)
    {
        DomainDefinition d = value.Definition;
        await DesignerRows.PutAsync(db, new DomainRow
        {
            Id = d.Id,
            WorkspaceId = d.WorkspaceId,
            Name = d.Name,
            Purpose = d.Purpose,
            Scope = d.Scope,
            Exclusions = d.Exclusions,
            Notes = d.Notes,
            ReviewStatus = d.ReviewStatus,
            Version = d.Version
        }, [d.Id], cancellationToken).ConfigureAwait(false);
        foreach (ConceptDefinition c in value.Concepts)
        {
            await DesignerRows.PutAsync(db, new ConceptRow
            {
                Id = c.Id,
                DomainId = c.DomainId,
                Name = c.Name,
                NameKey = DesignerNameKey.Write(c.Name),
                Definition = c.Definition,
                Kind = c.Kind,
                Notes = c.Notes,
                ReviewStatus = c.ReviewStatus,
                Version = c.Version
            }, [c.Id], cancellationToken).ConfigureAwait(false);
        }

        // Restoring the aggregate tracked its rows in this context, so a row it no longer holds is found
        // among the tracked rows and the tables are not read a second time.
        var fields = value.Fields.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        db.RemoveRange(db.Set<FieldRow>().Local.Where(row => row.DomainId == d.Id && !fields.Contains(row.Id)).ToArray());
        foreach (FieldDefinition f in value.Fields)
        {
            await DesignerRows.PutAsync(db, new FieldRow
            {
                Id = f.Id,
                DomainId = f.DomainId,
                ConceptId = f.ConceptId,
                Name = f.Name,
                NameKey = DesignerNameKey.Write(f.Name),
                DataType = f.DataType,
                Required = f.Required,
                Notes = f.Notes,
                Version = f.Version
            }, [f.Id], cancellationToken).ConfigureAwait(false);
        }

        var roles = value.Relationships.Select(r => (r.SourceId, r.Role)).ToHashSet();
        db.RemoveRange(db.Set<RelationshipRow>().Local
            .Where(row => row.DomainId == d.Id && !roles.Contains((row.SourceId, row.Role))).ToArray());
        foreach (ConceptRelationship r in value.Relationships)
        {
            await DesignerRows.PutAsync(db, new RelationshipRow
            {
                DomainId = r.DomainId,
                SourceId = r.SourceId,
                Role = r.Role,
                TargetId = r.TargetId,
                Kind = r.Kind,
                Version = r.Version
            }, [r.DomainId, r.SourceId, r.Role], cancellationToken).ConfigureAwait(false);
        }
    }
}
