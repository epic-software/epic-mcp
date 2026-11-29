namespace Epic.Designer.Domain;

/// <summary>
/// Identifies an ordered, recursively nestable flow within one workspace and domain.
/// </summary>
public sealed record ProcessFlow(Guid WorkspaceId, string DomainId, Guid Id, string Name, Guid? ParentFlowId, int? Position,
    long StructureVersion)
{
    /// <summary>
    /// Advances the guard for a parent's shared child-flow and step ordering.
    /// </summary>
    public ProcessFlow Advance() => this with { StructureVersion = checked(StructureVersion + 1) };
}

/// <summary>
/// Gives one directly owned step a durable identity, including after retirement.
/// </summary>
public sealed record ProcessStep(Guid WorkspaceId, string DomainId, Guid Id, Guid ProcessFlowId, string Label,
    string Description, int Position, DateTimeOffset? RetiredAtUtc = null)
{
    /// <summary>
    /// Edits a step in its original flow or retains its wording and position at retirement.
    /// </summary>
    public static ProcessStep Change(ProcessFlow owner, ProcessStep? previous, Guid id, string? label, string? description,
        int position, DateTimeOffset? retirement)
    {
        if (previous is not null && (previous.ProcessFlowId != owner.Id || previous.DomainId != owner.DomainId
            || previous.WorkspaceId != owner.WorkspaceId || previous.Id != id))
        {
            throw new FlowConflictException("A step cannot change its owning flow.");
        }

        if (previous?.RetiredAtUtc is not null || retirement.HasValue && previous is null)
        {
            throw new FlowConflictException("Only an active step can be edited or retired.");
        }

        return retirement.HasValue
            ? previous! with { RetiredAtUtc = retirement }
            : new(owner.WorkspaceId, owner.DomainId, id, owner.Id, DefinitionRules.Text(label, "Step label", required: true),
                DefinitionRules.Text(description, "Step description", required: true), position);
    }
}

/// <summary>
/// Signals an edit that conflicts with a retained workflow identity or lifecycle.
/// </summary>
public sealed class FlowConflictException(string message) : Exception(message);
