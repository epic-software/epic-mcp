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
/// carries no version: the scenario is new, and an existing scenario ID is refused as one that exists already.
/// </para>
/// <para>
/// The receipt names the scenario, each flow with its structure version and each step at its own address, and puts
/// the reference of the plan in the name of each flow and step, so a follow-up request needs nothing but the receipt.
/// </para>
/// <para>
/// With <c>dryRun</c> the request checks the scenario and answers what it would create. It looks the request ID up as
/// a send does, so an ID that a committed request used is answered as a repeat or a reused ID, and it stores nothing,
/// also no record of the request. A dry run is sent with <c>dryRun</c> true; a creation leaves it out, so that one
/// creation has one spelling and one fingerprint.
/// </para>
/// </remarks>
public sealed class CreateScenarioRequest() : DesignerRequestType<DesignerDomainTarget, CreateScenarioInput>(TypeName, "domain")
{
    /// <summary>
    /// The name of the request type.
    /// </summary>
    public const string TypeName = DesignerRequestTypes.Module + ".create_scenario";

    /// <summary>
    /// The start of the line that a dry run answers with.
    /// </summary>
    public const string DryRunSummary = "Dry run: nothing was stored.";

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
        if (input.DryRun == false)
        {
            return ValueTask.FromResult<RequestResult>(DesignerRefusals.InvalidInput($"{RequestEnvelope.Names.Input}.dryRun",
                "dryRun is sent only as true.", "Leave dryRun out to create the scenario, or send true to check it without storing it."));
        }

        var plan = new ScenarioCreationPlan(domain.WorkspaceId, domain.DomainId, input.Id, input.Title, input.Narrative, input.RootFlow?.ToPlan(),
            input.RequirementLinks);
        var refusal = new DesignerRefusalContext(false,
            Current: new Dictionary<string, string> { ["scenario"] = ScenarioAddress(domain, input.Id) });
        if (input.DryRun == true)
        {
            return PreviewAsync(services, request, plan, refusal, cancellationToken);
        }

        return RecordAsync(services, request, domain.WorkspaceId,
            async token =>
            {
                ScenarioCreationReceipt created = await services.ScenarioCreation.CreateAsync(plan, request.RequestId, token).ConfigureAwait(false);
                // The flows are read in the same unit, so their versions and steps are those that the creation stored.
                var flows = new List<ProcessFlowResult>();
                foreach (ScenarioCreationIdentity flow in created.Flows)
                {
                    flows.Add(await services.Processes.ReadFlowAsync(domain.WorkspaceId, created.Scenario.DomainId, flow.Id, token).ConfigureAwait(false));
                }

                return (Created: created, Flows: flows);
            },
            made => Made(domain.WorkspaceId, made.Created, made.Flows),
            cancellationToken, refusal);
    }

    private static RequestMade Made(Guid workspaceId, ScenarioCreationReceipt created, List<ProcessFlowResult> flows)
    {
        ScenarioDetail scenario = created.Scenario;
        Dictionary<Guid, string> flowReferences = created.Flows.ToDictionary(flow => flow.Id, flow => flow.Reference);
        Dictionary<Guid, string> stepReferences = created.Steps.ToDictionary(step => step.Id, step => step.Reference);
        RequestEffect[] effects =
        [
            Created(DesignerAddress.OfScenario(workspaceId, scenario.DomainId, scenario.Id), scenario.Version),
            .. flows.Select(flow => Created(DesignerAddress.OfFlow(workspaceId, scenario.DomainId, flow.Flow.Id), flow.Flow.StructureVersion)
                with { Name = flowReferences[flow.Flow.Id] }),
            .. flows.SelectMany(flow => flow.Steps).Where(step => stepReferences.ContainsKey(step.Id))
                .Select(step => Created(DesignerAddress.OfStep(workspaceId, scenario.DomainId, step.ProcessFlowId, step.Id))
                    with { Name = stepReferences[step.Id] }),
            .. created.RequirementLinks.Select(link => new RequestEffect(DesignerEffects.Linked, DesignerAddress.OfRequirement(workspaceId, link.Requirement.Id),
                Revision: link.Requirement.DescriptionVersion) { Name = link.StepId.ToString("D") })
        ];
        return new RequestMade(effects, $"Scenario {scenario.Title} created with {Count(created.Flows.Length, "flow")}, "
            + $"{Count(created.Steps.Length, "step")} and {Count(created.RequirementLinks.Length, "requirement link")}.");
    }

    // A dry run runs in the unit of a send, so the request ID is looked up as for a send, and then the unit is left
    // without its commit: the preview ends the operation with an exception that only this method catches.
    private async ValueTask<RequestResult> PreviewAsync(DesignerRequestOperations services, RequestCall<DesignerDomainTarget, CreateScenarioInput> request,
        ScenarioCreationPlan plan, DesignerRefusalContext refusal, CancellationToken cancellationToken)
    {
        try
        {
            RequestResult looked = await RecordAsync<bool>(services, request, plan.WorkspaceId,
                async token => throw new PreviewMade(await services.ScenarioCreation.PreviewAsync(plan, token).ConfigureAwait(false)),
                _ => throw new InvalidOperationException("A dry run commits nothing."),
                cancellationToken, refusal).ConfigureAwait(false);
            return looked;
        }
        catch (PreviewMade made)
        {
            ScenarioCreationPreview preview = made.Preview;
            int steps = preview.Flows.Sum(flow => flow.Steps.Length);
            return new RequestResult.Applied([], $"{DryRunSummary} Scenario {preview.Title} would be created with "
                + $"{Count(preview.Flows.Length, "flow")}, {Count(steps, "step")} and {Count(preview.RequirementLinks.Length, "requirement link")}.")
            {
                Next = "To create it, send the same input without dryRun and with a new requestId."
            };
        }
    }

    private static string ScenarioAddress(DesignerDomainTarget domain, string id) =>
        string.IsNullOrWhiteSpace(id) ? DesignerAddress.OfDomain(domain.WorkspaceId, domain.DomainId)
        : DesignerAddress.OfScenario(domain.WorkspaceId, domain.DomainId, id.Trim());

    private static string Count(int count, string thing) => count == 1 ? $"1 {thing}" : $"{count} {thing}s";

    // Carries the preview of a dry run out of the unit of the store, which commits nothing when its operation fails.
    private sealed class PreviewMade(ScenarioCreationPreview preview) : Exception("The dry run of a scenario creation ends its unit without a commit.")
    {
        internal ScenarioCreationPreview Preview { get; } = preview;
    }
}
