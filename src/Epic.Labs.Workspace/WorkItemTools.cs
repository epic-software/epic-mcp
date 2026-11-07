using System.ComponentModel;
using System.Text.Json;
using Epic.Contracts.Dossiers;
using Epic.Mcp;
using Epic.Ports;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Labs.Workspace;

/// <summary>
/// Hands source evidence to the calling agent so it can author an Index summary document.
/// </summary>
[McpServerToolType]
internal sealed class WorkItemTools(WorkItemReports reports, ICapabilityAuthorization authorization)
{
    /// <summary>
    /// Gives composition the agent function's stable name.
    /// </summary>
    internal const string ReadName = WorkItemDossierHandoff.OpenToolName;

    private const string Instructions = "Summarize the complete work item evidence using dossierTemplate exactly. " +
        "Replace " + WorkItemDossierSchema.TitlePlaceholder + " and write the executive summary. Preserve all headings and table columns. " +
        "Include acceptance criteria and test coverage where supported. Use N/A in " + WorkItemDossierSchema.PageColumn +
        " for unpaginated work items, and Not stated for unknown validity or roles. Cite work item URLs in " +
        WorkItemDossierSchema.SourceColumn + " and relevant evidence cells. " +
        "Do not invent facts, people, opinions, page numbers or test results. Keep empty tables when no evidence supports rows. " +
        "Use " + WorkItemDossierHandoff.CatalogToolName + " to select the user's workspace, index and folder, then call " +
        WorkItemDossierHandoff.SaveToolName + " to save the dossier as a document. Report its returned document ID after saving.";

    /// <summary>
    /// Returns report Markdown for an agent to summarize and save through Index.
    /// </summary>
    [McpServerTool(Name = ReadName, ReadOnly = true, Destructive = false, Title = "Open Azure DevOps work item")]
    [Description("Use this when the user asks to open, read, show or inspect an Azure DevOps work item or workitem, for example 'open workitem 42 in Azure DevOps'. Retrieves its complete context and all reachable linked work items, including test cases and expanded shared steps, from the organization in Settings. Returns Markdown, a source URL and dossierTemplate for the calling agent to summarize and save as an Index document. " + Instructions)]
    public async Task<CallToolResult> Read(
        [Description("Positive Azure DevOps work item ID in the configured organization.")] int workItemId,
        CancellationToken cancellationToken)
    {
        try
        {
            authorization.Demand("workspace.read");
            var report = await reports.ReadAsync(workItemId, cancellationToken);
            return new CallToolResult
            {
                StructuredContent = JsonSerializer.SerializeToElement(new
                {
                    report.WorkItemId, report.Title, report.SourceUrl, report.Markdown,
                    dossierTemplate = WorkItemDossierSchema.Template
                }, ModuleContract.Json),
                Content = [new TextContentBlock
                {
                    Text = Instructions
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
