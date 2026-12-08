using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Epic.Mcp;

/// <summary>
/// Builds the one tool result shape every module returns.
/// </summary>
public static class ToolResults
{
    private static readonly ConditionalWeakTable<CallToolResult, ToolFailureRecord> s_failures = new();

    /// <summary>
    /// Returns structured JSON together with the text blocks that content-only clients read.
    /// </summary>
    /// <remarks>
    /// The block order is one rule: the summary, when there is one, comes first and the serialized JSON is always
    /// the last block. A client that hands only <c>content</c> to the model therefore gets the same data a client
    /// that reads structured content gets, and a reader of the first block still gets the summary.
    /// </remarks>
    /// <typeparam name="T">Serializable result type.</typeparam>
    /// <param name="value">
    /// Result serialized with <see cref="ModuleContract.Json"/>. A result that carries third-party text implements
    /// <see cref="IThirdPartyTextResult"/>.
    /// </param>
    /// <param name="summary">Optional sentence for the reader, placed before the JSON; null or blank adds no block.</param>
    /// <returns>A successful result whose structured content and last text block carry the same data.</returns>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="value"/> implements <see cref="IThirdPartyTextResult"/> without a notice, or its notice is not
    /// the first member of its JSON. This is a programming error and never a caller fault.
    /// </exception>
    public static CallToolResult Ok<T>(T value, string? summary = null)
    {
        JsonElement content = JsonSerializer.SerializeToElement(value, ModuleContract.Json);
        if (value is IThirdPartyTextResult thirdParty)
        {
            RequireLeadingNotice(thirdParty, content);
        }

        var json = new TextContentBlock { Text = content.GetRawText() };
        return new()
        {
            StructuredContent = content,
            Content = string.IsNullOrWhiteSpace(summary) ? [json] : [new TextContentBlock { Text = summary }, json]
        };
    }

    /// <summary>
    /// Names the result metadata member that states the write outcome of a failed call.
    /// </summary>
    /// <remarks>
    /// The outcome travels in <c>_meta</c> and never in structured content, because a tool's structured content
    /// belongs to its declared output schema and a client may validate it against that schema.
    /// </remarks>
    public const string WriteOutcomeKey = "epic/writeOutcome";

    /// <summary>
    /// Names the structured failure metadata member without imposing a tool output schema.
    /// </summary>
    public const string FailureKey = "epic/failure";

    /// <summary>
    /// Serializes known failure details and retains the cause on the server for diagnostics.
    /// </summary>
    public static CallToolResult Error(ModuleFailure failure, string message, WriteOutcome? outcome = null, Exception? cause = null) =>
        CreateError(message, outcome, cause, failure);

    /// <summary>
    /// Returns a caller-visible failure without exposing server internals.
    /// </summary>
    /// <param name="message">Caller-readable message.</param>
    /// <returns>An error result with one text block, no structured content and no stated write outcome.</returns>
    public static CallToolResult Error(string message) => CreateError(message, null, null);

    /// <summary>
    /// Returns a caller-visible failure that states what the call settled about its write.
    /// </summary>
    /// <param name="message">Caller-readable message.</param>
    /// <param name="outcome">What the failure settled about the write.</param>
    /// <returns>
    /// An error result with one text block and no structured content, whose <c>_meta</c> states the outcome under
    /// <see cref="WriteOutcomeKey"/>. The shape is the same whether or not the tool declares an output schema.
    /// </returns>
    public static CallToolResult Error(string message, WriteOutcome outcome) =>
        CreateError(message, outcome, null, outcome == WriteOutcome.Unknown ? ModuleFailure.OutcomeUnknown : ModuleFailure.Validation);

    /// <summary>
    /// Keeps the cause available to the server's call boundary without putting it on the wire.
    /// </summary>
    /// <param name="message">Caller-readable message.</param>
    /// <param name="outcome">What the failure settled about the write, or null when it states no write outcome.</param>
    /// <param name="cause">Server-side exception safe for local logging.</param>
    /// <returns>The same wire result as the overload without a cause.</returns>
    public static CallToolResult Error(string message, WriteOutcome? outcome, Exception cause) =>
        CreateError(message, outcome, cause, outcome == WriteOutcome.Unknown ? ModuleFailure.OutcomeUnknown : ModuleFailure.Unavailable);

    /// <summary>
    /// Finds the server-only cause of an Epic error result independently of SDK-generated failures.
    /// </summary>
    internal static ToolFailureRecord? FailureOf(CallToolResult result) => s_failures.TryGetValue(result, out ToolFailureRecord? failure) ? failure : null;

