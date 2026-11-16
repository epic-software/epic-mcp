using Epic.Reviews.Data.Sql.Projections;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql.Stores;

/// <summary>
/// Reads the inventory: one row per Finding or Flag with everything a summary shows.
/// </summary>
/// <remarks>
/// The store owns each statement as a whole. It cuts a page on the Finding or Flag rows and their display
/// numbers first, and joins the evidence revision, the pull request and the provenance to the rows of that page
/// only. A read therefore opens the stored documents of the rows it returns and no others, and never the report
/// bytes. A Finding or Flag takes part once the database has numbered it. Bound to the context of one
/// operation. Not safe for concurrent use.
/// </remarks>
/// <param name="db">The operation-owned context.</param>
internal sealed class ReviewSummaryStore(ReviewsDbContext db)
{
    /// <summary>
    /// Reads one page of Findings, newest display number first.
    /// </summary>
    /// <param name="repositories">The stored identities of the repositories in scope.</param>
    /// <param name="before">An exclusive upper bound on the display number, or null to start at the newest.</param>
    /// <param name="take">The largest number of rows to read; at least one.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>At most <paramref name="take"/> rows, newest first. Empty when nothing in scope is left.</returns>
    internal Task<List<FindingSummaryRow>> FindingsPageAsync(string[] repositories, long? before, int take, CancellationToken cancellationToken) =>
        Summaries(NumberedFindings(repositories)
                .Where(finding => before == null || finding.DisplayNumber!.Number < before)
                .OrderByDescending(finding => finding.DisplayNumber!.Number)
                .Take(take))
            .OrderByDescending(row => row.Number)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Finds the summary of one Finding.
    /// </summary>
    /// <param name="findingId">The Finding identity.</param>
    /// <param name="repositories">The stored identities of the repositories in scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The summary row, or null when no numbered Finding in scope has this identity.</returns>
    internal Task<FindingSummaryRow?> FindFindingAsync(string findingId, string[] repositories, CancellationToken cancellationToken) =>
        Summaries(NumberedFindings(repositories).Where(finding => finding.FindingId == findingId))
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Reads one page of Flags, newest display number first.
    /// </summary>
    /// <param name="repositories">The stored identities of the repositories in scope.</param>
    /// <param name="before">An exclusive upper bound on the display number, or null to start at the newest.</param>
    /// <param name="take">The largest number of rows to read; at least one.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>At most <paramref name="take"/> rows, newest first. Empty when nothing in scope is left.</returns>
    internal Task<List<FlagSummaryRow>> FlagsPageAsync(string[] repositories, long? before, int take, CancellationToken cancellationToken) =>
        Summaries(NumberedFlags(repositories)
                .Where(flag => before == null || flag.DisplayNumber!.Number < before)
                .OrderByDescending(flag => flag.DisplayNumber!.Number)
                .Take(take))
            .OrderByDescending(row => row.Number)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Finds the summary of one Flag.
    /// </summary>
    /// <param name="flagId">The Flag identity.</param>
    /// <param name="repositories">The stored identities of the repositories in scope.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The summary row, or null when no numbered Flag in scope has this identity.</returns>
    internal Task<FlagSummaryRow?> FindFlagAsync(string flagId, string[] repositories, CancellationToken cancellationToken) =>
        Summaries(NumberedFlags(repositories).Where(flag => flag.FlagId == flagId))
            .SingleOrDefaultAsync(cancellationToken);

    // The display number names and orders a summary, so a row without one is not part of the inventory.
    private IQueryable<FindingRow> NumberedFindings(string[] repositories) =>
        db.Findings.Where(finding => repositories.Contains(finding.RepositoryId) && finding.DisplayNumber != null);

    private IQueryable<FlagRow> NumberedFlags(string[] repositories) =>
        db.Flags.Where(flag => repositories.Contains(flag.RepositoryId) && flag.DisplayNumber != null);

