using Epic.Providers.Contracts.WorkItems;
using System.ComponentModel;
using System.Text.Json;
using Epic.Labs.Index.Contracts.Dossiers;
using Epic.Mcp;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Epic.Labs.Workspace;

/// <summary>
/// Hands source evidence to the calling agent so it can author a dossier.
/// </summary>
[McpServerToolType]
internal sealed class WorkItemTools(WorkItemReports reports, ICapabilityAuthorization authorization, ICapabilityAvailability capabilities)
{
    /// <summary>
    /// Gives composition the agent function's stable name.
    /// </summary>
    internal const string ReadName = "open_work_item";

    private const string Instructions = "Summarize the supplied work item evidence using dossierTemplate exactly. " +
        "Replace " + WorkItemDossierSchema.TitlePlaceholder + " and write the executive summary. Preserve all headings and table columns. " +
        "Include acceptance criteria and test coverage where supported. Use N/A in " + WorkItemDossierSchema.PageColumn +
        " for unpaginated work items, and Not stated for unknown validity or roles. Cite work item URLs in " +
        WorkItemDossierSchema.SourceColumn + " and relevant evidence cells. " +
        "Do not invent facts, people, opinions, page numbers or test results. Keep empty tables when no evidence supports rows. ";

    private const string IndexInstructions = "Use " + WorkItemDossierHandoff.CatalogToolName + " to select the user's workspace, index and folder, then call " +
        WorkItemDossierHandoff.SaveToolName + " to save the dossier as a document. Report its returned document ID after saving.";

    /// <summary>
    /// Returns report Markdown and offers a save handoff when the caller can complete it.
    /// </summary>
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
            var canSave = capabilities.Exists(WorkItemDossierHandoff.CatalogAction) && authorization.Allows(WorkItemDossierHandoff.CatalogAction)
                && capabilities.Exists(WorkItemDossierHandoff.SaveAction) && authorization.Allows(WorkItemDossierHandoff.SaveAction);
            return new CallToolResult
            {
                StructuredContent = JsonSerializer.SerializeToElement(new
                {
                    report.WorkItemId, report.Title, report.SourceUrl, report.Markdown,
                    dossierTemplate = WorkItemDossierSchema.Template
                }, ModuleContract.Json),
                Content = [new TextContentBlock
                {
                    Text = Instructions + (canSave ? IndexInstructions : "Return the dossier in the conversation.")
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
