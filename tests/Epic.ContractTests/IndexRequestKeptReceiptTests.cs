using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.ContractTests.ConnectedMode;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Requests;
using Epic.Mcp.Host;
using Epic.Requests;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Verifies that a repeat of a typed request of Index answers only with a kept receipt that names what the request
/// made. Every write of Index makes one thing, so a kept receipt without its address, or with another one, is
/// invalid data of the store and not an answer.
/// </summary>
/// <remarks>
/// Each test applies the example of a contract through the tool <c>index_change</c>, damages the row of the request
/// in the SQLite database in a way that stays valid JSON and that the library of typed requests reads, and sends the
/// same request again.
/// </remarks>
[Property("Boundary", "Contract")]
[Property("Requirement", "request-pipeline")]
public sealed class IndexRequestKeptReceiptTests : IDisposable
{
    private const string Index = "arch";
    private const string ReadTheIndex = "Read the index to see what the request stored. Send a new request only for what is missing there.";
    private static readonly Guid s_exampleWorkspace = new("9a8d0e88-16d9-4a3c-8d7a-5bd6ff26b902");
    private static readonly string s_otherIndex = IndexAddress.OfIndex(s_exampleWorkspace, "other");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// What can be wrong with the effects of a kept receipt that is valid JSON.
    /// </summary>
    public enum Damage
    {
        /// <summary>The receipt names no effect.</summary>
        NoEffect,

        /// <summary>The receipt names the effect twice.</summary>
        TwoEffects,

        /// <summary>The effect says that something changed, not that it was created.</summary>
        AnotherKind,

        /// <summary>The effect names an index that the request did not create or add to.</summary>
        AnotherAddress,

        /// <summary>The effect names the thing by its own key or ID, in another index.</summary>
        AnotherIndex,

        /// <summary>The effect names the thing by its own key or ID, in another workspace.</summary>
        AnotherWorkspace,

        /// <summary>The effect names a dossier of the right index.</summary>
        AnotherKindOfThing,

        /// <summary>The effect names something below the thing that was created.</summary>
        SomethingBelow
    }

    /// <summary>
    /// Every way to damage a receipt, for every request type of Index.
    /// </summary>
    public static IEnumerable<(string Type, Damage Damage)> DamagedReceipts() =>
        from type in new[] { CreateIndexRequest.TypeName, AddDocumentRequest.TypeName }
        from damage in Enum.GetValues<Damage>()
        select (type, damage);

    /// <summary>
    /// A repeat whose kept receipt does not name the one thing that the request created is refused as a storage
    /// failure, and the refusal says that the request was committed and that the index is read next. It does not advise
    /// to wait, because the receipt stays as it is. With the receipt as it was, the same repeat answers that the request
    /// is already applied.
    /// </summary>
    /// <param name="type">The name of the request type.</param>
    /// <param name="damage">What is wrong with the kept receipt.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(DamagedReceipts))]
    public async Task Repeat_WhoseKeptReceiptDoesNotNameWhatWasCreated_IsRefusedAsAStorageFailure(string type, Damage damage,
        CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await IndexRequestDoor.CreateWorldAsync(Database, s_exampleWorkspace, cancellationToken);
        if (type == AddDocumentRequest.TypeName)
        {
            await application.Catalogs.CreateIndexAsync(s_exampleWorkspace, Index, "Architecture decisions", "", cancellationToken);
        }

        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(InstallationKind.Standalone, Database, new CapabilityAuthorization(null),
            cancellationToken);
        JsonObject request = await door.ExampleAsync(type, 1, cancellationToken);
        await door.ChangeAsync(request, cancellationToken);
        string kept = await KeptReceiptAsync(cancellationToken);
        await KeepAsync(Damaged(kept, damage), cancellationToken);

        // Act
        CallToolResult refused = await door.ChangeAsync(request, cancellationToken);
        await KeepAsync(kept, cancellationToken);
        CallToolResult repeated = await door.ChangeAsync(request, cancellationToken);

        // Assert
        JsonObject refusal = IndexRequestDoor.ReceiptOf(refused);
        await Assert.That(refused.IsError is true).IsTrue().Because(refusal.ToJsonString());
        await Assert.That(refusal["code"]!.GetValue<string>()).IsEqualTo("storage_unavailable");
        await Assert.That(refusal["message"]!.GetValue<string>()).Contains(request["requestId"]!.GetValue<string>()).And.Contains("committed");
        await Assert.That((refusal["retry"]!.GetValue<string>(), refusal["next"]!.GetValue<string>())).IsEqualTo(("refresh", ReadTheIndex));
        JsonObject answer = IndexRequestDoor.ReceiptOf(repeated);
        await Assert.That(answer["outcome"]!.GetValue<string>()).IsEqualTo("already_applied").Because(answer.ToJsonString());
        await Assert.That(answer["effects"]!.AsArray().Count).IsEqualTo(1);
    }

