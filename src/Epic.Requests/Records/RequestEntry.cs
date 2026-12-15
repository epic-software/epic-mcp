using System.Text.Json;

namespace Epic.Requests;

/// <summary>
/// What a store keeps of a request that committed, in the same write as the effect of the request.
/// </summary>
/// <remarks>
/// <para>
/// One record of requests holds a row for every request that committed, for all modules, and a request ID is unique
/// in it. A repeat rests on that row: the same ID with the same fingerprint returns the receipt kept there, and the
/// same ID with another fingerprint is refused. The store adds the time of the commit and, where the target has
/// one, the workspace.
/// </para>
/// <para>
/// An entry never holds the input of the request.
/// </para>
/// </remarks>
/// <param name="RequestId">ID of the request.</param>
/// <param name="Type">Name of the request type, as it is registered.</param>
/// <param name="Version">Version of the contract that the request was sent in.</param>
/// <param name="Fingerprint">The fingerprint of the request, with the version of its layout.</param>
/// <param name="Target">The address the request acts on.</param>
/// <param name="Origin">The door the request came through, and who asked.</param>
/// <param name="Confirmed">True when a person said yes to this request before it ran.</param>
public sealed record RequestEntry(Guid RequestId, string Type, int Version, string Fingerprint, string Target, RequestOrigin Origin, bool Confirmed);

/// <summary>
/// The part of a receipt that is kept with a request that committed, and that a repeat gets back.
/// </summary>
/// <remarks>
/// <para>
/// The addresses of the effects hold the IDs that the server derived, so a repeat names the same things.
/// </para>
/// <para>
/// The kept text has member names of its own, written and read in this record only. A row lives as long as its
/// database, so these names do not follow a change to the receipt a caller reads.
/// </para>
/// </remarks>
/// <param name="Effects">What the request made or changed.</param>
/// <param name="Difference">One line that says what changed.</param>
public sealed record RequestMade(IReadOnlyList<RequestEffect> Effects, string Difference)
{
    /// <summary>
    /// Writes what the request made as the text a store keeps.
    /// </summary>
    /// <returns>One compact JSON object with the effects and the difference.</returns>
    public string ToJson() => RequestJson.Write(writer =>
    {
        writer.WriteStartObject();
        writer.WriteStartArray(KeptEffects);
        foreach (RequestEffect effect in Effects)
        {
            writer.WriteStartObject();
            writer.WriteString(KeptKind, effect.Kind);
            writer.WriteString(KeptAddress, effect.Address);
            RequestJson.WriteOptional(writer, KeptName, effect.Name);
            RequestJson.WriteOptional(writer, KeptPreviousRevision, effect.PreviousRevision);
            RequestJson.WriteOptional(writer, KeptRevision, effect.Revision);
            RequestJson.WriteOptional(writer, KeptReason, effect.Reason);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteString(KeptDifference, Difference);
        writer.WriteEndObject();
    });

    private const string KeptEffects = "effects";
    private const string KeptDifference = "difference";
    private const string KeptKind = "kind";
    private const string KeptAddress = "address";
    private const string KeptName = "name";
    private const string KeptPreviousRevision = "previousRevision";
    private const string KeptRevision = "revision";
    private const string KeptReason = "reason";

    /// <summary>
    /// Reads what a request made from the text a store kept.
    /// </summary>
    /// <remarks>
    /// JSON takes half of a surrogate pair as an escape inside a string or a name, and a database that checks for valid
    /// JSON keeps such text. It fails only when it is decoded, with an exception of another type. Every caller of this
    /// method reports a <see cref="JsonException"/> as invalid data of its store, so that failure becomes one here.
    /// </remarks>
    /// <param name="json">The text that <see cref="ToJson"/> wrote.</param>
    /// <returns>What the request made.</returns>
    /// <exception cref="JsonException">
    /// The text is not what <see cref="ToJson"/> writes, or it holds text that is not valid Unicode.
    /// </exception>
    public static RequestMade Read(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            using var document = JsonDocument.Parse(json);
            return Read(document.RootElement);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            // An escape that is half of a pair fails when a string or a name is decoded, and half of a pair that stands
            // in the text itself fails when the text is parsed.
            throw new JsonException("The kept receipt of a request holds text that is not valid Unicode.", error);
        }
    }

