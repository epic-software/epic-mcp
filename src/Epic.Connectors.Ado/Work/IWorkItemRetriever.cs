namespace Epic.Connectors.Ado.Work;

/// <summary>
/// Reads work items with their links, attachments and comments from Azure DevOps.
/// </summary>
public interface IWorkItemRetriever
{
    /// <summary>
    /// Retrieves the requested work items and follows their links as deep as the request allows.
    /// </summary>
    /// <param name="request">Ids to retrieve and what to include.</param>
    /// <param name="cancellationToken">Cancels the underlying requests.</param>
    /// <returns>One item per distinct requested id; links are followed breadth first and each linked item appears once.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Depth is less than 1.</exception>
    /// <exception cref="FormatException">A work item id is not an integer.</exception>
    Task<IReadOnlyList<WorkItemInfo>> RetrieveAsync(RetrieveWorkItems request, CancellationToken cancellationToken);
}
