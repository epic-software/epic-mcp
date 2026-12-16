using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Requests;

namespace Epic.Designer.Requests;

/// <summary>
/// The request type <c>designer.create_scenario</c>: creates one catalogue scenario in a domain with its root flow,
/// subprocesses, steps and requirement links, in one commit, or previews it.
/// </summary>
/// <remarks>
/// <para>
/// The request ID is the idempotency key of the creation, so the service also knows a repeat of it. The request
/// carries no version: the scenario is new, and an existing scenario ID is refused by the service.
/// </para>
/// <para>
/// With <c>dryRun</c> the request checks the scenario and answers what it would create. It stores nothing, also no
/// record of the request, so the same request ID can create it later.
/// </para>
/// </remarks>
public sealed class CreateScenarioRequest() : DesignerRequestType<DesignerDomainTarget, CreateScenarioInput>(TypeName, "domain")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".create_scenario";

    /// <inheritdoc/>
    protected override DesignerDomainTarget? ReadTarget(string address) => DesignerAddress.ReadDomain(address);

    /// <inheritdoc/>
    protected override string AddressOf(DesignerDomainTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return DesignerAddress.OfDomain(target.WorkspaceId, target.DomainId);
    }

    /// <inheritdoc/>
    protected override ValueTask<RequestResult> RunAsync(DesignerRequestOperations services, RequestCall<DesignerDomainTarget, CreateScenarioInput> request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(request);
        DesignerDomainTarget domain = request.Target;
        CreateScenarioInput input = request.Input;
        var plan = new ScenarioCreationPlan(domain.WorkspaceId, domain.DomainId, input.Id, input.Title, input.Narrative, input.RootFlow?.ToPlan(),
            input.RequirementLinks);
        if (input.DryRun)
        {
            return PreviewAsync(services, plan, cancellationToken);
        }

        return RecordAsync(services, request, domain.WorkspaceId,
            token => services.ScenarioCreation.CreateAsync(plan, request.RequestId, token),
            created =>
            {
                ScenarioDetail scenario = created.Scenario;
                return new RequestMade(
                [
                    Created(DesignerAddress.OfScenario(domain.WorkspaceId, scenario.DomainId, scenario.Id), scenario.Version),
                    .. created.Flows.Select(flow => Created(DesignerAddress.OfFlow(domain.WorkspaceId, scenario.DomainId, flow.Id)))
                ], $"Scenario {scenario.Title} created with {Count(created.Flows.Length, "flow")}, {Count(created.Steps.Length, "step")} "
                    + $"and {Count(created.RequirementLinks.Length, "requirement link")}.");
            },
            cancellationToken);
    }

    private static async ValueTask<RequestResult> PreviewAsync(DesignerRequestOperations services, ScenarioCreationPlan plan,
        CancellationToken cancellationToken)
    {
        try
        {
            ScenarioCreationPreview preview = await services.ScenarioCreation.PreviewAsync(plan, cancellationToken).ConfigureAwait(false);
            int steps = preview.Flows.Sum(flow => flow.Steps.Length);
            return new RequestResult.Applied([], $"Nothing was stored. Scenario {preview.Title} would be created with "
                + $"{Count(preview.Flows.Length, "flow")}, {Count(steps, "step")} and {Count(preview.RequirementLinks.Length, "requirement link")}.")
            {
                Next = "To create it, send the same input without dryRun."
            };
        }
        catch (Exception error) when (DesignerRefusals.Refuses(error))
        {
            return DesignerRefusals.Of(error);
        }
    }

    private static string Count(int count, string thing) => count == 1 ? $"1 {thing}" : $"{count} {thing}s";
}
