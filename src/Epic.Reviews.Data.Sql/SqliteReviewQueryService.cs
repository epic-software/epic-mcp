using System.Collections.Immutable;
using Epic.Reviews.Contracts;
using Epic.Reviews.Domain.Flag;
using Epic.Workspace.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Answers the review inventory and detail reads of a workspace from SQLite.
/// </summary>
/// <remarks>
/// This is the read side: it projects rows straight onto the published read models. Each request reads one
/// committed state. Summary pages read metadata and authorship without loading report bytes. Detail reads
/// rebuild the pinned revisions and verify their digests. Continuation cursors are exclusive display numbers;
/// they do not keep a snapshot open between requests. A database failure is reported, never shown as an empty
/// inventory.
/// </remarks>
/// <param name="unitOfWork">Runs each read with its own context and the shared failure policy.</param>
/// <param name="catalog">Resolves the repositories of the workspace the caller selected.</param>
public sealed class SqliteReviewQueryService(ReviewsUnitOfWork unitOfWork, IWorkspaceCatalogQueryService catalog) : IReviewQueryService
{
    private const int MaximumPageSize = 100;

    /// <inheritdoc/>
    public Task<ReviewSnapshot> ReadAsync(ReviewQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.PageSize is < 1 or > MaximumPageSize)
        {
            throw new ReviewValidationException($"Page size must be between 1 and {MaximumPageSize}.");
        }

        if (query.FindingCursor is < 0 || query.FlagCursor is < 0)
        {
            throw new ReviewValidationException("Continuation numbers cannot be negative.");
        }

