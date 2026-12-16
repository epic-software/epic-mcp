using System.Collections.Immutable;
using Epic.Designer.Contracts;
using Epic.Designer.Domain;
using Epic.Workspace.Contracts;
using Authoring = Epic.Designer.Contracts.ScenarioNarrative;
using Narrative = Epic.Designer.Domain.ScenarioNarrative;
using Placement = Epic.Designer.Domain.ScenarioPlacement;

namespace Epic.Designer;

/// <summary>
/// Applies scenario and flow edits against the directly affected structures.
/// </summary>
public sealed class DesignerProcesses(IDesignerStore<IDesignerProcessReader, IDesignerProcessWriter> store,
    IWorkspaceCatalogQueryService catalog, TimeProvider clock) : IDesignerProcesses
{
    /// <inheritdoc />
    public async Task<ScenarioDetail[]> ListScenariosAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return await store.ReadAsync(workspaceId, async reader =>
        {
            await DesignerRules.RequireDomainAsync(reader, workspaceId, domainId, cancellationToken).ConfigureAwait(false);
            Scenario[] scenarios = await reader.ScenariosAsync(workspaceId, domainId, cancellationToken).ConfigureAwait(false);
            return scenarios.Select(DesignerViews.Map).ToArray();
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ScenarioReference[]> ListScenarioChoicesAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return await store.ReadAsync(workspaceId, async reader =>
        {
            await DesignerRules.RequireDomainAsync(reader, workspaceId, domainId, cancellationToken).ConfigureAwait(false);
            return await reader.ScenarioChoicesAsync(workspaceId, domainId, cancellationToken).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ScenarioDetail> SaveScenarioAsync(SaveScenario request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        return await DesignerRules.ValidateAsync(() =>
        {
            (Narrative narrative, Placement? placement) = AdmitNarrative(request.Narrative);
            return store.WriteAsync(request.WorkspaceId, async writer =>
            {
                await DesignerRules.RequireDomainAsync(writer, request.WorkspaceId, request.DomainId, cancellationToken).ConfigureAwait(false);
                string id = DesignerRules.Text(request.Id, "Scenario ID");
                Scenario? previous = await writer.ScenarioAsync(request.WorkspaceId, request.DomainId, id, cancellationToken).ConfigureAwait(false);
                var scenario = Scenario.Author(previous, request.WorkspaceId, request.DomainId, id, request.Title,
                    narrative, placement, request.ExpectedVersion);
                await AdmitPlacementAsync(writer, scenario, previous, cancellationToken).ConfigureAwait(false);

                if (request.NewProcessFlowId is { } newFlowId)
                {
                    if (scenario.ProcessFlowId.HasValue
                        || await writer.FindFlowAsync(request.WorkspaceId, request.DomainId, newFlowId, cancellationToken).ConfigureAwait(false) is not null)
                    {
                        throw new DesignerConflictException("The scenario or the supplied process flow already exists with a flow assignment.",
                            DesignerConflictReason.FlowAssigned);
                    }

                    (scenario, ProcessFlow root) = scenario.StartFlow(newFlowId);

                    await writer.SaveAsync(root, cancellationToken).ConfigureAwait(false);
                }

                await writer.SaveAsync(scenario, cancellationToken).ConfigureAwait(false);
                return DesignerViews.Map(scenario);
            }, cancellationToken);
        }).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ScenarioDetail[]> ReorderScenariosAsync(ReorderScenarios request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        if (request.Order is not { Length: > 0 } || request.Order.Any(item => item is null))
        {
            throw new DesignerValidationException("Provide an ordered list of scenarios.");
        }

        string title = request.Section?.Trim() ?? "";
        ScenarioOrderEntry[] order = request.Order.Select(item => new ScenarioOrderEntry(item.Id, item.ExpectedVersion)).ToArray();
        return await DesignerRules.ValidateAsync(() => store.WriteAsync(request.WorkspaceId, async writer =>
        {
            await DesignerRules.RequireDomainAsync(writer, request.WorkspaceId, request.DomainId, cancellationToken).ConfigureAwait(false);
            Scenario[] retained = await writer.ScenariosInSectionAsync(request.WorkspaceId, request.DomainId, title, cancellationToken)
                .ConfigureAwait(false);
            ImmutableArray<Scenario> ordered = new ScenarioSection(title, retained).Reorder(order);
            foreach (Scenario moved in ordered.Where(scenario => !retained.Any(kept => ReferenceEquals(kept, scenario))))
            {
                await writer.SavePlacementAsync(moved, cancellationToken).ConfigureAwait(false);
            }

            return ordered.Select(DesignerViews.Map).ToArray();
        }, cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ScenarioDetail> SetScenarioFlowAsync(SetScenarioFlow request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        return await DesignerRules.ValidateAsync(() => store.WriteAsync(request.WorkspaceId, async writer =>
        {
            Scenario retained = await DesignerRules.GetScenarioAsync(writer, request.WorkspaceId, request.DomainId, request.ScenarioId,
                cancellationToken).ConfigureAwait(false);
            ProcessFlow? selected = request.ProcessFlowId is { } flowId
                ? await writer.FindFlowAsync(request.WorkspaceId, request.DomainId, flowId, cancellationToken).ConfigureAwait(false)
                : null;
            Scenario scenario = retained.AssignFlow(request.ProcessFlowId, selected, request.ExpectedVersion);
            await writer.SaveFlowAssignmentAsync(scenario, cancellationToken).ConfigureAwait(false);
            return DesignerViews.Map(scenario);
        }, cancellationToken)).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ProcessFlowDetail[]> ListFlowsAsync(Guid workspaceId, string domainId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return await store.ReadAsync(workspaceId, async reader =>
        {
            await DesignerRules.RequireDomainAsync(reader, workspaceId, domainId, cancellationToken).ConfigureAwait(false);
            ProcessFlow[] flows = await reader.FlowsAsync(workspaceId, domainId, cancellationToken).ConfigureAwait(false);
            return flows.Select(DesignerViews.Map).ToArray();
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ProcessFlowResult> ReadFlowAsync(Guid workspaceId, string domainId, Guid flowId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return await store.ReadAsync(workspaceId, async reader =>
        {
            await DesignerRules.RequireDomainAsync(reader, workspaceId, domainId, cancellationToken).ConfigureAwait(false);
            ProcessFlow flow = await reader.FindFlowAsync(workspaceId, domainId, flowId, cancellationToken).ConfigureAwait(false)
                ?? throw new DesignerNotFoundException("The process flow is unavailable.");
            ProcessStep[] steps = await reader.StepsAsync(workspaceId, domainId, [flowId], includeRetired: true, cancellationToken)
                .ConfigureAwait(false);
            return MapStructure(flow, steps, await reader.ChildFlowsAsync(workspaceId, domainId, [flowId], cancellationToken).ConfigureAwait(false));
        }, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<ProcessFlowResult> SaveFlowAsync(SaveProcessFlow request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        DesignerRules.RequireId(request.Id, "Flow ID");
        return await DesignerRules.ValidateAsync(() => store.WriteAsync(request.WorkspaceId,
            writer => SaveStructureAsync(writer, request, cancellationToken), cancellationToken)).ConfigureAwait(false);
    }

    private async Task<ProcessFlowResult> SaveStructureAsync(IDesignerProcessWriter writer, SaveProcessFlow request,
        CancellationToken cancellationToken)
    {
        await DesignerRules.RequireDomainAsync(writer, request.WorkspaceId, request.DomainId, cancellationToken).ConfigureAwait(false);
        Guid workspace = request.WorkspaceId;
        string domain = request.DomainId;
        DateTimeOffset now = clock.GetUtcNow();
        await RequireEditableStepsAsync(writer, request, cancellationToken).ConfigureAwait(false);
        var edit = new ProcessFlowEdit(workspace, domain, request.Id, request.Name, request.ParentFlowId, request.Position,
            request.ExpectedVersion, request.ExpectedParentVersion, request.ExpectedPreviousParentVersion,
            [.. (request.Steps ?? []).Select(input => input is null ? null
                : new StepEdit(input.Id, input.Label, input.Description, input.Position, input.Retire ? now : null))],
            [.. (request.ChildPositions ?? []).Select(input => input is null ? null
                : new ChildPosition(input.Id, input.Position, input.ExpectedVersion))]);
        FlowRevision revision = await edit.ApplyAsync(
            (id, token) => writer.FindFlowAsync(workspace, domain, id, token),
            (id, token) => writer.UsesRootAsync(workspace, domain, id, token),
            (id, token) => FlowContentsAsync(writer, workspace, domain, id, includeRetired: id == request.Id, token),
            (id, token) => writer.FindStepAsync(workspace, id, token),
            cancellationToken).ConfigureAwait(false);

        await writer.SaveAsync(revision.Flow, cancellationToken).ConfigureAwait(false);
        foreach (ProcessStep step in revision.EditedSteps)
        {
            await writer.SaveAsync(step, cancellationToken).ConfigureAwait(false);
        }

        foreach (ProcessFlow flow in revision.RelatedChanges)
        {
            await writer.SaveAsync(flow, cancellationToken).ConfigureAwait(false);
        }

        return MapStructure(revision.Flow, revision.Contents.Steps, revision.Contents.Children);
    }

    // Names why a step edit cannot apply before the domain refuses it, so a caller can tell a retired step, a step of
    // another flow and a step that is not there apart from an edit that read an old version.
    // The steps of the flow itself are read scoped to the flow; only a step that is not one of them is looked up by its ID.
    private static async Task RequireEditableStepsAsync(IDesignerProcessWriter writer, SaveProcessFlow request, CancellationToken cancellationToken)
    {
        ProcessStepInput[] inputs = [.. (request.Steps ?? []).OfType<ProcessStepInput>()];
        if (inputs.Length == 0)
        {
            return;
        }

        Dictionary<Guid, ProcessStep> own = (await writer.StepsAsync(request.WorkspaceId, request.DomainId, [request.Id], includeRetired: true,
            cancellationToken).ConfigureAwait(false)).ToDictionary(step => step.Id);
        foreach (ProcessStepInput input in inputs)
        {
            ProcessStep? retained = own.TryGetValue(input.Id, out ProcessStep? step)
                ? step
                : await writer.FindStepAsync(request.WorkspaceId, input.Id, cancellationToken).ConfigureAwait(false);
            if (retained is null)
            {
                if (input.Retire)
                {
                    throw new DesignerNotFoundException("The process step is unavailable.");
                }

                continue;
            }

            if (retained.ProcessFlowId != request.Id || retained.DomainId != request.DomainId)
            {
                throw new DesignerConflictException("A step cannot change its owning flow.", DesignerConflictReason.StepInOtherFlow);
            }

            if (retained.RetiredAtUtc is not null)
            {
                throw new DesignerConflictException("Only an active step can be edited or retired.", DesignerConflictReason.StepRetired);
            }
        }
    }

    // Only the edited flow includes its retired steps, whose identities cannot be reused.
    private static async Task<FlowContents> FlowContentsAsync(IDesignerProcessReader reader, Guid workspace, string domain, Guid flowId,
        bool includeRetired, CancellationToken cancellationToken)
    {
        ProcessStep[] steps = await reader.StepsAsync(workspace, domain, [flowId], includeRetired, cancellationToken).ConfigureAwait(false);
        return new(steps, await reader.ChildFlowsAsync(workspace, domain, [flowId], cancellationToken).ConfigureAwait(false));
    }

    private static ProcessFlowResult MapStructure(ProcessFlow flow, IEnumerable<ProcessStep> steps, IEnumerable<ProcessFlow> children) =>
        new(DesignerViews.Map(flow), steps.OrderBy(step => step.Position).ThenBy(step => step.Id).Select(DesignerViews.Map).ToArray(),
            children.Where(child => child.Position.HasValue).Select(child => child.Position!.Value).Order().ToArray());

    /// <summary>
    /// Applies the catalogue invariants to a scenario using the retained section snapshot.
    /// </summary>
    internal static async Task AdmitPlacementAsync(IDesignerScenarioCatalogueReader reader, Scenario scenario, Scenario? previous,
        CancellationToken cancellationToken)
    {
        if (scenario.Placement is { } placed)
        {
            var section = new ScenarioSection(placed.Section, await reader.ScenariosInSectionAsync(scenario.WorkspaceId, scenario.DomainId,
                placed.Section, cancellationToken).ConfigureAwait(false));
            section.Admit(scenario, previous);
        }
    }

    /// <summary>
    /// Admits authored content and placement through the scenario domain rules.
    /// </summary>
    internal static (Narrative Narrative, Placement? Placement) AdmitNarrative(Authoring value)
    {
        if (value?.StartingFacts is null || value.Interaction is null)
        {
            throw new DesignerValidationException("The scenario needs starting facts and an interaction.");
        }

        var narrative = Narrative.Admit(value.BusinessPurpose, value.StartingFacts.Preconditions,
            value.StartingFacts.Assumptions, value.Interaction.Participant, value.Interaction.Trigger, value.Interaction.InformationUsed,
            value.Interaction.Actions, value.SuccessfulOutcome,
            value.AlternativeOutcomes?.Select(outcome => outcome is null ? null : new ScenarioAlternative(outcome.Title, outcome.Outcome, outcome.Unresolved)),
            value.OpenQuestions?.Select(question => question is null ? null : new ScenarioOpenQuestion(question.Question, question.Blocks)),
            value.SourceSections, value.ProcessDiagram);
        Placement? placement = value.Placement is { } authored
            ? Placement.Admit(authored.Section, authored.Group, authored.SectionOrder, authored.Position, authored.IsGroupOverview)
            : null;
        return (narrative, placement);
    }
}
