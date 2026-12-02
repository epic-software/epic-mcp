using Epic.Connectors.Ado;
using Epic.Mcp;
using Epic.Modules.Workspace;
using Epic.Testing;
using Epic.Workspace;
using Epic.Workspace.Contracts.WorkItems;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "ado-work-item-index-document")]
public sealed class WorkItemToolTests
{
    private static readonly Uri s_organization = new("https://dev.azure.com/example");

    [Fact]
    public async Task Read_ReturnsCompleteEvidenceAndSourceFormatWithoutChoosingStorage()
    {
        using var cancellation = new CancellationTokenSource();
        var source = new Source { Signal = cancellation.Token };
        var authorization = new Authorization();
        CallToolResult result = await CreateTools(source, authorization).Read(42, cancellation.Token);
        Assert.NotEqual(true, result.IsError);
        Assert.Equal(1, source.Reads);
        Assert.Equal(new[] { "workspace.read" }, authorization.Actions);
        Assert.Equal(42, result.StructuredContent!.Value.GetProperty("workItemId").GetInt32());
        Assert.Equal(Source.Markdown, result.StructuredContent.Value.GetProperty("markdown").GetString());
        Assert.Equal(Source.Url, result.StructuredContent.Value.GetProperty("sourceUrl").GetString());
        var instructions = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.StartsWith(Source.Instructions, instructions);
        Assert.Contains("Return the dossier in the conversation.", instructions);
        Assert.Contains("only when the user explicitly requests saving", instructions);
        Assert.DoesNotContain("index_", instructions);
        Assert.Equal(Source.Template, result.StructuredContent.Value.GetProperty("dossierTemplate").GetString());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Read_InvalidIdFailsBeforeProviderAccess(int id)
    {
        var source = new Source();
        CallToolResult result = await CreateTools(source, new Authorization()).Read(id, CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Equal(0, source.Reads);
    }

    [Fact]
    public async Task Read_DeniedPermissionDoesNotFetchSourceEvidence()
    {
        var source = new Source();
        CallToolResult result = await CreateTools(source, new Authorization { Denied = true }).Read(42, CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Contains("not authorized", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Equal(0, source.Reads);
        Assert.Null(result.StructuredContent);
    }

    [Fact]
    public async Task Read_ProviderFailureReturnsNoPartialMarkdown()
    {
        var source = new Source { Failure = new WorkItemReportAccessException("Complete work item context is unavailable.") };
        CallToolResult result = await CreateTools(source, new Authorization()).Read(42, CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Null(result.StructuredContent);
        Assert.Equal("Complete work item context is unavailable.", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Read_CancellationPropagatesWithoutReturningPartialSource(bool beforeRead)
    {
        using var cancellation = new CancellationTokenSource();
        var source = new Source { Signal = cancellation.Token, Failure = new OperationCanceledException(cancellation.Token) };
        if (beforeRead)
        {
            cancellation.Cancel();
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateTools(source, new Authorization()).Read(42, cancellation.Token));
        Assert.Equal(beforeRead ? 0 : 1, source.Reads);
    }

    [Fact]
    public async Task Read_MissingOrganizationReportsSettingsBeforeCredentialOrNetworkAccess()
    {
        IWorkItemReportService source = AdoConnector.Create(_ => ValueTask.FromResult<Uri?>(null), () => throw new InvalidOperationException("Credentials were requested.")).WorkItems;
        CallToolResult result = await CreateTools(source, new Authorization()).Read(42, CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Contains("organization in Settings", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Fact]
    public async Task Read_UntrustedOrganization_ReportsErrorBeforeCredentialAccess()
    {
        IWorkItemReportService source = AdoConnector.Create(_ => ValueTask.FromResult<Uri?>(new Uri("https://untrusted.example/contoso")),
            () => throw new InvalidOperationException("Credentials were requested.")).WorkItems;

        CallToolResult result = await CreateTools(source, new Authorization()).Read(42, CancellationToken.None);

        Assert.True(result.IsError);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Read_MissingCredentialsReportsHostConfigurationWithoutNetworkAccess(string? token)
    {
        IWorkItemReportService source = AdoConnector.Create(_ => ValueTask.FromResult<Uri?>(s_organization), () => token,
            "Set EPIC_ADO_PAT on the Epic host with Azure DevOps code and work item read access.").WorkItems;
        CallToolResult result = await CreateTools(source, new Authorization()).Read(42, CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Contains("EPIC_ADO_PAT", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    private static WorkItemCall CreateTools(IWorkItemReportService source, Authorization authorization) => new(source, authorization);

    private sealed record WorkItemCall(IWorkItemReportService Source, ICapabilityAuthorization Authorization)
    {
        internal Task<CallToolResult> Read(int workItemId, CancellationToken token) =>
            RegisteredTools.InvokeAsync(new WorkspaceModule(), services =>
            {
                services.AddSingleton(new WorkItemReports(Source));
                services.AddSingleton(Authorization);
            }, "open_work_item", new { workItemId }, token);
    }
    private sealed class Source : IWorkItemReportService
    {
        internal const string Template = "# Source report: <title>\r\n\r\n## Source evidence";
        internal const string Instructions = "Use the source report format and cite the evidence.";
        internal const string Url = "https://dev.azure.com/example/Project/_workitems/edit/42";
        internal const string Markdown = "# User Story 42: Checkout\r\n\r\n## Acceptance criteria\r\nA valid order is accepted.\r\n\r\n## Test Case 43\r\n1. Place the order.\r\n";
        internal CancellationToken Signal { get; init; }
        internal Exception? Failure { get; init; }
        internal int Reads { get; private set; }

        public Task<WorkItemReportDto> GenerateReportAsync(int workItemId, CancellationToken cancellationToken)
        {
            Reads++;
            Assert.Equal(42, workItemId);
            Assert.Equal(Signal, cancellationToken);
            if (Failure is not null)
            {
                throw Failure;
            }

            return Task.FromResult(new WorkItemReportDto(42, "Checkout", Url, Markdown, Template, Instructions));
        }
    }

    private sealed class Authorization : ICapabilityAuthorization
    {
        internal bool Denied { get; init; }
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
