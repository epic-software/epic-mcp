namespace Epic.Designer.Contracts;

/// <summary>
/// Defines the Designer operations for definitions.
/// </summary>
public interface IDesignerDefinitions
{
    /// <summary>
    /// Lists the authored domains owned by the workspace.
    /// </summary>
    Task<DomainDetail[]> ListDomainsAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads a committed domain and its concept graph.
    /// </summary>
    Task<DomainModel> ReadDomainAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken);

    /// <summary>
    /// Creates or edits a domain definition.
    /// </summary>
    Task<DomainDetail> SaveDomainAsync(Guid workspaceId, string? domainId, DomainInput input, CancellationToken cancellationToken);

    /// <summary>
    /// Creates or edits a concept.
    /// </summary>
    Task<ConceptDetail> SaveConceptAsync(Guid workspaceId, string domainId, string? conceptId, ConceptInput input, CancellationToken cancellationToken);

    /// <summary>
    /// Commits a concept and its containing relationship together.
    /// </summary>
    Task<ConceptDetail> CreateMemberAsync(Guid workspaceId, string domainId, string sourceId, string role, ConceptInput input, CancellationToken cancellationToken);

    /// <summary>
    /// Creates or edits a field of its owning concept.
    /// </summary>
    Task<FieldDetail> SaveFieldAsync(Guid workspaceId, string domainId, string conceptId, string? fieldId, FieldInput input, CancellationToken cancellationToken);

    /// <summary>
    /// Removes a field from its owning concept when the caller read its current version.
    /// </summary>
    /// <exception cref="DesignerConflictException">The field changed since expectedVersion was read.</exception>
    Task RemoveFieldAsync(Guid workspaceId, string domainId, string conceptId, string fieldId, long expectedVersion,
        CancellationToken cancellationToken);

    /// <summary>
    /// Saves a role on the source concept after validating the graph.
    /// </summary>
    /// <param name="workspaceId">The workspace that owns the domain.</param>
    /// <param name="domainId">The domain of both concepts.</param>
    /// <param name="sourceId">The concept that holds the role.</param>
    /// <param name="role">The role that identifies the relationship on its source.</param>
    /// <param name="targetId">The concept the role points to.</param>
    /// <param name="kind">Contains or References.</param>
    /// <param name="expectedVersion">Null for a role that is free. The current version to replace the relationship of a role.</param>
    /// <param name="cancellationToken">Stops the operation before it commits.</param>
    /// <exception cref="DesignerConflictException">The role holds a relationship at another version.</exception>
    Task<RelationshipDetail> SaveRelationshipAsync(Guid workspaceId, string domainId, string sourceId, string role, string targetId, string kind,
        long? expectedVersion, CancellationToken cancellationToken);

    /// <summary>
    /// Removes a role from its source concept when the caller read its current version.
    /// </summary>
    /// <exception cref="DesignerConflictException">The relationship changed since expectedVersion was read.</exception>
    Task RemoveRelationshipAsync(Guid workspaceId, string domainId, string sourceId, string role, long expectedVersion,
        CancellationToken cancellationToken);
}
