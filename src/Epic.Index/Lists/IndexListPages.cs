using System.Text.Json;
using Epic.Index.Domain;

namespace Epic.Index.Lists;

/// <summary>
/// Cuts one page out of a whole list of the Index operations, for an API that answers a list in pages.
/// </summary>
/// <remarks>
/// <para>Every host over the Index operations pages a list in the same way, as it reports the same failure kinds
/// through <see cref="IndexFailures"/>.</para>
/// <para>A page is measured as the body a host writes for it: the JSON form of
/// <see cref="JsonSerializerOptions.Web"/>, in UTF-8. While entries remain a page holds at least one, also when that entry alone is larger than was asked for.</para>
/// <para>Of the two lists of an answer, the one whose entries refer to the other comes first: indexes before
/// workspaces, documents before folders. The pages of a list are cut from one read each, so they are not one snapshot.
/// Because the list that is referred to is read last and nothing is deleted, every index that was listed has its
/// workspace in the list, and every document its folder.</para>
/// <para>A cursor names the list and the identity of the last entry of its page. The next page starts behind that
/// entry in the list as it is then, so an entry that was created in between shifts nothing.</para>
/// <para>Each list is paged by immutable identity. Renaming a document, dossier or workspace between requests
/// must never carry the cursor past an unseen entry. Readers restore display order after joining the pages.</para>
/// <para>The caller gives lists in which no two entries have the same identity (an index: workspace and short key;
/// a workspace, a folder, a document, a dossier: its ID), compared by ordinal. With two entries of one identity
/// the pages after the second start behind the first, and the list does not end.</para>
/// </remarks>
public static class IndexListPages
{
    /// <summary>
    /// The largest page this function gives, in bytes, whatever a caller asks for.
    /// </summary>
    public const int MaximumPageBytes = 4 * 1024 * 1024;

    private const char Indexes = 'i';
    private const char Workspaces = 'w';
    private const char Documents = 'd';
    private const char Folders = 'f';

    // The letter of the word itself names a document.
    private const char Dossiers = 'o';

    private static readonly int s_emptyCatalogBytes = Bytes(new IndexCatalogPage([], []));
    private static readonly int s_emptySourcesBytes = Bytes(new IndexSourcesPage([], []));
    private static readonly int s_emptyDossiersBytes = Bytes(new IndexDossiersPage([]));
    private static readonly int s_noCursorBytes = Bytes<string?>(null);

