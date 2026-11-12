using Epic.Providers.Contracts.WorkItems;

namespace Epic.Labs.Workspace;

/// <summary>
/// Rejects invalid requests before generating a report through the provider.
/// </summary>
internal sealed class WorkItemReports(IWorkItemReportService reports)
{
    /// <summary>
    /// Keeps report generation separate from dossier storage.
    /// </summary>
    internal Task<WorkItemReportDto> GenerateReportAsync(int workItemId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workItemId, 1);
        cancellationToken.ThrowIfCancellationRequested();
        return reports.GenerateReportAsync(workItemId, cancellationToken);
    }
}
