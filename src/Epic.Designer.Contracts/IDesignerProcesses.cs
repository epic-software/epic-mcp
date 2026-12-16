namespace Epic.Designer.Contracts;

/// <summary>
/// Identifies a link target independently of the scenario's authored narrative.
/// </summary>
public sealed record ScenarioReference(string Id, string Title);

/// <summary>
/// Defines the Designer operations for processes.
/// </summary>
public interface IDesignerProcesses
{
    /// <summary>
    /// Lists scenarios for a workspace and domain.
    /// </summary>
    Task<ScenarioDetail[]> ListScenariosAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken);

    /// <summary>
    /// Lets callers choose a link target even when its narrative cannot be read.
    /// </summary>
    Task<ScenarioReference[]> ListScenarioChoicesAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken);

    /// <summary>
    /// Saves authored scenario content at the supplied version.
    /// </summary>
    Task<ScenarioDetail> SaveScenarioAsync(SaveScenario request, CancellationToken cancellationToken);

    /// <summary>
    /// Saves one section's order as a single edit without changing scenario ownership.
    /// </summary>
    Task<ScenarioDetail[]> ReorderScenariosAsync(ReorderScenarios request, CancellationToken cancellationToken);

    /// <summary>
    /// Changes the scenario's root reference atomically.
    /// </summary>
    Task<ScenarioDetail> SetScenarioFlowAsync(SetScenarioFlow request, CancellationToken cancellationToken);

    /// <summary>
    /// Lists flows so callers can select an existing root or parent by ID.
    /// </summary>
    Task<ProcessFlowDetail[]> ListFlowsAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the current flow and its directly owned steps for editing.
    /// </summary>
    Task<ProcessFlowResult> ReadFlowAsync(Guid workspaceId, string domainId, Guid flowId, CancellationToken cancellationToken);

    /// <summary>
    /// Saves a flow, its position and the supplied step edits.
    /// </summary>
    Task<ProcessFlowResult> SaveFlowAsync(SaveProcessFlow request, CancellationToken cancellationToken);
}