    /// <summary>
    /// Cuts one page out of the catalog.
    /// </summary>
    /// <param name="catalog">The whole catalog, as the application operation gives it.</param>
    /// <param name="request">The size and the start of the page.</param>
    /// <returns>The page: indexes first, workspaces after the last index.</returns>
    /// <exception cref="IndexRuleException">The cursor of the request names no entry of the catalog.</exception>
    public static IndexCatalogPage Cut(IndexCatalog catalog, IndexPageRequest request)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(request);
        var indexes = new Listed<IndexEntry>(Indexes, [.. catalog.Indexes.OrderBy(static index => index.WorkspaceId)
            .ThenBy(static index => index.ShortKey, StringComparer.Ordinal)], static index => $"{index.WorkspaceId:D}.{index.ShortKey}");
        var workspaces = new Listed<IndexWorkspace>(Workspaces, [.. catalog.Workspaces.OrderBy(static workspace => workspace.Id)],
            static workspace => workspace.Id.ToString("D"));
        Places places = Measure(indexes, workspaces, request, s_emptyCatalogBytes);
        return new(places.Second(workspaces), places.First(indexes), places.Next);
    }

    /// <summary>
    /// Cuts one page out of the sources of an index.
    /// </summary>
    /// <param name="sources">The whole sources of the index, as the application operation gives them.</param>
    /// <param name="request">The size and the start of the page.</param>
    /// <returns>The page: documents first, folders after the last document.</returns>
    /// <exception cref="IndexRuleException">The cursor of the request names no entry of these sources.</exception>
    public static IndexSourcesPage Cut(IndexSources sources, IndexPageRequest request)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(request);
        var documents = new Listed<IndexDocument>(Documents, [.. sources.Documents.OrderBy(static document => document.Id, StringComparer.Ordinal)],
            static document => document.Id);
        var folders = new Listed<IndexFolder>(Folders, [.. sources.Folders.OrderBy(static folder => folder.Id)], static folder => folder.Id.ToString("D"));
        Places places = Measure(documents, folders, request, s_emptySourcesBytes);
        return new(places.Second(folders), places.First(documents), places.Next);
    }

    /// <summary>
    /// Cuts one page out of the dossiers of an index.
    /// </summary>
    /// <param name="dossiers">Every dossier of the index, as the application operation gives them.</param>
    /// <param name="request">The size and the start of the page.</param>
    /// <returns>The page, in the order of the dossier IDs.</returns>
    /// <exception cref="IndexRuleException">The cursor of the request names no dossier of this list.</exception>
    public static IndexDossiersPage Cut(IReadOnlyList<DossierEntry> dossiers, IndexPageRequest request)
    {
        ArgumentNullException.ThrowIfNull(dossiers);
        ArgumentNullException.ThrowIfNull(request);
        // An answer with one list is measured as one whose second list is empty.
        var listed = new Listed<DossierEntry>(Dossiers, [.. dossiers.Select(DossierAnswerBounds.ListEntry).OrderBy(static dossier => dossier.Id)],
            static dossier => dossier.Id.ToString("D"));
        Places places = Measure(listed, listed with { Entries = [] }, request, s_emptyDossiersBytes);
        return new(places.First(listed), places.Next);
    }

    // Takes entries from the start for as long as the body stays within the size. The first entry is taken unmeasured.
    private static Places Measure<TFirst, TSecond>(Listed<TFirst> first, Listed<TSecond> second, IndexPageRequest request, int emptyBytes)
    {
        int total = first.Entries.Count + second.Entries.Count;
        int start = request.After is { } after ? Start(first, second, after) : 0;
        int largest = Math.Min(request.MaxBytes, MaximumPageBytes);
        long entries = 0;
        int end = start;
        string? next = null;
        while (end < total)
        {
            bool inFirst = end < first.Entries.Count;
            int entry = inFirst ? Bytes(first.Entries[end]) : Bytes(second.Entries[end - first.Entries.Count]);
            // Every entry but the first of its list in this page follows a comma.
            long withEntry = entries + entry + (end == start || end == first.Entries.Count ? 0 : 1);
            string? cursor = end + 1 == total ? null
                : inFirst ? first.Cursor(end) : second.Cursor(end - first.Entries.Count);
            if (end > start && emptyBytes - s_noCursorBytes + Bytes(cursor) + withEntry > largest)
            {
                break;
            }

            entries = withEntry;
            next = cursor;
            end++;
        }

        return new(start, end, first.Entries.Count, next);
    }

    private static int Start<TFirst, TSecond>(Listed<TFirst> first, Listed<TSecond> second, string after)
    {
        int found = -1;
        if (after.Length > 2 && after[1] == '.')
        {
            string identity = after[2..];
            found = after[0] == first.Tag ? first.Find(identity)
                : after[0] == second.Tag && second.Find(identity) is >= 0 and var place ? first.Entries.Count + place
                : -1;
        }

        return found >= 0
            ? found + 1
            : throw new IndexRuleException("The list cannot be continued from this place. Read it again from the start.", IndexPageRequest.AfterName);
    }

    private static int Bytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web).Length;

    // One of the two lists of an answer: the letter that names it in a cursor, its entries and the identity of an entry.
    private sealed record Listed<T>(char Tag, IReadOnlyList<T> Entries, Func<T, string> Identity)
    {
        internal string Cursor(int place) => $"{Tag}.{Identity(Entries[place])}";

        internal int Find(string identity)
        {
            for (int place = 0; place < Entries.Count; place++)
            {
                if (string.Equals(Identity(Entries[place]), identity, StringComparison.Ordinal))
                {
                    return place;
                }
            }

            return -1;
        }
    }

    // A page as places in the two lists joined: from Start up to End, where the second list begins at Boundary.
    private readonly record struct Places(int Start, int End, int Boundary, string? Next)
    {
        internal T[] First<T>(Listed<T> first) => Take(first.Entries, Math.Min(Start, Boundary), Math.Min(End, Boundary));

        internal T[] Second<T>(Listed<T> second) => Take(second.Entries, Math.Max(Start, Boundary) - Boundary, Math.Max(End, Boundary) - Boundary);

        private static T[] Take<T>(IReadOnlyList<T> entries, int from, int to) => [.. entries.Skip(from).Take(to - from)];
    }
}
