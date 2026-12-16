using System.Text.Json.Nodes;
using Epic.ContractTests.ConnectedMode;
using Epic.Index;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Requests;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Verifies over MCP that the registry of the installation answers for the name of a request type, whatever the
/// name is: a name that the installation does not offer gets the receipt <c>unknown_type</c> with the names it does
/// offer, and one log line, in every spelling. The tool boundary holds the name to its JSON type and leaves the rest
/// to the registry, so two names that are both not offered do not take two paths.
/// </summary>
[Property("Boundary", "Contract")]
[Property("Requirement", "request-pipeline")]
public sealed class IndexChangeTypeNameTests : IDisposable
{
    private const string RequestId = "c2a9d4f0-6b17-4e3a-8f52-1d0e7b9a4c68";
    private static readonly Guid s_workspace = new("9a8d0e88-16d9-4a3c-8d7a-5bd6ff26b902");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// Lists names that no installation offers: a name that is not registered, a registered name in capitals and
    /// with spaces around it, and a number as text, each for both kinds of installation.
    /// </summary>
    /// <returns>The kind of installation and the name.</returns>
    public static IEnumerable<(InstallationKind Kind, string Name)> NamesNotOffered() =>
        from kind in IndexRequestConformanceTests.Kinds()
        from name in new[] { "index.absent", "INDEX.CREATE_INDEX", " index.create_index ", "0" }
        select (kind, name);

    /// <summary>
    /// A request for a name that the installation does not offer is refused with <c>unknown_type</c>, the names that
    /// are offered and the address of their list. The refusal states the outcome Rejected, leaves one log line that
    /// does not hold the name, stores nothing and asks nothing of a host.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="name">The name of the request type, as the caller spells it.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(NamesNotOffered))]
    public async Task Name_ThatTheInstallationDoesNotOffer_GetsTheSameReceiptInEverySpelling(InstallationKind kind, string name,
        CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await IndexRequestDoor.CreateWorldAsync(Database, s_workspace, cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, Database, new CapabilityAuthorization(null), cancellationToken);
        var request = new JsonObject
        {
            ["type"] = name,
            ["version"] = 1,
            ["requestId"] = RequestId,
            ["target"] = IndexAddress.OfWorkspace(s_workspace),
            ["input"] = new JsonObject { ["shortKey"] = "arch", ["title"] = "Architecture decisions" }
        };

        // Act
        CallToolResult result = await door.ChangeAsync(request, cancellationToken);

        // Assert
        JsonObject receipt = IndexRequestDoor.ReceiptOf(result);
        (string? failure, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(result);
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(receipt.ToJsonString()).IsEqualTo(new JsonObject
        {
            ["type"] = name,
            ["version"] = 1,
            ["requestId"] = RequestId,
            ["outcome"] = "rejected",
            ["code"] = "unknown_type",
            ["retry"] = "fix_request",
            ["message"] = "This installation has no request type with that name. It offers index.create_index, index.add_document.",
            ["next"] = "The request types of this installation are listed at epic://contracts/index."
        }.ToJsonString());
        await Assert.That((failure, writeOutcome)).IsEqualTo(("Validation", "Rejected"));
        await Assert.That(door.Log.Entries.Where(entry => entry.Category == RequestLog.Category).Select(entry => entry.Message)).IsEquivalentTo(new[]
        {
            $"Request unknown version 1, request {RequestId}: rejected, code unknown_type, door model_tool, confirmed no, fingerprint none."
        });
        await Assert.That((await application.Catalogs.CatalogAsync(cancellationToken)).Indexes).IsEmpty();
        await Assert.That(door.HostCalls).IsEqualTo(0);
    }
}
