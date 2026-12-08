using System.Text.Json;
using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain.Flag;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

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
/// <param name="logger">Reports damaged hosted documents that the inventory can skip.</param>
internal sealed partial class ReviewSummaryStore(ReviewsDbContext db, ILogger logger)
{
    /// <summary>
    /// Reads one page of Findings, newest display number first.
    /// </summary>
    /// <param name="labels">Repository names keyed by their stored identity.</param>
    /// <param name="before">An exclusive upper bound on the display number, or null to start at the newest.</param>
    /// <param name="size">The largest number of rows to read; at least one.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>At most <paramref name="size"/> rows, newest first. Empty when nothing in scope is left.</returns>
    internal ReviewPage<FindingSummary> FindingsPage(IReadOnlyDictionary<Guid, string> labels, long? before, int size, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IOrderedQueryable<FindingRow> numbered = NumberedFindings([.. labels.Keys])
            .Where(finding => before == null || finding.DisplayNumber!.Number < before)
            .OrderByDescending(finding => finding.DisplayNumber!.Number);
        var rows = Summaries(numbered.Take(size))
            .OrderByDescending(row => row.Number)
            .ToList();
        cancellationToken.ThrowIfCancellationRequested();
        long? lookAheadNumber = rows.Count == size
            ? numbered.Skip(size)
                .Select(finding => (long?)finding.DisplayNumber!.Number)
                .FirstOrDefault()
            : null;
        return new ReviewPage<FindingSummary>([.. rows.Select(row => ToFindingSummary(row, labels))], lookAheadNumber.HasValue ? rows[^1].Number : null);
    }

    /// <summary>
    /// Finds the summary of one Finding.
    /// </summary>
    /// <param name="findingId">The Finding identity.</param>
    /// <param name="labels">Repository names keyed by their stored identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The summary row, or null when no numbered Finding in scope has this identity.</returns>
    internal FindingSummary? FindFinding(string findingId, IReadOnlyDictionary<Guid, string> labels, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        FindingSummaryResult? result = Summaries(NumberedFindings([.. labels.Keys]).Where(finding => finding.FindingId == findingId))
            .SingleOrDefault();
        return result is null ? null : ToFindingSummary(result, labels);
    }

    /// <summary>
    /// Reads one page of Flags, newest display number first.
    /// </summary>
    /// <param name="labels">Repository names keyed by their stored identity.</param>
    /// <param name="before">An exclusive upper bound on the display number, or null to start at the newest.</param>
    /// <param name="size">The largest number of rows to read; at least one.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>At most <paramref name="size"/> rows, newest first. Empty when nothing in scope is left.</returns>
    internal ReviewPage<FlagSummary> FlagsPage(IReadOnlyDictionary<Guid, string> labels, long? before, int size, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IOrderedQueryable<FlagRow> numbered = NumberedFlags([.. labels.Keys])
            .Where(flag => before == null || flag.DisplayNumber!.Number < before)
            .OrderByDescending(flag => flag.DisplayNumber!.Number);
        var rows = Summaries(numbered.Take(size))
            .OrderByDescending(row => row.Number)
            .ToList();
        cancellationToken.ThrowIfCancellationRequested();
        long? lookAheadNumber = rows.Count == size
            ? numbered.Skip(size)
                .Select(flag => (long?)flag.DisplayNumber!.Number)
                .FirstOrDefault()
            : null;
        return new ReviewPage<FlagSummary>([.. rows.Select(row => ToFlagSummary(row, labels))], lookAheadNumber.HasValue ? rows[^1].Number : null);
    }

    /// <summary>
    /// Finds the summary of one Flag.
    /// </summary>
    /// <param name="flagId">The Flag identity.</param>
    /// <param name="labels">Repository names keyed by their stored identity.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <returns>The summary row, or null when no numbered Flag in scope has this identity.</returns>
    internal FlagSummary? FindFlag(string flagId, IReadOnlyDictionary<Guid, string> labels, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        FlagSummaryResult? result = Summaries(NumberedFlags([.. labels.Keys]).Where(flag => flag.FlagId == flagId))
            .SingleOrDefault();
        return result is null ? null : ToFlagSummary(result, labels);
    }

