using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Reads registered sources and the latest inspection baseline.
/// </summary>
public interface IDesignerSourceReader : IDesignerSourceLookup
{
    /// <summary>
    /// Lists hosted source registrations owned by the workspace.
    /// </summary>
    GitRepositorySource[] Sources(Guid workspaceId, Guid[]? ids = null);

    /// <summary>
    /// Resolves a registration by its stable provider identity.
    /// </summary>
    GitRepositorySource? FindSource(Guid workspaceId, Guid connectionId, string provider, string nativeRepositoryId);

    /// <summary>
    /// Reads the latest retained scan of a hosted ref.
    /// </summary>
    GitSourceBaseline? LatestScan(Guid workspaceId, Guid sourceId, string refName);
}

/// <summary>
/// Persists a verified source registration.
/// </summary>
public interface IDesignerSourceWriter : IDesignerSourceReader
{
    /// <summary>
    /// Persists a verified provider identity and its current labels.
    /// </summary>
    void Save(GitRepositorySource value);
}
