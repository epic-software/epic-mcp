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
    /// Lists a part of the source registrations of the workspace, by provider, repository name and ID.
    /// </summary>
    Task<GitRepositorySource[]> SourcePageAsync(Guid workspaceId, int skip, int count, CancellationToken cancellationToken);

    /// <summary>
    /// Resolves a registration by its stable provider identity.
    /// </summary>
    Task<GitRepositorySource?> FindSourceAsync(Guid workspaceId, Guid connectionId, string provider, string nativeRepositoryId,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads the scan of the assessment that was recorded last on a hosted ref. The time of the scan is not compared: it
    /// comes from the PC that read the ref.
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
