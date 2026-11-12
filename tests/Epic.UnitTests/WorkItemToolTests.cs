using Epic.Providers.Contracts.WorkItems;
using Epic.Ado.Connector.Work;
using Epic.Labs.Workspace;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using Xunit;

namespace Epic.UnitTests;

[Trait("Requirement", "ado-work-item-index-document")]
public sealed class WorkItemToolTests
{
    private static readonly Uri Organization = new("https://dev.azure.com/example");

    [Fact]
    public async Task Read_ReturnsCompleteMarkdownProvenanceAndIndexHandoff()
    {
        using var cancellation = new CancellationTokenSource();
        var source = new Source { Signal = cancellation.Token };
        var authorization = new Authorization();
        var result = await CreateTools(source, authorization).Read(42, cancellation.Token);
        Assert.NotEqual(true, result.IsError);
        Assert.Equal(1, source.Reads);
        Assert.Equal(new[] { "workspace.read" }, authorization.Actions);
        Assert.Equal(42, result.StructuredContent!.Value.GetProperty("workItemId").GetInt32());
        Assert.Equal(Source.Markdown, result.StructuredContent.Value.GetProperty("markdown").GetString());
        Assert.Equal(Source.Url, result.StructuredContent.Value.GetProperty("sourceUrl").GetString());
        var instructions = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("index_catalog", instructions);
        Assert.Contains("index_work_item_dossier_save", instructions);
        Assert.Contains("Sourced?", instructions);
        const string expectedTemplate = """
            # Dossier: <title>

            ## Executive summary

            ## Facts
            | Id | Claim | Value | Valid for | Page | Sourced? |
            | --- | --- | --- | --- | --- | --- |

            # Requirements
            | Id | Claim | Value | Valid for | Page | Sourced? |
            | --- | --- | --- | --- | --- | --- |

            ## People
            | Name | Role and organization | What they did or said |
            | --- | --- | --- |

            ## Opinions
            | Holder | Position | Page |
            | --- | --- | --- |
            """;
        Assert.Equal(expectedTemplate.ReplaceLineEndings("\r\n"),
            result.StructuredContent.Value.GetProperty("dossierTemplate").GetString());
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, "index.read")]
    [InlineData(true, "index.write")]
    public async Task Read_WithoutUsableIndexActions_ReturnsDossierInstructionsForConversation(bool indexSelected, string? deniedAction)
    {
        var authorization = new Authorization { DeniedAction = deniedAction };
        var result = await CreateTools(new Source(), authorization, indexSelected).Read(42, CancellationToken.None);

        Assert.NotEqual(true, result.IsError);
        Assert.Equal(Source.Markdown, result.StructuredContent!.Value.GetProperty("markdown").GetString());
        Assert.StartsWith("# Dossier:", result.StructuredContent.Value.GetProperty("dossierTemplate").GetString());
        var instructions = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
        Assert.Contains("Return the dossier in the conversation.", instructions);
        Assert.DoesNotContain("index_catalog", instructions);
        Assert.DoesNotContain("index_work_item_dossier_save", instructions);
        Assert.Equal(new[] { "workspace.read" }, authorization.Actions);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Read_InvalidIdFailsBeforeProviderAccess(int id)
    {
        var source = new Source();
        var result = await CreateTools(source, new Authorization()).Read(id, CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Equal(0, source.Reads);
    }

    [Fact]
    public async Task Read_DeniedPermissionDoesNotFetchSourceEvidence()
    {
        var source = new Source();
        var result = await CreateTools(source, new Authorization { Denied = true }).Read(42, CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Contains("not authorized", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
        Assert.Equal(0, source.Reads);
        Assert.Null(result.StructuredContent);
    }

    [Fact]
    public async Task Read_ProviderFailureReturnsNoPartialMarkdown()
    {
        var source = new Source { Failure = new WorkItemReportAccessException("Complete work item context is unavailable.") };
        var result = await CreateTools(source, new Authorization()).Read(42, CancellationToken.None);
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
        if (beforeRead) cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => CreateTools(source, new Authorization()).Read(42, cancellation.Token));
        Assert.Equal(beforeRead ? 0 : 1, source.Reads);
    }

    [Fact]
    public async Task Read_MissingOrganizationReportsSettingsBeforeCredentialOrNetworkAccess()
    {
        var source = new AdoWorkItemReportService(_ => null, () => throw new InvalidOperationException("Credentials were requested."));
        var result = await CreateTools(source, new Authorization()).Read(42, CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Contains("organization in Settings", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Read_MissingCredentialsReportsHostConfigurationWithoutNetworkAccess(string? token)
    {
        var source = new AdoWorkItemReportService(_ => Organization, () => token);
        var result = await CreateTools(source, new Authorization()).Read(42, CancellationToken.None);
        Assert.True(result.IsError);
        Assert.Contains("EPIC_ADO_PAT", Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text);
    }

    private static WorkItemTools CreateTools(IWorkItemReportService source, Authorization authorization, bool indexSelected = true) =>
        new(new WorkItemReports(source), authorization, new Capabilities(indexSelected));

    private sealed class Capabilities(bool indexSelected) : ICapabilityAvailability
    {
        public bool Exists(string action) => indexSelected && action is "index.read" or "index.write";
    }

    private sealed class Source : IWorkItemReportService
    {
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
            if (Failure is not null) throw Failure;
            return Task.FromResult(new WorkItemReportDto(42, "Checkout", Url, Markdown));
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
            if (!Allows(action)) throw new UnauthorizedAccessException();
        }
    }

}
