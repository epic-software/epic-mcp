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
    Task<ImplementationUpdate?> UpdateAsync(Guid workspaceId, Guid id, CancellationToken cancellationToken);

    /// <summary>
    /// Reads a bounded page from one assessment sequence without loading its excerpts.
    /// </summary>
    Task<AssessmentRecord[]> HistoryAsync(Guid workspaceId, Guid stepId, string requirementId, Guid sourceId, string refName,
        int? beforeSequence, int count, CancellationToken cancellationToken);
}

/// <summary>
/// Appends the assessment and its complete evidence together.
/// </summary>
public interface IDesignerEvidenceWriter : IDesignerEvidenceReader
{
    /// <summary>
    /// Appends an assessment, its baseline, and its locations. It stages new records only and reads nothing.
    /// </summary>
    void Append(ImplementationUpdate value);
}
