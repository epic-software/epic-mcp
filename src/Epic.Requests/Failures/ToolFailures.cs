using System.Text.Json.Serialization;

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
/// Captures what a module classifier established about a failure before a transport formats it.
/// </summary>
/// <param name="Failure">The module's classification.</param>
/// <param name="Message">Caller-readable message without secrets or internal paths.</param>
/// <param name="Cause">The original failure for local diagnostics only.</param>
/// <param name="WriteOutcome">Evidence from the operation that takes precedence over the invocation default.</param>
/// <param name="Member">The input member the failure is about, where a caller needs it to tell two failures of one kind apart.</param>
public sealed record ModuleOperationFailure(ModuleFailure Failure, string Message, Exception? Cause = null, WriteOutcome? WriteOutcome = null,
    string? Member = null);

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
    /// Names the input member the failure is about, where a caller needs it to tell two failures of one kind apart.
    /// </summary>
    /// <value>The member, or null when the operation names none. JSON leaves a null out.</value>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Member { get; init; }

    /// <summary>
    /// Builds the same failure details for both MCP results and HTTP responses.
    /// </summary>
    /// <param name="failure">The classification.</param>
    /// <param name="message">The safe explanation for the caller.</param>
    /// <param name="outcome">The settled write outcome, or null when the operation has no stated outcome.</param>
    /// <param name="member">The input member the failure is about, or null.</param>
    /// <returns>The failure with the code of its classification.</returns>
    public static ToolFailure Create(ModuleFailure failure, string message, WriteOutcome? outcome = null, string? member = null) =>
        new(ModuleErrorCodes.For(failure), failure, message, outcome) { Member = member };
}
