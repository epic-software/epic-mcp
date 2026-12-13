using System.Text.Json.Nodes;
using Epic.Index;
using Epic.Mcp.Host;
using Epic.Requests;

namespace Epic.ContractTests;

/// <summary>
/// Verifies what a repeat of <c>index.create_index</c> says once the index has changed since its first send.
/// </summary>
/// <remarks>
/// The requests go through the tool <c>index_change</c> of a standalone installation over a SQLite database, as a
/// client sends them.
/// </remarks>
[Property("Boundary", "Contract")]
[Property("Requirement", "request-pipeline")]
public sealed class IndexCreateRepeatTests : IDisposable
{
    private const string Index = "arch";
    private static readonly Guid s_workspace = new("9a8d0e88-16d9-4a3c-8d7a-5bd6ff26b902");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// The first answer says that the index is empty and what stores a document in it. A repeat after a document
    /// was stored carries the same receipt without that advice, because what the index holds may have changed.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task CreateIndex_RepeatedAfterADocumentWasStored_DoesNotSayThatTheIndexIsEmpty(CancellationToken cancellationToken)
    {
        // Arrange
        await IndexRequestDoor.CreateWorldAsync(Database, s_workspace, cancellationToken);
        await using IndexRequestDoor door = await OpenAsync(cancellationToken);
        JsonObject create = Request("index.create_index", IndexAddress.OfWorkspace(s_workspace),
            new() { ["shortKey"] = Index, ["title"] = "Architecture decisions" });
        JsonObject add = Request("index.add_document", IndexAddress.OfIndex(s_workspace, Index),
            new() { ["folder"] = "Decisions", ["fileName"] = "adr-0042.md", ["content"] = "# ADR 42" });

        // Act
        JsonObject created = IndexRequestDoor.ReceiptOf(await door.ChangeAsync(create, cancellationToken));
        JsonObject added = IndexRequestDoor.ReceiptOf(await door.ChangeAsync(add, cancellationToken));
        JsonObject repeated = IndexRequestDoor.ReceiptOf(await door.ChangeAsync(create, cancellationToken));

        // Assert
        await Assert.That((Text(created, "outcome"), Text(added, "outcome"), Text(repeated, "outcome")))
            .IsEqualTo(("applied", "applied", "already_applied"));
        await Assert.That(Text(created, "next")).IsEqualTo("The index is empty. index.add_document stores a document in it.");
        await Assert.That(repeated["effects"]!.ToJsonString()).IsEqualTo(created["effects"]!.ToJsonString());
        await Assert.That(Text(repeated, "difference")).IsEqualTo(Text(created, "difference"));
        await Assert.That(repeated.ContainsKey("next")).IsFalse().Because(repeated.ToJsonString());
    }

    private Task<IndexRequestDoor> OpenAsync(CancellationToken cancellationToken) =>
        IndexRequestDoor.OpenAsync(InstallationKind.Standalone, Database, new CapabilityAuthorization(null), cancellationToken);

    private static JsonObject Request(string type, string target, JsonObject input) => new()
    {
        ["type"] = type,
        ["version"] = 1,
        ["requestId"] = Guid.NewGuid().ToString("D"),
        ["target"] = target,
        ["input"] = input
    };

    private static string? Text(JsonObject receipt, string member) => receipt[member]?.GetValue<string>();
}
