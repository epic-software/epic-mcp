using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.ContractTests.ConnectedMode;
using Epic.Database.Migrations;
using Epic.Index;
using Epic.Index.Requests;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Requests;
using Epic.Testing;
using Epic.UnitTests;
using Microsoft.EntityFrameworkCore;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests;

/// <summary>
/// Holds every request type of Index to the rules that the pipeline promises for every typed request: a repeat is
/// applied once and answers with the receipt of the first send, also when the same request arrives on several
/// connections at the same moment; a request ID is not reused for other content or for another type; the permission
/// comes before the input; an input is held to its contract; a failure before the commit stores nothing; an
/// unsettled commit is settled by a repeat; the budget of the effect is drawn once, by a request that is new; and
/// each request leaves one row in the record of requests and one log line, both without the input of the client.
/// </summary>
/// <remarks>
/// <para>
/// Each test runs for every version of every request type in every kind of installation that offers it, through the
/// tool <c>index_change</c> of an MCP server with the tool boundary, as a client calls it. The request it sends is the
/// example of the contract, as <c>index_read</c> returns it. A new request type, and a new version of one, is tested
/// as soon as it is listed in <see cref="IndexRequestTypes.All"/>: it needs one entry in the table of this class, which
/// says what the example needs to exist and how to change its content, and the tests fail until it has one.
/// </para>
/// <para>
/// A request type that declares a precondition also needs the case of a stale precondition. No request type of
/// Index declares one yet, and <see cref="Preconditions_ThatATypeDoesNotDeclare_AreRefused"/> fails for the first
/// one that does, until that case is written. Until then <see cref="RequestPipelineTests"/> holds that case, and
/// the states of a contract version and the outcome <c>accepted</c>, with a request type of its own.
/// </para>
/// </remarks>
[Property("Boundary", "Contract")]
[Property("Requirement", "request-pipeline-conformance")]
public sealed class IndexRequestConformanceTests : IDisposable
{
    private const string Marker = "text-only-the-client-knows";
    private const int Connections = 4;
    private static readonly Guid s_exampleWorkspace = new("9a8d0e88-16d9-4a3c-8d7a-5bd6ff26b902");

    // What the example of each version of a request type needs to exist, and a change that makes its content another request.
    private static readonly Dictionary<(string Type, int Version), TypeCase> s_cases = new()
    {
        [(CreateIndexRequest.TypeName, 1)] = new(static _ => Task.CompletedTask, static input => input["title"] = "Another title"),
        [(AddDocumentRequest.TypeName, 1)] = new(
            static application => application.Catalogs.CreateIndexAsync(s_exampleWorkspace, "arch", "Architecture decisions", "", CancellationToken.None),
            static input => input["content"] = "# Other content")
    };

    private readonly TemporaryDirectory _directory = new();
    private int _worlds;

    /// <summary>
    /// Releases the database directory.
    /// </summary>
    public void Dispose() => _directory.Dispose();

    /// <summary>
    /// Lists every version of every request type of Index with each kind of installation that offers it.
    /// </summary>
    /// <returns>The kind of installation, and the name and the version of the request type.</returns>
    public static IEnumerable<(InstallationKind Kind, string Type, int Version)> Offered() => OfferedOf(IndexRequestTypes.All);

    /// <summary>
    /// Lists every version of some request types with each kind of installation that offers it.
    /// </summary>
    /// <param name="types">Every version of every request type.</param>
    /// <returns>The kind of installation, and the name and the version of the request type.</returns>
    internal static IEnumerable<(InstallationKind Kind, string Type, int Version)> OfferedOf(IEnumerable<RequestType<IndexRequestOperations>> types) =>
        from kind in Kinds()
        from type in types
        where type.ActionsIn(kind) is not null
        select (kind, type.Name, type.Version);

    /// <summary>
    /// Finds one version of a request type.
    /// </summary>
    /// <param name="types">Every version of every request type.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version.</param>
    /// <returns>That version of the request type.</returns>
    internal static RequestType<IndexRequestOperations> Find(IEnumerable<RequestType<IndexRequestOperations>> types, string type, int version) =>
        types.Single(candidate => candidate.Name == type && candidate.Version == version);

    /// <summary>
    /// Lists the kinds of installation that the Index module is composed in. It is never composed as a shared host,
    /// which offers no request type of Index yet.
    /// </summary>
    /// <returns>Each kind.</returns>
    public static IEnumerable<InstallationKind> Kinds() => [InstallationKind.Standalone, InstallationKind.Connected];

