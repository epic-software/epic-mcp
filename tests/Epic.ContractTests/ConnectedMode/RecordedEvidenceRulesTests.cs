using System.Text.Json;
using Epic.Database.Migrations;
using Epic.Designer;
using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Requests;
using Epic.Modules.Designer;
using Epic.Requests;
using Epic.Testing;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using static Epic.ContractTests.ConnectedMode.RecordedEvidenceTests;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// What a shared host refuses to store of what a PC states about a provider, how much of it a read shows, how source text
/// is removed again, and that nothing crosses a workspace, a person or a permission.
/// </summary>
[Property("Boundary", "Contract")]
[ParallelLimiter<EvidenceHostLimit>]
public sealed class RecordedEvidenceRulesTests
{
    private const string Requirement = "designer-recorded-evidence";
    private const string Commit = "2222222222222222222222222222222222222222";
    private const string Branch = "refs/heads/main";
    private const int MaximumAnswerBytes = 16 * 1024 * 1024;
    private static readonly Guid s_workspace = ConnectedDesignerHost.Workspace;
    private static readonly Guid s_hidden = ConnectedDesignerHost.Hidden;
    private static readonly Guid s_request = new("78000000-0000-0000-0000-000000000002");
    private static readonly string s_target = DesignerAddress.OfWorkspace(s_workspace);
    private static readonly RegisterGitSourceInput s_source =
        new("GitHub", "https://github.com/", "https://github.com/energy", "42", "energy/pricing", "pricing");
    private static readonly WorkItemInput s_item = new("AzureDevOps", "https://dev.azure.com/northwind", "7", "#7", "Title",
        "https://dev.azure.com/northwind/Sales/_workitems/edit/7", "northwind");

    /// <summary>
    /// A source is stored only for an address that is the one of its provider, with an owner, a name and an ID that fit it.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("GitHub", "https://github.com.evil.example/", "https://github.com.evil.example/energy", "42", "energy/pricing", "pricing")]
    [Arguments("GitHub", "https://github.example/", "https://github.example/energy", "42", "energy/pricing", "pricing")]
    [Arguments("GitHub", "https://localhost/", "https://localhost/energy", "42", "energy/pricing", "pricing")]
    [Arguments("GitHub", "https://github.com:8443/", "https://github.com/energy", "42", "energy/pricing", "pricing")]
    [Arguments("GitHub", "https://github.com/", "https://github.com/somebody", "42", "energy/pricing", "pricing")]
    [Arguments("GitHub", "https://github.com/", "https://github.com/energy", "forty-two", "energy/pricing", "pricing")]
    [Arguments("GitHub", "https://github.com/", "https://github.com/energy", "42", "energy/pricing/more", "more")]
    [Arguments("GitHub", "https://github.com/", "https://github.com/energy", "42", "energy/pricing", "trusted")]
    [Arguments("AzureDevOps", "https://tfs.internal/northwind", "https://tfs.internal/northwind", "11111111-2222-3333-4444-555555555555", "Sales/pricing", "pricing")]
    [Arguments("AzureDevOps", "https://dev.azure.com/northwind", "https://dev.azure.com/other", "11111111-2222-3333-4444-555555555555", "Sales/pricing", "pricing")]
    [Arguments("AzureDevOps", "https://dev.azure.com/northwind", "https://dev.azure.com/northwind", "42", "Sales/pricing", "pricing")]
    public async Task RegisterSource_ThatDoesNotFitItsProvider_IsRefused(string provider, string service, string organization, string id, string locator,
        string name, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);

        // Act
        JsonElement receipt = await SendAsync(host, RegisterGitSourceRequest.TypeName, s_target,
            new RegisterGitSourceInput(provider, service, organization, id, locator, name), s_request, cancellationToken);

