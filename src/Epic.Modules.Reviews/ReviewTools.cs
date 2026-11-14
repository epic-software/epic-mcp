using System.ComponentModel;
using System.Text.Json;
using Epic.Mcp;
using Epic.Reviews;
using Epic.Reviews.Contracts;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Contributes the Reviews-owned tools to the selected Workspace app.
/// </summary>
internal sealed class ReviewTools(IReviewQueryService catalog, IFlagDecisionService review, IFindingCommentService comments,
    ICapabilityAuthorization authorization)
{
    private const string ListName = "workspace_findings_list";
    private const string DecideName = "workspace_flag_decide";
    private const string FindingDetailName = "reviews_finding_detail";
    private const string FlagDetailName = "reviews_flag_detail";
    private const string PostCommentName = "reviews_finding_comment_post";

    /// <summary>
    /// Declares the primitives only when Reviews can attach to Workspace.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } = [new("tool", ListName), new("tool", DecideName), new("tool", FindingDetailName), new("tool", FlagDetailName), new("tool", PostCommentName)];

    /// <summary>
    /// Binds the tools to the app resource that Workspace contributes.
    /// </summary>
    internal static void Register(IMcpServerBuilder server, string resourceUri) =>
        server.WithTools([Create(nameof(ListFindings), resourceUri), Create(nameof(DecideFlag), resourceUri), Create(nameof(FindFinding), resourceUri), Create(nameof(FindFlag), resourceUri), Create(nameof(PostComment), resourceUri)]);

    /// <summary>
    /// Requires write permission before resolving a Finding or dispatching an external comment.
    /// </summary>
    [McpServerTool(Name = PostCommentName, ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Posts the exact Finding comment to its retained Azure DevOps or GitHub pull request. Reuse the operation key and payload after response loss. Leave placement null for a general PR comment.")]
    public async Task<CallToolResult> PostComment(Guid workspaceId, string findingId, string revisionId, Guid operationKey,
        string body, CancellationToken cancellationToken, Epic.Reviews.Contracts.Comments.CommentAnchorDto? placement = null)
    {
        authorization.Demand("workspace.write");
        authorization.Demand("reviews.register");
        return await Execute(() => comments.PostAsync(new(workspaceId, findingId, revisionId, operationKey, body, placement), cancellationToken));
    }

    /// <summary>
    /// Reads the review inventory under both modules' permissions.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories define review scope.</param>
    /// <param name="cancellationToken">Cancels the snapshot read.</param>
    /// <param name="pageSize">The maximum items per collection, from 1 through 100 inclusive.</param>
    /// <param name="findingCursor">The previous Finding page's exclusive display-number cursor, or null to start with the latest.</param>
    /// <param name="flagCursor">The independent Flag cursor, or null to start with the latest.</param>
    /// <returns>Finding and Flag summary pages from the same committed state.</returns>
    [McpServerTool(Name = ListName, ReadOnly = true, Destructive = false)]
    [Description("Lists Findings and Flags for repositories registered in the selected workspace.")]
    public async Task<CallToolResult> ListFindings(Guid workspaceId, CancellationToken cancellationToken, int pageSize = 50, long? findingCursor = null, long? flagCursor = null)
    {
        authorization.Demand("workspace.read");
        authorization.Demand("reviews.query");
        return await Execute(() => catalog.ReadAsync(new(workspaceId, pageSize, findingCursor, flagCursor), cancellationToken));
    }

    /// <summary>
    /// Applies the decision selected by the Workspace user.
    /// </summary>
    /// <remarks>
    /// Uses the host user name for explicit decision attribution. Identical verdicts return the original
    /// committed receipt; opposing verdicts become MCP conflicts. No provider comments are posted.
    /// </remarks>
    [McpServerTool(Name = DecideName, ReadOnly = false, Destructive = false)]
    [Description("Accepts or dismisses one raised Flag in the local review.")]
    public async Task<CallToolResult> DecideFlag(Guid workspaceId, string flagId, FlagVerdict verdict, CancellationToken cancellationToken)
    {
        authorization.Demand("workspace.write");
        authorization.Demand("reviews.register");
        return await Execute(() => review.DecideAsync(new(workspaceId, flagId, verdict, Environment.UserName), cancellationToken));
    }

    /// <summary>
    /// Loads validated Finding evidence only after an explicit detail request.
    /// </summary>
    [McpServerTool(Name = FindingDetailName, ReadOnly = true, Destructive = false)]
    [Description("Reads both pinned evidence revisions of one Finding in the selected workspace.")]
    public async Task<CallToolResult> FindFinding(Guid workspaceId, string findingId, CancellationToken cancellationToken)
    {
        DemandRead();
        return await Execute(async () => await catalog.FindFindingAsync(workspaceId, findingId, cancellationToken)
            ?? throw new McpException("Finding does not exist in the selected workspace."));
    }

    /// <summary>
    /// Loads retained Flag evidence independently of its terminal verdict.
    /// </summary>
    [McpServerTool(Name = FlagDetailName, ReadOnly = true, Destructive = false)]
    [Description("Reads retained evidence and decision provenance for one Flag in the selected workspace.")]
    public async Task<CallToolResult> FindFlag(Guid workspaceId, string flagId, CancellationToken cancellationToken)
    {
        DemandRead();
        return await Execute(async () => await catalog.FindFlagAsync(workspaceId, flagId, cancellationToken)
            ?? throw new McpException("Flag does not exist in the selected workspace."));
    }

    private void DemandRead()
    {
        authorization.Demand("workspace.read");
        authorization.Demand("reviews.read");
    }

    private static McpServerTool Create(string method, string resourceUri)
    {
        var tool = McpServerTool.Create(typeof(ReviewTools).GetMethod(method)!,
            context => ActivatorUtilities.CreateInstance<ReviewTools>(context.Services!));
#pragma warning disable MCPEXP003 // Use the metadata API already used by the Workspace app.
        McpApps.SetAppUi(tool, new() { ResourceUri = resourceUri, Visibility = [McpUiToolVisibility.App] });
#pragma warning restore MCPEXP003
        return tool;
    }

    private static async Task<CallToolResult> Execute<T>(Func<Task<T>> operation)
    {
        try { return Result(await operation()); }
        catch (Exception error) when (error is FlagNotFoundException or FlagDecisionConflictException or ReviewStorageException or ArgumentException)
        {
            throw new McpException(error.Message, error);
        }
    }

    private static CallToolResult Result<T>(T value) => new()
    {
        StructuredContent = JsonSerializer.SerializeToElement(value, ModuleContract.Json),
        Content = []
    };
}
