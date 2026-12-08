using System.Text;
using Epic.Primitives;
using Epic.Reviews.Contracts;
using Epic.Reviews.Contracts.Evidence;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using Epic.Reviews.Domain.Flag;

namespace Epic.Reviews;

/// <summary>
/// Keeps the source and available evidence together for Flag admission.
/// </summary>
/// <param name="FlagId">Stable caller-generated Flag ID. The initial evidence revision ID is flag- followed by this ID.</param>
/// <param name="WorkspaceId">ID of the workspace the repository is registered in.</param>
/// <param name="RepositoryId">ID of the registered repository you reviewed.</param>
/// <param name="Title">Short title of the concern.</param>
/// <param name="ShortDescription">State the concern and its concrete consequence.</param>
/// <param name="RaisedBy">Identify who raised the Flag.</param>
/// <param name="Commit">Full Git commit SHA where the concern was found.</param>
/// <param name="Evidence">Supply all available fields. Include the chain of events and reproduction plan whenever the evidence supports them.</param>
/// <param name="Severity">Choose Critical, High, Medium or Low. Use Medium when impact is uncertain.</param>
/// <param name="ReportMarkdown">Include the full review report if available.</param>
/// <param name="Branch">Git branch where the concern was found, when known. Omit or use null for a detached checkout with no known branch.</param>
public sealed record RegisterFlag(
    string FlagId,
    Guid WorkspaceId,
    Guid RepositoryId,
    string Title,
    string ShortDescription,
    string RaisedBy,
    string Commit,
    EvidencePayload Evidence,
    SeverityLevel Severity = SeverityLevel.Medium,
    string? ReportMarkdown = null,
    string? Branch = null)
{
    /// <summary>
    /// Identifies the immutable evidence of a Flag's original registration.
    /// </summary>
    public static string InitialRevisionId(FlagId id) => "flag-" + id.Value;

    /// <summary>
    /// Constructs the aggregate before its evidence can be persisted.
    /// </summary>
    /// <param name="repositoryKey">Registered repository scope for the initial immutable revision.</param>
    /// <param name="now">Raising instant supplied by the operation clock, including its UTC offset.</param>
    /// <returns>A Raised aggregate. The registration use case still owns membership checks and persistence.</returns>
    /// <exception cref="ReviewValidationException">An identity, required text or evidence relationship is invalid.</exception>
    public Flag Raise(string repositoryKey, DateTimeOffset now) => Admit(repositoryKey, now).Flag;

    /// <summary>
    /// Admits a new Flag and gives registration its required local source without relying on historical nullability.
    /// </summary>
    internal (Flag Flag, FlagSource Source) Admit(string repositoryKey, DateTimeOffset now) => ReviewAdmission.Admit(() =>
    {
        InputRuleException.RequireValue(Evidence);
        var id = new FlagId(FlagId);
        RevisionReference reference = RevisionReferences.For(repositoryKey, InitialRevisionId(id));
        ConcernContent content = EvidencePayloadMapper.ToContent(Evidence, Title, ShortDescription, Severity.ToString());
        var revision = new ConcernContentRevision(reference, FlagReport.SchemaVersion, content, FlagReport.ToBytes(ReportMarkdown));
        var source = new FlagSource(Branch, Commit);
        return (Flag.Raise(id, new OwnerReference(WorkspaceId.ToString("D")), revision, now, RaisedBy, source), source);
    });
}

/// <summary>
/// Confirms which raised observation was retained.
/// </summary>
/// <param name="Id">Retained ID of the Flag; the flagId that was sent.</param>
/// <param name="DisplayId">Display ID people use, such as FLG-0001.</param>
/// <param name="Status">State of the Flag: Raised until a person decides it.</param>
/// <param name="Title">Short title of the concern.</param>
/// <param name="Severity">Critical, High, Medium or Low.</param>
/// <param name="RevisionId">ID of the evidence revision the Flag was raised with.</param>
public sealed record RegisteredFlag(
    string Id,
    string DisplayId,
    string Status,
    string Title,
    string Severity,
    string RevisionId);

/// <summary>
/// Turns the report text of a Flag command into the exact bytes a revision retains.
/// </summary>
internal static class FlagReport
{
    /// <summary>
    /// The evidence schema version of every revision a Flag command creates.
    /// </summary>
    internal const int SchemaVersion = 1;

    /// <summary>
    /// Encodes the report as UTF-8 with CRLF line endings.
    /// </summary>
    /// <param name="markdown">The report text with any line endings, or null for an empty report.</param>
    /// <returns>The bytes a revision accepts.</returns>
    internal static byte[] ToBytes(string? markdown) => Encoding.UTF8.GetBytes((markdown ?? "").ReplaceLineEndings("\r\n"));
}
