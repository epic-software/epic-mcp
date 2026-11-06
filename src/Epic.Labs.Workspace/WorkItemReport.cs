namespace Epic.Labs.Workspace;

/// <summary>
/// Keeps provider access outside the MCP tool and its report contract.
/// </summary>
internal interface IWorkItemReportSource
{
    /// <summary>
    /// Collects the source evidence before the agent writes an Index document.
    /// </summary>
    Task<WorkItemReport> ReadAsync(int workItemId, CancellationToken cancellationToken);
}

/// <summary>
/// Carries complete Markdown and a source locator without exposing provider credentials.
/// </summary>
internal sealed record WorkItemReport(int WorkItemId, string Title, string SourceUrl, string Markdown);

/// <summary>
/// Gives the caller a recoverable access error without provider exception details.
/// </summary>
internal sealed class WorkItemReportAccessException(string message) : Exception(message);
