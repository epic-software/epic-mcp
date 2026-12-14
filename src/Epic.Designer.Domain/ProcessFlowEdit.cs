namespace Epic.Designer.Domain;

/// <summary>
/// Describes one edit to a step. Only a retirement has a timestamp.
/// </summary>
public sealed record StepEdit(Guid Id, string Label, string Description, int Position, DateTimeOffset? RetireAt);

/// <summary>
/// Keeps the version the author saw for a direct child, even if its position stays the same.
/// </summary>
public sealed record ChildPosition(Guid Id, int Position, long ExpectedVersion);

/// <summary>
/// Describes the direct contents of one flow, including retired steps whose identities cannot be reused.
/// </summary>
public sealed record FlowContents(IReadOnlyList<ProcessStep> Steps, IReadOnlyList<ProcessFlow> Children);

/// <summary>
/// Separates the resulting view from the records that must be written atomically.
/// </summary>
public sealed record FlowRevision(ProcessFlow Flow, FlowContents Contents, IReadOnlyList<ProcessStep> EditedSteps,
    IReadOnlyList<ProcessFlow> RelatedChanges);

/// <summary>
/// Validates one structural edit against the affected flows before any change can be staged.
/// </summary>
public sealed record ProcessFlowEdit(Guid WorkspaceId, string DomainId, Guid Id, string Name, Guid? ParentId, int? Position,
    long? ExpectedVersion, long? ExpectedParentVersion, long? ExpectedPreviousParentVersion,
    IReadOnlyList<StepEdit?> Steps, IReadOnlyList<ChildPosition?> ChildPositions)
{
    /// <summary>
    /// Resolves ancestors and affected siblings from one consistent workspace and domain view.
    /// The step lookup spans the workspace because a step identity cannot move between domains.
    /// </summary>
    public FlowRevision Apply(Func<Guid, ProcessFlow?> findFlow, Func<Guid, bool> usedAsRoot,
        Func<Guid, FlowContents> contents, Func<Guid, ProcessStep?> findStep)
    {
        ArgumentNullException.ThrowIfNull(findFlow);
        ArgumentNullException.ThrowIfNull(usedAsRoot);
        ArgumentNullException.ThrowIfNull(contents);
        ArgumentNullException.ThrowIfNull(findStep);
        ProcessFlow? previous = findFlow(Id);
        RequireVersion(ExpectedVersion, previous?.StructureVersion);
        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new DefinitionRuleException("Flow name is required.");
        }

        var candidate = new ProcessFlow(WorkspaceId, DomainId, Id, Name.Trim(), ParentId, Position,
            previous is null ? 0 : checked(previous.StructureVersion + 1));
        ProcessFlow? parent = ProcessFlowRules.ResolveParent(candidate, findFlow);
        ProcessFlowRules.ValidatePlacement(candidate, parent is not null && usedAsRoot(Id));

        var related = new List<ProcessFlow>();
        bool moved = previous?.ParentFlowId != ParentId;
        if (moved && previous?.ParentFlowId is { } before)
        {
            ProcessFlow old = findFlow(before) ?? throw new FlowConflictException("The previous parent is unavailable.");
            RequireVersion(ExpectedPreviousParentVersion, old.StructureVersion);
            related.Add(old.Advance());
        }

        bool changedPosition = moved || previous?.Position != Position;
        if (parent is not null && changedPosition)
        {
            RequireVersion(ExpectedParentVersion, parent.StructureVersion);
            related.Add(parent.Advance());
        }

        FlowContents retained = contents(Id);
        var steps = retained.Steps.ToDictionary(step => step.Id);
        var children = retained.Children.ToDictionary(child => child.Id);
        var edits = new List<ProcessStep>();
        var seen = new HashSet<Guid>();
        foreach (StepEdit? input in Steps)
        {
            if (input is null || input.Id == Guid.Empty)
            {
                throw new DefinitionRuleException(input is null ? "A step entry is required." : "Step ID is required.");
            }

            if (!seen.Add(input.Id))
            {
                throw new DefinitionRuleException("A step can be edited once per request.");
            }

            ProcessStep? stored = steps.GetValueOrDefault(input.Id) ?? findStep(input.Id);
            var updated = ProcessStep.Change(candidate, stored, input.Id, input.Label, input.Description, input.Position, input.RetireAt);
            steps[updated.Id] = updated;
            edits.Add(updated);
        }

        seen.Clear();
        foreach (ChildPosition? input in ChildPositions)
        {
            if (input is null)
            {
                throw new DefinitionRuleException("A child position entry is required.");
            }

            if (!seen.Add(input.Id))
            {
                throw new DefinitionRuleException("A child flow can be reordered once per request.");
            }

            if (!children.TryGetValue(input.Id, out ProcessFlow? child))
            {
                throw new DefinitionRuleException("Only a direct child of the flow can be reordered.");
            }

            RequireVersion(input.ExpectedVersion, child.StructureVersion);
            if (input.Position != child.Position)
            {
                ProcessFlow updated = child.Advance() with { Position = input.Position };
                children[updated.Id] = updated;
                related.Add(updated);
            }
        }

        ProcessFlowRules.ValidateOrder(children.Values, steps.Values);
        if (parent is not null && changedPosition)
        {
            FlowContents siblings = contents(parent.Id);
            ProcessFlowRules.ValidateOrder(siblings.Children.Where(sibling => sibling.Id != Id).Append(candidate), siblings.Steps);
        }

        return new(candidate, new([.. steps.Values], [.. children.Values]), edits, related);
    }

    private static void RequireVersion(long? expected, long? actual)
    {
        if (expected != actual)
        {
            throw new FlowConflictException("The model changed. Reload it before editing.");
        }
    }
}
