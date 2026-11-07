using Epic.Contracts;
using Epic.Ports;

namespace Epic.Labs.Workspace;

/// <summary>
/// Keeps source validation ahead of provider access.
/// </summary>
internal sealed class WorkItemReports(IWorkItemReportSource source)
{
    /// <summary>
    /// Collects complete source evidence without writing a local dossier.
    /// </summary>
    internal Task<WorkItemReport> ReadAsync(int workItemId, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(workItemId, 1);
        cancellationToken.ThrowIfCancellationRequested();
        return source.ReadAsync(workItemId, cancellationToken);
    }
}
