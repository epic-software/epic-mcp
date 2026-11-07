using Epic.Contracts;

namespace Epic.Ports;

/// <summary>
/// Gives Workspace complete source evidence before the agent writes an Index document.
/// </summary>
public interface IWorkItemReportSource
{
    /// <summary>
    /// Reads the work item and its linked evidence from the selected organization.
    /// </summary>
    Task<WorkItemReport> ReadAsync(Uri organization, int workItemId, CancellationToken cancellationToken);
}

/// <summary>
/// Reports an unavailable work item report without exposing provider credentials.
/// </summary>
public sealed class WorkItemReportAccessException(string message) : Exception(message);
