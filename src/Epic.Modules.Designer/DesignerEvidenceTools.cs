using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Epic.Designer.Contracts;
using Epic.Mcp;
using Epic.Workspace.Contracts;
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
internal sealed partial class DesignerEvidenceTools(DesignerEvidenceStorages storages, IHostActor actor, ICapabilityAuthorization authorization)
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
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="domainId">Only with storage connected, and required there: ID of the context that owns the scenario of the step.</param>
    /// <param name="scenarioId">Only with storage connected, and required there: ID of the scenario whose flows hold the step.</param>
    /// <param name="includeSource">Only with storage connected: true sends the exact text of the selected lines to the host, where everyone who can read the workspace sees it, whether or not they may read the repository at the provider. It is refused unless the person allowed it for this host in the configuration of this PC, which no tool call changes. Without it, the host gets the paths, line ranges, commits and explanations, and readers see that the text was left out. The text can be removed from the host later with designer.redact_implementation_update; paths, explanations and the summary cannot, and neither can copies that somebody already read or that a backup holds. Pass true only when the person agreed to share the source text.</param>
    /// <param name="cancellationToken">Cancels the provider reads before the assessment commits.</param>
    /// <returns>The recorded assessment with its excerpts, or an error result.</returns>
    [McpServerTool(Name = ImplementationUpdateRecordName, Title = "Record implementation evidence", ReadOnly = false, Destructive = false,
        Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(ImplementationUpdateResult))]
    [Description("Records how far a step implements a linked requirement in one Git source and branch, with the exact code read at the selected head. Assessments are append-only. Reuse the update ID and payload on retry. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> RecordUpdateAsync(RecordImplementationUpdate request, IProgress<ProgressNotificationValue> progress,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, string? domainId = null,
        string? scenarioId = null, bool includeSource = false, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: true, storage, async services =>
            ImplementationUpdateResult.From(await RecordAsync(services.Evidence, request, domainId, scenarioId, includeSource,
                new DesignerToolProgress(progress), cancellationToken).ConfigureAwait(false)));

    // The host places the step in its scenario and takes the author from the sign-in. This PC does neither.
    private Task<ImplementationUpdateDetail> RecordAsync(IDesignerEvidence evidence, RecordImplementationUpdate request, string? domainId,
        string? scenarioId, bool includeSource, DesignerToolProgress progress, CancellationToken cancellationToken) =>
        evidence is not IDesignerConnectedEvidence host
            ? domainId is not null || scenarioId is not null || includeSource
                ? throw new DesignerValidationException("domainId, scenarioId and includeSource apply only with storage connected, and this call records on " +
                    "this PC. Nothing was recorded. Pass storage connected to record on the host, or leave the three out.")
                : evidence.RecordUpdateAsync(request, actor.Name, progress, cancellationToken)
            : domainId is null || scenarioId is null
                ? throw new DesignerValidationException("Pass domainId and scenarioId of the step's scenario to record on the host.")
                : host.RecordUpdateAsync(request, domainId, scenarioId, includeSource, progress, cancellationToken);

    /// <summary>
    /// Reads an authorized implementation update with its exact code excerpts.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="updateId">ID of the implementation update, from designer_scenario_trace, designer_requirement_read or designer_implementation_history.</param>
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="cancellationToken">Cancels the provider check and the read.</param>
    /// <returns>The assessment with its excerpts, or an error result.</returns>
    [McpServerTool(Name = ImplementationUpdateReadName, Title = "Read implementation evidence", ReadOnly = true, Destructive = false,
        Idempotent = true, OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(ImplementationUpdateResult))]
    [Description("Reads one recorded assessment with the wording it was made against and its exact code excerpts. On this PC it requires current read access to the repository at its provider. With storage connected no access is checked at the provider: everyone with Designer read on the host sees the paths, explanations and any excerpts, as the person named in recordedBy reported them. " + ThirdPartyText.ToolDescription)]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public partial Task<CallToolResult> ReadUpdateAsync(Guid workspaceId, Guid updateId,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: false, storage, async services =>
            ImplementationUpdateResult.From(await services.Evidence.ReadUpdateAsync(workspaceId, updateId, cancellationToken).ConfigureAwait(false)));

    /// <summary>
    /// Reads one step requirement's retained assessments for the source and ref.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace, from designer_workspace_list.</param>
    /// <param name="stepId">ID of the step, from designer_scenario_trace.</param>
    /// <param name="requirementId">ID of a requirement linked to the step, from designer_scenario_trace.</param>
    /// <param name="sourceId">ID of the Git source, from designer_git_source_list.</param>
    /// <param name="refName">Fully qualified branch, such as refs/heads/main.</param>
    /// <param name="beforeSequence">Reads assessments older than this sequence: the nextBeforeSequence of the previous page. Omit for the newest page.</param>
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="cancellationToken">Cancels the provider check and the read.</param>
    /// <returns>A page of assessments, or an error result.</returns>
    [McpServerTool(Name = ImplementationHistoryName, Title = "List earlier assessments", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(ImplementationHistory))]
    [Description("Lists the recorded assessments of one step requirement in one Git source and branch, newest first, 25 per page, without code excerpts.")]
    public partial Task<CallToolResult> ReadHistoryAsync(Guid workspaceId, Guid stepId, string requirementId, Guid sourceId, string refName,
        [Range(1, int.MaxValue)] int? beforeSequence = null,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: false, storage, services =>
            services.Evidence.ReadHistoryAsync(workspaceId, stepId, requirementId, sourceId, refName, beforeSequence, cancellationToken));

    /// <summary>
    /// Previews verified file ranges before the reviewer records an assessment.
    /// </summary>
    /// <param name="request">The Git source, the expected head and the line ranges to read.</param>
    /// <param name="progress">Receives a notification as each provider read starts, when the request asks for progress.</param>
    /// <param name="storage">The storage that keeps the record. Omit it to work on this PC.</param>
    /// <param name="cancellationToken">Cancels the provider reads.</param>
    /// <returns>The excerpts with a preview ID, or an error result.</returns>
    [McpServerTool(Name = GitCodeInspectName, Title = "Preview code at a branch head", ReadOnly = true, Destructive = false, Idempotent = true,
        OpenWorld = true, UseStructuredContent = true, OutputSchemaType = typeof(CodeInspectionResult))]
    [Description("Previews file or ZIP-entry line ranges at the pinned head. Set archiveEntryPath in a range to select text inside a package. Pass previewId when recording to reuse the verified evidence. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> InspectCodeAsync(InspectGitCode request, IProgress<ProgressNotificationValue> progress,
        [Description(DesignerEvidenceStorages.ArgumentDescription)] DesignerStorage? storage = null, CancellationToken cancellationToken = default) =>
        storages.RunAsync(authorization, writes: false, storage, async services =>
            CodeInspectionResult.From(await services.Evidence.InspectCodeAsync(request, new DesignerToolProgress(progress), cancellationToken).ConfigureAwait(false)));
}
