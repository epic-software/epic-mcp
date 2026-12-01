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
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Epic.Workspace.Data.Sql;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using Xunit;
using ScenarioNarrative = Epic.Designer.Contracts.ScenarioNarrative;
using ScenarioPlacement = Epic.Designer.Contracts.ScenarioPlacement;
using WorkspaceModel = Epic.Workspace.Domain.Workspace;

namespace Epic.ContractTests;

/// <summary>
/// Exercises the Designer application and deployment schema through their public ports.
/// </summary>
public sealed class DesignerTests
{
    private static readonly Guid s_workspace = new("10000000-0000-0000-0000-000000000010");
    private const string Main = "refs/heads/main";
    private const string Head = "2222222222222222222222222222222222222222";
    private const string LastChange = "1111111111111111111111111111111111111111";
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    /// <summary>
    /// Preserves authored scenarios, stable step IDs and shared step and child ordering.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-scenario-flows")]
    [EpicRequirement("designer-scoped-storage")]
    public async Task NestedScenario_SavesMixedOrderAndRejectsInvalidMoves()
    {
        await using Fixture app = await Fixture.CreateAsync();
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        var root = Guid.NewGuid();
        var nested = Guid.NewGuid();
        var step = Guid.NewGuid();
        var nestedStep = Guid.NewGuid();
        ScenarioDetail scenario = app.Processes.SaveScenario(new(s_workspace, domain, "order-acquisition", "Acquire order", Narrative()), Cancellation);
        Assert.Empty((await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, scenario.Id, Cancellation)).Flows);
        app.Processes.SaveFlow(new(s_workspace, domain, root, "Acquisition", null, null,
            Steps: [new(step, "Read", "Read the incoming order", 0)]), Cancellation);
        app.Processes.SaveFlow(new(s_workspace, domain, nested, "Pricing", root, 1, ExpectedParentVersion: 0,
            Steps: [new(nestedStep, "Price", "Compute the price", 0)]), Cancellation);

        Assert.Throws<DesignerValidationException>(() => app.Processes.SetScenarioFlow(new(s_workspace, domain, scenario.Id, nested, 0), Cancellation));
        Assert.Throws<DesignerValidationException>(() => app.Processes.SaveFlow(new(s_workspace, domain, root, "Acquisition", nested, 1,
            ExpectedVersion: 1, ExpectedParentVersion: 0), Cancellation));
        app.Processes.SetScenarioFlow(new(s_workspace, domain, scenario.Id, root, 0), Cancellation);
        Assert.Throws<DesignerConflictException>(() => app.Processes.SaveFlow(new(s_workspace, domain, root, "Acquisition", null, null,
            ExpectedVersion: 0), Cancellation));
        Assert.Throws<DesignerValidationException>(() => app.Processes.SaveFlow(new(s_workspace, domain, root, "Acquisition", null, null,
            ExpectedVersion: 1, Steps: [new(step, "Read", "Read the incoming order", 1)]), Cancellation));
        app.Queries.Clear();
        ProcessFlowResult reordered = app.Processes.SaveFlow(new(s_workspace, domain, root, "Acquisition", null, null,
            ExpectedVersion: 1, Steps: [new(step, "Read", "Read the incoming order", 1)], ChildPositions: [new(nested, 0, 0)]), Cancellation);
        app.Queries.AssertReadsAreScopedTo("DesignerProcessSteps", "ProcessFlowId");
        Assert.Equal(2, reordered.Flow.StructureVersion);
        Assert.Equal(step, Assert.Single(reordered.Steps).Id);
        Assert.Equal([0], reordered.DirectChildPositions);
        Assert.Equal(reordered.DirectChildPositions, app.Processes.ReadFlow(s_workspace, domain, root, Cancellation).DirectChildPositions);

