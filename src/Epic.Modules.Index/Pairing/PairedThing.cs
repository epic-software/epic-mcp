using Epic.Index;

namespace Epic.Modules.Index.Pairing;

/// <summary>
/// Names what kind of thing a comparison, a fetch or a publish speaks of.
/// </summary>
internal enum PairedKind
{
    /// <summary>
    /// The index itself, which is paired by its workspace ID and its short key.
    /// </summary>
    Index,

    /// <summary>
    /// A folder, which is paired by its name as the store compares names.
    /// </summary>
    Folder,

    /// <summary>
    /// A document, which is paired by its ID.
    /// </summary>
    Document,

    /// <summary>
    /// A dossier, which is paired by its ID and compared by its newest revision.
    /// </summary>
    Dossier
}

/// <summary>
/// Names how one thing of an index stands on this PC against the same thing on the host.
/// </summary>
internal enum PairedState
{
    /// <summary>
    /// This PC holds it and the host does not. A publish sends it and a fetch leaves it.
    /// </summary>
    OnlyLocal,

    /// <summary>
    /// The host holds it and this PC does not. A fetch brings it and a publish leaves it.
    /// </summary>
    OnlyOnHost,

    /// <summary>
    /// Both hold it: a folder with the same name, a document with the same ID and size, a dossier with the same newest revision.
    /// </summary>
    Same,

    /// <summary>
    /// A dossier whose newest revision on the host is a revision that this PC also holds, with a newer one on this PC.
    /// </summary>
    LocalAhead,

    /// <summary>
    /// A dossier whose newest revision on this PC is a revision that the host also holds, with a newer one on the host.
    /// </summary>
    HostAhead,

    /// <summary>
    /// A dossier where neither newest revision is a revision of the other place. Nothing merges: the person chooses.
    /// </summary>
    ChangedInBoth,

    /// <summary>
    /// Two documents with the same folder and filename and different IDs, or one document ID with two sizes. Neither a
    /// publish nor a fetch touches it.
    /// </summary>
    Clash
}

/// <summary>
/// Gives one thing of a paired index its state.
/// </summary>
/// <param name="Kind">What kind of thing it is.</param>
/// <param name="Id">
/// What pairs it: the short key of an index, the name of a folder, the ID of a document, or the ID of a dossier in the
/// form with dashes.
/// </param>
/// <param name="Name">What a person calls it: the title of an index or a dossier, the name of a folder, the filename of a document.</param>
/// <param name="State">How it stands on this PC against the host.</param>
/// <param name="LocalRevision">For a dossier that this PC holds, its newest revision there; otherwise <see langword="null"/>.</param>
/// <param name="HostRevision">For a dossier that the host holds, its newest revision there; otherwise <see langword="null"/>.</param>
/// <param name="Folder">For a document, the name of the folder that holds it; otherwise <see langword="null"/>.</param>
/// <param name="Note">For a clash, what clashes, in one sentence; otherwise <see langword="null"/>.</param>
internal sealed record PairedThing(PairedKind Kind, string Id, string Name, PairedState State, Guid? LocalRevision = null,
    Guid? HostRevision = null, string? Folder = null, string? Note = null);

/// <summary>
/// States how an index on this PC stands against the index of the same workspace and short key on the host.
/// </summary>
/// <remarks>
/// It is computed for each call and stored nowhere. Computing it writes nothing in either place. A comparison of one
/// dossier holds that dossier, the documents it names as sources and their folders.
/// </remarks>
/// <param name="Index">The workspace ID and the short key that pair the two.</param>
/// <param name="DossierId">The one dossier that was compared, or <see langword="null"/> for the whole index.</param>
/// <param name="OnThisPc">Whether the local storage holds the index.</param>
/// <param name="OnTheHost">Whether the host holds the index.</param>
/// <param name="WorkspaceOnThisPc">Whether this PC has a workspace with that ID, which a local copy needs.</param>
/// <param name="WorkspaceOnTheHost">Whether the host has a workspace with that ID, which a publish needs.</param>
/// <param name="Things">The index, its folders, its documents and its dossiers, each with its state.</param>
internal sealed record IndexComparison(IndexDestination Index, Guid? DossierId, bool OnThisPc, bool OnTheHost, bool WorkspaceOnThisPc,
    bool WorkspaceOnTheHost, IReadOnlyList<PairedThing> Things);
