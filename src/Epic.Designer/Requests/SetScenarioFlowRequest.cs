using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.set_scenario_flow</c>: selects the root flow of a scenario, or clears it, at the
/// version of the scenario that was read.
/// </summary>
public sealed class SetScenarioFlowRequest() : DesignerRequestType<DesignerScenarioTarget, SetScenarioFlowInput>(TypeName, "scenario")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".set_scenario_flow";

    /// <inheritdoc/>
    public override IReadOnlyList<RequestPrecondition> Preconditions => RequiredVersion;

    /// <inheritdoc/>
    protected override DesignerScenarioTarget? ReadTarget(string address) => DesignerAddress.ReadScenario(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerScenarioTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfScenario(target.WorkspaceId, target.DomainId, target.ScenarioId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services, RequestCall<DesignerScenarioTarget, SetScenarioFlowInput> request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        RequestResult.Refused? refused = ReadVersion(request, edits: true, out long? read);
        Guid? flowId = null;
        if ((refused ??= ReadId(request.Input.ProcessFlowId, "processFlowId", out flowId)) is { } refusal)
        {
            return ValueTask.FromResult<RequestResult>(refusal);
        }

        long version = read!.Value;
        DesignerScenarioTarget target = request.Target;
        var assignment = new SetScenarioFlow(target.WorkspaceId, target.DomainId, target.ScenarioId, flowId, version);
        return RecordAsync(services, request, target.WorkspaceId,
            token => services.Processes.SetScenarioFlowAsync(assignment, token),
            saved => new RequestMade([Revised(DesignerAddress.OfScenario(target.WorkspaceId, saved.DomainId, saved.Id), version, saved.Version)],
                flowId is null ? $"Scenario {saved.Title} has no root flow now." : $"Scenario {saved.Title} has a new root flow."),
            cancellationToken);
    }
}
