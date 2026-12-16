using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Database.Migrations;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Composition;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ScenarioNarrative = Epic.Designer.Contracts.ScenarioNarrative;
using WorkspaceModel = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Exercises the scenario creation contract through the registered MCP adapters and SQLite.
/// </summary>
public sealed class DesignerScenarioCreationTests
{
    /// <summary>
    /// Generated identities need no existence check while the write lock is held.
    /// </summary>
    [Test]
    [EpicRequirement("designer-atomic-scenario-create")]
    public async Task Create_LargerGraphsDoNotAddReads(CancellationToken cancellationToken)
    {
        using var queries = new DesignerQueryLog();
        await using WireFixture app = await WireFixture.StartAsync(LocalDesignerModule.Create(NoDatabase.Path), configure: services =>
        {
            services.AddSingleton<IHostedGitSourceReader, DesignerTests.GitReader>();
            services.AddLogging(builder => builder.AddProvider(queries).AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Information));
        });
        ScenarioCreationPlan seed = await PlanAsync(app, cancellationToken);
        IDesignerScenarioCreation creation = app.Services.GetRequiredService<IDesignerScenarioCreation>();
        int? baseline = null;
        foreach (int count in new[] { 1, 10, 100 })
        {
            ScenarioStepInput[] steps = [.. Enumerable.Range(0, count).Select(i => new ScenarioStepInput($"s{i}", $"Step {i}", "Read a quote", i))];
            ScenarioCreationPlan plan = seed with
            {
                Id = $"quote-{count}",
                RootFlow = new("root", "Quote request", steps),
                RequirementLinks = [],
                Narrative = seed.Narrative with { Placement = null }
            };

            queries.Clear();
            await creation.CreateAsync(plan, Guid.NewGuid(), cancellationToken);
            await Assert.That(queries.Predicates("DesignerScenarios")).IsNotEmpty();
            await Assert.That(queries.Predicates("DesignerProcessSteps")).IsEmpty();
            await Assert.That(queries.Predicates("DesignerProcessFlows")).IsEmpty();
            baseline ??= queries.ReadCount;
            await Assert.That(queries.ReadCount).IsEqualTo(baseline.Value);
        }
    }

    /// <summary>
    /// A preview has no saved effects and an exact retry preserves the original receipt after edits.
    /// </summary>
    [Test]
    [EpicRequirement("designer-atomic-scenario-create")]
    public async Task PreviewAndCreate_KeepTheCompletePlanAndReplayTheOriginalReceipt(CancellationToken cancellationToken)
    {
        await using WireFixture app = await WireFixture.StartAsync(LocalDesignerModule.Create(NoDatabase.Path),
            configure: services => services.AddSingleton<IHostedGitSourceReader, DesignerTests.GitReader>());
        ScenarioCreationPlan plan = await PlanAsync(app, cancellationToken);
        var key = Guid.NewGuid();

        JsonElement preview = AssertSuccess(await Call(app, "designer_scenario_preview", plan, cancellationToken));
        await Assert.That(preview.GetProperty("narrative").GetProperty("placement").GetProperty("section").GetString()).IsEqualTo("Sales");
        await Assert.That(preview.GetProperty("flows").EnumerateArray().Select(flow => flow.GetProperty("reference").GetString()!))
            .IsEquivalentTo(["root", "pricing", "discount"], CollectionOrdering.Matching);
        await Assert.That(preview.GetProperty("requirementLinks")[0].GetProperty("stepReference").GetString()).IsEqualTo("quote");
        await Assert.That(await Processes(app).ListScenariosAsync(plan.WorkspaceId, plan.DomainId, cancellationToken)).IsEmpty();
        await Assert.That(await Processes(app).ListFlowsAsync(plan.WorkspaceId, plan.DomainId, cancellationToken)).IsEmpty();

        JsonElement created = AssertSuccess(await Call(app, "designer_scenario_create", plan, cancellationToken, key));
        Guid step = created.GetProperty("steps").EnumerateArray()
            .Single(item => item.GetProperty("reference").GetString() == "quote").GetProperty("id").GetGuid();
        Guid root = created.GetProperty("scenario").GetProperty("processFlowId").GetGuid();

        JsonElement trace = AssertSuccess(await app.Client.CallToolAsync("designer_scenario_trace", new Dictionary<string, object?>
        {
            ["workspaceId"] = plan.WorkspaceId,
            ["domainId"] = plan.DomainId,
            ["scenarioId"] = plan.Id
        }, cancellationToken: cancellationToken));
        await Assert.That(trace.GetProperty("scenario").GetProperty("processFlowId").GetGuid()).IsEqualTo(root);
        await Assert.That(trace.GetProperty("flows").GetArrayLength()).IsEqualTo(3);
        await Assert.That(trace.GetProperty("steps").GetArrayLength()).IsEqualTo(3);
        JsonElement link = await Assert.That(trace.GetProperty("requirements").EnumerateArray()).HasSingleItem();
        await Assert.That(link.GetProperty("stepId").GetGuid()).IsEqualTo(step);
        await Assert.That(link.GetProperty("requirement").GetProperty("id").GetString()).IsEqualTo("REQ-PRICE");

        await Processes(app).SaveScenarioAsync(new(plan.WorkspaceId, plan.DomainId, plan.Id, "Preserve later edit", plan.Narrative, ExpectedVersion: 0),
            cancellationToken);
        JsonElement replay = AssertSuccess(await Call(app, "designer_scenario_create", plan, cancellationToken, key));
        await Assert.That(replay.GetRawText()).IsEqualTo(created.GetRawText());

        CallToolResult changed = await Call(app, "designer_scenario_create", plan with { Title = "Different request" }, cancellationToken, key);
        await AssertRejected(changed, "different request");
        CallToolResult duplicate = await Call(app, "designer_scenario_create", plan, cancellationToken, Guid.NewGuid());
        await AssertRejected(duplicate, "already exists");
        await Assert.That((await Processes(app).ListScenariosAsync(plan.WorkspaceId, plan.DomainId, cancellationToken)).Single().Title)
            .IsEqualTo("Preserve later edit");
    }

    /// <summary>
    /// The create path rechecks occupied placement and invalid references without consuming the retry key.
    /// </summary>
    [Test]
    [EpicRequirement("designer-atomic-scenario-create")]
    public async Task Create_RevalidatesPlacementAndRejectsBrokenReferences(CancellationToken cancellationToken)
    {
        await using WireFixture app = await WireFixture.StartAsync(LocalDesignerModule.Create(NoDatabase.Path));
        ScenarioCreationPlan plan = await PlanAsync(app, cancellationToken);
        var key = Guid.NewGuid();

        ScenarioCreationPlan broken = plan with { RequirementLinks = [new("REQ-PRICE", "missing")] };
        CallToolResult invalidPreview = await Call(app, "designer_scenario_preview", broken, cancellationToken);
        await Assert.That(invalidPreview.IsError is true).IsTrue();
        await Assert.That(ToolResults.WriteOutcomeOf(invalidPreview)).IsNull();
        await AssertRejected(await Call(app, "designer_scenario_create", broken, cancellationToken, key), "missing");

        ScenarioCreationPlan missingRequirement = plan with { RequirementLinks = [new("REQ-MISSING", "quote")] };
        await AssertRejected(await Call(app, "designer_scenario_create", missingRequirement, cancellationToken, key), "REQ-MISSING");
        ScenarioCreationPlan staleWording = plan with { RequirementLinks = [new("REQ-PRICE", "quote", "older-version")] };
        await AssertRejected(await Call(app, "designer_scenario_create", staleWording, cancellationToken, key), "wording changed");

        ScenarioRootFlowInput root = plan.RootFlow!;
        ScenarioCreationPlan conflictingOrder = plan with { RootFlow = root with { Steps = [new("start", "Start", "Receive a request", 1)] } };
        await AssertRejected(await Call(app, "designer_scenario_create", conflictingOrder, cancellationToken, key), "distinct");
        ScenarioCreationPlan cyclic = plan with
        {
            RootFlow = root with { Subprocesses = [new("cycle", "cycle", "Cyclic subprocess", 0)] }
        };
        await AssertRejected(await Call(app, "designer_scenario_create", cyclic, cancellationToken, key), "cycle");

        AssertSuccess(await Call(app, "designer_scenario_preview", plan, cancellationToken));
        await Processes(app).SaveScenarioAsync(new(plan.WorkspaceId, plan.DomainId, "another-scenario", "Occupy the position", plan.Narrative),
            cancellationToken);
        await AssertRejected(await Call(app, "designer_scenario_create", plan, cancellationToken, key), "Position 0 is taken");
        await Assert.That(await Processes(app).ListFlowsAsync(plan.WorkspaceId, plan.DomainId, cancellationToken)).IsEmpty();

        ScenarioCreationPlan corrected = plan with { Narrative = plan.Narrative with { Placement = new("Sales", null, 0, 1) } };
        AssertSuccess(await Call(app, "designer_scenario_create", corrected, cancellationToken, key));
        await Assert.That((await Processes(app).ListScenariosAsync(plan.WorkspaceId, plan.DomainId, cancellationToken)).Select(scenario => scenario.Id))
            .IsEquivalentTo(["another-scenario", plan.Id], CollectionOrdering.Matching);
    }

    /// <summary>
    /// A failure after inserting the receipt rolls back the scenario and all related writes.
    /// </summary>
    [Test]
    [EpicRequirement("designer-atomic-scenario-create")]
    public async Task Create_RollsBackAfterReceiptInsertAndAllowsAnExactRetry(CancellationToken cancellationToken)
    {
        await using WireFixture app = await WireFixture.StartAsync(LocalDesignerModule.Create(NoDatabase.Path));
        ScenarioCreationPlan plan = await PlanAsync(app, cancellationToken);
        var key = Guid.NewGuid();
        await using EpicDbContext database = EpicDbContextFactory.Create(app.DatabasePath);
        await database.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER ForceScenarioCreationFailure AFTER INSERT ON DesignerScenarioCreations
            BEGIN
                SELECT RAISE(ABORT, 'forced creation failure');
            END;
            """, cancellationToken);

        CallToolResult failed = await Call(app, "designer_scenario_create", plan, cancellationToken, key);

        await Assert.That(failed.IsError is true).IsTrue();
        await Assert.That(ToolResults.WriteOutcomeOf(failed)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That(await Processes(app).ListScenariosAsync(plan.WorkspaceId, plan.DomainId, cancellationToken)).IsEmpty();
        await Assert.That(await Processes(app).ListFlowsAsync(plan.WorkspaceId, plan.DomainId, cancellationToken)).IsEmpty();
        await database.Database.ExecuteSqlRawAsync("DROP TRIGGER ForceScenarioCreationFailure", cancellationToken);

        JsonElement committed = AssertSuccess(await Call(app, "designer_scenario_create", plan, cancellationToken, key));
        await Assert.That(committed.GetProperty("requirementLinks").GetArrayLength()).IsEqualTo(1);
        await Assert.That(await Processes(app).ListScenariosAsync(plan.WorkspaceId, plan.DomainId, cancellationToken)).HasSingleItem();
    }

    /// <summary>
    /// A preview-only request stops after review and a later save uses the reviewed wording versions.
    /// </summary>
    [Test]
    [EpicRequirement("designer-atomic-scenario-create")]
    public async Task AuthorPrompt_GatesWritesAndCarriesVersionsFromPreview(CancellationToken cancellationToken)
    {
        await using WireFixture app = await WireFixture.StartAsync(LocalDesignerModule.Create(NoDatabase.Path));
        GetPromptResult result = await app.Client.GetPromptAsync(DesignerPrompts.AuthorScenarioName,
            new Dictionary<string, object?> { ["description"] = "Preview a quote request" }, cancellationToken: cancellationToken);
        string instructions = string.Concat(result.Messages.Select(message => message.Content).OfType<TextContentBlock>().Select(block => block.Text));

        await Assert.That(instructions).Contains("For a preview-only request, stop after showing the preview");
        await Assert.That(instructions).Contains("Only when the person explicitly asks to save");
        await Assert.That(instructions).Contains("keep the preview's requirement descriptionVersion as expectedDescriptionVersion");
    }

    /// <summary>
    /// The version shown in a preview prevents an approved plan from binding changed wording.
    /// </summary>
    [Test]
    [EpicRequirement("designer-atomic-scenario-create")]
    public async Task PreviewThenCreate_RejectsRequirementWordingChangedAfterReview(CancellationToken cancellationToken)
    {
        await using WireFixture app = await WireFixture.StartAsync(LocalDesignerModule.Create(NoDatabase.Path));
        ScenarioCreationPlan plan = (await PlanAsync(app, cancellationToken)) with { RequirementLinks = [new("REQ-PRICE", "quote")] };

        JsonElement preview = AssertSuccess(await Call(app, "designer_scenario_preview", plan, cancellationToken));
        JsonElement binding = await Assert.That(preview.GetProperty("requirementLinks").EnumerateArray()).HasSingleItem();
        JsonElement requirement = binding.GetProperty("requirement");
        string requirementId = requirement.GetProperty("id").GetString()!;
        string version = requirement.GetProperty("descriptionVersion").GetString()!;
        ScenarioCreationPlan reviewed = plan with
        {
            RequirementLinks = [new(requirementId, binding.GetProperty("stepReference").GetString()!, version)]
        };
        await app.Services.GetRequiredService<IDesignerRequirements>()
            .EditRequirementAsync(new(plan.WorkspaceId, requirementId, "Accept the revised price.", version), cancellationToken);

        CallToolResult result = await Call(app, "designer_scenario_create", reviewed, cancellationToken, Guid.NewGuid());

        await AssertRejected(result, "wording changed");
        await Assert.That(await Processes(app).ListScenariosAsync(plan.WorkspaceId, plan.DomainId, cancellationToken)).IsEmpty();
    }

    /// <summary>
    /// Required positions are validated on the MCP wire even when zero is available.
    /// </summary>
    [Test]
    [Arguments("steps", 0)]
    [Arguments("subprocesses", 1)]
    [EpicRequirement("designer-atomic-scenario-create")]
    public async Task Create_RejectsAMissingPosition(string collection, int index, CancellationToken cancellationToken)
    {
        await using WireFixture app = await WireFixture.StartAsync(LocalDesignerModule.Create(NoDatabase.Path));
        ScenarioCreationPlan plan = await PlanAsync(app, cancellationToken);
        ScenarioRootFlowInput root = plan.RootFlow!;
        plan = plan with { RootFlow = root with { Steps = [root.Steps![0] with { Position = 2 }] } };
        JsonObject wirePlan = JsonSerializer.SerializeToNode(plan, ModuleContract.Json)!.AsObject();
        await Assert.That(wirePlan["rootFlow"]![collection]![index]!.AsObject().Remove("position")).IsTrue();

        CallToolResult result = await Call(app, "designer_scenario_create", wirePlan, cancellationToken, Guid.NewGuid());

        await Assert.That(result.IsError is true).IsTrue();
        await Assert.That(await Processes(app).ListScenariosAsync(plan.WorkspaceId, plan.DomainId, cancellationToken)).IsEmpty();
    }

    /// <summary>
    /// A null plan is actionable and only create reports a rejected write outcome.
    /// </summary>
    [Test]
    [EpicRequirement("designer-atomic-scenario-create")]
    public async Task PreviewAndCreate_ReportNullPlanAsValidation(CancellationToken cancellationToken)
    {
        await using WireFixture app = await WireFixture.StartAsync(LocalDesignerModule.Create(NoDatabase.Path));

        CallToolResult preview = await Call(app, "designer_scenario_preview", null, cancellationToken);
        CallToolResult create = await Call(app, "designer_scenario_create", null, cancellationToken, Guid.NewGuid());

        await Assert.That(preview.IsError is true).IsTrue();
        await Assert.That(ToolResults.WriteOutcomeOf(preview)).IsNull();
        await Assert.That(((TextContentBlock)preview.Content.Single()).Text).Contains("A scenario creation plan is required.");
        await AssertRejected(create, "A scenario creation plan is required.");
    }

    /// <summary>
    /// A receipt retained in the original storage format remains readable independently of the public DTO layout.
    /// </summary>
    [Test]
    [EpicRequirement("designer-atomic-scenario-create")]
    public async Task Create_ReplaysAReceiptWrittenInTheOriginalFormat(CancellationToken cancellationToken)
    {
        await using WireFixture app = await WireFixture.StartAsync(LocalDesignerModule.Create(NoDatabase.Path));
        ScenarioCreationPlan plan = (await PlanAsync(app, cancellationToken)) with
        {
            RootFlow = new("root", "Quote request", [new("quote", "Set price", "Retain the quoted price", 0)],
                [new("pricing", "root", "Pricing", 1)])
        };
        string wordingVersion = plan.RequirementLinks![0].ExpectedDescriptionVersion!;
        var root = Guid.NewGuid();
        var pricing = Guid.NewGuid();
        var quote = Guid.NewGuid();
        var key = Guid.NewGuid();

        await Processes(app).SaveScenarioAsync(new(plan.WorkspaceId, plan.DomainId, plan.Id, plan.Title, plan.Narrative, NewProcessFlowId: root),
            cancellationToken);
        await Processes(app).SaveFlowAsync(new(plan.WorkspaceId, plan.DomainId, root, "Quote request", null, null, ExpectedVersion: 0,
            Steps: [new(quote, "Set price", "Retain the quoted price", 0)]), cancellationToken);
        await Processes(app).SaveFlowAsync(new(plan.WorkspaceId, plan.DomainId, pricing, "Pricing", root, 1, ExpectedParentVersion: 1), cancellationToken);
        await app.Services.GetRequiredService<IDesignerRequirements>().LinkRequirementAsync(new(plan.WorkspaceId, quote, "REQ-PRICE"), cancellationToken);

        const string narrative = """
            {
              "BusinessPurpose": "Give the customer a quote",
              "StartingFacts": {"Preconditions":[],"Assumptions":[]},
              "Interaction": {"Participant":"Sales","Trigger":"The customer requests a quote","InformationUsed":[],"Actions":["Receive request","Set a price","Review discounts"]},
              "SuccessfulOutcome": ["The quote is available"],
              "AlternativeOutcomes": [],
              "OpenQuestions": [],
              "SourceSections": "",
              "Placement": {"Section":"Sales","Group":null,"SectionOrder":0,"Position":0,"IsGroupOverview":false},
              "ProcessDiagram": null
            }
            """;
        using var fingerprintDocument = JsonDocument.Parse($$"""
            {
              "WorkspaceId": "{{plan.WorkspaceId}}",
              "DomainId": "{{plan.DomainId}}",
              "Id": "quote-request",
              "Title": "Quote request",
              "Narrative": {{narrative}},
              "RootFlow": {
                "Reference": "root",
                "Name": "Quote request",
                "Steps": [{"Reference":"quote","Label":"Set price","Description":"Retain the quoted price","Position":0}],
                "Subprocesses": [{"Reference":"pricing","ParentReference":"root","Name":"Pricing","Position":1,"Steps":null}]
              },
              "RequirementLinks": [{"RequirementId":"req-price","StepReference":"quote","ExpectedDescriptionVersion":"{{wordingVersion}}"}]
            }
            """);
        string fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(fingerprintDocument.RootElement)));
        string retainedReceipt = $$$"""
            {
              "Scenario": {"WorkspaceId":"{{{plan.WorkspaceId}}}","DomainId":"{{{plan.DomainId}}}","Id":"quote-request","Title":"Quote request",
                "Narrative":{{{narrative}}},"ProcessFlowId":"{{{root}}}","Version":0},
              "Flows": [{"Reference":"root","Id":"{{{root}}}"},{"Reference":"pricing","Id":"{{{pricing}}}"}],
              "Steps": [{"Reference":"quote","Id":"{{{quote}}}"}],
              "RequirementLinks": [{"StepId":"{{{quote}}}","Requirement":{"Id":"REQ-PRICE","Description":"Retain the quoted price.","DescriptionVersion":"{{{wordingVersion}}}"}}]
            }
            """;
        await using EpicDbContext database = EpicDbContextFactory.Create(app.DatabasePath);
        await database.Database.ExecuteSqlAsync($"""
            INSERT INTO DesignerScenarioCreations (WorkspaceId, DomainId, IdempotencyKey, ScenarioId, Fingerprint, Receipt)
            VALUES ({plan.WorkspaceId.ToString()}, {plan.DomainId}, {key.ToString()}, {plan.Id}, {fingerprint}, {retainedReceipt})
            """, cancellationToken);

        JsonElement replay = AssertSuccess(await Call(app, "designer_scenario_create", plan, cancellationToken, key));

        await Assert.That(replay.GetProperty("scenario").GetProperty("processFlowId").GetGuid()).IsEqualTo(root);
        await Assert.That(replay.GetProperty("flows").EnumerateArray().Select(flow => flow.GetProperty("id").GetGuid()))
            .IsEquivalentTo([root, pricing], CollectionOrdering.Matching);
        await Assert.That(replay.GetProperty("steps")[0].GetProperty("id").GetGuid()).IsEqualTo(quote);
        JsonElement link = await Assert.That(replay.GetProperty("requirementLinks").EnumerateArray()).HasSingleItem();
        await Assert.That(link.GetProperty("stepId").GetGuid()).IsEqualTo(quote);
        await Assert.That(link.GetProperty("requirement").GetProperty("descriptionVersion").GetString()).IsEqualTo(wordingVersion);
    }

    private static async Task<ScenarioCreationPlan> PlanAsync(WireFixture app, CancellationToken cancellationToken)
    {
        var workspaceId = Guid.NewGuid();
        var workspace = new WorkspaceModel(workspaceId, WorkspaceCatalogScope.OrganizationId, "scenario-create", "Scenario creation");
        app.Services.GetRequiredService<IWorkspaceRegistrationStorageService>()
            .TryRegister(workspace, new Dictionary<Guid, (string Path, string? ShortName)>(), cancellationToken);

        IDesignerDefinitions definitions = app.Services.GetRequiredService<IDesignerDefinitions>();
        string shared = (await definitions.SaveDomainAsync(workspaceId, null, new("Shared", "Shared controls", null, null, null, "Draft"), cancellationToken)).Id;
        string domain = (await definitions.SaveDomainAsync(workspaceId, null, new("Sales", "Quote requests", null, null, null, "Draft"), cancellationToken)).Id;
        var seedStep = Guid.NewGuid();
        await Processes(app).SaveFlowAsync(new(workspaceId, shared, Guid.NewGuid(), "Retained control", null, null,
            Steps: [new(seedStep, "Check", "Retain the quoted price", 0)]), cancellationToken);
        StepRequirementLinkReceipt seeded = await app.Services.GetRequiredService<IDesignerRequirements>()
            .LinkRequirementAsync(new(workspaceId, seedStep, "REQ-PRICE", "Retain the quoted price."), cancellationToken);

        var narrative = new ScenarioNarrative("Give the customer a quote", new([], []),
            new("Sales", "The customer requests a quote", [], ["Receive request", "Set a price", "Review discounts"]),
            ["The quote is available"], [], [], "", new("Sales", null, 0, 0));
        return new(workspaceId, domain, "quote-request", "Quote request", narrative,
            new("root", "Quote request", [new("receive", "Receive", "Read the quote request", 0)],
            [
                new("discount", "pricing", "Discount review", 1, [new("discount-review", "Review discount", "Confirm the discount", 0)]),
                new("pricing", "root", "Pricing", 1, [new("quote", "Set price", "Retain the quoted price", 0)])
            ]),
            [new("req-price", "quote", seeded.Requirement.DescriptionVersion)]);
    }

    private static IDesignerProcesses Processes(WireFixture app) => app.Services.GetRequiredService<IDesignerProcesses>();

    private static Task<CallToolResult> Call(WireFixture app, string tool, object? plan, CancellationToken cancellationToken,
        Guid? key = null)
    {
        Dictionary<string, object?> arguments = new() { ["plan"] = plan };
        if (key is { } idempotencyKey)
        {
            arguments.Add("idempotencyKey", idempotencyKey);
        }

        return app.Client.CallToolAsync(tool, arguments, cancellationToken: cancellationToken).AsTask();
    }

    private static JsonElement AssertSuccess(CallToolResult result) => result.IsError is not true && result.StructuredContent is { } value
        ? value
        : throw new InvalidOperationException(((TextContentBlock)result.Content.Single()).Text);

    private static async Task AssertRejected(CallToolResult result, string details)
    {
        await Assert.That(result.IsError is true).IsTrue();
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That(((TextContentBlock)result.Content.Single()).Text).Contains(details);
    }
}