    private static CallToolResult CreateError(string message, WriteOutcome? outcome, Exception? cause,
        ModuleFailure failure = ModuleFailure.Validation)
    {
        var details = ToolFailure.Create(failure, message, outcome);
        var metadata = new JsonObject
        {
            [FailureKey] = JsonSerializer.SerializeToNode(details, ModuleContract.Json)
        };
        if (outcome is { } known)
        {
            metadata[WriteOutcomeKey] = known.ToString();
        }

        var result = new CallToolResult
        {
            IsError = true,
            Content = [new TextContentBlock { Text = message }],
            Meta = metadata
        };
        s_failures.Add(result, new ToolFailureRecord(message, outcome, cause));
        return result;
    }

    /// <summary>
    /// Returns a failure for a call whose current attempt was refused before it could commit.
    /// </summary>
    /// <param name="message">Caller-readable reason for the refusal.</param>
    /// <returns>
    /// An error result that states <see cref="WriteOutcome.Rejected"/>, so a caller can distinguish a refusal
    /// from an unknown outcome of this attempt.
    /// </returns>
    public static CallToolResult Rejected(string message) => Error(message, WriteOutcome.Rejected);

    /// <summary>
    /// Reads the write outcome a result states.
    /// </summary>
    /// <param name="result">A tool result as a tool or the boundary built it.</param>
    /// <returns>The stated outcome, or null when the result states none.</returns>
    public static WriteOutcome? WriteOutcomeOf(CallToolResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result.Meta?[WriteOutcomeKey] is JsonValue value && value.TryGetValue(out string? text)
            && Array.IndexOf(Enum.GetNames<WriteOutcome>(), text) >= 0
            ? Enum.Parse<WriteOutcome>(text)
            : null;
    }

    /// <summary>
    /// Adds the outcome of an existing failure without replacing its diagnostic details or recovery metadata.
    /// </summary>
    public static CallToolResult WithWriteOutcome(CallToolResult result, WriteOutcome outcome)
    {
        if (result.Meta is { } metadata && metadata[FailureKey] is JsonObject failure)
        {
            metadata[WriteOutcomeKey] = outcome.ToString();
            failure["writeOutcome"] = outcome.ToString();
            if (FailureOf(result) is { } recorded)
            {
                s_failures.AddOrUpdate(result, recorded with { Outcome = outcome });
            }
        }

        return result;
    }

    // A reader must meet the notice before the text it frames, so it leads the JSON of the result.
    private static void RequireLeadingNotice(IThirdPartyTextResult result, JsonElement content)
    {
        if (string.IsNullOrWhiteSpace(result.DataNotice))
        {
            throw new InvalidOperationException("A result that carries third-party text must state its notice. Use ThirdPartyText.Notice.");
        }

        if (content.ValueKind != JsonValueKind.Object || content.EnumerateObject().Select(member => member.Name).FirstOrDefault() != "dataNotice")
        {
            throw new InvalidOperationException("A result that carries third-party text must declare DataNotice as its first member.");
        }
    }
}

/// <summary>
/// Keeps the original failure details only as long as the corresponding result is in use.
/// </summary>
/// <param name="Message">The safe failure text shown to the caller.</param>
/// <param name="Outcome">The known state of the attempted write, when available.</param>
/// <param name="Cause">The original failure for local logging only.</param>
internal sealed record ToolFailureRecord(string Message, WriteOutcome? Outcome, Exception? Cause);

