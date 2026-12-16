using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;
using Epic.Designer.Requests;

namespace Epic.Designer.Data.Remote.Services;

/// <summary>
/// The scenarios and process flows of Designer on the host: reads by route, and each edit as one typed request whose
/// result is read back.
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
    public async Task<ScenarioDetail> SaveScenarioAsync(SaveScenario request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string target = DesignerHost.Address(() => DesignerAddress.OfScenario(request.WorkspaceId, request.DomainId, request.Id));
        DesignerHostReceipt receipt = await host.SendAsync(SaveScenarioRequest.TypeName, target, DesignerHost.Version(request.ExpectedVersion),
            new SaveScenarioInput(request.Title, DesignerWire.Narrative(request.Narrative), request.NewProcessFlowId?.ToString("D")), Guid.NewGuid(),
            cancellationToken).ConfigureAwait(false);
        return await ScenarioAsync(receipt, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ScenarioDetail[]> ReorderScenariosAsync(ReorderScenarios request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string target = DesignerHost.Address(() => DesignerAddress.OfDomain(request.WorkspaceId, request.DomainId));
        _ = await host.SendAsync(ReorderScenariosRequest.TypeName, target, null, new ReorderScenariosInput(request.Section, request.Order),
            Guid.NewGuid(), cancellationToken).ConfigureAwait(false);

        // The order names every scenario of the section, so the section reads back in that order.
        ScenarioDetail[] scenarios = await DesignerHost.ReadBackAsync(() => ListScenariosAsync(request.WorkspaceId, request.DomainId, cancellationToken))
            .ConfigureAwait(false);
        return [.. request.Order.Select(item => scenarios.FirstOrDefault(scenario => scenario.Id == item.Id) ?? throw DesignerHost.Unanswered(null))];
    }

    /// <inheritdoc />
    public async Task<ScenarioDetail> SetScenarioFlowAsync(SetScenarioFlow request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string target = DesignerHost.Address(() => DesignerAddress.OfScenario(request.WorkspaceId, request.DomainId, request.ScenarioId));
        DesignerHostReceipt receipt = await host.SendAsync(SetScenarioFlowRequest.TypeName, target, DesignerHost.Version(request.ExpectedVersion),
            new SetScenarioFlowInput(request.ProcessFlowId?.ToString("D")), Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        return await ScenarioAsync(receipt, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ProcessFlowResult> SaveFlowAsync(SaveProcessFlow request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        string target = DesignerHost.Address(() => DesignerAddress.OfFlow(request.WorkspaceId, request.DomainId, request.Id));
        var input = new SaveFlowInput(request.Name, request.ParentFlowId?.ToString("D"), request.Position, request.ExpectedParentVersion,
            request.ExpectedPreviousParentVersion,
            request.Steps?.Select(step => new FlowStepInput(step.Id.ToString("D"), step.Label, step.Description, step.Position, step.Retire)).ToArray(),
            request.ChildPositions?.Select(child => new FlowChildPositionInput(child.Id.ToString("D"), child.Position, child.ExpectedVersion)).ToArray());
        DesignerHostReceipt receipt = await host.SendAsync(SaveFlowRequest.TypeName, target, DesignerHost.Version(request.ExpectedVersion), input,
            Guid.NewGuid(), cancellationToken).ConfigureAwait(false);
        DesignerFlowTarget saved = DesignerHost.Made(receipt, DesignerAddress.ReadFlow);
        return await DesignerHost.ReadBackAsync(() => ReadFlowAsync(saved.WorkspaceId, saved.DomainId, saved.FlowId, cancellationToken))
            .ConfigureAwait(false);
    }

    private async Task<ScenarioDetail> ScenarioAsync(DesignerHostReceipt receipt, CancellationToken cancellationToken)
    {
        DesignerScenarioTarget saved = DesignerHost.Made(receipt, DesignerAddress.ReadScenario);
        ScenarioDetail[] scenarios = await DesignerHost.ReadBackAsync(() => ListScenariosAsync(saved.WorkspaceId, saved.DomainId, cancellationToken))
            .ConfigureAwait(false);
        return scenarios.FirstOrDefault(scenario => scenario.Id == saved.ScenarioId) ?? throw DesignerHost.Unanswered(null);
    }
}
