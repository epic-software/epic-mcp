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
    public ScenarioDetail[] ListScenarios(Guid workspaceId, string domainId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return store.Read(reader =>
        {
            DesignerRules.RequireDomain(reader, workspaceId, domainId);
            return reader.Scenarios(workspaceId, domainId).Select(DesignerViews.Map).ToArray();
        }, cancellationToken);
    }

    /// <inheritdoc />
    public ScenarioDetail SaveScenario(SaveScenario request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        return DesignerRules.Validate(() =>
        {
            (Narrative narrative, Placement? placement) = AdmitNarrative(request.Narrative);
            return store.Write(writer =>
            {
                DesignerRules.RequireDomain(writer, request.WorkspaceId, request.DomainId);
                string id = DesignerRules.Text(request.Id, "Scenario ID");
                Scenario? previous = writer.Scenario(request.WorkspaceId, request.DomainId, id);
                var scenario = Scenario.Author(previous, request.WorkspaceId, request.DomainId, id, request.Title,
                    narrative, placement, request.ExpectedVersion);
                AdmitPlacement(writer, scenario, previous);

                if (request.NewProcessFlowId is { } newFlowId)
                {
                    (scenario, ProcessFlow root) = scenario.StartFlow(newFlowId);
                    if (writer.FindFlow(request.WorkspaceId, request.DomainId, newFlowId) is not null)
                    {
                        throw new DesignerConflictException("The scenario or the supplied process flow already exists with a flow assignment.");
                    }

                    writer.Save(root);
                }

                writer.Save(scenario);
                return DesignerViews.Map(scenario);
            }, cancellationToken);
        });
    }

    /// <inheritdoc />
    public ScenarioDetail[] ReorderScenarios(ReorderScenarios request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        if (request.Order is not { Length: > 0 } || request.Order.Any(item => item is null))
        {
            throw new DesignerValidationException("Provide an ordered list of scenarios.");
        }

        string title = request.Section?.Trim() ?? "";
        ScenarioOrderEntry[] order = request.Order.Select(item => new ScenarioOrderEntry(item.Id, item.ExpectedVersion)).ToArray();
        return DesignerRules.Validate(() => store.Write(writer =>
        {
            DesignerRules.RequireDomain(writer, request.WorkspaceId, request.DomainId);
            Scenario[] retained = writer.ScenariosInSection(request.WorkspaceId, request.DomainId, title);
            ImmutableArray<Scenario> ordered = new ScenarioSection(title, retained).Reorder(order);
            foreach (Scenario moved in ordered.Where(scenario => !retained.Any(kept => ReferenceEquals(kept, scenario))))
            {
                writer.SavePlacement(moved);
            }

            return ordered.Select(DesignerViews.Map).ToArray();
        }, cancellationToken));
    }

    /// <inheritdoc />
    public ScenarioDetail SetScenarioFlow(SetScenarioFlow request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        return DesignerRules.Validate(() => store.Write(writer =>
        {
            Scenario retained = DesignerRules.GetScenario(writer, request.WorkspaceId, request.DomainId, request.ScenarioId);
            ProcessFlow? selected = request.ProcessFlowId is { } flowId
                ? writer.FindFlow(request.WorkspaceId, request.DomainId, flowId)
                : null;
            Scenario scenario = retained.AssignFlow(request.ProcessFlowId, selected, request.ExpectedVersion);
            writer.SaveFlowAssignment(scenario);
            return DesignerViews.Map(scenario);
        }, cancellationToken));
    }

    /// <inheritdoc />
    public ProcessFlowDetail[] ListFlows(Guid workspaceId, string domainId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return store.Read(reader =>
        {
            DesignerRules.RequireDomain(reader, workspaceId, domainId);
            return reader.Flows(workspaceId, domainId).Select(DesignerViews.Map).ToArray();
        }, cancellationToken);
    }

    /// <inheritdoc />
    public ProcessFlowResult ReadFlow(Guid workspaceId, string domainId, Guid flowId, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, workspaceId, cancellationToken);
        return store.Read(reader =>
        {
            DesignerRules.RequireDomain(reader, workspaceId, domainId);
            ProcessFlow flow = reader.FindFlow(workspaceId, domainId, flowId)
                ?? throw new DesignerNotFoundException("The process flow is unavailable.");
            return MapStructure(flow, reader.Steps(workspaceId, domainId, [flowId], includeRetired: true),
                reader.ChildFlows(workspaceId, domainId, [flowId]));
        }, cancellationToken);
    }

    /// <inheritdoc />
    public ProcessFlowResult SaveFlow(SaveProcessFlow request, CancellationToken cancellationToken)
    {
        DesignerRules.RequireWorkspace(catalog, request.WorkspaceId, cancellationToken);
        DesignerRules.RequireId(request.Id, "Flow ID");
        return DesignerRules.Validate(() => store.Write(writer => SaveStructure(writer, request), cancellationToken));
    }

    private ProcessFlowResult SaveStructure(IDesignerProcessWriter writer, SaveProcessFlow request)
    {
        DesignerRules.RequireDomain(writer, request.WorkspaceId, request.DomainId);
        ProcessFlow? previous = writer.FindFlow(request.WorkspaceId, request.DomainId, request.Id);
        DesignerRules.RequireVersion(request.ExpectedVersion, previous?.StructureVersion);
        var candidate = new ProcessFlow(request.WorkspaceId, request.DomainId, request.Id, DesignerRules.Text(request.Name, "Flow name"),
            request.ParentFlowId, request.Position, previous is null ? 0 : checked(previous.StructureVersion + 1));

        ProcessFlow? parentAfter = ProcessFlowRules.ResolveParent(candidate, id => writer.FindFlow(candidate.WorkspaceId, candidate.DomainId, id));
        ProcessFlowRules.ValidatePlacement(candidate, parentAfter is not null
            && writer.UsesRoot(request.WorkspaceId, request.DomainId, request.Id));
        ProcessFlow? parentBefore = previous?.ParentFlowId is { } before ? writer.FindFlow(request.WorkspaceId, request.DomainId, before) : null;
        bool moved = previous?.ParentFlowId != request.ParentFlowId;
        bool reordered = previous?.Position != request.Position;
        if (parentBefore is not null && moved)
        {
            DesignerRules.RequireVersion(request.ExpectedPreviousParentVersion, parentBefore.StructureVersion);
        }

        if (parentAfter is not null && (moved || reordered))
        {
            DesignerRules.RequireVersion(request.ExpectedParentVersion, parentAfter.StructureVersion);
        }

        Dictionary<Guid, ProcessStep> steps = writer.Steps(request.WorkspaceId, request.DomainId, [request.Id], includeRetired: true)
            .ToDictionary(step => step.Id);
        Dictionary<Guid, ProcessFlow> children = writer.ChildFlows(request.WorkspaceId, request.DomainId, [request.Id])
            .ToDictionary(child => child.Id);
        var edits = new List<ProcessStep>();
        var seen = new HashSet<Guid>();
        foreach (ProcessStepInput? input in request.Steps ?? [])
        {
            if (input is null)
            {
                throw new DesignerValidationException("A step entry is required.");
            }


            DesignerRules.RequireId(input.Id, "Step ID");
            if (!seen.Add(input.Id))
            {
                throw new DesignerValidationException("A step can be edited once per request.");
            }

            ProcessStep? stored = steps.GetValueOrDefault(input.Id) ?? writer.FindStep(request.WorkspaceId, input.Id);
            var updated = ProcessStep.Change(candidate, stored, input.Id, input.Label, input.Description,
                input.Position, input.Retire ? clock.GetUtcNow() : null);
            steps[updated.Id] = updated;
            edits.Add(updated);
        }

        var changedChildren = new List<ProcessFlow>();
        seen.Clear();
        foreach (ChildFlowPositionInput? input in request.ChildPositions ?? [])
        {
            if (input is null)
            {
                throw new DesignerValidationException("A child position entry is required.");
            }


            if (!seen.Add(input.Id))
            {
                throw new DesignerValidationException("A child flow can be reordered once per request.");
            }

            if (!children.TryGetValue(input.Id, out ProcessFlow? child))
            {
                throw new DesignerValidationException("Only a direct child of the flow can be reordered.");
            }

            DesignerRules.RequireVersion(input.ExpectedVersion, child.StructureVersion);
            if (input.Position == child.Position)
            {
                continue;
            }

            ProcessFlow updated = child.Advance() with { Position = input.Position };
            children[updated.Id] = updated;
            changedChildren.Add(updated);
        }

        ProcessFlowRules.ValidateOrder(children.Values, steps.Values);
        if (parentAfter is not null && (moved || reordered))
        {
            ProcessFlow[] siblings = writer.ChildFlows(request.WorkspaceId, request.DomainId, [parentAfter.Id]);
            ProcessFlowRules.ValidateOrder(siblings.Where(sibling => sibling.Id != candidate.Id).Append(candidate),
                writer.Steps(request.WorkspaceId, request.DomainId, [parentAfter.Id], includeRetired: false));
        }

        writer.Save(candidate);
        foreach (ProcessStep step in edits)
        {
            writer.Save(step);
        }

        foreach (ProcessFlow child in changedChildren)
        {
            writer.Save(child);
        }

        if (parentBefore is not null && moved)
        {
            writer.Save(parentBefore.Advance());
        }

        if (parentAfter is not null && (moved || reordered))
        {
            writer.Save(parentAfter.Advance());
        }

        return MapStructure(candidate, steps.Values.Where(step => step.ProcessFlowId == request.Id), children.Values);
    }

    private static ProcessFlowResult MapStructure(ProcessFlow flow, IEnumerable<ProcessStep> steps, IEnumerable<ProcessFlow> children) =>
        new(DesignerViews.Map(flow), steps.OrderBy(step => step.Position).ThenBy(step => step.Id).Select(DesignerViews.Map).ToArray(),
            children.Where(child => child.Position.HasValue).Select(child => child.Position!.Value).Order().ToArray());

    /// <summary>
    /// Applies the catalogue invariants to a scenario using the retained section snapshot.
    /// </summary>
    internal static void AdmitPlacement(IDesignerScenarioCatalogueReader reader, Scenario scenario, Scenario? previous)
    {
        if (scenario.Placement is { } placed)
        {
            var section = new ScenarioSection(placed.Section, reader.ScenariosInSection(scenario.WorkspaceId, scenario.DomainId, placed.Section));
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
