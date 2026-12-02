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
    DomainDefinition[] Domains(Guid workspaceId);

    /// <summary>
    /// Restores the aggregate for an authored domain.
    /// </summary>
    Model? Domain(Guid workspaceId, string id);
}

/// <summary>
/// Commits a changed domain definition aggregate.
/// </summary>
public interface IDesignerDefinitionWriter : IDesignerDefinitionReader
{
    /// <summary>
    /// Persists the admitted domain and changed definitions.
    /// </summary>
    void Save(Model value);
}
