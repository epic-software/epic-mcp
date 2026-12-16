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
    public async Task<DomainDetail[]> ListDomainsAsync(Guid workspaceId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return await store.ReadAsync(workspaceId, async reader =>
            (await reader.DomainsAsync(workspaceId, cancellationToken).ConfigureAwait(false)).Select(Map).ToArray(),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<DomainModel> ReadDomainAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return await store.ReadAsync(workspaceId, async reader =>
            Map(await RequireModelAsync(reader, workspaceId, domainId, cancellationToken).ConfigureAwait(false)),
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<DomainDetail> SaveDomainAsync(Guid workspaceId, string? domainId, DomainInput input, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return await DesignerRules.ValidateAsync(() => store.WriteAsync(workspaceId, async writer =>
        {
            Model model = domainId is null
                ? Model.Create(workspaceId, input.Name, input.Purpose, input.Scope, input.Exclusions, input.Notes, input.ReviewStatus)
                : await RequireModelAsync(writer, workspaceId, domainId, cancellationToken).ConfigureAwait(false);
            if (domainId is not null)
            {
                model.Update(input.Name, input.Purpose, input.Scope, input.Exclusions, input.Notes, input.ReviewStatus, input.ExpectedVersion);
            }

            await writer.SaveAsync(model, cancellationToken).ConfigureAwait(false);
            return Map(model.Definition);
        }, cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public Task<ConceptDetail> SaveConceptAsync(Guid workspaceId, string domainId, string? conceptId, ConceptInput input, CancellationToken cancellationToken) =>
        EditModelAsync(workspaceId, domainId, model =>
        {
            if (conceptId is not null && model.Concepts.All(item => item.Id != conceptId))
            {
                throw new DesignerNotFoundException("The concept is unavailable.");
            }

            return Map(model.SaveConcept(conceptId, input.Name, input.Definition, input.Kind, input.Notes, input.ReviewStatus,
                input.ExpectedVersion));
        }, cancellationToken);

    /// <inheritdoc />
    public Task<ConceptDetail> CreateMemberAsync(Guid workspaceId, string domainId, string sourceId, string role, ConceptInput input, CancellationToken cancellationToken) =>
        EditModelAsync(workspaceId, domainId, model =>
        {
            RequireConcept(model, sourceId, "The concept is unavailable.");
            return Map(model.CreateMember(sourceId, input.Name, input.Definition, input.Kind, input.Notes, input.ReviewStatus, role).ConceptDefinition);
        }, cancellationToken);

    /// <inheritdoc />
    public Task<FieldDetail> SaveFieldAsync(Guid workspaceId, string domainId, string conceptId, string? fieldId, FieldInput input, CancellationToken cancellationToken) =>
        EditModelAsync(workspaceId, domainId, model =>
        {
            RequireConcept(model, conceptId, "The concept is unavailable.");
            RequireField(model, conceptId, fieldId);
            return Map(model.SaveField(conceptId, fieldId, input.Name, input.DataType, input.Required, input.Notes,
                input.ExpectedVersion));
        }, cancellationToken);

    /// <inheritdoc />
    public Task RemoveFieldAsync(Guid workspaceId, string domainId, string conceptId, string fieldId, long expectedVersion,
        CancellationToken cancellationToken) =>
        EditModelAsync(workspaceId, domainId, model =>
        {
            RequireField(model, conceptId, fieldId);
            model.RemoveField(conceptId, fieldId, expectedVersion);
            return true;
        }, cancellationToken);

    /// <inheritdoc />
    public Task<RelationshipDetail> SaveRelationshipAsync(Guid workspaceId, string domainId, string sourceId, string role, string targetId, string kind,
        long? expectedVersion, CancellationToken cancellationToken) =>
        EditModelAsync(workspaceId, domainId, model =>
        {
            RequireConcept(model, sourceId, "The concept is unavailable.");
            RequireConcept(model, targetId, "The target concept is unavailable.");
            return Map(model.SaveRelationship(sourceId, role, targetId, kind, expectedVersion));
        }, cancellationToken);

    /// <inheritdoc />
    public Task RemoveRelationshipAsync(Guid workspaceId, string domainId, string sourceId, string role, long expectedVersion,
        CancellationToken cancellationToken) =>
        EditModelAsync(workspaceId, domainId, model =>
        {
            // The domain keeps a role trimmed, so a role that names no relationship once trimmed names nothing.
            string? slot = role?.Trim();
            if (!model.Relationships.Any(item => item.SourceId == sourceId && item.Role == slot))
            {
                throw new DesignerNotFoundException("The relationship is unavailable.");
            }

            model.RemoveRelationship(sourceId, role, expectedVersion);
            return true;
        }, cancellationToken);

    // A missing thing is not found, also when the domain would refuse it as a broken rule.
    private static void RequireConcept(Model model, string? conceptId, string message)
    {
        if (conceptId is not null && model.Concepts.All(item => item.Id != conceptId))
        {
            throw new DesignerNotFoundException(message);
        }
    }

    private static void RequireField(Model model, string conceptId, string? fieldId)
    {
        if (fieldId is not null && !model.Fields.Any(item => item.Id == fieldId && item.ConceptId == conceptId))
        {
            throw new DesignerNotFoundException("The field is unavailable.");
        }
    }

    private async Task<T> EditModelAsync<T>(Guid workspaceId, string id, Func<Model, T> edit, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return await DesignerRules.ValidateAsync(() => store.WriteAsync(workspaceId, async writer =>
        {
            Model model = await RequireModelAsync(writer, workspaceId, id, cancellationToken).ConfigureAwait(false);
            T result = edit(model);
            await writer.SaveAsync(model, cancellationToken).ConfigureAwait(false);
            return result;
        }, cancellationToken)).ConfigureAwait(false);
    }

    private static async Task<Model> RequireModelAsync(IDesignerDefinitionReader reader, Guid workspaceId, string id,
        CancellationToken cancellationToken) =>
        await reader.DomainAsync(workspaceId, DesignerRules.Text(id, "Domain ID"), cancellationToken).ConfigureAwait(false)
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
