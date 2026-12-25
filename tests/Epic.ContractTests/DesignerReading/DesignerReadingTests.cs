using System.Text.Json.Nodes;
using Epic.Designer.Contracts;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Reading;
using Epic.Requests;
using Epic.Testing;
using ModelContextProtocol.Protocol;
using ScenarioNarrative = Epic.Designer.Contracts.ScenarioNarrative;

namespace Epic.ContractTests.DesignerReading;

/// <summary>
/// Holds the two read tools of Designer to the tools they replace: the same data at every address, addresses that
/// read back, lists in pages, one answer for every address that names nothing, and the actions a read demands.
/// </summary>
public sealed class DesignerReadingTests
{
    private const string Requirement = "designer-address-reads";
    private const string Base = "epic://designer/20000000-0000-0000-0000-000000000020";
    private static readonly Guid s_workspace = DesignerReadingFixture.Workspace;
    private static readonly Guid s_acquisition = new("30000000-0000-0000-0000-000000000031");
    private static readonly Guid s_pricing = new("30000000-0000-0000-0000-000000000032");
    private static readonly Guid s_delivery = new("30000000-0000-0000-0000-000000000033");
    private static readonly Guid s_quote = new("40000000-0000-0000-0000-000000000041");

    /// <summary>
    /// Every address answers what the tool it replaces answers for the same data, apart from the addresses it adds.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("domains")]
    [Arguments("domain")]
    [Arguments("scenarios")]
    [Arguments("flows")]
    [Arguments("flow")]
    [Arguments("requirements")]
    [Arguments("requirement")]
    public async Task Read_AddressOfAReplacedRead_ReturnsWhatTheReplacedToolReturns(string read, CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerReadingFixture app = await DesignerReadingFixture.CreateAsync(cancellationToken);
        Arrangement model = await ArrangeAsync(app, cancellationToken);
        var authorization = new RecordingAuthorization();
        (string address, CallToolResult replaced) = read switch
        {
            "domains" => ($"{Base}/domains", await app.DefinitionTools(authorization).ListDomains(s_workspace, cancellationToken: cancellationToken)),
            "domain" => ($"{Base}/domains/{model.Domain}", await app.DefinitionTools(authorization).ReadDomain(s_workspace, model.Domain, cancellationToken)),
            "scenarios" => ($"{Base}/domains/{model.Domain}/scenarios",
                await app.ProcessTools(authorization).ListScenarios(s_workspace, model.Domain, cancellationToken: cancellationToken)),
            "flows" => ($"{Base}/domains/{model.Domain}/flows", await app.ProcessTools(authorization).ListFlows(s_workspace, model.Domain, cancellationToken)),
            "flow" => ($"{Base}/domains/{model.Domain}/flows/{s_acquisition:D}",
                await app.ProcessTools(authorization).ReadFlow(s_workspace, model.Domain, s_acquisition, cancellationToken: cancellationToken)),
            "requirements" => ($"{Base}/requirements", await app.RequirementTools(authorization).ListRequirements(s_workspace, cancellationToken)),
            _ => ($"{Base}/requirements/REQ-02", await app.TraceTools(authorization).ReadRequirementAsync(s_workspace, "REQ-02",
                cancellationToken: cancellationToken))
        };

        // Act
        CallToolResult actual = await app.ReadTools(authorization).Read(address, null, DesignerPage.DefaultLimit, cancellationToken: cancellationToken);

        // Assert
        JsonObject content = Content(actual);
        await Assert.That(content["address"]!.GetValue<string>()).IsEqualTo(address);
        await Assert.That(content.ContainsKey("next")).IsFalse();
        await Assert.That(WithoutAddresses(content)).IsEqualTo(Content(replaced).ToJsonString());
    }

    /// <summary>
    /// A model that starts at the catalogue reads every item back from the address a result gave it.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Read_AddressesFromTheCatalogDownToAFlow_ReadBackEachItem(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerReadingFixture app = await DesignerReadingFixture.CreateAsync(cancellationToken);
        Arrangement model = await ArrangeAsync(app, cancellationToken);
        DesignerReadTools tools = app.ReadTools(new RecordingAuthorization());

