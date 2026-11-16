using System.ComponentModel;
using Epic.Mcp;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Contributes the Reviews-owned tools to the selected Workspace app.
/// </summary>
/// <remarks>
/// Every tool demands its Workspace and Reviews capabilities first. A denied capability, a missing Finding or
/// Flag, a conflicting decision, a storage fault and invalid input all return error results with a
/// caller-readable message; cancellation and programming errors propagate. An instance serves one call.
/// </remarks>
/// <param name="catalog">The review inventory and detail reads.</param>
/// <param name="decisions">The Flag decision use case.</param>
/// <param name="comments">The Finding comment publication use case.</param>
/// <param name="actor">Names who decides a Flag.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
internal sealed class ReviewTools(IReviewQueryService catalog, IFlagDecisionService decisions, IFindingCommentService comments,
    IDecisionActor actor, ICapabilityAuthorization authorization)
{
    private const string ListName = "workspace_findings_list";
    private const string DecideName = "workspace_flag_decide";
    private const string FindingDetailName = "reviews_finding_detail";
    private const string FlagDetailName = "reviews_flag_detail";
    private const string PostCommentName = "reviews_finding_comment_post";

    /// <summary>
    /// Declares the tools this class registers when Reviews can attach to Workspace.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } =
        [new("tool", ListName), new("tool", DecideName), new("tool", FindingDetailName), new("tool", FlagDetailName), new("tool", PostCommentName)];

    /// <summary>
    /// Binds the tools to the app resource that Workspace contributes.
    /// </summary>
    /// <param name="server">Host-owned SDK builder.</param>
    /// <param name="resourceUri">App resource the tools attach to.</param>
    internal static void Register(IMcpServerBuilder server, string resourceUri)
    {
        string[] methods = [nameof(ListFindingsAsync), nameof(DecideFlagAsync), nameof(FindFindingAsync), nameof(FindFlagAsync), nameof(PostCommentAsync)];
        server.WithTools(methods.Select(method =>
        {
            var tool = McpServerTool.Create(typeof(ReviewTools).GetMethod(method)!,
                context => ActivatorUtilities.CreateInstance<ReviewTools>(context.Services!));
            McpApps.SetAppUi(tool, new() { ResourceUri = resourceUri, Visibility = [McpUiToolVisibility.App] });
            return tool;
        }));
    }

    /// <summary>
    /// Posts the exact Finding comment to its retained pull request.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories define review scope.</param>
    /// <param name="findingId">Retained Finding identity.</param>
    /// <param name="revisionId">Revision whose evidence the comment cites.</param>
    /// <param name="operationKey">Caller-owned replay identity for the publication.</param>
    /// <param name="body">Exact comment text.</param>
    /// <param name="placement">Optional file anchor; null posts a general pull request comment.</param>
    /// <param name="cancellationToken">Cancels before dispatch; a dispatched comment is never recalled.</param>
    /// <returns>The publication receipt, or an error result.</returns>
    [McpServerTool(Name = PostCommentName, ReadOnly = false, Destructive = false, Idempotent = true)]
    [Description("Posts the exact Finding comment to its retained Azure DevOps or GitHub pull request. Reuse the operation key and payload after response loss. Leave placement null for a general PR comment.")]
    public Task<CallToolResult> PostCommentAsync(Guid workspaceId, string findingId, string revisionId, Guid operationKey,
        string body, CommentAnchorDto? placement = null, CancellationToken cancellationToken = default) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.WorkspaceWrite, ReviewsActions.Publish], () =>
            comments.PostAsync(new PostFindingComment(workspaceId, findingId, revisionId, operationKey, body, placement), cancellationToken));

    /// <summary>
    /// Reads one page of Findings and one page of Flags from the same committed state.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories define review scope.</param>
    /// <param name="pageSize">The maximum items per collection, from 1 through 100 inclusive.</param>
    /// <param name="findingCursor">The previous Finding page's exclusive display-number cursor, or null to start with the latest.</param>
    /// <param name="flagCursor">The independent Flag cursor, or null to start with the latest.</param>
    /// <param name="cancellationToken">Cancels the snapshot read.</param>
    /// <returns>Finding and Flag summary pages, or an error result.</returns>
    [McpServerTool(Name = ListName, ReadOnly = true, Destructive = false)]
    [Description("Lists Findings and Flags for repositories registered in the selected workspace.")]
    public Task<CallToolResult> ListFindingsAsync(Guid workspaceId, int pageSize = 50, long? findingCursor = null, long? flagCursor = null,
        CancellationToken cancellationToken = default) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.WorkspaceRead, ReviewsActions.Query], () =>
            catalog.ReadAsync(new ReviewQuery(workspaceId, pageSize, findingCursor, flagCursor), cancellationToken));

    /// <summary>
    /// Accepts or dismisses one raised Flag on behalf of the deciding actor.
    /// </summary>
    /// <remarks>
    /// An identical verdict returns the original committed receipt; an opposing verdict is a conflict.
    /// No provider comment is posted.
    /// </remarks>
    /// <param name="workspaceId">The workspace whose registered repositories define review scope.</param>
    /// <param name="flagId">Retained Flag identity.</param>
    /// <param name="expectedRevisionId">The evidence revision the reviewer loaded.</param>
    /// <param name="verdict">Accept or dismiss.</param>
    /// <param name="cancellationToken">Cancels before the decision commits.</param>
    /// <returns>The decision receipt, or an error result.</returns>
    [McpServerTool(Name = DecideName, ReadOnly = false, Destructive = false)]
    [Description("Accepts or dismisses one raised Flag in the local review.")]
    public Task<CallToolResult> DecideFlagAsync(Guid workspaceId, string flagId, string expectedRevisionId, FlagVerdict verdict, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.WorkspaceWrite, ReviewsActions.Register], () =>
            decisions.DecideAsync(new DecideFlag(workspaceId, flagId, expectedRevisionId, verdict, actor.Name), cancellationToken));

    /// <summary>
    /// Reads both pinned evidence revisions of one Finding.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories define review scope.</param>
    /// <param name="findingId">Retained Finding identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Both pinned evidence revisions, or an error result when the Finding is absent.</returns>
    [McpServerTool(Name = FindingDetailName, ReadOnly = true, Destructive = false)]
    [Description("Reads both pinned evidence revisions of one Finding in the selected workspace.")]
    public Task<CallToolResult> FindFindingAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.WorkspaceRead, ReviewsActions.Read], async () =>
            await catalog.FindFindingAsync(workspaceId, findingId, cancellationToken) is { } detail
                ? ToolResults.Ok(detail)
                : ToolResults.Error("Finding does not exist in the selected workspace."));

    /// <summary>
    /// Reads the retained evidence and decision provenance of one Flag.
    /// </summary>
    /// <param name="workspaceId">The workspace whose registered repositories define review scope.</param>
    /// <param name="flagId">Retained Flag identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Retained evidence and decision provenance, or an error result when the Flag is absent.</returns>
    [McpServerTool(Name = FlagDetailName, ReadOnly = true, Destructive = false)]
    [Description("Reads retained evidence and decision provenance for one Flag in the selected workspace.")]
    public Task<CallToolResult> FindFlagAsync(Guid workspaceId, string flagId, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.WorkspaceRead, ReviewsActions.Read], async () =>
            await catalog.FindFlagAsync(workspaceId, flagId, cancellationToken) is { } detail
                ? ToolResults.Ok(detail)
                : ToolResults.Error("Flag does not exist in the selected workspace."));
}
