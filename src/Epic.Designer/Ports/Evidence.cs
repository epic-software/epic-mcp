using Epic.Designer.Domain;

namespace Epic.Designer;

/// <summary>
/// Admits and reads evidence in its current workspace scope.
/// </summary>
public interface IDesignerEvidenceReader : IDesignerSourceLookup, IDesignerRequirementLinkLookup, IDesignerStepLookup
{
    /// <summary>
    /// Reads one retained update and its code locations.
    /// </summary>
    ImplementationUpdate? Update(Guid workspaceId, Guid id);

    /// <summary>
    /// Detects an operation ID already reserved in any workspace without leaking its data.
    /// </summary>
    bool HasUpdate(Guid id);

    /// <summary>
    /// Reads a bounded page from one assessment sequence without loading its excerpts.
    /// </summary>
    AssessmentRecord[] History(Guid workspaceId, Guid stepId, string requirementId, Guid sourceId, string refName,
        int? beforeSequence, int count);
}

/// <summary>
/// Appends the assessment and its complete evidence together.
/// </summary>
public interface IDesignerEvidenceWriter : IDesignerEvidenceReader
{
    /// <summary>
    /// Appends an assessment, its baseline, and its locations.
    /// </summary>
    void Append(ImplementationUpdate value);
}
