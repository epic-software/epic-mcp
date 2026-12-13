using Epic.Index;
using Epic.Index.Domain;
using Epic.Mcp;

namespace Epic.Modules.Index;

/// <summary>
/// The Index module's one policy for turning a failure of an Index operation into a failure a caller can act on.
/// </summary>
/// <remarks>
/// It is public so that another surface over the same operations, such as an HTTP API of a host, reports the same
/// failure kinds as the tools do.
/// </remarks>
public static class IndexFailures
{
    /// <summary>
    /// What a caller without the demanded permission is told.
    /// </summary>
    public const string DeniedMessage = "Index access is not authorized.";

    /// <summary>
    /// Classifies a failure of an Index operation.
    /// </summary>
    /// <param name="error">The failure.</param>
    /// <returns>The failure kind and message, or <see langword="null"/> for a failure that Index does not know.</returns>
    public static ModuleOperationFailure? Classify(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error switch
        {
            IndexRuleException => new(ModuleFailure.Validation, error.Message),
            // Whoever keeps the data refused the person. Nothing was carried out.
            IndexAccessDeniedException => new(ModuleFailure.Forbidden, error.Message),
            UploadDestinationNotFoundException => new(ModuleFailure.NotFound, error.Message) { WriteOutcome = WriteOutcome.NotCommitted },
            UploadConflictException => new(ModuleFailure.Conflict, error.Message) { WriteOutcome = WriteOutcome.NotCommitted },
            IndexNotFoundException => new(ModuleFailure.NotFound, error.Message),
            IndexConflictException conflict => new(ModuleFailure.Conflict, error.Message) { Member = conflict.Member },
            // The store distinguishes a failed admission or save from a commit whose acknowledgement was lost.
            IndexCommitUnknownException => new(ModuleFailure.OutcomeUnknown, error.Message, error),
            // The storage asked to slow down and carried nothing out. Its message names the time to wait, as the message
            // of a spent budget does, and the failure carries it for a caller that reads the time itself.
            IndexThrottledException throttled => new(ModuleFailure.Throttled, error.Message, error, throttled.WriteOutcome),
            // What the keeper of the data stated about the write stands above the default for a failed attempt.
            IndexStorageException storage => new(ModuleFailure.Unavailable, error.Message, error, storage.WriteOutcome),
            _ => null
        };
    }
}
