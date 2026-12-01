using System.ComponentModel;
using Epic.Designer.Contracts;
using Epic.Mcp;
using ModelContextProtocol.Extensions.Apps;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Designer;

/// <summary>
/// Exposes Designer evidence through the MCP capability boundary.
/// </summary>
[McpServerToolType]
internal sealed class DesignerEvidenceTools(IDesignerEvidence service, IAssessmentActor actor, ICapabilityAuthorization authorization)
{
    private const string ImplementationUpdateRecordName = "designer_implementation_update_record";
    private const string ImplementationUpdateReadName = "designer_implementation_update_read";
    private const string ImplementationHistoryName = "designer_implementation_history";
    private const string GitCodeInspectName = "designer_git_code_inspect";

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
    [McpServerTool(Name = ImplementationUpdateRecordName, ReadOnly = false, Destructive = false, OpenWorld = true, Idempotent = true)]
    [Description("Records the assessment and extracts source evidence at the selected Git head. Reuse the update ID and payload on retry.")]
    public Task<CallToolResult> RecordUpdateAsync(RecordImplementationUpdate request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceWrite, DesignerActions.Write], () =>
            service.RecordUpdateAsync(request, actor.Name, cancellationToken));

    /// <summary>
    /// Reads an authorized implementation update with its exact code excerpts.
    /// </summary>
    [McpServerTool(Name = ImplementationUpdateReadName, ReadOnly = true, Destructive = false, OpenWorld = true)]
    [Description("Reads an authorized implementation update with its exact code excerpts.")]
    [McpAppUi(Visibility = [McpUiToolVisibility.Model, McpUiToolVisibility.App])]
    public Task<CallToolResult> ReadUpdateAsync(Guid workspaceId, Guid updateId, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            service.ReadUpdateAsync(workspaceId, updateId, cancellationToken));

    /// <summary>
    /// Reads one step requirement's retained assessments for the source and ref.
    /// </summary>
    [McpServerTool(Name = ImplementationHistoryName, ReadOnly = true, Destructive = false, OpenWorld = true)]
    [Description("Reads one step requirement's retained assessments for the source and ref.")]
    public Task<CallToolResult> ReadHistoryAsync(Guid workspaceId, Guid stepId, string requirementId, Guid sourceId, string refName, int? beforeSequence = null,
        CancellationToken cancellationToken = default) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () =>
            service.ReadHistoryAsync(workspaceId, stepId, requirementId, sourceId, refName, beforeSequence, cancellationToken));

    /// <summary>
    /// Previews verified file ranges before the reviewer records an assessment.
    /// </summary>
    [McpServerTool(Name = GitCodeInspectName, ReadOnly = true, Destructive = false, OpenWorld = true)]
    [Description("Previews file or ZIP-entry line ranges at the pinned head. Set archiveEntryPath in a range to select text inside a package. Pass previewId when recording to reuse the verified evidence.")]
    public Task<CallToolResult> InspectCodeAsync(InspectGitCode request, CancellationToken cancellationToken) =>
        DesignerToolPolicy.RunAsync(authorization, [DesignerActions.WorkspaceRead, DesignerActions.Read], () => service.InspectCodeAsync(request, cancellationToken));
}
