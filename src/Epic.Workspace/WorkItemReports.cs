using Epic.Primitives;
using Epic.Workspace.Contracts.WorkItems;

namespace Epic.Workspace;

/// <summary>
/// Rejects invalid requests before generating a report through the provider.
/// </summary>
public sealed class WorkItemReports(IWorkItemReportService reports)
{
    /// <summary>
    /// Keeps report generation separate from dossier storage.
    /// </summary>
    /// <param name="workItemId">A provider-scoped work item ID of at least one.</param>
    /// <param name="cancellationToken">Cancels before delegation and during provider work.</param>
    /// <returns>The provider's report. No dossier is saved by this method.</returns>
    /// <exception cref="InputRuleException">The work item ID is less than one.</exception>
    public Task<WorkItemReportDto> GenerateReportAsync(int workItemId, CancellationToken cancellationToken)
    {
        if (workItemId < 1)
        {
            throw new InputRuleException("Choose a positive work item ID.", nameof(workItemId));
        }

        cancellationToken.ThrowIfCancellationRequested();
        return reports.GenerateReportAsync(workItemId, cancellationToken);
    }
}
