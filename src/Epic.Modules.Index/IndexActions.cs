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
    /// Shares the boundary for admitted input, conflicts and classified storage failures.
    /// </summary>
    internal static ToolEnvelope Instance { get; } = new("Index access is not authorized.", Classify);

    /// <summary>
    /// Classifies a failure the caller may be told about; this is the only place that knows the wire classification of an Index failure.
    /// </summary>
    /// <param name="error">The failure of an application operation.</param>
    /// <returns>The typed failure with its caller-readable message, or null when the failure must not reach the caller.</returns>
    internal static ModuleOperationFailure? Classify(Exception error) => error switch
    {
        IndexRuleException => new(ModuleFailure.Validation, error.Message),
        UploadDestinationNotFoundException => new(ModuleFailure.NotFound, error.Message) { WriteOutcome = WriteOutcome.NotCommitted },
        UploadConflictException => new(ModuleFailure.Conflict, error.Message) { WriteOutcome = WriteOutcome.NotCommitted },
        IndexNotFoundException => new(ModuleFailure.NotFound, error.Message),
        IndexConflictException => new(ModuleFailure.Conflict, error.Message),
        // The store distinguishes a failed admission or save from a commit whose acknowledgement was lost.
        IndexCommitUnknownException => new(ModuleFailure.OutcomeUnknown, error.Message, error),
        IndexStorageException => new(ModuleFailure.Unavailable, error.Message, error),
        _ => null
    };
}
