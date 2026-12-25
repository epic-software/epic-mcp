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

    /// <summary>
    /// Leaves out the excerpt of one code location of a retained update, or of all of them, and keeps the rest.
    /// </summary>
    /// <param name="workspaceId">The workspace of the update.</param>
    /// <param name="id">ID of the update, as <see cref="IDesignerEvidenceReader.UpdateAsync"/> takes it.</param>
    /// <param name="position">The place of the location in the retained order, from 0, or null for every location.</param>
    /// <param name="cancellationToken">Ends the read of the locations.</param>
    /// <returns>How many locations had an excerpt.</returns>
    Task<int> LeaveOutExcerptsAsync(Guid workspaceId, Guid id, int? position, CancellationToken cancellationToken);
}
