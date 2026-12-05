using System.Security.Cryptography;
using System.Text;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Mcp;

/// <summary>
/// Names what came of a yes or no question a tool put to the person behind the client.
/// </summary>
public enum PersonAnswer
{
    /// <summary>
    /// The person accepted the question.
    /// </summary>
    Yes,

    /// <summary>
    /// The person declined the question or dismissed it without a choice.
    /// </summary>
    No,

    /// <summary>
    /// The client did not declare form elicitation, so nobody was asked.
    /// </summary>
    CannotAsk
}

/// <summary>
/// Asks the person behind the client a yes or no question through elicitation, on either protocol revision.
/// </summary>
/// <remarks>
/// <para>
/// A tool argument such as <c>confirmed=true</c> is written by whoever calls the tool, and a model can set it
/// without asking anyone. An elicitation is shown by the client to the person and answered by that person, so a
/// tool that needs consent asks through this class and does not trust an argument when the client can ask.
/// </para>
/// <para>
/// On the 2026-07-28 revision a request carries its client capabilities, and the server returns an input-required
/// result instead of sending a request of its own: the call throws <see cref="InputRequiredException"/> with one
/// elicitation, the client asks the person and calls the tool again with the answer, and the second run reads that
/// answer. The request state binds the answer to the exact question, so an answer to another question is not
/// taken. On a 2025-11-25 session the call sends the elicitation and waits for the answer.
/// </para>
/// <para>
/// A client that declared no form elicitation cannot ask. The caller then keeps its own fallback and says so in
/// its description, because nothing on the server can tell a person's consent from a model's argument there.
/// </para>
/// </remarks>
public static class PersonConfirmation
{
    /// <summary>
    /// Names the one input request a confirmation adds to an input-required result.
    /// </summary>
    public const string InputKey = "epic/confirmation";

    private const string StatePrefix = "epic/confirmation:";

    // The first revision whose requests carry their own capabilities and that answers with input-required results.
    private const string PerRequestRevision = "2026-07-28";

    /// <summary>
    /// Reports whether the client of the current request declared that it can ask its person a form question.
    /// </summary>
    /// <param name="request">The current tool request; its server carries the capabilities of this request.</param>
    /// <returns>True when the client declared form elicitation for this request or session.</returns>
    public static bool CanAsk(RequestContext<CallToolRequestParams> request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.Server.ClientCapabilities?.Elicitation?.Form is not null;
    }

    /// <summary>
    /// Asks the person one yes or no question and returns the answer.
    /// </summary>
    /// <param name="request">The current tool request.</param>
    /// <param name="question">
    /// The question as the person reads it, naming what happens on yes, for example "Link the workspace Payments to
    /// this chat?". The same question must be asked again when the tool runs again, so build it from the arguments.
    /// </param>
    /// <param name="cancellationToken">Cancels the wait for the answer.</param>
    /// <returns>
    /// <see cref="PersonAnswer.Yes"/> when the person accepted, <see cref="PersonAnswer.No"/> when the person declined
    /// or dismissed the question, and <see cref="PersonAnswer.CannotAsk"/> when the client cannot ask.
    /// </returns>
    /// <exception cref="InputRequiredException">
    /// The request uses the 2026-07-28 revision or later and carries no answer to this question yet. The SDK turns the
    /// exception into the input-required result; the caller lets it propagate and does no work before the answer.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="question"/> is null or blank.</exception>
    public static async ValueTask<PersonAnswer> AskAsync(RequestContext<CallToolRequestParams> request, string question,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        if (!CanAsk(request))
        {
            return PersonAnswer.CannotAsk;
        }

        // An empty form: accepting it is the yes, declining or dismissing it is the no.
        var elicitation = new ElicitRequestParams { Message = question, RequestedSchema = new() };
        if (!UsesInputRequiredResults(request.Server))
        {
            // The SDK could also resolve an input-required result over a session by retrying the tool; asking in
            // place runs the tool once, so its permission check and its reads happen once.
            return Read(await request.Server.ElicitAsync(elicitation, cancellationToken).ConfigureAwait(false));
        }

        string state = State(question);
        if (request.Params?.RequestState == state && request.Params.InputResponses is { } responses
            && responses.TryGetValue(InputKey, out InputResponse? response))
        {
            return Read(response.Deserialize(InputResponse.ElicitResultJsonTypeInfo));
        }

        throw new InputRequiredException(new Dictionary<string, InputRequest> { [InputKey] = InputRequest.ForElicitation(elicitation) }, state);
    }

    // Revisions are ISO-8601 dates, so an ordinal comparison orders them in time.
    private static bool UsesInputRequiredResults(McpServer server) =>
        server.IsMrtrSupported && string.CompareOrdinal(server.NegotiatedProtocolVersion, PerRequestRevision) >= 0;

    private static PersonAnswer Read(ElicitResult? result) => result is { IsAccepted: true } ? PersonAnswer.Yes : PersonAnswer.No;

    // The state names the question, so an answer is only read on the run that asks the same question again.
    private static string State(string question) =>
        StatePrefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(question)));
}
