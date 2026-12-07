using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Epic.Designer.Contracts;
using Epic.Mcp;
using ModelContextProtocol;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Exposes Designer evidence through the MCP capability boundary.
/// </summary>
/// <remarks>
/// The class and its tool methods are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into
/// the input schema, where a model reads it. The tools that return code excerpts frame them as third-party text.
/// </remarks>
[McpServerToolType]
internal sealed partial class DesignerEvidenceTools(IDesignerEvidence service, IAssessmentActor actor, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Names the tool that records an assessment, for the prompts that guide a workflow.
    /// </summary>
    internal const string ImplementationUpdateRecordName = "designer_implementation_update_record";
    private const string ImplementationUpdateReadName = "designer_implementation_update_read";

    /// <summary>
    /// Names the tool that pages through earlier assessments, for the prompts that guide a workflow.
    /// </summary>
    internal const string ImplementationHistoryName = "designer_implementation_history";

    /// <summary>
    /// Names the tool that previews code ranges, for the prompts that guide a workflow.
    /// </summary>
    internal const string GitCodeInspectName = "designer_git_code_inspect";

    /// <summary>
    /// Declares exactly the tools registered by this class.
    /// </summary>
    internal static IReadOnlyList<McpFeature> Features { get; } =
    [
        new("tool", ImplementationUpdateRecordName),
        new("tool", ImplementationUpdateReadName),
        new("tool", ImplementationHistoryName),
        new("tool", GitCodeInspectName)
    ];

    /// <summary>
    /// Records the assessment and extracts source evidence at the selected Git head. Reuse the update ID and payload on retry.
    /// </summary>
    /// <param name="request">The assessment, the versions it was made against and the code that supports it.</param>
    /// <param name="progress">Receives a notification as each provider read starts, when the request asks for progress.</param>
    /// <param name="cancellationToken">Cancels the provider reads before the assessment commits.</param>
    /// <returns>The recorded assessment with its excerpts, or an error result.</returns>
    [McpServerTool(Name = ImplementationUpdateRecordName, Title = "Record implementation evidence", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(ImplementationUpdateResult))]
    [Description("Records how far a step implements a linked requirement in one Git source and branch, with the exact code read at the selected head. Assessments are append-only. Reuse the update ID and payload on retry. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> RecordUpdateAsync(RecordImplementationUpdate request, IProgress<ProgressNotificationValue> progress,
        CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], async () =>
            ImplementationUpdateResult.From(await service.RecordUpdateAsync(request, actor.Name, new DesignerToolProgress(progress), cancellationToken)
                .ConfigureAwait(false)));

    /// <summary>
    /// Reads an authorized implementation update with its exact code excerpts.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="updateId">ID of the implementation update, from designer_scenario_trace, designer_requirement_read or designer_implementation_history.</param>
    /// <param name="cancellationToken">Cancels the provider check and the read.</param>
    /// <returns>The assessment with its excerpts, or an error result.</returns>
    [McpServerTool(Name = ImplementationUpdateReadName, Title = "Read implementation evidence", ReadOnly = true, Destructive = false,
        Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(ImplementationUpdateResult))]
    [Description("Reads one recorded assessment with the wording it was made against and its exact code excerpts. Requires current read access to the repository at its provider. " + ThirdPartyText.ToolDescription)]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> ReadUpdateAsync(Guid workspaceId, Guid updateId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], async () =>
            ImplementationUpdateResult.From(await service.ReadUpdateAsync(workspaceId, updateId, cancellationToken).ConfigureAwait(false)));

    /// <summary>
    /// Reads one step requirement's retained assessments for the source and ref.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="stepId">ID of the step, from designer_scenario_trace.</param>
    /// <param name="requirementId">ID of a requirement linked to the step, from designer_scenario_trace.</param>
    /// <param name="sourceId">ID of the Git source, from designer_git_source_list.</param>
    /// <param name="refName">Fully qualified branch, such as refs/heads/main.</param>
    /// <param name="beforeSequence">Reads assessments older than this sequence: the nextBeforeSequence of the previous page. Omit for the newest page.</param>
    /// <param name="cancellationToken">Cancels the provider check and the read.</param>
    /// <returns>A page of assessments, or an error result.</returns>
    [McpServerTool(Name = ImplementationHistoryName, Title = "List earlier assessments", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(ImplementationHistory))]
    [Description("Lists the recorded assessments of one step requirement in one Git source and branch, newest first, 25 per page, without code excerpts.")]
    public partial Task<CallToolResult> ReadHistoryAsync(Guid workspaceId, Guid stepId, string requirementId, Guid sourceId, string refName,
        [Range(1, int.MaxValue)] int? beforeSequence = null, CancellationToken cancellationToken = default) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            service.ReadHistoryAsync(workspaceId, stepId, requirementId, sourceId, refName, beforeSequence, cancellationToken));

    /// <summary>
    /// Previews verified file ranges before the reviewer records an assessment.
    /// </summary>
    /// <param name="request">The Git source, the expected head and the line ranges to read.</param>
    /// <param name="progress">Receives a notification as each provider read starts, when the request asks for progress.</param>
    /// <param name="cancellationToken">Cancels the provider reads.</param>
    /// <returns>The excerpts with a preview ID, or an error result.</returns>
    [McpServerTool(Name = GitCodeInspectName, Title = "Preview code at a branch head", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(CodeInspectionResult))]
    [Description("Previews file or ZIP-entry line ranges at the pinned head. Set archiveEntryPath in a range to select text inside a package. Pass previewId when recording to reuse the verified evidence. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> InspectCodeAsync(InspectGitCode request, IProgress<ProgressNotificationValue> progress, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], async () =>
            CodeInspectionResult.From(await service.InspectCodeAsync(request, new DesignerToolProgress(progress), cancellationToken).ConfigureAwait(false)));
}
