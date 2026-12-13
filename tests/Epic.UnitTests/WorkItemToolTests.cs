using Epic.Connectors.Ado;
using Epic.Mcp;
using Epic.Modules.Workspace;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts.WorkItems;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;

namespace Epic.UnitTests;

[Property("Requirement", "ado-work-item-index-document")]
public sealed class WorkItemToolTests
{
    private readonly Source _source = new();
    private readonly Authorization _authorization = new();
    private WorkItemCall Sut => new(_source, _authorization);

    private static readonly Uri s_organization = new("https://dev.azure.com/example");

    [Test]
    public async Task Read_ReturnsCompleteEvidenceAndSourceFormatWithoutChoosingStorage()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        _source.Signal = cancellation.Token;

        // Act
        CallToolResult result = await Sut.Read(42, cancellation.Token);

        // Assert
        await Assert.That(result.IsError).IsNotEqualTo(true);
        await Assert.That(_source.Reads).IsEqualTo(1);
        await Assert.That(_authorization.Actions).IsEquivalentTo(new[] { "workspace.read" }, CollectionOrdering.Matching);
        await Assert.That(result.StructuredContent!.Value.GetProperty("workItemId").GetInt32()).IsEqualTo(42);
        await Assert.That(result.StructuredContent.Value.GetProperty("markdown").GetString()).IsEqualTo(Source.Markdown);
        await Assert.That(result.StructuredContent.Value.GetProperty("sourceUrl").GetString()).IsEqualTo(Source.Url);
        var instructions = ((await Assert.That(result.Content[0]).IsTypeOf<TextContentBlock>())!).Text;
        await Assert.That(instructions).StartsWith(Source.Instructions);
        await Assert.That(instructions).Contains("Return the dossier in the conversation.");
        await Assert.That(instructions).Contains("only when the user explicitly requests saving");
        await Assert.That(instructions).DoesNotContain("index_");
        await Assert.That(result.StructuredContent.Value.GetProperty("dossierTemplate").GetString()).IsEqualTo(Source.Template);
        // A client that hands only content to the model gets the work item itself, not the instructions alone.
        using var content = System.Text.Json.JsonDocument.Parse(((TextContentBlock)result.Content[^1]).Text);
        await Assert.That(content.RootElement.GetProperty("markdown").GetString()).IsEqualTo(Source.Markdown);
    }

    [Test]
    [Arguments(0)]
    [Arguments(-1)]
    public async Task Read_InvalidIdFailsBeforeProviderAccess(int id)
    {
        // Arrange

        // Act
        CallToolResult result = await Sut.Read(id, CancellationToken.None);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(_source.Reads).IsEqualTo(0);
    }

    [Test]
    public async Task Read_DeniedPermissionDoesNotFetchSourceEvidence()
    {
        // Arrange

        _authorization.Denied = true;

        // Act
        CallToolResult result = await Sut.Read(42, CancellationToken.None);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).Contains("not authorized");
        await Assert.That(_source.Reads).IsEqualTo(0);
        await Assert.That(result.StructuredContent).IsNull();
    }

    [Test]
    public async Task Read_ProviderFailureReturnsNoPartialMarkdown()
    {
        // Arrange
        _source.Failure = new WorkItemReportAccessException("Complete work item context is unavailable.");

        // Act
        CallToolResult result = await Sut.Read(42, CancellationToken.None);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(result.StructuredContent).IsNull();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).IsEqualTo("Complete work item context is unavailable.");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task Read_CancellationPropagatesWithoutReturningPartialSource(bool beforeRead)
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        _source.Signal = cancellation.Token;
        _source.Failure = new OperationCanceledException(cancellation.Token);
        if (beforeRead)
        {
            cancellation.Cancel();
        }

        // Act
        Func<Task> act = () => Sut.Read(42, cancellation.Token);

        // Assert
        await Assert.That(act).Throws<OperationCanceledException>();
        await Assert.That(_source.Reads).IsEqualTo(beforeRead ? 0 : 1);
    }

    [Test]
    public async Task Read_MissingOrganizationReportsSettingsBeforeCredentialOrNetworkAccess()
    {
        // Arrange
        IWorkItemReportService source = FixedProviderCredentials.CreateAdo(_ => ValueTask.FromResult<Uri?>(null), () => throw new InvalidOperationException("Credentials were requested.")).WorkItems;

        // Act
        CallToolResult result = await new WorkItemCall(source, _authorization).Read(42, CancellationToken.None);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).Contains("organization in Settings");
    }

    [Test]
    public async Task Read_UntrustedOrganization_ReportsErrorBeforeCredentialAccess()
    {
        // Arrange
        IWorkItemReportService source = FixedProviderCredentials.CreateAdo(_ => ValueTask.FromResult<Uri?>(new Uri("https://untrusted.example/contoso")),
            () => throw new InvalidOperationException("Credentials were requested.")).WorkItems;

        // Act
        CallToolResult result = await new WorkItemCall(source, _authorization).Read(42, CancellationToken.None);

        // Assert
        await Assert.That(result.IsError).IsTrue();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task Read_MissingCredentialsReportsHostConfigurationWithoutNetworkAccess(string? token)
    {
        // Arrange
        IWorkItemReportService source = FixedProviderCredentials.CreateAdo(_ => ValueTask.FromResult<Uri?>(s_organization), () => token,
            "Set EPIC_ADO_PAT on the Epic host with Azure DevOps code and work item read access.").WorkItems;

        // Act
        CallToolResult result = await new WorkItemCall(source, _authorization).Read(42, CancellationToken.None);

        // Assert
        await Assert.That(result.IsError).IsTrue();
        await Assert.That(((await Assert.That(result.Content.Single()).IsTypeOf<TextContentBlock>())!).Text).Contains("EPIC_ADO_PAT");
    }


    private sealed record WorkItemCall(IWorkItemReportService Source, ICapabilityAuthorization Authorization)
    {
        internal Task<CallToolResult> Read(int workItemId, CancellationToken token) =>
            RegisteredTools.InvokeAsync(new WorkspaceModule(NoDatabase.Path), services =>
            {
                services.AddSingleton(new WorkItemReports(Source));
                services.AddSingleton(Authorization);
            }, "workspace_work_item_read", new { workItemId }, token);
    }
    private sealed class Source : IWorkItemReportService
    {
        internal const string Template = "# Source report: <title>\r\n\r\n## Source evidence";
        internal const string Instructions = "Use the source report format and cite the evidence.";
        internal const string Url = "https://dev.azure.com/example/Project/_workitems/edit/42";
        internal const string Markdown = "# User Story 42: Checkout\r\n\r\n## Acceptance criteria\r\nA valid order is accepted.\r\n\r\n## Test Case 43\r\n1. Place the order.\r\n";
        internal CancellationToken Signal { get; set; }
        internal Exception? Failure { get; set; }
        internal int Reads { get; private set; }

        public async Task<WorkItemReportDto> GenerateReportAsync(int workItemId, CancellationToken cancellationToken)
        {
            Reads++;
            await Assert.That(workItemId).IsEqualTo(42);
            await Assert.That(cancellationToken).IsEqualTo(Signal);
            if (Failure is not null)
            {
                throw Failure;
            }

            return new WorkItemReportDto(42, "Checkout", Url, Markdown, Template, Instructions);
        }
    }

    private sealed class Authorization : ICapabilityAuthorization
    {
        internal bool Denied { get; set; }
        internal string? DeniedAction { get; init; }
        internal List<string> Actions { get; } = [];
        public bool Allows(string action) => !Denied && action != DeniedAction;
        public void Demand(string action)
        {
            Actions.Add(action);
            if (!Allows(action))
            {
                throw new CapabilityDeniedException(action);
            }
        }
    }

}
