using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// Builds the refusals that the request types of Designer share, and turns the failures of the Designer services
/// into them.
/// </summary>
/// <remarks>
/// <para>
/// A failure of a service says nothing of an earlier send of the same request: a conflict can come from a send that
/// committed at the same moment, and a failure of the storage can come before the record of requests was read. So
/// every refusal here is <see cref="RequestOutcome.Rejected"/>, except a storage failure after the commit was
/// tried, which is <see cref="RequestOutcome.Unknown"/>.
/// </para>
/// <para>
/// A validation failure of a service names no member, so its refusal names no field. Nothing is read from the words
/// of a message.
/// </para>
/// </remarks>
internal static class DesignerRefusals
{
    /// <summary>
    /// Refuses a request whose ID is kept for a request with other content.
    /// </summary>
    /// <returns>The refusal.</returns>
    internal static RequestResult.Refused RequestIdReused() =>
        new(RequestCode.RequestIdReused, "This request ID was already used for a different request.")
        {
            Next = "Send a changed request with a new requestId. Reuse a requestId only to repeat the identical request."
        };

    /// <summary>
    /// Refuses a request whose preconditions or input break a rule that the handler checks.
    /// </summary>
    /// <param name="field">The path of the field in the request, such as <c>input.parentFlowId</c>.</param>
    /// <param name="message">What is wrong.</param>
    /// <param name="next">What the caller does now.</param>
    /// <returns>The refusal.</returns>
    internal static RequestResult.Refused InvalidInput(string field, string message, string next) =>
        new(RequestCode.InvalidInput, message) { Field = field, Next = next };

    /// <summary>
    /// Tells whether a failure is one that <see cref="Of"/> turns into a refusal.
    /// </summary>
    /// <param name="error">The failure of a service or of the store.</param>
    /// <returns>True for a validation, a conflict, a missing thing and a failure of the storage.</returns>
    internal static bool Refuses(Exception error) =>
        error is DesignerValidationException or DesignerConflictException or DesignerNotFoundException or DesignerStorageException;

    /// <summary>
    /// Turns a failure of a service or of the store into the refusal of the request.
    /// </summary>
    /// <remarks>
    /// A conflict is answered by its <see cref="DesignerConflictReason"/>: a thing that changed since it was read is a
    /// changed head, a thing that exists already is <see cref="RequestCode.AlreadyExists"/>, an idempotency key that
    /// another change used is a reused request ID, and a step that cannot take the change breaks a rule.
    /// </remarks>
    /// <param name="error">A failure for which <see cref="Refuses"/> is true.</param>
    /// <param name="request">What the request type can do, which decides the advice of a refusal.</param>
    /// <returns>The refusal.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The failure is none that a request refuses with.</exception>
    internal static RequestResult.Refused Of(Exception error, DesignerRefusalContext request) => error switch
    {
        DesignerValidationException broken => new(RequestCode.RuleViolated, broken.Message)
        {
            Next = "Read the rules of the fields in the contract, correct the request and send it again."
        },
        DesignerConflictException conflict => Conflict(conflict, request),
        DesignerNotFoundException missing => new(RequestCode.NotFound, missing.Message)
        {
            Next = "Read the workspace again and send the request to the address of something that exists."
        },
        DesignerStorageException { OutcomeUnknown: true } unknown => new(RequestCode.OutcomeUnknown, unknown.Message)
        {
            Outcome = RequestOutcome.Unknown,
            Next = "Send the same request again with the same requestId. That settles whether it was applied.",
            Cause = unknown
        },
        DesignerStorageException { ReceiptDamaged: true } damaged => new(RequestCode.StorageUnavailable, damaged.Message)
        {
            Retry = RequestRetry.Refresh,
            Next = "Read the workspace to see what the request stored. Send a new request only for what is missing there.",
            Cause = damaged
        },
        DesignerStorageException unavailable => new(RequestCode.StorageUnavailable, unavailable.Message)
        {
            Cause = unavailable
        },
        _ => throw new ArgumentOutOfRangeException(nameof(error), $"A request does not refuse with a failure of the type '{error?.GetType().Name}'.")
    };

    private static RequestResult.Refused Conflict(DesignerConflictException conflict, DesignerRefusalContext request) => conflict.Reason switch
    {
        DesignerConflictReason.AlreadyExists => new(RequestCode.AlreadyExists, conflict.Message)
        {
            Current = request.Current,
            Next = "Read what exists and change it with the request type that edits it, or send a new request with another ID and a new requestId.",
            Cause = conflict
        },
        DesignerConflictReason.DifferentWording => new(RequestCode.AlreadyExists, conflict.Message)
        {
            Current = request.Current,
            Next = "Leave description out to use the requirement as it is worded, or change its wording with designer.edit_requirement first.",
            Cause = conflict
        },
        DesignerConflictReason.FlowAssigned => new(RequestCode.AlreadyExists, conflict.Message)
        {
            Field = $"{RequestEnvelope.Names.Input}.newProcessFlowId",
            Next = "Leave newProcessFlowId out, or send a new unused flow ID. To give a scenario that has a flow another one, use designer.set_scenario_flow.",
            Cause = conflict
        },
        DesignerConflictReason.KeyReused => RequestIdReused() with { Cause = conflict },
        DesignerConflictReason.StepRetired => new(RequestCode.RuleViolated, conflict.Message)
        {
            Field = request.StepField,
            Next = "Read the flow again and use an active step. A retired step stays as it is.",
            Cause = conflict
        },
        DesignerConflictReason.StepInOtherFlow => new(RequestCode.RuleViolated, conflict.Message)
        {
            Next = "Give a new step a new UUID, and change a step of another flow with a request to that flow.",
            Cause = conflict
        },
        _ => new(RequestCode.HeadChanged, conflict.Message)
        {
            Next = request.ChecksVersion
                ? "Read what the request changes again, and send it with the current version as expectedVersion."
                : "Read what the request changes again, and send a new request with a new requestId that is built on what you read.",
            Cause = conflict
        }
    };
}