    // The display number names and orders a summary, so a row without one is not part of the inventory.
    private IQueryable<FindingRow> NumberedFindings(Guid[] repositories) =>
        db.Findings.Where(finding => repositories.Contains(finding.RepositoryId) && finding.DisplayNumber != null);

    private IQueryable<FlagRow> NumberedFlags(Guid[] repositories) =>
        db.Flags.Where(flag => repositories.Contains(flag.RepositoryId) && flag.DisplayNumber != null);

    // Everything here is joined to the rows it is given, so the caller decides how many rows that is. The source
    // Flag is the one relationship the model does not have: an empty text stands for "none", so no foreign key
    // can back a navigation, and the join is written out.
    private IQueryable<FindingSummaryResult> Summaries(IQueryable<FindingRow> findings) =>
        from finding in findings
        join source in db.Flags
            on new { finding.RepositoryId, FlagId = finding.SourceFlagId }
            equals new { source.RepositoryId, source.FlagId } into sources
        from source in sources.DefaultIfEmpty()
        select new FindingSummaryResult
        {
            Id = finding.FindingId,
            Number = finding.DisplayNumber!.Number,
            RepositoryId = finding.RepositoryId,
            PullRequestId = finding.PullRequestId,
            Revision = new RevisionColumns
            {
                RevisionId = finding.CurrentRevision!.RevisionId,
                RepositoryKey = finding.CurrentRevision!.RepositoryKey,
                Title = finding.CurrentRevision!.Title,
                Description = finding.CurrentRevision!.ShortDescription,
                Severity = finding.CurrentRevision!.Severity,
                ReporterName = StoredJson.Text(finding.CurrentRevision!.ContentJson, StoredDocuments.ReporterDisplayNamePath),
                ReporterInitials = StoredJson.Text(finding.CurrentRevision!.ContentJson, StoredDocuments.ReporterInitialsPath),
                ReporterSubject = StoredJson.Text(finding.CurrentRevision!.ContentJson, StoredDocuments.ReporterSubjectPath),
                LocationPath = StoredJson.Text(finding.CurrentRevision!.ContentJson, StoredDocuments.FirstExcerptPath),
                LocationLines = StoredJson.Text(finding.CurrentRevision!.ContentJson, StoredDocuments.FirstExcerptLinesPath)
            },
            PullNumber = finding.PullRequest!.Number,
            PullUrl = finding.PullRequest!.WebUrl,
            Branch = finding.PullRequest!.SourceRefName,
            ObservedAtUtc = (DateTime?)finding.PullRequest!.ObservedAtUtc,
            SourceFlagId = finding.SourceFlagId == FindingRow.NoSourceFlag ? null : finding.SourceFlagId,
            InitialRevisionId = finding.InitialRevisionId,
            CreatedUtc = finding.CreatedUtc,
            UpdatedUtc = finding.UpdatedUtc,
            RaiserName = source!.RaisedBy,
            RaisedUtc = (DateTime?)source!.RaisedUtc,
            FlagNumber = (long?)source!.DisplayNumber!.Number
        };