    /// <summary>
    /// A kept receipt that names another document of the same index is refused like any other damage, also when that
    /// document exists. Its address has the form that the caller expects, so nothing else would show that it is wrong.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Repeat_WhoseKeptReceiptNamesAnotherDocumentOfTheIndex_IsRefusedAsAStorageFailure(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await IndexRequestDoor.CreateWorldAsync(Database, s_exampleWorkspace, cancellationToken);
        await application.Catalogs.CreateIndexAsync(s_exampleWorkspace, Index, "Architecture decisions", "", cancellationToken);
        IIndexCatalogs catalogs = application.Catalogs;
        IIndexDocuments documents = application.Documents;
        IndexFolder folder = await catalogs.CreateFolderAsync(s_exampleWorkspace, Index, "Other", cancellationToken);
        UploadResult other = await documents.UploadAsync(new(Guid.NewGuid(), new(s_exampleWorkspace, Index), folder.Id, "other.md", null, "Other", null,
            "# Other"), cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(InstallationKind.Standalone, Database, new CapabilityAuthorization(null),
            cancellationToken);
        JsonObject request = await door.ExampleAsync(AddDocumentRequest.TypeName, 1, cancellationToken);
        await door.ChangeAsync(request, cancellationToken);
        JsonObject receipt = JsonNode.Parse(await KeptReceiptAsync(cancellationToken))!.AsObject();
        receipt["effects"]![0]!["address"] = IndexAddress.OfDocument(s_exampleWorkspace, Index, other.Receipt.DocumentId);
        await KeepAsync(receipt.ToJsonString(), cancellationToken);

        // Act
        CallToolResult refused = await door.ChangeAsync(request, cancellationToken);

        // Assert
        JsonObject refusal = IndexRequestDoor.ReceiptOf(refused);
        await Assert.That(refused.IsError is true).IsTrue().Because(refusal.ToJsonString());
        await Assert.That(refusal["code"]!.GetValue<string>()).IsEqualTo("storage_unavailable");
        await Assert.That(refusal["message"]!.GetValue<string>()).Contains(request["requestId"]!.GetValue<string>()).And.Contains("committed");
        await Assert.That(refusal.ToJsonString()).DoesNotContain(other.Receipt.DocumentId);
    }

    /// <summary>
    /// A repeat whose kept receipt holds text that nothing can decode is refused as a storage failure with a stated
    /// outcome, as every other damage of a receipt is. JSON, and with it the check of the database, takes half of a
    /// surrogate pair as an escape in any string.
    /// </summary>
    /// <param name="type">The name of the request type.</param>
    /// <param name="before">The member of the kept receipt whose text is damaged, with the start of its value.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(CreateIndexRequest.TypeName, "\"difference\":\"")]
    [Arguments(CreateIndexRequest.TypeName, "\"address\":\"")]
    [Arguments(AddDocumentRequest.TypeName, "\"difference\":\"")]
    [Arguments(AddDocumentRequest.TypeName, "\"address\":\"")]
    public async Task Repeat_WhoseKeptReceiptHoldsHalfOfASurrogatePair_IsRefusedAsAStorageFailure(string type, string before,
        CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await IndexRequestDoor.CreateWorldAsync(Database, s_exampleWorkspace, cancellationToken);
        if (type == AddDocumentRequest.TypeName)
        {
            await application.Catalogs.CreateIndexAsync(s_exampleWorkspace, Index, "Architecture decisions", "", cancellationToken);
        }

        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(InstallationKind.Standalone, Database, new CapabilityAuthorization(null),
            cancellationToken);
        JsonObject request = await door.ExampleAsync(type, 1, cancellationToken);
        await door.ChangeAsync(request, cancellationToken);
        string kept = await KeptReceiptAsync(cancellationToken);
        await KeepAsync(kept.Replace(before, before + "\\ud800", StringComparison.Ordinal), cancellationToken);

        // Act
        CallToolResult refused = await door.ChangeAsync(request, cancellationToken);

        // Assert
        await Assert.That(await KeptReceiptAsync(cancellationToken)).Contains("\\ud800");
        JsonObject refusal = IndexRequestDoor.ReceiptOf(refused);
        await Assert.That(refused.IsError is true).IsTrue().Because(refusal.ToJsonString());
        await Assert.That(refusal["code"]!.GetValue<string>()).IsEqualTo("storage_unavailable");
        await Assert.That((refusal["retry"]!.GetValue<string>(), refusal["next"]!.GetValue<string>())).IsEqualTo(("refresh", ReadTheIndex));
        (string? kind, _, string? writeOutcome) = ConnectedIndexServer.FailureOf(refused);
        await Assert.That((kind, writeOutcome)).IsEqualTo(("Unavailable", "Rejected"));
    }

