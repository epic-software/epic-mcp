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
}

/// <summary>
/// Applies the Index module's one failure policy to every tool.
/// </summary>
internal static class IndexToolEnvelope
{
    /// <summary>
    /// Shared envelope: argument, format, conflict and storage faults reach the caller; programming errors propagate.
    /// </summary>
    internal static ToolEnvelope Instance { get; } = new("Index access is not authorized.", error =>
        error is ArgumentException or FormatException or IndexConflictException or IndexStorageException,
        error => error is IndexStorageException storage ? ToolResults.Error(storage.Message, null, storage) : null);
}
