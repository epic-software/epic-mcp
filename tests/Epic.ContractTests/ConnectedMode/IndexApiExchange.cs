using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Testing;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// One request to the Index API and its answer, in the form the fixtures under <c>tests/Contracts/index-api</c> store.
/// </summary>
/// <param name="Request">
/// Method, path, the values of the query when the address has one, the headers to which the contract gives a meaning
/// when the request has one and, for a write, the JSON body.
/// </param>
/// <param name="Answer">
/// Status, the headers to which the contract gives a meaning when the answer has one, content type and the body:
/// <c>body</c> for JSON, <c>base64</c> for bytes, <c>text</c> for anything else.
/// </param>
internal sealed record IndexApiExchange(JsonObject Request, JsonObject Answer)
{
    private static readonly JsonSerializerOptions s_fixtureJson = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The header in which a request names the entity tag of the text its sender holds.
    /// </summary>
    internal const string IfNoneMatch = "If-None-Match";

    /// <summary>
    /// The header in which an answer names the entity tag of its text.
    /// </summary>
    internal const string ETag = "ETag";

    /// <summary>
    /// The header in which an answer names the seconds to wait before the next request.
    /// </summary>
    internal const string RetryAfter = "Retry-After";

    /// <summary>
    /// Gets the folder that holds the fixtures.
    /// </summary>
    internal static string Folder => Path.Combine(RepositoryPaths.Root, "tests", "Contracts", "index-api");

    internal static async Task<IndexApiExchange> FromAsync(HttpRequestMessage request, string? body, HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var sent = new JsonObject { ["method"] = request.Method.Method, ["path"] = request.RequestUri!.AbsolutePath };
        if (Query(request.RequestUri).ToArray() is { Length: > 0 } query)
        {
            sent["query"] = new JsonObject(query.Select(static value => KeyValuePair.Create(value.Key, (JsonNode?)value.Single())));
        }

        if (request.Headers.IfNoneMatch.Count > 0)
        {
            sent["headers"] = new JsonObject { [IfNoneMatch] = request.Headers.IfNoneMatch.ToString() };
        }

        if (body is not null)
        {
            sent["body"] = JsonNode.Parse(body);
        }

        var answered = new JsonObject { ["status"] = (int)response.StatusCode };
        var headers = new JsonObject();
        if (response.Headers.ETag is { } tag)
        {
            headers[ETag] = tag.ToString();
        }

        if (response.Headers.RetryAfter is { } wait)
        {
            headers[RetryAfter] = wait.ToString();
        }

        if (headers.Count > 0)
        {
            answered["headers"] = headers;
        }

        if (response.Content.Headers.ContentType is { } contentType)
        {
            // The handler's caller reads the same content afterwards, so it is buffered before it is read here.
            await response.Content.LoadIntoBufferAsync(cancellationToken);
            answered["contentType"] = contentType.ToString();
            if (contentType.MediaType == "application/octet-stream")
            {
                answered["base64"] = Convert.ToBase64String(await response.Content.ReadAsByteArrayAsync(cancellationToken));
            }
            else
            {
                string text = await response.Content.ReadAsStringAsync(cancellationToken);
                answered[contentType.MediaType == "application/json" ? "body" : "text"] =
                    contentType.MediaType == "application/json" ? JsonNode.Parse(text) : text;
            }
        }

        return new(sent, answered);
    }

    /// <summary>
    /// Reads the values of the query of an address: every name with each value it is given, unescaped.
    /// </summary>
    internal static ILookup<string, string?> Query(Uri address) => address.Query.TrimStart('?')
        .Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(static pair => pair.Split('=', 2))
        .ToLookup(static pair => Uri.UnescapeDataString(pair[0]), static pair => pair.Length == 2 ? Uri.UnescapeDataString(pair[1]) : null,
            StringComparer.Ordinal);

    /// <summary>
    /// Lists the fixtures of the workflow in the order in which a host replays them: those whose names start with a number.
    /// </summary>
    /// <returns>The names of the fixtures, without extension.</returns>
    internal static IEnumerable<string> Numbered() => Directory.EnumerateFiles(Folder, "*.json")
        .Select(static file => Path.GetFileNameWithoutExtension(file)).Where(static name => char.IsAsciiDigit(name[0])).Order(StringComparer.Ordinal);

    /// <summary>
    /// Reads a stored fixture.
    /// </summary>
    internal static JsonObject Read(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(Folder, name + ".json")))!.AsObject();

    /// <summary>
    /// Identifies only the tag for the corresponding request address. Equal document contents can have distinct tags at different addresses.
    /// </summary>
    internal static string? TagPlaceholder(string name) => name switch
    {
        "12-read-document" or "32-read-document-unchanged" => "{{documentTag}}",
        "31-read-admitted-document" => "{{admittedDocumentTag}}",
        "53-read-dossier-source" => "{{dossierSourceTag}}",
        _ => null
    };

    /// <summary>
    /// Formats a fixture the way it is stored.
    /// </summary>
    internal static string Format(JsonNode fixture) => fixture.ToJsonString(s_fixtureJson).ReplaceLineEndings("\r\n") + "\r\n";
}
