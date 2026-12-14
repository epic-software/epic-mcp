using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Requests;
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
        RequireLeadingNotice(value, content);
        var json = new TextContentBlock { Text = content.GetRawText() };
        return new()
        {
            StructuredContent = content,
            Content = string.IsNullOrWhiteSpace(summary) ? [json] : [new TextContentBlock { Text = summary }, json]
        };
    }

    /// <summary>
    /// Builds the JSON of a result that states one member more than its value has, after the members of the value.
    /// </summary>
    /// <remarks>
    /// The member goes into the JSON before the structured content or the text is built from it, so the value is
    /// written once and its own members read as they do in a result without the member. The checks of
    /// <see cref="Ok{T}(T, string?)"/> hold here too.
    /// </remarks>
    /// <typeparam name="T">Serializable type of the value. Its JSON is an object without the member.</typeparam>
    /// <typeparam name="TMember">Serializable type of what the member states.</typeparam>
    /// <param name="value">The value that the operation returned, serialized with <see cref="ModuleContract.Json"/>.</param>
    /// <param name="member">The name of the member, as it stands in the JSON.</param>
    /// <param name="stated">What the member states.</param>
    /// <returns>The JSON that a tool returns as structured content and as its text block.</returns>
    /// <exception cref="InvalidOperationException">
    /// The JSON of the value is not an object or already has the member, or the value breaks a rule of
    /// <see cref="IThirdPartyTextResult"/>. This is a programming error and never a caller fault.
    /// </exception>
    public static JsonElement JsonWith<T, TMember>(T value, string member, TMember stated)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(member);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(value, ModuleContract.Json);
        if (json is not [(byte)'{', .., (byte)'}'])
        {
            throw MemberRefused(member);
        }

        // The second object continues the first: its opening brace becomes the comma, and its closing brace closes both.
        byte[] addition = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, TMember> { [member] = stated }, ModuleContract.Json);
        bool empty = json.Length == 2;
        addition[0] = empty ? (byte)'{' : (byte)',';
        int kept = empty ? 0 : json.Length - 1;
        byte[] joined = ArrayPool<byte>.Shared.Rent(kept + addition.Length);
        try
        {
            json.AsSpan(0, kept).CopyTo(joined);
            addition.CopyTo(joined.AsSpan(kept));
            var content = JsonElement.Parse(joined.AsSpan(0, kept + addition.Length));
            if (content.EnumerateObject().Count(property => property.NameEquals(member)) != 1)
            {
                throw MemberRefused(member);
            }

            RequireLeadingNotice(value, content);
            return content;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(joined);
        }
    }

    /// <summary>
    /// Returns a result of text only, for a tool that a model reads.
    /// </summary>
    /// <remarks>
    /// A model tool has one form of result. It carries no structured content and its tool declares no output schema,
    /// because no client documents which of the two forms it hands a model.
    /// </remarks>
    /// <param name="text">The text a model reads, in one block.</param>
    /// <returns>A successful result with one text block and no structured content.</returns>
    public static CallToolResult Text(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return new() { Content = [new TextContentBlock { Text = text }] };
    }

    /// <summary>
    /// Returns the receipt of a typed request as the result of the tool that took the request.
    /// </summary>
    /// <remarks>
    /// The receipt is the one text block, for a success and for a refusal. A refusal is an error result: its
    /// <c>_meta</c> carries the failure under <see cref="FailureKey"/> and its outcome under
    /// <see cref="WriteOutcomeKey"/>, as every other failed tool call does, so a view and the log read what they read
    /// today. The cause of a refusal never reaches the wire. It is kept for the log when the store failed.
    /// </remarks>
    /// <param name="receipt">The receipt that the pipeline built.</param>
    /// <returns>A result of text only.</returns>
    public static CallToolResult Receipt(RequestReceipt receipt) => Receipt(receipt, dataNotice: null);

    /// <summary>
    /// Returns the receipt with a leading notice when the result carries third-party text.
    /// </summary>
    /// <param name="receipt">The receipt that the pipeline built.</param>
    /// <param name="dataNotice">The notice that frames stored text as data for a model.</param>
    /// <returns>A result of text only, with the same refusal metadata as a receipt without a notice.</returns>
    public static CallToolResult Receipt(RequestReceipt receipt, string? dataNotice)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        string text = receipt.ToJson(dataNotice);
        return receipt.Failure is { } failure
            ? Error(failure, text, failure.Failure is ModuleFailure.Unavailable or ModuleFailure.OutcomeUnknown ? receipt.Cause : null)
            : Text(text);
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
    public static CallToolResult Error(ModuleFailure failure, string message, WriteOutcome? outcome = null, Exception? cause = null) =>
        Error(ToolFailure.Create(failure, message, outcome), cause);

    internal static CallToolResult Error(ToolFailure failure, Exception? cause) => Error(failure, failure.Message, cause);

    // The text is what the caller reads. The failure in the metadata and in the log is the same for every text.
    private static CallToolResult Error(ToolFailure failure, string text, Exception? cause)
    {
        var metadata = new JsonObject { [FailureKey] = JsonSerializer.SerializeToNode(failure, ModuleContract.Json) };
        if (failure.WriteOutcome is { } outcome)
        {
            metadata[WriteOutcomeKey] = outcome.ToString();
        }

        var result = new CallToolResult
        {
            IsError = true,
            Meta = metadata,
            Content = [new TextContentBlock { Text = text }]
        };
        s_failures.Add(result, new ToolFailureRecord(failure, cause));
        return result;
    }

    /// <summary>
    /// Finds the failure an Epic error result states, independently of SDK-generated failures.
    /// </summary>
    internal static ToolFailureRecord? FailureOf(CallToolResult result) => s_failures.TryGetValue(result, out ToolFailureRecord? failure) ? failure : null;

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

    private static InvalidOperationException MemberRefused(string member) =>
        new($"A result that states '{member}' must be a JSON object without a member of that name.");

    // A reader must meet the notice before the text it frames, so it leads the JSON of a result that carries such text.
    private static void RequireLeadingNotice<T>(T value, JsonElement content)
    {
        if (value is not IThirdPartyTextResult result)
        {
            return;
        }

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
/// Translates a module invocation into the response shape of an MCP tool or resource.
/// </summary>
/// <param name="invocation">The authorization and failure policy shared with other transports.</param>
public sealed class ToolEnvelope(ModuleInvocation invocation)
{
    /// <summary>
    /// Creates a tool adapter for a module that supplies its own exception classifier.
    /// </summary>
    public ToolEnvelope(string deniedMessage, Func<Exception, ModuleOperationFailure?> classify)
        : this(new ModuleInvocation(deniedMessage, classify)) { }

    /// <summary>
    /// Invokes a synchronous operation that builds its own successful tool result.
    /// </summary>
    public CallToolResult Run(ICapabilityAuthorization authorization, IReadOnlyList<string> actions, bool writes, Func<CallToolResult> operation) =>
        ToToolResult(invocation.Invoke(authorization, actions, writes, operation), static value => value);

    /// <summary>
    /// Invokes a synchronous operation and serializes its value after classification.
    /// </summary>
    public CallToolResult Run<T>(ICapabilityAuthorization authorization, IReadOnlyList<string> actions, bool writes, Func<T> operation) =>
        ToToolResult(invocation.Invoke(authorization, actions, writes, operation), static value => ToolResults.Ok(value));

    /// <summary>
    /// Invokes an asynchronous operation that builds its own successful tool result.
    /// </summary>
    public async ValueTask<CallToolResult> RunAsync(ICapabilityAuthorization authorization, IReadOnlyList<string> actions, bool writes,
        Func<ValueTask<CallToolResult>> operation) =>
        ToToolResult(await invocation.InvokeAsync(authorization, actions, writes, operation).ConfigureAwait(false), static value => value);

    /// <summary>
    /// Invokes an asynchronous operation and serializes its value after classification.
    /// </summary>
    public async ValueTask<CallToolResult> RunAsync<T>(ICapabilityAuthorization authorization, IReadOnlyList<string> actions, bool writes,
        Func<ValueTask<T>> operation) =>
        ToToolResult(await invocation.InvokeAsync(authorization, actions, writes, operation).ConfigureAwait(false),
            static value => ToolResults.Ok(value));

    /// <summary>
    /// Translates a failed read for an operation with its own response shape, such as a resource.
    /// </summary>
    public async ValueTask<TResult> RunAsync<TResult>(ICapabilityAuthorization authorization, IReadOnlyList<string> actions,
        Func<ValueTask<TResult>> operation, Func<ToolFailure, Exception?, TResult> failure) =>
        await invocation.InvokeAsync(authorization, actions, writes: false, operation).ConfigureAwait(false) switch
        {
            ModuleResult<TResult>.Succeeded success => success.Value,
            ModuleResult<TResult>.Failed failed => failure(failed.Failure, failed.Cause)
        };

    private static CallToolResult ToToolResult<T>(ModuleResult<T> result, Func<T, CallToolResult> format) => result switch
    {
        ModuleResult<T>.Succeeded success => format(success.Value),
        ModuleResult<T>.Failed failed => ToolResults.Error(failed.Failure,
            failed.Failure.Failure is ModuleFailure.Unavailable or ModuleFailure.OutcomeUnknown ? failed.Cause : null)
    };
}
