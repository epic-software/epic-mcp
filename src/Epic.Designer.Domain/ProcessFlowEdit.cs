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
    /// <remarks>
    /// The lookups are awaited one at a time, in the order the rules need them, and each flow is asked for once.
    /// </remarks>
    /// <param name="findFlow">Finds a retained flow of the domain, or null.</param>
    /// <param name="usedAsRoot">Tells whether a scenario uses a flow as its root.</param>
    /// <param name="contents">Gives the direct steps and child flows of a flow.</param>
    /// <param name="findStep">Finds a retained step of the workspace, or null.</param>
    /// <param name="cancellationToken">Ends the lookups.</param>
    /// <returns>The revision the rules admit.</returns>
    /// <exception cref="FlowConflictException">The retained structure differs from the one the author saw.</exception>
    /// <exception cref="DefinitionRuleException">The edit breaks a rule of the flow structure.</exception>
    public async Task<FlowRevision> ApplyAsync(Func<Guid, CancellationToken, Task<ProcessFlow?>> findFlow,
        Func<Guid, CancellationToken, Task<bool>> usedAsRoot, Func<Guid, CancellationToken, Task<FlowContents>> contents,
        Func<Guid, CancellationToken, Task<ProcessStep?>> findStep, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(findFlow);
        ArgumentNullException.ThrowIfNull(usedAsRoot);
        ArgumentNullException.ThrowIfNull(contents);
        ArgumentNullException.ThrowIfNull(findStep);
        var found = new Dictionary<Guid, ProcessFlow?>();
        async Task<ProcessFlow?> FindFlowOnceAsync(Guid id, CancellationToken token)
        {
            if (!found.TryGetValue(id, out ProcessFlow? flow))
            {
                flow = await findFlow(id, token).ConfigureAwait(false);
                found[id] = flow;
            }

            return flow;
        }

        ProcessFlow? previous = await FindFlowOnceAsync(Id, cancellationToken).ConfigureAwait(false);
        RequireVersion(ExpectedVersion, previous?.StructureVersion);
        if (string.IsNullOrWhiteSpace(Name))
        {
            throw new DefinitionRuleException("Flow name is required.");
        }

        var candidate = new ProcessFlow(WorkspaceId, DomainId, Id, Name.Trim(), ParentId, Position,
            previous is null ? 0 : checked(previous.StructureVersion + 1));
        ProcessFlow? parent = await ProcessFlowRules.ResolveParentAsync(candidate, FindFlowOnceAsync, cancellationToken).ConfigureAwait(false);
        ProcessFlowRules.ValidatePlacement(candidate,
            parent is not null && await usedAsRoot(Id, cancellationToken).ConfigureAwait(false));

        var related = new List<ProcessFlow>();
        bool moved = previous?.ParentFlowId != ParentId;
        if (moved && previous?.ParentFlowId is { } before)
        {
            ProcessFlow old = await FindFlowOnceAsync(before, cancellationToken).ConfigureAwait(false)
                ?? throw new FlowConflictException("The previous parent is unavailable.");
            RequireVersion(ExpectedPreviousParentVersion, old.StructureVersion);
            related.Add(old.Advance());
        }

        bool changedPosition = moved || previous?.Position != Position;
        if (parent is not null && changedPosition)
        {
            RequireVersion(ExpectedParentVersion, parent.StructureVersion);
            related.Add(parent.Advance());
        }

        FlowContents retained = await contents(Id, cancellationToken).ConfigureAwait(false);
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

            ProcessStep? stored = steps.GetValueOrDefault(input.Id) ?? await findStep(input.Id, cancellationToken).ConfigureAwait(false);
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
            FlowContents siblings = await contents(parent.Id, cancellationToken).ConfigureAwait(false);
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
