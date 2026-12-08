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
    /// Returns the one failure every module reports: classified, with a caller-readable message.
    /// </summary>
    /// <remarks>
    /// There is no overload that guesses the classification. The code a client matches on follows from
    /// <paramref name="failure"/>, so every caller of this method states what kind of failure it reports.
    /// </remarks>
    /// <param name="failure">Classification that selects the stable code and the HTTP status of the same failure.</param>
    /// <param name="message">Caller-readable message without secrets or internal paths.</param>
    /// <param name="outcome">What the failure settled about a write, or null when it states no write outcome.</param>
    /// <param name="cause">Server-side exception kept for local logging; it never reaches the wire.</param>
    /// <returns>
    /// An error result with one text block and no structured content. Its <c>_meta</c> carries the failure under
    /// <see cref="FailureKey"/> and, when an outcome is stated, the same outcome under <see cref="WriteOutcomeKey"/>.
    /// The shape is the same whether or not the tool declares an output schema.
    /// </returns>
    public static CallToolResult Error(ModuleFailure failure, string message, WriteOutcome? outcome = null, Exception? cause = null)
    {
        var result = new CallToolResult
        {
            IsError = true,
            Content = [new TextContentBlock { Text = message }]
        };
        State(result, new ToolFailureRecord(ToolFailure.Create(failure, message, outcome), cause));
        return result;
    }

    /// <summary>
    /// Finds the failure an Epic error result states, independently of SDK-generated failures.
    /// </summary>
    internal static ToolFailureRecord? FailureOf(CallToolResult result) => s_failures.TryGetValue(result, out ToolFailureRecord? failure) ? failure : null;

    /// <summary>
    /// Records the failure a result states and writes its metadata from that one record.
    /// </summary>
    /// <remarks>
    /// This is the only place that writes <see cref="FailureKey"/> and <see cref="WriteOutcomeKey"/>, so the two
    /// members cannot disagree. Other metadata of the result, such as a recovery reference, is kept.
    /// </remarks>
    /// <param name="result">The error result that states the failure.</param>
    /// <param name="failure">The failure and its server-side cause.</param>
    internal static void State(CallToolResult result, ToolFailureRecord failure)
    {
        JsonObject metadata = result.Meta ??= new JsonObject();
        metadata[FailureKey] = JsonSerializer.SerializeToNode(failure.Failure, ModuleContract.Json);
        if (failure.Failure.WriteOutcome is { } outcome)
        {
            metadata[WriteOutcomeKey] = outcome.ToString();
        }
        else
        {
            metadata.Remove(WriteOutcomeKey);
        }

        s_failures.AddOrUpdate(result, failure);
    }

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
/// Keeps the failure an error result states only as long as the result is in use.
/// </summary>
/// <param name="Failure">The failure as the caller sees it.</param>
/// <param name="Cause">The original failure for local logging only.</param>
internal sealed record ToolFailureRecord(ToolFailure Failure, Exception? Cause);

/// <summary>
/// Applies one authorization and failure policy to every tool of a module.
/// </summary>
/// <remarks>
/// Permission is demanded before the operation runs. Three kinds of failure become error results: a denied
/// capability, a spent operation or publishing budget, and the failures the module's classifier names. A tool
/// that writes also states what the failure settled about the write. Everything else, including cancellation,
/// <see cref="McpException"/> and programming errors such as <see cref="InvalidOperationException"/>, propagates
/// to the SDK, which logs it and returns a generic error, so internal messages never reach a client by accident.
/// </remarks>
/// <param name="deniedMessage">Text returned when the caller lacks the demanded capability.</param>
/// <param name="classify">
/// Names the failures a caller may be told about, each with its classification and caller-readable message. It
/// returns null for every other exception. The inner exception of a classified failure is its server-side cause.
/// </param>
public sealed class ToolEnvelope(string deniedMessage, Func<Exception, ModuleOperationException?> classify)
{
    /// <summary>
    /// Demands every listed capability in order, then runs a synchronous operation.
    /// </summary>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="actions">Ordinal capability actions; all must be permitted.</param>
    /// <param name="writes">True when the tool can change state, so that a failure states its write outcome.</param>
    /// <param name="operation">Operation that builds the successful result.</param>
    /// <returns>The operation result, or an error result for a denied capability, a spent budget or a classified failure.</returns>
    public CallToolResult Run(ICapabilityAuthorization authorization, IReadOnlyList<string> actions, bool writes, Func<CallToolResult> operation)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(operation);
        try
        {
            Demand(authorization, actions);
            return operation();
        }
        catch (Exception error) when (Classify(error) is { } failure)
        {
            return Result(failure, writes);
        }
    }

    /// <summary>
    /// Demands every listed capability in order, then awaits an operation.
    /// </summary>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="actions">Ordinal capability actions; all must be permitted.</param>
    /// <param name="writes">True when the tool can change state, so that a failure states its write outcome.</param>
    /// <param name="operation">Operation that builds the successful result.</param>
    /// <returns>The operation result, or an error result for a denied capability, a spent budget or a classified failure.</returns>
    public ValueTask<CallToolResult> RunAsync(ICapabilityAuthorization authorization, IReadOnlyList<string> actions, bool writes,
        Func<ValueTask<CallToolResult>> operation) =>
        RunAsync(authorization, actions, operation, failure => Result(failure, writes));

    /// <summary>
    /// Applies the same policy to an operation with its own response format, such as a resource read.
    /// </summary>
    /// <typeparam name="TResult">Response type for both success and failure.</typeparam>
    /// <param name="authorization">Caller permission and operation-budget policy.</param>
    /// <param name="actions">Ordinal capability actions; all must be permitted.</param>
    /// <param name="operation">Operation that builds the successful response.</param>
    /// <param name="failure">Formats a denied capability, a spent budget or a classified failure.</param>
    /// <returns>The response in the format chosen by the caller.</returns>
    public async ValueTask<TResult> RunAsync<TResult>(ICapabilityAuthorization authorization, IReadOnlyList<string> actions,
        Func<ValueTask<TResult>> operation, Func<ModuleOperationException, TResult> failure)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        ArgumentNullException.ThrowIfNull(actions);
        ArgumentNullException.ThrowIfNull(operation);
        ArgumentNullException.ThrowIfNull(failure);
        try
        {
            Demand(authorization, actions);
            return await operation().ConfigureAwait(false);
        }
        catch (Exception error) when (Classify(error) is { } known)
        {
            return failure(known);
        }
    }

    private static void Demand(ICapabilityAuthorization authorization, IReadOnlyList<string> actions)
    {
        foreach (string action in actions)
        {
            authorization.Demand(action);
        }
    }

    // The envelope owns the two failures every module shares; the module's classifier owns the rest.
    private ModuleOperationException? Classify(Exception error) => error switch
    {
        OperationCanceledException => null,
        CapabilityDeniedException => new(ModuleFailure.Forbidden, deniedMessage),
        OperationBudgetExceededException or PublishBudgetExceededException => new(ModuleFailure.Throttled, error.Message),
        _ => classify(error)
    };

    private static CallToolResult Result(ModuleOperationException failure, bool writes) =>
        ToolResults.Error(failure.Failure, failure.Message,
            // A spent budget refuses the call before anything runs, so even a read tells the caller nothing was written.
            failure.Failure == ModuleFailure.Throttled ? WriteOutcome.Rejected : ToolFailure.OutcomeFor(failure.Failure, writes),
            // Only a failure of the server's own dependencies has a cause worth a warning in the log.
            failure.Failure is ModuleFailure.Unavailable or ModuleFailure.OutcomeUnknown ? failure.InnerException : null);
}
