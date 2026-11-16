namespace Epic.Workspace.Contracts.WorkItems;

/// <summary>
/// Gives the caller complete evidence and source-owned authoring guidance.
/// </summary>
public interface IWorkItemReportService
{
    /// <summary>
    /// Produces the source context and report format without choosing a storage destination.
    /// </summary>
    Task<WorkItemReportDto> GenerateReportAsync(int workItemId, CancellationToken cancellationToken);
}