    /// <summary>
    /// Lists the versions of the request types that a standalone installation offers.
    /// </summary>
    /// <returns>The name and the version of each request type.</returns>
    public static IEnumerable<(string Type, int Version)> OfferedStandalone() =>
        Offered().Where(offered => offered.Kind == InstallationKind.Standalone).Select(offered => (offered.Type, offered.Version));

    /// <summary>
    /// The list of request types that an installation publishes names exactly the types that the application layer
    /// offers for its kind, so the tests of this class run over every registered type. Each type lists its versions
    /// with their state, and <c>index_change</c> takes only types that complete in one commit.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(Kinds))]
    public async Task Catalogue_OfAnInstallation_ListsTheRequestTypesOfItsKind(InstallationKind kind, CancellationToken cancellationToken)
    {
        // Arrange
        string database = await WorldAsync(null, cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, database, new CapabilityAuthorization(null), cancellationToken);
        (string Type, int Version)[] expected = [.. Offered().Where(offered => offered.Kind == kind).Select(offered => (offered.Type, offered.Version))];

        // Act
        JsonObject catalogue = await door.ReadAsync("epic://contracts/index", cancellationToken);
        Tool change = (await door.Client.ListToolsAsync(cancellationToken: cancellationToken))
            .Single(tool => tool.Name == IndexRequestDoor.ChangeTool).ProtocolTool;

        // Assert
        string[] listed =
        [
            .. from entry in catalogue["requestTypes"]!.AsArray()
               from version in entry["versions"]!.AsArray()
               select $"{entry["type"]} {version!.ToJsonString()}"
        ];
        string[] accepted = [.. change.InputSchema.GetProperty("properties").GetProperty("type").GetProperty("enum").EnumerateArray()
            .Select(name => name.GetString()!)];
        await Assert.That(listed).IsEquivalentTo(expected.Select(offered => $$"""{{offered.Type}} {"version":{{offered.Version}},"state":"supported"}"""));
        await Assert.That(accepted).IsEquivalentTo(expected.Select(offered => offered.Type).Distinct());
        await Assert.That(catalogue["tool"]!.GetValue<string>()).IsEqualTo(IndexRequestDoor.ChangeTool);
        await Assert.That(IndexRequestTypes.All.Where(type => type.Completion != RequestCompletion.InOneCommit)).IsEmpty();
        await Assert.That(expected.Except(s_cases.Keys)).IsEmpty().Because("each version of a request type needs an entry in the table of this test class");
    }

    /// <summary>
    /// The example of a contract has the shape that the schema of the same contract declares, and names its own type.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(Offered))]
    public async Task Example_OfAContract_PassesTheSchemaOfThatContract(InstallationKind kind, string type, int version, CancellationToken cancellationToken)
    {
        // Arrange
        string database = await WorldAsync((type, version), cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, database, new CapabilityAuthorization(null), cancellationToken);

        // Act
        JsonObject contract = await door.ReadAsync(ContractAddress.Of(type, version), cancellationToken);

        // Assert
        JsonObject example = contract["example"]!.AsObject();
        JsonElement schema = JsonSerializer.SerializeToElement(contract["input"]);
        JsonElement input = JsonSerializer.SerializeToElement(example["input"]);
        await Assert.That(example["type"]!.GetValue<string>()).IsEqualTo(type);
        await Assert.That(example["version"]!.GetValue<int>()).IsEqualTo(contract["version"]!.GetValue<int>());
        await Assert.That(schema.GetProperty("additionalProperties").GetBoolean()).IsFalse();
        await Assert.That(ToolArguments.Validate(schema, input.EnumerateObject().Select(member => KeyValuePair.Create(member.Name, member.Value))))
            .IsEmpty();
    }

