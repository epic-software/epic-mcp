using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.reorder_scenarios</c>: saves the order of one section of the scenario catalogue of a
/// domain.
/// </summary>
/// <remarks>
/// The request names every scenario of the section with the version that was read, so it carries no version of its
/// own. The service compares each version. The receipt names each scenario whose version the new order changed.
/// </remarks>
public sealed class ReorderScenariosRequest() : DesignerRequestType<DesignerDomainTarget, ReorderScenariosInput>(TypeName, "domain")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".reorder_scenarios";

    /// <inheritdoc/>
    protected override DesignerDomainTarget? ReadTarget(string address) => DesignerAddress.ReadDomain(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerDomainTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfDomain(target.WorkspaceId, target.DomainId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services, RequestCall<DesignerDomainTarget, ReorderScenariosInput> request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        DesignerDomainTarget domain = request.Target;
        ReorderScenariosInput input = request.Input;
        var reorder = new ReorderScenarios(domain.WorkspaceId, domain.DomainId, input.Section, input.Order);
        return RecordAsync(services, request, domain.WorkspaceId,
            token => services.Processes.ReorderScenariosAsync(reorder, token),
            ordered =>
            {
                RequestEffect[] effects =
                [
                    .. ordered.Select(scenario => (Scenario: scenario, Read: ReadVersion(input.Order, scenario.Id)))
                        .Where(pair => pair.Read != pair.Scenario.Version)
                        .Select(pair => Revised(DesignerAddress.OfScenario(domain.WorkspaceId, pair.Scenario.DomainId, pair.Scenario.Id),
                            pair.Read, pair.Scenario.Version))
                ];
                string section = input.Section.Length == 0 ? "The unnamed section" : $"Section {input.Section}";
                return new RequestMade(effects, $"{section} reordered.");
            },
            cancellationToken);
    }

    private static long? ReadVersion(ScenarioOrderItem[] order, string scenarioId) =>
        order.FirstOrDefault(item => string.Equals(item.Id, scenarioId, StringComparison.Ordinal))?.ExpectedVersion;
}
