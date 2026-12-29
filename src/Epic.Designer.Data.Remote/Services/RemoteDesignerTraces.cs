using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;

namespace Epic.Designer.Data.Remote.Services;

/// <summary>
/// The traces of the host, with the evidence and work items as they were recorded.
/// </summary>
/// <param name="host">The Designer API of the host.</param>
internal sealed class RemoteDesignerTraces(DesignerHost host) : IDesignerTraces
{
    /// <inheritdoc />
    public Task<ScenarioTrace> ReadScenarioTraceAsync(Guid workspaceId, string domainId, string scenarioId, CancellationToken cancellationToken) =>
        host.ReadEvidenceAsync<ScenarioTrace>(DesignerHostPaths.ScenarioTrace(workspaceId, domainId, scenarioId), cancellationToken);

    /// <inheritdoc />
    public Task<RequirementTrace> ReadRequirementAsync(Guid workspaceId, string requirementId, CancellationToken cancellationToken) =>
        host.ReadEvidenceAsync<RequirementTrace>(DesignerHostPaths.RequirementTrace(workspaceId, requirementId), cancellationToken);
}
