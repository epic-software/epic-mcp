namespace Epic.Designer.Contracts;

/// <summary>
/// Defines the Designer operations for evidence.
/// </summary>
public interface IDesignerEvidence
{
    /// <summary>
    /// Reads the selected code ranges and file history before an assessment is recorded.
    /// </summary>
    Task<GitInspectionEvidence> InspectCodeAsync(InspectGitCode request, CancellationToken cancellationToken);
}
