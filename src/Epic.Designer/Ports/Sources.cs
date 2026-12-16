using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Reads registered sources and the latest inspection baseline.
/// </summary>
public interface IDesignerSourceReader : IDesignerSourceLookup
{
    /// <summary>
    /// Lists hosted source registrations owned by the workspace. Null for <paramref name="ids"/> lists them all.
    /// </summary>
    Task<GitRepositorySource[]> SourcesAsync(Guid workspaceId, Guid[]? ids, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves a registration by its stable provider identity.
    /// </summary>
    Task<GitRepositorySource?> FindSourceAsync(Guid workspaceId, Guid connectionId, string provider, string nativeRepositoryId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads the latest retained scan of a hosted ref.
    /// </summary>
    Task<GitSourceBaseline?> LatestScanAsync(Guid workspaceId, Guid sourceId, string refName, CancellationToken cancellationToken);
}

/// <summary>
/// Persists a verified source registration.
/// </summary>
public interface IDesignerSourceWriter : IDesignerSourceReader
{
    /// <summary>
    /// Persists a verified provider identity and its current labels.
    /// </summary>
    Task SaveAsync(GitRepositorySource value, CancellationToken cancellationToken);
}
