namespace Epic.Connectors.Ado.Work;

/// <summary>
/// Bounds work item report retrieval to the root and its direct links.
/// </summary>
public interface IRelatedWorkItemRetriever
{
    /// <summary>
    /// Follows one link hop from the root and expands test cases for MarkdownWriter.
    /// </summary>
    /// <param name="workItemId">Positive root work item id.</param>
    /// <param name="cancellationToken">Cancels retrieval, including shared test steps.</param>
    /// <returns>The root and its linked items, attachments, comments and expanded test cases.</returns>
    Task<RelatedWorkItems> RetrieveAsync(int workItemId, CancellationToken cancellationToken);
}
