using System.ComponentModel;
using Epic.Mcp;
using Epic.Reviews.Contracts;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Contributes the Reviews-owned tools to the selected Workspace app.
/// </summary>
/// <remarks>
/// Every tool demands its Workspace and Reviews capabilities through <see cref="ReviewsToolEnvelope"/>, so a
/// denied capability, a missing Finding or Flag, a conflicting decision, a storage fault and invalid input all
/// return error results with a caller-readable message; cancellation and programming errors propagate.
/// </remarks>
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

    private static ToolEnvelope Envelope => ReviewsToolEnvelope.Instance;

    /// <summary>
    /// Binds the tools to the app resource that Workspace contributes.
    /// </summary>
    /// <param name="server">Host-owned SDK builder.</param>
    /// <param name="resourceUri">App resource the tools attach to.</param>
    internal static void Register(IMcpServerBuilder server, string resourceUri) =>
        server.WithTools([Create(nameof(ListFindings), resourceUri), Create(nameof(DecideFlag), resourceUri), Create(nameof(FindFinding), resourceUri), Create(nameof(FindFlag), resourceUri), Create(nameof(PostComment), resourceUri)]);

    /// <summary>
    /// Requires Workspace write and Reviews publish permission before resolving a Finding or dispatching an external comment.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories define review scope.</param>
    /// <param name="findingId">Retained Finding identity.</param>
    /// <param name="revisionId">Revision whose evidence the comment cites.</param>
    /// <param name="operationKey">Caller-owned replay identity for the publication.</param>
    /// <param name="body">Exact comment text.</param>
    /// <param name="cancellationToken">Cancels before dispatch; a dispatched comment is never recalled.</param>
    /// <param name="placement">Optional file anchor; null posts a general pull request comment.</param>
    /// <returns>The publication receipt, or an error result.</returns>
    [McpServerTool(Name = PostCommentName, ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Posts the exact Finding comment to its retained Azure DevOps or GitHub pull request. Reuse the operation key and payload after response loss. Leave placement null for a general PR comment.")]
    public Task<CallToolResult> PostComment(Guid workspaceId, string findingId, string revisionId, Guid operationKey,
        string body, CancellationToken cancellationToken, Epic.Reviews.Contracts.Comments.CommentAnchorDto? placement = null) =>
        Envelope.RunAsync(authorization, [ReviewsActions.WorkspaceWrite, ReviewsActions.Publish], async () =>
            ToolResults.Ok(await comments.PostAsync(new(workspaceId, findingId, revisionId, operationKey, body, placement), cancellationToken))).AsTask();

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
    public Task<CallToolResult> ListFindings(Guid workspaceId, CancellationToken cancellationToken, int pageSize = 50, long? findingCursor = null, long? flagCursor = null) =>
        Envelope.RunAsync(authorization, [ReviewsActions.WorkspaceRead, ReviewsActions.Query], async () =>
            ToolResults.Ok(await catalog.ReadAsync(new(workspaceId, pageSize, findingCursor, flagCursor), cancellationToken))).AsTask();

    /// <summary>
    /// Applies the decision selected by the Workspace user.
    /// </summary>
    /// <remarks>
    /// Uses the host user name for explicit decision attribution. Identical verdicts return the original
    /// committed receipt; opposing verdicts become conflict errors. No provider comments are posted.
    /// </remarks>
    /// <param name="workspaceId">The workspace whose registered repositories define review scope.</param>
    /// <param name="flagId">Retained Flag identity.</param>
    /// <param name="verdict">Accept or dismiss.</param>
    /// <param name="cancellationToken">Cancels before the decision commits.</param>
    /// <returns>The decision receipt, or an error result.</returns>
    [McpServerTool(Name = DecideName, ReadOnly = false, Destructive = false)]
    [Description("Accepts or dismisses one raised Flag in the local review.")]
    public Task<CallToolResult> DecideFlag(Guid workspaceId, string flagId, FlagVerdict verdict, CancellationToken cancellationToken) =>
        Envelope.RunAsync(authorization, [ReviewsActions.WorkspaceWrite, ReviewsActions.Register], async () =>
            ToolResults.Ok(await review.DecideAsync(new(workspaceId, flagId, verdict, Environment.UserName), cancellationToken))).AsTask();

    /// <summary>
    /// Loads validated Finding evidence only after an explicit detail request.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories define review scope.</param>
    /// <param name="findingId">Retained Finding identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Both pinned evidence revisions, or an error result when the Finding is absent.</returns>
    [McpServerTool(Name = FindingDetailName, ReadOnly = true, Destructive = false)]
    [Description("Reads both pinned evidence revisions of one Finding in the selected workspace.")]
    public Task<CallToolResult> FindFinding(Guid workspaceId, string findingId, CancellationToken cancellationToken) =>
        Envelope.RunAsync(authorization, [ReviewsActions.WorkspaceRead, ReviewsActions.Read], async () =>
            await catalog.FindFindingAsync(workspaceId, findingId, cancellationToken) is { } detail
                ? ToolResults.Ok(detail)
                : ToolResults.Error("Finding does not exist in the selected workspace.")).AsTask();

    /// <summary>
    /// Loads retained Flag evidence independently of its terminal verdict.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories define review scope.</param>
    /// <param name="flagId">Retained Flag identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Retained evidence and decision provenance, or an error result when the Flag is absent.</returns>
    [McpServerTool(Name = FlagDetailName, ReadOnly = true, Destructive = false)]
    [Description("Reads retained evidence and decision provenance for one Flag in the selected workspace.")]
    public Task<CallToolResult> FindFlag(Guid workspaceId, string flagId, CancellationToken cancellationToken) =>
        Envelope.RunAsync(authorization, [ReviewsActions.WorkspaceRead, ReviewsActions.Read], async () =>
            await catalog.FindFlagAsync(workspaceId, flagId, cancellationToken) is { } detail
                ? ToolResults.Ok(detail)
                : ToolResults.Error("Flag does not exist in the selected workspace.")).AsTask();

    private static McpServerTool Create(string method, string resourceUri)
    {
        var tool = McpServerTool.Create(typeof(ReviewTools).GetMethod(method)!,
            context => ActivatorUtilities.CreateInstance<ReviewTools>(context.Services!));
#pragma warning disable MCPEXP003 // Use the metadata API already used by the Workspace app.
        McpApps.SetAppUi(tool, new() { ResourceUri = resourceUri, Visibility = [McpUiToolVisibility.App] });
#pragma warning restore MCPEXP003
        return tool;
    }
}
