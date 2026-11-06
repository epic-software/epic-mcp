using System.ComponentModel;
using System.Text.Json;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Labs.Workspace;

/// <summary>
/// Hands source evidence to the calling agent so it can author an Index summary document.
/// </summary>
[McpServerToolType]
internal sealed class WorkItemTools(IWorkItemReportSource source, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Gives composition the agent function's stable name.
    /// </summary>
    internal const string ReadName = "open_work_item";

    /// <summary>
    /// Returns report Markdown for an agent to summarize and save through Index.
    /// </summary>
    [McpServerTool(Name = ReadName, ReadOnly = true, Destructive = false, Title = "Open Azure DevOps work item")]
    [Description("Use this when the user asks to open, read, show or inspect an Azure DevOps work item or workitem, for example 'open workitem 42 in Azure DevOps'. Retrieves its complete context and all reachable linked work items, including test cases and expanded shared steps, from the organization in Settings. Returns Markdown, a source URL and dossierTemplate for the calling agent to summarize and save as an Index document. " + WorkItemDossierContract.Instructions)]
    public async Task<CallToolResult> Read(
        [Description("Positive Azure DevOps work item ID in the configured organization.")] int workItemId,
        CancellationToken cancellationToken)
    {
        try
        {
            authorization.Demand("workspace.read");
            ArgumentOutOfRangeException.ThrowIfLessThan(workItemId, 1);
            cancellationToken.ThrowIfCancellationRequested();
            var report = await source.ReadAsync(workItemId, cancellationToken);
            return new CallToolResult
            {
                StructuredContent = JsonSerializer.SerializeToElement(new
                {
                    report.WorkItemId, report.Title, report.SourceUrl, report.Markdown,
                    dossierTemplate = WorkItemDossierContract.Template.ReplaceLineEndings("\r\n")
                }, ModuleContract.Json),
                Content = [new TextContentBlock
                {
                    Text = WorkItemDossierContract.Instructions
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
