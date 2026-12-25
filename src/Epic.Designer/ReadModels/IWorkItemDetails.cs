using Epic.Designer.Contracts;
using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Completes retained work-item references with what a reader sees of the items.
/// </summary>
/// <remarks>
/// A PC reads the items at their provider, with <see cref="WorkItemMetadata"/>. A host without provider access shows
/// them as they were at their last link, with <see cref="RecordedWorkItems"/>.
/// </remarks>
public interface IWorkItemDetails
{
    /// <summary>
    /// Answers the details of references.
    /// </summary>
    /// <param name="workspaceId">ID of the workspace.</param>
    /// <param name="references">The references. One can be given more than once.</param>
    /// <param name="cancellationToken">Ends the read.</param>
    /// <returns>One entry per distinct reference. An item that cannot be shown has no metadata.</returns>
    Task<IReadOnlyDictionary<Guid, WorkItemLinkDetail>> ResolveAsync(Guid workspaceId, IEnumerable<WorkItemReference> references,
        CancellationToken cancellationToken);
}
