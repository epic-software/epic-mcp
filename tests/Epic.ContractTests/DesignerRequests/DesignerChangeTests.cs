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
        await Assert.That((first["outcome"]!.GetValue<string>(), repeat["outcome"]!.GetValue<string>())).IsEqualTo(("applied", "already_applied"));
        await Assert.That(Without(repeat, "outcome")).IsEqualTo(Without(first, "outcome"));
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

    /// <summary>
    /// A dry run looks its request ID up as a send does: the ID of a creation that was stored is refused for a dry
    /// run with other content.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task CreateScenario_DryRunWithTheIdOfAStoredCreation_IsRefusedAsAReusedId(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        string domain = await DomainAsync(door, cancellationToken);
        await door.ApplyAsync(await ScenarioRequestAsync(door, domain, dryRun: false, cancellationToken), cancellationToken);

        // Act
        CallToolResult result = await door.ChangeAsync(await ScenarioRequestAsync(door, domain, dryRun: true, cancellationToken), cancellationToken);

        // Assert
        JsonObject receipt = DesignerRequestDoor.ReceiptOf(result);
        await Assert.That((result.IsError is true, receipt["code"]!.GetValue<string>())).IsEqualTo((true, "request_id_reused"));
    }

    /// <summary>
    /// The receipt of a removed relationship names the new version of its domain, and an edit of the domain sent
    /// with that version is applied.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RemoveRelationship_Receipt_CarriesTheVersionOfTheDomainThatTheNextEditNeeds(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        (string domain, string relationship, JsonObject saved) = await RelationshipAsync(door, cancellationToken);
        JsonObject removed = await door.ApplyAsync(Request(RemoveRelationshipRequest.TypeName, 6, relationship, new() { ["reason"] = "Not needed." },
            Version(Effect(saved, "created", relationship)["revision"]!.GetValue<string>())), cancellationToken);

        // Act
        CallToolResult edit = await door.ChangeAsync(Request(SaveDomainRequest.TypeName, 7, domain,
            new() { ["name"] = "Delivery", ["purpose"] = "Sends paid orders to customers.", ["reviewStatus"] = "Draft" },
            Version(Effect(removed, "revised", domain)["revision"]!.GetValue<string>())), cancellationToken);

        // Assert
        await Assert.That((Effect(removed, "removed", relationship)["address"]!.GetValue<string>(), edit.IsError is true,
                DesignerRequestDoor.ReceiptOf(edit)["outcome"]!.GetValue<string>()))
            .IsEqualTo((relationship, false, "applied"));
    }

    /// <summary>
    /// The receipt of a member names the relationship that contains it with its version, and an edit of that
    /// relationship sent with that version is applied.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task CreateMember_Receipt_CarriesTheVersionOfTheRelationshipThatTheNextEditNeeds(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        string domain = await DomainAsync(door, cancellationToken);
        string parcel = Made(await door.ApplyAsync(Request(SaveConceptRequest.TypeName, 2, domain,
            new() { ["name"] = "Parcel", ["definition"] = "A box of products on its way.", ["reviewStatus"] = "Draft", ["kind"] = "AggregateRoot" }),
            cancellationToken));
        JsonObject member = await door.ApplyAsync(Request(CreateMemberRequest.TypeName, 3, parcel, new()
        {
            ["role"] = "label",
            ["concept"] = new JsonObject { ["name"] = "Label", ["definition"] = "The address on a parcel.", ["reviewStatus"] = "Draft", ["kind"] = "Entity" }
        }), cancellationToken);
        JsonObject contained = member["effects"]![1]!.AsObject();
        string labelId = (await door.ReadAsync(Made(member), cancellationToken))["concept"]!["id"]!.GetValue<string>();

        // Act
        CallToolResult edit = await door.ChangeAsync(Request(SaveRelationshipRequest.TypeName, 4, contained["address"]!.GetValue<string>(),
            new() { ["targetId"] = labelId, ["kind"] = "Contains" }, Version(contained["revision"]!.GetValue<string>())), cancellationToken);

        // Assert
        await Assert.That((contained["kind"]!.GetValue<string>(), edit.IsError is true, DesignerRequestDoor.ReceiptOf(edit)["outcome"]!.GetValue<string>()))
            .IsEqualTo(("created", false, "applied"));
    }

    /// <summary>
    /// The receipt of a created scenario names its root flow and its step by the references of the plan, with the
    /// version of the flow, and an edit of that flow and step sent from the receipt alone is applied.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task CreateScenario_Receipt_NamesTheFlowAndStepThatTheNextEditNeeds(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        string domain = await DomainAsync(door, cancellationToken);
        JsonObject created = await door.ApplyAsync(await ScenarioRequestAsync(door, domain, dryRun: false, cancellationToken), cancellationToken);
        JsonObject flow = Named(created, "root");
        JsonObject step = Named(created, "pack");
        string stepId = (await door.ReadAsync(step["address"]!.GetValue<string>(), cancellationToken))["step"]!["id"]!.GetValue<string>();

        // Act
        CallToolResult edit = await door.ChangeAsync(Request(SaveFlowRequest.TypeName, 3, flow["address"]!.GetValue<string>(), new()
        {
            ["name"] = "Shipping",
            ["steps"] = new JsonArray(new JsonObject
            {
                ["id"] = stepId,
                ["label"] = "Pack and seal",
                ["description"] = "The packer seals every parcel.",
                ["position"] = 0
            })
        }, Version(flow["revision"]!.GetValue<string>())), cancellationToken);

        // Assert
        await Assert.That((edit.IsError is true, DesignerRequestDoor.ReceiptOf(edit)["outcome"]!.GetValue<string>())).IsEqualTo((false, "applied"));
    }

    /// <summary>
    /// The receipt of a child flow names its parent with the new version that the child gave it, and an edit of the
    /// parent sent with that version is applied.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveFlow_ReceiptOfAChild_CarriesTheVersionOfTheParentThatTheNextEditNeeds(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        string domainId = (await door.ReadAsync(await DomainAsync(door, cancellationToken), cancellationToken))["domain"]!["id"]!.GetValue<string>();
        var rootId = new Guid("72000000-0000-0000-0000-000000000001");
        string root = DesignerAddress.OfFlow(s_workspace, domainId, rootId);
        // A new flow has no address to read yet, so the address is written from the IDs that the read returned.
        JsonObject rootMade = await door.ApplyAsync(Request(SaveFlowRequest.TypeName, 2, root, new() { ["name"] = "Shipping" }), cancellationToken);
        JsonObject child = await door.ApplyAsync(Request(SaveFlowRequest.TypeName, 3,
            DesignerAddress.OfFlow(s_workspace, domainId, new Guid("72000000-0000-0000-0000-000000000002")), new()
            {
                ["name"] = "Packing",
                ["parentFlowId"] = rootId.ToString("D"),
                ["position"] = 0,
                ["expectedParentVersion"] = long.Parse(Effect(rootMade, "created", root)["revision"]!.GetValue<string>(),
                    System.Globalization.CultureInfo.InvariantCulture)
            }), cancellationToken);

        // Act
        CallToolResult edit = await door.ChangeAsync(Request(SaveFlowRequest.TypeName, 4, root, new() { ["name"] = "Dispatch" },
            Version(Effect(child, "revised", root)["revision"]!.GetValue<string>())), cancellationToken);

        // Assert
        await Assert.That((edit.IsError is true, DesignerRequestDoor.ReceiptOf(edit)["outcome"]!.GetValue<string>())).IsEqualTo((false, "applied"));
    }

    /// <summary>
    /// The receipt of a scenario saved with a new root flow names the flow with its version, and an edit of the flow
    /// sent with that version is applied.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task SaveScenario_ReceiptWithANewRootFlow_CarriesTheVersionThatTheNextEditNeeds(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        string domain = await DomainAsync(door, cancellationToken);
        string domainId = (await door.ReadAsync(domain, cancellationToken))["domain"]!["id"]!.GetValue<string>();
        JsonObject narrative = (await door.ExampleAsync(CreateScenarioRequest.TypeName, cancellationToken))["input"]!["narrative"]!.DeepClone().AsObject();
        // A new scenario has no address to read yet, so the address is written from the IDs that the read returned.
        JsonObject saved = await door.ApplyAsync(Request(SaveScenarioRequest.TypeName, 2, DesignerAddress.OfScenario(s_workspace, domainId, "ship-order"), new()
        {
            ["title"] = "Ship an order",
            ["narrative"] = narrative,
            ["newProcessFlowId"] = "72000000-0000-0000-0000-000000000003"
        }), cancellationToken);
        JsonObject flow = saved["effects"]![1]!.AsObject();

        // Act
        CallToolResult edit = await door.ChangeAsync(Request(SaveFlowRequest.TypeName, 3, flow["address"]!.GetValue<string>(), new() { ["name"] = "Dispatch" },
            Version(flow["revision"]!.GetValue<string>())), cancellationToken);

        // Assert
        await Assert.That((flow["kind"]!.GetValue<string>(), edit.IsError is true, DesignerRequestDoor.ReceiptOf(edit)["outcome"]!.GetValue<string>()))
            .IsEqualTo(("created", false, "applied"));
    }

    /// <summary>
    /// The receipt of a link that made its requirement names the link and the requirement with its wording version,
    /// and an edit of the wording sent with that version is applied.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task LinkRequirement_Receipt_CarriesTheWordingVersionThatTheNextEditNeeds(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        (string requirement, JsonObject linked, _) = await LinkedRequirementAsync(door, cancellationToken);

        // Act
        CallToolResult edit = await door.ChangeAsync(Request(EditRequirementRequest.TypeName, 5, requirement,
            new() { ["description"] = "Every parcel is sealed and weighed." }, Version(Effect(linked, "created", requirement)["revision"]!.GetValue<string>())),
            cancellationToken);

        // Assert
        await Assert.That((linked["effects"]![0]!["kind"]!.GetValue<string>(), edit.IsError is true, DesignerRequestDoor.ReceiptOf(edit)["outcome"]!.GetValue<string>()))
            .IsEqualTo(("linked", false, "applied"));
    }

    /// <summary>
    /// The receipt of an unlink names the link that went, at the requirement with its wording version; the
    /// requirement stays.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task UnlinkRequirement_ActiveLink_NamesTheLinkThatWentAndKeepsTheRequirement(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        (string requirement, JsonObject linked, string stepId) = await LinkedRequirementAsync(door, cancellationToken);

        // Act
        JsonObject unlinked = await door.ApplyAsync(Request(UnlinkRequirementRequest.TypeName, 5, requirement,
            new() { ["stepId"] = stepId, ["reason"] = "Sealing moved." }), cancellationToken);

        // Assert
        await Assert.That(unlinked["effects"]!.AsArray().Select(effect => (effect!["kind"]!.GetValue<string>(), effect["address"]!.GetValue<string>(),
                effect["previousRevision"]?.GetValue<string>(), effect["revision"]!.GetValue<string>(), effect["name"]!.GetValue<string>())))
            .IsEquivalentTo([("unlinked", requirement, (string?)null, Effect(linked, "created", requirement)["revision"]!.GetValue<string>(), stepId)],
                CollectionOrdering.Matching);
        await Assert.That((await door.ReadAsync(requirement, cancellationToken))["requirement"]!["id"]!.GetValue<string>()).IsEqualTo("REQ-SEAL");
    }

    /// <summary>
    /// An unlink of a link that is not active changes nothing, and its receipt names no effect and says so.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task UnlinkRequirement_NoActiveLink_NamesNoEffectAndSaysNothingChanged(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        (string requirement, _, string stepId) = await LinkedRequirementAsync(door, cancellationToken);
        await door.ApplyAsync(Request(UnlinkRequirementRequest.TypeName, 5, requirement, new() { ["stepId"] = stepId }), cancellationToken);

        // Act
        JsonObject again = await door.ApplyAsync(Request(UnlinkRequirementRequest.TypeName, 6, requirement, new() { ["stepId"] = stepId }), cancellationToken);

        // Assert
        await Assert.That((again["effects"]!.AsArray().Count, again["difference"]!.GetValue<string>()))
            .IsEqualTo((0, $"Nothing changed: requirement REQ-SEAL was not linked to step {stepId}."));
    }

    /// <summary>
    /// The receipt of a removed field names the field with the version it was removed at, and the field is gone.
    /// </summary>
    /// <param name="cancellationToken">Cancels the calls when the test run stops.</param>
    [Test]
    [EpicRequirement("designer-typed-requests")]
    public async Task RemoveField_Receipt_NamesTheFieldThatWent(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerRequestDoor door = await DesignerRequestDoor.OpenAsync(InstallationKind.Standalone, new CapabilityAuthorization(null),
            cancellationToken);
        string domain = await DomainAsync(door, cancellationToken);
        string parcel = Made(await door.ApplyAsync(Request(SaveConceptRequest.TypeName, 2, domain,
            new() { ["name"] = "Parcel", ["definition"] = "A box of products on its way.", ["reviewStatus"] = "Draft" }), cancellationToken));
        JsonObject field = (await door.ApplyAsync(Request(SaveFieldRequest.TypeName, 3, parcel,
            new() { ["name"] = "Weight", ["dataType"] = "Decimal", ["required"] = true }), cancellationToken))["effects"]![0]!.AsObject();

        // Act
        JsonObject removed = await door.ApplyAsync(Request(RemoveFieldRequest.TypeName, 4, field["address"]!.GetValue<string>(), new(),
            Version(field["revision"]!.GetValue<string>())), cancellationToken);

        // Assert
        await Assert.That(removed["effects"]!.AsArray().Select(effect => (effect!["kind"]!.GetValue<string>(), effect["address"]!.GetValue<string>(),
                effect["previousRevision"]?.GetValue<string>(), effect["revision"]?.GetValue<string>())))
            .IsEquivalentTo([("removed", field["address"]!.GetValue<string>(), (string?)field["revision"]!.GetValue<string>(), (string?)null)],
                CollectionOrdering.Matching);
        await Assert.That((await door.ReadAsync(domain, cancellationToken))["fields"]!.AsArray()).IsEmpty();
    }

    // The domain Shipping with the concepts Parcel and Carrier and the relationship carrier between them, with the
    // receipt that made the relationship.
    private static async Task<(string Domain, string Relationship, JsonObject Saved)> RelationshipAsync(DesignerRequestDoor door,
        CancellationToken cancellationToken)
    {
        string domain = await DomainAsync(door, cancellationToken);
        string parcel = Made(await door.ApplyAsync(Request(SaveConceptRequest.TypeName, 2, domain,
            new() { ["name"] = "Parcel", ["definition"] = "A box of products on its way.", ["reviewStatus"] = "Draft", ["kind"] = "AggregateRoot" }),
            cancellationToken));
        string carrier = Made(await door.ApplyAsync(Request(SaveConceptRequest.TypeName, 3, domain,
            new() { ["name"] = "Carrier", ["definition"] = "A company that moves parcels.", ["reviewStatus"] = "Draft", ["kind"] = "Entity" }),
            cancellationToken));
        JsonNode source = (await door.ReadAsync(parcel, cancellationToken))["concept"]!;
        string carrierId = (await door.ReadAsync(carrier, cancellationToken))["concept"]!["id"]!.GetValue<string>();
        // A role that is still free has no address to read yet, so the address is written from the IDs that the read returned.
        string relationship = DesignerAddress.OfRelationship(s_workspace, source["domainId"]!.GetValue<string>(), source["id"]!.GetValue<string>(), "carrier");
        JsonObject saved = await door.ApplyAsync(Request(SaveRelationshipRequest.TypeName, 4, relationship,
            new() { ["targetId"] = carrierId, ["kind"] = "References" }), cancellationToken);
        return (domain, relationship, saved);
    }

    // A flow with the step Seal, and the new requirement REQ-SEAL linked to it, with the receipt of the link.
    private static async Task<(string Requirement, JsonObject Linked, string StepId)> LinkedRequirementAsync(DesignerRequestDoor door,
        CancellationToken cancellationToken)
    {
        string domainId = (await door.ReadAsync(await DomainAsync(door, cancellationToken), cancellationToken))["domain"]!["id"]!.GetValue<string>();
        const string stepId = "72000000-0000-0000-0000-000000000005";
        // A new flow and a new requirement have no address to read yet, so the addresses are written from the IDs.
        await door.ApplyAsync(Request(SaveFlowRequest.TypeName, 2, DesignerAddress.OfFlow(s_workspace, domainId, new Guid("72000000-0000-0000-0000-000000000004")),
            new()
            {
                ["name"] = "Sealing",
                ["steps"] = new JsonArray(new JsonObject { ["id"] = stepId, ["label"] = "Seal", ["description"] = "The packer seals the parcel.", ["position"] = 0 })
            }), cancellationToken);
        string requirement = DesignerAddress.OfRequirement(s_workspace, "REQ-SEAL");
        JsonObject linked = await door.ApplyAsync(Request(LinkRequirementRequest.TypeName, 3, requirement,
            new() { ["stepId"] = stepId, ["description"] = "Every parcel is sealed." }), cancellationToken);
        return (requirement, linked, stepId);
    }

    // The one effect of a receipt with a kind and an address.
    private static JsonObject Effect(JsonObject receipt, string kind, string address) =>
        receipt["effects"]!.AsArray().Select(effect => effect!.AsObject())
            .Single(effect => effect["kind"]!.GetValue<string>() == kind && effect["address"]!.GetValue<string>() == address);

    // The one effect of a receipt that names a reference of the plan.
    private static JsonObject Named(JsonObject receipt, string name) =>
        receipt["effects"]!.AsArray().Select(effect => effect!.AsObject()).Single(effect => effect["name"]?.GetValue<string>() == name);

    private static JsonObject Version(string version) => new() { [DesignerRequestTypes.ExpectedVersion] = version };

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
        // A creation leaves dryRun out; a dry run sends it as true.
        input.Remove("dryRun");
        if (dryRun)
        {
            input["dryRun"] = true;
        }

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