        ScenarioTrace trace = await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, scenario.Id, Cancellation);
        Assert.Equal(new[] { root, nested }, trace.Flows.Select(flow => flow.Id));
        Assert.Equal(0, trace.Flows[1].Position);
        Assert.Contains(trace.Steps, item => item.Id == nestedStep && item.ProcessFlowId == nested);
        Assert.Contains(trace.Steps, item => item.Id == step && item.Position == 1);
        Assert.Equal("Acquire an order", trace.Scenario.Narrative.BusinessPurpose);
        Assert.Equal("Acquire order", Assert.Single(app.Processes.ListScenarios(s_workspace, domain, Cancellation)).Title);
        Assert.Throws<DesignerNotFoundException>(() => app.Processes.ReadFlow(Guid.NewGuid(), domain, root, Cancellation));

        string other = app.Definitions.SaveDomain(s_workspace, null, DomainInput() with { Name = "Fulfillment" }, Cancellation).Id;
        Assert.Throws<DesignerValidationException>(() => app.Processes.SaveFlow(new(s_workspace, other, Guid.NewGuid(), "Foreign child",
            root, 2), Cancellation));
        var newParent = Guid.NewGuid();
        app.Processes.SaveFlow(new(s_workspace, domain, newParent, "Quote", null, null), Cancellation);
        Assert.Throws<DesignerConflictException>(() => app.Processes.SaveFlow(new(s_workspace, domain, nested, "Pricing", newParent, 0,
            ExpectedVersion: 1, ExpectedParentVersion: 0, ExpectedPreviousParentVersion: 1), Cancellation));
        app.Processes.SaveFlow(new(s_workspace, domain, nested, "Pricing", newParent, 0,
            ExpectedVersion: 1, ExpectedParentVersion: 0, ExpectedPreviousParentVersion: 2), Cancellation);
        Assert.Equal(3, app.Processes.ReadFlow(s_workspace, domain, root, Cancellation).Flow.StructureVersion);
        Assert.Equal(1, app.Processes.ReadFlow(s_workspace, domain, newParent, Cancellation).Flow.StructureVersion);
        Assert.Equal(nestedStep, Assert.Single(app.Processes.ReadFlow(s_workspace, domain, nested, Cancellation).Steps).Id);
        Assert.Single((await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, scenario.Id, Cancellation)).Flows);
    }

    /// <summary>
    /// Keeps the requirement list readable as a structured MCP object even when the workspace has no requirements.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-step-requirements")]
    public async Task RequirementList_McpReturnsAnObjectWithRequirementRows()
    {
        await using WireFixture fixture = await WireFixture.StartAsync(new DesignerModule());
        var workspace = new WorkspaceModel(s_workspace, WorkspaceCatalogScope.OrganizationId, "designer-wire", "Designer wire fixture");
        var paths = new Dictionary<Guid, (string Path, string? ShortName)>();
        Assert.True(fixture.Services.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace, paths, Cancellation));

        Assert.Empty((await ListRequirements()).EnumerateArray());

        string domain = fixture.Services.GetRequiredService<IDesignerDefinitions>().SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        var step = Guid.NewGuid();
        fixture.Services.GetRequiredService<IDesignerProcesses>().SaveFlow(new(s_workspace, domain, Guid.NewGuid(), "Review", null, null,
            Steps: [new(step, "Build", "Build quote", 0)]), Cancellation);
        StepRequirementLinkReceipt linked = fixture.Services.GetRequiredService<IDesignerRequirements>()
            .LinkRequirement(new(s_workspace, step, "req-01", "Record the price."), Cancellation);

        JsonElement row = Assert.Single((await ListRequirements()).EnumerateArray());
        Assert.Equal("REQ-01", row.GetProperty("id").GetString());
        Assert.Equal("Record the price.", row.GetProperty("description").GetString());
        Assert.Equal(linked.Requirement.DescriptionVersion, row.GetProperty("descriptionVersion").GetString());

        async Task<JsonElement> ListRequirements()
        {
            CallToolResult result = await fixture.Client.CallToolAsync("designer_requirement_list",
                new Dictionary<string, object?> { ["workspaceId"] = s_workspace }, cancellationToken: Cancellation);
            string text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
            Assert.False(result.IsError == true, text);
            Assert.NotNull(result.StructuredContent);
            JsonElement structured = result.StructuredContent!.Value;
            Assert.Equal(JsonValueKind.Object, structured.ValueKind);
            using var document = JsonDocument.Parse(text);
            Assert.True(JsonElement.DeepEquals(structured, document.RootElement));
            return structured.GetProperty("requirements");
        }
    }

    /// <summary>
    /// Keeps the inspected baseline when the conclusion contains no code locations.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-hosted-evidence")]
    public async Task NegativeAssessment_ReusesAnInspectedBaselineWithoutLocations()
    {
        await using Fixture app = await Fixture.CreateAsync();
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

        await Assert.ThrowsAsync<DesignerConflictException>(() => app.Evidence.RecordUpdateAsync(negative, "reviewer", Cancellation));
        await Assert.ThrowsAsync<DesignerConflictException>(() => app.Evidence.RecordUpdateAsync(negative with
        { PreviewId = preview.PreviewId, ScannedHeadCommit = LastChange }, "reviewer", Cancellation));
        ImplementationUpdateDetail saved = await app.Evidence.RecordUpdateAsync(negative with { PreviewId = preview.PreviewId }, "reviewer", Cancellation);

        Assert.Equal(preview.Baseline, saved.Update.Baseline);
        Assert.Empty(saved.Locations);
        Assert.Empty((await app.Evidence.ReadUpdateAsync(s_workspace, saved.Update.Id, Cancellation)).Locations);
        Assert.Equal(1, app.Git.Captures);
    }

    /// <summary>
    /// Recovers a matching receipt when a concurrent assessment wins before the branch moves.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [EpicRequirement("designer-update-replay")]
    public async Task CaptureConflict_ReplaysOnlyAnIdenticalRetainedRequest(bool identical)
    {
        await using Fixture app = await Fixture.CreateAsync();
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
        try
        {
            recorded = await app.Evidence.RecordUpdateAsync(request, "reviewer", Cancellation);
        }
        finally
        {
            continueCapture.SetResult();
        }

        if (identical)
        {
            ImplementationUpdateDetail replay = await delayed;
            Assert.Equal(recorded.Update, replay.Update);
            Assert.Equal(recorded.Locations, replay.Locations);
        }
        else
        {
            DesignerConflictException error = await Assert.ThrowsAsync<DesignerConflictException>(() => delayed);
            Assert.Contains("The hosted ref moved.", error.Message, StringComparison.Ordinal);
        }
        Assert.Equal(recorded.Update.Id, Assert.Single((await app.Evidence.ReadHistoryAsync(s_workspace, request.StepId, request.RequirementId,
            request.GitRepositorySourceId, Main, null, Cancellation)).Updates).Id);
    }

    /// <summary>
    /// Retains exact excerpts, per-step history and prior wording while enforcing source access.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-step-requirements")]
    [EpicRequirement("designer-hosted-evidence")]
    [EpicRequirement("designer-checkout-binding")]
    [EpicRequirement("designer-scoped-storage")]
    public async Task SharedRequirement_RetainsIndependentAndAuthorizedEvidence()
    {
        await using Fixture app = await Fixture.CreateAsync(withCheckout: true);
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        var flow = Guid.NewGuid();
        var supported = Guid.NewGuid();
        var unreviewed = Guid.NewGuid();
        ProcessFlowResult saved = app.Processes.SaveFlow(new(s_workspace, domain, flow, "Review", null, null,
            Steps: [new(supported, "Build", "Build quote", 0), new(unreviewed, "Buy", "Buy energy", 1)]), Cancellation);
        app.Processes.SaveScenario(new(s_workspace, domain, "order-acquisition", "Acquire order", Narrative()), Cancellation);
        app.Processes.SetScenarioFlow(new(s_workspace, domain, "order-acquisition", flow, 0), Cancellation);

        StepRequirementLinkReceipt first = app.Requirements.LinkRequirement(new(s_workspace, supported, " Req-01 ", "Record the price."), Cancellation);
        StepRequirementLinkReceipt second = app.Requirements.LinkRequirement(new(s_workspace, unreviewed, "req-01"), Cancellation);
        Assert.Equal(first.Requirement, second.Requirement);
        Assert.Equal("REQ-01", second.Requirement.Id);
        Assert.Throws<DesignerConflictException>(() => app.Requirements.LinkRequirement(new(s_workspace, unreviewed, "Req-01", "Different text."), Cancellation));
        Assert.Single(app.Requirements.ListRequirements(s_workspace, Cancellation));

        var registration = new RegisterDesignerProvider(s_workspace, "github", new("https://github.com"));
        DesignerProvider provider = app.Sources.RegisterProvider(registration, Cancellation);
        Assert.Equal(provider.Id, app.Sources.RegisterProvider(registration, Cancellation).Id);
        GitSourceDetail source = await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, "energy/pricing"), Cancellation);
        Assert.Equal(source.Id, (await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, "energy/pricing"), Cancellation)).Id);
        GitSourceInspection branch = await app.Sources.InspectSourceAsync(s_workspace, source.Id, Main, Cancellation);
        Assert.Null(branch.LatestRecordedScan);
        var location = new CodeLocationInput("src/Pricing.cs", 1, 2, "Writes the resulting quote.");
        await Assert.ThrowsAsync<DesignerValidationException>(() =>
            app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head, [null!]), Cancellation));
        GitInspectionEvidence preview = await app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head,
            [new(location.RelativePath, location.StartLine, location.EndLine)]), Cancellation);
        Assert.Equal("  quote = Build();\r\n  Store(quote);\r\n", Assert.Single(preview.Locations).Excerpt);
        var update = new RecordImplementationUpdate(s_workspace, supported, "req-01", source.Id, Main, Head,
            first.Requirement.DescriptionVersion, saved.Steps[0].DescriptionVersion, null, Guid.NewGuid(),
            ImplementationAssessment.Implemented, "Stores the quote.", null, [location], preview.PreviewId);

        await Assert.ThrowsAsync<DesignerValidationException>(() => app.Evidence.RecordUpdateAsync(update with
        { Locations = [location with { RelativePath = "../pricing.cs" }] }, "reviewer", Cancellation));
        await Assert.ThrowsAsync<DesignerConflictException>(() => app.Evidence.RecordUpdateAsync(update with { ScannedHeadCommit = LastChange },
            "reviewer", Cancellation));
        Assert.Empty((await app.Evidence.ReadHistoryAsync(s_workspace, supported, "req-01", source.Id, Main, null, Cancellation)).Updates);
        app.Git.AdvertisedHead = LastChange;
        ImplementationUpdateDetail recorded = await app.Evidence.RecordUpdateAsync(update, "reviewer", Cancellation);
        Assert.Equal(preview.Baseline, recorded.Update.Baseline);
        Assert.Equal(1, app.Git.Captures);
        app.Git.AdvertisedHead = Head;
        Assert.Equal(Head, recorded.Update.Baseline.ScannedHeadCommit);
        Assert.Equal(LastChange, Assert.Single(recorded.Locations).LastChangedCommit);
        Assert.Equal(preview.Locations[0] with { Explanation = location.Explanation }, recorded.Locations[0]);
        Assert.Equal(source.Id, recorded.Locations[0].GitRepositorySourceId);
        Assert.Equal(recorded.Update, (await app.Evidence.RecordUpdateAsync(update, "reviewer", Cancellation)).Update);
        await Assert.ThrowsAsync<DesignerConflictException>(() => app.Evidence.RecordUpdateAsync(update with { Summary = "Altered review." },
            "reviewer", Cancellation));
        DesignerConflictException replayConflict = await Assert.ThrowsAsync<DesignerConflictException>(() =>
            app.Evidence.RecordUpdateAsync(update with { GitRepositorySourceId = Guid.NewGuid(), StepId = Guid.NewGuid(), RequirementId = "REQ-MISSING" },
                "reviewer", Cancellation));
        Assert.Equal("The implementation update ID already has a different request.", replayConflict.Message);
        await Assert.ThrowsAsync<DesignerValidationException>(() =>
            app.Evidence.RecordUpdateAsync(update with { Assessment = (ImplementationAssessment)99 }, "reviewer", Cancellation));
        await Assert.ThrowsAsync<DesignerConflictException>(() => app.Evidence.RecordUpdateAsync(update with { UpdateId = Guid.NewGuid() },
            "reviewer", Cancellation));

        await Assert.ThrowsAsync<DesignerConflictException>(() =>
            app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, source.Id, Cancellation));
        Assert.Empty(app.Catalog.FindRepository(app.RepositoryId, Cancellation)!.HostedRepositories);
        await app.SetOriginAsync("https://github.com/energy/pricing.git");
        app.Git.CheckoutFailure = WorkspaceProviderException.Unavailable("The checkout provider could not answer.");
        DesignerSourceException checkoutFailure = await Assert.ThrowsAsync<DesignerSourceException>(() =>
            app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, source.Id, Cancellation));
        Assert.Same(app.Git.CheckoutFailure, checkoutFailure.InnerException);
        Assert.Empty(app.Catalog.FindRepository(app.RepositoryId, Cancellation)!.HostedRepositories);
        app.Git.CheckoutFailure = null;
        await app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, source.Id, Cancellation);
        await app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, source.Id, Cancellation);
        RepositoryRegistration checkout = app.Catalog.FindRepository(app.RepositoryId, Cancellation)!;
        Assert.Single(checkout.HostedRepositories);
        Assert.Contains(checkout.HostedRepositories, remote => remote.ConnectionId == provider.Id && remote.Identity is { } hosted &&
            hosted.NativeRepositoryId == source.NativeRepositoryId);
        Assert.Equal(Head, (await app.Sources.InspectSourceAsync(s_workspace, source.Id, Main, Cancellation))
            .LatestRecordedScan!.ScannedHeadCommit);

        RequirementDetail latestWording = app.Requirements.EditRequirement(new(s_workspace, "REQ-01", "Record the final price.",
            first.Requirement.DescriptionVersion), Cancellation);
        Assert.Equal(recorded.Update, (await app.Evidence.RecordUpdateAsync(update, "reviewer", Cancellation)).Update);
        await Assert.ThrowsAsync<DesignerConflictException>(() => app.Evidence.RecordUpdateAsync(update with { Summary = "Another summary." },
            "reviewer", Cancellation));
        app.Git.Visible = false;
        ScenarioTrace filtered = await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, "order-acquisition", Cancellation);
        Assert.Equal(2, filtered.Requirements.Length);
        Assert.All(filtered.Requirements, link => Assert.Empty(link.LatestUpdates));
        Assert.False(filtered.EvidenceUnavailable);
        app.Git.Visible = true;
        app.Git.Unavailable = true;
        ScenarioTrace unavailable = await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, "order-acquisition", Cancellation);
        Assert.True(unavailable.EvidenceUnavailable);
        Assert.All(unavailable.Requirements, link => Assert.Empty(link.LatestUpdates));
        app.Git.Unavailable = false;
        app.Queries.Clear();
        ScenarioTrace trace = await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, "order-acquisition", Cancellation);
        Assert.Contains(app.Queries.Predicates("DesignerRequirements"), query => query.Contains(" IN ", StringComparison.Ordinal)
            || query.Contains("\"Id\" =", StringComparison.Ordinal));
        Assert.Contains(app.Queries.Predicates("DesignerGitRepositorySources"), query => query.Contains(" IN ", StringComparison.Ordinal)
            || query.Contains("\"Id\" =", StringComparison.Ordinal));
        Assert.Equal(2, trace.Requirements.Length);
        Assert.Equal("Record the final price.", trace.Requirements.Single(link => link.StepId == unreviewed).Requirement.Description);
        Assert.Empty(trace.Requirements.Single(link => link.StepId == unreviewed).LatestUpdates);
        Assert.True(Assert.Single(trace.Requirements.Single(link => link.StepId == supported).LatestUpdates).EarlierRequirementWording);
        RequirementTrace uses = await app.Traces.ReadRequirementAsync(s_workspace, "req-01", Cancellation);
        Assert.Equal(new[] { supported, unreviewed }, uses.Steps.Select(item => item.Step.Id));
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
        Assert.Equal(2, newer.Update.Sequence);
        Assert.Equal(new[] { newer.Update.Id, recorded.Update.Id }, (await app.Evidence.ReadHistoryAsync(s_workspace, supported,
            "req-01", source.Id, Main, null, Cancellation)).Updates.Select(item => item.Id));
        Assert.Equal(newer.Update.Id, Assert.Single((await app.Traces.ReadRequirementAsync(s_workspace, "req-01",
            Cancellation)).Steps[0].LatestUpdates).Id);
        app.Requirements.UnlinkRequirement(s_workspace, supported, "req-01", Cancellation);
        app.Queries.Clear();
        ScenarioTrace unlinked = await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, "order-acquisition", Cancellation);
        StepRequirementDetail remaining = Assert.Single(unlinked.Requirements);
        Assert.Equal(unreviewed, remaining.StepId);
        Assert.Empty(remaining.LatestUpdates);
        string assessmentRead = Assert.Single(app.Queries.Predicates("DesignerImplementationUpdates"));
        Assert.Contains("DesignerStepRequirements", assessmentRead, StringComparison.Ordinal);
        Assert.Contains("\"UnlinkedAtUtc\" IS NULL", assessmentRead, StringComparison.Ordinal);
        Assert.Single((await app.Traces.ReadRequirementAsync(s_workspace, "req-01", Cancellation)).Steps);
        Assert.Equal(2, (await app.Evidence.ReadHistoryAsync(s_workspace, supported, "req-01", source.Id, Main, null, Cancellation)).Updates.Length);
        StepRequirementLinkReceipt relinked = app.Requirements.LinkRequirement(new(s_workspace, supported, "req-01"), Cancellation);
        Assert.Equal(supported, relinked.StepId);
        Assert.Equal(2, (await app.Traces.ReadRequirementAsync(s_workspace, "req-01", Cancellation)).Steps.Length);
        app.Processes.SaveFlow(new(s_workspace, domain, flow, "Review", null, null, ExpectedVersion: 0,
            Steps: [new(supported, "", "", 0, Retire: true)]), Cancellation);
        Assert.Throws<DesignerConflictException>(() => app.Requirements.LinkRequirement(new(s_workspace, supported, "req-01"), Cancellation));
        ImplementationUpdateDetail retained = await app.Evidence.ReadUpdateAsync(s_workspace, update.UpdateId, Cancellation);
        Assert.Equal("Record the price.", retained.ReviewedRequirementDescription);
        Assert.Equal(recorded.Locations, retained.Locations);
        Assert.Single((await app.Traces.ReadRequirementAsync(s_workspace, "req-01", Cancellation)).Steps);
        app.Git.Owner = "renamed-owner";
        app.Git.RepositoryName = "renamed-pricing";
        GitSourceInspection renamed = await app.Sources.InspectSourceAsync(s_workspace, source.Id, Main, Cancellation);
        Assert.Equal("renamed-pricing", renamed.Source.RepositoryName);
        GitSourceDetail refreshed = await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, renamed.Source.RepositoryLocator), Cancellation);
        Assert.Equal(source.Id, refreshed.Id);
        Assert.Equal("https://github.com/renamed-owner", refreshed.ProviderOrganization);
        await app.SetOriginAsync("https://github.com/renamed-owner/renamed-pricing.git");
        await app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, source.Id, Cancellation);
        await app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, source.Id, Cancellation);
        HostedRepository transferred = Assert.Single(app.Catalog.FindRepository(app.RepositoryId, Cancellation)!.HostedRepositories);
        Assert.Equal("https://github.com/renamed-owner", transferred.Identity!.Organization);
        Assert.Equal("renamed-owner/renamed-pricing", transferred.RepositoryLocator);
        Assert.Equal(source.NativeRepositoryId, transferred.Identity.NativeRepositoryId);

        app.Git.RepositoryId = "99";
        GitSourceDetail different = await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, refreshed.RepositoryLocator), Cancellation);
        await Assert.ThrowsAsync<DesignerConflictException>(() => app.Sources.BindCheckoutAsync(s_workspace, app.RepositoryId, different.Id, Cancellation));
        Assert.Equal(transferred, Assert.Single(app.Catalog.FindRepository(app.RepositoryId, Cancellation)!.HostedRepositories));
        app.Git.RepositoryId = source.NativeRepositoryId;
        Assert.Equal(recorded.Update, (await app.Evidence.RecordUpdateAsync(update, "reviewer", Cancellation)).Update);
        Assert.Equal("renamed-pricing", (await app.Evidence.ReadUpdateAsync(s_workspace, update.UpdateId, Cancellation)).Update.Source.RepositoryName);
        app.Git.Visible = false;
        DesignerNotFoundException hidden = await Assert.ThrowsAsync<DesignerNotFoundException>(() =>
            app.Evidence.ReadUpdateAsync(s_workspace, update.UpdateId, Cancellation));
        DesignerNotFoundException missing = await Assert.ThrowsAsync<DesignerNotFoundException>(() =>
            app.Evidence.ReadUpdateAsync(s_workspace, Guid.NewGuid(), Cancellation));
        Assert.Equal("The implementation update is unavailable.", hidden.Message);
        Assert.Equal(missing.Message, hidden.Message);
        await Assert.ThrowsAsync<DesignerNotFoundException>(() => app.Evidence.RecordUpdateAsync(update, "reviewer", Cancellation));
        app.Git.Unavailable = true;
        await Assert.ThrowsAsync<DesignerSourceException>(() => app.Evidence.ReadUpdateAsync(s_workspace, update.UpdateId, Cancellation));
        app.Git.Unavailable = false;
        Assert.Equal("Record the final price.", Assert.Single(app.Requirements.ListRequirements(s_workspace, Cancellation)).Description);
        Assert.Empty((await app.Sources.ListSourcesAsync(s_workspace, Cancellation)).Sources);
    }

    /// <summary>
    /// Preserves the previous module's domain and concept ownership rules through the new application boundary.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-domain-definitions")]
    public async Task DomainAggregate_PersistsOwnedDefinitions()
    {
        await using Fixture app = await Fixture.CreateAsync(restrictWorkspace: false);
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        ConceptDetail root = app.Definitions.SaveConcept(s_workspace, domain, null, new("Order", "Order placed by a client.", "AggregateRoot", null, "Draft"), Cancellation);
        ConceptDetail member = app.Definitions.CreateMember(s_workspace, domain, root.Id, " quote ", new("Quote", "The order's price.", "ValueObject", null, "Draft"), Cancellation);
        FieldDetail field = app.Definitions.SaveField(s_workspace, domain, member.Id, null, new("Amount", "decimal", true, null), Cancellation);
        Assert.Throws<DesignerValidationException>(() => app.Definitions.SaveConcept(s_workspace, domain, null,
            new("Widget\0A", "Invalid concept name.", "ValueObject", null, "Draft"), Cancellation));
        Assert.Throws<DesignerValidationException>(() => app.Definitions.SaveField(s_workspace, domain, member.Id, null,
            new("Widget\0B", "decimal", true, null), Cancellation));
        DomainModel model = app.Definitions.ReadDomain(s_workspace, domain, Cancellation);
        Assert.Equal(s_workspace, model.Domain.WorkspaceId);
        Assert.Equal(domain, Assert.Single(app.Definitions.ListDomains(s_workspace, Cancellation)).Id);

        Guid otherWorkspace = app.RegisterWorkspace();
        Assert.Empty(app.Definitions.ListDomains(otherWorkspace, Cancellation));
        Assert.Throws<DesignerNotFoundException>(() => app.Definitions.SaveDomain(Guid.Empty, null, DomainInput(), Cancellation));
        Assert.Throws<DesignerNotFoundException>(() => app.Definitions.ReadDomain(otherWorkspace, domain, Cancellation));
        Assert.Throws<DesignerNotFoundException>(() => app.Definitions.SaveDomain(otherWorkspace, domain, DomainInput(), Cancellation));
        Assert.Throws<DesignerNotFoundException>(() => app.Processes.SaveFlow(new(otherWorkspace, domain, Guid.NewGuid(),
            "Foreign context", null, null), Cancellation));
        Assert.Throws<DesignerNotFoundException>(() => app.Processes.SaveScenario(new(otherWorkspace, domain, "foreign", "Foreign context",
            Narrative()), Cancellation));
        Assert.Equal(root.Id, Assert.Single(model.Relationships).SourceId);
        Assert.Equal(member.Id, model.Relationships[0].TargetId);
        Assert.Equal(field, Assert.Single(model.Fields));
        RelationshipDetail quote = model.Relationships[0];
        Assert.Equal("quote", quote.Role);
        Assert.Throws<DesignerConflictException>(() => app.Definitions.SaveRelationship(s_workspace, domain, root.Id, "quote", root.Id,
            "References", null, Cancellation));
        Assert.Throws<DesignerConflictException>(() => app.Definitions.RemoveRelationship(s_workspace, domain, root.Id, " quote ",
            quote.Version + 1, Cancellation));
        Assert.Throws<DesignerConflictException>(() => app.Definitions.RemoveField(s_workspace, domain, member.Id, field.Id,
            field.Version + 1, Cancellation));
        Assert.Equal(model.Relationships, app.Definitions.ReadDomain(s_workspace, domain, Cancellation).Relationships);
        RelationshipDetail replaced = app.Definitions.SaveRelationship(s_workspace, domain, root.Id, " quote ", member.Id, "References",
            quote.Version, Cancellation);
        Assert.Equal(quote.Version + 1, replaced.Version);
        ConceptDetail reclassified = app.Definitions.SaveConcept(s_workspace, domain, member.Id,
            new("Quote", "The order's price.", null, null, "Draft", member.Version), Cancellation);
        Assert.Null(reclassified.Kind);
        Assert.Equal(replaced, Assert.Single(app.Definitions.ReadDomain(s_workspace, domain, Cancellation).Relationships));
        app.Definitions.RemoveField(s_workspace, domain, member.Id, field.Id, field.Version, Cancellation);
        app.Definitions.RemoveRelationship(s_workspace, domain, root.Id, " quote ", replaced.Version, Cancellation);
        DomainModel updated = app.Definitions.ReadDomain(s_workspace, domain, Cancellation);
        Assert.Empty(updated.Fields);
        Assert.Empty(updated.Relationships);
        Assert.Equal(2, updated.Concepts.Length);
        Assert.Throws<DesignerConflictException>(() => app.Definitions.SaveRelationship(s_workspace, domain, root.Id, "quote",
            member.Id, "References", replaced.Version, Cancellation));
        RelationshipDetail recreated = app.Definitions.SaveRelationship(s_workspace, domain, root.Id, "quote",
            member.Id, "References", null, Cancellation);
        Assert.True(recreated.Version > replaced.Version);
        Assert.Throws<DesignerConflictException>(() => app.Definitions.SaveRelationship(s_workspace, domain, root.Id, "quote",
            member.Id, "References", replaced.Version, Cancellation));
        Assert.Equal(recreated, Assert.Single(app.Definitions.ReadDomain(s_workspace, domain, Cancellation).Relationships));
    }

    /// <summary>
    /// Protects version-zero records when a workflow request omits its version.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-scenario-flows")]
    [EpicRequirement("designer-scenario-order")]
    public void WorkflowEdits_RequireAnExplicitVersionAndAcceptZero()
    {
        var flow = Guid.NewGuid();
        VerifyVersion(new ReorderScenarios(s_workspace, "orders", "Quotes", [new("sell", 0)]),
            request => request["order"]![0]!.AsObject(), request => Assert.Equal(0L, Assert.Single(request.Order).ExpectedVersion));
        VerifyVersion(new SetScenarioFlow(s_workspace, "orders", "sell", null, 0),
            request => request, request =>
            {
                Assert.Equal(0L, request.ExpectedVersion);
                Assert.Null(request.ProcessFlowId);
            }, "processFlowId");
        VerifyVersion(new SaveProcessFlow(s_workspace, "orders", flow, "Quote", null, null,
            ChildPositions: [new(Guid.NewGuid(), 0, 0)]), request => request["childPositions"]![0]!.AsObject(),
            request =>
            {
                Assert.Equal(0L, Assert.Single(request.ChildPositions!).ExpectedVersion);
                Assert.Equal(0, Assert.Single(request.ChildPositions!).Position);
            }, "position");

        static void VerifyVersion<T>(T request, Func<JsonObject, JsonObject> versionedPart, Action<T> verify, params string[] otherRequired)
            where T : class
        {
            JsonObject json = JsonSerializer.SerializeToNode(request, ModuleContract.Json)!.AsObject();
            verify(json.Deserialize<T>(ModuleContract.Json)!);

            foreach (string field in otherRequired.Prepend("expectedVersion"))
            {
                JsonObject incomplete = json.DeepClone().AsObject();
                Assert.True(versionedPart(incomplete).Remove(field));
                JsonException error = Assert.Throws<JsonException>(() => incomplete.Deserialize<T>(ModuleContract.Json));
                Assert.Contains(field, error.Message, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>
    /// Keeps child editors current when an unchanged position is part of a parent edit.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-scenario-flows")]
    public async Task ChildPositions_CheckAllVersionsAndAdvanceOnlyMovedChildren()
    {
        await using Fixture app = await Fixture.CreateAsync();
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        var root = Guid.NewGuid();
        var moved = Guid.NewGuid();
        var retained = Guid.NewGuid();
        app.Processes.SaveFlow(new(s_workspace, domain, root, "Root", null, null), Cancellation);
        app.Processes.SaveFlow(new(s_workspace, domain, moved, "Moved", root, 0, ExpectedParentVersion: 0), Cancellation);
        app.Processes.SaveFlow(new(s_workspace, domain, retained, "Retained", root, 1, ExpectedParentVersion: 1), Cancellation);
        var edit = new SaveProcessFlow(s_workspace, domain, root, "Root", null, null, ExpectedVersion: 2,
            ChildPositions: [new(moved, 2, 0), new(retained, 1, 1)]);

        Assert.Throws<DesignerValidationException>(() => app.Processes.SaveFlow(edit with { Steps = [null!] }, Cancellation));
        Assert.Throws<DesignerValidationException>(() => app.Processes.SaveFlow(edit with { ChildPositions = [null!] }, Cancellation));
        Assert.Throws<DesignerConflictException>(() => app.Processes.SaveFlow(edit, Cancellation));
        Assert.Equal(2L, Read(root).StructureVersion);
        ProcessFlowDetail before = Read(moved);
        Assert.Equal(0, before.Position);
        Assert.Equal(0L, before.StructureVersion);

        ProcessFlowResult result = app.Processes.SaveFlow(edit with
        {
            ChildPositions = [new(moved, 2, 0), new(retained, 1, 0)]
        }, Cancellation);
        Assert.Equal(3L, result.Flow.StructureVersion);
        Assert.Equal([1, 2], result.DirectChildPositions);
        ProcessFlowDetail after = Read(moved);
        Assert.Equal(2, after.Position);
        Assert.Equal(1L, after.StructureVersion);
        Assert.Equal(0L, Read(retained).StructureVersion);

        ProcessFlowDetail Read(Guid id) => app.Processes.ReadFlow(s_workspace, domain, id, Cancellation).Flow;
    }

    /// <summary>
    /// Rejects an edit of an earlier version as a conflict and reads the aggregate once for an edit.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-domain-definitions")]
    public async Task DefinitionEdit_RejectsAStaleVersionAndReadsTheAggregateOnce()
    {
        await using Fixture app = await Fixture.CreateAsync();
        DomainDetail domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation);
        ConceptDetail order = app.Definitions.SaveConcept(s_workspace, domain.Id, null,
            new("Order", "Order placed by a client.", "AggregateRoot", null, "Draft"), Cancellation);
        FieldDetail total = app.Definitions.SaveField(s_workspace, domain.Id, order.Id, null, new("Total", "decimal", true, null), Cancellation);
        FieldDetail note = app.Definitions.SaveField(s_workspace, domain.Id, order.Id, null, new("Note", "string", false, null), Cancellation);
        Assert.False(JsonSerializer.Deserialize<FieldInput>("""{"name":"Note","dataType":"string","required":false}""", ModuleContract.Json)!.Required);
        JsonException missing = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<FieldInput>(
            """{"name":"Note","dataType":"string"}""", ModuleContract.Json));
        Assert.Contains("required", missing.Message, StringComparison.Ordinal);

        app.Queries.Clear();
        FieldDetail edited = app.Definitions.SaveField(s_workspace, domain.Id, order.Id, total.Id,
            new("Total", "money", true, null, total.Version), Cancellation);
        Assert.Equal(total.Version + 1, edited.Version);
        Assert.Single(app.Queries.Predicates("DesignerFields"));
        Assert.Single(app.Queries.Predicates("DesignerConceptRelationships"));

        Assert.Throws<DesignerConflictException>(() => app.Definitions.SaveField(s_workspace, domain.Id, order.Id, total.Id,
            new("Total", "decimal", true, null, total.Version), Cancellation));
        Assert.Throws<DesignerConflictException>(() => app.Definitions.SaveConcept(s_workspace, domain.Id, order.Id,
            new("Order", "A stale edit.", "AggregateRoot", null, "Draft", order.Version + 1), Cancellation));
        Assert.Throws<DesignerConflictException>(() => app.Definitions.SaveDomain(s_workspace, domain.Id,
            DomainInput() with { ExpectedVersion = domain.Version + 1 }, Cancellation));
        Assert.Throws<DesignerNotFoundException>(() => app.Definitions.SaveField(s_workspace, domain.Id, order.Id, "FIELD-unknown",
            new("Other", "string", false, null, 0), Cancellation));

        app.Definitions.RemoveField(s_workspace, domain.Id, order.Id, note.Id, note.Version, Cancellation);
        DomainModel model = app.Definitions.ReadDomain(s_workspace, domain.Id, Cancellation);
        Assert.Equal("money", Assert.Single(model.Fields).DataType);
    }

    /// <summary>
    /// Pins the stored scenario narrative so a renamed member cannot orphan retained rows.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-stored-scenario-format")]
    public async Task ScenarioNarrative_IsStoredUnderFrozenNamesAndReadsRetainedRows()
    {
        await using Fixture app = await Fixture.CreateAsync();
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        var narrative = new ScenarioNarrative("Sell energy", new(["Has a client"], ["Prices are known"]),
            new("Sales", "A request arrives", ["Usage"], ["Offer a price"]), ["The client signs"],
            [new("Invalid connection", "The offer stops", "Who repairs it")], [new("Which tariff applies", "The offer")],
            "Chapter 2", new("Orders", "Intake", 1, 0, true), "graph TD");
        app.Processes.SaveScenario(new(s_workspace, domain, "sell", "Sell", narrative), Cancellation);

        const string Stored = """{"BusinessPurpose":"Sell energy","Preconditions":["Has a client"],"Assumptions":["Prices are known"],"Participant":"Sales","Trigger":"A request arrives","InformationUsed":["Usage"],"Actions":["Offer a price"],"SuccessfulOutcome":["The client signs"],"AlternativeOutcomes":[{"Title":"Invalid connection","Outcome":"The offer stops","Unresolved":"Who repairs it"}],"OpenQuestions":[{"Question":"Which tariff applies","Blocks":"The offer"}],"SourceSections":"Chapter 2","ProcessDiagram":"graph TD"}""";
        Assert.Equal(Stored, StoredNarrative(app, "sell"));

        const string Retained = """{ "BusinessPurpose": "Sell energy", "Participant": "Sales", "Trigger": "A request arrives", "Placement": { "Section": "Elsewhere", "Position": 9 }, "Later": true }""";
        StoredNarrative(app, "sell", Retained);
        ScenarioDetail retained = Assert.Single(app.Processes.ListScenarios(s_workspace, domain, Cancellation));
        Assert.Equal("Sales", retained.Narrative.Interaction.Participant);
        Assert.Empty(retained.Narrative.StartingFacts.Preconditions);
        Assert.Empty(retained.Narrative.SuccessfulOutcome);
        Assert.Empty(retained.Narrative.AlternativeOutcomes);
        Assert.Equal("", retained.Narrative.SourceSections);
        Assert.Equal(narrative.Placement, retained.Narrative.Placement);
        Assert.Null(retained.Narrative.ProcessDiagram);

        var root = Guid.NewGuid();
        app.Processes.SaveFlow(new(s_workspace, domain, root, "Root", null, null), Cancellation);
        ScenarioDetail assigned = app.Processes.SetScenarioFlow(new(s_workspace, domain, retained.Id, root, retained.Version), Cancellation);
        Assert.Equal(root, assigned.ProcessFlowId);
        Assert.Equal(retained.Version + 1, assigned.Version);
        Assert.Equal(root, Assert.Single(app.Processes.ListScenarios(s_workspace, domain, Cancellation)).ProcessFlowId);
        Assert.Equal(Retained, StoredNarrative(app, retained.Id));

        ScenarioDetail cleared = app.Processes.SetScenarioFlow(new(s_workspace, domain, assigned.Id, null, assigned.Version), Cancellation);
        Assert.Equal(assigned.Version + 1, cleared.Version);
        Assert.Null(Assert.Single(app.Processes.ListScenarios(s_workspace, domain, Cancellation)).ProcessFlowId);
        Assert.Equal(Retained, StoredNarrative(app, retained.Id));
    }

    /// <summary>
    /// Moves the placement that earlier builds kept in the narrative document to the placement columns.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-stored-scenario-format")]
    public async Task RetainedPlacement_MovesFromTheNarrativeDocumentToItsColumns()
    {
        await using Fixture app = await Fixture.CreateAsync();
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        var placement = new ScenarioPlacement("Orders", "Intake", 1, 0, true);
        foreach (string id in new[] { "sell", "copy", "loose", "plain" })
        {
            app.Processes.SaveScenario(new(s_workspace, domain, id, id, Narrative()), Cancellation);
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

        Assert.Equal("""{"BusinessPurpose":"Sell","Participant":"Sales","Trigger":"A request","ProcessDiagram":"graph TD"}""", StoredNarrative(app, "sell"));
        ScenarioDetail[] moved = app.Processes.ListScenarios(s_workspace, domain, Cancellation);
        Assert.Equal(["sell", "copy", "loose", "plain"], moved.Select(item => item.Id));
        Assert.Equal(placement with { IsGroupOverview = false }, moved[0].Narrative.Placement);
        Assert.Equal(placement with { Position = 1 }, moved[1].Narrative.Placement);
        Assert.Equal(new ScenarioPlacement("", null, int.MaxValue, 0), moved[2].Narrative.Placement);
        Assert.Null(moved[3].Narrative.Placement);
        Assert.All(moved, item => Assert.DoesNotContain("Placement", StoredNarrative(app, item.Id), StringComparison.Ordinal));
    }

    /// <summary>
    /// Keeps the order of a section intact when a scenario is saved into it.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-scenario-order")]
    public async Task SavedScenario_JoinsItsSectionWithoutChangingTheOrderOfTheOthers()
    {
        await using Fixture app = await Fixture.CreateAsync();
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        ScenarioDetail first = Add("first", 0);
        Add("second", 1, "Intake");
        Add("third", 2, "Intake");
        Add("fourth", 3);

        Assert.Throws<DesignerValidationException>(() => Add("reordering", 4, sectionOrder: 0));
        Assert.Throws<DesignerValidationException>(() => Add("taken", 1));
        Assert.Throws<DesignerValidationException>(() => Add("splitting", 4, "Intake"));
        Assert.Throws<DesignerValidationException>(() => app.Processes.SaveScenario(new(s_workspace, domain, first.Id, first.Title,
            first.Narrative with { Placement = first.Narrative.Placement! with { Position = 2 } }, first.Version), Cancellation));
        Assert.Equal(["first", "second", "third", "fourth"], Listed().Select(item => item.Id));
        Assert.All(Listed(), item => Assert.Equal(0L, item.Version));

        ScenarioDetail renamed = app.Processes.SaveScenario(new(s_workspace, domain, first.Id, "Renamed", first.Narrative, first.Version), Cancellation);
        Assert.Equal(first.Narrative.Placement, renamed.Narrative.Placement);
        Add("fifth", 4);
        ScenarioDetail moved = app.Processes.SaveScenario(new(s_workspace, domain, first.Id, "Renamed",
            first.Narrative with { Placement = first.Narrative.Placement! with { Position = 5 } }, renamed.Version), Cancellation);
        Assert.Equal(5, moved.Narrative.Placement!.Position);
        Assert.Equal(["second", "third", "fourth", "fifth", "first"], Listed().Select(item => item.Id));
        Add("elsewhere", 0, section: "Returns", sectionOrder: 1);
        Assert.Equal("elsewhere", Listed()[0].Id);

        ScenarioDetail Add(string id, int position, string? group = null, string section = "Quotes", int sectionOrder = 3) =>
            app.Processes.SaveScenario(new(s_workspace, domain, id, id,
                Narrative() with { Placement = new(section, group, sectionOrder, position) }), Cancellation);

        ScenarioDetail[] Listed() => app.Processes.ListScenarios(s_workspace, domain, Cancellation);
    }

    /// <summary>
    /// Pins the fingerprint layout that decides whether a repeated update ID is the same request.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-update-replay")]
    public void UpdateFingerprint_KeepsItsFrozenLayoutAndLeavesOutThePreview()
    {
        var request = new RecordImplementationUpdate(new("10000000-0000-0000-0000-000000000010"), new("20000000-0000-0000-0000-000000000020"),
            "REQ-01", new("30000000-0000-0000-0000-000000000030"), Main, Head, "requirement-version", "step-version", null,
            new("40000000-0000-0000-0000-000000000040"), ImplementationAssessment.Partial, "Stores the quote.", "No audit trail.",
            [new("src/Pricing.cs", 1, 2, "Writes the quote."), new("app.zip", 3, 4, "Reads it.", "src/App.yaml")], Guid.NewGuid());

        const string Layout = """{"Version":1,"WorkspaceId":"10000000-0000-0000-0000-000000000010","StepId":"20000000-0000-0000-0000-000000000020","RequirementId":"REQ-01","GitRepositorySourceId":"30000000-0000-0000-0000-000000000030","RefName":"refs/heads/main","ScannedHeadCommit":"2222222222222222222222222222222222222222","ExpectedRequirementVersion":"requirement-version","ExpectedStepVersion":"step-version","ExpectedLatestUpdateId":null,"UpdateId":"40000000-0000-0000-0000-000000000040","Assessment":"Partial","Summary":"Stores the quote.","Gaps":"No audit trail.","Locations":[{"RelativePath":"src/Pricing.cs","ArchiveEntryPath":null,"StartLine":1,"EndLine":2,"Explanation":"Writes the quote."},{"RelativePath":"app.zip","ArchiveEntryPath":"src/App.yaml","StartLine":3,"EndLine":4,"Explanation":"Reads it."}],"Actor":"reviewer"}""";
        string fingerprint = ImplementationUpdateFingerprint.Of(request, "reviewer");

        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Layout))), fingerprint);
        Assert.Equal(fingerprint, ImplementationUpdateFingerprint.Of(request with { PreviewId = null }, "reviewer"));
        Assert.NotEqual(fingerprint, ImplementationUpdateFingerprint.Of(request with { Summary = "Another summary." }, "reviewer"));
        Assert.NotEqual(fingerprint, ImplementationUpdateFingerprint.Of(request, "another reviewer"));
    }

    /// <summary>
    /// Requires an explicit assessment name on the wire, including for the default enum value.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-update-replay")]
    public void Assessment_TravelsAsItsName()
    {
        Assert.Equal("""{"assessment":"NoImplementationFound"}""",
            JsonSerializer.Serialize(new { assessment = ImplementationAssessment.NoImplementationFound }, Epic.Mcp.ModuleContract.Json));
        Assert.Equal(ImplementationAssessment.Partial,
            JsonSerializer.Deserialize<ImplementationAssessment>("\"Partial\"", Epic.Mcp.ModuleContract.Json));

        var request = new RecordImplementationUpdate(s_workspace, Guid.NewGuid(), "REQ-01", Guid.NewGuid(), Main, Head, "requirement", "step",
            null, Guid.NewGuid(), ImplementationAssessment.Implemented, "Stores a quote.", null, [new("src/Pricing.cs", 1, 2, "Saves it.")]);
        JsonObject json = JsonSerializer.SerializeToNode(request, Epic.Mcp.ModuleContract.Json)!.AsObject();
        Assert.Equal(ImplementationAssessment.Implemented,
            json.Deserialize<RecordImplementationUpdate>(Epic.Mcp.ModuleContract.Json)!.Assessment);
        Assert.True(json.Remove("assessment"));
        Assert.Throws<JsonException>(() => json.Deserialize<RecordImplementationUpdate>(Epic.Mcp.ModuleContract.Json));
    }

    /// <summary>
    /// Identifies a missing concept when the MCP caller supplies an explicit null source.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-domain-definitions")]
    public async Task MemberCreate_RejectsAnExplicitlyNullSource()
    {
        await using Fixture app = await Fixture.CreateAsync();
        DomainDetail domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation);

        CallToolResult result = await RegisteredTools.InvokeAsync(new DesignerModule(), services =>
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

        Assert.True(result.IsError);
        Assert.Equal("Concept not found in this domain.", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Equal("Rejected", result.StructuredContent!.Value.GetProperty("writeOutcome").GetString());
        Assert.Empty(app.Definitions.ReadDomain(s_workspace, domain.Id, Cancellation).Concepts);
    }

    /// <summary>
    /// Gives clients a confirmation hint when a Designer definition tool replaces or removes retained data.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-tool-annotations")]
    public void DefinitionTools_AdvertiseWhichOperationsCanDestroyRetainedData()
    {
        var registrations = new ServiceCollection();
        registrations.AddLogging();
        new DesignerModule().ConfigureMcp(registrations.AddMcpServer());
        using ServiceProvider services = registrations.BuildServiceProvider();
        McpServerOptions options = services.GetRequiredService<IOptions<McpServerOptions>>().Value;

        string[] destructive = options.ToolCollection!.Select(tool => tool.ProtocolTool)
            .Where(tool => tool.Annotations?.DestructiveHint == true
                && (DesignerDefinitionTools.Features.Any(feature => feature.Name == tool.Name)
                    || DesignerRequirementTools.Features.Any(feature => feature.Name == tool.Name)))
            .Select(tool => tool.Name)
            .Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(["designer_concept_save", "designer_domain_save", "designer_field_remove", "designer_field_save",
            "designer_relationship_remove", "designer_relationship_save", "designer_requirement_edit", "designer_requirement_unlink"], destructive);
    }

    /// <summary>
    /// Gives both discovery operations the same rejected outcome when the Workspace database cannot be read.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-workspace-discovery")]
    public async Task Discovery_ReportsUnavailableWorkspaceStorage()
    {
        using var directory = new TemporaryDirectory();
        string databasePath = Path.Combine(directory.Path, "unavailable.db");

        CallToolResult[] failures =
        [
            await Call("designer_workspace_list", new { }),
            await Call("designer_domain_list", new { workspaceId = s_workspace })
        ];
        Assert.All(failures, result =>
        {
            Assert.True(result.IsError);
            Assert.Equal("MOD101: Workspace storage is temporarily unavailable.",
                Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
            Assert.Equal("Rejected", result.StructuredContent!.Value.GetProperty("writeOutcome").GetString());
        });

        Task<CallToolResult> Call(string name, object arguments) =>
            RegisteredTools.InvokeAsync(new DesignerModule(), services =>
            {
                services.AddSingleton<ICapabilityAuthorization>(new CapabilityAuthorization(null));
                services.AddWorkspacePersistence(databasePath, WorkspaceAccess.Only(s_workspace));
                DesignerModule.ConfigureServices(services, databasePath);
            }, name, arguments, Cancellation);
    }

    /// <summary>
    /// Proves key composition survives a Workspace table rename without exposing either module's rows.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-typed-deployment")]
    public void DeploymentOwnership_SurvivesAWorkspaceTableRename()
    {
        var model = new ModelBuilder();
        WorkspaceDataModel.Configure(model);
        DesignerDataModel.Configure(model);
        IMutableEntityType workspace = Assert.Single(model.Model.GetEntityTypes(), type => type.GetTableName() == "Workspaces");
        workspace.SetTableName("InstallationWorkspaces");

        DesignerDataModel.ConfigureOwnership(model, WorkspaceDataModel.WorkspaceKey, WorkspaceDataModel.ProviderConnectionKey);

        IMutableEntityType domain = Assert.Single(model.Model.GetEntityTypes(), type => type.GetTableName() == "DesignerDomains");
        Assert.Contains(domain.GetForeignKeys(), key => key.PrincipalEntityType == workspace
            && key.Properties.Single().Name == "WorkspaceId" && key.DeleteBehavior == DeleteBehavior.Restrict);
        foreach (string table in new[] { "DesignerProcessFlows", "DesignerScenarios" })
        {
            IMutableEntityType workflow = Assert.Single(model.Model.GetEntityTypes(), type => type.GetTableName() == table);
            Assert.Contains(workflow.GetForeignKeys(), key => key.PrincipalEntityType == domain
                && key.Properties.Select(property => property.Name).SequenceEqual(["WorkspaceId", "DomainId"]));
        }
    }

    /// <summary>
    /// Keeps linked references in their opaque identifier order even when metadata is hidden.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-work-item-references")]
    public async Task WorkItemReferences_SortByReferenceIdWithOrWithoutProviderDetails()
    {
        await using Fixture app = await Fixture.CreateAsync();
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        var flow = Guid.NewGuid();
        var step = Guid.NewGuid();
        app.Processes.SaveScenario(new(s_workspace, domain, "sort", "Order", Narrative(), NewProcessFlowId: flow), Cancellation);
        app.Processes.SaveFlow(new(s_workspace, domain, flow, "Order", null, null, ExpectedVersion: 0,
            Steps: [new(step, "Read", "Read the order", 0)]), Cancellation);
        app.Requirements.LinkRequirement(new(s_workspace, step, "REQ-SORT", "Retain link order."), Cancellation);
        DesignerProvider provider = app.Sources.RegisterProvider(
            new(s_workspace, "AzureDevOps", new("https://dev.azure.com/approved")), Cancellation);
        var ids = new List<Guid>();
        foreach (string locator in new[] { "40", "10", "20", "30", "5" })
        {
            WorkItemLinkDetail scenario = await app.WorkItems.LinkScenarioAsync(s_workspace, domain, "sort", provider.Id, locator, Cancellation);
            await app.WorkItems.LinkRequirementAsync(s_workspace, "REQ-SORT", provider.Id, locator, Cancellation);
            ids.Add(scenario.ReferenceId);
        }

        Guid[] expected = ids.Order().ToArray();
        foreach (bool hidden in new[] { false, true })
        {
            app.Boards.Denied = hidden;
            WorkItemLinks scenario = await app.WorkItems.ReadScenarioAsync(s_workspace, domain, "sort", Cancellation);
            Assert.Equal(expected, scenario.References.Select(link => link.ReferenceId));
            Assert.Equal(expected, (await app.Traces.ReadRequirementAsync(s_workspace, "REQ-SORT", Cancellation)).WorkItems.Select(link => link.ReferenceId));
        }
    }

    /// <summary>
    /// Shares one provider identity across owners while retaining links through provider denial.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-work-item-references")]
    public async Task WorkItemReferences_DeduplicateAcrossOwnersAndKeepUnavailableLinksEditable()
    {
        await using Fixture app = await Fixture.CreateAsync();
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        var flow = Guid.NewGuid();
        var step = Guid.NewGuid();
        app.Processes.SaveScenario(new(s_workspace, domain, "acquire", "Acquire order", Narrative(), NewProcessFlowId: flow), Cancellation);
        app.Processes.SaveFlow(new(s_workspace, domain, flow, "Acquire", null, null, ExpectedVersion: 0,
            Steps: [new(step, "Quote", "Confirm quote", 0)]), Cancellation);
        app.Requirements.LinkRequirement(new(s_workspace, step, "REQ-01", "Preserve price."), Cancellation);
        app.Requirements.LinkRequirement(new(s_workspace, step, "REQ-02", "Preserve quantity."), Cancellation);

        DesignerProvider provider = app.Sources.RegisterProvider(
            new(s_workspace, "AzureDevOps", new("https://dev.azure.com/approved")), Cancellation);
        Assert.Equal(provider.Id, Assert.Single(app.WorkItems.ListProviders(s_workspace, Cancellation)).Id);
        await Assert.ThrowsAsync<DesignerNotFoundException>(() =>
            app.WorkItems.LinkScenarioAsync(s_workspace, domain, "missing", provider.Id, "42", Cancellation));
        await Assert.ThrowsAsync<DesignerNotFoundException>(() =>
            app.WorkItems.LinkRequirementAsync(Guid.NewGuid(), "REQ-01", provider.Id, "42", Cancellation));
        await Assert.ThrowsAsync<DesignerNotFoundException>(() =>
            app.WorkItems.LinkRequirementAsync(s_workspace, "REQ-01", Guid.NewGuid(), "42", Cancellation));

        WorkItemLinkDetail[] links = await Task.WhenAll(
            Task.Run(() => app.WorkItems.LinkScenarioAsync(s_workspace, domain, "acquire", provider.Id, "42", Cancellation), Cancellation),
            Task.Run(() => app.WorkItems.LinkRequirementAsync(s_workspace, "req-01", provider.Id, "42", Cancellation), Cancellation),
            Task.Run(() => app.WorkItems.LinkRequirementAsync(s_workspace, "REQ-02", provider.Id, "42", Cancellation), Cancellation));
        Guid referenceId = links[0].ReferenceId;
        Assert.All(links, link =>
        {
            Assert.Equal(referenceId, link.ReferenceId);
            Assert.Equal("approved", link.Item?.Organization);
        });

        DesignerProvider other = app.Sources.RegisterProvider(
            new(s_workspace, "AzureDevOps", new("https://dev.azure.com/another")), Cancellation);
        WorkItemLinkDetail sameNumber = await app.WorkItems.LinkScenarioAsync(s_workspace, domain, "acquire", other.Id, "42", Cancellation);
        Assert.NotEqual(referenceId, sameNumber.ReferenceId);
        WorkItemLinks scoped = await app.WorkItems.ReadScenarioAsync(s_workspace, domain, "acquire", Cancellation);
        Assert.Equal(["another", "approved"], scoped.References.Select(link => link.Item?.Organization).Order(StringComparer.Ordinal));
        app.WorkItems.UnlinkScenario(s_workspace, domain, "acquire", sameNumber.ReferenceId, Cancellation);
        Assert.Equal(referenceId, Assert.Single((await app.WorkItems.ReadScenarioAsync(s_workspace, domain, "acquire", Cancellation)).References).ReferenceId);

        app.Boards.Title = "Current board title";
        ScenarioTrace trace = await app.Traces.ReadScenarioTraceAsync(s_workspace, domain, "acquire", Cancellation);
        Assert.Equal(2, trace.RequirementWorkItems.Count);
        Assert.All(trace.RequirementWorkItems.Values, items =>
            Assert.Equal(app.Boards.Title, Assert.Single(items).Item?.Title));
        Assert.Equal("Original board title", Assert.Single(app.StoredRequirementWorkItems()).Reference.Title);
        WorkItemLinkDetail duplicate = await app.WorkItems.LinkRequirementAsync(s_workspace, "REQ-01", provider.Id, "42", Cancellation);
        Assert.Equal(referenceId, duplicate.ReferenceId);
        Assert.Equal(app.Boards.Title, Assert.Single(app.StoredRequirementWorkItems()).Reference.Title);

        app.Boards.Denied = true;
        WorkItemLinkDetail hidden = Assert.Single((await app.WorkItems.ReadScenarioAsync(s_workspace, domain, "acquire", Cancellation)).References);
        Assert.Null(hidden.Item);
        Assert.Equal(referenceId, hidden.ReferenceId);
        Assert.Null(Assert.Single((await app.Traces.ReadRequirementAsync(s_workspace, "req-01", Cancellation)).WorkItems).Item);
        app.WorkItems.UnlinkScenario(s_workspace, domain, "acquire", hidden.ReferenceId, Cancellation);
        app.WorkItems.UnlinkScenario(s_workspace, domain, "acquire", hidden.ReferenceId, Cancellation);
        Assert.Empty((await app.WorkItems.ReadScenarioAsync(s_workspace, domain, "acquire", Cancellation)).References);

        app.Boards.Denied = false;
        Assert.Equal(referenceId, Assert.Single((await app.Traces.ReadRequirementAsync(s_workspace, "req-02", Cancellation)).WorkItems).ReferenceId);
        app.WorkItems.UnlinkRequirement(s_workspace, "REQ-01", referenceId, Cancellation);
        Assert.Empty((await app.Traces.ReadRequirementAsync(s_workspace, "req-01", Cancellation)).WorkItems);
        Assert.Equal(referenceId, Assert.Single((await app.Traces.ReadRequirementAsync(s_workspace, "req-02", Cancellation)).WorkItems).ReferenceId);
    }

    /// <summary>
    /// Verifies the placement upgrade preserves existing scenario rows and gives unnamed sections the order used by authoring.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-placement-upgrade")]
    public async Task PlacementUpgrade_PreservesExistingColumnsAndUsesAuthoringOrder()
    {
        const string previousMigration = "20261129120347_CreateDesignerSchema";
        const string named = """{"Placement":{"Section":"Orders","Group":" Intake ","SectionOrder":1,"Position":2,"IsGroupOverview":true}}""";
        const string unnamed = """{"Placement":{"Group":"Intake","Position":5,"IsGroupOverview":true}}""";
        const string empty = """{"Placement":{"Section":"","SectionOrder":2,"Position":6}}""";
        const string duplicate = """{"Placement":{"Section":" Orders ","Group":"Intake","SectionOrder":1,"Position":7,"IsGroupOverview":true}}""";
        const string blankGroup = """{"Placement":{"Section":"Orders","Group":" \t\u00a0","SectionOrder":1,"Position":8,"IsGroupOverview":true}}""";
        const string nonBoolean = """{"Placement":{"Section":"Orders","Group":"New","SectionOrder":1,"Position":9,"IsGroupOverview":2}}""";
        using var directory = new TemporaryDirectory();
        string path = Path.Combine(directory.Path, "designer-upgrade.db");
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;
        string workspace = Guid.NewGuid().ToString("D");

        await using (EpicDbContext previous = EpicDbContextFactory.Create(path))
        {
            string[] migrations = [.. previous.Database.GetMigrations()];
            IMigrator migrator = previous.GetService<IMigrator>();
            await migrator.MigrateAsync(migrations[0], cancellationToken);
            await previous.Database.OpenConnectionAsync(cancellationToken);
            await EpicDatabaseMigrator.ApplyReviewsUtcUpgradeAsync(
                previous, migrations, Array.IndexOf(migrations, _20261119120319_StoreReviewTimesInUtc.Id), cancellationToken);
            await migrator.MigrateAsync(previousMigration, cancellationToken);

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
        Assert.Equal(current.Database.GetMigrations(), await current.Database.GetAppliedMigrationsAsync(cancellationToken));
        string[] retained = [.. await current.Database.SqlQueryRaw<string>("""
            SELECT json_array(Id, Section, SectionGroup, SectionOrder, Position, IsGroupOverview, ExtraValue, json_type(Narrative, '$.Placement')) AS Value
            FROM DesignerScenarios
            ORDER BY COALESCE(SectionOrder, 2147483647), COALESCE(Position, 2147483647)
            """).ToListAsync(cancellationToken)];
        Assert.Equal(
            [
                """["named","Orders","Intake",1,2,1,"keep named",null]""",
                """["z-duplicate","Orders","Intake",1,7,0,"keep duplicate",null]""",
                """["blank","Orders",null,1,8,0,"keep blank",null]""",
                """["numeric","Orders","New",1,9,0,"keep numeric",null]""",
                """["unnamed","",null,2147483647,5,0,"keep unnamed",null]""",
                """["empty","",null,2147483647,6,0,"keep empty",null]""",
                """["unfiled",null,null,null,null,0,"keep unfiled",null]""",
            ],
            retained);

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
            SqliteException error = await Assert.ThrowsAsync<SqliteException>(() =>
                current.Database.ExecuteSqlRawAsync(invalid, cancellationToken));
            Assert.Contains("CK_DesignerScenarios_Placement", error.Message, StringComparison.Ordinal);
        }

        SqliteException duplicateError = await Assert.ThrowsAsync<SqliteException>(() => current.Database.ExecuteSqlRawAsync(
            "UPDATE DesignerScenarios SET IsGroupOverview = 1 WHERE Id = 'z-duplicate';", cancellationToken));
        Assert.Contains("UNIQUE constraint failed", duplicateError.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Lets the client tell a rejected write from a write whose commit needs verification.
    /// </summary>
    [Theory]
    [InlineData("read", "MOD101", "Rejected")]
    [InlineData("save", "MOD101", "Rejected")]
    [InlineData("commit", "MOD102", "Unknown")]
    [EpicRequirement("designer-hosted-write-outcomes")]
    public async Task HostedProviderWrite_ReportsTheStorageFailurePhase(string phase, string code, string outcome)
    {
        await using Fixture app = await Fixture.CreateAsync();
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

        CallToolResult result = await DesignerToolPolicy.Run(new Epic.Mcp.Host.CapabilityAuthorization(null), [],
            () => app.Sources.RegisterProvider(new(s_workspace, "github", new("https://github.com")), Cancellation));

        Assert.True(result.IsError);
        Assert.StartsWith(code, Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text, StringComparison.Ordinal);
        Assert.Equal(outcome, result.StructuredContent!.Value.GetProperty("writeOutcome").GetString());
        using var readback = new SqliteConnection(EpicDatabase.ConnectionString(app.DatabasePath));
        readback.Open();
        using SqliteCommand count = readback.CreateCommand();
        count.CommandText = "SELECT count(*) FROM ProviderConnections;";
        Assert.Equal(0L, count.ExecuteScalar());
    }

    /// <summary>
    /// Keeps the opaque links editable when a single deadline expires for the whole metadata batch.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-work-item-references")]
    public async Task WorkItemHydration_StopsAtTheSharedDeadlineAndKeepsEveryReference()
    {
        var clock = new HydrationClock();
        await using Fixture app = await Fixture.CreateAsync(clock: clock);
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        app.Processes.SaveScenario(new(s_workspace, domain, "acquire", "Acquire order", Narrative()), Cancellation);
        DesignerProvider provider = app.Sources.RegisterProvider(new(s_workspace, "AzureDevOps", new("https://dev.azure.com/approved")), Cancellation);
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
        WorkItemLinks links = await result;
        Assert.Equal(4, requests);
        Assert.Equal(retained.Order(), links.References.Select(item => item.ReferenceId).Order());
        Assert.All(links.References, item => Assert.Null(item.Item));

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
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        app.WorkItems.UnlinkScenario(s_workspace, domain, "acquire", retained[0], Cancellation);
        app.Boards.WaitForMetadata = null;
        Assert.DoesNotContain((await app.WorkItems.ReadScenarioAsync(s_workspace, domain, "acquire", Cancellation)).References,
            item => item.ReferenceId == retained[0]);
    }

    /// <summary>
    /// Requires the same entry as the preview and retains it through an independent read.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-archive-evidence")]
    public async Task ArchiveEvidence_RejectsChangedEntriesAndRetainsTheVerifiedEntry()
    {
        await using Fixture app = await Fixture.CreateAsync();
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        var flow = Guid.NewGuid();
        var step = Guid.NewGuid();
        ProcessFlowResult process = app.Processes.SaveFlow(new(s_workspace, domain, flow, "Acquire", null, null,
            Steps: [new(step, "Quote", "Confirm quote", 0)]), Cancellation);
        StepRequirementLinkReceipt link = app.Requirements.LinkRequirement(new(s_workspace, step, "REQ-01", "Preserve price."), Cancellation);
        DesignerProvider provider = app.Sources.RegisterProvider(new(s_workspace, "github", new("https://github.com")), Cancellation);
        GitSourceDetail source = await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, "energy/pricing"), Cancellation);
        var location = new CodeLocationInput("canvas/Page.msapp", 1, 2, "Validates the field.", "Src/Page.pa.yaml");
        GitInspectionEvidence preview = await app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head,
            [new(location.RelativePath, location.StartLine, location.EndLine, location.ArchiveEntryPath)]), Cancellation);
        var request = new RecordImplementationUpdate(s_workspace, step, "REQ-01", source.Id, Main, Head,
            link.Requirement.DescriptionVersion, process.Steps[0].DescriptionVersion, null, Guid.NewGuid(),
            ImplementationAssessment.Implemented, "Validates the field.", null, [location], preview.PreviewId);

        await Assert.ThrowsAsync<DesignerConflictException>(() => app.Evidence.RecordUpdateAsync(request with
        { Locations = [location with { ArchiveEntryPath = "Src/Other.pa.yaml" }] }, "reviewer", Cancellation));
        await Assert.ThrowsAsync<DesignerValidationException>(() => app.Evidence.RecordUpdateAsync(request with
        { Locations = [location with { ArchiveEntryPath = "../Page.pa.yaml" }] }, "reviewer", Cancellation));

        CodeLocationInput second = location with { ArchiveEntryPath = "Src/Other.pa.yaml" };
        CodeLocationInput plain = location with { RelativePath = "src/Quote.cs", ArchiveEntryPath = null };
        await Assert.ThrowsAsync<DesignerValidationException>(() => app.Evidence.RecordUpdateAsync(request with
        { Locations = [location, location] }, "reviewer", Cancellation));
        await Assert.ThrowsAsync<DesignerValidationException>(() => app.Evidence.RecordUpdateAsync(request with
        { Locations = [plain, plain] }, "reviewer", Cancellation));

        GitInspectionEvidence combined = await app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head, [
            new(location.RelativePath, 1, 2, location.ArchiveEntryPath), new(second.RelativePath, 1, 2, second.ArchiveEntryPath),
            new(plain.RelativePath, 1, 2)]), Cancellation);
        await app.Evidence.RecordUpdateAsync(request with { Locations = [location, second, plain], PreviewId = combined.PreviewId },
            "reviewer", Cancellation);
        CodeLocationDetail[] locations = (await app.Evidence.ReadUpdateAsync(s_workspace, request.UpdateId, Cancellation)).Locations;
        Assert.Equal([location.ArchiveEntryPath, second.ArchiveEntryPath, null], locations.Select(item => item.ArchiveEntryPath));
        CodeLocationDetail stored = locations[0];
        Assert.Equal(location.ArchiveEntryPath, stored.ArchiveEntryPath);
        Assert.Equal(location.RelativePath, stored.RelativePath);
        Assert.Equal(LastChange, stored.LastChangedCommit);
    }

    /// <summary>
    /// Stops a cancelled inspection even when the reader completes its capture.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task Inspection_DoesNotReturnAPreviewAfterCancellation()
    {
        await using Fixture app = await Fixture.CreateAsync();
        DesignerProvider provider = app.Sources.RegisterProvider(new(s_workspace, "github", new("https://github.com")), Cancellation);
        GitSourceDetail source = await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, "energy/pricing"), Cancellation);
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Cancellation);
        app.Git.BeforeReturningLocations = caller.Cancel;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head, [new("src/Pricing.cs", 1, 2)]), caller.Token));
        Assert.Equal(1, app.Git.Captures);
    }

    /// <summary>
    /// Refuses an inspection that selects more ranges or longer ranges than one read may capture.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-bounded-provider-reads")]
    public async Task Inspection_RejectsTooManyOrTooLongRangesBeforeReadingTheProvider()
    {
        await using Fixture app = await Fixture.CreateAsync();
        DesignerProvider provider = app.Sources.RegisterProvider(new(s_workspace, "github", new("https://github.com")), Cancellation);
        GitSourceDetail source = await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, "energy/pricing"), Cancellation);
        CodeRange[] ranges = Enumerable.Range(1, 51).Select(line => new CodeRange("src/Pricing.cs", line, line)).ToArray();

        await Assert.ThrowsAsync<DesignerValidationException>(() =>
            app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head, ranges), Cancellation));
        await Assert.ThrowsAsync<DesignerValidationException>(() =>
            app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head, [new("src/Pricing.cs", 1, 1001)]), Cancellation));
        await Assert.ThrowsAsync<DesignerValidationException>(() =>
            app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head, []), Cancellation));
        Assert.Equal(0, app.Git.Captures);

        GitInspectionEvidence allowed = await app.Evidence.InspectCodeAsync(new(s_workspace, source.Id, Main, Head,
            [.. ranges[..49], new("src/Pricing.cs", 100, 1099)]), Cancellation);
        Assert.Equal(50, allowed.Locations.Length);
        Assert.Equal(1, app.Git.Captures);
    }

    /// <summary>
    /// Persists sidebar positions as one versioned section edit and preserves grouping and authored content.
    /// </summary>
    [Fact]
    [EpicRequirement("designer-scenario-order")]
    [EpicRequirement("designer-stored-scenario-format")]
    public async Task ReorderScenarios_RejectsStaleAndSplitOrdersAndPreservesUnfiledScenarios()
    {
        await using Fixture app = await Fixture.CreateAsync();
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        var flow = Guid.NewGuid();
        ScenarioDetail first = Add("select", 0, root: flow);
        ScenarioDetail groupFirst = Add("prepare", 1, "Normalization", isGroupOverview: true);
        ScenarioDetail groupLast = Add("normalize", 2, "Normalization");
        ScenarioDetail last = Add("show", 3);
        ScenarioDetail outside = Add("other", 0, section: "Another section");
        ScenarioOrderItem[] original = MakeOrder(first, groupFirst, groupLast, last);
        Assert.Throws<DesignerConflictException>(() => Add("duplicate-overview", 4, "Normalization", isGroupOverview: true));
        Assert.Throws<DesignerValidationException>(() => Add("ungrouped-overview", 4, isGroupOverview: true));

        Assert.Throws<DesignerValidationException>(() => Reorder("Quotes", MakeOrder(last, groupFirst, first, groupLast)));
        Assert.Throws<DesignerConflictException>(() => Reorder("Quotes", MakeOrder(first, groupFirst, groupLast, outside)));
        Assert.Throws<DesignerConflictException>(() => Reorder("Quotes", original[..^1]));
        Assert.Throws<DesignerConflictException>(() => Reorder("Quotes", MakeOrder(last, groupFirst, first, first)));

        const string Retained = """{ "BusinessPurpose": "Acquire an order", "ProcessDiagram": "flowchart TD\nA --> B", "Later": { "kept": true } }""";
        StoredNarrative(app, first.Id, Retained);
        using (var connection = new SqliteConnection(EpicDatabase.ConnectionString(app.DatabasePath)))
        {
            connection.Open();
            using SqliteCommand command = connection.CreateCommand();
            command.CommandText = "UPDATE DesignerScenarios SET SectionOrder = CASE Id WHEN 'other' THEN 2147483647 ELSE 5 END WHERE Id IN ('other', 'select');";
            Assert.Equal(2, command.ExecuteNonQuery());
        }

        ScenarioDetail rankRepair = Reorder("Quotes", original)[0];
        Assert.Equal(0, rankRepair.Narrative.Placement!.Position);
        Assert.Equal(0, rankRepair.Narrative.Placement.SectionOrder);
        Assert.Equal(1L, rankRepair.Version);
        Assert.Equal(rankRepair, app.Processes.ListScenarios(s_workspace, domain, Cancellation).Single(item => item.Id == first.Id));
        first = rankRepair;
        ScenarioDetail[] reordered = Reorder("Quotes", MakeOrder(last, groupLast, groupFirst, first));
        Assert.Equal(new[] { last.Id, groupLast.Id, groupFirst.Id, first.Id }, reordered.Select(item => item.Id));
        Assert.Equal(new[] { 0, 1, 2, 3 }, reordered.Select(item => item.Narrative.Placement!.Position));
        Assert.Equal(new long[] { 1, 1, 1, 2 }, reordered.Select(item => item.Version));
        Assert.Equal("Normalization", reordered[1].Narrative.Placement!.Group);
        Assert.True(reordered[2].Narrative.Placement!.IsGroupOverview);
        Assert.Equal(flow, reordered[^1].ProcessFlowId);
        Assert.Equal(first.Narrative.BusinessPurpose, reordered[^1].Narrative.BusinessPurpose);
        Assert.Equal(first.Narrative.ProcessDiagram, reordered[^1].Narrative.ProcessDiagram);
        Assert.Equal(Retained, StoredNarrative(app, first.Id));
        Assert.Throws<DesignerConflictException>(() => Reorder("Quotes", original));
        Assert.Equal(reordered.Select(item => item.Version), Reorder("Quotes", MakeOrder(reordered)).Select(item => item.Version));
        ScenarioDetail[] after = app.Processes.ListScenarios(s_workspace, domain, Cancellation);
        Assert.Equal(outside.Version, Assert.Single(after, item => item.Id == outside.Id).Version);
        Assert.Equal(reordered.Select(item => item.Id), after.Where(item => item.Narrative.Placement?.Section == "Quotes").Select(item => item.Id));

        ScenarioDetail unfiled = app.Processes.SaveScenario(new(s_workspace, domain, "unfiled", "Unfiled", Narrative()), Cancellation);
        ScenarioDetail legacy = app.Processes.SaveScenario(new(s_workspace, domain, "legacy", "Legacy", Narrative()), Cancellation);
        ScenarioDetail[] unfiledOrder = Reorder("", MakeOrder(unfiled, legacy));
        Assert.All(unfiledOrder, item => Assert.Equal("", item.Narrative.Placement!.Section));
        Assert.Equal(reordered.Select(item => item.Id).Append(outside.Id).Concat(unfiledOrder.Select(item => item.Id)),
            app.Processes.ListScenarios(s_workspace, domain, Cancellation).Select(item => item.Id));
        ScenarioDetail edited = app.Processes.SaveScenario(new(s_workspace, domain, unfiled.Id, "Renamed",
            unfiledOrder[0].Narrative, unfiledOrder[0].Version), Cancellation);
        Assert.Equal(0, edited.Narrative.Placement!.Position);

        ScenarioDetail Add(string id, int position, string? group = null, Guid? root = null, string section = "Quotes",
            bool isGroupOverview = false) => app.Processes.SaveScenario(new(s_workspace, domain, id, id,
                Narrative() with { Placement = new(section, group, 0, position, isGroupOverview), ProcessDiagram = "flowchart TD\nA --> B" },
                NewProcessFlowId: root), Cancellation);

        ScenarioDetail[] Reorder(string section, ScenarioOrderItem[] order) =>
            app.Processes.ReorderScenarios(new(s_workspace, domain, section, order), Cancellation);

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

    private static async Task<RecordImplementationUpdate> PrepareAssessmentAsync(Fixture app)
    {
        string domain = app.Definitions.SaveDomain(s_workspace, null, DomainInput(), Cancellation).Id;
        var step = Guid.NewGuid();
        ProcessFlowResult flow = app.Processes.SaveFlow(new(s_workspace, domain, Guid.NewGuid(), "Review", null, null,
            Steps: [new(step, "Quote", "Build quote", 0)]), Cancellation);
        StepRequirementLinkReceipt linked = app.Requirements.LinkRequirement(new(s_workspace, step, "req-01", "Record the price."), Cancellation);
        DesignerProvider provider = app.Sources.RegisterProvider(new(s_workspace, "github", new("https://github.com")), Cancellation);
        GitSourceDetail source = await app.Sources.RegisterSourceAsync(new(s_workspace, provider.Id, "energy/pricing"), Cancellation);
        return new(s_workspace, step, linked.Requirement.Id, source.Id, Main, Head, linked.Requirement.DescriptionVersion,
            Assert.Single(flow.Steps).DescriptionVersion, null, Guid.NewGuid(), ImplementationAssessment.Implemented, "Stores a quote.", null,
            [new("src/Pricing.cs", 1, 2, "Saves it.")]);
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

        public (string RequirementId, WorkItemReference Reference)[] StoredRequirementWorkItems() =>
            services.GetRequiredService<IDesignerStore<IDesignerWorkItemReader, IDesignerWorkItemWriter>>()
                .Read(reader => reader.RequirementWorkItems(s_workspace, ["REQ-01"]), Cancellation);
        public IWorkspaceCatalogQueryService Catalog => services.GetRequiredService<IWorkspaceCatalogQueryService>();
        public GitReader Git => git;
        public DesignerQueryLog Queries => queries;
        public Guid RepositoryId => repositoryId;
        public string DatabasePath => Path.Combine(directory.Path, "designer.db");

        public static async Task<Fixture> CreateAsync(bool restrictWorkspace = true, TimeProvider? clock = null, bool withCheckout = false)
        {
            var directory = new TemporaryDirectory();
            string file = Path.Combine(directory.Path, "designer.db");
            string checkout = Path.Combine(directory.Path, "checkout");
            ServiceProvider? provider = null;
            try
            {
                await EpicDatabaseMigrator.ApplyAsync(file, Cancellation);
                await DesignerPersistence.VerifySchemaAsync(file, null, Cancellation);
                var git = new GitReader();
                var services = new ServiceCollection();
                var queries = new DesignerQueryLog();
                services.AddLogging(builder => builder.AddProvider(queries).AddFilter("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Information));
                services.AddWorkspacePersistence(file, restrictWorkspace ? WorkspaceAccess.Only(s_workspace) : WorkspaceAccess.Unrestricted);
                services.AddSingleton(clock ?? TimeProvider.System);
                services.AddSingleton<IHostedGitSourceReader>(git);
                services.AddSingleton<IWorkspaceHostedRepositoryResolver>(git);
                services.AddSingleton<IWorkspaceCheckoutOriginReader, GitOriginQueryService>();
                services.AddSingleton<IWorkspaceHostedCheckoutBinding, WorkspaceHostedCheckoutBinding>();
                services.AddSingleton<BoardProvider>();
                services.AddSingleton<IWorkspaceWorkItemProvider>(sp => sp.GetRequiredService<BoardProvider>());
                DesignerModule.ConfigureServices(services, file);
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

                Assert.True(provider.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace, paths, Cancellation));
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

        public Guid RegisterWorkspace()
        {
            var workspace = new WorkspaceModel(Guid.NewGuid(), WorkspaceCatalogScope.OrganizationId, "other", "Other");
            var paths = new Dictionary<Guid, (string Path, string? ShortName)>();
            Assert.True(services.GetRequiredService<IWorkspaceRegistrationStorageService>().TryRegister(workspace, paths, Cancellation));
            return workspace.Id;
        }

        public Task SetOriginAsync(string origin) => GitOriginFixture.WriteAsync(checkout, origin, Cancellation);

        public async ValueTask DisposeAsync()
        {
            await services.DisposeAsync();
            directory.Dispose();
        }
    }

    private sealed class HydrationClock : TimeProvider
    {
        private Action? _expiration;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Assert.Equal(TimeSpan.FromSeconds(10), dueTime);
            _expiration = () => callback(state);
            return base.CreateTimer(callback, state, Timeout.InfiniteTimeSpan, period);
        }

        internal void Expire() => Assert.IsType<Action>(_expiration).Invoke();
    }

    private sealed class BoardProvider : IWorkspaceWorkItemProvider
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

    private sealed class GitReader : IHostedGitSourceReader, IWorkspaceHostedRepositoryResolver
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