    /// <summary>
    /// The same request sent twice is applied once: the second answer is <c>already_applied</c>, carries the receipt
    /// of the first and stores nothing more.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("REQ-C19")]
    [MethodDataSource(nameof(Offered))]
    public async Task Request_SentTwice_IsAppliedOnceAndTheRepeatCarriesTheFirstReceipt(InstallationKind kind, string type, int version,
        CancellationToken cancellationToken)
    {
        // Arrange
        string database = await WorldAsync((type, version), cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, database, new CapabilityAuthorization(null), cancellationToken);
        JsonObject request = await door.ExampleAsync(type, version, cancellationToken);

        // Act
        CallToolResult first = await door.ChangeAsync(request, cancellationToken);
        string stored = await SnapshotAsync(database, cancellationToken);
        CallToolResult second = await door.ChangeAsync(request, cancellationToken);

        // Assert
        JsonObject applied = ReceiptOf(first);
        JsonObject repeated = ReceiptOf(second);
        await Assert.That(first.IsError is true).IsFalse().Because(applied.ToJsonString());
        await Assert.That(second.IsError is true).IsFalse().Because(repeated.ToJsonString());
        await Assert.That(applied["outcome"]!.GetValue<string>()).IsEqualTo("applied");
        await Assert.That(repeated["outcome"]!.GetValue<string>()).IsEqualTo("already_applied");
        await Assert.That(applied["effects"]!.AsArray().Count).IsGreaterThan(0);
        await Assert.That(applied.ContainsKey("code") || applied.ContainsKey("retry")).IsFalse();
        await Assert.That(repeated["effects"]!.ToJsonString()).IsEqualTo(applied["effects"]!.ToJsonString());
        await Assert.That(repeated["difference"]!.GetValue<string>()).IsEqualTo(applied["difference"]!.GetValue<string>());
        await Assert.That(repeated["requestId"]!.GetValue<string>()).IsEqualTo(request["requestId"]!.GetValue<string>());
        await Assert.That(await SnapshotAsync(database, cancellationToken)).IsEqualTo(stored);
        await Assert.That(door.HostCalls).IsEqualTo(0);
    }

    /// <summary>
    /// The same request sent at the same moment on several connections is applied by exactly one of them. Every
    /// other one answers <c>already_applied</c> with the receipt of the one that committed.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(Offered))]
    public async Task Request_SentAtTheSameMomentOnSeveralConnections_IsAppliedByExactlyOne(InstallationKind kind, string type, int version,
        CancellationToken cancellationToken)
    {
        // Arrange
        string database = await WorldAsync((type, version), cancellationToken);
        var doors = new List<IndexRequestDoor>();
        try
        {
            for (var connection = 0; connection < Connections; connection++)
            {
                doors.Add(await IndexRequestDoor.OpenAsync(kind, database, new CapabilityAuthorization(null), cancellationToken));
            }

            JsonObject request = await doors[0].ExampleAsync(type, version, cancellationToken);
            var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Task<CallToolResult>[] sends =
            [
                .. doors.Select(door =>
                {
                    JsonObject copy = request.DeepClone().AsObject();
                    return Task.Run(async () =>
                    {
                        await start.Task;
                        return await door.ChangeAsync(copy, cancellationToken);
                    }, cancellationToken);
                })
            ];

            // Act
            start.SetResult();
            JsonObject[] receipts = [.. (await Task.WhenAll(sends)).Select(ReceiptOf)];

            // Assert
            string[] outcomes = [.. receipts.Select(receipt => receipt["outcome"]!.GetValue<string>()).Order(StringComparer.Ordinal)];
            await Assert.That(string.Join(", ", outcomes))
                .IsEqualTo(string.Join(", ", Enumerable.Repeat("already_applied", Connections - 1).Append("applied")));
            await Assert.That(receipts.Select(receipt => receipt["effects"]!.ToJsonString() + receipt["difference"]!.GetValue<string>()).Distinct().Count())
                .IsEqualTo(1);
            await Assert.That((await KeptRequestsAsync(database, cancellationToken)).Count).IsEqualTo(1);
        }
        finally
        {
            foreach (IndexRequestDoor door in doors)
            {
                await door.DisposeAsync();
            }
        }
    }

    /// <summary>
    /// A request that is applied leaves one row in the record of requests, written in the commit of the request: the
    /// request ID, the type and its version, the fingerprint with its version, the target and its workspace, the
    /// outcome, what the request made, and the door. A repeat and a refused request add no row, and the row holds
    /// nothing of the input.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(Offered))]
    public async Task Request_ThatIsApplied_LeavesOneRowInTheRecordOfRequests(InstallationKind kind, string type, int version, CancellationToken cancellationToken)
    {
        // Arrange
        string database = await WorldAsync((type, version), cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, database, new CapabilityAuthorization(null), cancellationToken);
        JsonObject request = await door.ExampleAsync(type, version, cancellationToken);
        JsonObject refused = request.DeepClone().AsObject();
        refused["requestId"] = "7f3c1e52-0a4b-4d86-9c11-5e2f8a6b0d37";
        refused["input"]!.AsObject()[Marker] = Marker;

        // Act
        JsonObject receipt = ReceiptOf(await door.ChangeAsync(request, cancellationToken));
        await door.ChangeAsync(request, cancellationToken);
        await door.ChangeAsync(refused, cancellationToken);

        // Assert
        IReadOnlyList<KeptRequest> kept = await KeptRequestsAsync(database, cancellationToken);
        await Assert.That(kept.Count).IsEqualTo(1);
        KeptRequest row = kept[0];
        var made = new JsonObject { ["effects"] = receipt["effects"]!.DeepClone(), ["difference"] = receipt["difference"]!.DeepClone() };
        await Assert.That(row.RequestId).IsEqualTo(Guid.Parse(request["requestId"]!.GetValue<string>()));
        await Assert.That((row.Type, row.Version)).IsEqualTo((type, (long)version));
        await Assert.That(row.Fingerprint).IsEqualTo(FingerprintOf(request));
        await Assert.That(row.Fingerprint).StartsWith("v1:");
        await Assert.That(row.Target).IsEqualTo(request["target"]!.GetValue<string>());
        await Assert.That(row.WorkspaceId).IsEqualTo(s_exampleWorkspace);
        await Assert.That((row.Outcome, row.Door, row.Asker, row.Confirmed)).IsEqualTo(("applied", "model_tool", (string?)null, 0L));
        await Assert.That(JsonNode.DeepEquals(JsonNode.Parse(row.ReceiptJson), made)).IsTrue().Because(row.ReceiptJson);
        await Assert.That(row.CommittedAt).IsGreaterThan(0L);
    }

