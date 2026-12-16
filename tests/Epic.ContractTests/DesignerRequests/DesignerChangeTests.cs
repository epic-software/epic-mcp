using System.Text.Json.Nodes;
using Epic.Designer.Addresses;
using Epic.Designer.Requests;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Requests;
using Epic.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.DesignerRequests;

/// <summary>
/// Changes Designer models through <c>designer_change</c> of a real server, as a model does: each request goes to an
/// address that an earlier receipt or read returned, and the result is read back through <c>designer_read</c>.
/// </summary>
[Property("Boundary", "Contract")]
public sealed class DesignerChangeTests
{
    private const string Marker = "text-only-the-client-knows";
    private static readonly Guid s_workspace = DesignerRequestDoor.Workspace;
    private static readonly string s_workspaceAddress = DesignerAddress.OfWorkspace(s_workspace);

    /// <summary>
    /// A domain, two concepts, a field and a relationship, each made from the address the previous receipt returned,
    /// read back as they were sent.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task Change_DomainConceptFieldAndRelationship_ReadBackAsSent(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        JsonObject catalog = await door.CatalogAsync(cancellationToken);
        string domain = Made(await door.ApplyAsync(Request(SaveDomainRequest.TypeName, 1, catalog["address"]!.GetValue<string>(),
            new() { ["name"] = "Shipping", ["purpose"] = "Sends paid orders to customers.", ["reviewStatus"] = "Draft" }), cancellationToken));
        string order = Made(await door.ApplyAsync(Request(SaveConceptRequest.TypeName, 2, domain,
            new() { ["name"] = "Parcel", ["definition"] = "A box of products on its way.", ["reviewStatus"] = "Approved", ["kind"] = "AggregateRoot" }),
            cancellationToken));
        string carrier = Made(await door.ApplyAsync(Request(SaveConceptRequest.TypeName, 3, domain,
            new() { ["name"] = "Carrier", ["definition"] = "A company that moves parcels.", ["reviewStatus"] = "Draft", ["kind"] = "Entity" }),
            cancellationToken));
        await door.ApplyAsync(Request(SaveFieldRequest.TypeName, 4, order,
            new() { ["name"] = "Weight", ["dataType"] = "Decimal", ["required"] = true }), cancellationToken);
        string carrierId = (await door.ReadAsync(carrier, cancellationToken))["concept"]!["id"]!.GetValue<string>();
        JsonNode source = (await door.ReadAsync(order, cancellationToken))["concept"]!;
        // A role that is still free has no address to read yet, so the address is written from the IDs that the read returned.
        string relationship = DesignerAddress.OfRelationship(s_workspace, source["domainId"]!.GetValue<string>(), source["id"]!.GetValue<string>(),
            "carrier");
        await door.ApplyAsync(Request(SaveRelationshipRequest.TypeName, 5, relationship,
            new() { ["targetId"] = carrierId, ["kind"] = "References" }), cancellationToken);

        // Act
        JsonObject read = await door.ReadAsync(domain, cancellationToken);

        // Assert
        JsonNode model = read;
        JsonArray concepts = model["concepts"]!.AsArray();
        JsonArray fields = model["fields"]!.AsArray();
        JsonArray relationships = model["relationships"]!.AsArray();
        await Assert.That((model["domain"]!["name"]!.GetValue<string>(), model["domain"]!["purpose"]!.GetValue<string>(),
            model["domain"]!["reviewStatus"]!.GetValue<string>())).IsEqualTo(("Shipping", "Sends paid orders to customers.", "Draft"));
        await Assert.That(concepts.Select(concept => (concept!["name"]!.GetValue<string>(), concept["definition"]!.GetValue<string>(),
                concept["reviewStatus"]!.GetValue<string>(), concept["kind"]!.GetValue<string>(), concept["address"]!.GetValue<string>())))
            .IsEquivalentTo([("Parcel", "A box of products on its way.", "Approved", "AggregateRoot", order),
                ("Carrier", "A company that moves parcels.", "Draft", "Entity", carrier)], CollectionOrdering.Any);
        await Assert.That(fields.Select(field => (field!["name"]!.GetValue<string>(), field["dataType"]!.GetValue<string>(),
                field["required"]!.GetValue<bool>())))
            .IsEquivalentTo([("Weight", "Decimal", true)], CollectionOrdering.Matching);
        await Assert.That(relationships.Select(link => (link!["role"]!.GetValue<string>(),
                link["targetId"]!.GetValue<string>(), link["kind"]!.GetValue<string>(), link["address"]!.GetValue<string>())))
            .IsEquivalentTo([("carrier", carrierId, "References", relationship)], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A scenario with its root flow and one step, created in a domain that a request made, read back from the
    /// addresses that the receipt and the read of the scenario return.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task Change_ScenarioWithAFlow_ReadsBackTheScenarioAndItsFlow(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        string domain = await DomainAsync(door, cancellationToken);
        JsonObject create = await ScenarioRequestAsync(door, domain, dryRun: false, cancellationToken);
        JsonObject receipt = await door.ApplyAsync(create, cancellationToken);
        JsonObject scenario = (await door.ReadAsync(Made(receipt), cancellationToken))["scenario"]!.AsObject();

        // Act
        JsonObject flow = await door.ReadAsync(scenario["flowAddress"]!.GetValue<string>(), cancellationToken);

        // Assert
        await Assert.That((scenario["id"]!.GetValue<string>(), scenario["title"]!.GetValue<string>()))
            .IsEqualTo(("ship-order", "Ship an order"));
        await Assert.That(flow["flow"]!["name"]!.GetValue<string>()).IsEqualTo("Shipping");
        await Assert.That(flow["steps"]!.AsArray().Select(step => (step!["label"]!.GetValue<string>(), step["description"]!.GetValue<string>())))
            .IsEquivalentTo([("Pack the parcel", "The packer packs every product.")], CollectionOrdering.Matching);
    }

