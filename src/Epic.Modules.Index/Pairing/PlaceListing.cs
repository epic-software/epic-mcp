using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Holds what one place lists of an index: whether it has the workspace, the index itself, and its folders, documents
/// and dossiers.
/// </summary>
/// <remarks>
/// A comparison is computed from two of these, one for this PC and one for the host. A place that does not hold the
/// index lists nothing of it.
/// </remarks>
/// <param name="Workspace">Whether the place has a workspace with the ID of the index.</param>
/// <param name="Index">The index as the place lists it, or <see langword="null"/> when the place does not hold it.</param>
/// <param name="Folders">The folders of the index in that place.</param>
/// <param name="Documents">The documents of the index in that place, each with the folder ID of that place.</param>
/// <param name="Dossiers">The dossiers of the index in that place, each with its newest revision there.</param>
internal sealed record PlaceListing(bool Workspace, IndexEntry? Index, IReadOnlyList<IndexFolder> Folders,
    IReadOnlyList<IndexDocument> Documents, IReadOnlyList<DossierEntry> Dossiers)
{
    /// <summary>
    /// Gets the listing of a place that does not hold the index.
    /// </summary>
    /// <param name="workspace">Whether the place has a workspace with the ID of the index.</param>
    /// <returns>A listing without an index.</returns>
    internal static PlaceListing WithoutIndex(bool workspace) => new(workspace, null, [], [], []);

    /// <summary>
    /// Finds a dossier that the place lists.
    /// </summary>
    /// <param name="dossierId">The ID of the dossier.</param>
    /// <returns>The dossier with its newest revision, or <see langword="null"/> when the place does not hold it.</returns>
    internal DossierEntry? Dossier(Guid dossierId) => Dossiers.FirstOrDefault(dossier => dossier.Id == dossierId);

    /// <summary>
    /// Tells whether the place lists a dossier.
    /// </summary>
    /// <param name="dossierId">The ID of the dossier.</param>
    /// <returns><see langword="true"/> when the place holds the dossier.</returns>
    internal bool Holds(Guid dossierId) => Dossier(dossierId) is not null;
}