    /// <summary>
    /// A request ID that was used is refused for a request with other content, and the refusal changes nothing.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(Offered))]
    public async Task RequestId_UsedForOtherContent_IsRefusedAndNothingChanges(InstallationKind kind, string type, int version, CancellationToken cancellationToken)
    {
        // Arrange
        string database = await WorldAsync((type, version), cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, database, new CapabilityAuthorization(null), cancellationToken);
        JsonObject request = await door.ExampleAsync(type, version, cancellationToken);
        await door.ChangeAsync(request, cancellationToken);
        string stored = await SnapshotAsync(database, cancellationToken);
        JsonObject other = request.DeepClone().AsObject();
        s_cases[(type, version)].ChangeContent(other["input"]!.AsObject());

        // Act
        CallToolResult result = await door.ChangeAsync(other, cancellationToken);

        // Assert
        JsonObject receipt = ReceiptOf(result);
        await Assert.That(result.IsError is true).IsTrue();
        await Assert.That(receipt["code"]!.GetValue<string>()).IsEqualTo("request_id_reused");
        await Assert.That(receipt["retry"]!.GetValue<string>()).IsEqualTo("fix_request");
        await Assert.That(new[] { "rejected", "not_committed" }).Contains(receipt["outcome"]!.GetValue<string>());
        await Assert.That(FailureKindOf(result)).IsEqualTo(nameof(ModuleFailure.Conflict));
        await Assert.That(await SnapshotAsync(database, cancellationToken)).IsEqualTo(stored);
        await Assert.That(ReceiptOf(await door.ChangeAsync(request, cancellationToken))["outcome"]!.GetValue<string>()).IsEqualTo("already_applied");
    }

    /// <summary>
    /// A request ID is unique in the database and not within one type: a request of another type with a request ID
    /// that was used is refused, and the refusal changes nothing.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(Offered))]
    public async Task RequestId_UsedByAnotherType_IsRefusedAndNothingChanges(InstallationKind kind, string type, int version, CancellationToken cancellationToken)
    {
        // Arrange
        string database = await WorldAsync((type, version), cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, database, new CapabilityAuthorization(null), cancellationToken);
        JsonObject request = await door.ExampleAsync(type, version, cancellationToken);
        await door.ChangeAsync(request, cancellationToken);
        string stored = await SnapshotAsync(database, cancellationToken);
        var codes = new List<string>();

        // Act
        foreach ((_, string other, int otherVersion) in Offered().Where(offered => offered.Kind == kind && offered.Type != type))
        {
            JsonObject second = await door.ExampleAsync(other, otherVersion, cancellationToken);
            second["requestId"] = request["requestId"]!.GetValue<string>();
            codes.Add(ReceiptOf(await door.ChangeAsync(second, cancellationToken))["code"]?.GetValue<string>() ?? "none");
        }

        // Assert
        await Assert.That(codes.Distinct()).IsEquivalentTo(new[] { "request_id_reused" });
        await Assert.That(await SnapshotAsync(database, cancellationToken)).IsEqualTo(stored);
    }

