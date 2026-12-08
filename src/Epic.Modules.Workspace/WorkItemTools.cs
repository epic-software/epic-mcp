using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Epic.Mcp;
using Epic.Workspace;
using Epic.Workspace.Contracts;
using Epic.Workspace.Contracts.WorkItems;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Modules.Workspace;

/// <summary>
/// Hands source evidence to the calling agent so it can author a dossier.
/// </summary>
/// <remarks>
/// The class and its tool method are <c>partial</c> so the MCP SDK generator copies each <c>param</c> text into
/// the input schema.
/// </remarks>
[McpServerToolType]
internal sealed partial class WorkItemTools(WorkItemReports reports, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Gives composition the agent function's stable name.
    /// </summary>
    internal const string ReadName = "workspace_work_item_read";

    /// <summary>
    /// Returns one part of the source evidence and its authoring guidance without initiating storage.
    /// </summary>
    /// <remarks>
    /// Requires workspace.read. Report content is third-party text, framed as data in the result. The report
    /// provider supplies the authoring format. Saving requires a user request and a separate storage operation.
    /// A request with a progress token is told when the provider read starts and ends. Access and input failures
    /// become tool errors; cancellation propagates.
    /// </remarks>
    /// <param name="workItemId">Positive work item ID in the configured provider's scope.</param>
    /// <param name="requestContext">The current request; a progress token in it asks for progress notifications.</param>
    /// <param name="cancellationToken">Cancels the provider read.</param>
    /// <param name="offset">Character position in the report Markdown to start at.</param>
    /// <param name="limit">Most characters of the report Markdown to return.</param>
    /// <returns>The work item, one part of its report, the dossier template and the authoring instructions.</returns>
    [McpServerTool(Name = ReadName, Title = "Read a work item", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = true,
        UseStructuredContent = true, OutputSchemaType = typeof(WorkItemResult))]
    [Description("Use this when the user asks to open, read, show or inspect a work item or workitem. Retrieves the work item and its direct links from the configured provider. " +
        "Returns Markdown in parts, a source URL, a dossier template and instructions. " + ThirdPartyText.ToolDescription)]
    public partial Task<CallToolResult> Read(
        [Description("Positive work item ID in the configured provider's scope.")][Range(1, int.MaxValue)] int workItemId,
        RequestContext<CallToolRequestParams> requestContext,
        CancellationToken cancellationToken,
        [Description(TextWindow.OffsetDescription)][Range(0, int.MaxValue)] int offset = 0,
        [Description(TextWindow.LimitDescription)][Range(1, TextWindow.MaxLimit)] int limit = Epic.Mcp.TextWindow.DefaultLimit) =>
        WorkspaceToolEnvelope.Instance.RunAsync(authorization, [WorkspaceActions.Read], writes: false, async () =>
        {
            await ReportAsync(requestContext, 0, string.Create(CultureInfo.InvariantCulture,
                $"Reading work item {workItemId} and its direct links from the provider."), cancellationToken);
            WorkItemReportDto report = await reports.GenerateReportAsync(workItemId, cancellationToken);
            await ReportAsync(requestContext, 1, string.Create(CultureInfo.InvariantCulture, $"Read work item {workItemId}."), cancellationToken);
            var window = TextWindow.Read(report.Markdown, offset, limit);
            // The instructions are Epic's own; the work item text follows in the JSON, after its notice.
            string summary = report.Instructions + " Return the dossier in the conversation. Persist it only when the user explicitly requests saving, through a separate storage operation.";
            if (window.NextOffset is { } next)
            {
                summary += string.Create(CultureInfo.InvariantCulture, $" The markdown below is one part of the work item. Read the rest with offset={next} before writing the dossier.");
            }

            return ToolResults.Ok(new WorkItemResult(ThirdPartyText.Notice(WorkItemResult.Source), report.WorkItemId, report.Title, report.SourceUrl,
                window.Text, window, report.DossierTemplate), summary);
        }).AsTask();

    // Each notification is awaited, so a client receives the steps in order; a request without a token gets none.
    private static async ValueTask ReportAsync(RequestContext<CallToolRequestParams> request, float progress, string message, CancellationToken cancellationToken)
    {
        if (request.Params?.ProgressToken is { } token)
        {
            await request.Server.NotifyProgressAsync(token, new ProgressNotificationValue { Progress = progress, Total = 1, Message = message },
                cancellationToken: cancellationToken);
        }
    }
}
