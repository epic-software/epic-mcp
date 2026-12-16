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
    public DomainDefinition[] Domains(Guid workspaceId) => Domains(workspaceId, null);

    /// <summary>
    /// A link needs only its own domain while the plan holds the writer lock.
    /// </summary>
    internal DomainDefinition[] Domains(Guid workspaceId, string? domainId) => db.Set<DomainRow>()
        .Where(row => row.WorkspaceId == workspaceId && (domainId == null || row.Id == domainId)).OrderBy(row => row.Name).ThenBy(row => row.Id)
        .AsEnumerable().Select(DesignerRows.ToDomain).ToArray();

    /// <inheritdoc />
    public Model? Domain(Guid workspaceId, string id) =>
        db.Set<DomainRow>().SingleOrDefault(row => row.WorkspaceId == workspaceId && row.Id == id) is { } domain ? Model.Restore(DesignerRows.ToDomain(domain),
        db.Set<ConceptRow>().Where(row => row.DomainId == id).AsEnumerable().Select(row => new ConceptDefinition(row.Id, id,
            row.Name, row.Definition, row.Kind, row.Notes, row.ReviewStatus, row.Version)),
        db.Set<FieldRow>().Where(row => row.DomainId == id).AsEnumerable().Select(row => new FieldDefinition(row.Id, id,
            row.ConceptId, row.Name, row.DataType, row.Required, row.Notes, row.Version)),
        db.Set<RelationshipRow>().Where(row => row.DomainId == id).AsEnumerable().Select(row =>
            new ConceptRelationship(id, row.SourceId, row.Role, row.TargetId, row.Kind, row.Version))) : null;

    /// <inheritdoc />
    public void Save(Model value)
    {
        DomainDefinition d = value.Definition;
        DesignerRows.Put(db, new DomainRow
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
        }, d.Id);
        foreach (ConceptDefinition c in value.Concepts)
        {
            DesignerRows.Put(db, new ConceptRow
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
            }, c.Id);
        }

        // Restoring the aggregate tracked its rows in this context, so a row it no longer holds is found
        // among the tracked rows and the tables are not read a second time.
        var fields = value.Fields.Select(f => f.Id).ToHashSet(StringComparer.Ordinal);
        db.RemoveRange(db.Set<FieldRow>().Local.Where(row => row.DomainId == d.Id && !fields.Contains(row.Id)).ToArray());
        foreach (FieldDefinition f in value.Fields)
        {
            DesignerRows.Put(db, new FieldRow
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
            }, f.Id);
        }

        var roles = value.Relationships.Select(r => (r.SourceId, r.Role)).ToHashSet();
        db.RemoveRange(db.Set<RelationshipRow>().Local
            .Where(row => row.DomainId == d.Id && !roles.Contains((row.SourceId, row.Role))).ToArray());
        foreach (ConceptRelationship r in value.Relationships)
        {
            DesignerRows.Put(db, new RelationshipRow
            {
                DomainId = r.DomainId,
                SourceId = r.SourceId,
                Role = r.Role,
                TargetId = r.TargetId,
                Kind = r.Kind,
                Version = r.Version
            }, r.DomainId, r.SourceId, r.Role);
        }
    }
}