    /// <summary>
    /// A caller without the action of the request type is refused before the input is read: the refusal is
    /// <c>not_allowed</c> also for an input that breaks the contract, and it says nothing about that input.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(Offered))]
    public async Task Caller_WithoutTheAction_IsRefusedBeforeTheInputIsRead(InstallationKind kind, string type, int version, CancellationToken cancellationToken)
    {
        // Arrange
        string database = await WorldAsync((type, version), cancellationToken);
        string stored = await SnapshotAsync(database, cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, database, new CapabilityAuthorization(IndexActions.Read),
            cancellationToken);
        JsonObject request = await door.ExampleAsync(type, version, cancellationToken);
        request["input"] = new JsonObject { [Marker] = Marker };

        // Act
        CallToolResult result = await door.ChangeAsync(request, cancellationToken);

        // Assert
        JsonObject receipt = ReceiptOf(result);
        await Assert.That(result.IsError is true).IsTrue();
        await Assert.That(receipt["code"]!.GetValue<string>()).IsEqualTo("not_allowed");
        await Assert.That(receipt["retry"]!.GetValue<string>()).IsEqualTo("after_permission");
        await Assert.That(receipt["outcome"]!.GetValue<string>()).IsEqualTo("rejected");
        await Assert.That(receipt.ContainsKey("field")).IsFalse();
        await Assert.That(receipt.ToJsonString()).DoesNotContain(Marker);
        await Assert.That(FailureKindOf(result)).IsEqualTo(nameof(ModuleFailure.Forbidden));
        await Assert.That(await SnapshotAsync(database, cancellationToken)).IsEqualTo(stored);
    }

    /// <summary>
    /// An input that breaks the contract is refused with <c>invalid_input</c>, the field that is at fault and the
    /// address of the contract, and nothing is stored.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(Offered))]
    public async Task Input_ThatBreaksTheContract_IsRefusedWithTheFieldAndTheContractAddress(InstallationKind kind, string type, int version,
        CancellationToken cancellationToken)
    {
        // Arrange
        string database = await WorldAsync((type, version), cancellationToken);
        string stored = await SnapshotAsync(database, cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, database, new CapabilityAuthorization(null), cancellationToken);
        JsonObject request = await door.ExampleAsync(type, version, cancellationToken);
        request["input"]!.AsObject()["notAField"] = 1;

        // Act
        CallToolResult result = await door.ChangeAsync(request, cancellationToken);

        // Assert
        JsonObject receipt = ReceiptOf(result);
        await Assert.That(result.IsError is true).IsTrue();
        await Assert.That(receipt["code"]!.GetValue<string>()).IsEqualTo("invalid_input");
        await Assert.That(receipt["retry"]!.GetValue<string>()).IsEqualTo("fix_request");
        await Assert.That(receipt["outcome"]!.GetValue<string>()).IsEqualTo("rejected");
        await Assert.That(receipt["field"]!.GetValue<string>()).IsEqualTo("input.notAField");
        await Assert.That(receipt["contract"]!.GetValue<string>()).IsEqualTo(ContractAddress.Of(type, version));
        await Assert.That(FailureKindOf(result)).IsEqualTo(nameof(ModuleFailure.Validation));
        await Assert.That(await SnapshotAsync(database, cancellationToken)).IsEqualTo(stored);
    }

    /// <summary>
    /// A precondition that the request type does not declare is refused as a fault against the contract.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(Offered))]
    public async Task Preconditions_ThatATypeDoesNotDeclare_AreRefused(InstallationKind kind, string type, int version, CancellationToken cancellationToken)
    {
        // Arrange
        string database = await WorldAsync((type, version), cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, database, new CapabilityAuthorization(null), cancellationToken);
        JsonObject contract = await door.ReadAsync(ContractAddress.Of(type, version), cancellationToken);
        JsonObject request = contract["example"]!.DeepClone().AsObject();
        request["preconditions"] = new JsonObject { ["notAPrecondition"] = "x" };

        // Act
        CallToolResult result = await door.ChangeAsync(request, cancellationToken);

        // Assert
        JsonObject receipt = ReceiptOf(result);
        await Assert.That(contract["preconditions"]!.AsObject().Count).IsEqualTo(0)
            .Because("a request type that declares a precondition needs the case of a stale precondition in this class: refused with head_changed and the current revision");
        await Assert.That(receipt["code"]!.GetValue<string>()).IsEqualTo("invalid_input");
        await Assert.That(receipt["field"]!.GetValue<string>()).IsEqualTo("preconditions.notAPrecondition");
    }

