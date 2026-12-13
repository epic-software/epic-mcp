using System.Text.Json;
using Epic.Mcp;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Calls the Index tools of a connected installation through the MCP pipeline against a host that answers with
/// success about something else than the call named. A caller of the tools has no check of its own, so the answer may
/// not arrive there as a success.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedIndexOtherSubjectTests : IDisposable
{
    private const string Key = "wire";
    private const string Marker = "text-only-the-host-knows";
    private static readonly Guid s_folder = new("10000000-0000-0000-0000-000000000026");
    private static readonly Guid s_other = new("10000000-0000-0000-0000-0000000000ff");
    private readonly ScriptedHost _host = new();

    private Task<ConnectedIndexServer> SutAsync(CancellationToken cancellationToken) => ConnectedIndexServer.StartAsync(_host, cancellationToken);

    /// <summary>
    /// Releases the scripted host. The server of a test releases it too, and a second time changes nothing.
    /// </summary>
    public void Dispose() => _host.Dispose();

    [Test]
    [EpicRequirement("REQ-C05")]
    [EpicRequirement("REQ-C15")]
    public async Task Upload_ReceiptOfAnotherUploadAndDestination_IsOfUnknownOutcome(CancellationToken cancellationToken)
    {
        // Arrange
        _host.Answer(200, JsonSerializer.Serialize(new
        {
            receipt = new
            {
                uploadId = s_other,
                destination = new { workspaceId = s_other, shortKey = Marker },
                documentId = "0123abcd",
                folderId = s_folder,
                originalFileName = "evidence.md",
                size = 10
            },
            created = true
        }));
        await using ConnectedIndexServer server = await SutAsync(cancellationToken);

        // Act
        CallToolResult result = await server.CallAsync("index_upload", new
        {
            uploadId = new Guid("10000000-0000-0000-0000-000000000021"),
            workspaceId = CatalogSeed.Workspace,
            shortKey = Key,
            folderId = s_folder,
            fileName = "evidence.md",
            contentText = "# Evidence",
            storage = "connected"
        }, cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result), HoldsTheMarker(result))).IsEqualTo((("OutcomeUnknown", "MOD102", "Unknown"), false));
    }

    [Test]
    [EpicRequirement("REQ-C15")]
    public async Task Sources_FolderOfAnotherIndex_IsUnavailableAndShowsNothingOfIt(CancellationToken cancellationToken)
    {
        // Arrange
        _host.Answer(200, JsonSerializer.Serialize(new
        {
            folders = new[] { new { id = s_folder, workspaceId = CatalogSeed.Workspace, indexKey = "other", name = Marker } },
            documents = Array.Empty<object>(),
            next = (string?)null
        }));
        await using ConnectedIndexServer server = await SutAsync(cancellationToken);

        // Act
        CallToolResult result = await server.CallAsync("index_sources", new { workspaceId = CatalogSeed.Workspace, shortKey = Key }, cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(result), HoldsTheMarker(result))).IsEqualTo((("Unavailable", "MOD101", (string?)null), false));
    }

    private static bool HoldsTheMarker(CallToolResult result) =>
        JsonSerializer.Serialize(result, ModuleContract.Json).Contains(Marker, StringComparison.Ordinal);
}