/// <summary>
/// Applies one authorization and failure policy to every tool of a module.
/// </summary>
/// <remarks>
/// Permission is demanded before the operation runs. A denied capability and the module's own client faults
/// become error results. A spent operation or publishing budget becomes an error result marked
/// <see cref="WriteOutcome.Rejected"/>, because nothing ran. Everything else, including cancellation, <see cref="ModelContextProtocol.McpException"/>
/// and programming errors such as <see cref="InvalidOperationException"/>, propagates to the SDK, which logs it
/// and returns a generic error, so internal messages never reach a client by accident.
/// </remarks>
/// <param name="deniedMessage">Text returned when the caller lacks the demanded capability.</param>
/// <param name="isClientFault">Selects the exception types whose message the caller may see.</param>
/// <param name="storageFailure">Records a classified storage failure before client faults are handled, where the module declares one.</param>
public sealed class ToolEnvelope(string deniedMessage, Func<Exception, bool> isClientFault,
    Func<Exception, CallToolResult?>? storageFailure)
{
    /// <summary>
    /// Applies authorization and client-fault handling for modules without a storage failure policy.
    /// </summary>
    public ToolEnvelope(string deniedMessage, Func<Exception, bool> isClientFault) : this(deniedMessage, isClientFault, null) { }

    /// <summary>
    /// Demands one capability, then runs a synchronous operation.
    /// </summary>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="action">Ordinal capability action to demand.</param>
    /// <param name="operation">Operation that builds the successful result.</param>
    /// <param name="errorResult">Optional formatter for known failures, including a budget refusal before dispatch.</param>
    /// <returns>The operation result, or an error result for a denied capability or client fault.</returns>
    public CallToolResult Run(ICapabilityAuthorization authorization, string action, Func<CallToolResult> operation,
        Func<string, Exception, CallToolResult>? errorResult = null)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(operation);
        try
        {
            try
            {
                authorization.Demand(action);
            }
            catch (McpException error) when (IsBudgetRefusal(error))
            {
                return errorResult?.Invoke(error.Message, error) ?? ToolResults.Error(ModuleFailure.Throttled, error.Message, WriteOutcome.Rejected);
            }

            return operation();
        }
        catch (CapabilityDeniedException error)
        {
            return errorResult?.Invoke(deniedMessage, error) ?? ToolResults.Error(ModuleFailure.Forbidden, deniedMessage);
        }
        catch (Exception error) when (error is not OperationCanceledException && isClientFault(error))
        {
            return errorResult?.Invoke(error.Message, error) ?? storageFailure?.Invoke(error) ?? ToolResults.Error(error.Message);
        }
    }

    /// <summary>
    /// Demands one capability, then awaits an operation.
    /// </summary>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="action">Ordinal capability action to demand.</param>
    /// <param name="operation">Operation that builds the successful result.</param>
    /// <returns>The operation result, or an error result for a denied capability or client fault.</returns>
    public ValueTask<CallToolResult> RunAsync(ICapabilityAuthorization authorization, string action, Func<ValueTask<CallToolResult>> operation) =>
        RunAsync(authorization, [action], operation);

    /// <summary>
    /// Demands every listed capability in order, then awaits an operation.
    /// </summary>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="actions">Ordinal capability actions; all must be permitted.</param>
    /// <param name="operation">Operation that builds the successful result.</param>
    /// <returns>The operation result, or an error result for a denied capability or client fault.</returns>
    public ValueTask<CallToolResult> RunAsync(ICapabilityAuthorization authorization, IReadOnlyList<string> actions, Func<ValueTask<CallToolResult>> operation) =>
        RunAsync(authorization, actions, operation, (message, error) => error switch
        {
            CapabilityDeniedException => ToolResults.Error(ModuleFailure.Forbidden, message),
            _ when IsBudgetRefusal(error) => ToolResults.Error(ModuleFailure.Throttled, message, WriteOutcome.Rejected),
            _ => storageFailure?.Invoke(error) ?? ToolResults.Error(message)
        });

    /// <summary>
    /// Applies the capability and client-fault policy for an operation with its own response format.
    /// </summary>
    /// <typeparam name="TResult">Response type for both success and failure.</typeparam>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="actions">Ordinal capability actions; all must be permitted.</param>
    /// <param name="operation">Operation that builds the successful response.</param>
    /// <param name="failure">Formats a known client fault or pre-dispatch refusal.</param>
    /// <returns>The response in the format chosen by the caller.</returns>
    public async ValueTask<TResult> RunAsync<TResult>(ICapabilityAuthorization authorization, IReadOnlyList<string> actions,
        Func<ValueTask<TResult>> operation, Func<string, Exception, TResult> failure)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(failure);
        try
        {
            try
            {
                foreach (var action in actions)
                {
                    authorization.Demand(action);
                }
            }
            catch (McpException error) when (IsBudgetRefusal(error))
            {
                return failure(error.Message, error);
            }

            return await operation();
        }
        catch (CapabilityDeniedException error)
        {
            return failure(deniedMessage, error);
        }
        catch (Exception error) when (error is not OperationCanceledException && isClientFault(error))
        {
            return failure(error.Message, error);
        }
    }

    /// <summary>
    /// Runs a module operation and maps its declared failures to the shared result without catching programming errors.
    /// </summary>
    public static async Task<CallToolResult> RunClassifiedAsync(ICapabilityAuthorization authorization,
        IReadOnlyList<string> actions, Func<Task<CallToolResult>> operation, string deniedMessage,
        Func<Exception, ModuleOperationException?> classify, bool write)
    {
        try
        {
            foreach (string action in actions)
            {
                authorization.Demand(action);
            }

            return await operation().ConfigureAwait(false);
        }
        catch (CapabilityDeniedException)
        {
            return ToolResults.Error(ModuleFailure.Forbidden, deniedMessage, write ? WriteOutcome.Rejected : null);
        }
        catch (Exception error) when (IsBudgetRefusal(error))
        {
            return ToolResults.Error(ModuleFailure.Throttled, error.Message, WriteOutcome.Rejected);
        }
        catch (Exception error) when (error is not OperationCanceledException && classify(error) is { } failure)
        {
            return ToolResults.Error(failure.Failure, failure.Message, ToolFailure.OutcomeFor(failure.Failure, write),
                failure.Failure is ModuleFailure.Unavailable or ModuleFailure.OutcomeUnknown ? failure.InnerException : null);
        }
    }

    // A spent budget refuses the call before anything runs, so the caller is told nothing was written and may retry.
    private static bool IsBudgetRefusal(Exception error) =>
        error is OperationBudgetExceededException or PublishBudgetExceededException;
}
