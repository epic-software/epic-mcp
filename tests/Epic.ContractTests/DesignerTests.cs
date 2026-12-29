using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Epic.Database.Migrations;
using Epic.Database.Migrations.Migrations;
using Epic.Designer;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Sql;
using Epic.Designer.Domain;
using Epic.Infra.Git;
using Epic.Infra.Sqlite;
using Epic.Mcp;
using Epic.Mcp.Host;
using Epic.Modules.Designer;
using Epic.Modules.Designer.Composition;
using Epic.Modules.Reviews.Live;
using Epic.Reviews.Live;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using ScenarioNarrative = Epic.Designer.Contracts.ScenarioNarrative;
using ScenarioPlacement = Epic.Designer.Contracts.ScenarioPlacement;
using WorkspaceModel = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Exercises the Designer application and deployment schema through their public ports.
/// </summary>
public sealed class DesignerTests
{
    private static Task<Fixture> Sut => Fixture.CreateAsync();

    private static readonly Guid s_workspace = new("10000000-0000-0000-0000-000000000010");
    private const string Main = "refs/heads/main";
    private const string Head = "2222222222222222222222222222222222222222";
    private const string LastChange = "1111111111111111111111111111111111111111";
    private static CancellationToken Cancellation => TestContext.Current!.Execution.CancellationToken;

    /// <summary>
    /// Preserves authored scenarios, stable step IDs and shared step and child ordering.
    /// </summary>
    [Test]
    [EpicRequirement("designer-scenario-flows")]
    [EpicRequirement("designer-scoped-storage")]
    public async Task NestedScenario_SavesMixedOrderAndRejectsInvalidMoves()
    {
        // Arrange
        await using Fixture app = await Sut;
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        var root = Guid.NewGuid();
        var nested = Guid.NewGuid();
        var step = Guid.NewGuid();
        var nestedStep = Guid.NewGuid();
        ScenarioDetail scenario = await app.Processes.SaveScenarioAsync(new(s_workspace, domain, "order-acquisition", "Acquire order", Narrative()), Cancellation);

        // Act
        ProcessFlowDetail[] actual = (await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, scenario.Id, Cancellation)).Flows;

