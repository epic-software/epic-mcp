using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;

namespace Epic.Designer.Data.Remote.Services;

/// <summary>
/// The scenarios and process flows of Designer on the host, read by route. A change is not offered: nothing is sent
/// for it.
/// </summary>
/// <param name="host">The Designer API of the host.</param>
internal sealed class RemoteDesignerProcesses(DesignerHost host) : IDesignerProcesses
{
    /// <inheritdoc />
    public Task<ScenarioDetail[]> ListScenariosAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        host.ReadAsync<ScenarioDetail[]>(DesignerHostPaths.Scenarios(workspaceId, domainId), cancellationToken);

    /// <inheritdoc />
    public Task<ScenarioReference[]> ListScenarioChoicesAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        host.ReadAsync<ScenarioReference[]>(DesignerHostPaths.ScenarioChoices(workspaceId, domainId), cancellationToken);

    /// <inheritdoc />
    public Task<ProcessFlowDetail[]> ListFlowsAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken) =>
        host.ReadAsync<ProcessFlowDetail[]>(DesignerHostPaths.Flows(workspaceId, domainId), cancellationToken);

    /// <inheritdoc />
    public Task<ProcessFlowResult> ReadFlowAsync(Guid workspaceId, string domainId, Guid flowId, CancellationToken cancellationToken) =>
        host.ReadAsync<ProcessFlowResult>(DesignerHostPaths.Flow(workspaceId, domainId, flowId), cancellationToken);

    /// <inheritdoc />
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task<ScenarioDetail> SaveScenarioAsync(SaveScenario request, CancellationToken cancellationToken) =>
        RemoteChanges.Refuse<ScenarioDetail>();

    /// <inheritdoc />
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task<ScenarioDetail[]> ReorderScenariosAsync(ReorderScenarios request, CancellationToken cancellationToken) =>
        RemoteChanges.Refuse<ScenarioDetail[]>();

    /// <inheritdoc />
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task<ScenarioDetail> SetScenarioFlowAsync(SetScenarioFlow request, CancellationToken cancellationToken) =>
        RemoteChanges.Refuse<ScenarioDetail>();

    /// <inheritdoc />
    /// <remarks>Not offered. Nothing is sent.</remarks>
    public Task<ProcessFlowResult> SaveFlowAsync(SaveProcessFlow request, CancellationToken cancellationToken) =>
        RemoteChanges.Refuse<ProcessFlowResult>();
}
