using Epic.Index;

namespace Epic.Modules.Index.Publishing;

/// <summary>
/// Holds what the address of a fetch or a preview names: an index, or one dossier of an index.
/// </summary>
/// <param name="Index">The index.</param>
/// <param name="DossierId">The one dossier, or <see langword="null"/> for the whole index.</param>
internal sealed record TransferTarget(IndexDestination Index, Guid? DossierId)
{
    /// <summary>
    /// What a caller is told whose address names neither an index nor a dossier.
    /// </summary>
    internal const string NoTarget =
        "The address names neither an index nor a dossier. Pass " + IndexAddress.Prefix + "{workspaceId}/{shortKey} for an index, or " +
        IndexAddress.Prefix + "{workspaceId}/{shortKey}/dossiers/{dossierId} for one dossier.";

    /// <summary>
    /// Gets the address in its one form.
    /// </summary>
    internal string Address => DossierId is { } dossier
        ? IndexAddress.OfDossier(Index.WorkspaceId, Index.ShortKey, dossier)
        : IndexAddress.OfIndex(Index.WorkspaceId, Index.ShortKey);

    /// <summary>
    /// Reads the address a caller gave.
    /// </summary>
    /// <remarks>
    /// Reading checks the form only. Whether the index or the dossier exists is known to the two places.
    /// </remarks>
    /// <param name="address">The address.</param>
    /// <returns>The index or the dossier, or <see langword="null"/> when the address has another form.</returns>
    internal static TransferTarget? Read(string? address)
    {
        if (IndexAddress.ReadDossier(address) is { } dossier)
        {
            return new(dossier.Index, dossier.DossierId);
        }

        return IndexAddress.ReadIndex(address) is { } index ? new(index, null) : null;
    }
}
