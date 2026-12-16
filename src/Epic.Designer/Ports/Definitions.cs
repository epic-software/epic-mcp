using Epic.Designer.Domain;
using Model = Epic.Designer.Domain.Domain;

namespace Epic.Designer;

/// <summary>
/// Reads the authored domain and its definitions.
/// </summary>
public interface IDesignerDefinitionReader
{
    /// <summary>
    /// Lists domain definitions.
    /// </summary>
    Task<DomainDefinition[]> DomainsAsync(Guid workspaceId, CancellationToken cancellationToken);

    /// <summary>
    /// Restores the aggregate for an authored domain.
    /// </summary>
    Task<Model?> DomainAsync(Guid workspaceId, string id, CancellationToken cancellationToken);
}

/// <summary>
/// Commits a changed domain definition aggregate.
/// </summary>
public interface IDesignerDefinitionWriter : IDesignerDefinitionReader
{
    /// <summary>
    /// Persists the admitted domain and changed definitions.
    /// </summary>
    Task SaveAsync(Model value, CancellationToken cancellationToken);
}
