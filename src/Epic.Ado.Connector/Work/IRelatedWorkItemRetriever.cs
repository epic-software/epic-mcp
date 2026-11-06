namespace Epic.Ado.Connector.Work;

/// <summary>
/// Collects the work item context needed for a report without truncating linked test coverage.
/// </summary>
public interface IRelatedWorkItemRetriever
{
    /// <summary>
    /// Follows every work item link from the root and expands test cases for MarkdownWriter.
    /// </summary>
    /// <param name="workItemId">Positive root work item id.</param>
    /// <param name="cancellationToken">Cancels retrieval, including shared test steps.</param>
    /// <returns>The root and its linked items, attachments, comments and expanded test cases.</returns>
    Task<RelatedWorkItems> RetrieveAsync(int workItemId, CancellationToken cancellationToken);
}
