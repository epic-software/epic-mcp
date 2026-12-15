using System.Text.Json;
using Epic.Index.Domain;

namespace Epic.Index.Lists;

/// <summary>
/// Cuts one page out of a list of the Index operations, for an API that answers a list in pages.
/// </summary>
/// <remarks>
/// <para>Every host over the Index operations pages a list in the same way, as it reports the same failure kinds
/// through <see cref="IndexFailures"/>.</para>
/// <para>A page is cut in one of two ways. <c>Cut</c> cuts it out of a whole list that the caller read. <c>CutAsync</c>
/// asks the storage only for the entries the page needs, through an <see cref="IndexListReader{TKey, TEntry}"/> for each
/// list of the answer. Both measure a page by the same rule, so the same entries in the same order give the same page.</para>
/// <para>A page is measured as the body a host writes for it: the JSON form of
/// <see cref="JsonSerializerOptions.Web"/>, in UTF-8. While entries remain a page holds at least one, also when that entry alone is larger than was asked for.</para>
/// <para>Of the two lists of an answer, the one whose entries refer to the other comes first: indexes before
/// workspaces, documents before folders. The pages of a list are read apart from each other, and with readers one page
/// can take several reads, so they are not one snapshot.
/// Because the list that is referred to is read last and nothing is deleted, every index that was listed has its
/// workspace in the list, and every document its folder.</para>
/// <para>A cursor names the list and the identity of the last entry of its page. Each list is paged by immutable
/// identity: renaming a document, dossier or workspace between requests must never carry the cursor past an unseen
/// entry. So <c>Cut</c> sorts each list by identity, whatever order the caller gives, and with readers the pages follow
/// the order of the keys of the storage. Readers restore display order after joining the pages.</para>
/// <para><c>Cut</c> starts the next page behind the entry of the cursor in the list as it is then, so an entry that was
/// created in between shifts nothing, and it refuses a cursor that names no entry of the list. <c>CutAsync</c> reads the
/// identity as the key of its list and does not look it up: the page starts behind that key in the order of the keys of
/// the storage, whether or not an entry has it. Nothing is removed from these lists, and a key that is behind the last
/// entry gives an empty rest. It refuses a cursor of another answer and an ID that is not written as an ID. The text of
/// a short key or of a document ID is given to the reader as it is.</para>
/// <para>The caller of <c>Cut</c> gives lists in which no two entries have the same identity (an index: workspace and
/// short key; a workspace, a folder, a document, a dossier: its ID), compared by ordinal. With two entries of one identity
/// the pages after the second start behind the first, and the list does not end.</para>
/// <para>With readers, the number of entries asked for does not depend on the length of the lists. No entry is smaller
/// than the JSON of an entry of its type with empty values, so a request asks for the entries that fill the page at that
/// smallest size, plus two, and at most <see cref="MaximumRead"/>. A list is read again, behind the last entry read, only
/// when a request was answered in full and the page needs more of it. So the entries asked of a list for one page are at
/// most the entries of the page from that list, plus one, plus one request.</para>
/// </remarks>
public static class IndexListPages
{
    /// <summary>
    /// The largest page this function gives, in bytes, whatever a caller asks for.
    /// </summary>
    public const int MaximumPageBytes = 4 * 1024 * 1024;

    /// <summary>
    /// The most entries that one request asks of a reader.
    /// </summary>
    /// <remarks>It keeps one request small when a large page is asked for; the cutter reads again when the page needs more.</remarks>
    private const int MaximumRead = 512;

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

