using Epic.Designer.Contracts;
using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Shows every work item as it was at its last link. No provider is asked.
/// </summary>
public sealed class RecordedWorkItems : IWorkItemDetails
{
    /// <inheritdoc />
    public Task<IReadOnlyDictionary<Guid, WorkItemLinkDetail>> ResolveAsync(Guid workspaceId, IEnumerable<WorkItemReference> references,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<Guid, WorkItemLinkDetail>>(references.DistinctBy(reference => reference.Id)
            .ToDictionary(reference => reference.Id, Map));

    // A reference without an origin was linked through a provider connection, which this storage does not have.
    private static WorkItemLinkDetail Map(WorkItemReference reference) => reference.Origin is { } origin
        ? new(reference.Id, new(reference.ExternalId, origin.DisplayKey, reference.Title, new Uri(origin.Url), origin.Organization),
            new(origin.Provider, new Uri(origin.ServiceUrl), origin.RecordedAtUtc, origin.RecordedBy))
        : new(reference.Id, null);
}
