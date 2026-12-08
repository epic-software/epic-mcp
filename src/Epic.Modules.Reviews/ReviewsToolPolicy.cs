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

    /// <summary>
    /// Classifies a failure the caller may be told about.
    /// </summary>
    /// <param name="error">The failure of an application operation.</param>
    /// <returns>The typed failure with its caller-readable message, or null when the failure must not reach the caller.</returns>
    internal static ModuleOperationException? Classify(Exception error) => error switch
    {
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
    /// Demands one capability, then runs an operation whose result the SDK serializes.
    /// </summary>
    /// <typeparam name="T">The operation result.</typeparam>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="action">Ordinal capability action to demand.</param>
    /// <param name="operation">The application operation to await once.</param>
    /// <returns>The unchanged application result.</returns>
    /// <exception cref="McpException">The caller lacks the capability.</exception>
    /// <exception cref="ModuleOperationException">A business failure, classified by <see cref="Classify"/>.</exception>
    internal static ValueTask<T> ExecuteAsync<T>(ICapabilityAuthorization authorization, string action, Func<ValueTask<T>> operation)
    {
        try
        {
            authorization.Demand(action);
        }
        catch (CapabilityDeniedException error)
        {
            throw new McpException(DeniedMessage, error);
        }

        return ExecuteAsync(operation);
    }

    /// <summary>
    /// Runs an operation whose capability the caller already demanded.
    /// </summary>
    /// <typeparam name="T">The operation result.</typeparam>
    /// <param name="operation">The application operation to await once.</param>
    /// <returns>The unchanged application result.</returns>
    /// <exception cref="ModuleOperationException">A business failure, classified by <see cref="Classify"/>.</exception>
    internal static async ValueTask<T> ExecuteAsync<T>(Func<ValueTask<T>> operation)
    {
        try
        {
            return await operation();
        }
        catch (Exception error) when (Classify(error) is { } failure)
        {
            throw failure;
        }
    }

    /// <summary>
    /// Demands every listed capability in order, then runs an operation and returns its value as a tool result.
    /// </summary>
    /// <typeparam name="T">The operation result.</typeparam>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="actions">Ordinal capability actions; all must be permitted.</param>
    /// <param name="operation">The application operation to await once.</param>
    /// <returns>
    /// The serialized result, or an error result for a denied capability and for a business failure, with the
    /// same message <see cref="ExecuteAsync{T}(ICapabilityAuthorization, string, Func{ValueTask{T}})"/> reports.
    /// </returns>
    internal static Task<CallToolResult> RunAsync<T>(ICapabilityAuthorization authorization, IReadOnlyList<string> actions, Func<Task<T>> operation) =>
        RunAsync(authorization, actions, async () => ToolResults.Ok(await operation()));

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
    internal static async Task<CallToolResult> RunAsync(ICapabilityAuthorization authorization, IReadOnlyList<string> actions, Func<Task<CallToolResult>> operation)
    {
        bool write = actions.Contains(ReviewsActions.Register) || actions.Contains(ReviewsActions.Publish);
        try
        {
            foreach (string action in actions)
            {
                authorization.Demand(action);
            }

            return await operation();
        }
        catch (CapabilityDeniedException)
        {
            return FailureResult(DeniedMessage, ModuleFailure.Validation, write);
        }
        catch (Exception error) when (error is PublishBudgetExceededException or OperationBudgetExceededException)
        {
            // A spent budget refuses the call before it reaches a provider, so a retry after the stated wait is safe.
            return ToolResults.Rejected(error.Message);
        }
        catch (Exception error) when (Classify(error) is { } failure)
        {
            return FailureResult(failure.Message, failure.Failure, write, failure.InnerException);
        }
    }

    private static CallToolResult FailureResult(string message, ModuleFailure failure, bool write, Exception? cause = null)
    {
        WriteOutcome? outcome = write ? (failure == ModuleFailure.OutcomeUnknown ? WriteOutcome.Unknown : WriteOutcome.Rejected) : null;
        if (cause is not null && failure is ModuleFailure.Unavailable or ModuleFailure.OutcomeUnknown)
        {
            return ToolResults.Error(message, outcome, cause);
        }

        return outcome is { } known ? ToolResults.Error(message, known) : ToolResults.Error(message);
    }
}
