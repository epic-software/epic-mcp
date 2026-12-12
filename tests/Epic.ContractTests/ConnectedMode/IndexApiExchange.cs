using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Testing;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// One request to the Index API and its answer, in the form the fixtures under <c>tests/Contracts/index-api</c> store.
/// </summary>
/// <param name="Request">Method, path and, for a write, the JSON body.</param>
/// <param name="Answer">Status, content type and the body: <c>body</c> for JSON, <c>text</c> for anything else.</param>
internal sealed record IndexApiExchange(JsonObject Request, JsonObject Answer)
{
    private static readonly JsonSerializerOptions s_fixtureJson = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// Gets the folder that holds the fixtures.
    /// </summary>
    internal static string Folder => Path.Combine(RepositoryPaths.Root, "tests", "Contracts", "index-api");

    internal static async Task<IndexApiExchange> FromAsync(HttpRequestMessage request, string? body, HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var sent = new JsonObject { ["method"] = request.Method.Method, ["path"] = request.RequestUri!.AbsolutePath };
        if (body is not null)
        {
            sent["body"] = JsonNode.Parse(body);
        }

        var answered = new JsonObject { ["status"] = (int)response.StatusCode };
        if (response.Content.Headers.ContentType is { } contentType)
        {
            // The handler's caller reads the same content afterwards, so it is buffered before it is read here.
            await response.Content.LoadIntoBufferAsync(cancellationToken);
            string text = await response.Content.ReadAsStringAsync(cancellationToken);
            answered["contentType"] = contentType.ToString();
            answered[contentType.MediaType == "application/json" ? "body" : "text"] =
                contentType.MediaType == "application/json" ? JsonNode.Parse(text) : text;
        }

        return new(sent, answered);
    }

    /// <summary>
    /// Reads a stored fixture.
    /// </summary>
    internal static JsonObject Read(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(Folder, name + ".json")))!.AsObject();

    /// <summary>
    /// Formats a fixture the way it is stored.
    /// </summary>
    internal static string Format(JsonNode fixture) => fixture.ToJsonString(s_fixtureJson).ReplaceLineEndings("\r\n") + "\r\n";
}
