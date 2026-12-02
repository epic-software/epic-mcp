namespace Epic.Designer.Domain;

/// <summary>
/// Enforces the shared reading order and prevents invalid reparenting.
/// </summary>
public static class ProcessFlowRules
{
    /// <summary>
    /// Protects the distinction between roots and children after resolving the requested parent.
    /// </summary>
    public static void ValidatePlacement(ProcessFlow candidate, bool usedAsRoot)
    {
        if (candidate.Id == Guid.Empty || candidate.WorkspaceId == Guid.Empty || string.IsNullOrWhiteSpace(candidate.Name)
            || candidate.ParentFlowId.HasValue != candidate.Position.HasValue || candidate.Position is < 0)
        {
            throw new DefinitionRuleException("A root has no position. A child flow needs a parent and a nonnegative position.");
        }

        if (candidate.ParentFlowId is not null && usedAsRoot)
        {
            throw new DefinitionRuleException("A scenario still uses this flow as its root.");
        }
    }

    /// <summary>
    /// Resolves the immediate parent and rejects a missing, foreign or cyclic ancestor before moving the flow.
    /// </summary>
    public static ProcessFlow? ResolveParent(ProcessFlow candidate, Func<Guid, ProcessFlow?> findFlow)
    {
        ProcessFlow? directParent = null;
        var visited = new HashSet<Guid> { candidate.Id };
        Guid? next = candidate.ParentFlowId;
        while (next is { } id)
        {
            if (!visited.Add(id))
            {
                throw new DefinitionRuleException("A process flow cannot be its own ancestor.");
            }

            ProcessFlow? parent = findFlow(id);
            if (parent is null || parent.Id != id || parent.WorkspaceId != candidate.WorkspaceId || parent.DomainId != candidate.DomainId)
            {
                throw new DefinitionRuleException("The parent flow must belong to the same workspace and domain.");
            }

            directParent ??= parent;
            next = parent.ParentFlowId;
        }

        return directParent;
    }

    /// <summary>
    /// Reserves a single position for each active step and child flow.
    /// </summary>
    public static void ValidateOrder(IEnumerable<ProcessFlow> children, IEnumerable<ProcessStep> steps)
    {
        var used = new HashSet<int>();
        IEnumerable<int> positions = children.Select(child => child.Position ?? -1)
            .Concat(steps.Where(step => step.RetiredAtUtc is null).Select(step => step.Position));
        foreach (int position in positions)
        {
            if (position < 0 || !used.Add(position))
            {
                throw new DefinitionRuleException("Active steps and child flows must have distinct nonnegative positions.");
            }
        }
    }
}
