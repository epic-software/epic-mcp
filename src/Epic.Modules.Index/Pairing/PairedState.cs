namespace Epic.Modules.Index.Pairing;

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
    /// Both hold it: a folder with the same name, a document with the same ID and size, a dossier with the same newest
    /// revision. The content of a document is compared as well when a dossier that differs between the places names it.
    /// For any other document the ID and the size are all that was compared.
    /// </summary>
    Same,

    /// <summary>
    /// A dossier whose newest revision on the host is a revision that this PC also holds, with a newer one on this PC.
    /// </summary>
    LocalAhead,

    /// <summary>
    /// A dossier whose newest revision on this PC is a revision that the host also holds, with a newer one on the host.
    /// The host also counts as ahead when it holds the version of this PC under the ID that a publish of the person's
    /// own version gives it, which is so after such a publish stopped before this PC saved that revision.
    /// </summary>
    HostAhead,

    /// <summary>
    /// A dossier where neither newest revision is a revision of the other place. Nothing merges: the person chooses.
    /// </summary>
    ChangedInBoth,

    /// <summary>
    /// Two documents with the same folder and filename and different IDs, or one document ID with two sizes or two
    /// contents. Neither a publish nor a fetch touches it, and a dossier that names it is left as well.
    /// </summary>
    Clash
}