    /// <summary>
    /// The failure keeps what went wrong while the receipt was read, for the log of the host.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Repeat_WhoseKeptReceiptCannotBeRead_FailsWithTheCause(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await IndexRequestDoor.CreateWorldAsync(Database, s_exampleWorkspace, cancellationToken);
        var entry = new RequestEntry(Guid.NewGuid(), CreateIndexRequest.TypeName, 1, "fingerprint", "epic://index", new(RequestDoor.ModelTool), false);
        IndexChange Create() => application.Changes.CreateIndex(new(entry, RequestBudget.None), s_exampleWorkspace, "kept", "Kept", "", cancellationToken);
        Create();
        await KeepAsync("[]", cancellationToken);

        // Act
        Action act = () => Create();

        // Assert
        IndexKeptReceiptException failure = (await Assert.That(act).ThrowsExactly<IndexKeptReceiptException>())!;
        await Assert.That(failure.InnerException).IsTypeOf<JsonException>();
    }

    private static string Damaged(string kept, Damage damage)
    {
        JsonObject receipt = JsonNode.Parse(kept)!.AsObject();
        JsonArray effects = receipt["effects"]!.AsArray();
        // The parts of an address: epic:, nothing, index, the workspace, the key and, for a document, documents and its ID.
        string[] address = effects[0]!["address"]!.GetValue<string>().Split('/');
        switch (damage)
        {
            case Damage.NoEffect:
                effects.Clear();
                break;
            case Damage.TwoEffects:
                effects.Add(effects[0]!.DeepClone());
                break;
            case Damage.AnotherKind:
                effects[0]!["kind"] = "changed";
                break;
            case Damage.AnotherAddress:
                effects[0]!["address"] = s_otherIndex;
                break;
            case Damage.AnotherIndex:
                effects[0]!["address"] = Join([.. address[..4], "other", .. address[5..]]);
                break;
            case Damage.AnotherWorkspace:
                effects[0]!["address"] = Join([.. address[..3], Guid.NewGuid().ToString("D"), .. address[4..]]);
                break;
            case Damage.AnotherKindOfThing:
                effects[0]!["address"] = Join([.. address[..5], "dossiers", address is [.., "documents", var id] ? id : Guid.NewGuid().ToString("D")]);
                break;
            case Damage.SomethingBelow:
                effects[0]!["address"] = Join([.. address, "more"]);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(damage), damage, "Say how this damage changes a receipt.");
        }

        return receipt.ToJsonString();
    }

    private static string Join(string[] parts) => string.Join('/', parts);

    private async Task<string> KeptReceiptAsync(CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(Database);
        return await db.Database.SqlQuery<string>($"SELECT ReceiptJson AS Value FROM Requests").SingleAsync(cancellationToken);
    }

    private async Task KeepAsync(string receipt, CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(Database);
        await db.Database.ExecuteSqlAsync($"UPDATE Requests SET ReceiptJson = {receipt}", cancellationToken);
    }
}