    /// <summary>
    /// A failure of the store before the commit leaves nothing of the request behind, whichever table of the request
    /// fails, the record of requests included: the refusal is <c>storage_unavailable</c>, no row is added, and the
    /// same request is applied afterwards.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(Offered))]
    public async Task Failure_BeforeTheCommit_StoresNothingOfTheRequest(InstallationKind kind, string type, int version, CancellationToken cancellationToken)
    {
        // Arrange: learn which tables the request writes, by applying it once to a world of its own.
        string probe = await WorldAsync((type, version), cancellationToken);
        IReadOnlyDictionary<string, long> before = await RowsAsync(probe, cancellationToken);
        await using (IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, probe, new CapabilityAuthorization(null), cancellationToken))
        {
            await door.ChangeAsync(await door.ExampleAsync(type, version, cancellationToken), cancellationToken);
        }

        IReadOnlyDictionary<string, long> after = await RowsAsync(probe, cancellationToken);
        string[] written = [.. after.Where(table => table.Value > before[table.Key]).Select(table => table.Key)];
        await Assert.That(written).Contains(RequestsTable);

        foreach (string table in written)
        {
            string database = await WorldAsync((type, version), cancellationToken);
            string stored = await SnapshotAsync(database, cancellationToken);
            await ExecuteAsync(database, $"CREATE TRIGGER injected_failure BEFORE INSERT ON \"{table}\" BEGIN SELECT RAISE(ABORT, 'injected'); END;",
                cancellationToken);
            await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, database, new CapabilityAuthorization(null), cancellationToken);
            JsonObject request = await door.ExampleAsync(type, version, cancellationToken);

            // Act
            CallToolResult failed = await door.ChangeAsync(request, cancellationToken);
            string left = await SnapshotAsync(database, cancellationToken);
            await ExecuteAsync(database, "DROP TRIGGER injected_failure;", cancellationToken);
            CallToolResult retried = await door.ChangeAsync(request, cancellationToken);

