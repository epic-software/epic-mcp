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
    /// <param name="error">A failure for which <see cref="Refuses"/> is true.</param>
    /// <returns>The refusal.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The failure is none that a request refuses with.</exception>
    internal static RequestResult.Refused Of(Exception error) => error switch
    {
        DesignerValidationException broken => new(RequestCode.RuleViolated, broken.Message)
        {
            Next = "Read the rules of the fields in the contract, correct the request and send it again."
        },
        DesignerConflictException conflict => new(RequestCode.HeadChanged, conflict.Message)
        {
            Next = "Read what the request changes again, and send it with the current version as expectedVersion.",
            Cause = conflict
        },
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
        DesignerStorageException unavailable => new(RequestCode.StorageUnavailable, unavailable.Message)
        {
            Cause = unavailable
        },
        _ => throw new ArgumentOutOfRangeException(nameof(error), $"A request does not refuse with a failure of the type '{error?.GetType().Name}'.")
    };
}
