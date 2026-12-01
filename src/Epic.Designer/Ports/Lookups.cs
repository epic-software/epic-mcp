using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Looks up the step that owns applicability or evidence.
/// </summary>
public interface IDesignerStepLookup
{
    /// <summary>
    /// Resolves a step within its workspace.
    /// </summary>
    ProcessStep? FindStep(Guid workspaceId, Guid stepId);
}

/// <summary>
/// Traverses the selected scenario hierarchy.
/// </summary>
public interface IDesignerHierarchyReader
{
    /// <summary>
    /// Reads one scenario in its workspace and domain.
    /// </summary>
    Scenario? Scenario(Guid workspaceId, string domainId, string id);

    /// <summary>
    /// Reads a single flow in the selected hierarchy.
    /// </summary>
    ProcessFlow? FindFlow(Guid workspaceId, string domainId, Guid id);

    /// <summary>
    /// Loads only the direct children of the requested parents.
    /// </summary>
    ProcessFlow[] ChildFlows(Guid workspaceId, string domainId, Guid[] parents);

    /// <summary>
    /// Reads directly owned steps in a hierarchy, including retired records.
    /// </summary>
    ProcessStep[] Steps(Guid workspaceId, string domainId, Guid[] flows, bool includeRetired);
}
