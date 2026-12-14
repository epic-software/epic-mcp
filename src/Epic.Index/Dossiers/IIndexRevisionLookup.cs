namespace Epic.Index;

/// <summary>
/// A revision belongs to a specific dossier even if its ID is unique within the workspace.
/// </summary>
public readonly record struct DossierVersion(Guid DossierId, Guid RevisionId);

/// <summary>
/// Lets a storage check ancestry without loading authored pages or statements.
/// </summary>
public interface IIndexRevisionLookup
{
    /// <summary>
    /// Returns only requested dossier and revision pairs retained by the named index.
    /// </summary>
    Task<IReadOnlySet<DossierVersion>> RetainedAsync(IndexDestination index, IReadOnlyCollection<DossierVersion> versions,
        CancellationToken cancellationToken);
}
