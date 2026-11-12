using Epic.Workspace;
using Epic.Reviews.Contracts.WorkItems;
using System.ComponentModel;
using System.Text.Json;
using Epic.Mcp;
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
    public async Task<CallToolResult> Read(
        [Description("Positive work item ID in the configured provider's scope.")] int workItemId,
        CancellationToken cancellationToken)
    {
        try
        {
            authorization.Demand("workspace.read");
            var report = await reports.GenerateReportAsync(workItemId, cancellationToken);
            return new CallToolResult
            {
                StructuredContent = JsonSerializer.SerializeToElement(new
                {
                    report.WorkItemId, report.Title, report.SourceUrl, report.Markdown,
                    report.DossierTemplate
                }, ModuleContract.Json),
                Content = [new TextContentBlock
                {
                    Text = report.Instructions + " Return the dossier in the conversation. Persist it only when the user explicitly requests saving, through a separate storage operation."
                }]
            };
        }
        catch (UnauthorizedAccessException) { return Error("Workspace read access is not authorized."); }
        catch (WorkItemReportAccessException error) { return Error(error.Message); }
        catch (ArgumentException error) { return Error(error.Message); }
    }

    private static CallToolResult Error(string message) =>
        new() { IsError = true, Content = [new TextContentBlock { Text = message }] };
}
