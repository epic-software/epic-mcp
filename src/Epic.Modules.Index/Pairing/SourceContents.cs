using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Compares the content of the documents that both places hold under one ID and with one size, as far as a dossier that
/// differs between the places names them.
/// </summary>
/// <remarks>
/// <para>
/// A dossier names its sources by their ID. A place that takes over a dossier attaches what it holds under these IDs
/// itself, so each source that both places hold must be the same content before the dossier goes. An equal ID and an
/// equal size do not show that: the two can come from a copy that went wrong or from data that was put back.
/// </para>
/// <para>
/// The sources of the newest revisions in both places are compared, whichever way the dossier would go. So a fetch, a
/// plan, a publish and the marks in the view find the same clashes. A document that no such dossier names is not
/// compared here: its content is read by nothing in the run, and reading every document of a host for every comparison
/// would cost a transfer of the whole index.
/// </para>
/// <para>
/// A digest comes from where it is cheapest: from what was found before, then from a dossier of the same place that
/// names the document, then from the original bytes. One instance serves one comparison.
/// </para>
/// </remarks>
/// <param name="here">Reads this PC.</param>
/// <param name="there">Reads the host.</param>
/// <param name="local">What this PC lists of the index.</param>
/// <param name="host">What the host lists of the index.</param>
internal sealed class SourceContents(PlaceReader here, PlaceReader there, PlaceListing local, PlaceListing host)
{
    /// <summary>
    /// Finds the documents whose content differs although their ID and their size do not.
    /// </summary>
    /// <param name="index">The workspace ID and the short key.</param>
    /// <param name="dossierId">The one dossier in scope, or <see langword="null"/> for the whole index.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The note of each clash by the ID of its document; empty when there is none.</returns>
    internal async Task<IReadOnlyDictionary<string, string>> ClashesAsync(IndexDestination index, Guid? dossierId, CancellationToken cancellationToken)
    {
        Dictionary<string, string> clashes = new(StringComparer.Ordinal);
        Dictionary<string, (IndexDocument Mine, IndexDocument Theirs)> open = Unsettled(index);
        if (open.Count == 0)
        {
            return clashes;
        }

        foreach (string id in await NamedByDifferingDossiersAsync(index, dossierId, cancellationToken))
        {
            if (!open.TryGetValue(id, out (IndexDocument Mine, IndexDocument Theirs) both))
            {
                continue;
            }

            string? mine = await here.DigestOfAsync(index, both.Mine, cancellationToken);
            string? theirs = await there.DigestOfAsync(index, both.Theirs, cancellationToken);
            if (mine is null || theirs is null)
            {
                clashes.Add(id, PairingTexts.NotReadWhole);
            }
            else if (!AreEqual(mine, theirs))
            {
                clashes.Add(id, PairingTexts.TwoContents(both.Mine.Size));
            }
        }

        return clashes;
    }

    // The documents that both places list with one ID and one size, without those that were found to be the same before.
    private Dictionary<string, (IndexDocument Mine, IndexDocument Theirs)> Unsettled(IndexDestination index)
    {
        IReadOnlyDictionary<string, IndexDocument> onTheHost = new DocumentsOfPlace(host).ById;
        Dictionary<string, (IndexDocument Mine, IndexDocument Theirs)> open = new(StringComparer.Ordinal);
        foreach (IndexDocument mine in new DocumentsOfPlace(local).ById.Values)
        {
            if (onTheHost.TryGetValue(mine.Id, out IndexDocument? theirs) && mine.Size == theirs.Size
                && !(here.KnownDigestOf(index, mine) is { } one && there.KnownDigestOf(index, theirs) is { } other && AreEqual(one, other)))
            {
                open.Add(mine.Id, (mine, theirs));
            }
        }

        return open;
    }

    // What the newest revision in either place names, for each dossier whose newest revisions are not the same one.
    private async Task<HashSet<string>> NamedByDifferingDossiersAsync(IndexDestination index, Guid? dossierId, CancellationToken cancellationToken)
    {
        Dictionary<Guid, DossierEntry> onThisPc = IndexComparer.FirstByKey(local.Dossiers, dossier => dossier.Id);
        Dictionary<Guid, DossierEntry> onTheHost = IndexComparer.FirstByKey(host.Dossiers, dossier => dossier.Id);
        HashSet<string> named = new(StringComparer.Ordinal);
        foreach (Guid id in onThisPc.Keys.Union(onTheHost.Keys).Where(id => dossierId is null || id == dossierId))
        {
            DossierEntry? mine = onThisPc.GetValueOrDefault(id);
            DossierEntry? theirs = onTheHost.GetValueOrDefault(id);
            if (mine?.RevisionId == theirs?.RevisionId)
            {
                continue;
            }

            named.UnionWith(await here.SourceIdsOfAsync(index, mine, cancellationToken));
            named.UnionWith(await there.SourceIdsOfAsync(index, theirs, cancellationToken));
        }

        return named;
    }

    private static bool AreEqual(string one, string other) => string.Equals(one, other, StringComparison.OrdinalIgnoreCase);
}
