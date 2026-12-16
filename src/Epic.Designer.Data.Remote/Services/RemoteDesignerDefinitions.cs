using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;

namespace Epic.Designer.Data.Remote.Services;

/// <summary>
/// The definitions of Designer on the host, read by route. A change is not offered: nothing is sent for it.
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
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task<DomainDetail> SaveDomainAsync(Guid workspaceId, string? domainId, DomainInput input, CancellationToken cancellationToken) =>
        RemoteChanges.Refuse<DomainDetail>();

    /// <inheritdoc />
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task<ConceptDetail> SaveConceptAsync(Guid workspaceId, string domainId, string? conceptId, ConceptInput input,
        CancellationToken cancellationToken) =>
        RemoteChanges.Refuse<ConceptDetail>();

    /// <inheritdoc />
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task<ConceptDetail> CreateMemberAsync(Guid workspaceId, string domainId, string sourceId, string role, ConceptInput input,
        CancellationToken cancellationToken) =>
        RemoteChanges.Refuse<ConceptDetail>();

    /// <inheritdoc />
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task<FieldDetail> SaveFieldAsync(Guid workspaceId, string domainId, string conceptId, string? fieldId, FieldInput input,
        CancellationToken cancellationToken) =>
        RemoteChanges.Refuse<FieldDetail>();

    /// <inheritdoc />
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task RemoveFieldAsync(Guid workspaceId, string domainId, string conceptId, string fieldId, long expectedVersion,
        CancellationToken cancellationToken) =>
        RemoteChanges.Refuse();

    /// <inheritdoc />
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task<RelationshipDetail> SaveRelationshipAsync(Guid workspaceId, string domainId, string sourceId, string role, string targetId,
        string kind, long? expectedVersion, CancellationToken cancellationToken) =>
        RemoteChanges.Refuse<RelationshipDetail>();

    /// <inheritdoc />
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task RemoveRelationshipAsync(Guid workspaceId, string domainId, string sourceId, string role, long expectedVersion,
        CancellationToken cancellationToken) =>
        RemoteChanges.Refuse();
}