    // Everything here is joined to the rows it is given, so the caller decides how many rows that is. The source
    // Flag is the one relationship the model does not have: an empty text stands for "none", so no foreign key
    // can back a navigation, and the join is written out.
    private IQueryable<FindingSummaryRow> Summaries(IQueryable<FindingRow> findings) =>
        from finding in findings
        join source in db.Flags
            on new { finding.RepositoryId, FlagId = finding.SourceFlagId }
            equals new { source.RepositoryId, source.FlagId } into sources
        from source in sources.DefaultIfEmpty()
        select new FindingSummaryRow
        {
            Id = finding.FindingId,
            Number = finding.DisplayNumber!.Number,
            RepositoryId = finding.RepositoryId,
            PullRequestId = finding.PullRequestId,
            Revision = new RevisionColumns
            {
                RepositoryId = finding.CurrentRevision!.RepositoryId,
                RevisionId = finding.CurrentRevision!.RevisionId,
                RepositoryKey = finding.CurrentRevision!.RepositoryKey,
                Title = finding.CurrentRevision!.Title,
                Description = finding.CurrentRevision!.ShortDescription,
                Severity = finding.CurrentRevision!.Severity,
                ReporterName = StoredJson.Text(finding.CurrentRevision!.ContentJson, StoredDocuments.ReporterDisplayNamePath),
                ReporterInitials = StoredJson.Text(finding.CurrentRevision!.ContentJson, StoredDocuments.ReporterInitialsPath),
                ReporterSubject = StoredJson.Text(finding.CurrentRevision!.ContentJson, StoredDocuments.ReporterSubjectPath)
            },
            PullNumber = finding.PullRequest!.Number,
            PullUrl = finding.PullRequest!.WebUrl,
            Branch = finding.PullRequest!.SourceRefName,
            SourceFlagId = finding.SourceFlagId == FindingRow.NoSourceFlag ? null : finding.SourceFlagId,
            InitialRevisionId = finding.InitialRevisionId,
            CreatedTicks = finding.CreatedUtcTicks,
            CreatedOffset = finding.CreatedOffsetMinutes,
            UpdatedTicks = finding.UpdatedUtcTicks,
            UpdatedOffset = finding.UpdatedOffsetMinutes,
            RaiserName = source!.RaisedBy,
            RaisedTicks = (long?)source!.RaisedUtcTicks,
            RaisedOffset = (short?)source!.RaisedOffsetMinutes,
            FlagNumber = (long?)source!.DisplayNumber!.Number
        };

    private static IQueryable<FlagSummaryRow> Summaries(IQueryable<FlagRow> flags) => flags.Select(flag => new FlagSummaryRow
    {
        Id = flag.FlagId,
        Number = flag.DisplayNumber!.Number,
        RepositoryId = flag.RepositoryId,
        PullRequestId = flag.PullRequestId,
        Revision = new RevisionColumns
        {
            RepositoryId = flag.Revision!.RepositoryId,
            RevisionId = flag.Revision!.RevisionId,
            RepositoryKey = flag.Revision!.RepositoryKey,
            Title = flag.Revision!.Title,
            Description = flag.Revision!.ShortDescription,
            Severity = flag.Revision!.Severity,
            ReporterName = StoredJson.Text(flag.Revision!.ContentJson, StoredDocuments.ReporterDisplayNamePath),
            ReporterInitials = StoredJson.Text(flag.Revision!.ContentJson, StoredDocuments.ReporterInitialsPath),
            ReporterSubject = StoredJson.Text(flag.Revision!.ContentJson, StoredDocuments.ReporterSubjectPath)
        },
        PullNumber = flag.PullRequest!.Number,
        PullUrl = flag.PullRequest!.WebUrl,
        Branch = flag.PullRequest!.SourceRefName,
        RaiserName = flag.RaisedBy,
        RaisedTicks = flag.RaisedUtcTicks,
        RaisedOffset = flag.RaisedOffsetMinutes,
        State = flag.State,
        FindingId = flag.Decision!.FindingId,
        DecidedBy = flag.Decision!.DecidedBy,
        DecidedTicks = (long?)flag.Decision!.DecidedUtcTicks,
        DecidedOffset = (short?)flag.Decision!.DecidedOffsetMinutes
    });
}