    private static IQueryable<FlagSummaryResult> Summaries(IQueryable<FlagRow> flags) => flags.Select(flag => new FlagSummaryResult
    {
        Id = flag.FlagId,
        Number = flag.DisplayNumber!.Number,
        RepositoryId = flag.RepositoryId,
        PullRequestId = flag.PullRequestId,
        Revision = new RevisionColumns
        {
            RevisionId = flag.Revision!.RevisionId,
            RepositoryKey = flag.Revision!.RepositoryKey,
            Title = flag.Revision!.Title,
            Description = flag.Revision!.ShortDescription,
            Severity = flag.Revision!.Severity,
            ReporterName = StoredJson.Text(flag.Revision!.ContentJson, StoredDocuments.ReporterDisplayNamePath),
            ReporterInitials = StoredJson.Text(flag.Revision!.ContentJson, StoredDocuments.ReporterInitialsPath),
            ReporterSubject = StoredJson.Text(flag.Revision!.ContentJson, StoredDocuments.ReporterSubjectPath),
            LocationPath = StoredJson.Text(flag.Revision!.ContentJson, StoredDocuments.FirstExcerptPath),
            LocationLines = StoredJson.Text(flag.Revision!.ContentJson, StoredDocuments.FirstExcerptLinesPath)
        },
        PullNumber = flag.PullRequest!.Number,
        PullUrl = flag.PullRequest!.WebUrl,
        Branch = flag.PullRequest!.SourceRefName,
        ObservedAtUtc = (DateTime?)flag.PullRequest!.ObservedAtUtc,
        RaiserName = flag.RaisedBy,
        SourceBranch = flag.SourceBranch,
        SourceCommit = flag.SourceCommit,
        SourceHostedRepositoryJson = flag.SourceHostedRepositoryJson,
        RaisedUtc = flag.RaisedUtc,
        State = flag.State,
        FindingId = flag.Decision!.FindingId,
        DecidedBy = flag.Decision!.DecidedBy,
        DecidedUtc = (DateTime?)flag.Decision!.DecidedUtc,

    });

    /// <summary>
    /// Maps one Finding of an inventory page.
    /// </summary>
    /// <param name="row">The queried row.</param>
    /// <param name="labels">The display label of each repository of the workspace, by stored repository identity.</param>
    /// <returns>The published summary. Whether a comment was posted is filled in by the caller.</returns>
    /// <exception cref="InvalidDataException">The row names an invalid repository.</exception>
    private static FindingSummary ToFindingSummary(FindingSummaryResult row, IReadOnlyDictionary<Guid, string> labels)
    {
        FlagAttribution? raisedBy = row is
        {
            RaiserName: { } raiser,
            RaisedUtc: { } raisedUtc,

            FlagNumber: { } flagNumber
        }
            ? new FlagAttribution(raiser, raisedUtc, ReviewDisplayIds.Flag(flagNumber))
            : null;
        return new FindingSummary(
            Id: row.Id,
            DisplayId: ReviewDisplayIds.Finding(row.Number),
            Scope: Scope(row, labels),
            Revision: Revision(row),
            InitialRevisionId: row.InitialRevisionId,
            SourceFlagId: row.SourceFlagId,
            RaisedBy: raisedBy,
            CreatedAt: row.CreatedUtc,
            UpdatedAt: row.UpdatedUtc);
    }

    /// <summary>
    /// Maps one Flag of an inventory page.
    /// </summary>
    /// <param name="row">The queried row.</param>
    /// <param name="labels">The display label of each repository of the workspace, by stored repository identity.</param>
    /// <returns>The published summary with the verdict, when the Flag has one.</returns>
    /// <exception cref="InvalidDataException">The row names an invalid repository or holds an invalid state.</exception>
    private FlagSummary ToFlagSummary(FlagSummaryResult row, IReadOnlyDictionary<Guid, string> labels)
    {
        FlagStatus status = StoredFlagState.Read(row.State) switch
        {
            FlagState.Raised => FlagStatus.Raised,
            FlagState.Accepted => FlagStatus.Accepted,
            FlagState.Dismissed => FlagStatus.Dismissed,
            // Reading the stored text already rejected an invalid state, so this arm means a state without a status.
            _ => throw new InvalidOperationException("The Flag state has no review status.")
        };
        FlagDecisionReceipt? decision = row is { DecidedBy: { } decidedBy, DecidedUtc: { } decidedUtc }
            ? new FlagDecisionReceipt(
                row.Id,
                row.FindingId is null ? FlagVerdict.Dismissed : FlagVerdict.Accepted,
                row.FindingId,
                decidedBy,
                decidedUtc)
            : null;
        string displayId = ReviewDisplayIds.Flag(row.Number);
        FlagSource? source = FlagRowMapper.ReadLocalSource(row.SourceBranch, row.SourceCommit);
        Uri? commitUrl = source is null ? null : ReadOptionalCommitUrl(row.Id, row.SourceHostedRepositoryJson, source.Commit);
        return new FlagSummary(
            Id: row.Id,
            DisplayId: displayId,
            Scope: Scope(row, labels),
            Revision: Revision(row),
            Status: status,
            RaisedBy: new FlagAttribution(row.RaiserName, row.RaisedUtc, displayId),
            Decision: decision,
            Source: source is null ? null : new FlagReviewSource(source.Branch, source.Commit, commitUrl));
    }

