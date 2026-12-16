namespace Epic.Designer.Contracts;

/// <summary>
/// Reports an invalid Designer command or source selection.
/// </summary>
public sealed class DesignerValidationException(string message) : Exception(message);

/// <summary>
/// Reports a stale edit, incompatible link, or conflicting replay.
/// </summary>
/// <param name="message">The reconciliation message.</param>
/// <param name="innerException">The storage error that caused the conflict, if any.</param>
/// <param name="reason">What the conflict is, for a caller that answers each kind in its own way.</param>
public sealed class DesignerConflictException(string message, Exception? innerException = null,
    DesignerConflictReason reason = DesignerConflictReason.Changed) : Exception(message, innerException)
{
    /// <summary>
    /// Creates the report of a conflict of a known kind, without a storage error behind it.
    /// </summary>
    /// <param name="message">The reconciliation message.</param>
    /// <param name="reason">What the conflict is.</param>
    public DesignerConflictException(string message, DesignerConflictReason reason) : this(message, null, reason)
    {
    }

    /// <summary>
    /// Gets what the conflict is. <see cref="DesignerConflictReason.Changed"/> unless the thrower knows better.
    /// </summary>
    public DesignerConflictReason Reason { get; } = reason;
}

/// <summary>
/// Names what a <see cref="DesignerConflictException"/> is, so that a caller tells the kinds apart without reading its words.
/// </summary>
public enum DesignerConflictReason
{
    /// <summary>
    /// What the edit read changed since: another version, or a thing that is gone. Reading it again helps.
    /// </summary>
    Changed,

    /// <summary>
    /// A thing that the request creates exists already.
    /// </summary>
    AlreadyExists,

    /// <summary>
    /// A requirement ID exists with other wording than the request gives.
    /// </summary>
    DifferentWording,

    /// <summary>
    /// The process step is retired, and only an active step takes the change.
    /// </summary>
    StepRetired,

    /// <summary>
    /// The step belongs to another flow, and a step cannot move.
    /// </summary>
    StepInOtherFlow,

    /// <summary>
    /// The scenario has a flow already, or the new flow ID is in use.
    /// </summary>
    FlowAssigned,

    /// <summary>
    /// The idempotency key of the change was used for a change with other content.
    /// </summary>
    KeyReused
}

/// <summary>
/// Reports a model or provider resource outside the caller's visible scope.
/// </summary>
public sealed class DesignerNotFoundException(string message) : Exception(message);

/// <summary>
/// Reports that configured source data could not be verified.
/// </summary>
/// <param name="message">The text a caller may see.</param>
/// <param name="innerException">The provider or transport failure behind the report, when there is one.</param>
public sealed class DesignerSourceException(string message, Exception? innerException = null) : Exception(message, innerException);

/// <summary>
/// Reports a storage failure and whether a write may have committed.
/// </summary>
/// <param name="message">The text a caller may see.</param>
/// <param name="outcomeUnknown">True when the failure came after the commit was attempted.</param>
/// <param name="innerException">The storage failure behind the report, when there is one.</param>
public sealed class DesignerStorageException(string message, bool outcomeUnknown, Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>
    /// Tells callers to verify the retained state before retrying.
    /// </summary>
    public bool OutcomeUnknown { get; } = outcomeUnknown;

    /// <summary>
    /// Tells that the request is committed, but the receipt that is kept of it cannot be read. No later send of the same
    /// request gets another answer, so the caller reads the model to see what the request stored.
    /// </summary>
    public bool ReceiptDamaged { get; init; }
}
