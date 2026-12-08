using System.Text.Json.Serialization;
using ModelContextProtocol;

namespace Epic.Mcp;

/// <summary>
/// Signals that the configured caller may not invoke an action.
/// </summary>
/// <remarks>
/// Distinct from <see cref="UnauthorizedAccessException"/>, which the runtime raises for file and
/// operating system access failures; the two must never be confused by hosts or tool adapters.
/// </remarks>
/// <param name="action">Ordinal action identifier that was denied.</param>
public sealed class CapabilityDeniedException(string action) : Exception("Capability is not authorized.")
{
    /// <summary>
    /// Identifies the denied action for diagnostics; it is never shown to the caller.
    /// </summary>
    public string Action { get; } = action;
}

/// <summary>
/// Signals that the configured operation budget has no permit left for this call.
/// </summary>
/// <remarks>
/// Derives from <see cref="McpException"/> so the SDK forwards <see cref="Text"/> to the MCP client.
/// </remarks>
public sealed class OperationBudgetExceededException() : McpException(Text)
{
    /// <summary>
    /// The one message every budget rejection carries.
    /// </summary>
    public const string Text = "Request limit exceeded. Retry later.";
}

/// <summary>
/// Classifies a module operation failure so hosts map it to a status without reading message text.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ModuleFailure>))]
public enum ModuleFailure
{
    /// <summary>
    /// The caller is not allowed to invoke the requested action.
    /// </summary>
    Forbidden,
    /// <summary>
    /// The operation or publication budget refused the attempt before dispatch.
    /// </summary>
    Throttled,
    /// <summary>
    /// The caller's input or request state is invalid.
    /// </summary>
    Validation,
    /// <summary>
    /// The addressed entity does not exist in the selected scope.
    /// </summary>
    NotFound,
    /// <summary>
    /// The request conflicts with retained state, for example a newer version or a reused key.
    /// </summary>
    Conflict,
    /// <summary>
    /// A dependency is unavailable or holds invalid data; the write did not happen.
    /// </summary>
    Unavailable,
    /// <summary>
    /// The write may or may not have committed; the caller must reconcile with the same operation key.
    /// </summary>
    OutcomeUnknown
}

/// <summary>
/// Carries a typed module failure to MCP clients and HTTP hosts.
/// </summary>
/// <remarks>
/// Derives from <see cref="McpException"/> so the SDK forwards the message to the MCP client while
/// the host selects the HTTP status from <see cref="Failure"/>.
/// </remarks>
/// <param name="failure">Typed classification used for status mapping.</param>
/// <param name="message">Caller-readable message without secrets or internal paths.</param>
/// <param name="innerException">Original failure retained for server-side diagnostics.</param>
public sealed class ModuleOperationException(ModuleFailure failure, string message, Exception? innerException = null)
    : McpException(message, innerException)
{
    /// <summary>
    /// Exposes the classification independently of message wording.
    /// </summary>
    public ModuleFailure Failure { get; } = failure;
}

/// <summary>
/// Names the stable module error codes that operators and clients may match on.
/// </summary>
public static class ModuleErrorCodes
{
    /// <summary>
    /// Storage or a dependency is unavailable or holds invalid data.
    /// </summary>
    public const string Unavailable = "MOD101";

    /// <summary>
    /// A write outcome is uncertain and must be reconciled with the same operation key.
    /// </summary>
    public const string OutcomeUnknown = "MOD102";

    /// <summary>
    /// The caller's input or request state is invalid.
    /// </summary>
    public const string Validation = "MOD103";

    /// <summary>
    /// The addressed entity does not exist in the selected scope.
    /// </summary>
    public const string NotFound = "MOD104";

    /// <summary>
    /// The request conflicts with retained state.
    /// </summary>
    public const string Conflict = "MOD105";

    /// <summary>
    /// The caller is not allowed to invoke the requested action.
    /// </summary>
    public const string Forbidden = "MOD106";

    /// <summary>
    /// The operation or publication budget refused the attempt before dispatch.
    /// </summary>
    public const string Throttled = "MOD107";

    /// <summary>
    /// Derives the external code from the typed failure independently of its message.
    /// </summary>
    public static string For(ModuleFailure failure) => failure switch
    {
        ModuleFailure.Unavailable => Unavailable,
        ModuleFailure.OutcomeUnknown => OutcomeUnknown,
        ModuleFailure.Validation => Validation,
        ModuleFailure.NotFound => NotFound,
        ModuleFailure.Conflict => Conflict,
        ModuleFailure.Forbidden => Forbidden,
        ModuleFailure.Throttled => Throttled,
        _ => throw new ArgumentOutOfRangeException(nameof(failure))
    };
}

/// <summary>
/// Describes a known application failure without exposing the original exception.
/// </summary>
/// <param name="Code">The stable machine-readable code.</param>
/// <param name="Failure">The classification used for transport and recovery decisions.</param>
/// <param name="Message">The safe explanation for the caller.</param>
/// <param name="WriteOutcome">The settled write outcome, or null when the operation has no stated outcome.</param>
public sealed record ToolFailure(string Code, ModuleFailure Failure, string Message, WriteOutcome? WriteOutcome)
{
    /// <summary>
    /// Builds the same failure details for both MCP results and HTTP responses.
    /// </summary>
    public static ToolFailure Create(ModuleFailure failure, string message, WriteOutcome? outcome = null) =>
        new(ModuleErrorCodes.For(failure), failure, message, outcome);

    /// <summary>
    /// States what a classified refusal established about a write attempt.
    /// </summary>
    public static WriteOutcome? OutcomeFor(ModuleFailure failure, bool writes) => writes
        ? failure == ModuleFailure.OutcomeUnknown ? Epic.Mcp.WriteOutcome.Unknown : Epic.Mcp.WriteOutcome.Rejected
        : null;
}
