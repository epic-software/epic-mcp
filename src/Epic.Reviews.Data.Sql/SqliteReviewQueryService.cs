using System.Collections.Immutable;
using System.Text.Json;
using Epic.Reviews.Contracts;
using Epic.Reviews.Domain;
using Epic.Reviews.Domain.Flag;
using Epic.Workspace.Contracts;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Contracts = Epic.Reviews.Contracts;
using DomainFinding = Epic.Reviews.Domain.Finding;

namespace Epic.Reviews.Data.Sql;

/// <summary>
/// Bounds list queries and validates evidence only when a detail is requested.
/// </summary>
/// <remarks>
/// Each request owns a context and a deferred read transaction. Summary pages project metadata and
/// authorship without materializing report blobs. Detail reads materialize pinned revisions through
/// digest validation. Continuation cursors are independent exclusive display numbers; they do not hold
/// a snapshot open across requests. Database failures propagate rather than becoming empty inventories.
/// </remarks>
public sealed class SqliteReviewQueryService(IDbContextFactory<ReviewsDbContext> factory, IWorkspaceCatalogQueryService catalog) : IReviewQueryService
{
    /// <inheritdoc/>
    public Task<ReviewSnapshot> ReadAsync(ReviewQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.PageSize is < 1 or > 100)
        {
            throw new ArgumentOutOfRangeException(nameof(query), "Page size must be between 1 and 100.");
        }

