using System.Text.Json.Nodes;
using Epic.Designer.Contracts;
using Epic.Infra.Hosted.SignIn;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using Microsoft.Extensions.Time.Testing;
using ModelContextProtocol.Protocol;

namespace Epic.ContractTests.ConnectedMode;

/// <summary>
/// A host that keeps evidence with one model, and a connected PC that reads a scripted Git provider and work-item
/// provider. The step that sets the price in the model has the linked requirement <c>REQ-PRICE</c>.
/// </summary>
internal sealed class EvidenceArrangement : IAsyncDisposable
{
    /// <summary>
    /// The head of the branch that the scripted Git provider reports.
    /// </summary>
    internal const string Head = "2222222222222222222222222222222222222222";

    /// <summary>
    /// The branch of every assessment.
    /// </summary>
    internal const string Branch = "refs/heads/main";

    /// <summary>
    /// The text that the scripted Git provider returns for every range.
    /// </summary>
    internal const string SourceText = "  quote = Build();\r\n  Store(quote);\r\n";

    internal static readonly Guid UpdateId = new("77000000-0000-0000-0000-000000000001");

    private static readonly Guid s_workspace = ConnectedDesignerHost.Workspace;

    private EvidenceArrangement(ConnectedDesignerHost host, ConnectedDesignerPc pc, ConnectedDesignerModel model, StepRequirementDetail link,
        ProcessStepDetail step, DesignerTests.GitReader git, WorkItemBoard boards)
    {
        Host = host;
        Pc = pc;
        Model = model;
        Link = link;
        Step = step;
        Git = git;
        Boards = boards;
    }

    internal ConnectedDesignerHost Host { get; }

    internal ConnectedDesignerPc Pc { get; }

    internal ConnectedDesignerModel Model { get; }

    internal StepRequirementDetail Link { get; }

    internal ProcessStepDetail Step { get; }

    internal DesignerTests.GitReader Git { get; }

    internal WorkItemBoard Boards { get; }

    internal string ScenarioId => Model.Scenario.Scenario.Id;

    /// <summary>
    /// Starts the host with its model and connects the PC.
    /// </summary>
    /// <param name="cancellationToken">Cancels the arrangement.</param>
    /// <param name="evidence">False for a host whose storage keeps no evidence.</param>
    /// <param name="sourceText">False for a PC whose person did not let it send source text.</param>
    /// <param name="tokens">The token source of the sign-in. Without one, the token of the test person.</param>
    /// <returns>The arrangement.</returns>
    internal static async Task<EvidenceArrangement> StartAsync(CancellationToken cancellationToken, bool evidence = true, bool sourceText = true,
        IHostAccessTokens? tokens = null)
    {
        ConnectedDesignerHost host = await ConnectedDesignerHost.StartAsync(cancellationToken, evidence: evidence);
        ConnectedDesignerModel model = await ConnectedDesignerModel.ArrangeAsync(host, cancellationToken);
        RequirementDetail requirement = (await host.Local<IDesignerRequirements>().ListRequirementsAsync(s_workspace, cancellationToken)).Single();
        ProcessStepDetail? priced = null;
        foreach (ScenarioCreationIdentity flow in model.Scenario.Flows)
        {
            priced ??= (await host.Local<IDesignerProcesses>().ReadFlowAsync(s_workspace, model.DomainId, flow.Id, cancellationToken)).Steps
                .SingleOrDefault(step => step.Label == "Set price");
        }

        var git = new DesignerTests.GitReader();
        var boards = new WorkItemBoard();
        ConnectedDesignerPc pc = await ConnectedDesignerPc.StartAsync(host.Transport, cancellationToken, tokens, git, boards,
            new FakeTimeProvider(ConnectedDesignerHost.Now), sourceText);
        return new(host, pc, model, new(priced!.Id, requirement, null, []), priced, git, boards);
    }

    /// <summary>
    /// Registers a provider service on the PC.
    /// </summary>
    internal async Task<Guid> RegisterProviderAsync(string provider, string serviceUrl, CancellationToken cancellationToken) =>
        ConnectedDesignerPc.Content(await Pc.CallAsync("designer_provider_register",
            new { request = new { workspaceId = s_workspace, provider, serviceUrl } }, cancellationToken))["id"]!.GetValue<Guid>();

    /// <summary>
    /// Registers the scripted repository on the host through the PC.
    /// </summary>
    internal async Task<JsonObject> RegisterSourceAsync(CancellationToken cancellationToken)
    {
        Guid connection = await RegisterProviderAsync("GitHub", "https://github.com/", cancellationToken);
        return ConnectedDesignerPc.Content(await Pc.CallAsync("designer_git_source_register", new
        {
            request = new { workspaceId = s_workspace, providerConnectionId = connection, repositoryLocator = "energy/pricing" },
            storage = "connected"
        }, cancellationToken));
    }

    /// <summary>
    /// Builds an assessment of the priced step.
    /// </summary>
    internal RecordImplementationUpdate Assessment(Guid sourceId) => new(s_workspace, Step.Id, "REQ-PRICE", sourceId, Branch, Head,
        Link.Requirement.DescriptionVersion, Step.DescriptionVersion, null, UpdateId, ImplementationAssessment.Implemented, "The price is kept.", null,
        [new("src/Quote.cs", 3, 4, "Stores the quote.")]);

    /// <summary>
    /// Records an assessment on the host through the tool of the PC.
    /// </summary>
    internal Task<CallToolResult> RecordAsync(RecordImplementationUpdate request, bool? includeSource, CancellationToken cancellationToken) =>
        includeSource is { } include
            ? Pc.CallAsync("designer_implementation_update_record",
                new { request, storage = "connected", domainId = Model.DomainId, scenarioId = ScenarioId, includeSource = include }, cancellationToken)
            : Pc.CallAsync("designer_implementation_update_record",
                new { request, storage = "connected", domainId = Model.DomainId, scenarioId = ScenarioId }, cancellationToken);

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await Pc.DisposeAsync();
        await Host.DisposeAsync();
    }

    /// <summary>
    /// A work-item provider that gives an item its address below the organization, as Azure DevOps does.
    /// </summary>
    internal sealed class WorkItemBoard : IWorkspaceWorkItemProvider
    {
        public string Provider => "AzureDevOps";

        internal string Title { get; set; } = "Original board title";

        public Task<WorkspaceWorkItem> ResolveAsync(WorkspaceProviderConnection connection, string locator, CancellationToken cancellationToken) =>
            Task.FromResult(new WorkspaceWorkItem(locator, locator, Title,
                new Uri($"{connection.ServiceUrl.AbsoluteUri.TrimEnd('/')}/Sales/_workitems/edit/{locator}"), connection.ServiceUrl.AbsolutePath.Trim('/')));
    }
}