        // Assert
        await Assert.That(Refusal(receipt)).IsEqualTo(("rejected", "rule_violated"));
        await Assert.That((await host.Local<IDesignerSourceRecords>().ListAsync(s_workspace, 0, cancellationToken)).Sources).IsEmpty();
    }

    /// <summary>
    /// One repository makes one source, however the digits or letters of its ID and its service are written.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("GitHub", "https://github.com/", "https://github.com/energy", "42", "https://github.com", "0042", "42")]
    [Arguments("AzureDevOps", "https://dev.azure.com/northwind", "https://dev.azure.com/northwind", "aaaaaaaa-2222-3333-4444-555555555555",
        "https://northwind.visualstudio.com/", "AAAAAAAA222233334444555555555555", "aaaaaaaa-2222-3333-4444-555555555555")]
    public async Task RegisterSource_SameRepositoryWrittenDifferently_IsOneSource(string provider, string service, string organization, string id,
        string otherService, string otherId, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        var first = new RegisterGitSourceInput(provider, service, organization, id, "energy/pricing", "pricing");

        // Act
        JsonElement one = await SendAsync(host, RegisterGitSourceRequest.TypeName, s_target, first, Guid.NewGuid(), cancellationToken);
        JsonElement two = await SendAsync(host, RegisterGitSourceRequest.TypeName, s_target,
            first with { ServiceUrl = otherService, NativeRepositoryId = otherId }, Guid.NewGuid(), cancellationToken);

        // Assert
        await Assert.That(EffectOf(two)).IsEqualTo(EffectOf(one));
        await Assert.That((await host.Local<IDesignerSourceRecords>().ListAsync(s_workspace, 0, cancellationToken)).Sources.Single().NativeRepositoryId)
            .IsEqualTo(expected);
    }

    /// <summary>
    /// The address, the key and the organization of a work item belong to the ID and the service that it names.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("https://dev.azure.com/northwind/Sales/_workitems/edit/8", "7", "#7", "northwind", "AzureDevOps")]
    [Arguments("https://dev.azure.com/northwind/Sales/_git/tools", "7", "#7", "northwind", "AzureDevOps")]
    [Arguments("https://dev.azure.com/northwind/Sales/../../other/_workitems/edit/7", "7", "#7", "northwind", "AzureDevOps")]
    [Arguments("https://dev.azure.com/northwind/Sales/_workitems/edit/7", "7", "#8", "northwind", "AzureDevOps")]
    [Arguments("https://dev.azure.com/northwind/Sales/_workitems/edit/7", "7", "#7", "contoso", "AzureDevOps")]
    [Arguments("https://dev.azure.com/northwind/Sales/_workitems/edit/07", "07", "07", "northwind", "AzureDevOps")]
    [Arguments("https://dev.azure.com/northwind/Sales/_workitems/edit/7", "7", "#7", "northwind", "GitHub")]
    public async Task LinkWorkItem_ThatDoesNotFitItsService_IsRefused(string url, string id, string key, string organization, string provider,
        CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);

        // Act
        JsonElement receipt = await SendAsync(host, LinkScenarioWorkItemRequest.TypeName, recording.Scenario,
            s_item with { Url = url, ExternalId = id, DisplayKey = key, Organization = organization, Provider = provider }, s_request, cancellationToken);

        // Assert
        await Assert.That(Refusal(receipt)).IsEqualTo(("rejected", "rule_violated"));
    }

    /// <summary>
    /// Every text that a person or a provider wrote has a limit, and a text that hides or reorders what a reader sees is refused.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("summary")]
    [Arguments("gaps")]
    [Arguments("explanation")]
    [Arguments("title")]
    [Arguments("unlinkReason")]
    [Arguments("redactReason")]
    public async Task Text_ThatIsTooLongOrHidesSomething_IsRefused(string member, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        int maximum = member == "title" ? 400 : 2000;
        string[] refused = [new('x', maximum + 1), "a\u202Eb", "a\u2066b", "a\u200Bb", "a\u0007b", "a\u001Bb", "a\rb"];

        // Act
        var codes = new List<string?>();
        foreach (string text in refused)
        {
            codes.Add(Refusal(await SendTextAsync(host, recording, member, text, cancellationToken)).Code);
        }

        JsonElement longest = await SendTextAsync(host, recording, member, new('x', maximum), cancellationToken);
        JsonElement lines = await SendTextAsync(host, recording, member, "One\n\ttwo", cancellationToken);

        // Assert
        await Assert.That(codes).IsEquivalentTo(Enumerable.Repeat<string?>("rule_violated", refused.Length));
        await Assert.That((Outcome(longest), Outcome(lines))).IsEqualTo(("applied", member == "title" ? "rejected" : "applied"));
    }

    /// <summary>
    /// Source text keeps its line endings and its tabs, and is refused with a character that reorders what a reader sees.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("\tif (a)\r\n\t{\n", "applied")]
    [Arguments("access = \u202Euser\u202C;", "rejected")]
    [Arguments("bell\u0007", "rejected")]
    public async Task RecordUpdate_ExcerptThatReordersText_IsRefused(string excerpt, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);

        // Act
        JsonElement receipt = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, recording.Input(excerpt), s_request,
            cancellationToken);

        // Assert
        await Assert.That(Outcome(receipt)).IsEqualTo(expected);
    }

    /// <summary>
    /// A scan is not later than the clock of the host by more than five minutes.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("2026-12-16T08:05:00Z", "applied")]
    [Arguments("2026-12-16T08:05:01Z", "rejected")]
    [Arguments("2099-01-01T00:00:00Z", "rejected")]
    public async Task RecordUpdate_ScanLaterThanTheHost_IsRefused(string scannedAt, string expected, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);

        // Act
        JsonElement receipt = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario,
            recording.Input(null) with { ScannedAtUtc = scannedAt }, s_request, cancellationToken);

        // Assert
        await Assert.That(Outcome(receipt)).IsEqualTo(expected);
    }

    /// <summary>
    /// The latest scan is the one that the host recorded last, also when an earlier recording states a later time.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task LatestScan_WithALaterTimeInAnEarlierRecord_IsTheOneRecordedLast(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        JsonElement first = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario,
            recording.Input(null) with { ScannedAtUtc = "2026-12-16T08:04:00Z" }, s_request, cancellationToken);
        const string Later = "3333333333333333333333333333333333333333";
        JsonElement second = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario,
            recording.Input(null) with { ScannedHeadCommit = Later, ExpectedLatestUpdateId = s_request.ToString("D"), ScannedAtUtc = "2026-12-16T07:00:00Z" },
            Guid.NewGuid(), cancellationToken);

        // Act
        RecordedGitSource source = await host.Local<IDesignerSourceRecords>().ReadAsync(s_workspace, recording.SourceId, Branch, cancellationToken);

        // Assert
        await Assert.That((Outcome(first), Outcome(second), source.LatestRecordedScan!.ScannedHeadCommit)).IsEqualTo(("applied", "applied", Later));
    }

    /// <summary>
    /// Removing the text of one location, and then of all, leaves everything else of the assessment, and a repeat of the
    /// recording does not bring the text back. The record of requests names who removed it.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Redact_OneLocationThenAll_LeavesOutTheTextAndKeepsTheRest(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        RecordImplementationUpdateInput input = recording.Input("first") with
        {
            Locations = [new("src/A.cs", 1, 2, "One.", Commit, Excerpt: "first"), new("src/B.cs", 3, 4, "Two.", Commit, Excerpt: "second"),
                new("src/C.cs", 5, 6, "Three.", Commit, Excerpt: "third")]
        };
        _ = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, input, s_request, cancellationToken);
        ImplementationUpdateDetail before = await ReadAsync();
        string address = DesignerAddress.OfUpdate(s_workspace, s_request);
        host.Person.Subject = "person-two";

        // Act
        JsonElement one = await SendAsync(host, RedactImplementationUpdateRequest.TypeName, address, new RedactImplementationUpdateInput(2, "It named a server."),
            Guid.NewGuid(), cancellationToken);
        ImplementationUpdateDetail partly = await ReadAsync();
        JsonElement all = await SendAsync(host, RedactImplementationUpdateRequest.TypeName, address, new RedactImplementationUpdateInput(), Guid.NewGuid(),
            cancellationToken);
        JsonElement again = await SendAsync(host, RedactImplementationUpdateRequest.TypeName, address, new RedactImplementationUpdateInput(), Guid.NewGuid(),
            cancellationToken);
        host.Person.Subject = ConnectedDesignerHost.Subject;
        JsonElement repeated = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, input, s_request, cancellationToken);
        ImplementationUpdateDetail after = await ReadAsync();

        // Assert
        await Assert.That(partly.Locations.Select(location => location.Excerpt)).IsEquivalentTo(["first", null, "third"], CollectionOrdering.Matching);
        await Assert.That(after.Locations.Select(location => location.Excerpt)).IsEquivalentTo([null, null, (string?)null], CollectionOrdering.Matching);
        await Assert.That(ConnectedDesignerModel.Json(after with { Locations = [.. after.Locations.Zip(before.Locations, (left, right) => left with { Excerpt = right.Excerpt })] }))
            .IsEqualTo(ConnectedDesignerModel.Json(before));
        await Assert.That((EffectOf(one), EffectOf(all).Kind, again.GetProperty("effects").GetArrayLength(), Outcome(repeated)))
            .IsEqualTo((("redacted", address), "redacted", 0, "already_applied"));
        await Assert.That(one.GetProperty("difference").GetString()!).Contains("person-two").And.Contains("It named a server.");
        await Assert.That(host.Rows().Where(row => row.Type == RedactImplementationUpdateRequest.TypeName).Select(row => row.Asker).Distinct())
            .IsEquivalentTo([(string?)"person-two"]);

        Task<ImplementationUpdateDetail> ReadAsync() =>
            host.Local<IDesignerEvidenceRecords>().ReadUpdateAsync(s_workspace, s_request, cancellationToken);
    }

    /// <summary>
    /// The remote service of a PC removes source text through the same request, and names a place that does not exist as such.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Redact_OverTheConnection_AnswersWhetherTextWasRemoved(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        _ = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, recording.Input("text"), s_request, cancellationToken);
        IDesignerEvidenceRecords remote = host.Remote<IDesignerEvidenceRecords>();

        // Act
        int first = await remote.RedactAsync(s_workspace, s_request, 1, cancellationToken);
        int second = await remote.RedactAsync(s_workspace, s_request, 1, cancellationToken);

        // Assert
        await Assert.That((first, second)).IsEqualTo((1, 0));
        await Assert.That(() => remote.RedactAsync(s_workspace, s_request, 2, cancellationToken)).ThrowsExactly<DesignerValidationException>();
        await Assert.That(() => remote.RedactAsync(s_workspace, Guid.NewGuid(), null, cancellationToken)).ThrowsExactly<DesignerNotFoundException>();
    }

    /// <summary>
    /// A registration with other labels changes the source and not what an earlier assessment shows.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task RegisterSource_WithOtherLabels_LeavesTheLabelsOfAnAssessment(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        _ = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, recording.Input(null), s_request, cancellationToken);

        // Act
        _ = await SendAsync(host, RegisterGitSourceRequest.TypeName, s_target, s_source with
        {
            Organization = "https://github.com/other",
            RepositoryLocator = "other/tools",
            RepositoryName = "tools"
        }, Guid.NewGuid(), cancellationToken);

        // Assert
        GitSourceDetail shown = (await host.Local<IDesignerEvidenceRecords>().ReadUpdateAsync(s_workspace, s_request, cancellationToken)).Update.Source;
        GitSourceDetail traced = (await host.Local<IDesignerTraces>().ReadScenarioTraceAsync(s_workspace, recording.DomainId, recording.ScenarioId,
            cancellationToken)).Requirements.Single().LatestUpdates.Single().Source;
        GitSourceDetail listed = (await host.Local<IDesignerSourceRecords>().ListAsync(s_workspace, 0, cancellationToken)).Sources.Single();
        await Assert.That((shown.ProviderOrganization, shown.RepositoryLocator, shown.RepositoryName, traced.RepositoryLocator, listed.RepositoryLocator))
            .IsEqualTo(("https://github.com/energy", "energy/pricing", "pricing", "energy/pricing", "other/tools"));
    }

    /// <summary>
    /// A link that changes the title of a work item says how many other links show the new title.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task LinkWorkItem_WithAnotherTitle_SaysWhatElseChanged(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        string requirement = DesignerAddress.OfRequirement(s_workspace, "REQ-PRICE");

        // Act
        JsonElement first = await SendAsync(host, LinkScenarioWorkItemRequest.TypeName, recording.Scenario, s_item, Guid.NewGuid(), cancellationToken);
        JsonElement same = await SendAsync(host, LinkRequirementWorkItemRequest.TypeName, requirement, s_item, Guid.NewGuid(), cancellationToken);
        JsonElement changed = await SendAsync(host, LinkRequirementWorkItemRequest.TypeName, requirement, s_item with { Title = "Other" }, Guid.NewGuid(),
            cancellationToken);

        // Assert
        await Assert.That((Note(first), Note(same))).IsEqualTo(((string?)null, (string?)null));
        await Assert.That(Note(changed)!).Contains("1 other link");

        static string? Note(JsonElement receipt) =>
            receipt.GetProperty("effects")[0].TryGetProperty("reason", out JsonElement reason) ? reason.GetString() : null;
    }

    /// <summary>
    /// The largest trace that writers can store shows its maximum of assessments, says that there are more, and fits the
    /// size that a PC reads. A list of sources comes in pages, and the 201st link of one owner is refused.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Reads_OfMoreThanTheMaximum_StayReadableAndSaySo(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        IDesignerEvidenceRecords evidence = host.Local<IDesignerEvidenceRecords>();
        IDesignerSourceRecords sources = host.Local<IDesignerSourceRecords>();
        IDesignerWorkItemRecords items = host.Local<IDesignerWorkItemRecords>();
        string longest = new('\u4E2D', 2000);
        string title = new('\u4E2D', 400);
        for (int index = 1; index <= 201; index++)
        {
            _ = await evidence.RecordAsync(new(recording.DomainId, recording.ScenarioId, new(s_workspace, recording.StepId, "REQ-PRICE", recording.SourceId,
                $"refs/heads/b{index}", Commit, recording.RequirementVersion, recording.StepVersion, null, Guid.NewGuid(), ImplementationAssessment.Partial,
                longest, longest, [new("src/Quote.cs", 3, 4, longest)]), ConnectedDesignerHost.Now, [new(Commit, "text")]), "person", cancellationToken);
            _ = await sources.RegisterAsync(s_workspace, new("GitHub", new Uri("https://github.com/"), "https://github.com/energy", $"{1000 + index}",
                $"energy/r{index}", $"r{index}"), "person", cancellationToken);
        }

        for (int index = 1; index <= 200; index++)
        {
            _ = await items.LinkRequirementAsync(s_workspace, "REQ-PRICE", Item(index), "person", cancellationToken);
        }

        // Act
        ScenarioTrace trace = await host.Remote<IDesignerTraces>().ReadScenarioTraceAsync(s_workspace, recording.DomainId, recording.ScenarioId, cancellationToken);
        (int _, string body) = await host.SendAsync(new(HttpMethod.Get, $"/api/designer/v1/workspaces/{s_workspace:D}/requirements/REQ-PRICE/trace"), cancellationToken);
        RecordedGitSources first = await host.Remote<IDesignerSourceRecords>().ListAsync(s_workspace, 0, cancellationToken);
        RecordedGitSources second = await host.Remote<IDesignerSourceRecords>().ListAsync(s_workspace, first.NextSkip ?? 0, cancellationToken);

        // Assert
        await Assert.That((trace.Requirements.Single().LatestUpdates.Length, trace.MoreEvidence, trace.RequirementWorkItems["REQ-PRICE"].Length,
            trace.MoreWorkItems)).IsEqualTo((200, true, 200, null));
        await Assert.That(body.Length).IsBetween(1024 * 1024, MaximumAnswerBytes);
        await Assert.That((first.Sources.Length, first.NextSkip, second.Sources.Length, second.NextSkip)).IsEqualTo((200, 200, 2, null));
        await Assert.That(first.Sources.Concat(second.Sources).Select(source => source.Id).Distinct().Count()).IsEqualTo(202);
        await Assert.That(() => items.LinkRequirementAsync(s_workspace, "REQ-PRICE", Item(201), "person", cancellationToken))
            .ThrowsExactly<DesignerValidationException>();
        await Assert.That((await items.LinkRequirementAsync(s_workspace, "REQ-PRICE", Item(200), "person", cancellationToken)).Note).IsNull();

        ResolvedWorkItem Item(int id) => new("AzureDevOps", new Uri("https://dev.azure.com/northwind"), new($"{id}", $"#{id}", title,
            new Uri($"https://dev.azure.com/northwind/Sales/_workitems/edit/{id}"), "northwind"));
    }

    /// <summary>
    /// A trace with fewer rows than its maximum has no mark, and one with more work-item links than its maximum has.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments(2, null)]
    [Arguments(1, true)]
    public async Task Trace_MoreWorkItemsThanTheMaximum_SaysSo(int maximum, bool? expected, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        string requirement = DesignerAddress.OfRequirement(s_workspace, "REQ-PRICE");
        _ = await SendAsync(host, LinkRequirementWorkItemRequest.TypeName, requirement, s_item, Guid.NewGuid(), cancellationToken);
        _ = await SendAsync(host, LinkRequirementWorkItemRequest.TypeName, requirement, s_item with
        {
            ExternalId = "8",
            DisplayKey = "8",
            Url = "https://dev.azure.com/northwind/Sales/_workitems/edit/8"
        }, Guid.NewGuid(), cancellationToken);
        var traces = new DesignerTraces(host.Local<IDesignerReadStore<IDesignerTraceReader>>(), host.Local<IWorkspaceCatalogQueryService>(),
            host.Local<ISourceVisibility>(), host.Local<IWorkItemDetails>(), new(1, maximum));

        // Act
        RequirementTrace one = await traces.ReadRequirementAsync(s_workspace, "REQ-PRICE", cancellationToken);
        ScenarioTrace whole = await traces.ReadScenarioTraceAsync(s_workspace, recording.DomainId, recording.ScenarioId, cancellationToken);

        // Assert
        await Assert.That((one.WorkItems.Length, one.MoreWorkItems, one.MoreEvidence, whole.RequirementWorkItems["REQ-PRICE"].Length, whole.MoreWorkItems))
            .IsEqualTo((maximum, expected, null, maximum, expected));
    }

    /// <summary>
    /// The same request ID with any other value is another request. A host that keeps its own record of requests has to
    /// fingerprint the whole input to pass this, because the assessment itself does not compare these values.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    [Arguments("excerpt")]
    [Arguments("noExcerpt")]
    [Arguments("lastChangedCommit")]
    [Arguments("scannedAt")]
    [Arguments("scenario")]
    public async Task RecordUpdate_SameRequestIdWithAnotherValue_IsRefused(string member, CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        RecordImplementationUpdateInput input = recording.Input("text");
        _ = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, input, s_request, cancellationToken);
        RecordedCodeInput location = input.Locations![0];

        // Act
        JsonElement receipt = await SendAsync(host, RecordImplementationUpdateRequest.TypeName,
            member == "scenario" ? DesignerAddress.OfScenario(s_workspace, recording.DomainId, "another") : recording.Scenario, member switch
            {
                "excerpt" => input with { Locations = [location with { Excerpt = "other" }] },
                "noExcerpt" => input with { Locations = [location with { Excerpt = null }] },
                "lastChangedCommit" => input with { Locations = [location with { LastChangedCommit = new string('4', 40) }] },
                "scannedAt" => input with { ScannedAtUtc = "2026-12-16T07:58:00Z" },
                _ => input
            }, s_request, cancellationToken);

        // Assert
        await Assert.That(Refusal(receipt)).IsEqualTo(("rejected", "request_id_reused"));
    }

    /// <summary>
    /// An update ID that one person used does not let another person change that assessment or take it over. The identical
    /// request answers the first receipt, as for every request type, and the assessment stays the one of the first person.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task RecordUpdate_IdOfAnotherPerson_LeavesTheAssessmentAsItWas(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        RecordImplementationUpdateInput input = recording.Input(null);
        _ = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, input, s_request, cancellationToken);
        host.Person.Subject = "person-two";

        // Act
        JsonElement same = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, input, s_request, cancellationToken);
        JsonElement other = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, input with { Summary = "Mine." }, s_request,
            cancellationToken);

        // Assert
        await Assert.That((Refusal(same), Refusal(other))).IsEqualTo((("already_applied", null), ("rejected", "request_id_reused")));
        await Assert.That(host.Rows().Where(row => row.Type == RecordImplementationUpdateRequest.TypeName).Select(row => row.Asker))
            .IsEquivalentTo([(string?)ConnectedDesignerHost.Subject]);
        ImplementationUpdateSummary stored = (await host.Local<IDesignerEvidenceRecords>().ReadUpdateAsync(s_workspace, s_request, cancellationToken)).Update;
        await Assert.That((stored.RecordedBy, stored.Summary)).IsEqualTo((ConnectedDesignerHost.Subject, "The price is kept."));
    }

    /// <summary>
    /// IDs of a workspace that the caller cannot reach name nothing, neither under the caller's workspace nor under their own.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Requests_WithIdsOfAnotherWorkspace_FindNothing(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording own = await ArrangeAsync(host, cancellationToken);
        await using ServiceProvider services = host.ServicesOfHidden();
        OtherWorkspace other = await ArrangeHiddenAsync(services, cancellationToken);
        RecordImplementationUpdateInput input = own.Input(null);
        string ownUpdate = DesignerAddress.OfUpdate(s_workspace, other.UpdateId);

        // Act
        JsonElement step = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, own.Scenario, input with { StepId = other.StepId.ToString("D") },
            Guid.NewGuid(), cancellationToken);
        JsonElement source = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, own.Scenario,
            input with { SourceId = other.SourceId.ToString("D") }, Guid.NewGuid(), cancellationToken);
        JsonElement redact = await SendAsync(host, RedactImplementationUpdateRequest.TypeName, ownUpdate, new RedactImplementationUpdateInput(),
            Guid.NewGuid(), cancellationToken);
        JsonElement redactThere = await SendAsync(host, RedactImplementationUpdateRequest.TypeName, DesignerAddress.OfUpdate(s_hidden, other.UpdateId),
            new RedactImplementationUpdateInput(), Guid.NewGuid(), cancellationToken);
        JsonElement unlink = await SendAsync(host, UnlinkRequirementWorkItemRequest.TypeName, DesignerAddress.OfRequirement(s_workspace, "REQ-PRICE"),
            new UnlinkWorkItemInput(other.ReferenceId.ToString("D")), Guid.NewGuid(), cancellationToken);
        int[] reads =
        [
            await StatusAsync($"{s_workspace:D}/updates/{other.UpdateId:D}"), await StatusAsync($"{s_workspace:D}/sources/{other.SourceId:D}"),
            await StatusAsync($"{s_hidden:D}/updates/{other.UpdateId:D}"), await StatusAsync($"{s_hidden:D}/sources/{other.SourceId:D}"),
            await StatusAsync($"{s_hidden:D}/sources")
        ];

        // Assert
        await Assert.That(new[] { step, source, redact, redactThere }.Select(Refusal)).IsEquivalentTo(Enumerable.Repeat(((string?)"rejected", (string?)"not_found"), 4));
        await Assert.That((Outcome(unlink), unlink.GetProperty("effects").GetArrayLength())).IsEqualTo(("applied", 0));
        await Assert.That(reads).IsEquivalentTo([404, 404, 404, 404, 404]);
        await Assert.That(((await services.GetRequiredService<IDesignerEvidenceRecords>().ReadUpdateAsync(s_hidden, other.UpdateId, cancellationToken))
                .Locations.Single().Excerpt,
            (await services.GetRequiredService<IDesignerTraces>().ReadRequirementAsync(s_hidden, "REQ-HIDDEN", cancellationToken)).WorkItems.Single().ReferenceId))
            .IsEqualTo(("hidden text", other.ReferenceId));

        async Task<int> StatusAsync(string path) =>
            (await host.SendAsync(new(HttpMethod.Get, "/api/designer/v1/workspaces/" + path), cancellationToken)).Status;
    }

    /// <summary>
    /// None of the types runs for a person who may only read, and none of the reads answers a person who may not.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task RequestsAndReads_WithoutThePolicy_AreForbidden(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        _ = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, recording.Input("text"), s_request, cancellationToken);
        string requirement = DesignerAddress.OfRequirement(s_workspace, "REQ-PRICE");
        var unlink = new UnlinkWorkItemInput(Guid.NewGuid().ToString("D"));
        (string Type, string Target, object Input)[] requests =
        [
            (RegisterGitSourceRequest.TypeName, s_target, s_source with { NativeRepositoryId = "43" }),
            (RecordImplementationUpdateRequest.TypeName, recording.Scenario, recording.Input(null) with { ExpectedLatestUpdateId = s_request.ToString("D") }),
            (RedactImplementationUpdateRequest.TypeName, DesignerAddress.OfUpdate(s_workspace, s_request), new RedactImplementationUpdateInput()),
            (LinkScenarioWorkItemRequest.TypeName, recording.Scenario, s_item), (UnlinkScenarioWorkItemRequest.TypeName, recording.Scenario, unlink),
            (LinkRequirementWorkItemRequest.TypeName, requirement, s_item), (UnlinkRequirementWorkItemRequest.TypeName, requirement, unlink)
        ];
        string[] reads =
        [
            "sources", $"sources/{recording.SourceId:D}", $"updates/{s_request:D}", "requirements/REQ-PRICE/trace",
            $"domains/{Uri.EscapeDataString(recording.DomainId)}/scenarios/{recording.ScenarioId}/trace",
            $"domains/{Uri.EscapeDataString(recording.DomainId)}/scenarios/{recording.ScenarioId}/work-items",
            $"steps/{recording.StepId:D}/requirements/REQ-PRICE/updates?sourceId={recording.SourceId:D}&ref={Uri.EscapeDataString(Branch)}"
        ];
        int[] allowed = await Task.WhenAll(reads.Select(StatusAsync));

        // Act
        _ = host.Granted.Remove("designer.write");
        var refused = new List<bool>();
        foreach ((string type, string target, object input) in requests)
        {
            refused.Add((await Assert.That(() => SendAsync(host, type, target, input, Guid.NewGuid(), cancellationToken))
                .ThrowsExactly<DesignerStorageException>())!.OutcomeUnknown);
        }

        _ = host.Granted.Remove("designer.read");
        int[] forbidden = await Task.WhenAll(reads.Select(StatusAsync));

        // Assert
        await Assert.That(refused).IsEquivalentTo(Enumerable.Repeat(false, requests.Length));
        await Assert.That(host.Rows().Length).IsEqualTo(1);
        await Assert.That(allowed).IsEquivalentTo(Enumerable.Repeat(200, reads.Length));
        await Assert.That(forbidden).IsEquivalentTo(Enumerable.Repeat(403, reads.Length));

        async Task<int> StatusAsync(string path) =>
            (await host.SendAsync(new(HttpMethod.Get, $"/api/designer/v1/workspaces/{s_workspace:D}/{path}"), cancellationToken)).Status;
    }

    /// <summary>
    /// A host that registers its own service in place of one that decides what a trace shows does not start.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task Start_WithASecondServiceForATrace_Fails(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        var module = new DesignerModule(new DesignerRequests.DesignerKindStorage(host.File, InstallationKind.Shared, DesignerStoragePorts.Evidence));
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(host.Local<IWorkspaceCatalogQueryService>());
        module.ConfigureServices(services);
        await using ServiceProvider composed = services.BuildServiceProvider();
        services.AddSingleton(host.Local<IWorkItemDetails>());
        await using ServiceProvider doubled = services.BuildServiceProvider();

        // Act and assert
        await Assert.That(() => module.InitializeAsync(composed, cancellationToken).AsTask()).ThrowsNothing();
        InvalidOperationException failure = (await Assert.That(() => module.InitializeAsync(doubled, cancellationToken).AsTask())
            .ThrowsExactly<InvalidOperationException>())!;
        await Assert.That(failure.Message).Contains(nameof(IWorkItemDetails));
    }

    /// <summary>
    /// Going back to the schema before the evidence of a host does not turn a text that was left out into an empty one.
    /// </summary>
    [Test]
    [EpicRequirement(Requirement)]
    public async Task MigrationDown_ExcerptThatWasLeftOut_IsNotEmptyText(CancellationToken cancellationToken)
    {
        // Arrange
        await using ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: true);
        Recording recording = await ArrangeAsync(host, cancellationToken);
        RecordedCodeInput location = recording.Input(null).Locations![0];
        _ = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, recording.Input(null) with
        {
            Locations = [location, location with { RelativePath = "src/Empty.cs", Excerpt = "" }, location with { RelativePath = "src/Full.cs", Excerpt = "text" }]
        }, s_request, cancellationToken);

        // Act
        await using (EpicDbContext db = EpicDbContextFactory.Create(host.File))
        {
            string[] migrations = [.. db.Database.GetMigrations()];
            int kept = Array.FindIndex(migrations, id => id.EndsWith("_KeepRecordedEvidence", StringComparison.Ordinal));
            await db.GetService<IMigrator>().MigrateAsync(migrations[kept - 1], cancellationToken);
        }

        // Assert
        var excerpts = new List<string>();
        await using var connection = new SqliteConnection($"Data Source={host.File};Pooling=False");
        await connection.OpenAsync(cancellationToken);
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT Excerpt FROM DesignerCodeLocations ORDER BY Position";
        await using SqliteDataReader reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            excerpts.Add(reader.GetString(0));
        }

        await Assert.That(excerpts).IsEquivalentTo(["[Epic: the source text of these lines was left out.]", "", "text"], CollectionOrdering.Matching);
    }

    private static string? Outcome(JsonElement receipt) => receipt.GetProperty("outcome").GetString();

    private static (string? Outcome, string? Code) Refusal(JsonElement receipt) =>
        (Outcome(receipt), receipt.TryGetProperty("code", out JsonElement code) ? code.GetString() : null);

    private static async Task<JsonElement> SendTextAsync(ConnectedDesignerHost host, Recording recording, string member, string text,
        CancellationToken cancellationToken)
    {
        RecordImplementationUpdateInput update = recording.Input(null) with { RefName = "refs/heads/" + Guid.NewGuid().ToString("N") };
        var updateId = Guid.NewGuid();
        if (member == "redactReason")
        {
            _ = await SendAsync(host, RecordImplementationUpdateRequest.TypeName, recording.Scenario, update, updateId, cancellationToken);
        }

        (string type, string target, object input) = member switch
        {
            "summary" => (RecordImplementationUpdateRequest.TypeName, recording.Scenario, (object)(update with { Summary = text })),
            "gaps" => (RecordImplementationUpdateRequest.TypeName, recording.Scenario,
                update with { Assessment = ImplementationAssessment.Partial, Gaps = text }),
            "explanation" => (RecordImplementationUpdateRequest.TypeName, recording.Scenario,
                update with { Locations = [update.Locations![0] with { Explanation = text }] }),
            "title" => (LinkScenarioWorkItemRequest.TypeName, recording.Scenario, s_item with { Title = text }),
            "unlinkReason" => (UnlinkScenarioWorkItemRequest.TypeName, recording.Scenario, new UnlinkWorkItemInput(Guid.NewGuid().ToString("D"), text)),
            _ => (RedactImplementationUpdateRequest.TypeName, DesignerAddress.OfUpdate(s_workspace, updateId), new RedactImplementationUpdateInput(null, text))
        };
        return await SendAsync(host, type, target, input, Guid.NewGuid(), cancellationToken);
    }

    private static async Task<OtherWorkspace> ArrangeHiddenAsync(ServiceProvider services, CancellationToken cancellationToken)
    {
        IDesignerProcesses processes = services.GetRequiredService<IDesignerProcesses>();
        string domain = (await services.GetRequiredService<IDesignerDefinitions>().SaveDomainAsync(s_hidden, null,
            new("Hidden", "Belongs to somebody else.", null, null, null, "Draft"), cancellationToken)).Id;
        var step = new Guid("71000000-0000-0000-0000-0000000000f1");
        var flow = new Guid("71000000-0000-0000-0000-0000000000f2");
        ProcessFlowResult saved = await processes.SaveFlowAsync(new(s_hidden, domain, flow, "Hidden flow", null, null, Steps: [new(step, "Hide", "Hide it", 0)]),
            cancellationToken);
        StepRequirementLinkReceipt link = await services.GetRequiredService<IDesignerRequirements>()
            .LinkRequirementAsync(new(s_hidden, step, "REQ-HIDDEN", "Hide it."), cancellationToken);
        ScenarioDetail scenario = await processes.SaveScenarioAsync(new(s_hidden, domain, "hidden", "Hidden", ConnectedDesignerModel.Narrative(0, null)), cancellationToken);
        _ = await processes.SetScenarioFlowAsync(new(s_hidden, domain, "hidden", flow, scenario.Version), cancellationToken);
        GitSourceDetail source = await services.GetRequiredService<IDesignerSourceRecords>().RegisterAsync(s_hidden,
            new("GitHub", new Uri("https://github.com/"), "https://github.com/hidden", "77", "hidden/tools", "tools"), "somebody", cancellationToken);
        var update = new Guid("78000000-0000-0000-0000-0000000000f3");
        _ = await services.GetRequiredService<IDesignerEvidenceRecords>().RecordAsync(new(domain, "hidden", new(s_hidden, step, "REQ-HIDDEN", source.Id,
            Branch, Commit, link.Requirement.DescriptionVersion, saved.Steps.Single().DescriptionVersion, null, update, ImplementationAssessment.Implemented,
            "Hidden.", null, [new("src/Hidden.cs", 1, 2, "Hidden.")]), ConnectedDesignerHost.Now, [new(Commit, "hidden text")]), "somebody", cancellationToken);
        LinkedWorkItem item = await services.GetRequiredService<IDesignerWorkItemRecords>().LinkRequirementAsync(s_hidden, "REQ-HIDDEN",
            new("AzureDevOps", new Uri("https://dev.azure.com/northwind"), new("9", "#9", "Hidden",
                new Uri("https://dev.azure.com/northwind/Sales/_workitems/edit/9"), "northwind")), "somebody", cancellationToken);
        return new(step, source.Id, update, item.ReferenceId);
    }

    private sealed record OtherWorkspace(Guid StepId, Guid SourceId, Guid UpdateId, Guid ReferenceId);
}
