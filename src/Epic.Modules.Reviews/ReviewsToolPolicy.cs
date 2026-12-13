using Epic.Mcp;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.PullRequests;
using Epic.Workspace.Contracts;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Epic.Modules.Reviews;

/// <summary>
/// Applies the one authorization and failure contract of the Reviews module to every tool and action.
/// </summary>
/// <remarks>
/// Only the business failures the application declares reach a caller, each with the same classification and
/// the same message whichever tool reports it. Cancellation and programming errors, including
/// <see cref="ArgumentException"/>, propagate to the SDK or the host, which answer with a generic error, so an
/// internal message never reaches a caller by accident.
/// </remarks>
internal static class ReviewsToolPolicy
{
    /// <summary>
    /// The text every Reviews tool answers with when the caller lacks a demanded capability.
    /// </summary>
    internal const string DeniedMessage = "Reviews access is not authorized.";

    private static readonly ModuleInvocation s_invocation = new(DeniedMessage, Classify);
    private static readonly ToolEnvelope s_envelope = new(s_invocation);

    /// <summary>
    /// Classifies a failure the caller may be told about.
    /// </summary>
    /// <param name="error">The failure of an application operation.</param>
    /// <returns>The typed failure with its caller-readable message, or null when the failure must not reach the caller.</returns>
    internal static ModuleOperationFailure? Classify(Exception error) => error switch
    {
        WorkspaceWorktreeException { OutcomeUnknown: true } =>
            new(ModuleFailure.OutcomeUnknown, ModuleErrorCodes.OutcomeUnknown + ": " + error.Message, error),
        ReviewValidationException or WorkspaceWorktreeException => new(ModuleFailure.Validation, error.Message, error),
        ReviewNotFoundException => new(ModuleFailure.NotFound, error.Message, error),
        ReviewConflictException => new(ModuleFailure.Conflict, error.Message, error),
        ReviewStorageException { Failure: ReviewStorageFailure.OutcomeUnknown } =>
            new(ModuleFailure.OutcomeUnknown, ModuleErrorCodes.OutcomeUnknown + ": " + error.Message, error),
        ReviewStorageException => new(ModuleFailure.Unavailable, ModuleErrorCodes.Unavailable + ": " + error.Message, error),
        PullRequestAccessException { Kind: PullRequestFailureKind.Validation } => new(ModuleFailure.Validation, error.Message, error),
        PullRequestAccessException => new(ModuleFailure.Unavailable, error.Message, error),
        _ => null
    };

    /// <summary>
    /// Demands a declared HTTP action and reports its classified result.
    /// </summary>
    internal static ValueTask<ModuleResult<T>> InvokeAsync<T>(ICapabilityAuthorization authorization, ModuleCapability capability,
        Func<ValueTask<T>> operation) =>
        s_invocation.InvokeAsync(authorization, [capability.Action], capability.Writes, operation);

    /// <summary>
    /// Runs an MCP resource read, where the protocol reports failure as an exception.
    /// </summary>
    internal static ValueTask<T> ReadResourceAsync<T>(ICapabilityAuthorization authorization, string action, Func<ValueTask<T>> operation) =>
        s_envelope.RunAsync(authorization, [action], operation, (failure, cause) => throw ResourceFailures.ToException(failure, cause));

    /// <summary>
    /// Demands every listed capability in order, then runs an operation and returns its value as a tool result.
    /// </summary>
    /// <typeparam name="T">The operation result.</typeparam>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="actions">Ordinal capability actions; all must be permitted.</param>
    /// <param name="operation">The application operation to await once.</param>
    /// <param name="writes">Declared write intent when it cannot be inferred from the Reviews actions.</param>
    /// <returns>
    /// The serialized result or the classified failure shared with the module's HTTP actions.
    /// </returns>
    internal static Task<CallToolResult> RunAsync<T>(ICapabilityAuthorization authorization, IReadOnlyList<string> actions, Func<Task<T>> operation, bool? writes = null) =>
        s_envelope.RunAsync<T>(authorization, actions, writes ?? Writes(actions), () => new ValueTask<T>(operation())).AsTask();

    /// <summary>
    /// Demands every listed capability in order, then runs an operation that builds its own tool result.
    /// </summary>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="actions">Ordinal capability actions; all must be permitted.</param>
    /// <param name="operation">The application operation to await once.</param>
    /// <returns>
    /// The operation result, or an error result for a denied capability, a spent operation or publishing budget
    /// and a business failure. A spent budget states <see cref="WriteOutcome.Rejected"/> with the wait the budget
    /// names, because nothing was attempted and the same call can be repeated after that wait.
    /// </returns>
    internal static Task<CallToolResult> RunAsync(ICapabilityAuthorization authorization, IReadOnlyList<string> actions, Func<Task<CallToolResult>> operation) =>
        s_envelope.RunAsync(authorization, actions, Writes(actions), () => new ValueTask<CallToolResult>(operation())).AsTask();

    private static bool Writes(IReadOnlyList<string> actions) =>
        actions.Contains(ReviewsActions.Register) || actions.Contains(ReviewsActions.Publish);
}