        if (query.FindingCursor is < 0 || query.FlagCursor is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(query), "Continuation numbers cannot be negative.");
        }

        return InSnapshot(query.WorkspaceId, async (db, labels) =>
        {
            var ids = labels.Keys.ToArray();
            List<SummaryRow> findings = await Rows(db, FindingSql, ids).Where(row => query.FindingCursor == null || row.Number < query.FindingCursor)
                .OrderByDescending(row => row.Number).Take(query.PageSize + 1).ToListAsync(cancellationToken);
            List<SummaryRow> flags = await Rows(db, FlagSql, ids).Where(row => query.FlagCursor == null || row.Number < query.FlagCursor)
                .OrderByDescending(row => row.Number).Take(query.PageSize + 1).ToListAsync(cancellationToken);
            FindingId[] findingIds = findings.Select(row => new Domain.FindingId(row.Id)).ToArray();
            List<FindingId> posted = await db.Set<FindingCommentPublication>().Where(item => item.Status == FindingCommentStatus.Posted)
                .Where(item => findingIds.Contains(item.FindingId)).Select(item => item.FindingId).Distinct().ToListAsync(cancellationToken);
            return new ReviewSnapshot(Page(findings, query.PageSize, row => Finding(row, labels) with { HasPostedComment = posted.Any(id => id.Value == row.Id) }),
                Page(flags, query.PageSize, row => Flag(row, labels)));
        }, cancellationToken);
    }

    /// <inheritdoc/>
    public Task<Contracts.FindingDetail?> FindFindingAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken) =>
        InSnapshot<Contracts.FindingDetail?>(workspaceId, async (db, labels) =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(findingId);
            SummaryRow? row = await Rows(db, FindingSql, labels.Keys.ToArray()).SingleOrDefaultAsync(row => row.Id == findingId, cancellationToken);
            if (row is null)
            {
                return null;
            }

            var identity = new Epic.Reviews.Domain.FindingId(findingId);
            DomainFinding finding = await SqliteFindingStorageService.WithDetails(db).IgnoreAutoIncludes().SingleAsync(x => x.Id == identity, cancellationToken);
            EvidenceRevision initial = ReviewEvidenceMapper.Map(finding.InitialContentRevision);
            EvidenceRevision current = finding.InitialContentRevisionId == finding.CurrentContentRevisionId ? initial : ReviewEvidenceMapper.Map(finding.CurrentContentRevision);
            List<FindingCommentPublication> comments = await db.Set<FindingCommentPublication>().AsNoTracking().Where(item => item.FindingId == identity).ToListAsync(cancellationToken);
            return new(Finding(row, labels) with { HasPostedComment = comments.Any(item => item.Status == FindingCommentStatus.Posted) }, initial, current)
            { Comments = comments.Select(SqliteFindingCommentPublicationStorage.Read).ToImmutableArray() };
        }, cancellationToken);

    /// <inheritdoc/>
    public Task<FlagDetail?> FindFlagAsync(Guid workspaceId, string flagId, CancellationToken cancellationToken) =>
        InSnapshot<FlagDetail?>(workspaceId, async (db, labels) =>
        {
            var identity = new FlagId(flagId);
            SummaryRow? row = await Rows(db, FlagSql, labels.Keys.ToArray()).SingleOrDefaultAsync(row => row.Id == flagId, cancellationToken);
            if (row is null)
            {
                return null;
            }

            Flag flag = await db.Set<Epic.Reviews.Domain.Flag.Flag>().Include(x => x.DraftContentRevision).SingleAsync(x => x.Id == identity, cancellationToken);
            return new(Flag(row, labels), ReviewEvidenceMapper.Map(flag.DraftContentRevision));
        }, cancellationToken);

    private async Task<T> InSnapshot<T>(Guid workspaceId, Func<ReviewsDbContext, Dictionary<string, string>, Task<T>> read, CancellationToken token)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ArgumentException("A workspace ID is required.", nameof(workspaceId));
        }

        try
        {
            await using ReviewsDbContext db = await factory.CreateDbContextAsync(token);
            await db.Database.OpenConnectionAsync(token);
            using SqliteTransaction transaction = ((SqliteConnection)db.Database.GetDbConnection()).BeginTransaction(deferred: true);
            using IDbContextTransaction? enlistment = db.Database.UseTransaction(transaction);
            var labels = catalog.ListRepositories(workspaceId, cancellationToken: token)
                .ToDictionary(row => row.RepositoryId.ToString("D"), row => row.ShortName ?? row.RepositoryName);
            T? result = await read(db, labels);
            await transaction.CommitAsync(token);
            return result;
        }
        catch (Exception error) when (error is SqliteException or IOException or InvalidDataException or JsonException)
        {
            throw new ReviewStorageException(ReviewStorageFailure.Unavailable, "The review evidence store is unavailable or corrupt.", error);
        }
    }

    private static IQueryable<SummaryRow> Rows(ReviewsDbContext db, string sql, string[] repositories) =>
        db.Database.SqlQueryRaw<SummaryRow>(sql).Where(row => repositories.Contains(row.RepositoryId));

    private static ReviewPage<T> Page<T>(List<SummaryRow> rows, int size, Func<SummaryRow, T> map) =>
        new(rows.Take(size).Select(map).ToImmutableArray(), rows.Count > size ? rows[size - 1].Number : null);

    private static ReviewScope Scope(SummaryRow row, IReadOnlyDictionary<string, string> labels) => new(Guid.Parse(row.RepositoryId),
        labels.GetValueOrDefault(row.RepositoryId), row.PullRequestId is null ? null : new(row.PullNumber, row.PullUrl, row.Branch));

    private static RevisionSummary Revision(SummaryRow row) => new(row.RevisionId, row.RepositoryKey, row.Title, row.Description,
        ReviewMapping.Severity(row.Severity), row.ReporterName is null ? null : new(row.ReporterName, row.ReporterInitials, row.ReporterSubject));

    private static DateTimeOffset Timestamp(long ticks, short offset) => new DateTimeOffset(ticks, TimeSpan.Zero).ToOffset(TimeSpan.FromMinutes(offset));

    private static FindingSummary Finding(SummaryRow row, IReadOnlyDictionary<string, string> labels) => new(row.Id,
        FindingDisplayNumber.Format(row.Number), Scope(row, labels), Revision(row), row.InitialRevisionId!, row.SourceFlagId,
        row.RaiserName is null ? null : new(row.RaiserName, Timestamp(row.RaisedTicks!.Value, row.RaisedOffset!.Value), FlagDisplayNumber.Format(row.FlagNumber!.Value)),
        Timestamp(row.CreatedTicks!.Value, row.CreatedOffset!.Value), Timestamp(row.UpdatedTicks!.Value, row.UpdatedOffset!.Value));

    private static FlagSummary Flag(SummaryRow row, IReadOnlyDictionary<string, string> labels) => new(row.Id,
        FlagDisplayNumber.Format(row.Number), Scope(row, labels), Revision(row), row.State switch
        {
            "Raised" => FlagStatus.Raised,
            "Accepted" => FlagStatus.Accepted,
            "Dismissed" => FlagStatus.Dismissed,
            _ => throw new InvalidDataException("Stored Flag state is invalid.")
        }, new(row.RaiserName!, Timestamp(row.RaisedTicks!.Value, row.RaisedOffset!.Value), FlagDisplayNumber.Format(row.Number)),
        row.DecidedBy is null ? null : new(row.Id, row.FindingId is null ? FlagVerdict.Dismissed : FlagVerdict.Accepted,
            row.FindingId, row.DecidedBy, Timestamp(row.DecidedTicks!.Value, row.DecidedOffset!.Value)));

    private const string FindingSql = """
        SELECT f.FindingId AS Id, n.Number, f.RepositoryId, f.PullRequestId,
            nullif(f.SourceFlagId, '') AS SourceFlagId, f.InitialRevisionId, f.CurrentRevisionId AS RevisionId,
            f.CreatedUtcTicks AS CreatedTicks, f.CreatedOffsetMinutes AS CreatedOffset,
            f.UpdatedUtcTicks AS UpdatedTicks, f.UpdatedOffsetMinutes AS UpdatedOffset,
            c.RepositoryKey, c.Title, c.ShortDescription AS Description, c.Severity,
            json_extract(c.ContentJson, '$.Reporter.DisplayName') AS ReporterName,
            json_extract(c.ContentJson, '$.Reporter.Initials') AS ReporterInitials,
            json_extract(c.ContentJson, '$.Reporter.ExternalSubject') AS ReporterSubject,
            p.Number AS PullNumber, p.WebUrl AS PullUrl, p.SourceRefName AS Branch,
            o.RaisedBy AS RaiserName, o.RaisedUtcTicks AS RaisedTicks, o.RaisedOffsetMinutes AS RaisedOffset,
            fn.Number AS FlagNumber, NULL AS State, NULL AS FindingId, NULL AS DecidedBy, NULL AS DecidedTicks, NULL AS DecidedOffset
        FROM Findings f JOIN FindingDisplayNumbers n ON n.FindingId = f.FindingId
        JOIN ContentRevisions c ON c.RepositoryId = f.RepositoryId AND c.RevisionId = f.CurrentRevisionId
        LEFT JOIN PullRequests p ON p.RepositoryId = f.RepositoryId AND p.PullRequestId = f.PullRequestId
        LEFT JOIN Flags o ON o.FlagId = f.SourceFlagId AND o.RepositoryId = f.RepositoryId
        LEFT JOIN FlagDisplayNumbers fn ON fn.FlagId = o.FlagId
        """;

    private const string FlagSql = """
        SELECT f.FlagId AS Id, n.Number, f.RepositoryId, f.PullRequestId,
            NULL AS SourceFlagId, NULL AS InitialRevisionId, f.RevisionId,
            NULL AS CreatedTicks, NULL AS CreatedOffset, NULL AS UpdatedTicks, NULL AS UpdatedOffset,
            c.RepositoryKey, c.Title, c.ShortDescription AS Description, c.Severity,
            json_extract(c.ContentJson, '$.Reporter.DisplayName') AS ReporterName,
            json_extract(c.ContentJson, '$.Reporter.Initials') AS ReporterInitials,
            json_extract(c.ContentJson, '$.Reporter.ExternalSubject') AS ReporterSubject,
            p.Number AS PullNumber, p.WebUrl AS PullUrl, p.SourceRefName AS Branch,
            f.RaisedBy AS RaiserName, f.RaisedUtcTicks AS RaisedTicks, f.RaisedOffsetMinutes AS RaisedOffset,
            n.Number AS FlagNumber, f.State, d.FindingId, d.DecidedBy, d.DecidedUtcTicks AS DecidedTicks, d.DecidedOffsetMinutes AS DecidedOffset
        FROM Flags f JOIN FlagDisplayNumbers n ON n.FlagId = f.FlagId
        JOIN ContentRevisions c ON c.RepositoryId = f.RepositoryId AND c.RevisionId = f.RevisionId
        LEFT JOIN PullRequests p ON p.RepositoryId = f.RepositoryId AND p.PullRequestId = f.PullRequestId
        LEFT JOIN FlagDecisions d ON d.FlagId = f.FlagId
        """;

    private sealed class SummaryRow
    {
        public string Id { get; set; } = null!;
        public long Number { get; set; }
        public string RepositoryId { get; set; } = null!;
        public string? PullRequestId { get; set; }
        public string? SourceFlagId { get; set; }
        public string? InitialRevisionId { get; set; }
        public string RevisionId { get; set; } = null!;
        public long? CreatedTicks { get; set; }
        public short? CreatedOffset { get; set; }
        public long? UpdatedTicks { get; set; }
        public short? UpdatedOffset { get; set; }
        public string RepositoryKey { get; set; } = null!;
        public string Title { get; set; } = null!;
        public string Description { get; set; } = null!;
        public string Severity { get; set; } = null!;
        public string? ReporterName { get; set; }
        public string? ReporterInitials { get; set; }
        public string? ReporterSubject { get; set; }
        public long? PullNumber { get; set; }
        public string? PullUrl { get; set; }
        public string? Branch { get; set; }
        public string? RaiserName { get; set; }
        public long? RaisedTicks { get; set; }
        public short? RaisedOffset { get; set; }
        public long? FlagNumber { get; set; }
        public string? State { get; set; }
        public string? FindingId { get; set; }
        public string? DecidedBy { get; set; }
        public long? DecidedTicks { get; set; }
        public short? DecidedOffset { get; set; }
    }
}