    // The smallest entry of each list: every string empty, every number zero.
    private static readonly int s_smallestIndexBytes = Bytes(new IndexEntry(Guid.Empty, "", "", ""));
    private static readonly int s_smallestWorkspaceBytes = Bytes(new IndexWorkspace(Guid.Empty, "", ""));
    private static readonly int s_smallestDocumentBytes = Bytes(new IndexDocument("", Guid.Empty, "", "", 0, ""));
    private static readonly int s_smallestFolderBytes = Bytes(new IndexFolder(Guid.Empty, Guid.Empty, "", ""));
    private static readonly int s_smallestDossierBytes = Bytes(new DossierEntry(Guid.Empty, Guid.Empty, "", ""));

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
        var indexes = new Listed<IndexEntry>(Indexes, [.. catalog.Indexes.Select(ListEntryBounds.Project).OrderBy(static index => index.WorkspaceId)
            .ThenBy(static index => index.ShortKey, StringComparer.Ordinal)], IndexIdentity);
        var workspaces = new Listed<IndexWorkspace>(Workspaces, [.. catalog.Workspaces.OrderBy(static workspace => workspace.Id)], WorkspaceIdentity);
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
        var documents = new Listed<IndexDocument>(Documents, [.. sources.Documents.Select(ListEntryBounds.Project).OrderBy(static document => document.Id, StringComparer.Ordinal)],
            DocumentIdentity);
        var folders = new Listed<IndexFolder>(Folders, [.. sources.Folders.Select(ListEntryBounds.Project).OrderBy(static folder => folder.Id)], FolderIdentity);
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
        var listed = new Listed<DossierEntry>(Dossiers, [.. dossiers.Select(ListEntryBounds.Project).OrderBy(static dossier => dossier.Id)],
            DossierIdentity);
        Places places = Measure(listed, listed with { Entries = [] }, request, s_emptyDossiersBytes);
        return new(places.First(listed), places.Next);
    }

    /// <summary>
    /// Cuts one page of the catalog, and reads from the storage only the entries that the page needs.
    /// </summary>
    /// <param name="indexes">Reads the indexes, behind the key of an index.</param>
    /// <param name="workspaces">Reads the workspaces, behind the ID of a workspace.</param>
    /// <param name="request">The size and the start of the page.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The page: indexes first, in the order of the readers, and workspaces after the last index.</returns>
    /// <exception cref="IndexRuleException">The cursor of the request cannot be one of the catalog.</exception>
    public static async Task<IndexCatalogPage> CutAsync(IndexListReader<CatalogIndexKey?, IndexEntry> indexes,
        IndexListReader<Guid?, IndexWorkspace> workspaces, IndexPageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(indexes);
        ArgumentNullException.ThrowIfNull(workspaces);
        ArgumentNullException.ThrowIfNull(request);
        (CatalogIndexKey? Index, Guid? Workspace) after = Split(request) switch
        {
            null => (null, null),
            (Indexes, var identity) => (CatalogKey(identity), null),
            (Workspaces, var identity) => (null, Id(identity)),
            _ => throw Refused(),
        };
        int largest = Largest(request);
        var first = new Reading<CatalogIndexKey?, IndexEntry>(Bounded(indexes, ListEntryBounds.Project), Indexes, IndexIdentity,
            static index => new CatalogIndexKey(index.WorkspaceId, index.ShortKey), after.Index, Count(largest, s_smallestIndexBytes), after.Workspace is not null);
        var second = new Reading<Guid?, IndexWorkspace>(workspaces, Workspaces, WorkspaceIdentity, static workspace => workspace.Id,
            after.Workspace, Count(largest, s_smallestWorkspaceBytes), false);
        Body body = await TakeAsync(first, second, s_emptyCatalogBytes, largest, cancellationToken).ConfigureAwait(false);
        return new(second.Taken, first.Taken, body.Next);
    }

    /// <summary>
    /// Cuts one page of the sources of an index, and reads from the storage only the entries that the page needs.
    /// </summary>
    /// <param name="documents">Reads the documents of the index, behind the ID of a document.</param>
    /// <param name="folders">Reads the folders of the index, behind the ID of a folder.</param>
    /// <param name="request">The size and the start of the page.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The page: documents first, in the order of the readers, and folders after the last document.</returns>
    /// <exception cref="IndexRuleException">The cursor of the request cannot be one of these sources.</exception>
    public static async Task<IndexSourcesPage> CutAsync(IndexListReader<string?, IndexDocument> documents,
        IndexListReader<Guid?, IndexFolder> folders, IndexPageRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(documents);
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(request);
        (string? Document, Guid? Folder) after = Split(request) switch
        {
            null => (null, null),
            (Documents, var identity) => (identity, null),
            (Folders, var identity) => (null, Id(identity)),
            _ => throw Refused(),
        };
        int largest = Largest(request);
        var first = new Reading<string?, IndexDocument>(Bounded(documents, ListEntryBounds.Project), Documents, DocumentIdentity, static document => document.Id,
            after.Document, Count(largest, s_smallestDocumentBytes), after.Folder is not null);
        var second = new Reading<Guid?, IndexFolder>(Bounded(folders, ListEntryBounds.Project), Folders, FolderIdentity, static folder => folder.Id,
            after.Folder, Count(largest, s_smallestFolderBytes), false);
        Body body = await TakeAsync(first, second, s_emptySourcesBytes, largest, cancellationToken).ConfigureAwait(false);
        return new(second.Taken, first.Taken, body.Next);
    }

    /// <summary>
    /// Cuts one page of the dossiers of an index, and reads from the storage only the entries that the page needs.
    /// </summary>
    /// <param name="dossiers">Reads the dossiers of the index, behind the ID of a dossier.</param>
    /// <param name="request">The size and the start of the page.</param>
    /// <param name="cancellationToken">Cancels the reads.</param>
    /// <returns>The page, in the order of the reader.</returns>
    /// <exception cref="IndexRuleException">The cursor of the request cannot be one of a list of dossiers.</exception>
    public static async Task<IndexDossiersPage> CutAsync(IndexListReader<Guid?, DossierEntry> dossiers, IndexPageRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dossiers);
        ArgumentNullException.ThrowIfNull(request);
        Guid? after = Split(request) switch
        {
            null => null,
            (Dossiers, var identity) => Id(identity),
            _ => throw Refused(),
        };
        int largest = Largest(request);
        int count = Count(largest, s_smallestDossierBytes);
        IndexListReader<Guid?, DossierEntry> bounded = Bounded(dossiers, ListEntryBounds.Project);
        var listed = new Reading<Guid?, DossierEntry>(bounded, Dossiers, DossierIdentity, static dossier => dossier.Id, after, count, false);
        // An answer with one list is measured as one whose second list is empty.
        var none = new Reading<Guid?, DossierEntry>(bounded, Dossiers, DossierIdentity, static dossier => dossier.Id, null, count, true);
        Body body = await TakeAsync(listed, none, s_emptyDossiersBytes, largest, cancellationToken).ConfigureAwait(false);
        return new(listed.Taken, body.Next);
    }

    // Apply the same projections as Cut before measuring a page, including its first entry.
    private static IndexListReader<TKey, TEntry> Bounded<TKey, TEntry>(IndexListReader<TKey, TEntry> reader, Func<TEntry, TEntry> project) =>
        async (key, wanted, token) => [.. (await reader(key, wanted, token).ConfigureAwait(false)).Select(project)];

    // The first entry may exceed the requested size so even a one-byte request makes progress.
    private static Places Measure<TFirst, TSecond>(Listed<TFirst> first, Listed<TSecond> second, IndexPageRequest request, int emptyBytes)
    {
        int total = first.Entries.Count + second.Entries.Count;
        int start = request.After is { } after ? Start(first, second, after) : 0;
        var body = new Body(emptyBytes, Largest(request));
        int end = start;
        while (end < total)
        {
            bool inFirst = end < first.Entries.Count;
            int entry = inFirst ? Bytes(first.Entries[end]) : Bytes(second.Entries[end - first.Entries.Count]);
            string? cursor = end + 1 == total ? null
                : inFirst ? first.Cursor(end) : second.Cursor(end - first.Entries.Count);
            if (!body.TryAdd(entry, end == first.Entries.Count, cursor))
            {
                break;
            }

            end++;
        }

        return new(start, end, first.Entries.Count, body.Next);
    }

    // Takes entries of the first list and then of the second for as long as the body stays within the size.
    private static async Task<Body> TakeAsync<TFirstKey, TFirst, TSecondKey, TSecond>(Reading<TFirstKey, TFirst> first,
        Reading<TSecondKey, TSecond> second, int emptyBytes, int largest, CancellationToken cancellationToken)
    {
        var body = new Body(emptyBytes, largest);
        if (await first.TakeAsync(body, token => second.HasAsync(0, token), cancellationToken).ConfigureAwait(false))
        {
            await second.TakeAsync(body, static _ => Task.FromResult(false), cancellationToken).ConfigureAwait(false);
        }

        return body;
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

        return found >= 0 ? found + 1 : throw Refused();
    }

    // The tag and the identity of the cursor of a request, or null for the first page.
    private static (char Tag, string Identity)? Split(IndexPageRequest request) => request.After switch
    {
        null => null,
        { Length: > 2 } after when after[1] == '.' => (after[0], after[2..]),
        _ => throw Refused(),
    };

    // A GUID in a cursor is written in the form "D" and read only in that form, exactly.
    private static Guid Id(string identity) =>
        Guid.TryParseExact(identity, "D", out Guid id) && string.Equals(id.ToString("D"), identity, StringComparison.Ordinal) ? id : throw Refused();

    // The identity of an index is the ID of its workspace, a dot and its short key. An ID holds no dot.
    private static CatalogIndexKey CatalogKey(string identity) => identity.IndexOf('.', StringComparison.Ordinal) is var dot and > 0 && dot < identity.Length - 1
        ? new(Id(identity[..dot]), identity[(dot + 1)..])
        : throw Refused();

    private static IndexRuleException Refused() =>
        new("The list cannot be continued from this place. Read it again from the start.", IndexPageRequest.AfterName);

    private static string IndexIdentity(IndexEntry index) => $"{index.WorkspaceId:D}.{index.ShortKey}";

    private static string WorkspaceIdentity(IndexWorkspace workspace) => workspace.Id.ToString("D");

    private static string DocumentIdentity(IndexDocument document) => document.Id;

    private static string FolderIdentity(IndexFolder folder) => folder.Id.ToString("D");

    private static string DossierIdentity(DossierEntry dossier) => dossier.Id.ToString("D");

    private static int Largest(IndexPageRequest request) => Math.Min(request.MaxBytes, MaximumPageBytes);

    // The entries that fill the page at the smallest size of an entry, the one taken unmeasured, and the one that says
    // whether another follows.
    private static int Count(int largest, int smallest) => Math.Min(MaximumRead, (largest / smallest) + 2);

    /// <summary>
    /// Measures the actual wire encoding, including escaped characters.
    /// </summary>
    internal static int Bytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web).Length;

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

    // The body of a page as entries are added to it: the rule by which both ways measure a page.
    private sealed class Body(int emptyBytes, int largest)
    {
        private long _entries;
        private int _count;

        // The cursor of the last entry added, or null when nothing follows it or nothing was added.
        internal string? Next { get; private set; }

        // Whether the body stays within the size with the entry added and the cursor it then names. The first entry
        // always fits.
        internal bool Fits(int entry, bool firstOfItsList, string? cursor) =>
            _count == 0 || emptyBytes - s_noCursorBytes + Bytes(cursor) + With(entry, firstOfItsList) <= largest;

        internal bool TryAdd(int entry, bool firstOfItsList, string? cursor)
        {
            if (!Fits(entry, firstOfItsList, cursor))
            {
                return false;
            }

            _entries = With(entry, firstOfItsList);
            _count++;
            Next = cursor;
            return true;
        }

        // Every entry but the first of its list in this page follows a comma.
        private long With(int entry, bool firstOfItsList) => _entries + entry + (_count == 0 || firstOfItsList ? 0 : 1);
    }

    // One list of an answer as it is read from its reader for one page: the entries read behind the start of the page,
    // of which the first ones are taken.
    private sealed class Reading<TKey, TEntry>(IndexListReader<TKey, TEntry> reader, char tag, Func<TEntry, string> identity,
        Func<TEntry, TKey> key, TKey after, int count, bool ended)
    {
        private readonly List<TEntry> _read = [];
        private TKey _after = after;
        private bool _ended = ended;
        private int _taken;

        // The entries of this list on the page.
        internal TEntry[] Taken => [.. _read.Take(_taken)];

        // Whether the list holds an entry at the place behind the start of the page; reads more when it must.
        internal async Task<bool> HasAsync(int place, CancellationToken cancellationToken)
        {
            while (place >= _read.Count && !_ended)
            {
                IReadOnlyList<TEntry> entries = await reader(_after, count, cancellationToken).ConfigureAwait(false);
                _read.AddRange(entries);
                _ended = entries.Count < count;
                if (entries.Count > 0)
                {
                    _after = key(entries[^1]);
                }
            }

            return place < _read.Count;
        }

        // Takes entries for as long as the body stays within the size, and says whether the list ended on the page.
        // Whether another entry follows is asked only of an entry that fits when nothing follows it, as a cursor is
        // never shorter than no cursor.
        internal async Task<bool> TakeAsync(Body body, Func<CancellationToken, Task<bool>> followsAfterList, CancellationToken cancellationToken)
        {
            while (await HasAsync(_taken, cancellationToken).ConfigureAwait(false))
            {
                TEntry entry = _read[_taken];
                int bytes = Bytes(entry);
                bool firstOfItsList = _taken == 0;
                if (!body.Fits(bytes, firstOfItsList, null))
                {
                    return false;
                }

                bool follows = await HasAsync(_taken + 1, cancellationToken).ConfigureAwait(false)
                    || await followsAfterList(cancellationToken).ConfigureAwait(false);
                if (!body.TryAdd(bytes, firstOfItsList, follows ? $"{tag}.{identity(entry)}" : null))
                {
                    return false;
                }

                _taken++;
            }

            return true;
        }
    }
}
