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
