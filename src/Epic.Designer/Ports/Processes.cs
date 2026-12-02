using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Supplies the facts used to author scenarios and move flows.
/// </summary>
public interface IDesignerProcessReader : IDesignerHierarchyReader, IDesignerStepLookup
{
    /// <summary>
    /// Checks a domain reference without loading its concept graph.
    /// </summary>
    bool DomainExists(Guid workspaceId, string id);

    /// <summary>
    /// Lists authored scenarios within their scope, in catalogue order.
    /// </summary>
    Scenario[] Scenarios(Guid workspaceId, string domainId);

    /// <summary>
    /// Lists the scenarios of one section. An empty title selects the unnamed section together with
    /// the scenarios that have no placement.
    /// </summary>
    Scenario[] ScenariosInSection(Guid workspaceId, string domainId, string section);

    /// <summary>
    /// Reads the hierarchy of a workspace and domain.
    /// </summary>
    ProcessFlow[] Flows(Guid workspaceId, string domainId);

    /// <summary>
    /// Determines whether a scenario still refers to the root.
    /// </summary>
    bool UsesRoot(Guid workspaceId, string domainId, Guid flowId);
}

/// <summary>
/// Persists the versioned scenario and flow model.
/// </summary>
public interface IDesignerProcessWriter : IDesignerProcessReader
{
    /// <summary>
    /// Persists an authored scenario and its current version.
    /// </summary>
    void Save(Scenario value);

    /// <summary>
    /// Stores a reordered scenario without rewriting its authored document.
    /// </summary>
    void SavePlacement(Scenario value);

    /// <summary>
    /// Stores a root flow assignment without rewriting its authored document.
    /// </summary>
    void SaveFlowAssignment(Scenario value);

    /// <summary>
    /// Persists a flow with its new structure version.
    /// </summary>
    void Save(ProcessFlow value);

    /// <summary>
    /// Persists a step under its original flow.
    /// </summary>
    void Save(ProcessStep value);
}
