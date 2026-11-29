using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Associates retained references with their requirement owners in a trace snapshot.
/// </summary>
public interface IDesignerRequirementWorkItemReader
{
    /// <summary>
    /// Loads references for the selected requirements together, including shared references.
    /// </summary>
    (string RequirementId, WorkItemReference Reference)[] RequirementWorkItems(Guid workspaceId, string[] requirementIds);
}

/// <summary>
/// Reads work-item associations independently of provider availability.
/// </summary>
public interface IDesignerWorkItemReader : IDesignerRequirementWorkItemReader
{
    /// <summary>
    /// Checks the selected scenario before a link operation.
    /// </summary>
    bool ScenarioExists(Guid workspaceId, string domainId, string scenarioId);

    /// <summary>
    /// Checks the requirement before a link operation.
    /// </summary>
    bool RequirementExists(Guid workspaceId, string requirementId);

    /// <summary>
    /// Loads direct links, independently of any requirement's references.
    /// </summary>
    WorkItemReference[] ScenarioWorkItems(Guid workspaceId, string domainId, string scenarioId);
}

/// <summary>
/// Applies reference and association edits within one write transaction.
/// </summary>
public interface IDesignerWorkItemWriter : IDesignerWorkItemReader
{
    /// <summary>
    /// Reuses a provider identity and retains the last title verified on link.
    /// </summary>
    Guid SaveReference(Guid workspaceId, Guid providerConnectionId, string externalId, string title);

    /// <summary>
    /// Adds the scenario association idempotently.
    /// </summary>
    void Link(ScenarioWorkItemLink link);

    /// <summary>
    /// Adds the requirement association idempotently.
    /// </summary>
    void Link(RequirementWorkItemLink link);

    /// <summary>
    /// Removes this scenario's association if present.
    /// </summary>
    void Unlink(ScenarioWorkItemLink link);

    /// <summary>
    /// Removes this requirement's association if present.
    /// </summary>
    void Unlink(RequirementWorkItemLink link);
}
