using Epic.Reviews.Contracts;
using Epic.Reviews.Data.Sql.Projections;
using Epic.Reviews.Data.Sql.RowMappers;
using Epic.Reviews.Data.Sql.Rows;
using Epic.Reviews.Data.Sql.StoredFormats;
using Epic.Reviews.Domain.Base;
using Epic.Workspace.Contracts;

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

        return InSnapshotAsync(
            query.WorkspaceId,
            async (session, labels) =>
            {
                string[] repositories = [.. labels.Keys];
                // One row more than the page tells whether another page follows.
                int take = query.PageSize + 1;
                List<FindingSummaryRow> findings = await session.Summaries
                    .FindingsPageAsync(repositories, query.FindingCursor, take, cancellationToken)
                    .ConfigureAwait(false);
                List<FlagSummaryRow> flags = await session.Summaries
                    .FlagsPageAsync(repositories, query.FlagCursor, take, cancellationToken)
                    .ConfigureAwait(false);
                string[] findingIds = findings.Select(row => row.Id).ToArray();
                List<string> posted = await session.Publications.ListPostedFindingIdsAsync(findingIds, cancellationToken).ConfigureAwait(false);
                List<string> opened = await session.IssuePublications.ListOpenedFindingIdsAsync(findingIds, cancellationToken).ConfigureAwait(false);
                return new ReviewSnapshot(
                    Page(
                        findings,
                        query.PageSize,
                        row => ReviewSummaryMapper.ToFindingSummary(row, labels) with
                        {
                            HasPostedComment = posted.Contains(row.Id),
                            HasOpenedIssue = opened.Contains(row.Id)
                        }),
                    Page(flags, query.PageSize, row => ReviewSummaryMapper.ToFlagSummary(row, labels)));
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<FindingDetail?> FindFindingAsync(Guid workspaceId, string findingId, CancellationToken cancellationToken)
    {
        RequireIdentity(findingId, "A Finding identity is required.");
        return InSnapshotAsync<FindingDetail?>(
            workspaceId,
            async (session, labels) =>
            {
                string[] repositories = [.. labels.Keys];
                FindingSummaryRow? summary = await session.Summaries
                    .FindFindingAsync(findingId, repositories, cancellationToken)
                    .ConfigureAwait(false);
                if (summary is null)
                {
                    return null;
                }

                // The summary and the row come from one committed state, so a summary without its row is a bug here, not damaged data.
                FindingRow finding = await session.Findings.FindWithRevisionsAsync(findingId, repositories, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("The Finding of a summary was not found in the same read.");
                (ConcernContentRevision initialRevision, ConcernContentRevision currentRevision) = FindingRowMapper.ToRevisions(finding);
                EvidenceRevision initial = EvidenceRevisionMapper.Map(initialRevision);
                EvidenceRevision current = ReferenceEquals(initialRevision, currentRevision) ? initial : EvidenceRevisionMapper.Map(currentRevision);
                List<FindingCommentPublicationRow> publications = await session.Publications
                    .ListForFindingAsync(findingId, cancellationToken)
                    .ConfigureAwait(false);
                bool hasPostedComment = publications.Any(publication => publication.Status == FindingCommentStatus.Posted);
                List<FindingIssuePublicationRow> issues = await session.IssuePublications
                    .ListForFindingAsync(findingId, cancellationToken)
                    .ConfigureAwait(false);
                bool hasOpenedIssue = issues.Any(publication => publication.Status == FindingIssueStatus.Opened);
                FindingSummary detailSummary = ReviewSummaryMapper.ToFindingSummary(summary, labels) with
                {
                    HasPostedComment = hasPostedComment,
                    HasOpenedIssue = hasOpenedIssue
                };
                return new FindingDetail(detailSummary, initial, current)
                {
                    Comments = [.. publications.Select(PublicationRowMapper.ToReceipt)],
                    Issues = [.. issues.Select(IssuePublicationRowMapper.ToReceipt)]
                };
            },
            cancellationToken);
    }

    /// <inheritdoc/>
    public Task<FlagDetail?> FindFlagAsync(Guid workspaceId, string flagId, CancellationToken cancellationToken)
    {
        RequireIdentity(flagId, "A Flag identity is required.");
        return InSnapshotAsync<FlagDetail?>(
            workspaceId,
            async (session, labels) =>
            {
                string[] repositories = [.. labels.Keys];
                FlagSummaryRow? summary = await session.Summaries
                    .FindFlagAsync(flagId, repositories, cancellationToken)
                    .ConfigureAwait(false);
                if (summary is null)
                {
                    return null;
                }

                // The summary and the row come from one committed state, so a summary without its row is a bug here, not damaged data.
                FlagRow flag = await session.Flags.FindAsync(flagId, repositories, cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("The Flag of a summary was not found in the same read.");
                ConcernContentRevision revision = RevisionRowMapper.ToRevision(LoadedNavigation.Require(flag.Revision, nameof(FlagRow.Revision)));
                return new FlagDetail(ReviewSummaryMapper.ToFlagSummary(summary, labels), EvidenceRevisionMapper.Map(revision));
            },
            cancellationToken);
    }

    private Task<T> InSnapshotAsync<T>(Guid workspaceId, Func<ReviewsSession, Dictionary<string, string>, Task<T>> read, CancellationToken cancellationToken)
    {
        if (workspaceId == Guid.Empty)
        {
            throw new ReviewValidationException("A workspace ID is required.");
        }

        return unitOfWork.ReadAsync(
            session =>
            {
                // The catalog is read inside the operation, so a catalog failure is reported like a store failure.
                var labels = catalog.ListRepositories(workspaceId, cancellationToken: cancellationToken).ToDictionary(
                    checkout => StoredRepositoryId.Write(checkout.RepositoryId),
                    checkout => checkout.ShortName ?? checkout.RepositoryName);
                return read(session, labels);
            },
            cancellationToken);
    }

    private static void RequireIdentity(string identity, string message)
    {
        if (string.IsNullOrWhiteSpace(identity))
        {
            throw new ReviewValidationException(message);
        }
    }

    private static ReviewPage<T> Page<TRow, T>(List<TRow> rows, int size, Func<TRow, T> map)
        where TRow : SummaryRow =>
        new([.. rows.Take(size).Select(map)], rows.Count > size ? rows[size - 1].Number : null);
}
