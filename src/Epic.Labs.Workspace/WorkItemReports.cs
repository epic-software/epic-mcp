using Epic.Contracts;
using Epic.Ports;

namespace Epic.Labs.Workspace;

/// <summary>
/// Scopes work item reads to the organization selected in Workspace settings.
/// </summary>
internal sealed class WorkItemReports(ISettingsStore settings, IWorkItemReportSource source)
{
    /// <summary>
    /// Collects complete source evidence without writing a local dossier.
    /// </summary>
    internal Task<WorkItemReport> ReadAsync(int workItemId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workItemId, 1);
        cancellationToken.ThrowIfCancellationRequested();
        var organization = settings.Read(cancellationToken).AzureDevOpsOrganizationUrl
            ?? throw new WorkItemReportAccessException("Choose an Azure DevOps organization in Settings before reading work items.");
        return source.ReadAsync(organization, workItemId, cancellationToken);
    }
}