        return InSnapshotAsync(query.WorkspaceId, async (session, labels) =>
        {
            string[] repositories = labels.Keys.ToArray();
            int take = query.PageSize + 1;
            List<FindingSummaryRow> findings = await Findings(session, repositories)
                .Where(row => query.FindingCursor == null || row.Number < query.FindingCursor)
                .OrderByDescending(row => row.Number).Take(take).ToListAsync(cancellationToken);
            List<FlagSummaryRow> flags = await Flags(session, repositories)
                .Where(row => query.FlagCursor == null || row.Number < query.FlagCursor)
                .OrderByDescending(row => row.Number).Take(take).ToListAsync(cancellationToken);
            string[] findingIds = findings.Select(row => row.Id).ToArray();
            List<string> posted = await session.Db.Set<FindingCommentPublicationRow>()
                .Where(publication => publication.Status == FindingCommentStatus.Posted && findingIds.Contains(publication.FindingId))
                .Select(publication => publication.FindingId).Distinct().ToListAsync(cancellationToken);
            return new ReviewSnapshot(
                Page(findings, query.PageSize, row => row.Number, row => Summary(row, labels) with { HasPostedComment = posted.Contains(row.Id) }),
                Page(flags, query.PageSize, row => row.Number, row => Summary(row, labels)));
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<Contracts.FindingDetail?> FindFindingAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken)
    {
        RequireIdentity(findingId, "A Finding identity is required.");
        return InSnapshotAsync<Contracts.FindingDetail?>(workspaceId, async (session, labels) =>
        {
            FindingSummaryRow? summary = await Findings(session, labels.Keys.ToArray()).SingleOrDefaultAsync(row => row.Id == findingId, cancellationToken);
            if (summary is null)
            {
                return null;
            }

            FindingRow finding = await session.Db.Set<FindingRow>()
                .Include(row => row.InitialRevision)
                .Include(row => row.CurrentRevision)
                .SingleAsync(row => row.FindingId == findingId, cancellationToken);
            EvidenceRevision initial = Evidence(finding.InitialRevision);
            EvidenceRevision current = finding.InitialRevisionId == finding.CurrentRevisionId ? initial : Evidence(finding.CurrentRevision);
            List<FindingCommentPublicationRow> publications = await session.Db.Set<FindingCommentPublicationRow>().AsNoTracking()
                .Where(publication => publication.FindingId == findingId).ToListAsync(cancellationToken);
            bool hasPostedComment = publications.Any(publication => publication.Status == FindingCommentStatus.Posted);
            return new Contracts.FindingDetail(Summary(summary, labels) with { HasPostedComment = hasPostedComment }, initial, current)
            {
                Comments = [.. publications.Select(SqliteFindingCommentPublicationStorage.Receipt)]
            };
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<FlagDetail?> FindFlagAsync(Guid workspaceId, string flagId, CancellationToken cancellationToken)
    {
        RequireIdentity(flagId, "A Flag identity is required.");
        return InSnapshotAsync<FlagDetail?>(workspaceId, async (session, labels) =>
        {
            FlagSummaryRow? summary = await Flags(session, labels.Keys.ToArray()).SingleOrDefaultAsync(row => row.Id == flagId, cancellationToken);
            if (summary is null)
            {
                return null;
            }

            FlagRow flag = await session.Db.Set<FlagRow>()
                .Include(row => row.Revision)
                .SingleAsync(row => row.FlagId == flagId, cancellationToken);
            return new FlagDetail(Summary(summary, labels), Evidence(flag.Revision));
        }, cancellationToken);
    }

    private Task<T> InSnapshotAsync<T>(Guid workspaceId, Func<ReviewsSession, Dictionary<string, string>, Task<T>> read, CancellationToken cancellationToken)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ReviewValidationException("A workspace ID is required.");
        }

        return unitOfWork.ReadAsync(session =>
        {
            var labels = catalog.ListRepositories(workspaceId, cancellationToken: cancellationToken)
                .ToDictionary(checkout => checkout.RepositoryId.ToString("D"), checkout => checkout.ShortName ?? checkout.RepositoryName);
            return read(session, labels);
        }, cancellationToken);
    }

    private static void RequireIdentity(string identity, string message)
    {
        if (string.IsNullOrWhiteSpace(identity))
        {
            throw new ReviewValidationException(message);
        }
    }

    // A Finding with its display number, current revision, pull request and, when it came from a Flag, who raised that Flag.
    private static IQueryable<FindingSummaryRow> Findings(ReviewsSession session, string[] repositories)
    {
        ReviewsDbContext db = session.Db;
        return
            from finding in db.Set<FindingRow>()
            join number in db.Set<FindingDisplayNumberRow>() on finding.FindingId equals number.FindingId
            join revision in Revisions(db)
                on new { finding.RepositoryId, RevisionId = finding.CurrentRevisionId }
                equals new { revision.RepositoryId, revision.RevisionId }
            join pullRequest in db.Set<PullRequestRow>()
                on new { finding.RepositoryId, finding.PullRequestId }
                equals new { pullRequest.RepositoryId, PullRequestId = (string?)pullRequest.PullRequestId } into pullRequests
            from pullRequest in pullRequests.DefaultIfEmpty()
            join source in db.Set<FlagRow>()
                on new { finding.RepositoryId, FlagId = finding.SourceFlagId }
                equals new { source.RepositoryId, source.FlagId } into sources
            from source in sources.DefaultIfEmpty()
            join sourceNumber in db.Set<FlagDisplayNumberRow>() on source!.FlagId equals sourceNumber.FlagId into sourceNumbers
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
    }

    // A Flag with its display number, evidence revision, pull request and, when it has one, its verdict.
    private static IQueryable<FlagSummaryRow> Flags(ReviewsSession session, string[] repositories)
    {
        ReviewsDbContext db = session.Db;
        return
            from flag in db.Set<FlagRow>()
            join number in db.Set<FlagDisplayNumberRow>() on flag.FlagId equals number.FlagId
            join revision in Revisions(db)
                on new { flag.RepositoryId, flag.RevisionId }
                equals new { revision.RepositoryId, revision.RevisionId }
            join pullRequest in db.Set<PullRequestRow>()
                on new { flag.RepositoryId, flag.PullRequestId }
                equals new { pullRequest.RepositoryId, PullRequestId = (string?)pullRequest.PullRequestId } into pullRequests
            from pullRequest in pullRequests.DefaultIfEmpty()
            join decision in db.Set<FlagDecisionRow>() on flag.FlagId equals decision.FlagId into decisions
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
    }

    // The summary columns of every evidence revision. The reporter is read inside the stored document,
    // so a summary never loads the document or the report bytes.
    private static IQueryable<RevisionColumns> Revisions(ReviewsDbContext db) =>
        db.Set<ContentRevisionRow>().Select(revision => new RevisionColumns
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

    private static EvidenceRevision Evidence(ContentRevisionRow? revision) =>
        EvidenceRevisionMapper.Map(ReviewRowMapper.ToRevision(revision ?? throw new InvalidDataException("A stored revision is missing.")));

    private static ReviewPage<T> Page<TRow, T>(List<TRow> rows, int size, Func<TRow, long> number, Func<TRow, T> map) =>
        new([.. rows.Take(size).Select(map)], rows.Count > size ? number(rows[size - 1]) : null);

    private static FindingSummary Summary(FindingSummaryRow row, Dictionary<string, string> labels)
    {
        FlagAttribution? raisedBy = row is { RaiserName: { } raiser, RaisedTicks: { } raisedTicks, RaisedOffset: { } raisedOffset, FlagNumber: { } flagNumber }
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

    private static FlagSummary Summary(FlagSummaryRow row, Dictionary<string, string> labels)
    {
        FlagStatus status = row.State switch
        {
            nameof(FlagState.Raised) => FlagStatus.Raised,
            nameof(FlagState.Accepted) => FlagStatus.Accepted,
            nameof(FlagState.Dismissed) => FlagStatus.Dismissed,
            _ => throw new InvalidDataException("Stored Flag state is invalid.")
        };
        FlagDecisionReceipt? decision = row is { DecidedBy: { } decidedBy, DecidedTicks: { } decidedTicks, DecidedOffset: { } decidedOffset }
            ? new FlagDecisionReceipt(row.Id, row.FindingId is null ? FlagVerdict.Dismissed : FlagVerdict.Accepted, row.FindingId,
                decidedBy, StoredInstant.Read(decidedTicks, decidedOffset))
            : null;
        return new FlagSummary(
            Id: row.Id,
            DisplayId: ReviewDisplayIds.Flag(row.Number),
            Scope: Scope(row, labels),
            Revision: Revision(row),
            Status: status,
            RaisedBy: new FlagAttribution(row.RaiserName, StoredInstant.Read(row.RaisedTicks, row.RaisedOffset), ReviewDisplayIds.Flag(row.Number)),
            Decision: decision);
    }

    private static ReviewScope Scope(SummaryRow row, Dictionary<string, string> labels) => new(
        Guid.Parse(row.RepositoryId),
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

    // The columns both summary queries share: scope, current revision and pull request.
    private abstract class SummaryRow
    {
        public required string Id { get; init; }

        public required long Number { get; init; }

        public required string RepositoryId { get; init; }

        public string? PullRequestId { get; init; }

        public required RevisionColumns Revision { get; init; }

        public long? PullNumber { get; init; }

        public string? PullUrl { get; init; }

        public string? Branch { get; init; }
    }

    // The part of an evidence revision that a summary shows, with the reporter taken from its stored document.
    private sealed class RevisionColumns
    {
        public required string RepositoryId { get; init; }

        public required string RevisionId { get; init; }

        public required string RepositoryKey { get; init; }

        public required string Title { get; init; }

        public required string Description { get; init; }

        public required string Severity { get; init; }

        public string? ReporterName { get; init; }

        public string? ReporterInitials { get; init; }

        public string? ReporterSubject { get; init; }
    }

    // A Finding with the raising provenance of the Flag it came from, when it came from one.
    private sealed class FindingSummaryRow : SummaryRow
    {
        public string? SourceFlagId { get; init; }

        public required string InitialRevisionId { get; init; }

        public required long CreatedTicks { get; init; }

        public required short CreatedOffset { get; init; }

        public required long UpdatedTicks { get; init; }

        public required short UpdatedOffset { get; init; }

        public string? RaiserName { get; init; }

        public long? RaisedTicks { get; init; }

        public short? RaisedOffset { get; init; }

        public long? FlagNumber { get; init; }
    }

    // A Flag with its own raising provenance and its verdict, when it has one.
    private sealed class FlagSummaryRow : SummaryRow
    {
        public required string RaiserName { get; init; }

        public required long RaisedTicks { get; init; }

        public required short RaisedOffset { get; init; }

        public required string State { get; init; }

        public string? FindingId { get; init; }

        public string? DecidedBy { get; init; }

        public long? DecidedTicks { get; init; }

        public short? DecidedOffset { get; init; }
    }
}
