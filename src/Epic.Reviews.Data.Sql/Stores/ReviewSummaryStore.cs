using Epic.Reviews.Data.Sql.Projections;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;

namespace Epic.Reviews.Data.Sql.Stores;

/// <summary>
/// Defines the inventory queries: one row per Finding or Flag with everything a summary shows.
/// </summary>
/// <remarks>
/// The queries read metadata and authorship only. They never load a content document or report bytes. Bound to
/// the context of one operation. Not safe for concurrent use.
/// </remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class ReviewSummaryStore(ReviewsDbContext db)
{
    /// <summary>
    /// Queries Findings with their display number, current revision, pull request and, when they came from a
    /// Flag, who raised that Flag.
    /// </summary>
    /// <param name="repositories">The stored identities of the repositories in scope.</param>
    /// <returns>A composable query; callers add the page filter and the order.</returns>
    internal IQueryable<FindingSummaryRow> Findings(string[] repositories) =>
        from finding in db.Findings
        join number in db.FindingDisplayNumbers on finding.FindingId equals number.FindingId
        join revision in Revisions()
            on new { finding.RepositoryId, RevisionId = finding.CurrentRevisionId }
            equals new { revision.RepositoryId, revision.RevisionId }
        join pullRequest in db.PullRequests
            on new { finding.RepositoryId, finding.PullRequestId }
            equals new { pullRequest.RepositoryId, PullRequestId = (string?)pullRequest.PullRequestId } into pullRequests
        from pullRequest in pullRequests.DefaultIfEmpty()
        join source in db.Flags
            on new { finding.RepositoryId, FlagId = finding.SourceFlagId }
            equals new { source.RepositoryId, source.FlagId } into sources
        from source in sources.DefaultIfEmpty()
        join sourceNumber in db.FlagDisplayNumbers on source!.FlagId equals sourceNumber.FlagId into sourceNumbers
        from sourceNumber in sourceNumbers.DefaultIfEmpty()
        where repositories.Contains(finding.RepositoryId)
        select new FindingSummaryRow
        {
            Id = finding.FindingId,
            Number = number.Number,
            RepositoryId = finding.RepositoryId,
            PullRequestId = finding.PullRequestId,
            Revision = revision,
            PullNumber = pullRequest!.Number,
            PullUrl = pullRequest!.WebUrl,
            Branch = pullRequest!.SourceRefName,
            SourceFlagId = finding.SourceFlagId == FindingRow.NoSourceFlag ? null : finding.SourceFlagId,
            InitialRevisionId = finding.InitialRevisionId,
            CreatedTicks = finding.CreatedUtcTicks,
            CreatedOffset = finding.CreatedOffsetMinutes,
            UpdatedTicks = finding.UpdatedUtcTicks,
            UpdatedOffset = finding.UpdatedOffsetMinutes,
            RaiserName = source!.RaisedBy,
            RaisedTicks = (long?)source!.RaisedUtcTicks,
            RaisedOffset = (short?)source!.RaisedOffsetMinutes,
            FlagNumber = (long?)sourceNumber!.Number
        };

    /// <summary>
    /// Queries Flags with their display number, evidence revision, pull request and, when they have one, their verdict.
    /// </summary>
    /// <param name="repositories">The stored identities of the repositories in scope.</param>
    /// <returns>A composable query; callers add the page filter and the order.</returns>
    internal IQueryable<FlagSummaryRow> Flags(string[] repositories) =>
        from flag in db.Flags
        join number in db.FlagDisplayNumbers on flag.FlagId equals number.FlagId
        join revision in Revisions()
            on new { flag.RepositoryId, flag.RevisionId }
            equals new { revision.RepositoryId, revision.RevisionId }
        join pullRequest in db.PullRequests
            on new { flag.RepositoryId, flag.PullRequestId }
            equals new { pullRequest.RepositoryId, PullRequestId = (string?)pullRequest.PullRequestId } into pullRequests
        from pullRequest in pullRequests.DefaultIfEmpty()
        join decision in db.FlagDecisions on flag.FlagId equals decision.FlagId into decisions
        from decision in decisions.DefaultIfEmpty()
        where repositories.Contains(flag.RepositoryId)
        select new FlagSummaryRow
        {
            Id = flag.FlagId,
            Number = number.Number,
            RepositoryId = flag.RepositoryId,
            PullRequestId = flag.PullRequestId,
            Revision = revision,
            PullNumber = pullRequest!.Number,
            PullUrl = pullRequest!.WebUrl,
            Branch = pullRequest!.SourceRefName,
            RaiserName = flag.RaisedBy,
            RaisedTicks = flag.RaisedUtcTicks,
            RaisedOffset = flag.RaisedOffsetMinutes,
            State = flag.State,
            FindingId = decision!.FindingId,
            DecidedBy = decision!.DecidedBy,
            DecidedTicks = (long?)decision!.DecidedUtcTicks,
            DecidedOffset = (short?)decision!.DecidedOffsetMinutes
        };

    // The summary columns of every evidence revision. The reporter is read inside the stored document,
    // so a summary never loads the document or the report bytes.
    private IQueryable<RevisionColumns> Revisions() => db.ContentRevisions.Select(revision => new RevisionColumns
    {
        RepositoryId = revision.RepositoryId,
        RevisionId = revision.RevisionId,
        RepositoryKey = revision.RepositoryKey,
        Title = revision.Title,
        Description = revision.ShortDescription,
        Severity = revision.Severity,
        ReporterName = StoredJson.Text(revision.ContentJson, StoredDocuments.ReporterDisplayNamePath),
        ReporterInitials = StoredJson.Text(revision.ContentJson, StoredDocuments.ReporterInitialsPath),
        ReporterSubject = StoredJson.Text(revision.ContentJson, StoredDocuments.ReporterSubjectPath)
    });
}
