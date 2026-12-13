namespace Epic.Index;

/// <summary>
/// Names the capability actions that Index declares and demands.
/// </summary>
/// <remarks>
/// The names live with the application operations, because a request type of Index states the actions it demands
/// and the module that offers Index declares the same names.
/// </remarks>
public static class IndexActions
{
    /// <summary>
    /// Reads catalogs, documents, summaries and dossiers.
    /// </summary>
    public const string Read = "index.read";

    /// <summary>
    /// Creates indexes and folders, uploads documents and saves summaries and dossiers.
    /// </summary>
    public const string Write = "index.write";

    /// <summary>
    /// Writes to the indexes on the host, which the people who sign in there share.
    /// </summary>
    /// <remarks>
    /// A write for the connected storage demands this action after <see cref="Write"/>. The host program gives it a
    /// budget of its own, and a PC whose allow-list leaves it out writes to its local indexes only.
    /// </remarks>
    public const string Share = "index.share";
}