        // Act
        JsonObject catalog = Content(await tools.Catalog(s_workspace, cancellationToken: cancellationToken));
        JsonObject domainEntry = catalog["domains"]!.AsArray().Single(domain => domain!["id"]!.GetValue<string>() == model.Domain)!.AsObject();
        JsonObject workspace = await ReadAsync(tools, catalog["address"]!.GetValue<string>(), cancellationToken);
        JsonObject domain = await ReadAsync(tools, domainEntry["address"]!.GetValue<string>(), cancellationToken);
        JsonObject scenarios = await ReadAsync(tools, domainEntry["scenarioList"]!.GetValue<string>(), cancellationToken);
        JsonObject flows = await ReadAsync(tools, domainEntry["flowList"]!.GetValue<string>(), cancellationToken);
        JsonObject requirements = await ReadAsync(tools, catalog["requirementList"]!.GetValue<string>(), cancellationToken);
        (JsonObject Item, string Member)[] listed =
        [
            (domain["domain"]!.AsObject(), "domain"),
            .. Items(domain, "concepts").Select(item => (item, "concept")),
            .. Items(domain, "fields").Select(item => (item, "field")),
            .. Items(domain, "relationships").Select(item => (item, "relationship")),
            .. Items(scenarios, "scenarios").Select(item => (item, "scenario")),
            .. Items(flows, "flows").Select(item => (item, "flow")),
            .. Items(requirements, "requirements").Select(item => (item, "requirement"))
        ];
        string[] readBack =
        [
            .. await Task.WhenAll(listed.Select(async entry =>
                (await ReadAsync(tools, entry.Item["address"]!.GetValue<string>(), cancellationToken))[entry.Member]!.ToJsonString()))
        ];
        JsonObject rootFlow = await ReadAsync(tools,
            Items(scenarios, "scenarios").Single(scenario => scenario["id"]!.GetValue<string>() == "acquire")["flowAddress"]!.GetValue<string>(), cancellationToken);

