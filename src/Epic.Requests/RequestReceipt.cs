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
    /// Gets what the request made or changed. Empty for a refusal.
    /// </summary>
    public IReadOnlyList<RequestEffect> Effects { get; init; } = [];

    /// <summary>
    /// Gets one line that says what changed, or <see langword="null"/> for a refusal.
    /// </summary>
    public string? Difference { get; init; }

    /// <summary>
    /// Gets the reason of a refusal, or <see langword="null"/> for a success.
    /// </summary>
    public RequestCode? Code { get; init; }

    /// <summary>
    /// Gets the reason of a refusal in words, or <see langword="null"/> for a success.
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Gets the field that the fault is in, for a refusal of the preconditions or the input, or <see langword="null"/>.
    /// </summary>
    public string? Field { get; init; }

    /// <summary>
    /// Gets the address of the contract that the request broke, for a refusal of the preconditions or the input,
    /// or <see langword="null"/>.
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
    /// Gets whether the request is committed, by this call or by an earlier one.
    /// </summary>
    public bool Succeeded => Outcome is RequestOutcome.Applied or RequestOutcome.AlreadyApplied;

    /// <summary>
    /// Writes the receipt as the text a caller reads.
    /// </summary>
    /// <returns>
    /// One compact JSON object. A success holds the type, the version, the request ID, the outcome, the effects, the
    /// difference and the next step. A refusal holds the type, the version, the request ID, the outcome, the code, the
    /// message, and where they apply the field, the address of the contract, the current state and the next step.
    /// </returns>
    public string ToJson() => RequestJson.Write(writer =>
    {
        writer.WriteStartObject();
        writer.WriteString("type", Type);
        writer.WriteNumber("version", Version);
        writer.WriteString("requestId", RequestId.ToString("D"));
        writer.WriteString("outcome", Outcome.Name());
        if (Succeeded)
        {
            WriteEffects(writer);
            WriteOptional(writer, "difference", Difference);
        }
        else
        {
            WriteOptional(writer, "code", Code?.Name());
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

    private void WriteEffects(Utf8JsonWriter writer)
    {
        writer.WriteStartArray("effects");
        foreach (RequestEffect effect in Effects)
        {
            writer.WriteStartObject();
            writer.WriteString("kind", effect.Kind);
            writer.WriteString("address", effect.Address);
            WriteOptional(writer, "previousRevision", effect.PreviousRevision);
            WriteOptional(writer, "revision", effect.Revision);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteOptional(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
        {
            writer.WriteString(name, value);
        }
    }
}