        // Assert
        await Assert.That(actual).IsEmpty();
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, root, "Acquisition", null, null,
            Steps: [new(step, "Read", "Read the incoming order", 0)]), Cancellation);
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, nested, "Pricing", root, 1, ExpectedParentVersion: 0,
            Steps: [new(nestedStep, "Price", "Compute the price", 0)]), Cancellation);

        await Assert.That(() => app.Processes.SetScenarioFlowAsync(new(s_workspace, domain, scenario.Id, nested, 0), Cancellation)).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => app.Processes.SaveFlowAsync(new(s_workspace, domain, root, "Acquisition", nested, 1,
            ExpectedVersion: 1, ExpectedParentVersion: 0), Cancellation)).ThrowsExactly<DesignerValidationException>();
        await app.Processes.SetScenarioFlowAsync(new(s_workspace, domain, scenario.Id, root, 0), Cancellation);
        await Assert.That(() => app.Processes.SaveFlowAsync(new(s_workspace, domain, root, "Acquisition", null, null,
            ExpectedVersion: 0), Cancellation)).ThrowsExactly<DesignerConflictException>();
        await Assert.That(() => app.Processes.SaveFlowAsync(new(s_workspace, domain, root, "Acquisition", null, null,
            ExpectedVersion: 1, Steps: [new(step, "Read", "Read the incoming order", 1)]), Cancellation)).ThrowsExactly<DesignerValidationException>();
        app.Queries.Clear();
        ProcessFlowResult reordered = await app.Processes.SaveFlowAsync(new(s_workspace, domain, root, "Acquisition", null, null,
            ExpectedVersion: 1, Steps: [new(step, "Read", "Read the incoming order", 1)], ChildPositions: [new(nested, 0, 0)]), Cancellation);
        await app.Queries.AssertReadsAreScopedTo("DesignerProcessSteps", "ProcessFlowId");
        await Assert.That(reordered.Flow.StructureVersion).IsEqualTo(2);
        await Assert.That((reordered.Steps.Single()).Id).IsEqualTo(step);
        await Assert.That(reordered.DirectChildPositions).IsEquivalentTo([0], CollectionOrdering.Matching);
        await Assert.That((await app.Processes.ReadFlowAsync(s_workspace, domain, root, Cancellation)).DirectChildPositions).IsEquivalentTo(reordered.DirectChildPositions, CollectionOrdering.Matching);

        ScenarioTrace trace = await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, scenario.Id, Cancellation);
        await Assert.That(trace.Flows.Select(flow => flow.Id)).IsEquivalentTo(new[] { root, nested }, CollectionOrdering.Matching);
        await Assert.That(trace.Flows[1].Position).IsEqualTo(0);
        await Assert.That(trace.Steps).Contains(item => item.Id == nestedStep && item.ProcessFlowId == nested);
        await Assert.That(trace.Steps).Contains(item => item.Id == step && item.Position == 1);
        await Assert.That(trace.Scenario.Narrative.BusinessPurpose).IsEqualTo("Acquire an order");
        await Assert.That(((await app.Processes.ListScenariosAsync(s_workspace, domain, Cancellation)).Single()).Title).IsEqualTo("Acquire order");
        await Assert.That(() => app.Processes.ReadFlowAsync(Guid.NewGuid(), domain, root, Cancellation)).ThrowsExactly<DesignerNotFoundException>();

        string other = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput() with { Name = "Fulfillment" }, Cancellation)).Id;
        await Assert.That(() => app.Processes.SaveFlowAsync(new(s_workspace, other, Guid.NewGuid(), "Foreign child",
            root, 2), Cancellation)).ThrowsExactly<DesignerValidationException>();
        var newParent = Guid.NewGuid();
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, newParent, "Quote", null, null), Cancellation);
        await Assert.That(() => app.Processes.SaveFlowAsync(new(s_workspace, domain, nested, "Pricing", newParent, 0,
            ExpectedVersion: 1, ExpectedParentVersion: 0, ExpectedPreviousParentVersion: 1), Cancellation)).ThrowsExactly<DesignerConflictException>();
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, nested, "Pricing", newParent, 0,
            ExpectedVersion: 1, ExpectedParentVersion: 0, ExpectedPreviousParentVersion: 2), Cancellation);
        await Assert.That((await app.Processes.ReadFlowAsync(s_workspace, domain, root, Cancellation)).Flow.StructureVersion).IsEqualTo(3);
        await Assert.That((await app.Processes.ReadFlowAsync(s_workspace, domain, newParent, Cancellation)).Flow.StructureVersion).IsEqualTo(1);
        await Assert.That(((await app.Processes.ReadFlowAsync(s_workspace, domain, nested, Cancellation)).Steps.Single()).Id).IsEqualTo(nestedStep);
        await Assert.That((await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, scenario.Id, Cancellation)).Flows).HasSingleItem();
    }

    /// <summary>
    /// Keeps the requirement list readable as a structured MCP object even when the workspace has no requirements.
    /// </summary>
    [Test]
    [EpicRequirement("designer-step-requirements")]
    public async Task RequirementList_McpReturnsAnObjectWithRequirementRows()
    {
        // Arrange
        await using WireFixture fixture = await WireFixture.StartAsync(LocalDesignerModule.Create(NoDatabase.Path));
        var workspace = new WorkspaceModel(s_workspace, WorkspaceCatalogScope.OrganizationId, "designer-wire", "Designer wire fixture");
        var paths = new Dictionary<Guid, (string Path, string? ShortName)>();

        // Act
        var actual = fixture.Services.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace, paths, Cancellation);

        // Assert
        await Assert.That(actual).IsTrue();

        await Assert.That((await ListRequirements()).EnumerateArray()).IsEmpty();

        string domain = (await fixture.Services.GetRequiredService<IDesignerDefinitions>().SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        var step = Guid.NewGuid();
        await fixture.Services.GetRequiredService<IDesignerProcesses>().SaveFlowAsync(new(s_workspace, domain, Guid.NewGuid(), "Review", null, null,
            Steps: [new(step, "Build", "Build quote", 0)]), Cancellation);
        StepRequirementLinkReceipt linked = await fixture.Services.GetRequiredService<IDesignerRequirements>()
            .LinkRequirementAsync(new(s_workspace, step, "req-01", "Record the price."), Cancellation);

        JsonElement row = await Assert.That((await ListRequirements()).EnumerateArray()).HasSingleItem();
        await Assert.That(row.GetProperty("id").GetString()).IsEqualTo("REQ-01");
        await Assert.That(row.GetProperty("description").GetString()).IsEqualTo("Record the price.");
        await Assert.That(row.GetProperty("descriptionVersion").GetString()).IsEqualTo(linked.Requirement.DescriptionVersion);

        async Task<JsonElement> ListRequirements()
        {
            CallToolResult result = await fixture.Client.CallToolAsync("designer_requirement_list",
                new Dictionary<string, object?> { ["workspaceId"] = s_workspace }, cancellationToken: Cancellation);
            string text = ((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text;
            await Assert.That(result.IsError == true).IsFalse().Because(text);
            await Assert.That(result.StructuredContent).IsNotNull();
            JsonElement structured = result.StructuredContent!.Value;
            await Assert.That(structured.ValueKind).IsEqualTo(JsonValueKind.Object);
            using var document = JsonDocument.Parse(text);
            await Assert.That(JsonElement.DeepEquals(structured, document.RootElement)).IsTrue();
            return structured.GetProperty("requirements");
        }
    }

    /// <summary>
    /// Keeps the inspected baseline when the conclusion contains no code locations.
    /// </summary>
    [Test]
    [EpicRequirement("designer-hosted-evidence")]
    public async Task NegativeAssessment_ReusesAnInspectedBaselineWithoutLocations()
    {
        // Arrange
        await using Fixture app = await Sut;
        RecordImplementationUpdate request = await PrepareAssessmentAsync(app);
        GitInspectionEvidence preview = await app.Evidence.InspectCodeAsync(new(s_workspace, request.GitRepositorySourceId, Main, Head,
            [new("src/Pricing.cs", 1, 2)]), Cancellation);
        app.Git.AdvertisedHead = LastChange;
        RecordImplementationUpdate negative = request with
        {
            Assessment = ImplementationAssessment.NoImplementationFound,
            Summary = "No pricing record was found.",
            Locations = []
        };

        // Act
        Func<Task> act = () => app.Evidence.RecordUpdateAsync(negative, "reviewer", Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerConflictException>();
        await Assert.That(() => app.Evidence.RecordUpdateAsync(negative with
        { PreviewId = preview.PreviewId, ScannedHeadCommit = LastChange }, "reviewer", Cancellation)).ThrowsExactly<DesignerConflictException>();
        ImplementationUpdateDetail saved = await app.Evidence.RecordUpdateAsync(negative with { PreviewId = preview.PreviewId }, "reviewer", Cancellation);

        await Assert.That(saved.Update.Baseline).IsEqualTo(preview.Baseline);
        await Assert.That(saved.Locations).IsEmpty();
        await Assert.That((await app.Evidence.ReadUpdateAsync(s_workspace, saved.Update.Id, Cancellation)).Locations).IsEmpty();
        await Assert.That(app.Git.Captures).IsEqualTo(1);
    }

    [Test]
    [EpicRequirement("designer-update-replay")]
    public async Task RecordUpdate_TheSameIdentityIsIndependentInEachWorkspace()
    {
        // Arrange
        await using Fixture app = await Fixture.CreateAsync(restrictWorkspace: false);
        Guid other = await app.RegisterWorkspace();
        RecordImplementationUpdate first = await PrepareAssessmentAsync(app);
        RecordImplementationUpdate second = (await PrepareAssessmentAsync(app, other)) with
        {
            UpdateId = first.UpdateId,
            Summary = "Another workspace records its own assessment."
        };
        ImplementationUpdateDetail saved = await app.Evidence.RecordUpdateAsync(first, "reviewer", Cancellation);

        // Act
        ImplementationUpdateDetail actual = await app.Evidence.RecordUpdateAsync(second, "reviewer", Cancellation);

        // Assert
        await Assert.That(actual.Update.Id).IsEqualTo(first.UpdateId);
        await Assert.That(actual.Update.Summary).IsEqualTo(second.Summary);
        await Assert.That((await app.Evidence.RecordUpdateAsync(first, "reviewer", Cancellation)).Update).IsEqualTo(saved.Update);
        await Assert.That((await app.Evidence.RecordUpdateAsync(second, "reviewer", Cancellation)).Update).IsEqualTo(actual.Update);
        await Assert.That((await app.Evidence.ReadUpdateAsync(other, first.UpdateId, Cancellation)).Update).IsEqualTo(actual.Update);
        await Assert.That((await app.Evidence.ReadUpdateAsync(s_workspace, first.UpdateId, Cancellation)).Update).IsEqualTo(saved.Update);
    }

    /// <summary>
    /// Keeps retained Designer evidence and work-item links readable after preparing either earlier schema.
    /// </summary>
    [Test]
    [Arguments(SchemaUpgradeFixture.BeforeWorkspaceIdentities)]
    [Arguments(SchemaUpgradeFixture.BeforeWorkspaceProviderConnections)]
    [EpicRequirement("designer-update-replay")]
    [EpicRequirement("designer-work-item-references")]
    public async Task RecordUpdate_PreUpgradeUpdate_ReplaysTheOriginalAssessment(string originalSchema)
    {
        // Arrange
        await using Fixture app = await Fixture.CreateAsync(originalSchema: originalSchema);
        RecordImplementationUpdate request = await PrepareAssessmentAsync(app, storedBeforeUpgrade: true);
        CodeLocationInput location = request.Locations.Single();
        const string actor = "reviewer";
        const string excerpt = "The original reviewed code.";
        string fingerprint = ImplementationUpdateFingerprint.Of(request, actor);
        string update = request.UpdateId.ToString("D");
        bool hasRequestId = originalSchema == SchemaUpgradeFixture.BeforeWorkspaceProviderConnections;
        string row = hasRequestId ? Guid.NewGuid().ToString("D") : update;
        string source = request.GitRepositorySourceId.ToString("D");
        long recorded = DateTimeOffset.UnixEpoch.UtcTicks;
        const string scenario = "acquire";
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        await app.Processes.SaveScenarioAsync(new(s_workspace, domain, scenario, "Acquire order", Narrative()), Cancellation);
        var reference = Guid.NewGuid();
        string boards = Guid.NewGuid().ToString("D");
        await using (EpicDbContext previous = EpicDbContextFactory.Create(app.DatabasePath))
        {
            previous.InsertProvider(boards, WorkspaceCatalogScope.OrganizationId.ToString("D"), "AzureDevOps", "https://dev.azure.com/approved");
            await previous.Database.ExecuteSqlAsync($"""
                INSERT INTO DesignerWorkItemReferences (WorkspaceId, Id, ProviderConnectionId, ExternalId, Title)
                    VALUES ({s_workspace.ToString("D")}, {reference.ToString("D")}, {boards}, '42', 'Retained board item');
                INSERT INTO DesignerScenarioWorkItems (WorkspaceId, DomainId, ScenarioId, WorkItemReferenceId)
                    VALUES ({s_workspace.ToString("D")}, {domain}, {scenario}, {reference.ToString("D")});
                INSERT INTO DesignerImplementationUpdates
                    (Id, WorkspaceId, StepId, RequirementId, GitRepositorySourceId, RefName, ReviewedOrganization,
                     ReviewedLocator, ReviewedRepositoryName, ReviewedRequirementDescription, ReviewedStepDescription,
                     Assessment, Summary, Gaps, RecordedAtUtc, RecordedBy, Sequence, Fingerprint)
                    VALUES ({row}, {s_workspace.ToString("D")}, {request.StepId.ToString("D")}, {request.RequirementId}, {source},
                            {request.RefName}, 'https://github.com/energy', 'energy/pricing', 'pricing', 'Record the price.', 'Build quote',
                            'Implemented', {request.Summary}, NULL, {recorded}, {actor}, 1, {fingerprint});
                INSERT INTO DesignerGitSourceBaselines (ImplementationUpdateId, GitRepositorySourceId, ScannedHeadCommit, ScannedAtUtc)
                    VALUES ({row}, {source}, {Head}, {recorded});
                INSERT INTO DesignerCodeLocations (ImplementationUpdateId, Position, GitRepositorySourceId, RelativePath,
                                                  StartLine, EndLine, Excerpt, LastChangedCommit, Explanation)
                    VALUES ({row}, 0, {source}, {location.RelativePath}, {location.StartLine}, {location.EndLine}, {excerpt},
                            {LastChange}, {location.Explanation});
                """, Cancellation);
            if (hasRequestId)
            {
                await previous.Database.ExecuteSqlAsync(
                    $"UPDATE DesignerImplementationUpdates SET RequestId = {update} WHERE Id = {row};", Cancellation);
            }
        }

        // Act
        await EpicDatabaseMigrator.ApplyAsync(app.DatabasePath, Cancellation);
        ImplementationUpdateDetail replay = await app.Evidence.RecordUpdateAsync(request, actor, Cancellation);

        // Assert
        await Assert.That(replay.Update.Id).IsEqualTo(request.UpdateId);
        await Assert.That(replay.Update.RecordedAtUtc).IsEqualTo(DateTimeOffset.UnixEpoch);
        CodeLocationDetail retained = await Assert.That(replay.Locations).HasSingleItem();
        await Assert.That(retained.Excerpt).IsEqualTo(excerpt);
        await Assert.That((await app.Evidence.ReadUpdateAsync(s_workspace, request.UpdateId, Cancellation)).Update).IsEqualTo(replay.Update);
        await Assert.That(app.Git.Captures).IsEqualTo(0);
        await Assert.That((await app.Sources.ListSourcesAsync(s_workspace, Cancellation)).Sources.Single().Id).IsEqualTo(request.GitRepositorySourceId);
        WorkItemLinkDetail workItem = (await app.WorkItems.ReadScenarioAsync(s_workspace, domain, scenario, Cancellation)).References.Single();
        await Assert.That(workItem.ReferenceId).IsEqualTo(reference);
        await Assert.That(workItem.Item?.ExternalId).IsEqualTo("42");
    }

    [Test]
    [Arguments("Implemented", ImplementationAssessment.Implemented)]
    [Arguments("Partial", ImplementationAssessment.Partial)]
    [Arguments("NoImplementationFound", ImplementationAssessment.NoImplementationFound)]
    [Arguments("implemented", null)]
    [EpicRequirement("designer-update-replay")]
    public async Task ReadUpdate_DecodesFrozenAssessmentNamesAndReportsMalformedRows(string stored, ImplementationAssessment? expected)
    {
        await using Fixture app = await Sut;
        RecordImplementationUpdate request = await PrepareAssessmentAsync(app);
        await app.Evidence.RecordUpdateAsync(request, "reviewer", Cancellation);
        await using (EpicDbContext seed = EpicDbContextFactory.Create(app.DatabasePath))
        {
            await seed.Database.OpenConnectionAsync(Cancellation);
            await seed.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = ON;", Cancellation);
            await seed.Database.ExecuteSqlAsync($"UPDATE DesignerImplementationUpdates SET Assessment = {stored}", Cancellation);
            await seed.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = OFF;", Cancellation);
        }

        if (expected is { } assessment)
        {
            ImplementationUpdateDetail retained = await app.Evidence.ReadUpdateAsync(s_workspace, request.UpdateId, Cancellation);
            await Assert.That(retained.Update.Assessment).IsEqualTo(assessment);
            return;
        }

        DesignerStorageException error = (await Assert.That(() =>
            app.Evidence.ReadUpdateAsync(s_workspace, request.UpdateId, Cancellation)).ThrowsExactly<DesignerStorageException>())!;
        await Assert.That(error.OutcomeUnknown).IsFalse();
        await Assert.That(error.InnerException).IsTypeOf<InvalidDataException>();
    }

    /// <summary>
    /// Recovers a matching receipt when a concurrent assessment wins before the branch moves.
    /// </summary>
    [Test]
    [Arguments(true)]
    [Arguments(false)]
    [EpicRequirement("designer-update-replay")]
    public async Task CaptureConflict_ReplaysOnlyAnIdenticalRetainedRequest(bool identical)
    {
        // Arrange
        await using Fixture app = await Sut;
        RecordImplementationUpdate request = await PrepareAssessmentAsync(app);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var continueCapture = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int reads = 0;
        app.Git.HeadOverride = async cancellationToken =>
        {
            if (Interlocked.Increment(ref reads) != 1)
            {
                return Head;
            }

            entered.SetResult();
            await continueCapture.Task.WaitAsync(cancellationToken);
            return LastChange;
        };
        Task<ImplementationUpdateDetail> delayed = app.Evidence.RecordUpdateAsync(
            identical ? request : request with { Summary = "Different assessment." }, "reviewer", Cancellation);
        await entered.Task.WaitAsync(Cancellation);

        ImplementationUpdateDetail recorded;

        // Act
        try
        {
            recorded = await app.Evidence.RecordUpdateAsync(request, "reviewer", Cancellation);
        }
        finally
        {
            continueCapture.SetResult();
        }

        // Assert
        if (identical)
        {
            ImplementationUpdateDetail replay = await delayed;
            await Assert.That(replay.Update).IsEqualTo(recorded.Update);
            await Assert.That(replay.Locations).IsEquivalentTo(recorded.Locations, CollectionOrdering.Matching);
        }
        else
        {
            DesignerConflictException error = (await Assert.That(() => delayed).ThrowsExactly<DesignerConflictException>())!;
            await Assert.That(error.Message).Contains("The hosted ref moved.", StringComparison.Ordinal);
        }
        await Assert.That(((await app.Evidence.ReadHistoryAsync(s_workspace, request.StepId, request.RequirementId,
            request.GitRepositorySourceId, Main, null, Cancellation)).Updates.Single()).Id).IsEqualTo(recorded.Update.Id);
    }

    /// <summary>
    /// Retains exact excerpts, per-step history and prior wording while enforcing source access.
    /// </summary>
    [Test]
    [EpicRequirement("designer-step-requirements")]
    [EpicRequirement("designer-hosted-evidence")]
    [EpicRequirement("designer-checkout-binding")]
    [EpicRequirement("designer-scoped-storage")]
    public async Task SharedRequirement_RetainsIndependentAndAuthorizedEvidence()
    {
        // Arrange
        await using Fixture app = await Fixture.CreateAsync(withCheckout: true);
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        var flow = Guid.NewGuid();
        var supported = Guid.NewGuid();
        var unreviewed = Guid.NewGuid();
        ProcessFlowResult saved = await app.Processes.SaveFlowAsync(new(s_workspace, domain, flow, "Review", null, null,
            Steps: [new(supported, "Build", "Build quote", 0), new(unreviewed, "Buy", "Buy energy", 1)]), Cancellation);
        await app.Processes.SaveScenarioAsync(new(s_workspace, domain, "order-acquisition", "Acquire order", Narrative()), Cancellation);
        await app.Processes.SetScenarioFlowAsync(new(s_workspace, domain, "order-acquisition", flow, 0), Cancellation);

        StepRequirementLinkReceipt first = await app.Requirements.LinkRequirementAsync(new(s_workspace, supported, " Req-01 ", "Record the price."), Cancellation);

        // Act
        StepRequirementLinkReceipt second = await app.Requirements.LinkRequirementAsync(new(s_workspace, unreviewed, "req-01"), Cancellation);

        // Assert
        await Assert.That(second.Requirement).IsEqualTo(first.Requirement);
        await Assert.That(second.Requirement.Id).IsEqualTo("REQ-01");
        await Assert.That(() => app.Requirements.LinkRequirementAsync(new(s_workspace, unreviewed, "Req-01", "Different text."), Cancellation)).ThrowsExactly<DesignerConflictException>();
        await Assert.That(await app.Requirements.ListRequirementsAsync(s_workspace, Cancellation)).HasSingleItem();

        var registration = new RegisterDesignerProvider(s_workspace, "github", new("https://github.com"));
        DesignerProvider provider = await app.Sources.RegisterProviderAsync(registration, Cancellation);
        await Assert.That((await app.Sources.RegisterProviderAsync(registration, Cancellation)).Id).IsEqualTo(provider.Id);
        GitSourceDetail source = await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, "energy/pricing"), Cancellation);
        await Assert.That((await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, "energy/pricing"), Cancellation)).Id).IsEqualTo(source.Id);
        GitSourceInspection branch = await app.Sources.InspectSourceAsync(s_workspace, source.Id, Main, Cancellation);
        await Assert.That(branch.LatestRecordedScan).IsNull();
        var location = new CodeLocationInput("src/Pricing.cs", 1, 2, "Writes the resulting quote.");
        await Assert.That(() =>
            app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head, [null!]), Cancellation)).ThrowsExactly<DesignerValidationException>();
        GitInspectionEvidence preview = await app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head,
            [new(location.RelativePath, location.StartLine, location.EndLine)]), Cancellation);
        await Assert.That((preview.Locations.Single()).Excerpt).IsEqualTo("  quote = Build();\r\n  Store(quote);\r\n");
        var update = new RecordImplementationUpdate(s_workspace, supported, "req-01", source.Id, Main, Head,
            first.Requirement.DescriptionVersion, saved.Steps[0].DescriptionVersion, null, Guid.NewGuid(),
            ImplementationAssessment.Implemented, "Stores the quote.", null, [location], preview.PreviewId);

        await Assert.That(() => app.Evidence.RecordUpdateAsync(update with
        { Locations = [location with { RelativePath = "../pricing.cs" }] }, "reviewer", Cancellation)).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => app.Evidence.RecordUpdateAsync(update with { ScannedHeadCommit = LastChange },
            "reviewer", Cancellation)).ThrowsExactly<DesignerConflictException>();
        await Assert.That((await app.Evidence.ReadHistoryAsync(s_workspace, supported, "req-01", source.Id, Main, null, Cancellation)).Updates).IsEmpty();
        app.Git.AdvertisedHead = LastChange;
        ImplementationUpdateDetail recorded = await app.Evidence.RecordUpdateAsync(update, "reviewer", Cancellation);
        await Assert.That(recorded.Update.Baseline).IsEqualTo(preview.Baseline);
        await Assert.That(app.Git.Captures).IsEqualTo(1);
        app.Git.AdvertisedHead = Head;
        await Assert.That(recorded.Update.Baseline.ScannedHeadCommit).IsEqualTo(Head);
        await Assert.That((recorded.Locations.Single()).LastChangedCommit).IsEqualTo(LastChange);
        await Assert.That(recorded.Locations[0]).IsEqualTo(preview.Locations[0] with { Explanation = location.Explanation });
        await Assert.That(recorded.Locations[0].GitRepositorySourceId).IsEqualTo(source.Id);
        await Assert.That((await app.Evidence.RecordUpdateAsync(update, "reviewer", Cancellation)).Update).IsEqualTo(recorded.Update);
        await Assert.That(() => app.Evidence.RecordUpdateAsync(update with { Summary = "Altered review." },
            "reviewer", Cancellation)).ThrowsExactly<DesignerConflictException>();
        DesignerConflictException replayConflict = (await Assert.That(() =>
            app.Evidence.RecordUpdateAsync(update with { GitRepositorySourceId = Guid.NewGuid(), StepId = Guid.NewGuid(), RequirementId = "REQ-MISSING" },
                "reviewer", Cancellation)).ThrowsExactly<DesignerConflictException>())!;
        await Assert.That(replayConflict.Message).IsEqualTo("The implementation update ID already has a different request.");
        await Assert.That(() =>
            app.Evidence.RecordUpdateAsync(update with { Assessment = (ImplementationAssessment)99 }, "reviewer", Cancellation)).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => app.Evidence.RecordUpdateAsync(update with { UpdateId = Guid.NewGuid() },
            "reviewer", Cancellation)).ThrowsExactly<DesignerConflictException>();

        await Assert.That(() =>
            app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, source.Id, Cancellation)).ThrowsExactly<DesignerConflictException>();
        await Assert.That(app.Catalog.FindRepository(app.RepositoryId, Cancellation)!.HostedRepositories).IsEmpty();
        await app.SetOriginAsync("https://github.com/energy/pricing.git");
        app.Git.CheckoutFailure = WorkspaceProviderException.Unavailable("The checkout provider could not answer.");
        DesignerSourceException checkoutFailure = (await Assert.That(() =>
            app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, source.Id, Cancellation)).ThrowsExactly<DesignerSourceException>())!;
        await Assert.That(checkoutFailure.InnerException).IsSameReferenceAs(app.Git.CheckoutFailure);
        await Assert.That(app.Catalog.FindRepository(app.RepositoryId, Cancellation)!.HostedRepositories).IsEmpty();
        app.Git.CheckoutFailure = null;
        await app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, source.Id, Cancellation);
        await app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, source.Id, Cancellation);
        RepositoryRegistration checkout = app.Catalog.FindRepository(app.RepositoryId, Cancellation)!;
        await Assert.That(checkout.HostedRepositories).HasSingleItem();
        await Assert.That(checkout.HostedRepositories).Contains(remote => remote.ConnectionId == provider.Id && remote.Identity is { } hosted &&
            hosted.NativeRepositoryId == source.NativeRepositoryId);
        await Assert.That((await app.Sources.InspectSourceAsync(s_workspace, source.Id, Main, Cancellation))
            .LatestRecordedScan!.ScannedHeadCommit).IsEqualTo(Head);

        string reviewed = first.Requirement.DescriptionVersion.ToUpperInvariant();
        RequirementDetail latestWording = await app.Requirements.EditRequirementAsync(new(s_workspace, "REQ-01", "Record the final price.",
            reviewed), Cancellation);
        await Assert.That(() => app.Requirements.EditRequirementAsync(new(s_workspace, "REQ-01", "Older draft.", reviewed), Cancellation))
            .ThrowsExactly<DesignerConflictException>();
        await Assert.That((await app.Evidence.RecordUpdateAsync(update, "reviewer", Cancellation)).Update).IsEqualTo(recorded.Update);
        await Assert.That(() => app.Evidence.RecordUpdateAsync(update with { Summary = "Another summary." },
            "reviewer", Cancellation)).ThrowsExactly<DesignerConflictException>();
        app.Git.Visible = false;
        ScenarioTrace filtered = await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, "order-acquisition", Cancellation);
        await Assert.That(filtered.Requirements.Length).IsEqualTo(2);
        foreach (StepRequirementDetail link in filtered.Requirements)
        {
            await Assert.That(link.LatestUpdates).IsEmpty();
        }
        await Assert.That(filtered.EvidenceUnavailable).IsFalse();
        app.Git.Visible = true;
        app.Git.Unavailable = true;
        ScenarioTrace unavailable = await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, "order-acquisition", Cancellation);
        await Assert.That(unavailable.EvidenceUnavailable).IsTrue();
        foreach (StepRequirementDetail link in unavailable.Requirements)
        {
            await Assert.That(link.LatestUpdates).IsEmpty();
        }
        app.Git.Unavailable = false;
        app.Queries.Clear();
        ScenarioTrace trace = await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, "order-acquisition", Cancellation);
        await Assert.That(app.Queries.Predicates("DesignerRequirements")).Contains(query => query.Contains(" IN ", StringComparison.Ordinal)
            || query.Contains("\"Id\" =", StringComparison.Ordinal));
        await Assert.That(app.Queries.Predicates("DesignerGitRepositorySources")).Contains(query => query.Contains(" IN ", StringComparison.Ordinal)
            || query.Contains("\"Id\" =", StringComparison.Ordinal));
        await Assert.That(trace.Requirements.Length).IsEqualTo(2);
        await Assert.That(trace.Requirements.Single(link => link.StepId == unreviewed).Requirement.Description).IsEqualTo("Record the final price.");
        await Assert.That(trace.Requirements.Single(link => link.StepId == unreviewed).LatestUpdates).IsEmpty();
        await Assert.That((trace.Requirements.Single(link => link.StepId == supported).LatestUpdates.Single()).EarlierRequirementWording).IsTrue();
        RequirementTrace uses = await app.Traces.ReadRequirementAsync(s_workspace, "req-01", Cancellation);
        await Assert.That(uses.Steps.Select(item => item.Step.Id)).IsEquivalentTo(new[] { supported, unreviewed }, CollectionOrdering.Matching);
        ImplementationUpdateDetail newer = await app.Evidence.RecordUpdateAsync(update with
        {
            UpdateId = Guid.NewGuid(),
            ExpectedLatestUpdateId = recorded.Update.Id,
            ExpectedRequirementVersion = latestWording.DescriptionVersion,
            Assessment = ImplementationAssessment.NoImplementationFound,
            PreviewId = null,
            Locations = [],
            Summary = "No behavior matched the revised wording."
        }, "reviewer", Cancellation);
        await Assert.That(newer.Update.Sequence).IsEqualTo(2);
        await Assert.That((await app.Evidence.ReadHistoryAsync(s_workspace, supported,
            "req-01", source.Id, Main, null, Cancellation)).Updates.Select(item => item.Id)).IsEquivalentTo(new[] { newer.Update.Id, recorded.Update.Id }, CollectionOrdering.Matching);
        await Assert.That(((await app.Traces.ReadRequirementAsync(s_workspace, "req-01",
            Cancellation)).Steps[0].LatestUpdates.Single()).Id).IsEqualTo(newer.Update.Id);
        await app.Requirements.UnlinkRequirementAsync(s_workspace, supported, "req-01", Cancellation);
        app.Queries.Clear();
        ScenarioTrace unlinked = await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, "order-acquisition", Cancellation);
        StepRequirementDetail remaining = await Assert.That(unlinked.Requirements).HasSingleItem();
        await Assert.That(remaining.StepId).IsEqualTo(unreviewed);
        await Assert.That(remaining.LatestUpdates).IsEmpty();
        string assessmentRead = await Assert.That(app.Queries.Predicates("DesignerImplementationUpdates")).HasSingleItem();
        await Assert.That(assessmentRead).Contains("DesignerStepRequirements", StringComparison.Ordinal);
        await Assert.That(assessmentRead).Contains("\"UnlinkedAtUtc\" IS NULL", StringComparison.Ordinal);
        await Assert.That((await app.Traces.ReadRequirementAsync(s_workspace, "req-01", Cancellation)).Steps).HasSingleItem();
        await Assert.That((await app.Evidence.ReadHistoryAsync(s_workspace, supported, "req-01", source.Id, Main, null, Cancellation)).Updates.Length).IsEqualTo(2);
        StepRequirementLinkReceipt relinked = await app.Requirements.LinkRequirementAsync(new(s_workspace, supported, "req-01"), Cancellation);
        await Assert.That(relinked.StepId).IsEqualTo(supported);
        await Assert.That((await app.Traces.ReadRequirementAsync(s_workspace, "req-01", Cancellation)).Steps.Length).IsEqualTo(2);
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, flow, "Review", null, null, ExpectedVersion: 0,
            Steps: [new(supported, "", "", 0, Retire: true)]), Cancellation);
        await Assert.That(() => app.Requirements.LinkRequirementAsync(new(s_workspace, supported, "req-01"), Cancellation)).ThrowsExactly<DesignerConflictException>();
        ImplementationUpdateDetail retained = await app.Evidence.ReadUpdateAsync(s_workspace, update.UpdateId, Cancellation);
        await Assert.That(retained.ReviewedRequirementDescription).IsEqualTo("Record the price.");
        await Assert.That(retained.Locations).IsEquivalentTo(recorded.Locations, CollectionOrdering.Matching);
        await Assert.That((await app.Traces.ReadRequirementAsync(s_workspace, "req-01", Cancellation)).Steps).HasSingleItem();
        app.Git.Owner = "renamed-owner";
        app.Git.RepositoryName = "renamed-pricing";
        GitSourceInspection renamed = await app.Sources.InspectSourceAsync(s_workspace, source.Id, Main, Cancellation);
        await Assert.That(renamed.Source.RepositoryName).IsEqualTo("renamed-pricing");
        GitSourceDetail refreshed = await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, renamed.Source.RepositoryLocator), Cancellation);
        await Assert.That(refreshed.Id).IsEqualTo(source.Id);
        await Assert.That(refreshed.ProviderOrganization).IsEqualTo("https://github.com/renamed-owner");
        await app.SetOriginAsync("https://github.com/renamed-owner/renamed-pricing.git");
        await app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, source.Id, Cancellation);
        await app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, source.Id, Cancellation);
        HostedRepository transferred = await Assert.That(app.Catalog.FindRepository(app.RepositoryId, Cancellation)!.HostedRepositories).HasSingleItem();
        await Assert.That(transferred.Identity!.Organization).IsEqualTo("https://github.com/renamed-owner");
        await Assert.That(transferred.RepositoryLocator).IsEqualTo("renamed-owner/renamed-pricing");
        await Assert.That(transferred.Identity.NativeRepositoryId).IsEqualTo(source.NativeRepositoryId);

        app.Git.RepositoryId = "99";
        GitSourceDetail different = await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, refreshed.RepositoryLocator), Cancellation);
        await Assert.That(() => app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, different.Id, Cancellation)).ThrowsExactly<DesignerConflictException>();
        await Assert.That(app.Catalog.FindRepository(app.RepositoryId, Cancellation)!.HostedRepositories.Single()).IsEqualTo(transferred);
        app.Git.RepositoryId = source.NativeRepositoryId;
        await Assert.That((await app.Evidence.RecordUpdateAsync(update, "reviewer", Cancellation)).Update).IsEqualTo(recorded.Update);
        await Assert.That((await app.Evidence.ReadUpdateAsync(s_workspace, update.UpdateId, Cancellation)).Update.Source.RepositoryName).IsEqualTo("renamed-pricing");
        app.Git.Visible = false;
        DesignerNotFoundException hidden = (await Assert.That(() =>
            app.Evidence.ReadUpdateAsync(s_workspace, update.UpdateId, Cancellation)).ThrowsExactly<DesignerNotFoundException>())!;
        DesignerNotFoundException missing = (await Assert.That(() =>
            app.Evidence.ReadUpdateAsync(s_workspace, Guid.NewGuid(), Cancellation)).ThrowsExactly<DesignerNotFoundException>())!;
        await Assert.That(hidden.Message).IsEqualTo("The implementation update is unavailable.");
        await Assert.That(hidden.Message).IsEqualTo(missing.Message);
        await Assert.That(() => app.Evidence.RecordUpdateAsync(update, "reviewer", Cancellation)).ThrowsExactly<DesignerNotFoundException>();
        app.Git.Unavailable = true;
        await Assert.That(() => app.Evidence.ReadUpdateAsync(s_workspace, update.UpdateId, Cancellation)).ThrowsExactly<DesignerSourceException>();
        app.Git.Unavailable = false;
        await Assert.That(((await app.Requirements.ListRequirementsAsync(s_workspace, Cancellation)).Single()).Description).IsEqualTo("Record the final price.");
        await Assert.That((await app.Sources.ListSourcesAsync(s_workspace, Cancellation)).Sources).IsEmpty();
    }

    /// <summary>
    /// Preserves the previous module's domain and concept ownership rules through the new application boundary.
    /// </summary>
    [Test]
    [EpicRequirement("designer-domain-definitions")]
    public async Task DomainAggregate_PersistsOwnedDefinitions()
    {
        // Arrange
        await using Fixture app = await Fixture.CreateAsync(restrictWorkspace: false);
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        ConceptDetail root = await app.Definitions.SaveConceptAsync(s_workspace, domain, null, new("Order", "Order placed by a client.", "AggregateRoot", null, "Draft"), Cancellation);
        ConceptDetail member = await app.Definitions.CreateMemberAsync(s_workspace, domain, root.Id, " quote ", new("Quote", "The order's price.", "ValueObject", null, "Draft"), Cancellation);
        FieldDetail field = await app.Definitions.SaveFieldAsync(s_workspace, domain, member.Id, null, new("Amount", "decimal", true, null), Cancellation);

        // Act
        Func<Task> act = () => app.Definitions.SaveConceptAsync(s_workspace, domain, null,
            new("Widget\0A", "Invalid concept name.", "ValueObject", null, "Draft"), Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => app.Definitions.SaveFieldAsync(s_workspace, domain, member.Id, null,
            new("Widget\0B", "decimal", true, null), Cancellation)).ThrowsExactly<DesignerValidationException>();
        DomainModel model = await app.Definitions.ReadDomainAsync(s_workspace, domain, Cancellation);
        await Assert.That(model.Domain.WorkspaceId).IsEqualTo(s_workspace);
        await Assert.That(((await app.Definitions.ListDomainsAsync(s_workspace, Cancellation)).Single()).Id).IsEqualTo(domain);

        Guid otherWorkspace = await app.RegisterWorkspace();
        await Assert.That(await app.Definitions.ListDomainsAsync(otherWorkspace, Cancellation)).IsEmpty();
        await Assert.That(() => app.Definitions.SaveDomainAsync(Guid.Empty, null, DomainInput(), Cancellation)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => app.Definitions.ReadDomainAsync(otherWorkspace, domain, Cancellation)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => app.Definitions.SaveDomainAsync(otherWorkspace, domain, DomainInput(), Cancellation)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => app.Processes.SaveFlowAsync(new(otherWorkspace, domain, Guid.NewGuid(),
            "Foreign context", null, null), Cancellation)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() => app.Processes.SaveScenarioAsync(new(otherWorkspace, domain, "foreign", "Foreign context",
            Narrative()), Cancellation)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That((model.Relationships.Single()).SourceId).IsEqualTo(root.Id);
        await Assert.That(model.Relationships[0].TargetId).IsEqualTo(member.Id);
        await Assert.That(model.Fields.Single()).IsEqualTo(field);
        RelationshipDetail quote = model.Relationships[0];
        await Assert.That(quote.Role).IsEqualTo("quote");
        await Assert.That(() => app.Definitions.SaveRelationshipAsync(s_workspace, domain, root.Id, "quote", root.Id,
            "References", null, Cancellation)).ThrowsExactly<DesignerConflictException>();
        await Assert.That(() => app.Definitions.RemoveRelationshipAsync(s_workspace, domain, root.Id, " quote ",
            quote.Version + 1, Cancellation)).ThrowsExactly<DesignerConflictException>();
        await Assert.That(() => app.Definitions.RemoveFieldAsync(s_workspace, domain, member.Id, field.Id,
            field.Version + 1, Cancellation)).ThrowsExactly<DesignerConflictException>();
        await Assert.That((await app.Definitions.ReadDomainAsync(s_workspace, domain, Cancellation)).Relationships).IsEquivalentTo(model.Relationships, CollectionOrdering.Matching);
        RelationshipDetail replaced = await app.Definitions.SaveRelationshipAsync(s_workspace, domain, root.Id, " quote ", member.Id, "References",
            quote.Version, Cancellation);
        await Assert.That(replaced.Version).IsEqualTo(quote.Version + 1);
        ConceptDetail reclassified = await app.Definitions.SaveConceptAsync(s_workspace, domain, member.Id,
            new("Quote", "The order's price.", null, null, "Draft", member.Version), Cancellation);
        await Assert.That(reclassified.Kind).IsNull();
        await Assert.That((await app.Definitions.ReadDomainAsync(s_workspace, domain, Cancellation)).Relationships.Single()).IsEqualTo(replaced);
        await app.Definitions.RemoveFieldAsync(s_workspace, domain, member.Id, field.Id, field.Version, Cancellation);
        await app.Definitions.RemoveRelationshipAsync(s_workspace, domain, root.Id, " quote ", replaced.Version, Cancellation);
        DomainModel updated = await app.Definitions.ReadDomainAsync(s_workspace, domain, Cancellation);
        await Assert.That(updated.Fields).IsEmpty();
        await Assert.That(updated.Relationships).IsEmpty();
        await Assert.That(updated.Concepts.Length).IsEqualTo(2);
        await Assert.That(() => app.Definitions.SaveRelationshipAsync(s_workspace, domain, root.Id, "quote",
            member.Id, "References", replaced.Version, Cancellation)).ThrowsExactly<DesignerConflictException>();
        RelationshipDetail recreated = await app.Definitions.SaveRelationshipAsync(s_workspace, domain, root.Id, "quote",
            member.Id, "References", null, Cancellation);
        await Assert.That(recreated.Version > replaced.Version).IsTrue();
        await Assert.That(() => app.Definitions.SaveRelationshipAsync(s_workspace, domain, root.Id, "quote",
            member.Id, "References", replaced.Version, Cancellation)).ThrowsExactly<DesignerConflictException>();
        await Assert.That((await app.Definitions.ReadDomainAsync(s_workspace, domain, Cancellation)).Relationships.Single()).IsEqualTo(recreated);
    }

    /// <summary>
    /// Protects version-zero records when a workflow request omits its version.
    /// </summary>
    [Test]
    [EpicRequirement("designer-scenario-flows")]
    [EpicRequirement("designer-scenario-order")]
    public async Task WorkflowEdits_RequireAnExplicitVersionAndAcceptZero()
    {
        // Arrange

        // Act
        var flow = Guid.NewGuid();

        // Assert
        await VerifyVersion(new ReorderScenarios(s_workspace, "orders", "Quotes", [new("sell", 0)]),
            request => request["order"]![0]!.AsObject(), async request => await Assert.That((request.Order.Single()).ExpectedVersion).IsEqualTo(0L));
        await VerifyVersion(new SetScenarioFlow(s_workspace, "orders", "sell", null, 0),
            request => request, async request =>
            {
                await Assert.That(request.ExpectedVersion).IsEqualTo(0L);
                await Assert.That(request.ProcessFlowId).IsNull();
            }, "processFlowId");
        await VerifyVersion(new SaveProcessFlow(s_workspace, "orders", flow, "Quote", null, null,
            ChildPositions: [new(Guid.NewGuid(), 0, 0)]), request => request["childPositions"]![0]!.AsObject(),
            async request =>
            {
                await Assert.That((request.ChildPositions!.Single()).ExpectedVersion).IsEqualTo(0L);
                await Assert.That((request.ChildPositions!.Single()).Position).IsEqualTo(0);
            }, "position");

        static async Task VerifyVersion<T>(T request, Func<JsonObject, JsonObject> versionedPart, Func<T, Task> verify, params string[] otherRequired)
            where T : class
        {
            JsonObject json = JsonSerializer.SerializeToNode(request, ModuleContract.Json)!.AsObject();
            await verify(json.Deserialize<T>(ModuleContract.Json)!);

            foreach (string field in otherRequired.Prepend("expectedVersion"))
            {
                JsonObject incomplete = json.DeepClone().AsObject();
                await Assert.That(versionedPart(incomplete).Remove(field)).IsTrue();
                JsonException error = (await Assert.That(() => incomplete.Deserialize<T>(ModuleContract.Json)).ThrowsExactly<JsonException>())!;
                await Assert.That(error.Message).Contains(field, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    /// Keeps child editors current when an unchanged position is part of a parent edit.
    /// </summary>
    [Test]
    [EpicRequirement("designer-scenario-flows")]
    public async Task ChildPositions_CheckAllVersionsAndAdvanceOnlyMovedChildren()
    {
        // Arrange
        await using Fixture app = await Sut;
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        var root = Guid.NewGuid();
        var moved = Guid.NewGuid();
        var retained = Guid.NewGuid();
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, root, "Root", null, null), Cancellation);
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, moved, "Moved", root, 0, ExpectedParentVersion: 0), Cancellation);
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, retained, "Retained", root, 1, ExpectedParentVersion: 1), Cancellation);
        var edit = new SaveProcessFlow(s_workspace, domain, root, "Root", null, null, ExpectedVersion: 2,
            ChildPositions: [new(moved, 2, 0), new(retained, 1, 1)]);

        // Act
        Func<Task> act = () => app.Processes.SaveFlowAsync(edit with { Steps = [null!] }, Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => app.Processes.SaveFlowAsync(edit with { ChildPositions = [null!] }, Cancellation)).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => app.Processes.SaveFlowAsync(edit, Cancellation)).ThrowsExactly<DesignerConflictException>();
        await Assert.That((await Read(root)).StructureVersion).IsEqualTo(2L);
        ProcessFlowDetail before = await Read(moved);
        await Assert.That(before.Position).IsEqualTo(0);
        await Assert.That(before.StructureVersion).IsEqualTo(0L);

        ProcessFlowResult result = await app.Processes.SaveFlowAsync(edit with
        {
            ChildPositions = [new(moved, 2, 0), new(retained, 1, 0)]
        }, Cancellation);
        await Assert.That(result.Flow.StructureVersion).IsEqualTo(3L);
        await Assert.That(result.DirectChildPositions).IsEquivalentTo([1, 2], CollectionOrdering.Matching);
        ProcessFlowDetail after = await Read(moved);
        await Assert.That(after.Position).IsEqualTo(2);
        await Assert.That(after.StructureVersion).IsEqualTo(1L);
        await Assert.That((await Read(retained)).StructureVersion).IsEqualTo(0L);

        async Task<ProcessFlowDetail> Read(Guid id) => (await app.Processes.ReadFlowAsync(s_workspace, domain, id, Cancellation)).Flow;
    }

    /// <summary>
    /// Rejects an edit of an earlier version as a conflict and reads the aggregate once for an edit.
    /// </summary>
    [Test]
    [EpicRequirement("designer-domain-definitions")]
    public async Task DefinitionEdit_RejectsAStaleVersionAndReadsTheAggregateOnce()
    {
        // Arrange
        await using Fixture app = await Sut;
        DomainDetail domain = await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation);
        ConceptDetail order = await app.Definitions.SaveConceptAsync(s_workspace, domain.Id, null,
            new("Order", "Order placed by a client.", "AggregateRoot", null, "Draft"), Cancellation);
        FieldDetail total = await app.Definitions.SaveFieldAsync(s_workspace, domain.Id, order.Id, null, new("Total", "decimal", true, null), Cancellation);
        FieldDetail note = await app.Definitions.SaveFieldAsync(s_workspace, domain.Id, order.Id, null, new("Note", "string", false, null), Cancellation);

        // Act
        var actual = JsonSerializer.Deserialize<FieldInput>("""{"name":"Note","dataType":"string","required":false}""", ModuleContract.Json)!.Required;

        // Assert
        await Assert.That(actual).IsFalse();
        JsonException missing = (await Assert.That(() => JsonSerializer.Deserialize<FieldInput>(
            """{"name":"Note","dataType":"string"}""", ModuleContract.Json)).ThrowsExactly<JsonException>())!;
        await Assert.That(missing.Message).Contains("required", StringComparison.Ordinal);

        app.Queries.Clear();
        FieldDetail edited = await app.Definitions.SaveFieldAsync(s_workspace, domain.Id, order.Id, total.Id,
            new("Total", "money", true, null, total.Version), Cancellation);
        await Assert.That(edited.Version).IsEqualTo(total.Version + 1);
        await Assert.That(app.Queries.Predicates("DesignerFields")).HasSingleItem();
        await Assert.That(app.Queries.Predicates("DesignerConceptRelationships")).HasSingleItem();

        await Assert.That(() => app.Definitions.SaveFieldAsync(s_workspace, domain.Id, order.Id, total.Id,
            new("Total", "decimal", true, null, total.Version), Cancellation)).ThrowsExactly<DesignerConflictException>();
        await Assert.That(() => app.Definitions.SaveConceptAsync(s_workspace, domain.Id, order.Id,
            new("Order", "A stale edit.", "AggregateRoot", null, "Draft", order.Version + 1), Cancellation)).ThrowsExactly<DesignerConflictException>();
        await Assert.That(() => app.Definitions.SaveDomainAsync(s_workspace, domain.Id,
            DomainInput() with { ExpectedVersion = domain.Version + 1 }, Cancellation)).ThrowsExactly<DesignerConflictException>();
        await Assert.That(() => app.Definitions.SaveFieldAsync(s_workspace, domain.Id, order.Id, "FIELD-unknown",
            new("Other", "string", false, null, 0), Cancellation)).ThrowsExactly<DesignerNotFoundException>();

        await app.Definitions.RemoveFieldAsync(s_workspace, domain.Id, order.Id, note.Id, note.Version, Cancellation);
        DomainModel model = await app.Definitions.ReadDomainAsync(s_workspace, domain.Id, Cancellation);
        await Assert.That((model.Fields.Single()).DataType).IsEqualTo("money");
    }

    /// <summary>
    /// Reports an unreadable retained narrative through the Designer storage contract.
    /// </summary>
    [Test]
    [EpicRequirement("designer-stored-scenario-format")]
    public async Task StoredScenarioNarrative_UnreadableDocument_IsAStorageFailure()
    {
        await using Fixture app = await Sut;
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        await app.Processes.SaveScenarioAsync(new(s_workspace, domain, "sell", "Sell", Narrative()), Cancellation);
        StoredNarrative(app, "sell", "null");

        await Assert.That((await app.Processes.ListScenarioChoicesAsync(s_workspace, domain, Cancellation)).Single())
            .IsEqualTo(new ScenarioReference("sell", "Sell"));
        await Assert.That(() => app.Processes.ListScenariosAsync(s_workspace, domain, Cancellation)).ThrowsExactly<DesignerStorageException>();
        await Assert.That(() => app.Traces.ReadScenarioTraceAsync(s_workspace, domain, "sell", Cancellation)).ThrowsExactly<DesignerStorageException>();
    }

    /// <summary>
    /// Pins the stored scenario narrative so a renamed member cannot orphan retained rows.
    /// </summary>
    [Test]
    [EpicRequirement("designer-stored-scenario-format")]
    public async Task ScenarioNarrative_IsStoredUnderFrozenNamesAndReadsRetainedRows()
    {
        // Arrange
        await using Fixture app = await Sut;
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        var narrative = new ScenarioNarrative("Sell energy", new(["Has a client"], ["Prices are known"]),
            new("Sales", "A request arrives", ["Usage"], ["Offer a price"]), ["The client signs"],
            [new("Invalid connection", "The offer stops", "Who repairs it")], [new("Which tariff applies", "The offer")],
            "Chapter 2", new("Orders", "Intake", 1, 0, true), "graph TD");
        await app.Processes.SaveScenarioAsync(new(s_workspace, domain, "sell", "Sell", narrative), Cancellation);

        const string Stored = """{"BusinessPurpose":"Sell energy","Preconditions":["Has a client"],"Assumptions":["Prices are known"],"Participant":"Sales","Trigger":"A request arrives","InformationUsed":["Usage"],"Actions":["Offer a price"],"SuccessfulOutcome":["The client signs"],"AlternativeOutcomes":[{"Title":"Invalid connection","Outcome":"The offer stops","Unresolved":"Who repairs it"}],"OpenQuestions":[{"Question":"Which tariff applies","Blocks":"The offer"}],"SourceSections":"Chapter 2","ProcessDiagram":"graph TD"}""";

        // Act
        var actual = StoredNarrative(app, "sell");

        // Assert
        await Assert.That(actual).IsEqualTo(Stored);

        const string Retained = """{ "BusinessPurpose": "Sell energy", "Participant": "Sales", "Trigger": "A request arrives", "Placement": { "Section": "Elsewhere", "Position": 9 }, "Later": true }""";
        StoredNarrative(app, "sell", Retained);
        ScenarioDetail retained = await Assert.That(await app.Processes.ListScenariosAsync(s_workspace, domain, Cancellation)).HasSingleItem();
        await Assert.That(retained.Narrative.Interaction.Participant).IsEqualTo("Sales");
        await Assert.That(retained.Narrative.StartingFacts.Preconditions).IsEmpty();
        await Assert.That(retained.Narrative.SuccessfulOutcome).IsEmpty();
        await Assert.That(retained.Narrative.AlternativeOutcomes).IsEmpty();
        await Assert.That(retained.Narrative.SourceSections).IsEqualTo("");
        await Assert.That(retained.Narrative.Placement).IsEqualTo(narrative.Placement);
        await Assert.That(retained.Narrative.ProcessDiagram).IsNull();

        var root = Guid.NewGuid();
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, root, "Root", null, null), Cancellation);
        ScenarioDetail assigned = await app.Processes.SetScenarioFlowAsync(new(s_workspace, domain, retained.Id, root, retained.Version), Cancellation);
        await Assert.That(assigned.ProcessFlowId).IsEqualTo(root);
        await Assert.That(assigned.Version).IsEqualTo(retained.Version + 1);
        await Assert.That(((await app.Processes.ListScenariosAsync(s_workspace, domain, Cancellation)).Single()).ProcessFlowId).IsEqualTo(root);
        await Assert.That(StoredNarrative(app, retained.Id)).IsEqualTo(Retained);

        ScenarioDetail cleared = await app.Processes.SetScenarioFlowAsync(new(s_workspace, domain, assigned.Id, null, assigned.Version), Cancellation);
        await Assert.That(cleared.Version).IsEqualTo(assigned.Version + 1);
        await Assert.That(((await app.Processes.ListScenariosAsync(s_workspace, domain, Cancellation)).Single()).ProcessFlowId).IsNull();
        await Assert.That(StoredNarrative(app, retained.Id)).IsEqualTo(Retained);
    }

    /// <summary>
    /// Moves the placement that earlier builds kept in the narrative document to the placement columns.
    /// </summary>
    [Test]
    [EpicRequirement("designer-stored-scenario-format")]
    public async Task RetainedPlacement_MovesFromTheNarrativeDocumentToItsColumns()
    {
        // Arrange
        await using Fixture app = await Sut;
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        var placement = new ScenarioPlacement("Orders", "Intake", 1, 0, true);
        foreach (string id in new[] { "sell", "copy", "loose", "plain" })
        {
            await app.Processes.SaveScenarioAsync(new(s_workspace, domain, id, id, Narrative()), Cancellation);
        }

        // The rows as an earlier build left them: no placement columns, the placement inside the document.
        const string start = """{"BusinessPurpose":"Sell","Participant":"Sales","Trigger":"A request","Placement":""";
        StoredNarrative(app, "sell", start + """{"Section":"Orders","Group":"Intake","SectionOrder":1,"Position":0,"IsGroupOverview":true},"ProcessDiagram":"graph TD"}""");
        StoredNarrative(app, "copy", start + """{"Section":"Orders","Group":"Intake","SectionOrder":1,"Position":1,"IsGroupOverview":true}}""");
        StoredNarrative(app, "loose", start + """{"Group":"","Position":-4,"IsGroupOverview":true}}""");
        StoredNarrative(app, "plain", """{"BusinessPurpose":"Sell","Participant":"Sales","Trigger":"A request","Placement":null}""");

        using (var connection = new SqliteConnection(EpicDatabase.ConnectionString(app.DatabasePath)))
        {
            connection.Open();
            foreach (string statement in new[]
            {
                _20261129154506_AddScenarioPlacementAndRelationshipVersion.MovePlacementToColumns,
                _20261129154506_AddScenarioPlacementAndRelationshipVersion.RemovePlacementFromNarrative
            })
            {
                using SqliteCommand command = connection.CreateCommand();
                command.CommandText = statement;
                command.ExecuteNonQuery();
            }
        }

        // Act
        var actual = StoredNarrative(app, "sell");

        // Assert
        await Assert.That(actual).IsEqualTo("""{"BusinessPurpose":"Sell","Participant":"Sales","Trigger":"A request","ProcessDiagram":"graph TD"}""");
        ScenarioDetail[] moved = await app.Processes.ListScenariosAsync(s_workspace, domain, Cancellation);
        await Assert.That(moved.Select(item => item.Id)).IsEquivalentTo(["sell", "copy", "loose", "plain"], CollectionOrdering.Matching);
        await Assert.That(moved[0].Narrative.Placement).IsEqualTo(placement with { IsGroupOverview = false });
        await Assert.That(moved[1].Narrative.Placement).IsEqualTo(placement with { Position = 1 });
        await Assert.That(moved[2].Narrative.Placement).IsEqualTo(new ScenarioPlacement("", null, int.MaxValue, 0));
        await Assert.That(moved[3].Narrative.Placement).IsNull();
        foreach (ScenarioDetail item in moved)
        {
            await Assert.That(StoredNarrative(app, item.Id)).DoesNotContain("Placement", StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Keeps the order of a section intact when a scenario is saved into it.
    /// </summary>
    [Test]
    [EpicRequirement("designer-scenario-order")]
    public async Task SavedScenario_JoinsItsSectionWithoutChangingTheOrderOfTheOthers()
    {
        // Arrange
        await using Fixture app = await Sut;
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        ScenarioDetail first = await Add("first", 0);
        await Add("second", 1, "Intake");
        await Add("third", 2, "Intake");
        await Add("fourth", 3);

        // Act
        Func<Task> act = () => Add("reordering", 4, sectionOrder: 0);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => Add("taken", 1)).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => Add("splitting", 4, "Intake")).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => app.Processes.SaveScenarioAsync(new(s_workspace, domain, first.Id, first.Title,
            first.Narrative with { Placement = first.Narrative.Placement! with { Position = 2 } }, first.Version), Cancellation)).ThrowsExactly<DesignerValidationException>();
        await Assert.That((await Listed()).Select(item => item.Id)).IsEquivalentTo(["first", "second", "third", "fourth"], CollectionOrdering.Matching);
        foreach (ScenarioDetail item in await Listed())
        {
            await Assert.That(item.Version).IsEqualTo(0L);
        }

        ScenarioDetail renamed = await app.Processes.SaveScenarioAsync(new(s_workspace, domain, first.Id, "Renamed", first.Narrative, first.Version), Cancellation);
        await Assert.That(renamed.Narrative.Placement).IsEqualTo(first.Narrative.Placement);
        await Add("fifth", 4);
        ScenarioDetail moved = await app.Processes.SaveScenarioAsync(new(s_workspace, domain, first.Id, "Renamed",
            first.Narrative with { Placement = first.Narrative.Placement! with { Position = 5 } }, renamed.Version), Cancellation);
        await Assert.That(moved.Narrative.Placement!.Position).IsEqualTo(5);
        await Assert.That((await Listed()).Select(item => item.Id)).IsEquivalentTo(["second", "third", "fourth", "fifth", "first"], CollectionOrdering.Matching);
        await Add("elsewhere", 0, section: "Returns", sectionOrder: 1);
        await Assert.That((await Listed())[0].Id).IsEqualTo("elsewhere");

        Task<ScenarioDetail> Add(string id, int position, string? group = null, string section = "Quotes", int sectionOrder = 3) =>
            app.Processes.SaveScenarioAsync(new(s_workspace, domain, id, id,
                Narrative() with { Placement = new(section, group, sectionOrder, position) }), Cancellation);

        Task<ScenarioDetail[]> Listed() => app.Processes.ListScenariosAsync(s_workspace, domain, Cancellation);
    }

    /// <summary>
    /// Pins the fingerprint layout that decides whether a repeated update ID is the same request.
    /// </summary>
    [Test]
    [EpicRequirement("designer-update-replay")]
    public async Task UpdateFingerprint_KeepsItsFrozenLayoutAndLeavesOutThePreview()
    {
        // Arrange
        var request = new RecordImplementationUpdate(new("10000000-0000-0000-0000-000000000010"), new("20000000-0000-0000-0000-000000000020"),
            "REQ-01", new("30000000-0000-0000-0000-000000000030"), Main, Head, "requirement-version", "step-version", null,
            new("40000000-0000-0000-0000-000000000040"), ImplementationAssessment.Partial, "Stores the quote.", "No audit trail.",
            [new("src/Pricing.cs", 1, 2, "Writes the quote."), new("app.zip", 3, 4, "Reads it.", "src/App.yaml")], Guid.NewGuid());

        const string Layout = """{"Version":1,"WorkspaceId":"10000000-0000-0000-0000-000000000010","StepId":"20000000-0000-0000-0000-000000000020","RequirementId":"REQ-01","GitRepositorySourceId":"30000000-0000-0000-0000-000000000030","RefName":"refs/heads/main","ScannedHeadCommit":"2222222222222222222222222222222222222222","ExpectedRequirementVersion":"requirement-version","ExpectedStepVersion":"step-version","ExpectedLatestUpdateId":null,"UpdateId":"40000000-0000-0000-0000-000000000040","Assessment":"Partial","Summary":"Stores the quote.","Gaps":"No audit trail.","Locations":[{"RelativePath":"src/Pricing.cs","ArchiveEntryPath":null,"StartLine":1,"EndLine":2,"Explanation":"Writes the quote."},{"RelativePath":"app.zip","ArchiveEntryPath":"src/App.yaml","StartLine":3,"EndLine":4,"Explanation":"Reads it."}],"Actor":"reviewer"}""";

        // Act
        string fingerprint = ImplementationUpdateFingerprint.Of(request, "reviewer");

        // Assert
        await Assert.That(fingerprint).IsEqualTo(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Layout))));
        await Assert.That(ImplementationUpdateFingerprint.Of(request with { PreviewId = null }, "reviewer")).IsEqualTo(fingerprint);
        await Assert.That(ImplementationUpdateFingerprint.Of(request with { Summary = "Another summary." }, "reviewer")).IsNotEqualTo(fingerprint);
        await Assert.That(ImplementationUpdateFingerprint.Of(request, "another reviewer")).IsNotEqualTo(fingerprint);
    }

    /// <summary>
    /// Requires an explicit assessment name on the wire, including for the default enum value.
    /// </summary>
    [Test]
    [EpicRequirement("designer-update-replay")]
    public async Task Assessment_TravelsAsItsName()
    {
        // Arrange

        // Act
        var actual = JsonSerializer.Serialize(new { assessment = ImplementationAssessment.NoImplementationFound }, Epic.Mcp.ModuleContract.Json);

        // Assert
        await Assert.That(actual).IsEqualTo("""{"assessment":"NoImplementationFound"}""");
        await Assert.That(JsonSerializer.Deserialize<ImplementationAssessment>("\"Partial\"", Epic.Mcp.ModuleContract.Json)).IsEqualTo(ImplementationAssessment.Partial);

        var request = new RecordImplementationUpdate(s_workspace, Guid.NewGuid(), "REQ-01", Guid.NewGuid(), Main, Head, "requirement", "step",
            null, Guid.NewGuid(), ImplementationAssessment.Implemented, "Stores a quote.", null, [new("src/Pricing.cs", 1, 2, "Saves it.")]);
        JsonObject json = JsonSerializer.SerializeToNode(request, Epic.Mcp.ModuleContract.Json)!.AsObject();
        await Assert.That(json.Deserialize<RecordImplementationUpdate>(Epic.Mcp.ModuleContract.Json)!.Assessment).IsEqualTo(ImplementationAssessment.Implemented);
        await Assert.That(json.Remove("assessment")).IsTrue();
        await Assert.That(() => json.Deserialize<RecordImplementationUpdate>(Epic.Mcp.ModuleContract.Json)).ThrowsExactly<JsonException>();
    }

    /// <summary>
    /// Reports each provider read of a code inspection to a caller that asked for progress and nothing to a caller
    /// that did not, and returns the excerpts after the third-party notice in the shape the tool declares.
    /// </summary>
    [Test]
    [EpicRequirement("designer-bounded-provider-reads")]
    [EpicRequirement("designer-hosted-evidence")]
    public async Task CodeInspectTool_ReportsProgressOnRequestAndFramesExcerptsAsThirdPartyText()
    {
        // Arrange
        await using Fixture app = await Sut;
        RecordImplementationUpdate assessment = await PrepareAssessmentAsync(app);
        await using InMemoryMcpSession session = await StartToolsAsync(app);
        // The client may hand notifications to the handler out of order, so the test compares them as a set.
        var notifications = new ConcurrentQueue<string>();
        await using IAsyncDisposable handler = session.Client.RegisterNotificationHandler(NotificationMethods.ProgressNotification, (notification, _) =>
        {
            notifications.Enqueue(notification.Params?["message"]?.GetValue<string>() ?? "");
            return ValueTask.CompletedTask;
        });
        var arguments = new Dictionary<string, object?>
        {
            ["request"] = new InspectGitCode(assessment.WorkspaceId, assessment.GitRepositorySourceId, Main, Head, [new("src/Pricing.cs", 1, 2)])
        };
        Tool tool = (await session.Client.ListToolsAsync(cancellationToken: Cancellation)).Single(item => item.Name == "designer_git_code_inspect").ProtocolTool;

        // Act
        CallToolResult silent = await session.Client.CallToolAsync("designer_git_code_inspect", arguments, cancellationToken: Cancellation);
        int afterSilent = notifications.Count;
        CallToolResult reported = await session.Client.CallToolAsync("designer_git_code_inspect", arguments, new IgnoredProgress(),
            cancellationToken: Cancellation);
        await WaitForAsync(() => notifications.Count >= 4);

        // Assert
        await Assert.That(silent.IsError).IsNotEqualTo(true);
        await Assert.That(afterSilent).IsEqualTo(0);
        await Assert.That(notifications.ToArray()).IsEquivalentTo(new[]
        {
            "Checking access to the hosted repository.", "Reading the branch head.", "Reading the selected files.", "Read the selected ranges."
        }, CollectionOrdering.Any);
        await Assert.That(reported.IsError).IsNotEqualTo(true);
        await Assert.That(ToolSurface.ResultProblems(tool, reported)).IsEmpty();
        JsonProperty notice = reported.StructuredContent!.Value.EnumerateObject().First();
        await Assert.That(notice.Name).IsEqualTo("dataNotice");
        await Assert.That(notice.Value.GetString()).IsEqualTo(ThirdPartyText.Notice(CodeInspectionResult.Origin));
        await Assert.That(tool.Description).EndsWith(ThirdPartyText.ToolDescription, StringComparison.Ordinal);
    }

    /// <summary>
    /// Returns what each provider-backed evidence tool declares: the recorded assessment and its direct read behind
    /// the third-party notice, the history page, the requirement trace, the source list and the branch head.
    /// </summary>
    [Test]
    [EpicRequirement("designer-hosted-evidence")]
    [EpicRequirement("designer-step-requirements")]
    public async Task EvidenceTools_ReturnTheShapesTheyDeclare()
    {
        // Arrange
        await using Fixture app = await Sut;
        RecordImplementationUpdate assessment = await PrepareAssessmentAsync(app);
        await using InMemoryMcpSession session = await StartToolsAsync(app);
        var tools = (await session.Client.ListToolsAsync(cancellationToken: Cancellation))
            .ToDictionary(item => item.Name, item => item.ProtocolTool, StringComparer.Ordinal);

        // Act
        (string Name, CallToolResult Result)[] results =
        [
            ("designer_implementation_update_record", await Call("designer_implementation_update_record", new() { ["request"] = assessment })),
            ("designer_implementation_update_read", await Call("designer_implementation_update_read",
                new() { ["workspaceId"] = assessment.WorkspaceId, ["updateId"] = assessment.UpdateId })),
            ("designer_implementation_history", await Call("designer_implementation_history", new()
            {
                ["workspaceId"] = assessment.WorkspaceId, ["stepId"] = assessment.StepId, ["requirementId"] = assessment.RequirementId,
                ["sourceId"] = assessment.GitRepositorySourceId, ["refName"] = Main
            })),
            ("designer_requirement_read", await Call("designer_requirement_read",
                new() { ["workspaceId"] = assessment.WorkspaceId, ["requirementId"] = assessment.RequirementId })),
            ("designer_git_source_list", await Call("designer_git_source_list", new() { ["workspaceId"] = assessment.WorkspaceId })),
            ("designer_git_source_inspect", await Call("designer_git_source_inspect", new()
            {
                ["workspaceId"] = assessment.WorkspaceId, ["sourceId"] = assessment.GitRepositorySourceId, ["refName"] = Main
            }))
        ];

        // Assert
        foreach ((string name, CallToolResult result) in results)
        {
            await Assert.That(ToolSurface.ResultProblems(tools[name], result)).IsEmpty().Because(name);
        }

        await Assert.That(results[0].Result.StructuredContent!.Value.EnumerateObject().First().Name).IsEqualTo("dataNotice");
        await Assert.That(results[1].Result.StructuredContent!.Value.EnumerateObject().First().Name).IsEqualTo("dataNotice");
        await Assert.That(results[3].Result.StructuredContent!.Value.EnumerateObject().First().Name).IsEqualTo("dataNotice");

        async Task<CallToolResult> Call(string name, Dictionary<string, object?> arguments) =>
            await session.Client.CallToolAsync(name, arguments, cancellationToken: Cancellation);
    }

    /// <summary>
    /// Identifies a missing concept when the MCP caller supplies an explicit null source.
    /// </summary>
    [Test]
    [EpicRequirement("designer-domain-definitions")]
    public async Task MemberCreate_RejectsAnExplicitlyNullSource()
    {
        // Arrange
        await using Fixture app = await Sut;
        DomainDetail domain = await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation);

        // Act
        CallToolResult result = await RegisteredTools.InvokeAsync(LocalDesignerModule.Create(NoDatabase.Path), services =>
        {
            services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
            services.AddSingleton(app.Definitions);
            services.AddSingleton(app.Catalog);
        }, "designer_member_create", new
        {
            workspaceId = s_workspace,
            domainId = domain.Id,
            sourceId = (string?)null,
            role = "lines",
            input = new ConceptInput("Line", "One ordered product.", "Entity", null, "Draft")
        }, Cancellation);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo("Concept not found in this domain.");
        await Assert.That(ToolResults.WriteOutcomeOf(result)).IsEqualTo(WriteOutcome.Rejected);
        await Assert.That((await app.Definitions.ReadDomainAsync(s_workspace, domain.Id, Cancellation)).Concepts).IsEmpty();
    }

    /// <summary>
    /// Gives clients a confirmation hint when a Designer definition tool replaces or removes retained data.
    /// </summary>
    [Test]
    [EpicRequirement("designer-tool-annotations")]
    public async Task DefinitionTools_AdvertiseWhichOperationsCanDestroyRetainedData()
    {
        // Arrange
        var registrations = new ServiceCollection();
        registrations.AddLogging();
        LocalDesignerModule.Create(NoDatabase.Path).ConfigureMcp(registrations.AddMcpServer());
        using ServiceProvider services = registrations.BuildServiceProvider();
        McpServerOptions options = services.GetRequiredService<IOptions<McpServerOptions>>().Value;

        // Act
        string[] destructive = options.ToolCollection!.Select(tool => tool.ProtocolTool)
            .Where(tool => tool.Annotations?.DestructiveHint == true
                && (DesignerDefinitionTools.Features.Any(feature => feature.Name == tool.Name)
                    || DesignerRequirementTools.Features.Any(feature => feature.Name == tool.Name)))
            .Select(tool => tool.Name)
            .Order(StringComparer.Ordinal).ToArray();

        // Assert
        await Assert.That(destructive).IsEquivalentTo(["designer_concept_save", "designer_domain_save", "designer_field_remove", "designer_field_save",
            "designer_relationship_remove", "designer_relationship_save", "designer_requirement_edit", "designer_requirement_unlink"], CollectionOrdering.Matching);
    }

    /// <summary>
    /// Gives both discovery operations the same unavailable error when the Workspace database cannot be read.
    /// </summary>
    [Test]
    [EpicRequirement("designer-workspace-discovery")]
    public async Task Discovery_ReportsUnavailableWorkspaceStorage()
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        string databasePath = Path.Combine(directory.Path, "unavailable.db");

        // Act
        CallToolResult[] failures =
        [
            await Call("designer_workspace_list", new { }),
            await Call("designer_domain_list", new { workspaceId = s_workspace })
        ];

        // Assert
        foreach (CallToolResult result in failures)
        {
            await Assert.That(result.IsError).IsTrue();
            await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo("MOD101: Workspace storage is temporarily unavailable.");
            await Assert.That(result.StructuredContent).IsNull();
            await Assert.That(ToolResults.WriteOutcomeOf(result)).IsNull();
        }

        Task<CallToolResult> Call(string name, object arguments) =>
            RegisteredTools.InvokeAsync(LocalDesignerModule.Create(NoDatabase.Path), services =>
            {
                services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
                services.AddWorkspacePersistence(databasePath, WorkspaceAccess.Only(s_workspace));
                LocalDesignerModule.Create(databasePath).ConfigureServices(services);
            }, name, arguments, Cancellation);
    }

    /// <summary>
    /// Proves key composition survives a Workspace table rename without exposing either module's rows.
    /// </summary>
    [Test]
    [EpicRequirement("designer-typed-deployment")]
    public async Task DeploymentOwnership_SurvivesAWorkspaceTableRename()
    {
        // Arrange
        var model = new ModelBuilder();
        WorkspaceDataModel.Configure(model);
        DesignerDataModel.Configure(model);

        // Act
        IEnumerable<IMutableEntityType> actual = model.Model.GetEntityTypes().Where(type => type.GetTableName() == "Workspaces");

        // Assert
        IMutableEntityType workspace = await Assert.That(actual).HasSingleItem();
        workspace.SetTableName("InstallationWorkspaces");

        DesignerDataModel.ConfigureOwnership(model, WorkspaceDataModel.WorkspaceKey, WorkspaceDataModel.ProviderConnectionKey);

        IMutableEntityType domain = await Assert.That(model.Model.GetEntityTypes().Where(type => type.GetTableName() == "DesignerDomains")).HasSingleItem();
        await Assert.That(domain.GetForeignKeys()).Contains(key => key.PrincipalEntityType == workspace
            && key.Properties.Single().Name == "WorkspaceId" && key.DeleteBehavior == DeleteBehavior.Restrict);
        foreach (string table in new[] { "DesignerProcessFlows", "DesignerScenarios" })
        {
            IMutableEntityType workflow = await Assert.That(model.Model.GetEntityTypes().Where(type => type.GetTableName() == table)).HasSingleItem();
            await Assert.That(workflow.GetForeignKeys()).Contains(key => key.PrincipalEntityType == domain
                && key.Properties.Select(property => property.Name).SequenceEqual(["WorkspaceId", "DomainId"]));
        }
    }

    /// <summary>
    /// Keeps linked references in their opaque identifier order even when metadata is hidden.
    /// </summary>
    [Test]
    [EpicRequirement("designer-work-item-references")]
    public async Task WorkItemReferences_SortByReferenceIdWithOrWithoutProviderDetails()
    {
        // Arrange
        await using Fixture app = await Sut;
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        var flow = Guid.NewGuid();
        var step = Guid.NewGuid();
        await app.Processes.SaveScenarioAsync(new(s_workspace, domain, "sort", "Order", Narrative(), NewProcessFlowId: flow), Cancellation);
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, flow, "Order", null, null, ExpectedVersion: 0,
            Steps: [new(step, "Read", "Read the order", 0)]), Cancellation);
        await app.Requirements.LinkRequirementAsync(new(s_workspace, step, "REQ-SORT", "Retain link order."), Cancellation);
        DesignerProvider provider = await app.Sources.RegisterProviderAsync(
            new(s_workspace, "AzureDevOps", new("https://dev.azure.com/approved")), Cancellation);
        var ids = new List<Guid>();
        foreach (string locator in new[] { "40", "10", "20", "30", "5" })
        {
            WorkItemLinkDetail scenario = await app.WorkItems.LinkScenarioAsync(s_workspace, domain, "sort", provider.Id, locator, Cancellation);
            await app.WorkItems.LinkRequirementAsync(s_workspace, "REQ-SORT", provider.Id, locator, Cancellation);
            ids.Add(scenario.ReferenceId);
        }

        // Act
        Guid[] expected = ids.Order().ToArray();

        // Assert
        foreach (bool hidden in new[] { false, true })
        {
            app.Boards.Denied = hidden;
            WorkItemLinks scenario = await app.WorkItems.ReadScenarioAsync(s_workspace, domain, "sort", Cancellation);
            await Assert.That(scenario.References.Select(link => link.ReferenceId)).IsEquivalentTo(expected, CollectionOrdering.Matching);
            await Assert.That((await app.Traces.ReadRequirementAsync(s_workspace, "REQ-SORT", Cancellation)).WorkItems.Select(link => link.ReferenceId)).IsEquivalentTo(expected, CollectionOrdering.Matching);
        }
    }

    /// <summary>
    /// Shares one provider identity across owners while retaining links through provider denial.
    /// </summary>
    [Test]
    [EpicRequirement("designer-work-item-references")]
    public async Task WorkItemReferences_DeduplicateAcrossOwnersAndKeepUnavailableLinksEditable()
    {
        // Arrange
        await using Fixture app = await Sut;
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        var flow = Guid.NewGuid();
        var step = Guid.NewGuid();
        await app.Processes.SaveScenarioAsync(new(s_workspace, domain, "acquire", "Acquire order", Narrative(), NewProcessFlowId: flow), Cancellation);
        await app.Processes.SaveFlowAsync(new(s_workspace, domain, flow, "Acquire", null, null, ExpectedVersion: 0,
            Steps: [new(step, "Quote", "Confirm quote", 0)]), Cancellation);
        await app.Requirements.LinkRequirementAsync(new(s_workspace, step, "REQ-01", "Preserve price."), Cancellation);
        await app.Requirements.LinkRequirementAsync(new(s_workspace, step, "REQ-02", "Preserve quantity."), Cancellation);

        DesignerProvider provider = await app.Sources.RegisterProviderAsync(
            new(s_workspace, "AzureDevOps", new("https://dev.azure.com/approved")), Cancellation);

        // Act
        Guid actual = ((await app.WorkItems.ListProvidersAsync(s_workspace, Cancellation)).Single()).Id;

        // Assert
        await Assert.That(actual).IsEqualTo(provider.Id);
        await Assert.That(() =>
            app.WorkItems.LinkScenarioAsync(s_workspace, domain, "missing", provider.Id, "42", Cancellation)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() =>
            app.WorkItems.LinkRequirementAsync(Guid.NewGuid(), "REQ-01", provider.Id, "42", Cancellation)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(() =>
            app.WorkItems.LinkRequirementAsync(s_workspace, "REQ-01", Guid.NewGuid(), "42", Cancellation)).ThrowsExactly<DesignerNotFoundException>();

        WorkItemLinkDetail[] links = await Task.WhenAll(
            Task.Run(() => app.WorkItems.LinkScenarioAsync(s_workspace, domain, "acquire", provider.Id, "42", Cancellation), Cancellation),
            Task.Run(() => app.WorkItems.LinkRequirementAsync(s_workspace, "req-01", provider.Id, "42", Cancellation), Cancellation),
            Task.Run(() => app.WorkItems.LinkRequirementAsync(s_workspace, "REQ-02", provider.Id, "42", Cancellation), Cancellation));
        Guid referenceId = links[0].ReferenceId;
        foreach (WorkItemLinkDetail link in links)
        {
            await Assert.That(link.ReferenceId).IsEqualTo(referenceId);
            await Assert.That(link.Item?.Organization).IsEqualTo("approved");
        }

        DesignerProvider other = await app.Sources.RegisterProviderAsync(
            new(s_workspace, "AzureDevOps", new("https://dev.azure.com/another")), Cancellation);
        WorkItemLinkDetail sameNumber = await app.WorkItems.LinkScenarioAsync(s_workspace, domain, "acquire", other.Id, "42", Cancellation);
        await Assert.That(sameNumber.ReferenceId).IsNotEqualTo(referenceId);
        WorkItemLinks scoped = await app.WorkItems.ReadScenarioAsync(s_workspace, domain, "acquire", Cancellation);
        await Assert.That(scoped.References.Select(link => (link.Item?.Organization)!).Order(StringComparer.Ordinal)).IsEquivalentTo(["another", "approved"], CollectionOrdering.Matching);
        await app.WorkItems.UnlinkScenarioAsync(s_workspace, domain, "acquire", sameNumber.ReferenceId, Cancellation);
        await Assert.That(((await app.WorkItems.ReadScenarioAsync(s_workspace, domain, "acquire", Cancellation)).References.Single()).ReferenceId).IsEqualTo(referenceId);

        app.Boards.Title = "Current board title";
        ScenarioTrace trace = await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, "acquire", Cancellation);
        await Assert.That(trace.RequirementWorkItems.Count).IsEqualTo(2);
        foreach (WorkItemLinkDetail[] items in trace.RequirementWorkItems.Values)
        {
            await Assert.That((items.Single()).Item?.Title).IsEqualTo(app.Boards.Title);
        }
        await Assert.That(((await app.StoredRequirementWorkItemsAsync()).Single()).Reference.Title).IsEqualTo("Original board title");
        WorkItemLinkDetail duplicate = await app.WorkItems.LinkRequirementAsync(s_workspace, "REQ-01", provider.Id, "42", Cancellation);
        await Assert.That(duplicate.ReferenceId).IsEqualTo(referenceId);
        await Assert.That(((await app.StoredRequirementWorkItemsAsync()).Single()).Reference.Title).IsEqualTo(app.Boards.Title);

        app.Boards.Denied = true;
        WorkItemLinkDetail hidden = await Assert.That((await app.WorkItems.ReadScenarioAsync(s_workspace, domain, "acquire", Cancellation)).References).HasSingleItem();
        await Assert.That(hidden.Item).IsNull();
        await Assert.That(hidden.ReferenceId).IsEqualTo(referenceId);
        await Assert.That(((await app.Traces.ReadRequirementAsync(s_workspace, "req-01", Cancellation)).WorkItems.Single()).Item).IsNull();
        await app.WorkItems.UnlinkScenarioAsync(s_workspace, domain, "acquire", hidden.ReferenceId, Cancellation);
        await app.WorkItems.UnlinkScenarioAsync(s_workspace, domain, "acquire", hidden.ReferenceId, Cancellation);
        await Assert.That((await app.WorkItems.ReadScenarioAsync(s_workspace, domain, "acquire", Cancellation)).References).IsEmpty();

        app.Boards.Denied = false;
        await Assert.That(((await app.Traces.ReadRequirementAsync(s_workspace, "req-02", Cancellation)).WorkItems.Single()).ReferenceId).IsEqualTo(referenceId);
        await app.WorkItems.UnlinkRequirementAsync(s_workspace, "REQ-01", referenceId, Cancellation);
        await Assert.That((await app.Traces.ReadRequirementAsync(s_workspace, "req-01", Cancellation)).WorkItems).IsEmpty();
        await Assert.That(((await app.Traces.ReadRequirementAsync(s_workspace, "req-02", Cancellation)).WorkItems.Single()).ReferenceId).IsEqualTo(referenceId);
    }

    /// <summary>
    /// Offers a workspace only its own provider connections, so nothing in it can be linked through the
    /// connection of another workspace.
    /// </summary>
    [Test]
    [EpicRequirement("designer-work-item-references")]
    public async Task WorkItemProviders_BelongToTheWorkspaceThatRegisteredThem()
    {
        // Arrange
        await using Fixture app = await Fixture.CreateAsync(restrictWorkspace: false);
        Guid other = await app.RegisterWorkspace();
        string domain = (await app.Definitions.SaveDomainAsync(other, null, DomainInput(), Cancellation)).Id;
        await app.Processes.SaveScenarioAsync(new(other, domain, "acquire", "Acquire order", Narrative()), Cancellation);
        var registration = new RegisterDesignerProvider(s_workspace, "AzureDevOps", new("https://dev.azure.com/approved"));
        DesignerProvider provider = await app.Sources.RegisterProviderAsync(registration, Cancellation);

        // Act
        WorkItemProviderConnection[] actual = await app.WorkItems.ListProvidersAsync(other, Cancellation);

        // Assert
        await Assert.That(actual).IsEmpty();
        await Assert.That(await app.Sources.ListProvidersAsync(other, Cancellation)).IsEmpty();
        await Assert.That(() =>
            app.WorkItems.LinkScenarioAsync(other, domain, "acquire", provider.Id, "42", Cancellation)).ThrowsExactly<DesignerNotFoundException>();
        await Assert.That(((await app.WorkItems.ListProvidersAsync(s_workspace, Cancellation)).Single()).Id).IsEqualTo(provider.Id);

        // The other workspace gets the connection by registering the same organization itself.
        DesignerProvider own = await app.Sources.RegisterProviderAsync(registration with { WorkspaceId = other }, Cancellation);
        await Assert.That(own.Id).IsEqualTo(provider.Id);
        await Assert.That(((await app.WorkItems.ListProvidersAsync(other, Cancellation)).Single()).Id).IsEqualTo(provider.Id);
        WorkItemLinkDetail linked = await app.WorkItems.LinkScenarioAsync(other, domain, "acquire", provider.Id, "42", Cancellation);
        await Assert.That(linked.Item?.Organization).IsEqualTo("approved");
    }

    /// <summary>
    /// Startup requires each Designer migration even when all of its mapped columns are present.
    /// </summary>
    [Test]
    [EpicRequirement("designer-domain-definitions")]
    [Arguments("_CanonicalDesignerNames")]
    [Arguments("_KeepRecordedEvidence")]
    public async Task VerifySchema_DesignerMigrationMissingFromHistory_RefusesDesignerStartup(string missing, CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "designer-readiness.db");
        await TestDatabase.CreateAsync(path, cancellationToken);
        await DesignerPersistence.VerifySchemaAsync(path, null, cancellationToken);

        await using (EpicDbContext database = EpicDbContextFactory.Create(path))
        {
            string migration = database.Database.GetMigrations().Single(id => id.EndsWith(missing, StringComparison.Ordinal));
            await database.Database.ExecuteSqlAsync($"DELETE FROM __EFMigrationsHistory WHERE MigrationId = {migration}", cancellationToken);
        }

        await Assert.That(() => DesignerPersistence.VerifySchemaAsync(path, null, cancellationToken).AsTask())
            .ThrowsExactly<SqliteSchemaException>();
    }

    /// <summary>
    /// Checks stored Unicode uniqueness for concepts and fields after upgrading a populated database, and that
    /// colliding concept names are reported by name while the previous schema stays in place.
    /// </summary>
    [Test]
    [EpicRequirement("designer-domain-definitions")]
    public async Task DesignerNameUpgrade_EnforcesUnicodeKeysAndPreservesOwnership(CancellationToken cancellationToken)
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "designer-names.db");
        string workspace = Guid.NewGuid().ToString("D");
        const string authoredName = "Résumé";
        const string equivalent = "RÉSUMÉ";

        await SchemaUpgradeFixture.PrepareAsync(path, SchemaUpgradeFixture.BeforeDesignerNames, cancellationToken);
        await using (EpicDbContext previous = EpicDbContextFactory.Create(path))
        {
            previous.InsertWorkspace(workspace, WorkspaceCatalogScope.OrganizationId.ToString("D"), "designer", "Designer");
            await previous.Database.ExecuteSqlAsync($"""
                INSERT INTO DesignerDomains (Id, WorkspaceId, Name, Purpose, Scope, Exclusions, Notes, ReviewStatus, Version)
                VALUES ('orders', {workspace}, 'Orders', '', '', '', '', 'Draft', 0);
                INSERT INTO DesignerConcepts (Id, DomainId, Name, Definition, Notes, ReviewStatus, Version)
                VALUES ('record', 'orders', {authoredName}, '', '', 'Draft', 0),
                       ('collision', 'orders', {equivalent}, '', '', 'Draft', 0);
                INSERT INTO DesignerFields (Id, DomainId, ConceptId, Name, DataType, Required, Notes, Version)
                VALUES ('field', 'orders', 'record', {authoredName}, 'Text', 0, '', 0);
                """, cancellationToken);
        }

        SqliteException collision = (await Assert.That(() => EpicDatabaseMigrator.ApplyAsync(path, cancellationToken).AsTask())
            .ThrowsExactly<SqliteException>())!;
        await Assert.That(collision.Message).Contains(
            $"Designer names '{equivalent}' and '{authoredName}' in domain orders differ only by case.", StringComparison.Ordinal);
        await using EpicDbContext current = EpicDbContextFactory.Create(path);
        string[] history = [.. await current.Database.GetAppliedMigrationsAsync(cancellationToken)];
        await Assert.That(history[^1]).IsEqualTo(SchemaUpgradeFixture.BeforeDesignerNames);
        await Assert.That(await current.Database.SqlQueryRaw<int>(
            "SELECT count(*) AS Value FROM DesignerConcepts").SingleAsync(cancellationToken)).IsEqualTo(2);
        await Assert.That(await current.Database.SqlQueryRaw<int>(
            "SELECT count(*) AS Value FROM pragma_table_info('DesignerConcepts') WHERE name = 'NameKey'").SingleAsync(cancellationToken)).IsEqualTo(0);
        await current.Database.ExecuteSqlRawAsync("DELETE FROM DesignerConcepts WHERE Id = 'collision'", cancellationToken);

        await EpicDatabaseMigrator.ApplyAsync(path, cancellationToken);

        await Assert.That(await current.Database.SqlQueryRaw<string>(
            "SELECT Name AS Value FROM DesignerConcepts WHERE Id = 'record'").SingleAsync(cancellationToken)).IsEqualTo(authoredName);
        await Assert.That(await current.Database.SqlQueryRaw<string>(
            "SELECT NameKey AS Value FROM DesignerFields WHERE Id = 'field' AND ConceptId = 'record'").SingleAsync(cancellationToken)).IsEqualTo(equivalent);
        await Assert.That(await current.Database.SqlQueryRaw<string>(
            "SELECT NameKey AS Value FROM DesignerConcepts WHERE Id = 'record'").SingleAsync(cancellationToken)).IsEqualTo(equivalent);
        // The key is stored text, so a writer supplies it and the index rejects a second name with the same key.
        SqliteException concept = (await Assert.That(() => current.Database.ExecuteSqlAsync($"""
            INSERT INTO DesignerConcepts (Id, DomainId, Name, NameKey, Definition, Notes, ReviewStatus, Version)
            VALUES ('collision', 'orders', {equivalent}, {equivalent}, '', '', 'Draft', 0);
            """, cancellationToken)).ThrowsExactly<SqliteException>())!;
        await Assert.That(concept.Message).Contains("UNIQUE constraint failed: DesignerConcepts.DomainId, DesignerConcepts.NameKey", StringComparison.Ordinal);
        SqliteException field = (await Assert.That(() => current.Database.ExecuteSqlAsync($"""
            INSERT INTO DesignerFields (Id, DomainId, ConceptId, Name, NameKey, DataType, Required, Notes, Version)
            VALUES ('collision', 'orders', 'record', {equivalent}, {equivalent}, 'Text', 0, '', 0);
            """, cancellationToken)).ThrowsExactly<SqliteException>())!;
        await Assert.That(field.Message).Contains(
            "UNIQUE constraint failed: DesignerFields.DomainId, DesignerFields.ConceptId, DesignerFields.NameKey", StringComparison.Ordinal);
    }

    /// <summary>
    /// Reports two fields of one concept that differ only by case and leaves the previous schema in place.
    /// </summary>
    [Test]
    [EpicRequirement("designer-domain-definitions")]
    public async Task DesignerNameUpgrade_FieldNamesThatDifferOnlyByCase_ReportsThemAndKeepsThePreviousSchema(CancellationToken cancellationToken)
    {
        // Arrange
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "designer-field-names.db");
        string workspace = Guid.NewGuid().ToString("D");
        await SchemaUpgradeFixture.PrepareAsync(path, SchemaUpgradeFixture.BeforeDesignerNames, cancellationToken);
        await using EpicDbContext db = EpicDbContextFactory.Create(path);
        db.InsertWorkspace(workspace, WorkspaceCatalogScope.OrganizationId.ToString("D"), "designer", "Designer");
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO DesignerDomains (Id, WorkspaceId, Name, Purpose, Scope, Exclusions, Notes, ReviewStatus, Version)
            VALUES ('orders', {workspace}, 'Orders', '', '', '', '', 'Draft', 0);
            INSERT INTO DesignerConcepts (Id, DomainId, Name, Definition, Notes, ReviewStatus, Version)
            VALUES ('record', 'orders', 'Record', '', '', 'Draft', 0), ('other', 'orders', 'Other', '', '', 'Draft', 0);
            INSERT INTO DesignerFields (Id, DomainId, ConceptId, Name, DataType, Required, Notes, Version)
            VALUES ('upper', 'orders', 'record', 'GRÖSSE', 'Text', 0, '', 0),
                   ('lower', 'orders', 'record', 'Grösse', 'Text', 0, '', 0),
                   ('apart', 'orders', 'other', 'grösse', 'Text', 0, '', 0);
            """, cancellationToken);

        // Act
        Func<Task> act = () => EpicDatabaseMigrator.ApplyAsync(path, cancellationToken).AsTask();

        // Assert
        SqliteException error = (await Assert.That(act).ThrowsExactly<SqliteException>())!;
        await Assert.That(error.Message).Contains(
            "Designer names 'GRÖSSE' and 'Grösse' in concept record of domain orders differ only by case.", StringComparison.Ordinal);
        await Assert.That((await db.Database.GetAppliedMigrationsAsync(cancellationToken)).Last()).IsEqualTo(SchemaUpgradeFixture.BeforeDesignerNames);
        await Assert.That(await db.Database.SqlQueryRaw<int>(
            "SELECT count(*) AS Value FROM pragma_table_info('DesignerFields') WHERE name = 'NameKey'").SingleAsync(cancellationToken)).IsEqualTo(0);
        await Assert.That(await db.Database.SqlQueryRaw<int>(
            "SELECT count(*) AS Value FROM pragma_index_list('DesignerFields') WHERE name = 'IX_DesignerFields_DomainId_ConceptId_Name'")
            .SingleAsync(cancellationToken)).IsEqualTo(1);
    }

    /// <summary>
    /// Gives retained names their keys and leaves a database that any connection can change without a custom function.
    /// </summary>
    [Test]
    [EpicRequirement("designer-domain-definitions")]
    public async Task DesignerNameUpgrade_RetainedNames_GetStoredKeysThatNeedNoConnectionFunction()
    {
        // Arrange
        await using Fixture app = await Fixture.CreateAsync(originalSchema: SchemaUpgradeFixture.BeforeDesignerNames);
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        await using (EpicDbContext previous = EpicDbContextFactory.Create(app.DatabasePath))
        {
            await previous.Database.ExecuteSqlAsync($"""
                INSERT INTO DesignerConcepts (Id, DomainId, Name, Definition, Notes, ReviewStatus, Version)
                VALUES ('record', {domain}, 'Résumé', 'A retained concept.', '', 'Draft', 0);
                INSERT INTO DesignerFields (Id, DomainId, ConceptId, Name, DataType, Required, Notes, Version)
                VALUES ('size', {domain}, 'record', 'Größe', 'Text', 0, '', 0),
                       ('size-capital', {domain}, 'record', 'GRÖẞE', 'Text', 0, '', 0),
                       ('plain', {domain}, 'record', 'amount', 'Text', 0, '', 0);
                """, Cancellation);
        }

        // Act
        await EpicDatabaseMigrator.ApplyAsync(app.DatabasePath, Cancellation);

        // Assert
        using var plain = new SqliteConnection(EpicDatabase.ConnectionString(app.DatabasePath));
        plain.Open();
        using SqliteCommand command = plain.CreateCommand();
        string Scalar(string sql)
        {
            command.CommandText = sql;
            return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)!;
        }

        await Assert.That(Scalar("SELECT NameKey FROM DesignerConcepts WHERE Id = 'record'")).IsEqualTo("RÉSUMÉ");
        await Assert.That(Scalar("SELECT Name FROM DesignerFields WHERE Id = 'size'")).IsEqualTo("Größe");
        await Assert.That(Scalar("SELECT NameKey FROM DesignerFields WHERE Id = 'size'")).IsEqualTo("GRÖßE");
        await Assert.That(Scalar("SELECT Name FROM DesignerFields WHERE Id = 'size-capital'")).IsEqualTo("GRÖẞE");
        await Assert.That(Scalar("SELECT NameKey FROM DesignerFields WHERE Id = 'size-capital'")).IsEqualTo("GRÖẞE");
        await Assert.That(Scalar("SELECT NameKey FROM DesignerFields WHERE Id = 'plain'")).IsEqualTo("AMOUNT");
        // No table, index or trigger keeps a reference to a function of the upgrade.
        await Assert.That(Scalar("SELECT count(*) FROM sqlite_schema WHERE instr(sql, 'epic_migration_') > 0 OR instr(sql, 'epic_name_key') > 0"))
            .IsEqualTo("0");
        await Assert.That(Scalar("""
            INSERT INTO DesignerConcepts (Id, DomainId, Name, NameKey, Definition, Notes, ReviewStatus, Version)
            SELECT 'added', DomainId, 'Added', 'ADDED', '', '', 'Draft', 0 FROM DesignerConcepts WHERE Id = 'record'
            RETURNING Id;
            """)).IsEqualTo("added");
        await Assert.That(Scalar("UPDATE DesignerConcepts SET Name = 'Renamed', NameKey = 'RENAMED' WHERE Id = 'added' RETURNING NameKey;")).IsEqualTo("RENAMED");
        await Assert.That(Scalar("DELETE FROM DesignerConcepts WHERE Id = 'added' RETURNING Id;")).IsEqualTo("added");
        await Assert.That(Scalar("PRAGMA integrity_check;")).IsEqualTo("ok");

        // The application reads the retained rows, compares the same keys and writes the key of a renamed name.
        await Assert.That(() => app.Definitions.SaveConceptAsync(s_workspace, domain, null, new("RÉSUMÉ", "The same name.", null, null, "Draft"), Cancellation))
            .ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => app.Definitions.SaveFieldAsync(s_workspace, domain, "record", null, new("GRÖßE", "Text", false, null), Cancellation))
            .ThrowsExactly<DesignerValidationException>();
        ConceptDetail renamed = await app.Definitions.SaveConceptAsync(s_workspace, domain, "record",
            new("Lebenslauf", "A retained concept.", null, null, "Draft", 0), Cancellation);
        await Assert.That(renamed.Name).IsEqualTo("Lebenslauf");
        await Assert.That(Scalar("SELECT NameKey FROM DesignerConcepts WHERE Id = 'record'")).IsEqualTo("LEBENSLAUF");
        ConceptDetail freed = await app.Definitions.SaveConceptAsync(s_workspace, domain, null, new("résumé", "The freed name.", null, null, "Draft"), Cancellation);
        command.Parameters.AddWithValue("$id", freed.Id);
        await Assert.That(Scalar("SELECT NameKey FROM DesignerConcepts WHERE Id = $id")).IsEqualTo("RÉSUMÉ");
    }

    /// <summary>
    /// Verifies the placement upgrade preserves existing scenario rows and gives unnamed sections the order used by authoring.
    /// </summary>
    [Test]
    [EpicRequirement("designer-placement-upgrade")]
    public async Task PlacementUpgrade_PreservesExistingColumnsAndUsesAuthoringOrder(CancellationToken cancellationToken)
    {
        // Arrange
        const string previousMigration = "20261129120347_CreateDesignerSchema";
        const string named = """{"Placement":{"Section":"Orders","Group":" Intake ","SectionOrder":1,"Position":2,"IsGroupOverview":true}}""";
        const string unnamed = """{"Placement":{"Group":"Intake","Position":5,"IsGroupOverview":true}}""";
        const string empty = """{"Placement":{"Section":"","SectionOrder":2,"Position":6}}""";
        const string duplicate = """{"Placement":{"Section":" Orders ","Group":"Intake","SectionOrder":1,"Position":7,"IsGroupOverview":true}}""";
        const string blankGroup = """{"Placement":{"Section":"Orders","Group":" \t\u00a0","SectionOrder":1,"Position":8,"IsGroupOverview":true}}""";
        const string nonBoolean = """{"Placement":{"Section":"Orders","Group":"New","SectionOrder":1,"Position":9,"IsGroupOverview":2}}""";
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "designer-upgrade.db");
        string workspace = Guid.NewGuid().ToString("D");

        await SchemaUpgradeFixture.PrepareAsync(path, previousMigration, cancellationToken);
        await using (EpicDbContext previous = EpicDbContextFactory.Create(path))
        {
            previous.InsertWorkspace(workspace, WorkspaceCatalogScope.OrganizationId.ToString("D"), "designer", "Designer");
            await previous.Database.ExecuteSqlAsync($"""
                INSERT INTO DesignerDomains (Id, WorkspaceId, Name, Purpose, Scope, Exclusions, Notes, ReviewStatus, Version)
                VALUES ('orders', {workspace}, 'Orders', '', '', '', '', 'Draft', 0);
                ALTER TABLE DesignerScenarios ADD COLUMN ExtraValue TEXT;
                INSERT INTO DesignerScenarios (WorkspaceId, DomainId, Id, Title, Narrative, Version, ExtraValue) VALUES
                    ({workspace}, 'orders', 'named', 'Named', {named}, 0, 'keep named'),
                    ({workspace}, 'orders', 'unnamed', 'Unnamed', {unnamed}, 0, 'keep unnamed'),
                    ({workspace}, 'orders', 'empty', 'Empty', {empty}, 0, 'keep empty'),
                    ({workspace}, 'orders', 'z-duplicate', 'Duplicate', {duplicate}, 0, 'keep duplicate'),
                    ({workspace}, 'orders', 'blank', 'Blank group', {blankGroup}, 0, 'keep blank'),
                    ({workspace}, 'orders', 'numeric', 'Numeric flag', {nonBoolean}, 0, 'keep numeric'),
                    ({workspace}, 'orders', 'unfiled', 'Unfiled', {"{}"}, 0, 'keep unfiled');
                """, cancellationToken);
        }

        await EpicDatabaseMigrator.ApplyAsync(path, cancellationToken);

        await using EpicDbContext current = EpicDbContextFactory.Create(path);

        // Act
        IEnumerable<string> actual = await current.Database.GetAppliedMigrationsAsync(cancellationToken);

        // Assert
        await Assert.That(actual).IsEquivalentTo(current.Database.GetMigrations(), CollectionOrdering.Matching);
        string[] retained = [.. await current.Database.SqlQueryRaw<string>("""
            SELECT json_array(Id, Section, SectionGroup, SectionOrder, Position, IsGroupOverview, ExtraValue, json_type(Narrative, '$.Placement')) AS Value
            FROM DesignerScenarios
            ORDER BY COALESCE(SectionOrder, 2147483647), COALESCE(Position, 2147483647)
            """).ToListAsync(cancellationToken)];
        await Assert.That(retained).IsEquivalentTo([
                """["named","Orders","Intake",1,2,1,"keep named",null]""",
                """["z-duplicate","Orders","Intake",1,7,0,"keep duplicate",null]""",
                """["blank","Orders",null,1,8,0,"keep blank",null]""",
                """["numeric","Orders","New",1,9,0,"keep numeric",null]""",
                """["unnamed","",null,2147483647,5,0,"keep unnamed",null]""",
                """["empty","",null,2147483647,6,0,"keep empty",null]""",
                """["unfiled",null,null,null,null,0,"keep unfiled",null]""",
            ], CollectionOrdering.Matching);

        foreach (string invalid in new[]
        {
            "UPDATE DesignerScenarios SET SectionOrder = NULL WHERE Id = 'named';",
            "UPDATE DesignerScenarios SET IsGroupOverview = 2 WHERE Id = 'named';",
            "UPDATE DesignerScenarios SET SectionGroup = NULL WHERE Id = 'named';",
            "UPDATE DesignerScenarios SET SectionGroup = char(9, 160) WHERE Id = 'named';",
            "UPDATE DesignerScenarios SET IsGroupOverview = 1, SectionGroup = 'Intake' WHERE Id = 'unnamed';",
            "UPDATE DesignerScenarios SET Section = char(9, 160) WHERE Id = 'named';"
        })
        {
            SqliteException error = (await Assert.That(() =>
                current.Database.ExecuteSqlRawAsync(invalid, cancellationToken)).ThrowsExactly<SqliteException>())!;
            await Assert.That(error.Message).Contains("CK_DesignerScenarios_Placement", StringComparison.Ordinal);
        }

        SqliteException duplicateError = (await Assert.That(() => current.Database.ExecuteSqlRawAsync(
            "UPDATE DesignerScenarios SET IsGroupOverview = 1 WHERE Id = 'z-duplicate';", cancellationToken)).ThrowsExactly<SqliteException>())!;
        await Assert.That(duplicateError.Message).Contains("UNIQUE constraint failed", StringComparison.Ordinal);
    }

    /// <summary>
    /// Lets the client tell a rejected write from a write whose commit needs verification.
    /// </summary>
    [Test]
    [Arguments("read", "MOD101", "Rejected")]
    [Arguments("save", "MOD101", "Rejected")]
    [Arguments("commit", "MOD102", "Unknown")]
    [EpicRequirement("designer-hosted-write-outcomes")]
    public async Task HostedProviderWrite_ReportsTheStorageFailurePhase(string phase, string code, string outcome)
    {
        // Arrange
        await using Fixture app = await Sut;
        using (var connection = new SqliteConnection(EpicDatabase.ConnectionString(app.DatabasePath)))
        {
            connection.Open();
            using SqliteCommand fault = connection.CreateCommand();
            fault.CommandText = phase switch
            {
                "read" => "ALTER TABLE Workspaces RENAME TO UnavailableWorkspaces;",
                "save" => """
                          CREATE TRIGGER InjectHostedFailure BEFORE INSERT ON ProviderConnections
                          BEGIN SELECT RAISE(ABORT, 'Injected test failure'); END;
                          """,
                _ => """
                     CREATE TABLE CommitProbe(WorkspaceId TEXT REFERENCES Workspaces(WorkspaceId) DEFERRABLE INITIALLY DEFERRED);
                     CREATE TRIGGER InjectHostedFailure AFTER INSERT ON ProviderConnections
                     BEGIN INSERT INTO CommitProbe VALUES ('00000000-0000-0000-0000-000000000000'); END;
                     """
            };
            fault.ExecuteNonQuery();
        }

        // Act
        CallToolResult result = await DesignerToolPolicy.RunAsync(new Epic.Mcp.Host.CapabilityAuthorization(null), [WorkspaceActions.Write, DesignerActions.Write],
            () => app.Sources.RegisterProviderAsync(new(s_workspace, "github", new("https://github.com")), Cancellation));

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).StartsWith(code, StringComparison.Ordinal);
        await Assert.That(ToolResults.WriteOutcomeOf(result)?.ToString()).IsEqualTo(outcome);
        using var readback = new SqliteConnection(EpicDatabase.ConnectionString(app.DatabasePath));
        readback.Open();
        using SqliteCommand count = readback.CreateCommand();
        count.CommandText = "SELECT count(*) FROM ProviderConnections;";
        await Assert.That(count.ExecuteScalar()).IsEqualTo(0L);
    }

    /// <summary>
    /// Keeps the opaque links editable when a single deadline expires for the whole metadata batch.
    /// </summary>
    [Test]
    [EpicRequirement("designer-work-item-references")]
    public async Task WorkItemHydration_StopsAtTheSharedDeadlineAndKeepsEveryReference()
    {
        // Arrange
        var clock = new HydrationClock();
        await using Fixture app = await Fixture.CreateAsync(clock: clock);
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        await app.Processes.SaveScenarioAsync(new(s_workspace, domain, "acquire", "Acquire order", Narrative()), Cancellation);
        DesignerProvider provider = await app.Sources.RegisterProviderAsync(new(s_workspace, "AzureDevOps", new("https://dev.azure.com/approved")), Cancellation);
        var retained = new List<Guid>();
        foreach (string item in new[] { "41", "42", "43", "44", "45" })
        {
            retained.Add((await app.WorkItems.LinkScenarioAsync(s_workspace, domain, "acquire", provider.Id, item, Cancellation)).ReferenceId);
        }

        var inFlight = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int requests = 0;
        app.Boards.WaitForMetadata = async token =>
        {
            if (Interlocked.Increment(ref requests) == 4)
            {
                inFlight.SetResult();
            }

            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };

        Task<WorkItemLinks> result = app.WorkItems.ReadScenarioAsync(s_workspace, domain, "acquire", Cancellation);
        await inFlight.Task.WaitAsync(Cancellation);
        clock.Expire();

        // Act
        WorkItemLinks links = await result;

        // Assert
        await Assert.That(requests).IsEqualTo(4);
        await Assert.That(links.References.Select(item => item.ReferenceId).Order()).IsEquivalentTo(retained.Order(), CollectionOrdering.Matching);
        foreach (WorkItemLinkDetail item in links.References)
        {
            await Assert.That(item.Item).IsNull();
        }

        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        app.Boards.WaitForMetadata = async token =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };
        Task<WorkItemLinks> cancelled = app.WorkItems.ReadScenarioAsync(s_workspace, domain, "acquire", caller.Token);
        await started.Task.WaitAsync(Cancellation);
        caller.Cancel();
        await Assert.That(() => cancelled).Throws<OperationCanceledException>();

        await app.WorkItems.UnlinkScenarioAsync(s_workspace, domain, "acquire", retained[0], Cancellation);
        app.Boards.WaitForMetadata = null;
        await Assert.That((await app.WorkItems.ReadScenarioAsync(s_workspace, domain, "acquire", Cancellation)).References).DoesNotContain(item => item.ReferenceId == retained[0]);
    }

    /// <summary>
    /// Requires the same entry as the preview and retains it through an independent read.
    /// </summary>
    [Test]
    [EpicRequirement("designer-archive-evidence")]
    public async Task ArchiveEvidence_RejectsChangedEntriesAndRetainsTheVerifiedEntry()
    {
        // Arrange
        await using Fixture app = await Sut;
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        var flow = Guid.NewGuid();
        var step = Guid.NewGuid();
        ProcessFlowResult process = await app.Processes.SaveFlowAsync(new(s_workspace, domain, flow, "Acquire", null, null,
            Steps: [new(step, "Quote", "Confirm quote", 0)]), Cancellation);
        StepRequirementLinkReceipt link = await app.Requirements.LinkRequirementAsync(new(s_workspace, step, "REQ-01", "Preserve price."), Cancellation);
        DesignerProvider provider = await app.Sources.RegisterProviderAsync(new(s_workspace, "github", new("https://github.com")), Cancellation);
        GitSourceDetail source = await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, "energy/pricing"), Cancellation);
        var location = new CodeLocationInput("canvas/Page.msapp", 1, 2, "Validates the field.", "Src/Page.pa.yaml");
        GitInspectionEvidence preview = await app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head,
            [new(location.RelativePath, location.StartLine, location.EndLine, location.ArchiveEntryPath)]), Cancellation);
        var request = new RecordImplementationUpdate(s_workspace, step, "REQ-01", source.Id, Main, Head,
            link.Requirement.DescriptionVersion, process.Steps[0].DescriptionVersion, null, Guid.NewGuid(),
            ImplementationAssessment.Implemented, "Validates the field.", null, [location], preview.PreviewId);

        // Act
        Func<Task> act = () => app.Evidence.RecordUpdateAsync(request with
        { Locations = [location with { ArchiveEntryPath = "Src/Other.pa.yaml" }] }, "reviewer", Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerConflictException>();
        await Assert.That(() => app.Evidence.RecordUpdateAsync(request with
        { Locations = [location with { ArchiveEntryPath = "../Page.pa.yaml" }] }, "reviewer", Cancellation)).ThrowsExactly<DesignerValidationException>();

        CodeLocationInput second = location with { ArchiveEntryPath = "Src/Other.pa.yaml" };
        CodeLocationInput plain = location with { RelativePath = "src/Quote.cs", ArchiveEntryPath = null };
        await Assert.That(() => app.Evidence.RecordUpdateAsync(request with
        { Locations = [location, location] }, "reviewer", Cancellation)).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => app.Evidence.RecordUpdateAsync(request with
        { Locations = [plain, plain] }, "reviewer", Cancellation)).ThrowsExactly<DesignerValidationException>();

        GitInspectionEvidence combined = await app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head, [
            new(location.RelativePath, 1, 2, location.ArchiveEntryPath), new(second.RelativePath, 1, 2, second.ArchiveEntryPath),
            new(plain.RelativePath, 1, 2)]), Cancellation);
        await app.Evidence.RecordUpdateAsync(request with { Locations = [location, second, plain], PreviewId = combined.PreviewId },
            "reviewer", Cancellation);
        CodeLocationDetail[] locations = (await app.Evidence.ReadUpdateAsync(s_workspace, request.UpdateId, Cancellation)).Locations;
        await Assert.That(locations.Select(item => item.ArchiveEntryPath)).IsEquivalentTo([location.ArchiveEntryPath, second.ArchiveEntryPath, null], CollectionOrdering.Matching);
        CodeLocationDetail stored = locations[0];
        await Assert.That(stored.ArchiveEntryPath).IsEqualTo(location.ArchiveEntryPath);
        await Assert.That(stored.RelativePath).IsEqualTo(location.RelativePath);
        await Assert.That(stored.LastChangedCommit).IsEqualTo(LastChange);
    }

    /// <summary>
    /// Stops a cancelled inspection even when the reader completes its capture.
    /// </summary>
    [Test]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task Inspection_DoesNotReturnAPreviewAfterCancellation()
    {
        // Arrange
        await using Fixture app = await Sut;
        DesignerProvider provider = await app.Sources.RegisterProviderAsync(new(s_workspace, "github", new("https://github.com")), Cancellation);
        GitSourceDetail source = await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, "energy/pricing"), Cancellation);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        app.Git.BeforeReturningLocations = caller.Cancel;

        // Act
        Func<Task> act = () =>
            app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head, [new("src/Pricing.cs", 1, 2)]), caller.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(app.Git.Captures).IsEqualTo(1);
    }

    /// <summary>
    /// Refuses an inspection that selects more ranges or longer ranges than one read may capture.
    /// </summary>
    [Test]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task Inspection_RejectsTooManyOrTooLongRangesBeforeReadingTheProvider()
    {
        // Arrange
        await using Fixture app = await Sut;
        DesignerProvider provider = await app.Sources.RegisterProviderAsync(new(s_workspace, "github", new("https://github.com")), Cancellation);
        GitSourceDetail source = await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, "energy/pricing"), Cancellation);
        CodeRange[] ranges = Enumerable.Range(1, 51).Select(line => new CodeRange("src/Pricing.cs", line, line)).ToArray();

        // Act
        Func<Task> act = () =>
            app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head, ranges), Cancellation);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() =>
            app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head, [new("src/Pricing.cs", 1, 1001)]), Cancellation)).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() =>
            app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head, []), Cancellation)).ThrowsExactly<DesignerValidationException>();
        await Assert.That(app.Git.Captures).IsEqualTo(0);

        GitInspectionEvidence allowed = await app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head,
            [.. ranges[..49], new("src/Pricing.cs", 100, 1099)]), Cancellation);
        await Assert.That(allowed.Locations.Length).IsEqualTo(50);
        await Assert.That(app.Git.Captures).IsEqualTo(1);
    }

    /// <summary>
    /// Persists sidebar positions as one versioned section edit and preserves grouping and authored content.
    /// </summary>
    [Test]
    [EpicRequirement("designer-scenario-order")]
    [EpicRequirement("designer-stored-scenario-format")]
    public async Task ReorderScenarios_RejectsStaleAndSplitOrdersAndPreservesUnfiledScenarios()
    {
        // Arrange
        await using Fixture app = await Sut;
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        var flow = Guid.NewGuid();
        ScenarioDetail first = await Add("select", 0, root: flow);
        ScenarioDetail groupFirst = await Add("prepare", 1, "Normalization", isGroupOverview: true);
        ScenarioDetail groupLast = await Add("normalize", 2, "Normalization");
        ScenarioDetail last = await Add("show", 3);
        ScenarioDetail outside = await Add("other", 0, section: "Another section");
        ScenarioOrderItem[] original = MakeOrder(first, groupFirst, groupLast, last);

        // Act
        Func<Task> act = () => Add("duplicate-overview", 4, "Normalization", isGroupOverview: true);

        // Assert
        await Assert.That(act).ThrowsExactly<DesignerConflictException>();
        await Assert.That(() => Add("ungrouped-overview", 4, isGroupOverview: true)).ThrowsExactly<DesignerValidationException>();

        await Assert.That(() => Reorder("Quotes", MakeOrder(last, groupFirst, first, groupLast))).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => Reorder("Quotes", MakeOrder(first, groupFirst, groupLast, outside))).ThrowsExactly<DesignerConflictException>();
        await Assert.That(() => Reorder("Quotes", original[..^1])).ThrowsExactly<DesignerConflictException>();
        await Assert.That(() => Reorder("Quotes", MakeOrder(last, groupFirst, first, first))).ThrowsExactly<DesignerConflictException>();

        const string Retained = """{ "BusinessPurpose": "Acquire an order", "ProcessDiagram": "flowchart TD\nA --> B", "Later": { "kept": true } }""";
        StoredNarrative(app, first.Id, Retained);
        using (var connection = new SqliteConnection(EpicDatabase.ConnectionString(app.DatabasePath)))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE DesignerScenarios SET SectionOrder = CASE Id WHEN 'other' THEN 2147483647 ELSE 5 END WHERE Id IN ('other', 'select');";
            await Assert.That(command.ExecuteNonQuery()).IsEqualTo(2);
        }

        ScenarioDetail rankRepair = (await Reorder("Quotes", original))[0];
        await Assert.That(rankRepair.Narrative.Placement!.Position).IsEqualTo(0);
        await Assert.That(rankRepair.Narrative.Placement.SectionOrder).IsEqualTo(0);
        await Assert.That(rankRepair.Version).IsEqualTo(1L);
        await Assert.That((await app.Processes.ListScenariosAsync(s_workspace, domain, Cancellation)).Single(item => item.Id == first.Id)).IsEqualTo(rankRepair);
        first = rankRepair;
        ScenarioDetail[] reordered = await Reorder("Quotes", MakeOrder(last, groupLast, groupFirst, first));
        await Assert.That(reordered.Select(item => item.Id)).IsEquivalentTo(new[] { last.Id, groupLast.Id, groupFirst.Id, first.Id }, CollectionOrdering.Matching);
        await Assert.That(reordered.Select(item => item.Narrative.Placement!.Position)).IsEquivalentTo(new[] { 0, 1, 2, 3 }, CollectionOrdering.Matching);
        await Assert.That(reordered.Select(item => item.Version)).IsEquivalentTo(new long[] { 1, 1, 1, 2 }, CollectionOrdering.Matching);
        await Assert.That(reordered[1].Narrative.Placement!.Group).IsEqualTo("Normalization");
        await Assert.That(reordered[2].Narrative.Placement!.IsGroupOverview).IsTrue();
        await Assert.That(reordered[^1].ProcessFlowId).IsEqualTo(flow);
        await Assert.That(reordered[^1].Narrative.BusinessPurpose).IsEqualTo(first.Narrative.BusinessPurpose);
        await Assert.That(reordered[^1].Narrative.ProcessDiagram).IsEqualTo(first.Narrative.ProcessDiagram);
        await Assert.That(StoredNarrative(app, first.Id)).IsEqualTo(Retained);
        await Assert.That(() => Reorder("Quotes", original)).ThrowsExactly<DesignerConflictException>();
        await Assert.That((await Reorder("Quotes", MakeOrder(reordered))).Select(item => item.Version)).IsEquivalentTo(reordered.Select(item => item.Version), CollectionOrdering.Matching);
        ScenarioDetail[] after = await app.Processes.ListScenariosAsync(s_workspace, domain, Cancellation);
        await Assert.That((after.Where(item => item.Id == outside.Id).Single()).Version).IsEqualTo(outside.Version);
        await Assert.That(after.Where(item => item.Narrative.Placement?.Section == "Quotes").Select(item => item.Id)).IsEquivalentTo(reordered.Select(item => item.Id), CollectionOrdering.Matching);

        ScenarioDetail unfiled = await app.Processes.SaveScenarioAsync(new(s_workspace, domain, "unfiled", "Unfiled", Narrative()), Cancellation);
        ScenarioDetail legacy = await app.Processes.SaveScenarioAsync(new(s_workspace, domain, "legacy", "Legacy", Narrative()), Cancellation);
        ScenarioDetail[] unfiledOrder = await Reorder("", MakeOrder(unfiled, legacy));
        foreach (ScenarioDetail item in unfiledOrder)
        {
            await Assert.That(item.Narrative.Placement!.Section).IsEqualTo("");
        }
        await Assert.That((await app.Processes.ListScenariosAsync(s_workspace, domain, Cancellation)).Select(item => item.Id)).IsEquivalentTo(reordered.Select(item => item.Id).Append(outside.Id).Concat(unfiledOrder.Select(item => item.Id)), CollectionOrdering.Matching);
        ScenarioDetail edited = await app.Processes.SaveScenarioAsync(new(s_workspace, domain, unfiled.Id, "Renamed",
            unfiledOrder[0].Narrative, unfiledOrder[0].Version), Cancellation);
        await Assert.That(edited.Narrative.Placement!.Position).IsEqualTo(0);

        Task<ScenarioDetail> Add(string id, int position, string? group = null, Guid? root = null, string section = "Quotes",
            bool isGroupOverview = false) => app.Processes.SaveScenarioAsync(new(s_workspace, domain, id, id,
                Narrative() with { Placement = new(section, group, 0, position, isGroupOverview), ProcessDiagram = "flowchart TD\nA --> B" },
                NewProcessFlowId: root), Cancellation);

        Task<ScenarioDetail[]> Reorder(string section, ScenarioOrderItem[] order) =>
            app.Processes.ReorderScenariosAsync(new(s_workspace, domain, section, order), Cancellation);

        static ScenarioOrderItem[] MakeOrder(params ScenarioDetail[] scenarios) =>
            scenarios.Select(item => new ScenarioOrderItem(item.Id, item.Version)).ToArray();
    }

    private static string StoredNarrative(Fixture app, string scenarioId, string? replacement = null)
    {
        using var connection = new SqliteConnection(EpicDatabase.ConnectionString(app.DatabasePath));
        connection.Open();
        using SqliteCommand command = connection.CreateCommand();
        command.CommandText = replacement is null
            ? "SELECT Narrative FROM DesignerScenarios WHERE Id = $id;"
            : "UPDATE DesignerScenarios SET Narrative = $narrative WHERE Id = $id RETURNING Narrative;";
        command.Parameters.AddWithValue("$id", scenarioId);
        if (replacement is not null)
        {
            command.Parameters.AddWithValue("$narrative", replacement);
        }

        return (string)command.ExecuteScalar()!;
    }

    private static async Task<RecordImplementationUpdate> PrepareAssessmentAsync(Fixture app, Guid? workspaceId = null, bool storedBeforeUpgrade = false)
    {
        Guid workspace = workspaceId ?? s_workspace;
        string domain = (await app.Definitions.SaveDomainAsync(workspace, null, DomainInput(), Cancellation)).Id;
        var step = Guid.NewGuid();
        ProcessFlowResult flow = await app.Processes.SaveFlowAsync(new(workspace, domain, Guid.NewGuid(), "Review", null, null,
            Steps: [new(step, "Quote", "Build quote", 0)]), Cancellation);
        StepRequirementLinkReceipt linked = await app.Requirements.LinkRequirementAsync(new(workspace, step, "req-01", "Record the price."), Cancellation);
        Guid source = storedBeforeUpgrade
            ? await StoreSourceBeforeUpgradeAsync(app, workspace)
            : (await app.Sources.RegisterSourceAsync(new(workspace,
                (await app.Sources.RegisterProviderAsync(new(workspace, "github", new("https://github.com")), Cancellation)).Id, "energy/pricing"), Cancellation)).Id;
        return new(workspace, step, linked.Requirement.Id, source, Main, Head, linked.Requirement.DescriptionVersion,
            (await Assert.That(flow.Steps).HasSingleItem()).DescriptionVersion, null, Guid.NewGuid(), ImplementationAssessment.Implemented, "Stores a quote.", null,
            [new("src/Pricing.cs", 1, 2, "Saves it.")]);
    }

    // A database from before the upgrade does not record which workspace uses an endpoint, so the current
    // adapter cannot register one in it. The endpoint and the source are stored the way that version stored
    // them, and the upgrade has to give the workspace the endpoint its source uses.
    private static async Task<Guid> StoreSourceBeforeUpgradeAsync(Fixture app, Guid workspace)
    {
        var source = Guid.NewGuid();
        string connection = Guid.NewGuid().ToString("D");
        await using EpicDbContext previous = EpicDbContextFactory.Create(app.DatabasePath);
        previous.InsertProvider(connection, WorkspaceCatalogScope.OrganizationId.ToString("D"), "GitHub", "https://github.com");
        await previous.Database.ExecuteSqlAsync($"""
            INSERT INTO DesignerGitRepositorySources
                (Id, WorkspaceId, ProviderConnectionId, Provider, ProviderOrganization, NativeRepositoryId, RepositoryLocator, RepositoryName)
                VALUES ({source.ToString("D")}, {workspace.ToString("D")}, {connection}, 'github', 'https://github.com/energy', '42',
                        'energy/pricing', 'pricing');
            """, Cancellation);
        return source;
    }

    private static Task<InMemoryMcpSession> StartToolsAsync(Fixture app) => InMemoryMcpSession.StartAsync(LocalDesignerModule.Create(NoDatabase.Path), services =>
    {
        services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
        services.AddHostActor();
        services.AddSingleton(app.Evidence);
        services.AddSingleton(app.Sources);
        services.AddSingleton(app.Traces);
    }, Cancellation);

    private static async Task WaitForAsync(Func<bool> condition)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(10, deadline.Token);
        }
    }

    /// <summary>A scenario needs no linked flow. A later edit cannot rewrite a captured role, trigger or outcome.</summary>
    [Test]
    [EpicRequirement("designer-scenario-flows")]
    [EpicRequirement("connected-review-execution")]
    public async Task LiveReview_PinsScenarioBeforeFlow()
    {
        await using Fixture app = await Sut;
        string domain = (await app.Definitions.SaveDomainAsync(s_workspace, null, DomainInput(), Cancellation)).Id;
        ScenarioDetail original = await app.Processes.SaveScenarioAsync(new(s_workspace, domain, "acquire", "Acquire", Narrative()), Cancellation);
        await using ServiceProvider services = new ServiceCollection().AddSingleton(app.Definitions).AddSingleton(app.Processes).BuildServiceProvider();
        var sources = new ReviewSources(services);
        ContextPin choice = (await sources.ResolveAsync("Designer", s_workspace, Guid.Empty, Cancellation)).Single();
        ContextPin pin = (await sources.ResolveAsync("Designer", s_workspace, Guid.Empty, Cancellation, [choice.Key])).Single();
        await app.Processes.SaveScenarioAsync(new(s_workspace, domain, original.Id, "Changed", Narrative() with { SuccessfulOutcome = ["Quote sent"] }, original.Version), Cancellation);
        ContextPin next = (await sources.ResolveAsync("Designer", s_workspace, Guid.Empty, Cancellation, [choice.Key])).Single();
        await Assert.That(choice.Text).IsEmpty();
        await Assert.That(pin.Text).Contains("Sales").And.Contains("Customer requests a quote").And.Contains("Order placed");
        await Assert.That(next.Text).Contains("Quote sent");
        await Assert.That(next.Revision).IsNotEqualTo(pin.Revision);
    }

    private static DomainInput DomainInput() => new("Order acquisition", "Acquire customer orders.", null, null, null, "Draft");

    private static ScenarioNarrative Narrative() => new("Acquire an order", new(["Customer exists"], []),
        new("Sales", "Customer requests a quote", ["Customer reference"], ["Read an incoming order"]), ["Order placed"], [], [], "Acquisition");

    private sealed class Fixture(TemporaryDirectory directory, ServiceProvider services, GitReader git, DesignerQueryLog queries, Guid repositoryId, string checkout)
        : IAsyncDisposable
    {
        public IDesignerDefinitions Definitions => services.GetRequiredService<IDesignerDefinitions>();
        public IDesignerProcesses Processes => services.GetRequiredService<IDesignerProcesses>();
        public IDesignerRequirements Requirements => services.GetRequiredService<IDesignerRequirements>();
        public IDesignerSources Sources => services.GetRequiredService<IDesignerSources>();
        public IDesignerEvidence Evidence => services.GetRequiredService<IDesignerEvidence>();
        public IDesignerTraces Traces => services.GetRequiredService<IDesignerTraces>();
        public IDesignerWorkItems WorkItems => services.GetRequiredService<IDesignerWorkItems>();
        public BoardProvider Boards => services.GetRequiredService<BoardProvider>();

        public Task<(string RequirementId, WorkItemReference Reference)[]> StoredRequirementWorkItemsAsync() =>
            services.GetRequiredService<IDesignerStore<IDesignerWorkItemReader, IDesignerWorkItemWriter>>()
                .ReadAsync(s_workspace, reader => reader.RequirementWorkItemsAsync(s_workspace, ["REQ-01"], null, Cancellation), Cancellation);
        public IWorkspaceCatalogQueryService Catalog => services.GetRequiredService<IWorkspaceCatalogQueryService>();
        public GitReader Git => git;
        public DesignerQueryLog Queries => queries;
        public Guid RepositoryId => repositoryId;
        public string DatabasePath => Path.Combine(directory.Path, "designer.db");

        public static async Task<Fixture> CreateAsync(bool restrictWorkspace = true, TimeProvider? clock = null, bool withCheckout = false,
            string? originalSchema = null)
        {
            var directory = new TemporaryDirectory();
            string file = Path.Combine(directory.Path, "designer.db");
            string checkout = Path.Combine(directory.Path, "checkout");
            ServiceProvider? provider = null;
            try
            {
                if (originalSchema is not null)
                {
                    await SchemaUpgradeFixture.PrepareAsync(file, originalSchema, Cancellation);
                }
                else
                {
                    await EpicDatabaseMigrator.ApplyAsync(file, Cancellation);
                    await DesignerPersistence.VerifySchemaAsync(file, null, Cancellation);
                }

                var git = new GitReader();
                var services = new ServiceCollection();
                var queries = new DesignerQueryLog();
                services.AddLogging(builder => builder.AddProvider(queries).AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Information));
                WorkspaceAccess access = restrictWorkspace ? WorkspaceAccess.Only(s_workspace) : WorkspaceAccess.Unrestricted;
                services.AddWorkspacePersistence(file, access);
                if (originalSchema is not null)
                {
                    // Designer data is stored before the upgrade, where the Workspace adapter cannot read the catalog yet.
                    services.AddSingleton<IWorkspaceCatalogQueryService>(new PreUpgradeWorkspaceCatalog(file, access));
                }

                services.AddSingleton(clock ?? TimeProvider.System);
                services.AddSingleton<IHostedGitSourceReader>(git);
                services.AddSingleton<IWorkspaceHostedRepositoryResolver>(git);
                services.AddSingleton<IWorkspaceCheckoutOriginReader, GitOriginQueryService>();
                services.AddSingleton<IWorkspaceHostedCheckoutBinding, WorkspaceHostedCheckoutBinding>();
                services.AddSingleton<BoardProvider>();
                services.AddSingleton<IWorkspaceWorkItemProvider>(sp => sp.GetRequiredService<BoardProvider>());
                LocalDesignerModule.Create(file).ConfigureServices(services);
                provider = services.BuildServiceProvider();

                var workspace = new WorkspaceModel(s_workspace, WorkspaceCatalogScope.OrganizationId, "designer-fixture", "Designer fixture");
                var paths = new Dictionary<Guid, (string Path, string? ShortName)>();
                Guid repository = Guid.Empty;
                if (withCheckout)
                {
                    await GitOriginFixture.WriteAsync(checkout, "https://github.com/energy/unrelated.git", Cancellation);
                    repository = workspace.CreateRepository("checkout").Id;
                    paths.Add(repository, (checkout, null));
                }

                if (originalSchema is null)
                {
                    await Assert.That(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace, paths, Cancellation)).IsTrue();
                }
                else if (withCheckout)
                {
                    throw new NotSupportedException("A fixture on an earlier schema arranges no checkout.");
                }
                else
                {
                    // The adapter writes the current Workspace row, so the workspace is inserted as the earlier schema stores it.
                    await using EpicDbContext previous = EpicDbContextFactory.Create(file);
                    previous.InsertWorkspace(workspace.Id.ToString("D"), workspace.OrganizationId.ToString("D"), workspace.Code, workspace.Name);
                }

                return new(directory, provider, git, queries, repository, checkout);
            }
            catch
            {
                if (provider is not null)
                {
                    await provider.DisposeAsync();
                }

                directory.Dispose();
                throw;
            }
        }

        public async Task<Guid> RegisterWorkspace()
        {
            var workspace = new WorkspaceModel(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "other", "Other");
            var paths = new Dictionary<Guid, (string Path, string? ShortName)>();
            await Assert.That(services.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace, paths, Cancellation)).IsTrue();
            return workspace.Id;
        }

        public Task SetOriginAsync(string origin) => GitOriginFixture.WriteAsync(checkout, origin, Cancellation);

        public async ValueTask DisposeAsync()
        {
            await services.DisposeAsync();
            directory.Dispose();
        }
    }

    // Asks for progress without consuming it; the notification handler of the test observes what arrives.
    private sealed class IgnoredProgress : IProgress<ProgressNotificationValue>
    {
        public void Report(ProgressNotificationValue value)
        {
        }
    }

    private sealed class HydrationClock : TimeProvider
    {
        private Action? _expiration;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _expiration = () => callback(state);
            return base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, period);
        }

        internal void Expire() => (_expiration ?? throw new InvalidOperationException("No timer was scheduled."))();
    }

    internal sealed class BoardProvider : IWorkspaceWorkItemProvider
    {
        public string Provider => "AzureDevOps";
        public string Title { get; set; } = "Original board title";
        public bool Denied { get; set; }

        public Func<CancellationToken, Task>? WaitForMetadata { get; set; }

        public async Task<WorkspaceWorkItem> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken)
        {
            if (Denied)
            {
                throw WorkspaceProviderException.NotFound("The item is unavailable.");
            }

            if (WaitForMetadata is not null)
            {
                await WaitForMetadata(cancellationToken);
            }

            return new(locator, locator, Title, new(connection.ServiceUrl, $"Sales/_workitems/edit/{locator}"), connection.ServiceUrl.AbsolutePath.Trim('/'));
        }
    }

    internal sealed class GitReader : IHostedGitSourceReader, IWorkspaceHostedRepositoryResolver
    {
        public bool Visible { get; set; } = true;
        public bool Unavailable { get; set; }
        public WorkspaceProviderException? CheckoutFailure { get; set; }
        public string Owner { get; set; } = "energy";
        public string RepositoryName { get; set; } = "pricing";
        public string RepositoryId { get; set; } = "42";
        public string AdvertisedHead { get; set; } = Head;
        public Func<CancellationToken, Task<string>>? HeadOverride { get; set; }
        public int Captures { get; private set; }
        public Action? BeforeReturningLocations { get; set; }

        public Uri NormalizeServiceUrl(string provider, Uri serviceUrl) => serviceUrl;

        public Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken) =>
            Task.FromResult(Repository());

        public Task<ResolvedHostedRepository> ResolveAsync(WorkspaceProviderConnection connection, GitRepositorySource source, CancellationToken cancellationToken) =>
            Task.FromResult(Repository());

        public Task<HostedRemoteIdentity?> ResolveOriginAsync(WorkspaceProviderConnection connection, string origin, CancellationToken cancellationToken)
        {
            if (CheckoutFailure is { } failure)
            {
                throw failure;
            }

            ResolvedHostedRepository repository = Repository();
            return Task.FromResult<HostedRemoteIdentity?>(repository.CloneUrl.AbsoluteUri == origin
                ? new(repository.Identity, repository.Locator, repository.CloneUrl)
                : null);
        }

        public Task<string> ReadHeadAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository, string refName,
            CancellationToken cancellationToken) => HeadOverride?.Invoke(cancellationToken) ?? Task.FromResult(AdvertisedHead);

        public Task<CodeLocation[]> ReadLocationsAsync(WorkspaceProviderConnection connection, ResolvedHostedRepository repository,
            GitSourceBaseline baseline, CodeLocationInput[] locations, CancellationToken cancellationToken)
        {
            Captures++;
            BeforeReturningLocations?.Invoke();
            return Task.FromResult(locations.Select(location => new CodeLocation(baseline.GitRepositorySourceId, location.RelativePath,
                location.StartLine, location.EndLine, "  quote = Build();\r\n  Store(quote);\r\n", LastChange, location.Explanation, location.ArchiveEntryPath)).ToArray());
        }

        private ResolvedHostedRepository Repository()
        {
            if (Unavailable)
            {
                throw new DesignerSourceException("The provider failed.");
            }

            if (!Visible)
            {
                throw new DesignerNotFoundException("The source is unavailable.");
            }

            string locator = $"{Owner}/{RepositoryName}";
            return new(new("github", $"https://github.com/{Owner}", RepositoryId), locator, RepositoryName,
                new Uri($"https://github.com/{locator}.git"));
        }
    }
}
