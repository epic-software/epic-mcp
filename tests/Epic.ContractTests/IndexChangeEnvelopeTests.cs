using System.Text.Json.Nodes;
using Epic.ContractTests.ConnectedMode;
using Epic.Index;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Requests;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Verifies over MCP what <c>index_change</c> answers for an envelope that argument binding cannot read: a request
/// type that is not text, and a version that is not a whole number of 32 bits. Each is a classified refusal that
/// states the outcome <c>Rejected</c>, so a caller knows that the write never started, and none reaches the lookup of
/// the request type.
/// </summary>
[Property("Boundary", "Contract")]
[Property("Requirement", "request-pipeline")]
public sealed class IndexChangeEnvelopeTests : IDisposable
{
    private static readonly Guid s_workspace = new("9a8d0e88-16d9-4a3c-8d7a-5bd6ff26b902");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// A member of the envelope that binding cannot read is answered with the member and what it must be, as invalid
    /// arguments with the outcome Rejected. Nothing is stored and no request is recorded.
    /// </summary>
    /// <param name="member">The member of the envelope.</param>
    /// <param name="value">Its value as JSON.</param>
    /// <param name="problem">The sentence that says what the member must be.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments("type", "7", "'type' must be a string; got a number.")]
    [Arguments("version", "2147483648", "'version' must be between -2147483648 and 2147483647.")]
    [Arguments("version", "-2147483649", "'version' must be between -2147483648 and 2147483647.")]
    [Arguments("version", "\"2147483648\"", "'version' must be between -2147483648 and 2147483647.")]
    [Arguments("version", "18446744073709551615", "'version' must be between -2147483648 and 2147483647.")]
    [Arguments("version", "1.5", "'version' must be an integer; got a number that is not whole.")]
    [Arguments("version", "1.0", "'version' must be an integer; got a number that is not whole.")]
    [Arguments("version", "\" 1 \"", "'version' must be an integer; got a string that is not a number.")]
    public async Task Envelope_ThatBindingCannotRead_IsRejectedBeforeTheRequestTypeIsLookedUp(string member, string value, string problem,
        CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await IndexRequestDoor.CreateWorldAsync(Database, s_workspace, cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(InstallationKind.Standalone, Database, new CapabilityAuthorization(null),
            cancellationToken);
        JsonObject request = CreateIndex();
        request[member] = JsonNode.Parse(value);

        // Act
        CallToolResult result = await door.ChangeAsync(request, cancellationToken);

        // Assert
        (string? kind, string? code, string? writeOutcome) = ConnectedIndexServer.FailureOf(result);
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(ConnectedIndexServer.MessageOf(result))
            .IsEqualTo($"Invalid arguments for 'index_change'. {problem} Correct the arguments and call the tool again.");
        await Assert.That((kind, code, writeOutcome)).IsEqualTo(("Validation", "MOD103", "Rejected"));
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That((await application.Catalogs.CatalogAsync(cancellationToken)).Indexes).IsEmpty();
        await Assert.That(door.Log.Entries.Where(entry => entry.Category == RequestLog.Category)).IsEmpty();
    }

    /// <summary>
    /// A version at either end of the 32 bits that the envelope holds is read, and the request type answers for it: the
    /// installation does not offer that version.
    /// </summary>
    /// <param name="version">The version.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(int.MaxValue)]
    [Arguments(int.MinValue)]
    public async Task Version_AtTheEndOfTheRangeOfTheEnvelope_ReachesTheRequestType(int version, CancellationToken cancellationToken)
    {
        // Arrange
        await IndexRequestDoor.CreateWorldAsync(Database, s_workspace, cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(InstallationKind.Standalone, Database, new CapabilityAuthorization(null),
            cancellationToken);
        JsonObject request = CreateIndex();
        request["version"] = version;

        // Act
        CallToolResult result = await door.ChangeAsync(request, cancellationToken);

        // Assert
        JsonObject receipt = IndexRequestDoor.ReceiptOf(result);
        await Assert.That((receipt["code"]!.GetValue<string>(), receipt["version"]!.GetValue<int>())).IsEqualTo(("unsupported_version", version));
    }

    private static JsonObject CreateIndex() => new()
    {
        ["type"] = "index.create_index",
        ["version"] = 1,
        ["requestId"] = Guid.NewGuid().ToString("D"),
        ["target"] = IndexAddress.OfWorkspace(s_workspace),
        ["input"] = new JsonObject { ["shortKey"] = "arch", ["title"] = "Architecture decisions" }
    };
}
