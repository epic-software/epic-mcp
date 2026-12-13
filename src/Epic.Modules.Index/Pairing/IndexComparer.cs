using Epic.Index;
using Epic.Index.Domain;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Gives each thing of an index its state from what the two places list.
/// </summary>
/// <remarks>
/// <para>
/// The comparison is a function of what it is given. It reads no storage and writes nothing, so a fetch, a plan and
/// the marks in the view get the same answer from the same lists.
/// </para>
/// <para>
/// A document that both places hold is compared by its ID and its size. Its content is compared only when a dossier that
/// differs between the places names it as a source, because a run carries that dossier to the content that the other
/// place holds. <see cref="SourceContents"/> does that before. A document that no such dossier names can therefore
/// differ in its content and count as the same.
/// </para>
/// <para>
/// A list of the host is an answer of another program. An entry that repeats a key of an earlier entry is passed
/// over, so a list that breaks the rules of an index cannot make the comparison fail.
/// </para>
/// </remarks>
internal static class IndexComparer
{
    /// <summary>
    /// Names the dossiers that both places hold with different newest revisions. For each of them the comparison needs
    /// to know whether a place also holds the newest revision of the other.
    /// </summary>
    /// <param name="local">What this PC lists.</param>
    /// <param name="host">What the host lists.</param>
    /// <param name="dossierId">The one dossier in scope, or <see langword="null"/> for the whole index.</param>
    /// <returns>The dossiers to ask the two places about.</returns>
    internal static IReadOnlyList<DifferingDossier> DifferingDossiers(PlaceListing local, PlaceListing host, Guid? dossierId)
    {
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(host);
        Dictionary<Guid, DossierEntry> there = FirstByKey(host.Dossiers, dossier => dossier.Id);
        return [.. FirstByKey(local.Dossiers, dossier => dossier.Id).Values
            .Where(mine => (dossierId is null || mine.Id == dossierId)
                && there.TryGetValue(mine.Id, out DossierEntry? theirs) && theirs.RevisionId != mine.RevisionId)
            .Select(mine => new DifferingDossier(mine.Id, mine.RevisionId, there[mine.Id].RevisionId))];
    }

    /// <summary>
    /// Compares what the two places list.
    /// </summary>
    /// <param name="index">The workspace ID and the short key that pair the two.</param>
    /// <param name="dossierId">The one dossier to compare, or <see langword="null"/> for the whole index.</param>
    /// <param name="local">What this PC lists.</param>
    /// <param name="host">What the host lists.</param>
    /// <param name="held">
    /// For each dossier of <see cref="DifferingDossiers"/>, whether each place holds the newest revision of the other.
    /// A dossier without an answer counts as changed in both places.
    /// </param>
    /// <param name="sources">
    /// For one dossier, the IDs of the documents that its newest revision names as sources in either place;
    /// <see langword="null"/> for the whole index.
    /// </param>
    /// <param name="clashes">
    /// The documents that both places hold under one ID and with one size and whose content differs, each with its note,
    /// as <see cref="SourceContents"/> found them.
    /// </param>
    /// <returns>
    /// The index, then the folders by name, the documents by filename and the dossiers by title, each with its state.
    /// A thing that this PC holds has the name it has there.
    /// </returns>
    internal static IndexComparison Compare(IndexDestination index, Guid? dossierId, PlaceListing local, PlaceListing host,
        IReadOnlyDictionary<Guid, HeldRevisions> held, IReadOnlySet<string>? sources, IReadOnlyDictionary<string, string> clashes)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(held);
        ArgumentNullException.ThrowIfNull(clashes);
        List<PairedThing> documents = Documents(local, host, sources, clashes);
        List<PairedThing> things = [];
        if ((local.Index ?? host.Index) is { } entry)
        {
            things.Add(new(PairedKind.Index, index.ShortKey, entry.Title, Held(local.Index is not null, host.Index is not null))
            {
                Details = new(entry.Title, entry.Description)
            });
        }

