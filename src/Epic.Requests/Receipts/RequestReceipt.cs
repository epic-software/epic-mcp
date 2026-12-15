using System.Text.Json;
using Epic.Mcp;

namespace Epic.Requests;

/// <summary>
/// What a caller gets back for one request, for a success and for a refusal alike.
/// </summary>
/// <remarks>
/// The receipt is written as one block of JSON text, because a model reads text. A refusal carries its code and its
/// outcome in that text. <see cref="Failure"/> holds the same refusal in the form that the metadata of a failed
/// tool call and the log use, so a view and an operator read what they read today.
/// </remarks>
public sealed record RequestReceipt
{
    // The retry class that the receipt states itself, or null for the class of its code.
    private readonly RequestRetry? _retry;

    /// <summary>
    /// Gets the name of the request type, as the request gave it.
    /// </summary>
    public required string Type { get; init; }

    /// <summary>
    /// Gets the version of the contract, as the request gave it.
    /// </summary>
    public required int Version { get; init; }

    /// <summary>
    /// Gets the ID of the request that this receipt answers.
    /// </summary>
    public required Guid RequestId { get; init; }

    /// <summary>
    /// Gets what the request settled about its write.
    /// </summary>
    public required RequestOutcome Outcome { get; init; }

    /// <summary>
    /// Gets what the request made or changed, and for a request that writes in more than one commit also what it
    /// left as it is and what it could not confirm, each with its reason. Empty for a refusal, unless its outcome is
    /// unknown and the request knows which thing that is about.
    /// </summary>
    public IReadOnlyList<RequestEffect> Effects { get; init; } = [];

    /// <summary>
    /// Gets one line that says what changed, or <see langword="null"/> for a refusal.
    /// </summary>
    public string? Difference { get; init; }

    /// <summary>
    /// Gets the operation that finishes an accepted request, with its state, or <see langword="null"/> for every
    /// other outcome.
    /// </summary>
    public RequestOperation? Operation { get; init; }

    /// <summary>
    /// Gets the reason of a refusal, or <see langword="null"/> for a success.
    /// </summary>
    public RequestCode? Code { get; init; }

    /// <summary>
    /// Gets what a caller does after the refusal, in one fixed word, or <see langword="null"/> for a success.
    /// </summary>
    /// <remarks>
    /// The word follows from the code unless the receipt states another. A request that writes in more than one commit
    /// does so when a part of it committed or may have: the same request does not fit the state that it left, whatever
    /// stopped it. What <see cref="Next"/> says and this word are one advice.
    /// </remarks>
    public RequestRetry? Retry
    {
        get => _retry ?? Code?.Retry();
        init => _retry = value;
    }

    /// <summary>
    /// Gets the reason of a refusal in words, or <see langword="null"/> for a success.
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Gets the field that the fault is in, for a refusal of the preconditions or the input and for a value of the input
    /// that breaks a rule, or <see langword="null"/>.
    /// </summary>
    public string? Field { get; init; }

    /// <summary>
    /// Gets the address of a contract that the caller reads next: the contract of the request, for a refusal that names
    /// a <see cref="Field"/>, or the contract that follows a retired version. Otherwise <see langword="null"/>.
    /// </summary>
    public string? Contract { get; init; }

    /// <summary>
    /// Gets the current state where that helps the caller of a refused request, or <see langword="null"/>.
    /// </summary>
    public IReadOnlyDictionary<string, string>? Current { get; init; }

    /// <summary>
    /// Gets what a caller would do now, in one sentence, or <see langword="null"/> for nothing.
    /// </summary>
    public string? Next { get; init; }

    /// <summary>
    /// Gets the refusal in the form that the metadata of a failed tool call and the log use, or
    /// <see langword="null"/> for a success.
    /// </summary>
    public ToolFailure? Failure { get; init; }

    /// <summary>
    /// Gets the exception behind a refusal, for local diagnostics only, or <see langword="null"/>. It is never written.
    /// </summary>
    public Exception? Cause { get; init; }

    /// <summary>
    /// Gets whether the request is committed, by this call or by an earlier one, or stored and accepted.
    /// </summary>
    public bool Succeeded => Outcome is RequestOutcome.Applied or RequestOutcome.AlreadyApplied or RequestOutcome.Accepted;

    /// <summary>
    /// Writes the receipt as the text a caller reads.
    /// </summary>
    /// <remarks>
    /// This method is the one place that names the members of a receipt. The first three repeat members of the
    /// request and take their names from <see cref="RequestEnvelope.Names"/>. What a store keeps of a receipt has a
    /// form of its own in <see cref="RequestMade"/>, so a change here does not reach a row that exists.
    /// </remarks>
    /// <returns>
    /// One compact JSON object. A request that is applied holds the type, the version, the request ID, the outcome,
    /// the effects, the difference and the next step. An accepted request holds the operation in place of the
    /// effects and the difference. A refusal holds the type, the version, the request ID, the outcome, the code, the
    /// retry class, the message, and where they apply the field, the address of a contract, the current state and
    /// the next step. A request that was partly applied holds the effects and the difference of what committed, and
    /// then the members of a refusal for what stopped the rest. So does one with an unknown outcome that names effects.
    /// </returns>
    public string ToJson() => ToJson(dataNotice: null);

    /// <summary>
    /// Leads the receipt with the data notice needed when a result includes text from storage.
    /// </summary>
    /// <param name="dataNotice">The notice, when this result reaches a model as third-party data.</param>
    /// <returns>One compact JSON object.</returns>
    public string ToJson(string? dataNotice) => RequestJson.Write(writer =>
    {
        writer.WriteStartObject();
        WriteOptional(writer, "dataNotice", dataNotice);
        writer.WriteString(RequestEnvelope.Names.Type, Type);
        writer.WriteNumber(RequestEnvelope.Names.Version, Version);
        writer.WriteString(RequestEnvelope.Names.RequestId, RequestId.ToString("D"));
        writer.WriteString("outcome", Outcome.Name());
        if (Outcome == RequestOutcome.Accepted)
        {
            writer.WriteStartObject("operation");
            writer.WriteString("id", Operation?.Id);
            writer.WriteString("state", Operation?.State.Name());
            writer.WriteEndObject();
        }
        else if (Succeeded || Outcome == RequestOutcome.PartlyApplied || Effects.Count > 0)
        {
            writer.WriteStartArray("effects");
            foreach (RequestEffect effect in Effects)
            {
                writer.WriteStartObject();
                writer.WriteString("kind", effect.Kind);
                writer.WriteString("address", effect.Address);
                WriteOptional(writer, "name", effect.Name);
                WriteOptional(writer, "previousRevision", effect.PreviousRevision);
                WriteOptional(writer, "revision", effect.Revision);
                WriteOptional(writer, "reason", effect.Reason);
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            WriteOptional(writer, "difference", Difference);
        }

        // A request that was partly applied names what committed and, like a refusal, what stopped the rest.
        if (!Succeeded)
        {
            WriteOptional(writer, "code", Code?.Name());
            WriteOptional(writer, "retry", Retry?.Name());
            WriteOptional(writer, "message", Message);
            WriteOptional(writer, "field", Field);
            WriteOptional(writer, "contract", Contract);
            if (Current is { Count: > 0 } current)
            {
                writer.WriteStartObject("current");
                foreach ((string name, string value) in current)
                {
                    writer.WriteString(name, value);
                }

                writer.WriteEndObject();
            }
        }

        WriteOptional(writer, "next", Next);
        writer.WriteEndObject();
    });

    private static void WriteOptional(Utf8JsonWriter writer, string name, string? value) => RequestJson.WriteOptional(writer, name, value);
}