    /// <summary>
    /// An edit that carries the version of the latest read is applied, and the read after it shows the edit.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task Edit_WithTheVersionOfTheLatestRead_IsApplied(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        string domain = await DomainAsync(door, cancellationToken);
        long version = (await door.ReadAsync(domain, cancellationToken))["domain"]!["version"]!.GetValue<long>();

        // Act
        CallToolResult result = await door.ChangeAsync(DomainEdit(domain, 2, "Delivery", version), cancellationToken);

        // Assert
        JsonObject receipt = DesignerRequestDoor.ReceiptOf(result);
        JsonObject read = await door.ReadAsync(domain, cancellationToken);
        await Assert.That(receipt["outcome"]!.GetValue<string>()).IsEqualTo("applied");
        await Assert.That((read["domain"]!["name"]!.GetValue<string>(), read["domain"]!["version"]!.GetValue<long>()))
            .IsEqualTo(("Delivery", version + 1));
    }

    /// <summary>
    /// An edit that carries an older version than the latest read is refused as a changed head and changes nothing.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task Edit_WithAnOldVersion_IsRefusedAsAChangedHeadAndChangesNothing(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        string domain = await DomainAsync(door, cancellationToken);
        long old = (await door.ReadAsync(domain, cancellationToken))["domain"]!["version"]!.GetValue<long>();
        await door.ApplyAsync(DomainEdit(domain, 2, "Delivery", old), cancellationToken);
        string stored = (await door.ReadAsync(domain, cancellationToken)).ToJsonString();

        // Act
        CallToolResult result = await door.ChangeAsync(DomainEdit(domain, 3, "Dispatch", old), cancellationToken);

        // Assert
        JsonObject receipt = DesignerRequestDoor.ReceiptOf(result);
        await Assert.That((result.IsError is true, receipt["outcome"]!.GetValue<string>(), receipt["code"]!.GetValue<string>()))
            .IsEqualTo((true, "rejected", "head_changed"));
        await Assert.That((await door.ReadAsync(domain, cancellationToken)).ToJsonString()).IsEqualTo(stored);
        await Assert.That(door.Rows().Length).IsEqualTo(2);
    }

    /// <summary>
    /// A repeat of an applied request returns the first receipt marked as repeated, and changes nothing.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task Repeat_OfAnAppliedRequest_ReturnsTheFirstReceiptMarkedAsRepeated(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        JsonObject request = Request(SaveDomainRequest.TypeName, 1, s_workspaceAddress,
            new() { ["name"] = "Shipping", ["purpose"] = "Sends paid orders to customers.", ["reviewStatus"] = "Draft" });
        JsonObject first = await door.ApplyAsync(request, cancellationToken);
        string stored = (await door.CatalogAsync(cancellationToken)).ToJsonString();

        // Act
        CallToolResult result = await door.ChangeAsync(request, cancellationToken);

        // Assert
        JsonObject repeat = DesignerRequestDoor.ReceiptOf(result);
        await Assert.That(repeat["outcome"]!.GetValue<string>()).IsEqualTo("already_applied");
        repeat["outcome"] = "applied";
        await Assert.That(repeat.ToJsonString()).IsEqualTo(first.ToJsonString());
        await Assert.That((await door.CatalogAsync(cancellationToken)).ToJsonString()).IsEqualTo(stored);
        await Assert.That(door.Rows().Length).IsEqualTo(1);
    }

    /// <summary>
    /// The request ID of an applied request with other content is refused as a reused ID, and changes nothing.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RequestId_ReusedWithOtherContent_IsRefusedAndChangesNothing(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        await door.ApplyAsync(Request(SaveDomainRequest.TypeName, 1, s_workspaceAddress,
            new() { ["name"] = "Shipping", ["purpose"] = "Sends paid orders to customers.", ["reviewStatus"] = "Draft" }), cancellationToken);
        string stored = (await door.CatalogAsync(cancellationToken)).ToJsonString();

        // Act
        CallToolResult result = await door.ChangeAsync(Request(SaveDomainRequest.TypeName, 1, s_workspaceAddress,
            new() { ["name"] = "Billing", ["purpose"] = "Sends invoices to customers.", ["reviewStatus"] = "Draft" }), cancellationToken);

        // Assert
        JsonObject receipt = DesignerRequestDoor.ReceiptOf(result);
        await Assert.That((result.IsError is true, receipt["outcome"]!.GetValue<string>(), receipt["code"]!.GetValue<string>()))
            .IsEqualTo((true, "rejected", "request_id_reused"));
        await Assert.That((await door.CatalogAsync(cancellationToken)).ToJsonString()).IsEqualTo(stored);
        await Assert.That(door.Rows().Length).IsEqualTo(1);
    }

    /// <summary>
    /// A type that the kind of installation does not offer gets the same refusal as a name that no kind knows.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task Type_ThatTheKindDoesNotOffer_GetsTheRefusalOfAnUnknownType(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Shared, new CapabilityAuthorization(null),
            cancellationToken);
        string field = DesignerAddress.OfField(s_workspace, "DOM-6f1d2c3b-4a5e-4f60-8b7c-9d0e1f2a3b4c", "CON-1b2c3d4e-5f60-4a7b-8c9d-0e1f2a3b4c5d",
            "FIELD-2c3d4e5f-6a7b-4c8d-9e0f-1a2b3c4d5e6f");
        JsonObject unknown = DesignerRequestDoor.ReceiptOf(await door.ChangeAsync(
            Request("designer.no_such_type", 1, field, new(), new() { [DesignerRequestTypes.ExpectedVersion] = "1" }), cancellationToken));

        // Act
        CallToolResult result = await door.ChangeAsync(
            Request(RemoveFieldRequest.TypeName, 1, field, new(), new() { [DesignerRequestTypes.ExpectedVersion] = "1" }), cancellationToken);

        // Assert
        JsonObject receipt = DesignerRequestDoor.ReceiptOf(result);
        await Assert.That((result.IsError is true, receipt["code"]!.GetValue<string>())).IsEqualTo((true, "unknown_type"));
        await Assert.That(Without(receipt, "type")).IsEqualTo(Without(unknown, "type"));
        await Assert.That(door.Rows()).IsEmpty();
    }

    /// <summary>
    /// A caller without <c>designer.write</c> is refused before the input is read: the refusal says nothing about the
    /// input, and nothing is stored.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task Caller_WithoutDesignerWrite_IsRefusedBeforeTheInputIsRead(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone,
            new CapabilityAuthorization("workspace.read,workspace.write,designer.read"), cancellationToken);

        // Act
        CallToolResult result = await door.ChangeAsync(Request(SaveDomainRequest.TypeName, 1, s_workspaceAddress, new() { [Marker] = Marker }),
            cancellationToken);

        // Assert
        JsonObject receipt = DesignerRequestDoor.ReceiptOf(result);
        await Assert.That((result.IsError is true, receipt["outcome"]!.GetValue<string>(), receipt["code"]!.GetValue<string>()))
            .IsEqualTo((true, "rejected", "not_allowed"));
        await Assert.That(receipt.ContainsKey("field")).IsFalse();
        await Assert.That(receipt.ToJsonString()).DoesNotContain(Marker);
        await Assert.That((await door.CatalogAsync(cancellationToken))["domains"]!.AsArray()).IsEmpty();
        await Assert.That(door.Rows()).IsEmpty();
    }

    /// <summary>
    /// Each applied request leaves one row in the table of requests, with its type, its target, the door it came
    /// through and no asker, because a PC has one person.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task AppliedRequests_LeaveOneRowEach_WithTypeTargetDoorAndAsker(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        string domain = await DomainAsync(door, cancellationToken);

        // Act
        await door.ApplyAsync(Request(SaveConceptRequest.TypeName, 2, domain,
            new() { ["name"] = "Parcel", ["definition"] = "A box of products on its way.", ["reviewStatus"] = "Draft" }), cancellationToken);

        // Assert
        await Assert.That(door.Rows()).IsEquivalentTo(
        [
            (SaveDomainRequest.TypeName, s_workspaceAddress, "model_tool", (string?)null),
            (SaveConceptRequest.TypeName, domain, "model_tool", (string?)null)
        ], CollectionOrdering.Matching);
    }

    /// <summary>
    /// <c>designer.create_scenario</c> with <c>dryRun</c> says what it would create, stores nothing and adds no row.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task CreateScenario_WithDryRun_StoresNothingAndAddsNoRow(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        string domain = await DomainAsync(door, cancellationToken);
        JsonObject preview = await ScenarioRequestAsync(door, domain, dryRun: true, cancellationToken);
        string scenarios = (await door.CatalogAsync(cancellationToken))["domains"]![0]!["scenarioList"]!.GetValue<string>();

        // Act
        CallToolResult result = await door.ChangeAsync(preview, cancellationToken);

        // Assert
        JsonObject receipt = DesignerRequestDoor.ReceiptOf(result);
        await Assert.That((result.IsError is true, receipt["outcome"]!.GetValue<string>(), receipt["effects"]!.AsArray().Count))
            .IsEqualTo((false, "applied", 0));
        await Assert.That((await door.ReadAsync(scenarios, cancellationToken))["scenarios"]!.AsArray()).IsEmpty();
        await Assert.That(door.Rows().Select(row => row.Type)).IsEquivalentTo([SaveDomainRequest.TypeName], CollectionOrdering.Matching);
    }

    // A request with a fixed ID: the number tells the requests of one test apart and orders their rows.
    private static JsonObject Request(string type, int number, string target, JsonObject input, JsonObject? preconditions = null)
    {
        var request = new JsonObject
        {
            ["type"] = type,
            ["version"] = 1,
            ["requestId"] = $"71000000-0000-0000-0000-{number:D12}",
            ["target"] = target,
            ["input"] = input
        };
        if (preconditions is not null)
        {
            request["preconditions"] = preconditions;
        }

        return request;
    }

    private static JsonObject DomainEdit(string domain, int number, string name, long version) =>
        Request(SaveDomainRequest.TypeName, number, domain,
            new() { ["name"] = name, ["purpose"] = "Sends paid orders to customers.", ["reviewStatus"] = "Draft" },
            new() { [DesignerRequestTypes.ExpectedVersion] = version.ToString(System.Globalization.CultureInfo.InvariantCulture) });

    // Makes the domain Shipping with request 1 and answers its address, from the receipt.
    private static async Task<string> DomainAsync(DesignerRequestDoor door, CancellationToken cancellationToken) =>
        Made(await door.ApplyAsync(Request(SaveDomainRequest.TypeName, 1, s_workspaceAddress,
            new() { ["name"] = "Shipping", ["purpose"] = "Sends paid orders to customers.", ["reviewStatus"] = "Draft" }), cancellationToken));

    // The scenario ship-order with the root flow Shipping and one step, with the narrative of the example of the contract.
    private static async Task<JsonObject> ScenarioRequestAsync(DesignerRequestDoor door, string domain, bool dryRun, CancellationToken cancellationToken)
    {
        JsonObject input = (await door.ExampleAsync(CreateScenarioRequest.TypeName, cancellationToken))["input"]!.AsObject();
        input["id"] = "ship-order";
        input["title"] = "Ship an order";
        input["dryRun"] = dryRun;
        JsonObject root = input["rootFlow"]!.AsObject();
        root["name"] = "Shipping";
        root["steps"] = new JsonArray(new JsonObject
        {
            ["reference"] = "pack",
            ["label"] = "Pack the parcel",
            ["description"] = "The packer packs every product.",
            ["position"] = 0
        });
        return Request(CreateScenarioRequest.TypeName, 2, domain, input.DeepClone().AsObject());
    }

    // The address of the first thing a receipt says the request created.
    private static string Made(JsonObject receipt) => receipt["effects"]![0]!["address"]!.GetValue<string>();

    private static string Without(JsonObject receipt, string member)
    {
        JsonObject copy = receipt.DeepClone().AsObject();
        copy.Remove(member);
        return copy.ToJsonString();
    }
}