        // One dossier brings the folders of its sources and no other folder.
        things.AddRange(Folders(local, host, sources is null ? null : documents));
        things.AddRange(documents);
        things.AddRange(Dossiers(local, host, held, dossierId));
        return new(index, dossierId, local.Index is not null, host.Index is not null, local.Workspace, host.Workspace, things);
    }

    private static IEnumerable<PairedThing> Folders(PlaceListing local, PlaceListing host, List<PairedThing>? scope)
    {
        Dictionary<string, IndexFolder> here = FirstByKey(local.Folders, folder => IndexNameKey.Write(folder.Name), StringComparer.Ordinal);
        Dictionary<string, IndexFolder> there = FirstByKey(host.Folders, folder => IndexNameKey.Write(folder.Name), StringComparer.Ordinal);
        var inScope = scope?.Select(document => IndexNameKey.Write(document.Folder ?? "")).ToHashSet(StringComparer.Ordinal);
        return InOrder(here.Keys.Union(there.Keys, StringComparer.Ordinal)
            .Where(key => inScope is null || inScope.Contains(key))
            .Select(key =>
            {
                string name = (here.GetValueOrDefault(key) ?? there[key]).Name;
                return new PairedThing(PairedKind.Folder, name, name, Held(here.ContainsKey(key), there.ContainsKey(key)));
            }));
    }

    private static List<PairedThing> Documents(PlaceListing local, PlaceListing host, IReadOnlySet<string>? sources,
        IReadOnlyDictionary<string, string> clashes)
    {
        var here = new DocumentsOfPlace(local);
        var there = new DocumentsOfPlace(host);
        return [.. InOrder(here.ById.Keys.Union(there.ById.Keys, StringComparer.Ordinal)
            .Where(id => sources is null || sources.Contains(id))
            .Select(id =>
            {
                IndexDocument? mine = here.ById.GetValueOrDefault(id);
                IndexDocument? theirs = there.ById.GetValueOrDefault(id);
                if (mine is null)
                {
                    string folder = there.FolderOf(theirs!);
                    return InOnePlace(theirs!, folder, PairedState.OnlyOnHost, here.Named(folder, theirs!.OriginalFileName), PairingTexts.NameTakenOnThisPc);
                }

                if (theirs is null)
                {
                    string folder = here.FolderOf(mine);
                    return InOnePlace(mine, folder, PairedState.OnlyLocal, there.Named(folder, mine.OriginalFileName), PairingTexts.NameTakenOnTheHost);
                }

                // A document does not change after its upload, so one ID with two sizes or two contents is two documents.
                string? note = mine.Size == theirs.Size ? clashes.GetValueOrDefault(id) : PairingTexts.TwoSizes(mine.Size, theirs.Size);
                return new PairedThing(PairedKind.Document, id, mine.OriginalFileName, note is null ? PairedState.Same : PairedState.Clash,
                    Folder: here.FolderOf(mine), Note: note);
            }))];
    }

    // A document of one place clashes when the other place has another document under its folder name and filename.
    private static PairedThing InOnePlace(IndexDocument document, string folder, PairedState state, IndexDocument? sameName,
        Func<string, string, string, string> note) =>
        sameName is null
            ? new(PairedKind.Document, document.Id, document.OriginalFileName, state, Folder: folder)
            {
                Details = new(document.TitleToSend(), document.Description, document.Size)
            }
            : new(PairedKind.Document, document.Id, document.OriginalFileName, PairedState.Clash, Folder: folder,
                Note: note(document.OriginalFileName, folder, sameName.Id));

    private static IEnumerable<PairedThing> Dossiers(PlaceListing local, PlaceListing host, IReadOnlyDictionary<Guid, HeldRevisions> held,
        Guid? dossierId)
    {
        Dictionary<Guid, DossierEntry> here = FirstByKey(local.Dossiers, dossier => dossier.Id);
        Dictionary<Guid, DossierEntry> there = FirstByKey(host.Dossiers, dossier => dossier.Id);
        return InOrder(here.Keys.Union(there.Keys)
            .Where(id => dossierId is null || id == dossierId)
            .Select(id =>
            {
                DossierEntry? mine = here.GetValueOrDefault(id);
                DossierEntry? theirs = there.GetValueOrDefault(id);
                return new PairedThing(PairedKind.Dossier, id.ToString("D"), (mine ?? theirs)!.Title,
                    StateOf(mine, theirs, held.GetValueOrDefault(id)), mine?.RevisionId, theirs?.RevisionId);
            }));
    }

    private static PairedState StateOf(DossierEntry? mine, DossierEntry? theirs, HeldRevisions? held)
    {
        if (mine is null || theirs is null)
        {
            return Held(mine is not null, theirs is not null);
        }

        if (mine.RevisionId == theirs.RevisionId)
        {
            return PairedState.Same;
        }

        // A place is ahead when it holds the newest revision of the other as an earlier one of its own.
        return held switch
        {
            { ThisPcHoldsHostRevision: true, HostHoldsLocalRevision: false } => PairedState.LocalAhead,
            { ThisPcHoldsHostRevision: false, HostHoldsLocalRevision: true } => PairedState.HostAhead,
            _ => PairedState.ChangedInBoth
        };
    }

    private static PairedState Held(bool onThisPc, bool onTheHost) =>
        onThisPc && onTheHost ? PairedState.Same : onThisPc ? PairedState.OnlyLocal : PairedState.OnlyOnHost;

    // By name without regard to case, then by the exact name and the ID, so that equal lists give one order.
    private static IEnumerable<PairedThing> InOrder(IEnumerable<PairedThing> things) => things
        .OrderBy(thing => thing.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(thing => thing.Name, StringComparer.Ordinal)
        .ThenBy(thing => thing.Id, StringComparer.Ordinal);

    /// <summary>
    /// Keeps the first entry under each key. A later entry with a key that was seen is passed over.
    /// </summary>
    /// <typeparam name="TKey">The type of the key.</typeparam>
    /// <typeparam name="T">The type of the entries.</typeparam>
    /// <param name="entries">The entries of a list.</param>
    /// <param name="keyOf">Gives the key of an entry.</param>
    /// <param name="comparer">Compares keys, or <see langword="null"/> for the default of the type.</param>
    /// <returns>The entries by their key.</returns>
    internal static Dictionary<TKey, T> FirstByKey<TKey, T>(IEnumerable<T> entries, Func<T, TKey> keyOf, IEqualityComparer<TKey>? comparer = null)
        where TKey : notnull
    {
        Dictionary<TKey, T> first = new(comparer);
        foreach (T entry in entries)
        {
            first.TryAdd(keyOf(entry), entry);
        }

        return first;
    }
}
