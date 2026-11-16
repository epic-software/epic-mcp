using Epic.Reviews.Contracts.Findings;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Base;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Findings;

/// <summary>
/// Projects retained Findings onto the records the Finding tools answer with.
/// </summary>
internal static class FindingResponseMapper
{
    private const string DirectOrigin = "direct";
    private const string AcceptedFlagOrigin = "accepted_flag";

    /// <summary>
    /// Builds the short answer of a registration or a list entry from one revision of a Finding.
    /// </summary>
    /// <param name="finding">The retained Finding.</param>
    /// <param name="operationKey">The registration key, or null.</param>
    /// <param name="revision">The revision whose title and description are shown.</param>
    /// <returns>A summary without evidence detail.</returns>
    internal static FindingResponse Summary(DomainFinding finding, string? operationKey, ConcernContentRevision revision) =>
        new(finding.Id.Value, operationKey, revision.Content.Title, revision.Content.ShortDescription, finding.CreatedAt);

    /// <summary>
    /// Builds a list entry.
    /// </summary>
    /// <param name="listing">The stored listing.</param>
    /// <returns>A summary without evidence detail.</returns>
    internal static FindingResponse Summary(FindingListing listing) =>
        new(listing.Id.Value, listing.OperationKey, listing.Title, listing.Description, listing.RegisteredAt);

    /// <summary>
    /// Builds the full answer of a detail read: both revisions, the notes and the retained pull request.
    /// </summary>
    /// <param name="retained">The validated Finding with its stored facts.</param>
    /// <returns>The summary of the current revision with evidence detail.</returns>
    internal static FindingResponse Detail(RetainedFinding retained)
    {
        DomainFinding finding = retained.Finding;
        string? sourceFlagId = finding.Origin.FlagId?.Value;
        FindingNoteResponse[] notes = finding.Notes.Select(Note).ToArray();
        var detail = new FindingDetailResponse(
            OwnerReference: finding.Owner.Value,
            Origin: sourceFlagId is null ? DirectOrigin : AcceptedFlagOrigin,
            SourceFlagId: sourceFlagId,
            UpdatedAt: finding.UpdatedAt,
            InitialRevision: Revision(finding.InitialContentRevision),
            CurrentRevision: Revision(finding.CurrentContentRevision),
            Notes: notes,
            PullRequest: retained.PullRequest is { } pullRequest ? PullRequestPayloadMapper.FromDomain(pullRequest) : null);
        return Summary(finding, retained.OperationKey, finding.CurrentContentRevision) with { Detail = detail };
    }

    private static FindingNoteResponse Note(Note note) => new(
        note.Id.Value,
        note.Body,
        note.CreatedAt,
        note.UpdatedAt,
        note.Placement is { } placement ? EvidencePayloadMapper.FromDomain(placement) : null);

    private static FindingRevisionResponse Revision(ConcernContentRevision revision) => new(
        RepositoryKey: revision.Reference.Scope.RepositoryKey.Value,
        RevisionId: revision.Reference.RevisionId.Value,
        EvidenceSchemaVersion: revision.SchemaVersion,
        Digest: revision.Digest,
        Title: revision.Content.Title,
        ShortDescription: revision.Content.ShortDescription,
        Severity: revision.Content.Severity.DisplayValue,
        OptionalEvidence: EvidencePayloadMapper.FromContent(revision.Content),
        ReportBytes: revision.GetReportBytes(),
        BlockMetadata: revision.BlockMetadata);
}
