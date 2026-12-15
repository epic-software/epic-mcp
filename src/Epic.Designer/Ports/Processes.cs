using Epic.Designer.Contracts;
using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Reads the retained facts needed to admit a scenario into its catalogue.
/// </summary>
public interface IDesignerScenarioCatalogueReader : IDesignerScenarioLookup
{
    /// <summary>
    /// Checks a domain reference without loading its concept graph.
    /// </summary>
    bool DomainExists(Guid workspaceId, string id);

    /// <summary>
    /// Lists the scenarios of one section. An empty title selects the unnamed section together with
    /// the scenarios that have no placement.
    /// </summary>
    Scenario[] ScenariosInSection(Guid workspaceId, string domainId, string section);
}

/// <summary>
/// Supplies the facts used to author scenarios and move flows.
/// </summary>
public interface IDesignerProcessReader : IDesignerScenarioCatalogueReader, IDesignerHierarchyReader, IDesignerStepLookup
{
    /// <summary>
    /// Lists authored scenarios within their scope, in catalogue order.
    /// </summary>
    Scenario[] Scenarios(Guid workspaceId, string domainId);

    /// <summary>
    /// Selects only link identities and titles so choosing a scenario needs no narrative.
    /// </summary>
    ScenarioReference[] ScenarioChoices(Guid workspaceId, string domainId);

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
/// Persists a scenario and its authored process structure.
/// </summary>
public interface IDesignerScenarioStructureWriter
{
    /// <summary>
    /// Persists an authored scenario and its current version.
    /// </summary>
    void Save(Scenario value);

    /// <summary>
    /// Persists a flow with its new structure version.
    /// </summary>
    void Save(ProcessFlow value);

    /// <summary>
    /// Persists a step under its original flow.
    /// </summary>
    void Save(ProcessStep value);
}

/// <summary>
/// Changes existing catalogue placement or root assignment as well as authored structure.
/// </summary>
public interface IDesignerProcessWriter : IDesignerProcessReader, IDesignerScenarioStructureWriter
{
    /// <summary>
    /// Stores a reordered scenario without rewriting its authored document.
    /// </summary>
    void SavePlacement(Scenario value);

    /// <summary>
    /// Stores a root flow assignment without rewriting its authored document.
    /// </summary>
    void SaveFlowAssignment(Scenario value);
}
