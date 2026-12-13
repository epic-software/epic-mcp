using Epic.Index;
using Epic.Index.Domain;
using Epic.Mcp;

namespace Epic.Modules.Index;

/// <summary>
/// Names the capability actions the Index module declares and demands.
/// </summary>
internal static class IndexActions
{
    /// <summary>
    /// Reads catalogs, documents, summaries and dossiers.
    /// </summary>
    internal const string Read = "index.read";

    /// <summary>
    /// Creates indexes and folders, uploads documents and saves summaries and dossiers.
    /// </summary>
    internal const string Write = "index.write";

    /// <summary>
    /// Writes to the indexes on the host, which the people who sign in there share.
    /// </summary>
    /// <remarks>
    /// A write for the connected storage demands this action after <see cref="Write"/>. The host program gives it a
    /// budget of its own, and a PC whose allow-list leaves it out writes to its local indexes only.
    /// </remarks>
    internal const string Share = "index.share";
}

/// <summary>
/// Applies the Index module's one failure policy to every tool.
/// </summary>
internal static class IndexToolEnvelope
{
    /// <summary>
    /// Shares the boundary for admitted input, conflicts and classified storage failures.
    /// </summary>
    internal static ToolEnvelope Instance { get; } = new(IndexFailures.DeniedMessage, IndexFailures.Classify);
}
