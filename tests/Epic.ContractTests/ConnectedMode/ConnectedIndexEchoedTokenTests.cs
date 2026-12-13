using System.Text;
using System.Text.Json;
using Epic.Mcp;
using Epic.Testing;
using Epic.UnitTests;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Calls the Index tools of a connected installation through the MCP pipeline against a host that repeats, in the
/// message and the trace ID of every failure, each access token it has been sent. Neither the token that was sent
/// first nor the one a renewal produced may reach the text of a tool result, its failure metadata or the log.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedIndexEchoedTokenTests : IDisposable
{
    private const string Key = "wire";
    private const string Connected = "connected";

    // Both have the form that a trace ID may have: letters, digits and hyphens.
    private const string First = "marker-first-0af7651916cd43dd8448eb21";
    private const string Renewed = "marker-renewed-4bf92f3577b34da6a3ce92";
    private static readonly Guid s_upload = new("10000000-0000-0000-0000-000000000021");
    private static readonly Guid s_folder = new("10000000-0000-0000-0000-000000000026");
    private readonly ScriptedHost _host = new();
    private readonly List<string> _sent = [];

    private Task<ConnectedIndexServer> SutAsync(CancellationToken cancellationToken) =>
        ConnectedIndexServer.StartAsync(_host, cancellationToken, new FixedHostTokens(First, Renewed));

    /// <summary>
    /// Releases the scripted host. The server of a test releases it too, and a second time changes nothing.
    /// </summary>
    public void Dispose() => _host.Dispose();

    /// <summary>
    /// The first call fails while the first token still counts. Every later call finds that token refused, so local
    /// Epic renews it, and the failure that follows repeats both tokens.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C08")]
    public async Task Tools_HostRepeatsEveryTokenInItsFailures_PutNoTokenInAResultOrTheLog(CancellationToken cancellationToken)
    {
        // Arrange
        Fails(403);
        Refuses().Fails(400);
        Refuses().Fails(500);
        // A read is sent once more after this status.
        Refuses().Fails(503).Fails(503);
        Refuses().Fails(404);
        Refuses().Fails(409);
        await using ConnectedIndexServer server = await SutAsync(cancellationToken);
        Guid workspaceId = CatalogSeed.Workspace;

        // Act
        CallToolResult[] results =
        [
            await server.CallAsync("index_sources", new { workspaceId, shortKey = Key }, cancellationToken),
            await server.CallAsync("index_folder_create", new { workspaceId, shortKey = Key, name = "Sources", storage = Connected }, cancellationToken),
            await server.CallAsync("index_upload", new
            {
                uploadId = s_upload, workspaceId, shortKey = Key, folderId = s_folder, fileName = "evidence.md", contentText = "# Evidence",
                storage = Connected
            }, cancellationToken),
            await server.CallAsync("index_catalog", new { }, cancellationToken),
            await server.CallAsync("index_document_read", new { workspaceId, shortKey = Key, documentId = "0123abcd" }, cancellationToken),
            await server.CallAsync("index_create", new { workspaceId, shortKey = Key, title = "Wire contracts", storage = Connected }, cancellationToken)
        ];

        // Assert
        string content = string.Join('\n', results.Select(ConnectedIndexServer.MessageOf));
        string metadata = string.Join('\n', results.Select(static result => result.Meta?.ToJsonString() ?? ""));
        string whole = string.Join('\n', results.Select(static result => JsonSerializer.Serialize(result, ModuleContract.Json)));
        FailureLogCapture.Entry[] failures = [.. server.Log.Entries.Where(static entry => entry.Category == "Epic.Tools" && entry.Event.Id == 3101)];
        string toolLog = string.Join('\n', failures.Select(Text));
        string otherLog = string.Join('\n', server.Log.Entries.Except(failures).Select(Text));
        await Assert.That(_sent.Distinct()).IsEquivalentTo([First, Renewed]);
        await Assert.That(results.Select(static result => ConnectedIndexServer.FailureOf(result).Kind ?? "none"))
            .IsEquivalentTo(["Forbidden", "Validation", "OutcomeUnknown", "Unavailable", "NotFound", "Conflict"]);
        await Assert.That(failures.Length).IsEqualTo(results.Length);
        await Assert.That((HoldsAToken(content), HoldsAToken(metadata), HoldsAToken(whole), HoldsAToken(toolLog), HoldsAToken(otherLog)))
            .IsEqualTo((false, false, false, false, false));
    }

    private static bool HoldsAToken(string text) =>
        text.Contains(First, StringComparison.Ordinal) || text.Contains(Renewed, StringComparison.Ordinal);

    private static string Text(FailureLogCapture.Entry entry) =>
        $"{entry.Category} {entry.Message} {entry.Cause} {string.Join(' ', entry.Scope.Select(static field => $"{field.Key}={field.Value}"))}";

    // Scripts the refusal of a token, which makes local Epic renew it and send the request once more.
    private ConnectedIndexEchoedTokenTests Refuses() => Answers(401, static _ => null);

    // Scripts a failure whose message repeats every token the host has been sent so far and whose trace ID is the
    // token of the request it answers.
    private ConnectedIndexEchoedTokenTests Fails(int status) => Answers(status, static sent => JsonSerializer.Serialize(new
    {
        code = "MOD000",
        failure = "Unknown",
        message = $"Not accepted: {string.Join(' ', sent)}",
        traceId = sent[^1],
        writeOutcome = (string?)null
    }));

    private ConnectedIndexEchoedTokenTests Answers(int status, Func<IReadOnlyList<string>, string?> body)
    {
        _host.Answer((request, _) =>
        {
            _sent.Add(request.Headers.Authorization!.Parameter!);
            return Task.FromResult(ScriptedHost.Response(status, body(_sent) is { } text ? Encoding.UTF8.GetBytes(text) : null,
                "application/json; charset=utf-8"));
        });
        return this;
    }
}
