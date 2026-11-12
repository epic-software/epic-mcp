namespace Epic.Providers.Contracts.WorkItems;

/// <summary>
/// Gives Workspace complete source evidence before the agent writes an Index document.
/// </summary>
public interface IWorkItemReportService
{
    /// <summary>
    /// Produces complete Markdown so Workspace can hand source context to the dossier author.
    /// </summary>
    Task<WorkItemReportDto> GenerateReportAsync(int workItemId, CancellationToken cancellationToken);
}