    private static RequestMade Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty(KeptEffects, out JsonElement effects)
            || effects.ValueKind != JsonValueKind.Array || !root.TryGetProperty(KeptDifference, out JsonElement difference)
            || difference.ValueKind != JsonValueKind.String)
        {
            throw new JsonException("The kept receipt of a request has no effects or no difference.");
        }

        var read = new List<RequestEffect>();
        foreach (JsonElement effect in effects.EnumerateArray())
        {
            if (Text(effect, KeptKind) is not { } kind || Text(effect, KeptAddress) is not { } address)
            {
                throw new JsonException("An effect in the kept receipt of a request has no kind or no address.");
            }

            read.Add(new(kind, address, Text(effect, KeptPreviousRevision), Text(effect, KeptRevision))
            {
                Name = Text(effect, KeptName),
                Reason = Text(effect, KeptReason)
            });
        }

        return new(read, difference.GetString()!);
    }

    private static string? Text(JsonElement value, string name)
    {
        if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty(name, out JsonElement member))
        {
            return null;
        }

        return member.ValueKind == JsonValueKind.String
            ? member.GetString()
            : throw new JsonException($"The kept receipt member '{name}' must be text.");
    }
}

/// <summary>
/// What the record of requests says about a request ID, as the first step inside a write.
/// </summary>
public closed record class RequestLookup
{
    private RequestLookup() { }

    /// <summary>
    /// The request ID was not used. The request is new.
    /// </summary>
    public sealed record Unused : RequestLookup;

    /// <summary>
    /// The request committed earlier. A repeat gets back what it made then.
    /// </summary>
    /// <param name="Made">What the first send of the request made.</param>
    public sealed record Repeat(RequestMade Made) : RequestLookup;

    /// <summary>
    /// The request ID was used for another request: another fingerprint, which also covers another type.
    /// </summary>
    public sealed record Reused : RequestLookup;
}

/// <summary>
/// Draws the budget of the effect of a request, at the one point where the request is known to be new.
/// </summary>
/// <remarks>
/// <para>
/// A request that the contract refuses, and a repeat, cost a permit of the rate limit and nothing of the budget of
/// the effect. So a store operation calls <see cref="Draw"/> inside its write, after it looked the request up and
/// compared its precondition, and before it writes. A budget that is spent refuses there, and the write is dropped.
/// </para>
/// <para>
/// One request draws once: a call after a draw that was accepted does nothing, so an operation that tries its write
/// again, such as with another candidate for an ID, pays once. A draw is not given back when the write fails
/// afterwards.
/// </para>
/// <para>
/// Safe for concurrent use. The draws of one request run one after the other: a caller that arrives while the draw
/// of another is not decided yet waits for that decision, so no caller is told that the budget was drawn before a
/// draw was accepted.
/// </para>
/// </remarks>
public sealed class RequestBudget
{
    private readonly Lock _gate = new();
    private readonly Action _draw;
    private bool _drawn;

    /// <summary>
    /// Creates the budget of one request.
    /// </summary>
    /// <param name="draw">Draws the budget of the effect, or refuses with the exception of the budget that is spent.</param>
    public RequestBudget(Action draw)
    {
        ArgumentNullException.ThrowIfNull(draw);
        _draw = draw;
    }

    /// <summary>
    /// Gets a budget that draws nothing, for a caller whose effects have no budget.
    /// </summary>
    public static RequestBudget None => new(static () => { });

    /// <summary>
    /// Draws the budget of the effect, the first time it is called for this request.
    /// </summary>
    /// <remarks>
    /// A budget that is spent refuses with an exception that implements <see cref="Epic.Mcp.IBudgetRefusal"/>. A
    /// later call draws again, because the refused call drew nothing. A call that returns means that a draw was
    /// accepted, by this call or by an earlier one.
    /// </remarks>
    public void Draw()
    {
        // The request counts as drawn only once the budget accepted the draw, and a second caller waits here until then.
        lock (_gate)
        {
            if (_drawn)
            {
                return;
            }

            _draw();
            _drawn = true;
        }
    }
}