            // Assert
            JsonObject receipt = ReceiptOf(failed);
            await Assert.That(failed.IsError is true).IsTrue().Because(table);
            await Assert.That(receipt["code"]!.GetValue<string>()).IsEqualTo("storage_unavailable").Because(table);
            await Assert.That(receipt["retry"]!.GetValue<string>()).IsEqualTo("wait").Because(table);
            await Assert.That(receipt["outcome"]!.GetValue<string>()).IsEqualTo("rejected").Because(table);
            await Assert.That(receipt.ToJsonString()).DoesNotContain("injected");
            await Assert.That(left).IsEqualTo(stored).Because(table);
            await Assert.That(ReceiptOf(retried)["outcome"]!.GetValue<string>()).IsEqualTo("applied").Because(table);
        }
    }

    /// <summary>
    /// A commit whose acknowledgement is lost is reported as unsettled, and a repeat with the same request ID settles
    /// it: the request was applied once.
    /// </summary>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(OfferedStandalone))]
    public async Task Commit_WhoseAcknowledgementIsLost_IsSettledByARepeat(string type, int version, CancellationToken cancellationToken)
    {
        // Arrange
        string database = await WorldAsync((type, version), cancellationToken);
        var acknowledgement = new LostSqliteCommitAcknowledgement();
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(InstallationKind.Standalone, database, new CapabilityAuthorization(null),
            cancellationToken, acknowledgement);
        JsonObject request = await door.ExampleAsync(type, version, cancellationToken);
        acknowledgement.Arm();

        // Act
        CallToolResult lost = await door.ChangeAsync(request, cancellationToken);
        string stored = await SnapshotAsync(database, cancellationToken);
        CallToolResult repeated = await door.ChangeAsync(request, cancellationToken);

        // Assert
        JsonObject receipt = ReceiptOf(lost);
        await Assert.That(lost.IsError is true).IsTrue();
        await Assert.That(receipt["code"]!.GetValue<string>()).IsEqualTo("outcome_unknown");
        await Assert.That(receipt["retry"]!.GetValue<string>()).IsEqualTo("same_request");
        await Assert.That(receipt["outcome"]!.GetValue<string>()).IsEqualTo("unknown");
        await Assert.That(ToolResults.WriteOutcomeOf(lost)).IsEqualTo(WriteOutcome.Unknown);
        await Assert.That(ReceiptOf(repeated)["outcome"]!.GetValue<string>()).IsEqualTo("already_applied");
        await Assert.That(await SnapshotAsync(database, cancellationToken)).IsEqualTo(stored);
    }

    /// <summary>
    /// Every request takes its permit at the permission step. The budget of the effect is drawn once, inside the
    /// write of a request that is new: a request that its contract refuses, a repeat and a reused request ID draw
    /// nothing of it.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(Offered))]
    public async Task EffectBudget_IsDrawnOnlyByARequestThatIsNew(InstallationKind kind, string type, int version, CancellationToken cancellationToken)
    {
        // Arrange
        string database = await WorldAsync((type, version), cancellationToken);
        var caller = new CountingCaller();
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, database, caller, cancellationToken);
        int actions = Find(IndexRequestTypes.All, type, version).ActionsIn(kind)!.Count;
        JsonObject request = await door.ExampleAsync(type, version, cancellationToken);
        JsonObject broken = request.DeepClone().AsObject();
        broken["requestId"] = "7f3c1e52-0a4b-4d86-9c11-5e2f8a6b0d37";
        broken["input"]!.AsObject()["notAField"] = 1;
        JsonObject reused = request.DeepClone().AsObject();
        s_cases[(type, version)].ChangeContent(reused["input"]!.AsObject());

        // Act
        await door.ChangeAsync(broken, cancellationToken);
        int beforeTheFirst = caller.Charges;
        await door.ChangeAsync(request, cancellationToken);
        int afterTheFirst = caller.Charges;
        await door.ChangeAsync(request, cancellationToken);
        await door.ChangeAsync(reused, cancellationToken);

        // Assert
        await Assert.That(beforeTheFirst).IsEqualTo(0);
        await Assert.That(afterTheFirst).IsEqualTo(actions);
        await Assert.That(caller.Charges).IsEqualTo(actions);
        await Assert.That(caller.Demands).IsEqualTo(4 * actions);
    }

    /// <summary>
    /// Each request that reached the lookup of its type leaves one log line: the type, the version, the request ID,
    /// the outcome, the code, the door, whether a person said yes, and the fingerprint. The line holds no text that
    /// the client sent, also not the name of a type that is not registered.
    /// </summary>
    /// <param name="kind">The kind of installation.</param>
    /// <param name="type">The name of the request type.</param>
    /// <param name="version">The version of the request type.</param>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [MethodDataSource(nameof(Offered))]
    public async Task Request_ThatReachedItsType_LeavesOneLogLineWithoutTextOfTheClient(InstallationKind kind, string type, int version,
        CancellationToken cancellationToken)
    {
        // Arrange
        string database = await WorldAsync((type, version), cancellationToken);
        await using IndexRequestDoor door = await IndexRequestDoor.OpenAsync(kind, database, new CapabilityAuthorization(null), cancellationToken);
        JsonObject applied = await door.ExampleAsync(type, version, cancellationToken);
        JsonObject refused = applied.DeepClone().AsObject();
        refused["requestId"] = "7f3c1e52-0a4b-4d86-9c11-5e2f8a6b0d37";
        refused["input"]!.AsObject()[Marker] = Marker;
        JsonObject unregistered = applied.DeepClone().AsObject();
        unregistered["requestId"] = "c2a9d4f0-6b17-4e3a-8f52-1d0e7b9a4c68";
        // The boundary leaves the name of a type to the registry, which reads it as it is registered.
        unregistered["type"] = type.ToUpperInvariant();

        // Act
        await door.ChangeAsync(applied, cancellationToken);
        await door.ChangeAsync(refused, cancellationToken);
        await door.ChangeAsync(unregistered, cancellationToken);

        // Assert
        string[] records = [.. door.Log.Entries.Where(entry => entry.Category == RequestLog.Category).Select(entry => entry.Message)];
        await Assert.That(records).IsEquivalentTo(new[]
        {
            $"Request {type} version {version}, request {applied["requestId"]!.GetValue<string>()}: applied, code none, door model_tool, confirmed no, fingerprint {FingerprintOf(applied)}.",
            $"Request {type} version {version}, request 7f3c1e52-0a4b-4d86-9c11-5e2f8a6b0d37: rejected, code invalid_input, door model_tool, confirmed no, fingerprint {FingerprintOf(refused)}.",
            $"Request unknown version {version}, request c2a9d4f0-6b17-4e3a-8f52-1d0e7b9a4c68: rejected, code unknown_type, door model_tool, confirmed no, fingerprint none."
        });
        await Assert.That(records.Where(record => record.Contains(Marker, StringComparison.Ordinal) || record.Contains(type.ToUpperInvariant(), StringComparison.Ordinal))).IsEmpty();
    }

    private const string RequestsTable = "Requests";

    // A fresh database with the workspace of the examples and what the example of the type needs to exist.
    private async Task<string> WorldAsync((string Type, int Version)? type, CancellationToken cancellationToken)
    {
        string path = Path.Combine(_directory.Path, $"world-{Interlocked.Increment(ref _worlds)}", "epic.db");
        IndexTestApplication application = await IndexRequestDoor.CreateWorldAsync(path, s_exampleWorkspace, cancellationToken);
        if (type is { } prepared)
        {
            await s_cases[prepared].Prepare(application);
        }

        return path;
    }

    // The number of rows in each table of Index and in the record of requests, which is everything a request of Index can change.
    private static async Task<IReadOnlyDictionary<string, long>> RowsAsync(string database, CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        DbConnection connection = db.Database.GetDbConnection();
        await connection.OpenAsync(cancellationToken);
        var tables = new List<string>();
        await using (DbCommand list = connection.CreateCommand())
        {
            list.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' " +
                $"AND (name LIKE 'Index%' OR name LIKE 'Dossier%' OR name = '{RequestsTable}') ORDER BY name";
            await using DbDataReader reader = await list.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                tables.Add(reader.GetString(0));
            }
        }

        var rows = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (string table in tables)
        {
            await using DbCommand count = connection.CreateCommand();
            count.CommandText = $"SELECT count(*) FROM \"{table}\"";
            rows[table] = (long)(await count.ExecuteScalarAsync(cancellationToken))!;
        }

        return rows;
    }

    private static async Task<string> SnapshotAsync(string database, CancellationToken cancellationToken) =>
        string.Join(", ", (await RowsAsync(database, cancellationToken)).OrderBy(table => table.Key, StringComparer.Ordinal)
            .Select(table => $"{table.Key}: {table.Value}"));

    // The rows of the record of requests, read as the database holds them.
    private static async Task<IReadOnlyList<KeptRequest>> KeptRequestsAsync(string database, CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        DbConnection connection = db.Database.GetDbConnection();
        await connection.OpenAsync(cancellationToken);
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = "SELECT RequestId, Type, Version, Fingerprint, Target, WorkspaceId, Outcome, Door, Asker, Confirmed, ReceiptJson, CommittedAt " +
            $"FROM \"{RequestsTable}\" ORDER BY CommittedAt, RequestId";
        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        var kept = new List<KeptRequest>();
        while (await reader.ReadAsync(cancellationToken))
        {
            kept.Add(new(Guid.Parse(reader.GetString(0)), reader.GetString(1), reader.GetInt64(2), reader.GetString(3), reader.GetString(4),
                await reader.IsDBNullAsync(5, cancellationToken) ? null : Guid.Parse(reader.GetString(5)), reader.GetString(6), reader.GetString(7),
                await reader.IsDBNullAsync(8, cancellationToken) ? null : reader.GetString(8), reader.GetInt64(9), reader.GetString(10),
                reader.GetInt64(11)));
        }

        return kept;
    }

    private static async Task ExecuteAsync(string database, string sql, CancellationToken cancellationToken)
    {
        await using EpicDbContext db = EpicDbContextFactory.Create(database);
        await db.Database.ExecuteSqlRawAsync(sql, cancellationToken);
    }

    // The fingerprint that the library gives the request as the client sent it.
    private static string FingerprintOf(JsonObject request) => RequestFingerprint.Of(new(
        request["type"]!.GetValue<string>(), request["version"]!.GetValue<int>(), Guid.Parse(request["requestId"]!.GetValue<string>()),
        request["target"]!.GetValue<string>(),
        request["preconditions"] is { } preconditions ? JsonSerializer.SerializeToElement(preconditions) : null,
        JsonSerializer.SerializeToElement(request["input"])));

    private static JsonObject ReceiptOf(CallToolResult result) => IndexRequestDoor.ReceiptOf(result);

    private static string? FailureKindOf(CallToolResult result) => ConnectedIndexServer.FailureOf(result).Kind;

    private sealed record TypeCase(Func<IndexTestApplication, Task> Prepare, Action<JsonObject> ChangeContent);

    private sealed record KeptRequest(Guid RequestId, string Type, long Version, string Fingerprint, string Target, Guid? WorkspaceId, string Outcome,
        string Door, string? Asker, long Confirmed, string ReceiptJson, long CommittedAt);

    /// <summary>
    /// Permits every action and counts what a typed request takes: a permit at the permission step, and the budget
    /// of the effect inside the write.
    /// </summary>
    private sealed class CountingCaller : ICapabilityAuthorization
    {
        private int _demands;
        private int _charges;

        internal int Demands => _demands;

        internal int Charges => _charges;

        public bool Allows(string action) => true;

        public void Demand(string action)
        {
        }

        public void Demand(CapabilityCheck check) => Interlocked.Increment(ref _demands);

        public void Charge(CapabilityCheck check) => Interlocked.Increment(ref _charges);
    }
}
