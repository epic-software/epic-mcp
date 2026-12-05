using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Epic.Mcp;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Comments;
using Epic.Reviews.Contracts.Issues;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Reviews;

/// <summary>
/// Contributes the Reviews-owned tools to the selected Workspace app.
/// </summary>
/// <remarks>
/// <para>
/// Every tool demands its Workspace and Reviews capabilities first. A denied capability, a missing Finding or
/// Flag, a conflicting decision, a storage fault and invalid input all return error results with a
/// caller-readable message; cancellation and programming errors propagate. An instance serves one call.
/// </para>
/// <para>
/// Every tool here is visible to the app view only. An MCP Apps host keeps such tools from the model, and the
/// server refuses them to a client without the app view, so each call is a person's click in the app. The class
/// and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into the input
/// schema.
/// </para>
/// </remarks>
/// <param name="catalog">The review inventory and detail reads.</param>
/// <param name="decisions">The Flag decision use case.</param>
/// <param name="comments">The Finding comment publication use case.</param>
/// <param name="issues">The use case that opens an issue for a Finding.</param>
/// <param name="actor">Names who decides a Flag.</param>
/// <param name="authorization">Caller permission and operation-budget policy.</param>
internal sealed partial class ReviewTools(IReviewQueryService catalog, IFlagDecisionService decisions, IFindingCommentService comments,
    IFindingIssueService issues, IDecisionActor actor, ICapabilityAuthorization authorization)
{
    private const string ListName = "workspace_findings_list";
    private const string DecideName = "workspace_flag_decide";
    private const string FindingDetailName = "reviews_finding_detail";
    private const string FlagDetailName = "reviews_flag_detail";
    private const string PostCommentName = "reviews_finding_comment_post";
    private const string IssueTargetName = "reviews_finding_issue_target";
    private const string OpenIssueName = "reviews_finding_issue_open";

    /// <summary>
    /// Declares the tools this class registers when Reviews can attach to Workspace.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } =
    [
        new("tool", ListName), new("tool", DecideName), new("tool", FindingDetailName), new("tool", FlagDetailName),
        new("tool", PostCommentName), new("tool", IssueTargetName), new("tool", OpenIssueName)
    ];

    /// <summary>
    /// Binds the tools to the app resource that Workspace contributes, visible to the app view only.
    /// </summary>
    /// <remarks>
    /// The app-only visibility is what keeps a model from posting a comment or opening an issue: no other
    /// confirmation stands between the call and the provider. Widening it to the model needs a confirmation by the
    /// person first.
    /// </remarks>
    /// <param name="server">Host-owned SDK builder.</param>
    /// <param name="resourceUri">App resource the tools attach to.</param>
    internal static void Register(IMcpServerBuilder server, string resourceUri)
    {
        string[] methods =
        [
            nameof(ListFindingsAsync), nameof(DecideFlagAsync), nameof(FindFindingAsync), nameof(FindFlagAsync),
            nameof(PostCommentAsync), nameof(ReadIssueTargetAsync), nameof(OpenIssueAsync)
        ];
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
    /// <remarks>
    /// The tool is visible to the app view only, so a person clicked Post in the app. That visibility is what
    /// stands between a model and a comment published in the person's name: do not make it visible to the model
    /// without adding a confirmation by the person.
    /// </remarks>
    /// <param name="workspaceId">ID of the workspace whose registered repositories hold the Finding, from workspace_catalog.</param>
    /// <param name="findingId">Retained ID of the Finding (not its display ID), from workspace_findings_list.</param>
    /// <param name="revisionId">ID of the Finding evidence revision the comment cites: the current or the initial one, from reviews_finding_detail.</param>
    /// <param name="operationKey">A new GUID per comment. Send the same key and the same text again after a lost response; the comment is then not posted twice.</param>
    /// <param name="body">Exact comment text, posted as written.</param>
    /// <param name="placement">File and line range inside the cited code excerpt to attach the comment to; null posts a general pull request comment.</param>
    /// <param name="cancellationToken">Cancels before dispatch; a dispatched comment is never recalled.</param>
    /// <returns>The publication receipt, or an error result.</returns>
    [McpServerTool(Name = PostCommentName, Title = "Post a Finding comment", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(FindingCommentReceipt))]
    [Description("Posts the exact Finding comment to its retained Azure DevOps or GitHub pull request. Reuse the operation key and payload after response loss. Leave placement null for a general PR comment.")]
    public partial Task<CallToolResult> PostCommentAsync(Guid workspaceId, string findingId, string revisionId, Guid operationKey,
        string body, CommentAnchorDto? placement = null, CancellationToken cancellationToken = default) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.WorkspaceWrite, ReviewsActions.Publish], () =>
            comments.PostAsync(new PostFindingComment(workspaceId, findingId, revisionId, operationKey, body, placement), cancellationToken));

    /// <summary>
    /// Reads from the provider where the issue of a Finding would be opened and who could read it there.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace whose registered repositories hold the Finding, from workspace_catalog.</param>
    /// <param name="findingId">Retained ID of the Finding (not its display ID), from workspace_findings_list.</param>
    /// <param name="cancellationToken">Cancels admission and the provider read.</param>
    /// <returns>The repository, its visibility and whether it takes issues, or an error result.</returns>
    [McpServerTool(Name = IssueTargetName, Title = "Check a Finding issue target", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(FindingIssueTarget))]
    [Description("Verifies the repository and audience for a Finding's issue and retains a verified repository identity locally. Does not open an issue.")]
    public partial Task<CallToolResult> ReadIssueTargetAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.WorkspaceWrite, ReviewsActions.Publish], () =>
            issues.GetTargetAsync(workspaceId, findingId, cancellationToken));

    /// <summary>
    /// Opens one issue with the exact title and text in the repository the Finding belongs to.
    /// </summary>
    /// <remarks>
    /// The tool is visible to the app view only, so a person clicked Open issue in the app after seeing the
    /// audience. That visibility is what stands between a model and an issue published in the person's name: do
    /// not make it visible to the model without adding a confirmation by the person.
    /// </remarks>
    /// <param name="workspaceId">ID of the workspace whose registered repositories hold the Finding, from workspace_catalog.</param>
    /// <param name="findingId">Retained ID of the Finding (not its display ID), from workspace_findings_list.</param>
    /// <param name="revisionId">ID of the Finding evidence revision the issue describes: the current or the initial one, from reviews_finding_detail.</param>
    /// <param name="operationKey">A new GUID per issue. Send the same key and payload again after a lost response; the issue is then not opened twice.</param>
    /// <param name="title">Exact issue title: one line, at most 256 characters.</param>
    /// <param name="body">Exact issue text, at most 65536 characters.</param>
    /// <param name="confirmedVisibility">The visibility reviews_finding_issue_target reported and the person accepted; the call fails when the repository's visibility has changed since.</param>
    /// <param name="cancellationToken">Cancels before dispatch; a dispatched issue is never recalled.</param>
    /// <returns>The issue receipt, or an error result.</returns>
    [McpServerTool(Name = OpenIssueName, Title = "Open a Finding issue", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(FindingIssueReceipt))]
    [Description("Opens one GitHub issue with the exact title and text for a Finding, in the repository the Finding belongs to. Pass the visibility that the issue target reported. Reuse the operation key and payload after response loss.")]
    public partial Task<CallToolResult> OpenIssueAsync(Guid workspaceId, string findingId, string revisionId, Guid operationKey,
        string title, string body, RepositoryVisibility confirmedVisibility, CancellationToken cancellationToken = default) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.WorkspaceWrite, ReviewsActions.Publish], () =>
            issues.OpenAsync(new OpenFindingIssue(workspaceId, findingId, revisionId, operationKey, title, body, confirmedVisibility), cancellationToken));

    /// <summary>
    /// Reads one page of Findings and one page of Flags from the same committed state.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace whose registered repositories define the scope, from workspace_catalog.</param>
    /// <param name="pageSize">Most Findings and most Flags to return, each.</param>
    /// <param name="findingCursor">The nextCursor of the previous Findings page, to read the page after it; null starts with the newest Findings.</param>
    /// <param name="flagCursor">The nextCursor of the previous Flags page, to read the page after it; null starts with the newest Flags.</param>
    /// <param name="cancellationToken">Cancels the snapshot read.</param>
    /// <returns>Finding and Flag summary pages, or an error result.</returns>
    [McpServerTool(Name = ListName, Title = "List Findings and Flags", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(ReviewSnapshot))]
    [Description("Lists Findings and Flags for repositories registered in the selected workspace.")]
    public partial Task<CallToolResult> ListFindingsAsync(Guid workspaceId, [Range(1, 100)] int pageSize = 50, long? findingCursor = null,
        long? flagCursor = null, CancellationToken cancellationToken = default) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.WorkspaceRead, ReviewsActions.Query], () =>
            catalog.ReadAsync(new ReviewQuery(workspaceId, pageSize, findingCursor, flagCursor), cancellationToken));

    /// <summary>
    /// Accepts or dismisses one raised Flag on behalf of the deciding actor.
    /// </summary>
    /// <remarks>
    /// An identical verdict returns the original committed receipt; an opposing verdict is a conflict.
    /// No provider comment is posted.
    /// </remarks>
    /// <param name="workspaceId">ID of the workspace whose registered repositories hold the Flag, from workspace_catalog.</param>
    /// <param name="flagId">Retained ID of the Flag (not its display ID), from workspace_findings_list.</param>
    /// <param name="expectedRevisionId">ID of the Flag evidence revision the reviewer read, from reviews_flag_detail; the decision fails when the evidence has changed since.</param>
    /// <param name="verdict">Accepted establishes a Finding from the Flag; Dismissed keeps the evidence without one.</param>
    /// <param name="cancellationToken">Cancels before the decision commits.</param>
    /// <returns>The decision receipt, or an error result.</returns>
    [McpServerTool(Name = DecideName, Title = "Decide a Flag", ReadOnly = false, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(FlagDecisionReceipt))]
    [Description("Accepts or dismisses one raised Flag in the local review.")]
    public partial Task<CallToolResult> DecideFlagAsync(Guid workspaceId, string flagId, string expectedRevisionId, FlagVerdict verdict,
        CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.WorkspaceWrite, ReviewsActions.Register], () =>
            decisions.DecideAsync(new DecideFlag(workspaceId, flagId, expectedRevisionId, verdict, actor.Name), cancellationToken));

    /// <summary>
    /// Reads both pinned evidence revisions of one Finding.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace whose registered repositories hold the Finding, from workspace_catalog.</param>
    /// <param name="findingId">Retained ID of the Finding (not its display ID), from workspace_findings_list.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Both pinned evidence revisions, or an error result that names the Finding when it is absent.</returns>
    [McpServerTool(Name = FindingDetailName, Title = "Read a Finding", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(FindingDetailResult))]
    [Description("Reads both pinned evidence revisions of one Finding in the selected workspace. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> FindFindingAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.WorkspaceRead, ReviewsActions.Read], async () =>
            await catalog.FindFindingAsync(workspaceId, findingId, cancellationToken) is { } detail
                ? ToolResults.Ok(FindingDetailResult.From(detail))
                : ToolResults.Error($"Finding '{findingId}' does not exist in the selected workspace."));

    /// <summary>
    /// Reads the retained evidence and decision provenance of one Flag.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace whose registered repositories hold the Flag, from workspace_catalog.</param>
    /// <param name="flagId">Retained ID of the Flag (not its display ID), from workspace_findings_list.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>Retained evidence and decision provenance, or an error result that names the Flag when it is absent.</returns>
    [McpServerTool(Name = FlagDetailName, Title = "Read a Flag", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(FlagDetailResult))]
    [Description("Reads retained evidence and decision provenance for one Flag in the selected workspace. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> FindFlagAsync(Guid workspaceId, string flagId, CancellationToken cancellationToken) =>
        ReviewsToolPolicy.RunAsync(authorization, [ReviewsActions.WorkspaceRead, ReviewsActions.Read], async () =>
            await catalog.FindFlagAsync(workspaceId, flagId, cancellationToken) is { } detail
                ? ToolResults.Ok(FlagDetailResult.From(detail))
                : ToolResults.Error($"Flag '{flagId}' does not exist in the selected workspace."));
}