    private Uri? ReadOptionalCommitUrl(string flagId, string? hostedRepositoryJson, string commit)
    {
        try
        {
            return FlagRowMapper.ReadHostedRepository(hostedRepositoryJson, commit)?.CommitUrl;
        }
        catch (Exception error) when (error is JsonException or InvalidDataException)
        {
            // Keep the summary readable and omit the damaged payload from diagnostics.
            HostedLinkUnreadable(logger, flagId, error.GetType().Name);
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read the hosted commit link for Flag {FlagId}. Storage failure {FailureType}.")]
    private static partial void HostedLinkUnreadable(ILogger logger, string flagId, string failureType);

    private static ReviewScope Scope(SummaryResult row, IReadOnlyDictionary<Guid, string> labels) => new(
        row.RepositoryId,
        labels.GetValueOrDefault(row.RepositoryId),
        row.PullRequestId is null ? null : new PullRequestScope(row.PullNumber, row.PullUrl, row.Branch) { ObservedAtUtc = row.ObservedAtUtc });

    private static RevisionSummary Revision(SummaryResult row) => new(
        row.Revision.RevisionId,
        row.Revision.RepositoryKey,
        row.Revision.Title,
        row.Revision.Description,
        EvidenceRevisionMapper.Severity(row.Revision.Severity),
        row.Revision.ReporterName is null
            ? null
            : new Reporter(row.Revision.ReporterName, row.Revision.ReporterInitials, row.Revision.ReporterSubject))
    {
        Location = row.Revision.LocationPath is { Length: > 0 } path
            ? new RevisionLocation(path, row.Revision.LocationLines)
            : null
    };

    private abstract class SummaryResult
    {
        public required string Id { get; init; }
        public required long Number { get; init; }
        public required Guid RepositoryId { get; init; }
        /// <summary>
        /// Identifies the retained pull request associated with the summary, when one exists.
        /// </summary>
        public Guid? PullRequestId { get; init; }
        public required RevisionColumns Revision { get; init; }
        public long? PullNumber { get; init; }
        public string? PullUrl { get; init; }
        public DateTime? ObservedAtUtc { get; init; }
        public string? Branch { get; init; }
    }

    private sealed class FindingSummaryResult : SummaryResult
    {
        public string? SourceFlagId { get; init; }
        public required string InitialRevisionId { get; init; }
        public required DateTime CreatedUtc { get; init; }
        public required DateTime UpdatedUtc { get; init; }
        public string? RaiserName { get; init; }
        public DateTime? RaisedUtc { get; init; }
        public long? FlagNumber { get; init; }
    }

    private sealed class FlagSummaryResult : SummaryResult
    {
        public string? SourceBranch { get; init; }
        public string? SourceCommit { get; init; }

        /// <summary>
        /// Supplies the retained hosted observation for the stored source projection.
        /// </summary>
        public string? SourceHostedRepositoryJson { get; init; }

        public required string RaiserName { get; init; }
        public required DateTime RaisedUtc { get; init; }
        public required string State { get; init; }
        public string? FindingId { get; init; }
        public string? DecidedBy { get; init; }
        public DateTime? DecidedUtc { get; init; }
    }

    private sealed class RevisionColumns
    {
        public required string RevisionId { get; init; }
        public required string RepositoryKey { get; init; }
        public required string Title { get; init; }
        public required string Description { get; init; }
        public required string Severity { get; init; }
        public string? ReporterName { get; init; }
        public string? ReporterInitials { get; init; }
        public string? ReporterSubject { get; init; }
        public string? LocationPath { get; init; }
        public string? LocationLines { get; init; }
    }
}
