namespace Epic.Designer.Contracts;

/// <summary>
/// Defines the Designer operations for evidence.
/// </summary>
public interface IDesignerEvidence
{
    /// <summary>
    /// Captures code evidence at the reviewed commit and commits the complete assessment together.
    /// </summary>
    Task<ImplementationUpdateDetail> RecordUpdateAsync(RecordImplementationUpdate request, string actor,
        CancellationToken cancellationToken);

    /// <summary>
    /// Reads the recorded scope and exact source snippets of one authorized update.
    /// </summary>
    Task<ImplementationUpdateDetail> ReadUpdateAsync(Guid workspaceId, Guid updateId, CancellationToken cancellationToken);

    /// <summary>
    /// Reads assessments newest first for a single step requirement, Git source and ref.
    /// </summary>
    Task<ImplementationHistory> ReadHistoryAsync(Guid workspaceId, Guid stepId, string requirementId, Guid sourceId, string refName,
        int? beforeSequence, CancellationToken cancellationToken);

    /// <summary>
    /// Reads the selected code ranges and file history before an assessment is recorded.
    /// </summary>
    Task<GitInspectionEvidence> InspectCodeAsync(InspectGitCode request, CancellationToken cancellationToken);
}
