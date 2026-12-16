using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;
using Epic.Designer.Requests;

namespace Epic.Designer.Data.Remote.Services;

/// <summary>
/// The definitions of Designer on the host: reads by route, and each edit as one typed request whose result is read
/// back. A shared host does not offer the removals.
/// </summary>
/// <param name="host">The Designer API of the host.</param>
internal sealed class RemoteDesignerDefinitions(DesignerHost host) : IDesignerDefinitions
{
    /// <inheritdoc />
    public Task<DomainDetail[]> ListDomainsAsync(Guid workspaceId, CancellationToken cancellationToken) =>
        host.ReadAsync<DomainDetail[]>(DesignerHostPaths.Domains(workspaceId), cancellationToken);

    /// <inheritdoc />
    public Task<DomainModel> ReadDomainAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        host.ReadAsync<DomainModel>(DesignerHostPaths.Domain(workspaceId, domainId), cancellationToken);

    /// <inheritdoc />
    public async Task<DomainDetail> SaveDomainAsync(Guid workspaceId, string? domainId, DomainInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        string target = DesignerHost.Address(() => domainId is null ? DesignerAddress.OfWorkspace(workspaceId) : DesignerAddress.OfDomain(workspaceId, domainId));
        DesignerHostReceipt receipt = await host.SendAsync(SaveDomainRequest.TypeName, target, DesignerHost.Version(input.ExpectedVersion),
            new SaveDomainInput(input.Name, input.Purpose, input.ReviewStatus, input.Scope, input.Exclusions, input.Notes), Guid.NewGuid(),
            cancellationToken).ConfigureAwait(false);
        DesignerDomainTarget saved = DesignerHost.Made(receipt, DesignerAddress.ReadDomain);
        return (await ReadBackAsync(saved.WorkspaceId, saved.DomainId, cancellationToken).ConfigureAwait(false)).Domain;
    }

    /// <inheritdoc />
    public async Task<ConceptDetail> SaveConceptAsync(Guid workspaceId, string domainId, string? conceptId, ConceptInput input,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        string target = DesignerHost.Address(() => conceptId is null
            ? DesignerAddress.OfDomain(workspaceId, domainId)
            : DesignerAddress.OfConcept(workspaceId, domainId, conceptId));
        DesignerHostReceipt receipt = await host.SendAsync(SaveConceptRequest.TypeName, target, DesignerHost.Version(input.ExpectedVersion),
            Concept(input), Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        return await ConceptAsync(receipt, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ConceptDetail> CreateMemberAsync(Guid workspaceId, string domainId, string sourceId, string role, ConceptInput input,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        string target = DesignerHost.Address(() => DesignerAddress.OfConcept(workspaceId, domainId, sourceId));
        DesignerHostReceipt receipt = await host.SendAsync(CreateMemberRequest.TypeName, target, null, new CreateMemberInput(role, Concept(input)),
            Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        return await ConceptAsync(receipt, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<FieldDetail> SaveFieldAsync(Guid workspaceId, string domainId, string conceptId, string? fieldId, FieldInput input,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        string target = DesignerHost.Address(() => fieldId is null
            ? DesignerAddress.OfConcept(workspaceId, domainId, conceptId)
            : DesignerAddress.OfField(workspaceId, domainId, conceptId, fieldId));
        DesignerHostReceipt receipt = await host.SendAsync(SaveFieldRequest.TypeName, target, DesignerHost.Version(input.ExpectedVersion),
            new SaveFieldInput(input.Name, input.DataType, input.Required, input.Notes), Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        DesignerFieldTarget saved = DesignerHost.Made(receipt, DesignerAddress.ReadField);
        DomainModel model = await ReadBackAsync(saved.WorkspaceId, saved.DomainId, cancellationToken).ConfigureAwait(false);
        return model.Fields.FirstOrDefault(field => field.ConceptId == saved.ConceptId && field.Id == saved.FieldId) ?? throw DesignerHost.Unanswered(null);
    }

    /// <inheritdoc />
    /// <remarks>A shared host does not offer it. Nothing is sent.</remarks>
    public Task RemoveFieldAsync(Guid workspaceId, string domainId, string conceptId, string fieldId, long expectedVersion,
        CancellationToken cancellationToken) =>
        Task.FromException(SharedHost.NotAvailable());

    /// <inheritdoc />
    public async Task<RelationshipDetail> SaveRelationshipAsync(Guid workspaceId, string domainId, string sourceId, string role, string targetId,
        string kind, long? expectedVersion, CancellationToken cancellationToken)
    {
        string target = DesignerHost.Address(() => DesignerAddress.OfRelationship(workspaceId, domainId, sourceId, role));
        DesignerHostReceipt receipt = await host.SendAsync(SaveRelationshipRequest.TypeName, target, DesignerHost.Version(expectedVersion),
            new SaveRelationshipInput(targetId, kind), Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        DesignerRelationshipTarget saved = DesignerHost.Made(receipt, DesignerAddress.ReadRelationship);
        DomainModel model = await ReadBackAsync(saved.WorkspaceId, saved.DomainId, cancellationToken).ConfigureAwait(false);
        return model.Relationships.FirstOrDefault(relationship => relationship.SourceId == saved.SourceId && relationship.Role == saved.Role)
            ?? throw DesignerHost.Unanswered(null);
    }

    /// <inheritdoc />
    /// <remarks>A shared host does not offer it. Nothing is sent.</remarks>
    public Task RemoveRelationshipAsync(Guid workspaceId, string domainId, string sourceId, string role, long expectedVersion,
        CancellationToken cancellationToken) =>
        Task.FromException(SharedHost.NotAvailable());

    private static SaveConceptInput Concept(ConceptInput input) => new(input.Name, input.Definition, input.ReviewStatus, input.Kind, input.Notes);

    private async Task<ConceptDetail> ConceptAsync(DesignerHostReceipt receipt, CancellationToken cancellationToken)
    {
        DesignerConceptTarget saved = DesignerHost.Made(receipt, DesignerAddress.ReadConcept);
        DomainModel model = await ReadBackAsync(saved.WorkspaceId, saved.DomainId, cancellationToken).ConfigureAwait(false);
        return model.Concepts.FirstOrDefault(concept => concept.Id == saved.ConceptId) ?? throw DesignerHost.Unanswered(null);
    }

    private Task<DomainModel> ReadBackAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        DesignerHost.ReadBackAsync(() => ReadDomainAsync(workspaceId, domainId, cancellationToken));
}
