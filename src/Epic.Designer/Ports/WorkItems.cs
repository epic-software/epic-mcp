using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Associates retained references with their requirement owners in a trace snapshot.
/// </summary>
public interface IDesignerRequirementWorkItemReader
{
    /// <summary>
    /// Loads references for the selected requirements together, including shared references: all of them, or at most
    /// <paramref name="most"/>.
    /// </summary>
    Task<(string RequirementId, WorkItemReference Reference)[]> RequirementWorkItemsAsync(Guid workspaceId, string[] requirementIds, int? most,
        CancellationToken cancellationToken);
}

/// <summary>
/// Reads work-item associations independently of provider availability.
/// </summary>
public interface IDesignerWorkItemReader : IDesignerRequirementWorkItemReader
{
    /// <summary>
    /// Checks the selected scenario before a link operation.
    /// </summary>
    Task<bool> ScenarioExistsAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken);

    /// <summary>
    /// Checks the requirement before a link operation.
    /// </summary>
    Task<bool> RequirementExistsAsync(Guid workspaceId, string requirementId, CancellationToken cancellationToken);

    /// <summary>
    /// Loads direct links, independently of any requirement's references.
    /// </summary>
    Task<WorkItemReference[]> ScenarioWorkItemsAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken);

    /// <summary>
    /// Finds the retained reference of an item by its provider identity.
    /// </summary>
    Task<WorkItemReference?> FindReferenceAsync(Guid workspaceId, Guid providerConnectionId, string externalId, CancellationToken cancellationToken);

    /// <summary>
    /// Counts the scenarios and requirements of the workspace that link a reference.
    /// </summary>
    Task<int> CountLinksAsync(Guid workspaceId, Guid referenceId, CancellationToken cancellationToken);
}

/// <summary>
/// Applies reference and association edits within one write transaction.
/// </summary>
public interface IDesignerWorkItemWriter : IDesignerWorkItemReader
{
    /// <summary>
    /// Reuses a provider identity and retains the last title verified on link.
    /// </summary>
    Task<Guid> SaveReferenceAsync(Guid workspaceId, Guid providerConnectionId, string externalId, string title, CancellationToken cancellationToken);

    /// <summary>
    /// Reuses a provider identity and retains the title and the origin of the item as the last link gave them.
    /// </summary>
    /// <param name="reference">The reference with its origin. Its ID is used only when the identity is new.</param>
    /// <param name="cancellationToken">Ends the read of the existing reference.</param>
    /// <returns>ID of the retained reference.</returns>
    Task<Guid> SaveReferenceAsync(WorkItemReference reference, CancellationToken cancellationToken);

    /// <summary>
    /// Adds the scenario association idempotently.
    /// </summary>
    Task LinkAsync(ScenarioWorkItemLink link, CancellationToken cancellationToken);

    /// <summary>
    /// Adds the requirement association idempotently.
    /// </summary>
    Task LinkAsync(RequirementWorkItemLink link, CancellationToken cancellationToken);

    /// <summary>
    /// Removes this scenario's association if present.
    /// </summary>
    Task UnlinkAsync(ScenarioWorkItemLink link, CancellationToken cancellationToken);

    /// <summary>
    /// Removes this requirement's association if present.
    /// </summary>
    Task UnlinkAsync(RequirementWorkItemLink link, CancellationToken cancellationToken);
}
