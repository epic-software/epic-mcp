using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Index.Domain;
using Epic.Index.Requests;
using Epic.Mcp.Host;
using Epic.Requests;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.RequestFields;

/// <summary>
/// Verifies that <c>index_change</c> names the field of a value that breaks a rule of an index or of a document, and
/// that the contract of the request type states the rule.
/// </summary>
/// <remarks>
/// The rules belong to the domain, which calls some members by other names than the contract does: the filename is an
/// original filename there. A model corrects what the contract names.
/// </remarks>
[Property("Boundary", "Contract")]
[Property("Requirement", "request-pipeline")]
public sealed class IndexRequestFieldTests : IDisposable
{
    private const string Create = CreateIndexRequest.TypeName;
    private const string Add = AddDocumentRequest.TypeName;
    private static readonly Guid s_exampleWorkspace = new("9a8d0e88-16d9-4a3c-8d7a-5bd6ff26b902");
    private readonly TemporaryDirectory _directory = new();

    private string Database => Path.Combine(_directory.Path, "epic.db");

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// A value of the input that breaks a rule is refused with the path of its field and the address of the contract,
    /// and nothing is stored.
    /// </summary>
    /// <param name="type">The name of the request type.</param>
    /// <param name="field">The field of the input that holds the value.</param>
    /// <param name="text">The text that the value is made of.</param>
    /// <param name="times">How often the value repeats the text.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(Create, "shortKey", "Not A Key", 1)]
    [Arguments(Create, "shortKey", "con", 1)]
    [Arguments(Create, "shortKey", "a", 21)]
    [Arguments(Create, "title", " ", 1)]
    [Arguments(Create, "title", "a", KnowledgeIndex.MaximumTitleLength + 1)]
    [Arguments(Create, "description", "a", KnowledgeIndex.MaximumDescriptionLength + 1)]
    [Arguments(Add, "folder", "Decisions/2026", 1)]
    [Arguments(Add, "folder", " ", 1)]
    [Arguments(Add, "folder", "a", Folder.MaximumNameLength + 1)]
    [Arguments(Add, "fileName", "notes.txt", 1)]
    [Arguments(Add, "fileName", "a:b.md", 1)]
    [Arguments(Add, "content", "a", (int)MarkdownDocument.MaximumSize + 1)]
    [Arguments(Add, "title", " ", 1)]
    [Arguments(Add, "title", "a", MarkdownDocument.MaximumTitleLength + 1)]
    [Arguments(Add, "description", "a", MarkdownDocument.MaximumDescriptionLength + 1)]
    public async Task Value_ThatBreaksARule_IsRefusedWithTheFieldOfTheContract(string type, string field, string text, int times,
        CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await IndexRequestDoor.CreateWorldAsync(Database, s_exampleWorkspace, cancellationToken);
        if (type == Add)
        {
            await application.Catalogs.CreateIndexAsync(s_exampleWorkspace, "arch", "Architecture decisions", "", cancellationToken);
        }

        await using IndexRequestDoor door = await OpenAsync(cancellationToken);
        JsonObject request = await door.ExampleAsync(type, 1, cancellationToken);
        request["input"]![field] = string.Concat(Enumerable.Repeat(text, times));

        // Act
        CallToolResult result = await door.ChangeAsync(request, cancellationToken);

        // Assert
        JsonObject receipt = IndexRequestDoor.ReceiptOf(result);
        await Assert.That(result.IsError is true).IsTrue();
        await Assert.That((Text(receipt, "code"), Text(receipt, "retry"), Text(receipt, "outcome"), Text(receipt, "field"), Text(receipt, "contract")))
            .IsEqualTo(("rule_violated", "fix_request", "rejected", "input." + field, ContractAddress.Of(type, 1)));
        await Assert.That(receipt["next"]!.GetValue<string>()).Contains("contract");
        int indexes = (await application.Catalogs.CatalogAsync(cancellationToken)).Indexes.Count;
        await Assert.That(indexes).IsEqualTo(type == Add ? 1 : 0);
        if (type == Add)
        {
            await Assert.That((await application.Catalogs.SourcesAsync(s_exampleWorkspace, "arch", cancellationToken)).Folders).IsEmpty();
        }
    }

    /// <summary>
    /// An input that gives a field twice is refused with the name of the field, over the wire as well. JSON allows it,
    /// and reading would keep the last value and lose the first.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    public async Task Field_GivenTwice_IsRefusedWithItsName(CancellationToken cancellationToken)
    {
        // Arrange
        IndexTestApplication application = await IndexRequestDoor.CreateWorldAsync(Database, s_exampleWorkspace, cancellationToken);
        await using IndexRequestDoor door = await OpenAsync(cancellationToken);
        JsonObject example = await door.ExampleAsync(Create, 1, cancellationToken);
        var request = JsonSerializer.SerializeToElement(example).EnumerateObject().ToDictionary(member => member.Name, member => (object?)member.Value);
        request["input"] = JsonElement.Parse("""{"shortKey":"first","title":"Decisions","shortKey":"second"}""");

        // Act
        CallToolResult result = await door.Client.CallToolAsync(IndexRequestDoor.ChangeTool, request, cancellationToken: cancellationToken);

        // Assert
        JsonObject receipt = IndexRequestDoor.ReceiptOf(result);
        await Assert.That((Text(receipt, "code"), Text(receipt, "field"), Text(receipt, "message")))
            .IsEqualTo(("invalid_input", "input.shortKey", "input.shortKey is given more than once. Give it once."));
        await Assert.That((await application.Catalogs.CatalogAsync(cancellationToken)).Indexes).IsEmpty();
    }

    /// <summary>
    /// The contract states the bound of every field that has one, so a model can keep a rule that it was refused for.
    /// </summary>
    /// <param name="type">The name of the request type.</param>
    /// <param name="field">The field of the input.</param>
    /// <param name="rule">What the text of the field must hold.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [Arguments(Create, "shortKey", "1 to 20")]
    [Arguments(Create, "title", "at most 200 characters")]
    [Arguments(Create, "description", "At most 2000 characters")]
    [Arguments(Add, "folder", "at most 255 characters")]
    [Arguments(Add, "folder", "< > : \" / \\ | ? *")]
    [Arguments(Add, "folder", "Unicode form")]
    [Arguments(Add, "fileName", "ends in .md")]
    [Arguments(Add, "content", "at most 10 MiB")]
    [Arguments(Add, "title", "at most 200 characters")]
    [Arguments(Add, "description", "At most 2000 characters")]
    public async Task Contract_OfEachType_StatesTheRuleOfTheField(string type, string field, string rule, CancellationToken cancellationToken)
    {
        // Arrange
        await IndexRequestDoor.CreateWorldAsync(Database, s_exampleWorkspace, cancellationToken);
        await using IndexRequestDoor door = await OpenAsync(cancellationToken);

        // Act
        JsonObject contract = await door.ReadAsync(ContractAddress.Of(type, 1), cancellationToken);

        // Assert
        JsonObject described = contract["input"]!["properties"]![field]!.AsObject();
        await Assert.That(Text(described, "description")).Contains(rule);
    }

    private Task<IndexRequestDoor> OpenAsync(CancellationToken cancellationToken) =>
        IndexRequestDoor.OpenAsync(InstallationKind.Standalone, Database, new CapabilityAuthorization(null), cancellationToken);

    private static string Text(JsonObject json, string member) => json[member]?.GetValue<string>() ?? "";
}
