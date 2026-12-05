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
    /// Captures code evidence at the reviewed commit, commits the complete assessment together and reports each
    /// provider read as it starts.
    /// </summary>
    /// <param name="request">The assessment and the code that supports it.</param>
    /// <param name="actor">The account recorded as the author of the assessment.</param>
    /// <param name="progress">Receives the stages of the capture; null reports nothing.</param>
    /// <param name="cancellationToken">Stops the provider reads before the assessment commits.</param>
    /// <returns>The recorded assessment with its excerpts, or the retained one when the request is a retry.</returns>
    Task<ImplementationUpdateDetail> RecordUpdateAsync(RecordImplementationUpdate request, string actor, IProgress<DesignerProgress>? progress,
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

    /// <summary>
    /// Reads the selected code ranges and file history before an assessment is recorded, and reports each provider
    /// read as it starts.
    /// </summary>
    /// <param name="request">The source, the expected head and the ranges to read.</param>
    /// <param name="progress">Receives the stages of the inspection; null reports nothing.</param>
    /// <param name="cancellationToken">Stops the provider reads.</param>
    /// <returns>The verified excerpts with the baseline they were read at and a preview ID.</returns>
    Task<GitInspectionEvidence> InspectCodeAsync(InspectGitCode request, IProgress<DesignerProgress>? progress, CancellationToken cancellationToken);
}
