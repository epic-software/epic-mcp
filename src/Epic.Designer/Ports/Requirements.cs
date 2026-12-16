using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Reads the catalog and the step applying a requirement.
/// </summary>
public interface IDesignerRequirementReader : IDesignerStepLookup, IDesignerRequirementLinkLookup
{
    /// <summary>
    /// Lists requirements available for reuse. Null for <paramref name="ids"/> lists them all.
    /// </summary>
    Task<Requirement[]> RequirementsAsync(Guid workspaceId, string[]? ids, CancellationToken cancellationToken);
}

/// <summary>
/// Changes requirement wording or applicability.
/// </summary>
public interface IDesignerRequirementWriter : IDesignerRequirementReader
{
    /// <summary>
    /// Persists the shared wording.
    /// </summary>
    Task SaveAsync(Guid workspaceId, Requirement value, CancellationToken cancellationToken);

    /// <summary>
    /// Persists the link and its active state.
    /// </summary>
    Task SaveAsync(StepRequirement value, CancellationToken cancellationToken);
}
