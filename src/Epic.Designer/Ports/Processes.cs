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
    Task<bool> DomainExistsAsync(Guid workspaceId, string id, CancellationToken cancellationToken);

    /// <summary>
    /// Lists the scenarios of one section. An empty title selects the unnamed section together with
    /// the scenarios that have no placement.
    /// </summary>
    Task<Scenario[]> ScenariosInSectionAsync(Guid workspaceId, string domainId, string section, CancellationToken cancellationToken);
}

/// <summary>
/// Supplies the facts used to author scenarios and move flows.
/// </summary>
public interface IDesignerProcessReader : IDesignerScenarioCatalogueReader, IDesignerHierarchyReader, IDesignerStepLookup
{
    /// <summary>
    /// Lists authored scenarios within their scope, in catalogue order.
    /// </summary>
    Task<Scenario[]> ScenariosAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken);

    /// <summary>
    /// Selects only link identities and titles so choosing a scenario needs no narrative.
    /// </summary>
    Task<ScenarioReference[]> ScenarioChoicesAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the hierarchy of a workspace and domain.
    /// </summary>
    Task<ProcessFlow[]> FlowsAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken);

    /// <summary>
    /// Determines whether a scenario still refers to the root.
    /// </summary>
    Task<bool> UsesRootAsync(Guid workspaceId, string domainId, Guid flowId, CancellationToken cancellationToken);
}

/// <summary>
/// Persists a scenario and its authored process structure.
/// </summary>
public interface IDesignerScenarioStructureWriter
{
    /// <summary>
    /// Persists an authored scenario and its current version.
    /// </summary>
    Task SaveAsync(Scenario value, CancellationToken cancellationToken);

    /// <summary>
    /// Persists a flow with its new structure version.
    /// </summary>
    Task SaveAsync(ProcessFlow value, CancellationToken cancellationToken);

    /// <summary>
    /// Persists a step under its original flow.
    /// </summary>
    Task SaveAsync(ProcessStep value, CancellationToken cancellationToken);
}

/// <summary>
/// Changes existing catalogue placement or root assignment as well as authored structure.
/// </summary>
public interface IDesignerProcessWriter : IDesignerProcessReader, IDesignerScenarioStructureWriter
{
    /// <summary>
    /// Stores a reordered scenario without rewriting its authored document.
    /// </summary>
    Task SavePlacementAsync(Scenario value, CancellationToken cancellationToken);

    /// <summary>
    /// Stores a root flow assignment without rewriting its authored document.
    /// </summary>
    Task SaveFlowAssignmentAsync(Scenario value, CancellationToken cancellationToken);
}
