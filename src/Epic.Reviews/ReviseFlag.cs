using Epic.Primitives;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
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
public sealed record ReviseFlag(string FlagId, Guid WorkspaceId, string RevisionId, string Title,
    string ShortDescription, EvidencePayload Evidence, SeverityLevel Severity = SeverityLevel.Medium, string? ReportMarkdown = null)
{
    /// <summary>
    /// Retains the repository scope while validating the complete replacement before storage changes.
    /// </summary>
    /// <param name="repositoryKey">The repository key retained by the Flag.</param>
    /// <returns>Immutable evidence with caller-assigned revision identity.</returns>
    /// <exception cref="ReviewValidationException">Evidence is incoherent or required text is blank.</exception>
    public ConcernContentRevision ToRevision(string repositoryKey) => ReviewAdmission.Admit(() =>
    {
        InputRuleException.RequireValue(Evidence);
        RevisionReference reference = RevisionReferences.For(repositoryKey, RevisionId);
        ConcernContent content = EvidencePayloadMapper.ToContent(Evidence, Title, ShortDescription, Severity.ToString());
        return new ConcernContentRevision(reference, FlagReport.SchemaVersion, content, FlagReport.ToBytes(ReportMarkdown));
    });
}