        // Assert
        await Assert.That(workspace.ToJsonString()).IsEqualTo(catalog.ToJsonString());
        await Assert.That(listed.Select(entry => entry.Item["address"]!.GetValue<string>()).Distinct().Count()).IsEqualTo(1 + 2 + 1 + 1 + 3 + 3 + 3);
        await Assert.That(readBack).IsEquivalentTo(listed.Select(entry => entry.Item.ToJsonString()), CollectionOrdering.Matching);
        await Assert.That(rootFlow["flow"]!["id"]!.GetValue<Guid>()).IsEqualTo(s_acquisition);
        await Assert.That(rootFlow["steps"]!.AsArray().Single()!["id"]!.GetValue<Guid>()).IsEqualTo(s_quote);
    }

    /// <summary>
    /// A list of three read two at a time comes in two pages, and the last page has no next.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Read_ThreeScenariosTwoAtATime_ReturnsTwoPagesAndNoNextOnTheLast(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerReadingFixture app = await DesignerReadingFixture.CreateAsync(cancellationToken);
        Arrangement model = await ArrangeAsync(app, cancellationToken);
        DesignerReadTools tools = app.ReadTools(new RecordingAuthorization());
        string address = $"{Base}/domains/{model.Domain}/scenarios";

        // Act
        JsonObject first = Content(await tools.Read(address, null, 2, cancellationToken: cancellationToken));
        JsonObject last = Content(await tools.Read(address, first["next"]!.GetValue<string>(), 2, cancellationToken: cancellationToken));

        // Assert
        await Assert.That(Items(first, "scenarios").Select(Id)).IsEquivalentTo(["acquire", "deliver"], CollectionOrdering.Matching);
        await Assert.That(first["next"]!.GetValue<string>()).IsEqualTo("2");
        await Assert.That(Items(last, "scenarios").Select(Id)).IsEquivalentTo(["price"], CollectionOrdering.Matching);
        await Assert.That(last.ContainsKey("next")).IsFalse();
        await Assert.That(last["address"]!.GetValue<string>()).IsEqualTo(address);
    }

    /// <summary>
    /// An address that names nothing gets one answer, whether its form is wrong or what it names is not there.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("epic://designer/not-a-workspace/domains")]
    [Arguments("epic://designer/20000000-0000-0000-0000-000000000020/domains/order-acquisition/widgets")]
    [Arguments("epic://designer/20000000-0000-0000-0000-000000000020/domains/nowhere")]
    [Arguments("epic://designer/20000000-0000-0000-0000-000000000020/domains/nowhere/scenarios")]
    [Arguments("epic://designer/20000000-0000-0000-0000-000000000020/requirements/REQ-99")]
    [Arguments("epic://designer/90000000-0000-0000-0000-000000000099")]
    [Arguments("epic://designer/90000000-0000-0000-0000-000000000099/requirements")]
    public async Task Read_AddressThatNamesNothing_GivesTheOneNotFoundAnswer(string address, CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerReadingFixture app = await DesignerReadingFixture.CreateAsync(cancellationToken);
        await ArrangeAsync(app, cancellationToken);
        DesignerReadTools tools = app.ReadTools(new RecordingAuthorization());

        // Act
        CallToolResult actual = await tools.Read(address, null, DesignerPage.DefaultLimit, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(((await Assert.That(actual.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo(DesignerReads.NotFound);
        await Assert.That(actual.StructuredContent).IsNull();
        await Assert.That(actual.Meta!["epic/failure"]!.ToJsonString()).IsEqualTo(
            (await tools.Read("epic://designer/", null, DesignerPage.DefaultLimit, cancellationToken: cancellationToken)).Meta!["epic/failure"]!.ToJsonString());
    }

    /// <summary>
    /// A requirement ID that is longer than an ID can be names nothing, with and without the trace of the
    /// requirement, and gets the one answer of an address that names nothing.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments(true)]
    [Arguments(false)]
    public async Task Read_RequirementIdLongerThanAnIdCanBe_GivesTheOneNotFoundAnswer(bool traces, CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerReadingFixture app = await DesignerReadingFixture.CreateAsync(cancellationToken);
        await ArrangeAsync(app, cancellationToken);
        DesignerReadTools tools = app.ReadTools(new RecordingAuthorization(), traces: traces);

        // Act
        CallToolResult actual = await tools.Read($"{Base}/requirements/REQ-{new string('7', 210)}", null, DesignerPage.DefaultLimit,
            cancellationToken: cancellationToken);

        // Assert
        await Assert.That((actual.IsError, ((TextContentBlock)actual.Content.Single()).Text)).IsEqualTo(((bool?)true, DesignerReads.NotFound));
    }

    /// <summary>
    /// The catalogue of a workspace that does not exist gets the answer of an address that names nothing.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Catalog_WorkspaceThatDoesNotExist_GivesTheOneNotFoundAnswer(CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerReadingFixture app = await DesignerReadingFixture.CreateAsync(cancellationToken);
        DesignerReadTools tools = app.ReadTools(new RecordingAuthorization());

        // Act
        CallToolResult actual = await tools.Catalog(new Guid("90000000-0000-0000-0000-000000000099"), cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual.IsError).IsTrue();
        await Assert.That(((await Assert.That(actual.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo(DesignerReads.NotFound);
    }

    /// <summary>
    /// A shared host demands only the Designer action for a read; a PC also demands the workspace action.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments(InstallationKind.Shared, "designer.read")]
    [Arguments(InstallationKind.Standalone, "workspace.read designer.read")]
    [Arguments(InstallationKind.Connected, "workspace.read designer.read")]
    public async Task Read_InstallationKind_DemandsTheReadActionsOfThatKind(InstallationKind kind, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        await using DesignerReadingFixture app = await DesignerReadingFixture.CreateAsync(cancellationToken);
        var authorization = new RecordingAuthorization();
        DesignerReadTools tools = app.ReadTools(authorization, kind);

        // Act
        CallToolResult actual = await tools.Read($"{Base}/requirements", null, DesignerPage.DefaultLimit, cancellationToken: cancellationToken);

        // Assert
        await Assert.That(actual.IsError).IsNotEqualTo(true);
        await Assert.That(authorization.Demanded).IsEquivalentTo(expected.Split(' '), CollectionOrdering.Matching);
    }

    /// <summary>
    /// A write demands the write actions of the installation, as a read demands the read actions.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments(InstallationKind.Shared, "designer.write")]
    [Arguments(InstallationKind.Standalone, "workspace.write designer.write")]
    [Arguments(InstallationKind.Connected, "workspace.write designer.write")]
    public async Task Demands_Write_AnswersTheWriteActionsOfTheKind(InstallationKind kind, string expected)
    {
        // Arrange
        var installation = new DesignerInstallation(kind);

        // Act
        string[] actual = installation.Demands(writes: true);

        // Assert
        await Assert.That(actual).IsEquivalentTo(expected.Split(' '), CollectionOrdering.Matching);
    }

    // Two domains; in the first two concepts with a field and a relationship, three flows (the first with one step),
    // three scenarios (the first on the first flow) and three requirements on the step. Every value is distinct.
    private static async Task<Arrangement> ArrangeAsync(DesignerReadingFixture app, CancellationToken cancellationToken)
    {
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null,
            new("Order acquisition", "Acquire customer orders.", "Quotes and orders", "Invoices", "Kept short", "Draft"), cancellationToken)).Id;
        await app.Definitions.SaveDomainAsync(s_workspace, null, new("Fulfillment", "Deliver orders.", null, null, null, "Approved"), cancellationToken);
        string order = (await app.Definitions.SaveConceptAsync(s_workspace, domain, null,
            new("Order", "A confirmed purchase.", "Entity", "Root", "Approved"), cancellationToken)).Id;
        string line = (await app.Definitions.SaveConceptAsync(s_workspace, domain, null,
            new("Line", "One ordered product.", "ValueObject", null, "Draft"), cancellationToken)).Id;
        await app.Definitions.SaveFieldAsync(s_workspace, domain, order, null, new("Total", "decimal", true, "Gross"), cancellationToken);
        await app.Definitions.SaveRelationshipAsync(s_workspace, domain, order, "lines", line, "References", null, cancellationToken);
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, s_acquisition, "Acquisition", null, null,
            Steps: [new(s_quote, "Quote", "Build a quote", 0)]), cancellationToken);
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, s_pricing, "Pricing", null, null), cancellationToken);
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, s_delivery, "Delivery", null, null), cancellationToken);
        ScenarioDetail acquire = await app.Processes.SaveScenarioAsync(new(s_workspace, domain, "acquire", "Acquire", Narrative("Acquire an order")), cancellationToken);
        await app.Processes.SaveScenarioAsync(new(s_workspace, domain, "price", "Price", Narrative("Price an order")), cancellationToken);
        await app.Processes.SaveScenarioAsync(new(s_workspace, domain, "deliver", "Deliver", Narrative("Deliver an order")), cancellationToken);
        await app.Processes.SetScenarioFlowAsync(new(s_workspace, domain, acquire.Id, s_acquisition, acquire.Version), cancellationToken);
        await app.Requirements.LinkRequirementAsync(new(s_workspace, s_quote, "REQ-01", "Record the price."), cancellationToken);
        await app.Requirements.LinkRequirementAsync(new(s_workspace, s_quote, "REQ-02", "Name the customer."), cancellationToken);
        await app.Requirements.LinkRequirementAsync(new(s_workspace, s_quote, "REQ-03", "Keep the quote for a year."), cancellationToken);
        return new(domain);
    }

    private static ScenarioNarrative Narrative(string purpose) => new(purpose, new(["Customer exists"], []),
        new("Sales", "Customer requests a quote", ["Customer reference"], ["Read an incoming order"]), ["Order placed"], [], [], "Acquisition");

    private static async Task<JsonObject> ReadAsync(DesignerReadTools tools, string address, CancellationToken cancellationToken) =>
        Content(await tools.Read(address, null, DesignerPage.DefaultLimit, cancellationToken: cancellationToken));

    private static JsonObject Content(CallToolResult result) =>
        JsonNode.Parse(result.StructuredContent?.GetRawText() ?? throw new InvalidOperationException(
            "The call failed: " + string.Concat(result.Content.OfType<TextContentBlock>().Select(block => block.Text))))!.AsObject();

    private static JsonObject[] Items(JsonObject result, string member) => [.. result[member]!.AsArray().Select(item => item!.AsObject())];

    private static string Id(JsonObject item) => item["id"]!.GetValue<string>();

    // The result as the replaced tool writes it: without the addresses a read adds, and without the storage that answered.
    private static string WithoutAddresses(JsonObject result)
    {
        JsonNode copy = result.DeepClone();
        copy.AsObject().Remove("storage");
        Strip(copy);
        return copy.ToJsonString();

        static void Strip(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject item:
                    item.Remove("address");
                    item.Remove("flowAddress");
                    foreach (KeyValuePair<string, JsonNode?> member in item)
                    {
                        Strip(member.Value);
                    }

                    break;
                case JsonArray list:
                    foreach (JsonNode? element in list)
                    {
                        Strip(element);
                    }

                    break;
            }
        }
    }

    private sealed record Arrangement(string Domain);
}
