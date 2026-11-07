using System.ComponentModel;
using System.Text.Json;
using Epic.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Labs.Findings;

/// <summary>Contributes the Findings-backed review tools to the selected Workspace app.</summary>
internal sealed class WorkspaceReviewTools(IWorkspaceReviewCatalog catalog, IWorkspaceFlagReview review,
    ICapabilityAuthorization authorization)
{
    private const string ListName = "workspace_findings_list";
    private const string DecideName = "workspace_flag_decide";

    /// <summary>Declares the primitives only when Findings can attach to Workspace.</summary>
    internal static IReadOnlyList<McpFeature> Features { get; } = [new("tool", ListName), new("tool", DecideName)];

    /// <summary>Binds the tools to the app resource that Workspace contributes.</summary>
    internal static void Register(IMcpServerBuilder server, string resourceUri) =>
        server.WithTools([Create(nameof(ListFindings), resourceUri), Create(nameof(DecideFlag), resourceUri)]);

    /// <summary>Reads the review inventory under both modules' permissions.</summary>
    [McpServerTool(Name = ListName, ReadOnly = true, Destructive = false)]
    [Description("Lists persisted Findings and their optional pull request numbers.")]
    public async Task<CallToolResult> ListFindings(CancellationToken cancellationToken)
    {
        authorization.Demand("workspace.read");
        authorization.Demand("findings.query");
        return Result(new
        {
            findings = await catalog.ReadFindingsAsync(cancellationToken),
            flags = await catalog.ReadFlagsAsync(cancellationToken)
        });
    }

    /// <summary>Applies the decision selected by the Workspace user.</summary>
    [McpServerTool(Name = DecideName, ReadOnly = false, Destructive = false)]
    [Description("Accepts or dismisses one raised Flag in the local review.")]
    public async Task<CallToolResult> DecideFlag(string id, bool accept, CancellationToken cancellationToken)
    {
        authorization.Demand("workspace.write");
        authorization.Demand("findings.register");
        var findingId = await review.DecideAsync(id, accept, Environment.UserName, DateTimeOffset.UtcNow, cancellationToken);
        return Result(new { saved = true, findingId });
    }

    private static McpServerTool Create(string method, string resourceUri)
    {
        var tool = McpServerTool.Create(typeof(WorkspaceReviewTools).GetMethod(method)!,
            context => ActivatorUtilities.CreateInstance<WorkspaceReviewTools>(context.Services!));
#pragma warning disable MCPEXP003 // Use the metadata API already used by the Workspace app.
        McpApps.SetAppUi(tool, new() { ResourceUri = resourceUri, Visibility = [McpUiToolVisibility.App] });
#pragma warning restore MCPEXP003
        return tool;
    }

    private static CallToolResult Result<T>(T value) => new()
    {
        StructuredContent = JsonSerializer.SerializeToElement(value, ModuleContract.Json),
        Content = []
    };
}
