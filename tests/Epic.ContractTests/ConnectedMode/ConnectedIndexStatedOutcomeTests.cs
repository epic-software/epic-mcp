using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// Calls a writing Index tool of a connected installation through the MCP pipeline against a host that states what
/// became of the write it could not store. The app decides from the outcome in the failure metadata whether it may
/// release a pending upload, so the outcome the host states has to arrive there.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class ConnectedIndexStatedOutcomeTests : IDisposable
{
    private readonly ScriptedHost _host = new();

    private Task<ConnectedIndexServer> SutAsync(CancellationToken cancellationToken) => ConnectedIndexServer.StartAsync(_host, cancellationToken);

    /// <summary>
    /// Releases the scripted host. The server of a test releases it too, and a second time changes nothing.
    /// </summary>
    public void Dispose() => _host.Dispose();

    /// <summary>
    /// The first call loses its answer. The repeat with the same upload ID meets a refusal that says that nothing of
    /// the upload was stored. From a host whose storage is down that settles both attempts. With a status with which
    /// the contract lets a host state no outcome it settles the repeat alone, and the app keeps the upload.
    /// </summary>
    /// <param name="status">The status of the refusal.</param>
    /// <param name="outcome">What the result of the repeat says of the write.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C05")]
    [Arguments(503, "NotCommitted")]
    [Arguments(422, "Rejected")]
    public async Task Upload_LostAnswerThenARefusalThatStatesNotCommitted_SettlesBothOnlyWithAStatusOfTheContract(int status, string outcome,
        CancellationToken cancellationToken)
    {
        // Arrange
        _host.Fail(new IOException("The connection was closed.")).Answer(status,
            """{"code":"MOD101","failure":"Unavailable","message":"Epic could not access or update the Index database.","writeOutcome":"NotCommitted"}""");
        await using ConnectedIndexServer server = await SutAsync(cancellationToken);
        var upload = new
        {
            uploadId = new Guid("10000000-0000-0000-0000-000000000021"),
            workspaceId = CatalogSeed.Workspace,
            shortKey = "wire",
            folderId = new Guid("10000000-0000-0000-0000-000000000026"),
            fileName = "evidence.md",
            contentText = "# Evidence",
            storage = "connected"
        };

        // Act
        CallToolResult first = await server.CallAsync("index_upload", upload, cancellationToken);
        CallToolResult repeat = await server.CallAsync("index_upload", upload, cancellationToken);

        // Assert
        await Assert.That((ConnectedIndexServer.FailureOf(first), ConnectedIndexServer.FailureOf(repeat)))
            .IsEqualTo((("OutcomeUnknown", "MOD102", "Unknown"), ("Unavailable", "MOD101", outcome)));
    }
}
