using System.Text;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;

namespace Epic.Reviews;

/// <summary>
/// Names immutable replacement evidence without changing the Flag's raising provenance.
/// </summary>
/// <param name="FlagId">The retained Flag identity.</param>
/// <param name="WorkspaceId">The workspace whose repository membership admits the edit.</param>
/// <param name="RevisionId">A new revision identity, or the current identity for an identical retry.</param>
/// <param name="Title">The nonblank concern title.</param>
/// <param name="ShortDescription">The nonblank concern and consequence.</param>
/// <param name="Evidence">Supplied evidence; absent inventories remain unknown.</param>
/// <param name="Severity">The selected review severity.</param>
/// <param name="ReportMarkdown">An optional report, normalized to CRLF before admission.</param>
internal sealed record ReviseFlag(string FlagId, Guid WorkspaceId, string RevisionId, string Title,
    string ShortDescription, EvidencePayload Evidence, SeverityLevel Severity = SeverityLevel.Medium, string? ReportMarkdown = null)
{
    /// <summary>
    /// Retains the repository scope while validating the complete replacement before storage changes.
    /// </summary>
    /// <param name="repositoryKey">The repository key retained by the Flag.</param>
    /// <returns>Immutable evidence with caller-assigned revision identity.</returns>
    /// <exception cref="ArgumentException">Evidence is incoherent or required text is blank.</exception>
    internal ConcernContentRevision ToRevision(string repositoryKey)
    {
        ArgumentNullException.ThrowIfNull(Evidence);
        var reference = new RevisionReference(new(new(repositoryKey)), new(RevisionId));
        byte[] report = Encoding.UTF8.GetBytes((ReportMarkdown ?? "").ReplaceLineEndings("\r\n"));
        return new(reference, 1, Evidence.ToContent(Title, ShortDescription, Severity.ToString()), report);
    }
}
