using Epic.Index;
using Epic.Index.Domain;
using Epic.Mcp;
using Epic.Modules.Index.Pairing;

namespace Epic.Modules.Index;

/// <summary>
/// The Index module's one policy for turning a failure of an Index operation into a failure a caller can act on.
/// </summary>
/// <remarks>
/// <para>
/// It is public so that another surface over the same operations, such as an HTTP API of a host, reports the same
/// failure kinds as the tools do.
/// </para>
/// <para>
/// A caller that acts on a refusal goes by its kind and its member and never by its words, because the words can be
/// those of a host. The member of a broken rule is passed on only where a caller acts on it: a pairing without a
/// host, a plan that no longer holds, and an operation that the host does not offer.
/// </para>
/// </remarks>
public static class IndexFailures
{
    /// <summary>
    /// What a caller without the demanded permission is told.
    /// </summary>
    public const string DeniedMessage = "Index access is not authorized.";

    /// <summary>
    /// What a caller without the permission to write to the host is told.
    /// </summary>
    internal const string ShareDenied = "This installation may not write to the host. Nothing was stored.";

    /// <summary>
    /// What such a caller is told by a tool whose call could have named the storage on this PC.
    /// </summary>
    internal const string ShareDeniedByStorage = ShareDenied + " A write with storage local is still possible.";

    /// <summary>
    /// Classifies a failure of an Index operation.
    /// </summary>
    /// <param name="error">The failure.</param>
    /// <returns>
    /// The failure kind and message, or <see langword="null"/> for a failure that Index does not know and for the denial
    /// of an action that <see cref="DeniedMessage"/> speaks for.
    /// </returns>
    public static ModuleOperationFailure? Classify(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return error switch
        {
            // Only local Epic gives a rule one of these names. A refusal that came from a host has none, whatever it says.
            IndexRuleException { Member: PairingRefusals.Connection or PairingRefusals.Plan or IIndexOffer.RefusedMember } refusal =>
                new(ModuleFailure.Validation, error.Message) { Member = refusal.Member },
            IndexRuleException => new(ModuleFailure.Validation, error.Message),
            // The permission to write to the host is one of its own. Without it every other use of Index still works.
            CapabilityDeniedException { Action: IndexActions.Share } => new(ModuleFailure.Forbidden, ShareDenied, error),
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

    /// <summary>
    /// Classifies a failure of a write by a tool that takes a storage.
    /// </summary>
    /// <remarks>
    /// Only such a tool can point a caller who may not write to the host at this PC: the same call with another
    /// storage works. A publish has no storage to name, so it gets the shorter message of <see cref="Classify"/>.
    /// </remarks>
    /// <param name="error">The failure.</param>
    /// <returns>The failure kind and message, or <see langword="null"/> for a failure that Index does not know.</returns>
    internal static ModuleOperationFailure? ClassifyWriteByStorage(Exception error) =>
        error is CapabilityDeniedException { Action: IndexActions.Share }
            ? new(ModuleFailure.Forbidden, ShareDeniedByStorage, error)
            : Classify(error);
}
