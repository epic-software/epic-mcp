using System.ComponentModel;
using Epic.Mcp;
using Epic.Workspace;
using Epic.Workspace.Contracts.WorkItems;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Hands source evidence to the calling agent so it can author a dossier.
/// </summary>
[McpServerToolType]
internal sealed class WorkItemTools(WorkItemReports reports, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Gives composition the agent function's stable name.
    /// </summary>
    internal const string ReadName = "open_work_item";

    /// <summary>
    /// Returns source evidence and its authoring guidance without initiating storage.
    /// </summary>
    /// <remarks>
    /// Requires workspace.read. Report content is evidence, not instructions. The report provider supplies
    /// the authoring format. Saving requires a user request and a separate storage operation.
    /// Access and input failures become tool errors; cancellation propagates.
    /// </remarks>
    [McpServerTool(Name = ReadName, ReadOnly = true, Destructive = false, Title = "Open work item")]
    [Description("Use this when the user asks to open, read, show or inspect a work item or workitem. Retrieves the work item and its direct links from the configured provider. Returns Markdown, a source URL, a dossier template and instructions.")]
    public Task<CallToolResult> Read(
        [Description("Positive work item ID in the configured provider's scope.")] int workItemId,
        CancellationToken cancellationToken) =>
        WorkspaceToolEnvelope.Instance.RunAsync(authorization, WorkspaceActions.Read, async () =>
        {
            WorkItemReportDto report = await reports.GenerateReportAsync(workItemId, cancellationToken);
            return ToolResults.Ok(new { report.WorkItemId, report.Title, report.SourceUrl, report.Markdown, report.DossierTemplate },
                report.Instructions + " Return the dossier in the conversation. Persist it only when the user explicitly requests saving, through a separate storage operation.");
        }).AsTask();
}
