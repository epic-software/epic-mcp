using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Reads the catalog and the step applying a requirement.
/// </summary>
public interface IDesignerRequirementReader : IDesignerStepLookup, IDesignerRequirementLinkLookup
{
    /// <summary>
    /// Lists requirements available for reuse.
    /// </summary>
    Requirement[] Requirements(Guid workspaceId, string[]? ids = null);
}

/// <summary>
/// Changes requirement wording or applicability.
/// </summary>
public interface IDesignerRequirementWriter : IDesignerRequirementReader
{
    /// <summary>
    /// Persists the shared wording.
    /// </summary>
    void Save(Guid workspaceId, Requirement value);

    /// <summary>
    /// Persists the link and its active state.
    /// </summary>
    void Save(StepRequirement value);
}
