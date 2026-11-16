using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.Projections;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain.Flag;

namespace Epic.Reviews.Data.Sql.RowMappers;

/// <summary>
/// Maps the rows of an inventory page to the published summaries.
/// </summary>
/// <remarks>
/// A row whose stored values cannot be read is reported as <see cref="InvalidDataException"/>. The functions are
/// pure and safe from any thread.
/// </remarks>
internal static class ReviewSummaryMapper
{
    /// <summary>
    /// Maps one Finding of an inventory page.
    /// </summary>
    /// <param name="row">The queried row.</param>
    /// <param name="labels">The display label of each repository of the workspace, by stored repository identity.</param>
    /// <returns>The published summary. Whether a comment was posted is filled in by the caller.</returns>
    /// <exception cref="InvalidDataException">The row names an invalid repository.</exception>
    internal static FindingSummary ToFindingSummary(FindingSummaryRow row, IReadOnlyDictionary<string, string> labels)
    {
        FlagAttribution? raisedBy = row is
        {
            RaiserName: { } raiser,
            RaisedTicks: { } raisedTicks,
            RaisedOffset: { } raisedOffset,
            FlagNumber: { } flagNumber
        }
            ? new FlagAttribution(raiser, StoredInstant.Read(raisedTicks, raisedOffset), ReviewDisplayIds.Flag(flagNumber))
            : null;
        return new FindingSummary(
            Id: row.Id,
            DisplayId: ReviewDisplayIds.Finding(row.Number),
            Scope: Scope(row, labels),
            Revision: Revision(row),
            InitialRevisionId: row.InitialRevisionId,
            SourceFlagId: row.SourceFlagId,
            RaisedBy: raisedBy,
            CreatedAt: StoredInstant.Read(row.CreatedTicks, row.CreatedOffset),
            UpdatedAt: StoredInstant.Read(row.UpdatedTicks, row.UpdatedOffset));
    }

    /// <summary>
    /// Maps one Flag of an inventory page.
    /// </summary>
    /// <param name="row">The queried row.</param>
    /// <param name="labels">The display label of each repository of the workspace, by stored repository identity.</param>
    /// <returns>The published summary with the verdict, when the Flag has one.</returns>
    /// <exception cref="InvalidDataException">The row names an invalid repository or holds an invalid state.</exception>
    internal static FlagSummary ToFlagSummary(FlagSummaryRow row, IReadOnlyDictionary<string, string> labels)
    {
        FlagStatus status = StoredFlagState.Read(row.State) switch
        {
            FlagState.Raised => FlagStatus.Raised,
            FlagState.Accepted => FlagStatus.Accepted,
            FlagState.Dismissed => FlagStatus.Dismissed,
            // Reading the stored text already rejected an invalid state, so this arm means a state without a status.
            _ => throw new InvalidOperationException("The Flag state has no review status.")
        };
        FlagDecisionReceipt? decision = row is { DecidedBy: { } decidedBy, DecidedTicks: { } decidedTicks, DecidedOffset: { } decidedOffset }
            ? new FlagDecisionReceipt(
                row.Id,
                row.FindingId is null ? FlagVerdict.Dismissed : FlagVerdict.Accepted,
                row.FindingId,
                decidedBy,
                StoredInstant.Read(decidedTicks, decidedOffset))
            : null;
        string displayId = ReviewDisplayIds.Flag(row.Number);
        return new FlagSummary(
            Id: row.Id,
            DisplayId: displayId,
            Scope: Scope(row, labels),
            Revision: Revision(row),
            Status: status,
            RaisedBy: new FlagAttribution(row.RaiserName, StoredInstant.Read(row.RaisedTicks, row.RaisedOffset), displayId),
            Decision: decision);
    }

    private static ReviewScope Scope(SummaryRow row, IReadOnlyDictionary<string, string> labels) => new(
        StoredRepositoryId.Read(row.RepositoryId),
        labels.GetValueOrDefault(row.RepositoryId),
        row.PullRequestId is null ? null : new PullRequestScope(row.PullNumber, row.PullUrl, row.Branch));

    private static RevisionSummary Revision(SummaryRow row) => new(
        row.Revision.RevisionId,
        row.Revision.RepositoryKey,
        row.Revision.Title,
        row.Revision.Description,
        EvidenceRevisionMapper.Severity(row.Revision.Severity),
        row.Revision.ReporterName is null
            ? null
            : new Reporter(row.Revision.ReporterName, row.Revision.ReporterInitials, row.Revision.ReporterSubject));
}
