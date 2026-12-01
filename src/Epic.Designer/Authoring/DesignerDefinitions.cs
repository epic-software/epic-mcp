using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;
using Model = Epic.Designer.Domain.Domain;

namespace Epic.Designer;

/// <summary>
/// Edits the Domain aggregate with its authored membership and relationship rules.
/// </summary>
public sealed class DesignerDefinitions(IDesignerStore<IDesignerDefinitionReader, IDesignerDefinitionWriter> store,
    IWorkspaceCatalogQueryService catalog) : IDesignerDefinitions
{
    /// <inheritdoc />
    public DomainDetail[] ListDomains(Guid workspaceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return store.Read(reader => reader.Domains(workspaceId).Select(Map).ToArray(), cancellationToken);
    }

    /// <inheritdoc />
    public DomainModel ReadDomain(Guid workspaceId, string domainId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return store.Read(reader => Map(RequireModel(reader, workspaceId, domainId)), cancellationToken);
    }

    /// <inheritdoc />
    public DomainDetail SaveDomain(Guid workspaceId, string? domainId, DomainInput input, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return DesignerRules.Validate(() => store.Write(writer =>
        {
            Model model = domainId is null
                ? Model.Create(workspaceId, input.Name, input.Purpose, input.Scope, input.Exclusions, input.Notes, input.ReviewStatus)
                : RequireModel(writer, workspaceId, domainId);
            if (domainId is not null)
            {
                model.Update(input.Name, input.Purpose, input.Scope, input.Exclusions, input.Notes, input.ReviewStatus, input.ExpectedVersion);
            }

            writer.Save(model);
            return Map(model.Definition);
        }, cancellationToken));
    }

    /// <inheritdoc />
    public ConceptDetail SaveConcept(Guid workspaceId, string domainId, string? conceptId, ConceptInput input, CancellationToken cancellationToken) =>
        EditModel(workspaceId, domainId, model =>
        {
            if (conceptId is not null && model.Concepts.All(item => item.Id != conceptId))
            {
                throw new DesignerNotFoundException("The concept is unavailable.");
            }

            return Map(model.SaveConcept(conceptId, input.Name, input.Definition, input.Kind, input.Notes, input.ReviewStatus,
                input.ExpectedVersion));
        }, cancellationToken);

    /// <inheritdoc />
    public ConceptDetail CreateMember(Guid workspaceId, string domainId, string sourceId, string role, ConceptInput input, CancellationToken cancellationToken) =>
        EditModel(workspaceId, domainId, model => Map(model.CreateMember(sourceId, input.Name, input.Definition, input.Kind, input.Notes,
            input.ReviewStatus, role).ConceptDefinition), cancellationToken);

    /// <inheritdoc />
    public FieldDetail SaveField(Guid workspaceId, string domainId, string conceptId, string? fieldId, FieldInput input, CancellationToken cancellationToken) =>
        EditModel(workspaceId, domainId, model =>
        {
            if (fieldId is not null && !model.Fields.Any(item => item.Id == fieldId && item.ConceptId == conceptId))
            {
                throw new DesignerNotFoundException("The field is unavailable.");
            }

            return Map(model.SaveField(conceptId, fieldId, input.Name, input.DataType, input.Required, input.Notes,
                input.ExpectedVersion));
        }, cancellationToken);

    /// <inheritdoc />
    public void RemoveField(Guid workspaceId, string domainId, string conceptId, string fieldId, long expectedVersion,
        CancellationToken cancellationToken) =>
        EditModel(workspaceId, domainId, model => { model.RemoveField(conceptId, fieldId, expectedVersion); return true; }, cancellationToken);

    /// <inheritdoc />
    public RelationshipDetail SaveRelationship(Guid workspaceId, string domainId, string sourceId, string role, string targetId, string kind,
        long? expectedVersion, CancellationToken cancellationToken) =>
        EditModel(workspaceId, domainId, model => Map(model.SaveRelationship(sourceId, role, targetId, kind, expectedVersion)), cancellationToken);

    /// <inheritdoc />
    public void RemoveRelationship(Guid workspaceId, string domainId, string sourceId, string role, long expectedVersion,
        CancellationToken cancellationToken) =>
        EditModel(workspaceId, domainId, model => { model.RemoveRelationship(sourceId, role, expectedVersion); return true; }, cancellationToken);

    private T EditModel<T>(Guid workspaceId, string id, Func<Model, T> edit, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return DesignerRules.Validate(() => store.Write(writer =>
        {
            Model model = RequireModel(writer, workspaceId, id);
            T result = edit(model);
            writer.Save(model);
            return result;
        }, cancellationToken));
    }

    private static Model RequireModel(IDesignerDefinitionReader reader, Guid workspaceId, string id) =>
        reader.Domain(workspaceId, DesignerRules.Text(id, "Domain ID"))
        ?? throw new DesignerNotFoundException("The domain is unavailable.");

    private static DomainModel Map(Model value) => new(Map(value.Definition), value.Concepts.Select(Map).ToArray(),
        value.Fields.Select(Map).ToArray(), value.Relationships.Select(Map).ToArray());

    private static DomainDetail Map(DomainDefinition value) => new(value.Id, value.WorkspaceId, value.Name, value.Purpose, value.Scope,
        value.Exclusions, value.Notes, value.ReviewStatus, value.Version);

    private static ConceptDetail Map(ConceptDefinition value) => new(value.Id, value.DomainId, value.Name, value.Definition,
        value.Kind, value.Notes, value.ReviewStatus, value.Version);

    private static FieldDetail Map(FieldDefinition value) => new(value.Id, value.DomainId, value.ConceptId, value.Name,
        value.DataType, value.Required, value.Notes, value.Version);

    private static RelationshipDetail Map(ConceptRelationship value) => new(value.DomainId, value.SourceId, value.Role,
        value.TargetId, value.Kind, value.Version);
}
