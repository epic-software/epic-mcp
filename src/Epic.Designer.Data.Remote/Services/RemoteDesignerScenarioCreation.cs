using Epic.Designer.Addresses;
using Epic.Designer.Contracts;
using Epic.Designer.Data.Remote.Hosting;
using Epic.Designer.Requests;

namespace Epic.Designer.Data.Remote.Services;

/// <summary>
/// Previews and creates a scenario on the host. A preview is a dry run of the host; a creation is one typed request
/// whose request ID is the idempotency key, so a repeat with the same key answers what the first one made.
/// </summary>
/// <remarks>
/// The receipt of a creation names the scenario and its flows in the order the service creates them. The identities of
/// the steps and the requirement links are read back from the flows and the requirement list, in the order the local
/// service answers them.
/// </remarks>
/// <param name="host">The Designer API of the host.</param>
internal sealed class RemoteDesignerScenarioCreation(DesignerHost host) : IDesignerScenarioCreation
{
    /// <inheritdoc />
    public Task<ScenarioCreationPreview> PreviewAsync(ScenarioCreationPlan plan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return host.AskAsync<ScenarioCreationPreview>(DesignerHostPaths.ScenarioPreviews(plan.WorkspaceId), plan, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<ScenarioCreationReceipt> CreateAsync(ScenarioCreationPlan plan, Guid idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (idempotencyKey == Guid.Empty)
        {
            throw new DesignerValidationException("Creation idempotency key is required.");
        }

        string target = DesignerHost.Address(() => DesignerAddress.OfDomain(plan.WorkspaceId, plan.DomainId));
        var input = new CreateScenarioInput(plan.Id, plan.Title, DesignerWire.Narrative(plan.Narrative), RootFlow(plan.RootFlow), plan.RequirementLinks);
        DesignerHostReceipt receipt = await host.SendAsync(CreateScenarioRequest.TypeName, target, null, input, idempotencyKey, cancellationToken)
            .ConfigureAwait(false);
        return await DesignerHost.ReadBackAsync(() => ReceiptAsync(plan, receipt, cancellationToken)).ConfigureAwait(false);
    }

    private async Task<ScenarioCreationReceipt> ReceiptAsync(ScenarioCreationPlan plan, DesignerHostReceipt receipt, CancellationToken cancellationToken)
    {
        DesignerScenarioTarget created = DesignerHost.Made(receipt, DesignerAddress.ReadScenario);
        DesignerFlowTarget[] flows = [.. (receipt.Effects ?? []).Select(effect => DesignerAddress.ReadFlow(effect.Address)).OfType<DesignerFlowTarget>()];
        PlannedFlow[] planned = Planned(plan.RootFlow);
        if (flows.Length != planned.Length)
        {
            throw DesignerHost.Unanswered(null);
        }

        ScenarioDetail[] scenarios = await host.ReadAsync<ScenarioDetail[]>(DesignerHostPaths.Scenarios(created.WorkspaceId, created.DomainId),
            cancellationToken).ConfigureAwait(false);
        ScenarioDetail scenario = scenarios.FirstOrDefault(item => item.Id == created.ScenarioId) ?? throw DesignerHost.Unanswered(null);

        var steps = new List<ScenarioCreationIdentity>();
        for (int index = 0; index < flows.Length; index++)
        {
            DesignerFlowTarget flow = flows[index];
            ProcessFlowResult read = await host.ReadAsync<ProcessFlowResult>(DesignerHostPaths.Flow(flow.WorkspaceId, flow.DomainId, flow.FlowId),
                cancellationToken).ConfigureAwait(false);
            // Positions of the steps of one flow are distinct, and the service answers them in position order.
            steps.AddRange(planned[index].Steps.OrderBy(step => step.Position)
                .Select(step => new ScenarioCreationIdentity(step.Reference.Trim(), read.Steps.First(saved => saved.Position == step.Position).Id)));
        }

        StepRequirementLinkReceipt[] links = [];
        if (plan.RequirementLinks is { Length: > 0 } bindings)
        {
            RequirementDetail[] requirements = await host.ReadAsync<RequirementDetail[]>(DesignerHostPaths.Requirements(created.WorkspaceId),
                cancellationToken).ConfigureAwait(false);
            links = [.. bindings.Select(binding => new StepRequirementLinkReceipt(
                steps.First(step => step.Reference == binding.StepReference.Trim()).Id,
                requirements.First(requirement => string.Equals(requirement.Id, binding.RequirementId.Trim(), StringComparison.OrdinalIgnoreCase))))];
        }

        return new(scenario, [.. planned.Select((flow, index) => new ScenarioCreationIdentity(flow.Reference, flows[index].FlowId))], [.. steps], links);
    }

    // The flows in the order the service creates them: the root, then the children of each flow in that order by position.
    private static PlannedFlow[] Planned(ScenarioRootFlowInput? root)
    {
        if (root is null)
        {
            return [];
        }

        ILookup<string, ScenarioSubprocessInput> children = (root.Subprocesses ?? []).ToLookup(child => child.ParentReference.Trim(), StringComparer.Ordinal);
        List<PlannedFlow> flows = [new(root.Reference.Trim(), root.Steps ?? [])];
        for (int index = 0; index < flows.Count; index++)
        {
            flows.AddRange(children[flows[index].Reference].OrderBy(child => child.Position)
                .Select(child => new PlannedFlow(child.Reference.Trim(), child.Steps ?? [])));
        }

        return [.. flows];
    }

    private static CreateScenarioRootFlow? RootFlow(ScenarioRootFlowInput? root) => root is null
        ? null
        : new(root.Reference, root.Name, root.Steps, root.Subprocesses?.Select(subprocess => new CreateScenarioSubprocess(subprocess.Reference,
            subprocess.ParentReference, subprocess.Name, subprocess.Position,
            subprocess.Steps?.Select(step => new CreateScenarioSubprocessStep(step.Reference, step.Label, step.Description, step.Position)).ToArray()))
            .ToArray());

    private sealed record PlannedFlow(string Reference, ScenarioStepInput[] Steps);
}
