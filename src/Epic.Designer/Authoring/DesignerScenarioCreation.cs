using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;

namespace Epic.Designer;

/// <summary>
/// Validates one new scenario against the current catalogue and commits its structure and applicability together.
/// </summary>
public sealed class DesignerScenarioCreation(IDesignerStore<IDesignerScenarioCreationReader, IDesignerScenarioCreationWriter> store,
    IWorkspaceCatalogQueryService catalog) : IDesignerScenarioCreation
{
    /// <inheritdoc />
    public async Task<ScenarioCreationPreview> PreviewAsync(ScenarioCreationPlan plan, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        DesignerRules.RequireWorkspace(catalog, plan.WorkspaceId, cancellationToken);
        return await DesignerRules.ValidateAsync(() => store.ReadAsync(plan.WorkspaceId, async reader =>
        {
            await DesignerRules.RequireDomainAsync(reader, plan.WorkspaceId, plan.DomainId, cancellationToken).ConfigureAwait(false);
            return (await PrepareAsync(reader, plan, cancellationToken).ConfigureAwait(false)).Preview();
        }, cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ScenarioCreationReceipt> CreateAsync(ScenarioCreationPlan plan, Guid idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        DesignerRules.RequireId(idempotencyKey, "Creation idempotency key");
        DesignerRules.RequireWorkspace(catalog, plan.WorkspaceId, cancellationToken);
        string fingerprint = ScenarioCreationFingerprint.Of(plan);

        return await DesignerRules.ValidateAsync(() => store.WriteAsync(plan.WorkspaceId, async writer =>
        {
            await DesignerRules.RequireDomainAsync(writer, plan.WorkspaceId, plan.DomainId, cancellationToken).ConfigureAwait(false);
            if (await writer.FindCreationAsync(plan.WorkspaceId, plan.DomainId, idempotencyKey, cancellationToken).ConfigureAwait(false) is { } retained)
            {
                return retained.Fingerprint == fingerprint
                    ? retained.Receipt
                    : throw new DesignerConflictException("This creation key already belongs to a different request.", DesignerConflictReason.KeyReused);
            }

            PreparedCreation prepared = await PrepareAsync(writer, plan, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            writer.Insert(prepared.Scenario, prepared.Flows.Select(static flow => flow.Value),
                prepared.Flows.SelectMany(static flow => flow.Steps).Select(static step => step.Value),
                prepared.Links.Select(link => new StepRequirement(plan.WorkspaceId, link.Step.Value.Id, link.Requirement.Id, null)));

            ScenarioCreationReceipt receipt = prepared.Receipt();
            writer.RecordCreation(plan.WorkspaceId, plan.DomainId, idempotencyKey, new(fingerprint, receipt));
            return receipt;
        }, cancellationToken)).ConfigureAwait(false);
    }

    private static async Task<PreparedCreation> PrepareAsync(IDesignerScenarioCreationReader reader, ScenarioCreationPlan plan,
        CancellationToken cancellationToken)
    {
        string id = DesignerRules.Text(plan.Id, "Scenario ID");
        if (await reader.ScenarioAsync(plan.WorkspaceId, plan.DomainId, id, cancellationToken).ConfigureAwait(false) is not null)
        {
            throw new DesignerConflictException($"Scenario '{id}' already exists. Read the scenario catalogue before editing it.",
                DesignerConflictReason.AlreadyExists);
        }

        (Domain.ScenarioNarrative narrative, Domain.ScenarioPlacement? placement) = DesignerProcesses.AdmitNarrative(plan.Narrative);
        var scenario = Scenario.Author(null, plan.WorkspaceId, plan.DomainId, id, plan.Title, narrative, placement, null);
        await DesignerProcesses.AdmitPlacementAsync(reader, scenario, null, cancellationToken).ConfigureAwait(false);

        var steps = new Dictionary<string, PreparedStep>(StringComparer.Ordinal);
        List<PreparedFlow> flows = [];
        if (plan.RootFlow is { } root)
        {
            ProcessFlow rootFlow;
            (scenario, rootFlow) = scenario.StartFlow(Guid.NewGuid());
            flows = PrepareFlows(root with { Name = DesignerRules.Text(root.Name, "Root flow name") }, rootFlow, steps, cancellationToken);
        }

        var links = new List<PreparedLink>();
        var pairs = new HashSet<(string StepReference, string RequirementId)>();
        var requirements = new Dictionary<string, RequirementDetail>(StringComparer.Ordinal);
        foreach (ScenarioRequirementBinding? binding in plan.RequirementLinks ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (binding is null)
            {
                throw new DesignerValidationException("A requirement link entry is required.");
            }

            string reference = DesignerRules.Text(binding.StepReference, "Requirement link step reference");
            if (!steps.TryGetValue(reference, out PreparedStep? step))
            {
                throw new DesignerValidationException($"Requirement links must identify a new step. Step reference '{reference}' was not found.");
            }

            string requirementId = Requirement.NormalizeId(binding.RequirementId);
            if (!pairs.Add((reference, requirementId)))
            {
                throw new DesignerValidationException($"Requirement '{requirementId}' is linked to step '{reference}' more than once.");
            }

            if (!requirements.TryGetValue(requirementId, out RequirementDetail? requirement))
            {
                Requirement retained = await reader.RequirementAsync(plan.WorkspaceId, requirementId, cancellationToken).ConfigureAwait(false)
                    ?? throw new DesignerNotFoundException($"Requirement '{requirementId}' is unavailable. Read the shared requirement catalogue.");
                requirement = DesignerViews.Map(retained);
                requirements.Add(requirementId, requirement);
            }

            if (binding.ExpectedDescriptionVersion is { } expected)
            {
                DesignerRules.RequireWording(expected, requirement.Description);
            }

            links.Add(new(step, requirement));
        }

        return new(scenario, flows, links);
    }

    private static List<PreparedFlow> PrepareFlows(ScenarioRootFlowInput root, ProcessFlow rootFlow,
        Dictionary<string, PreparedStep> steps, CancellationToken cancellationToken)
    {
        string rootReference = DesignerRules.Text(root.Reference, "Root flow reference");
        var subprocesses = new Dictionary<string, ScenarioSubprocessInput>(StringComparer.Ordinal);
        foreach (ScenarioSubprocessInput? input in root.Subprocesses ?? [])
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (input is null)
            {
                throw new DesignerValidationException("A subprocess entry is required.");
            }

            string reference = DesignerRules.Text(input.Reference, "Subprocess reference");
            string parent = DesignerRules.Text(input.ParentReference, "Subprocess parent reference");
            if (reference == rootReference || !subprocesses.TryAdd(reference, input with { Reference = reference, ParentReference = parent }))
            {
                throw new DesignerValidationException($"Flow reference '{reference}' is used more than once.");
            }
        }

        ILookup<string, ScenarioSubprocessInput> childrenByParent = subprocesses.Values.ToLookup(child => child.ParentReference, StringComparer.Ordinal);
        List<PreparedFlow> flows = [PrepareFlow(rootReference, null, rootFlow with { Name = root.Name }, root.Steps, steps)];
        for (var index = 0; index < flows.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PreparedFlow parent = flows[index];
            var children = new List<ProcessFlow>();
            foreach (ScenarioSubprocessInput input in childrenByParent[parent.Reference].OrderBy(child => child.Position))
            {
                var child = new ProcessFlow(rootFlow.WorkspaceId, rootFlow.DomainId, Guid.NewGuid(),
                    DesignerRules.Text(input.Name, "Subprocess name"), parent.Value.Id, input.Position, 0);
                children.Add(child);
                flows.Add(PrepareFlow(input.Reference, parent.Reference, child, input.Steps, steps));
            }

            ProcessFlowRules.ValidateOrder(children, parent.Steps.Select(step => step.Value));
        }

        if (flows.Count != subprocesses.Count + 1)
        {
            var reachable = flows.Select(flow => flow.Reference).ToHashSet(StringComparer.Ordinal);
            string unresolved = subprocesses.Keys.First(reference => !reachable.Contains(reference));
            throw new DesignerValidationException($"Subprocess '{unresolved}' must reach the root through its parent references without a cycle.");
        }

        return flows;
    }

    private static PreparedFlow PrepareFlow(string reference, string? parent, ProcessFlow flow, ScenarioStepInput[]? inputs,
        Dictionary<string, PreparedStep> steps)
    {
        ProcessFlowRules.ValidatePlacement(flow, usedAsRoot: parent is null);
        var owned = new List<PreparedStep>();
        foreach (ScenarioStepInput? input in inputs ?? [])
        {
            if (input is null)
            {
                throw new DesignerValidationException("A step entry is required.");
            }

            string stepReference = DesignerRules.Text(input.Reference, "Step reference");
            var step = new PreparedStep(stepReference,
                ProcessStep.Change(flow, null, Guid.NewGuid(), input.Label, input.Description, input.Position, null));
            if (!steps.TryAdd(stepReference, step))
            {
                throw new DesignerValidationException($"Step reference '{stepReference}' is used more than once.");
            }

            owned.Add(step);
        }

        return new(reference, parent, flow, owned.OrderBy(step => step.Value.Position).ToArray());
    }

    private sealed record PreparedStep(string Reference, ProcessStep Value);

    private sealed record PreparedFlow(string Reference, string? ParentReference, ProcessFlow Value, PreparedStep[] Steps);

    private sealed record PreparedLink(PreparedStep Step, RequirementDetail Requirement);

    private sealed record PreparedCreation(Scenario Scenario, List<PreparedFlow> Flows, List<PreparedLink> Links)
    {
        public ScenarioCreationPreview Preview() =>
            new(Scenario.Id, Scenario.Title, DesignerViews.Map(Scenario).Narrative,
                Flows.Select(flow => new ScenarioFlowPreview(flow.Reference, flow.ParentReference, flow.Value.Name, flow.Value.Position,
                    flow.Steps.Select(step => new ScenarioStepInput(step.Reference, step.Value.Label, step.Value.Description, step.Value.Position)).ToArray())).ToArray(),
                Links.Select(link => new ScenarioBindingPreview(link.Step.Reference, link.Requirement)).ToArray());

        public ScenarioCreationReceipt Receipt() =>
            new(DesignerViews.Map(Scenario),
                Flows.Select(flow => new ScenarioCreationIdentity(flow.Reference, flow.Value.Id)).ToArray(),
                Flows.SelectMany(flow => flow.Steps).Select(step => new ScenarioCreationIdentity(step.Reference, step.Value.Id)).ToArray(),
                Links.Select(link => new StepRequirementLinkReceipt(link.Step.Value.Id, link.Requirement)).ToArray());
    }
}
